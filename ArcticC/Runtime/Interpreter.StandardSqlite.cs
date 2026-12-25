using System.Runtime.InteropServices;
using ArcticC.Syntax;
using static ArcticC.Runtime.SqliteNative;

namespace ArcticC.Runtime;

public sealed partial class Interpreter
{
    private object CallStandardSqlite(string operation, object?[] args, SourceSpan span)
    {
        bool batch = operation is "sqlite.transaction" or "sqlite.tryTransaction";
        bool query = operation is "sqlite.query" or "sqlite.tryQuery";
        if (!batch && !query && operation is not ("sqlite.execute" or "sqlite.tryExecute"))
            throw new LanguageException(span, $"Unknown standard library operation '{operation}'.");
        StandardArity(operation, args, batch ? 2 : 3, span);
        bool recover = operation.StartsWith("sqlite.try", StringComparison.Ordinal);
        try
        {
            if (args[0] is not string path || string.IsNullOrWhiteSpace(path) || path.Contains('\0') ||
                path == ":memory:" || path.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                throw new FormatException("Expected a database file path.");
            StrictUtf8.GetByteCount(path);
            var session = new SqliteSession(executionCancellation);
            object value = session.Run(Path.GetFullPath(path), args, query, batch);
            return recover ? new ArrayValue([true, value, null]) : value;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or IOException
            or UnauthorizedAccessException or NotSupportedException or OverflowException
            or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            string message = ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException
                ? "The system SQLite library is missing or incompatible."
                : ex.Message;
            if (recover)
                return new ArrayValue([false, null, message]);
            throw new LanguageException(span, $"{operation}: {message}");
        }
    }

    // One connection per call. No database or statement handle is a language
    // value, so a failed handler or abandoned worker cannot leave one behind.
    private sealed class SqliteSession(CancellationToken cancellation)
    {
        private const int ReadOnly = 1, ReadWrite = 2, Create = 4;
        private const int Row = 100, Done = 101;
        private const int MaxBytes = 4 * 1024 * 1024;
        private nint db;

        // The host owns transaction boundaries, settings and the choice of file.
        // SQLite actions: PRAGMA, TRANSACTION, ATTACH, DETACH and SAVEPOINT.
        private static readonly Authorizer Authorize = (_, action, _, _, _, _) =>
            action is 19 or 22 or 24 or 25 or 32 ? 1 : 0;

        public object Run(string path, object?[] args, bool query, bool batch)
        {
            cancellation.ThrowIfCancellationRequested();
            Progress progress = _ => cancellation.IsCancellationRequested ? 1 : 0;
            try
            {
                Check(sqlite3_open_v2(path, out db, query ? ReadOnly : ReadWrite | Create, 0));
                Check(sqlite3_busy_timeout(db, 1000));
                sqlite3_limit(db, 0, MaxBytes); // SQLITE_LIMIT_LENGTH
                sqlite3_limit(db, 9, 256); // SQLITE_LIMIT_VARIABLE_NUMBER
                if (cancellation.CanBeCanceled)
                    sqlite3_progress_handler(db, 1000, progress, 0);
                RunStatement("PRAGMA foreign_keys = ON", []);
                RunStatement("PRAGMA trusted_schema = OFF", []);
                if (!query)
                    RunStatement("BEGIN IMMEDIATE", []);
                Check(sqlite3_set_authorizer(db, Authorize, 0));
                if (!batch)
                {
                    var rows = RunStatement(args[1], Parameters(args[2]), query);
                    if (query)
                        return rows!;
                }
                else
                {
                    int count = 0;
                    foreach (object? item in StandardSequence(args[1]))
                    {
                        if (++count > 1000 || item is not ArrayValue { Values: [var sql, var values] })
                            throw new FormatException("Expected up to 1000 sqlite.statement entries.");
                        RunStatement(sql, Parameters(values));
                    }
                    if (count == 0)
                        throw new FormatException("Expected at least one sqlite.statement entry.");
                }
                Check(sqlite3_set_authorizer(db, null, 0));
                RunStatement("COMMIT", []);
                return (decimal)sqlite3_total_changes(db);
            }
            finally
            {
                // Every statement is finalized first. Closing rolls back an
                // unfinished transaction, even on cancellation or a bind error.
                if (db != 0)
                    sqlite3_close_v2(db);
                GC.KeepAlive(progress);
            }
        }

        private static IEnumerable<object?> Parameters(object? values) =>
            values is null ? [] : StandardSequence(values);

        private void Check(int code)
        {
            if (code == 0)
                return;
            cancellation.ThrowIfCancellationRequested();
            if (code == 23) // SQLITE_AUTH
                throw new FormatException("SQLite rejected transaction control, a PRAGMA or an attached database.");
            string? detail = db == 0 ? null : Marshal.PtrToStringUTF8(sqlite3_errmsg(db));
            throw new FormatException($"SQLite error {code}: {detail ?? "Cannot open database"}");
        }

        private ListValue? RunStatement(object? source, IEnumerable<object?> values, bool query = false)
        {
            cancellation.ThrowIfCancellationRequested();
            if (source is not string sql || sql.Contains('\0') || StrictUtf8.GetByteCount(sql) > 65536)
                throw new FormatException("Expected SQL text of at most 64 KiB without NUL.");
            nint utf8 = Marshal.StringToCoTaskMemUTF8(sql);
            nint statement = 0;
            try
            {
                Check(sqlite3_prepare_v2(db, utf8, -1, out statement, out nint tail));
                if (statement == 0 || !string.IsNullOrWhiteSpace(Marshal.PtrToStringUTF8(tail)))
                    throw new FormatException("Expected exactly one SQL statement.");
                int count = sqlite3_bind_parameter_count(statement);
                int position = 0, budget = MaxBytes;
                foreach (object? value in values)
                {
                    if (++position > count)
                        break;
                    if (sqlite3_bind_parameter_name(statement, position) != 0)
                        throw new FormatException("Use anonymous ? placeholders.");
                    Bind(statement, position, value, ref budget);
                }
                if (position != count)
                    throw new FormatException($"Expected {count} bound values.");
                if (query)
                {
                    if (sqlite3_stmt_readonly(statement) == 0 || sqlite3_column_count(statement) == 0)
                        throw new FormatException("query requires a read-only statement returning rows.");
                    return ReadRows(statement);
                }
                if (sqlite3_column_count(statement) != 0)
                    throw new FormatException("Statements returning rows require query.");
                int code = sqlite3_step(statement);
                if (code != Done)
                    Check(code);
                return null;
            }
            finally
            {
                if (statement != 0)
                    sqlite3_finalize(statement);
                Marshal.FreeCoTaskMem(utf8);
            }
        }

        private void Bind(nint statement, int position, object? value, ref int budget)
        {
            switch (value)
            {
                case null:
                    Check(sqlite3_bind_null(statement, position));
                    break;
                case bool flag:
                    Check(sqlite3_bind_int64(statement, position, flag ? 1 : 0));
                    break;
                case decimal number when decimal.Truncate(number) == number:
                    Check(sqlite3_bind_int64(statement, position, (long)number));
                    break;
                case decimal number:
                    Check(sqlite3_bind_double(statement, position, (double)number));
                    break;
                case string text:
                    int bytes = StrictUtf8.GetByteCount(text);
                    if ((budget -= bytes) < 0)
                        throw new FormatException("Bound text exceeds 4 MiB.");
                    // SQLITE_TRANSIENT (-1) copies the buffer before P/Invoke returns.
                    Check(sqlite3_bind_text(statement, position, StrictUtf8.GetBytes(text + '\0'), bytes, -1));
                    break;
                default:
                    throw new FormatException("Bind only strings, numbers, booleans or null.");
            }
        }

        private ListValue ReadRows(nint statement)
        {
            var rows = new ListValue();
            int remaining = MaxBytes;
            string[]? names = null;
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                int code = sqlite3_step(statement);
                if (code != Row && code != Done)
                    Check(code);
                // The first step may recompile after another connection changes the schema.
                names ??= ColumnNames(statement);
                if (code == Done)
                    return rows;
                if (rows.Count >= 10000 || (rows.Count + 1) * names.Length > 100000)
                    throw new FormatException("Too many query results. Use LIMIT or select fewer columns.");
                var row = new DictionaryValue();
                for (int i = 0; i < names.Length; i++)
                {
                    row[names[i]] = sqlite3_column_type(statement, i) switch
                    {
                        1 => (decimal)sqlite3_column_int64(statement, i),
                        2 => (decimal)sqlite3_column_double(statement, i),
                        3 => ReadText(statement, i, ref remaining),
                        5 => null,
                        _ => throw new FormatException("BLOB columns require conversion, for example hex(data)."),
                    };
                }
                rows.Add(row);
            }
        }

        private static string[] ColumnNames(nint statement)
        {
            var names = new string[sqlite3_column_count(statement)];
            var used = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < names.Length; i++)
            {
                string? name = Marshal.PtrToStringUTF8(sqlite3_column_name(statement, i));
                if (string.IsNullOrEmpty(name) || !used.Add(name))
                    throw new FormatException("Use AS to provide distinct, nonempty column names.");
                names[i] = name;
            }
            return names;
        }

        private static string ReadText(nint statement, int index, ref int budget)
        {
            nint pointer = sqlite3_column_text(statement, index);
            int length = sqlite3_column_bytes(statement, index);
            if (pointer == 0 || (budget -= length) < 0)
                throw new FormatException("Cannot read query text within 4 MiB.");
            byte[] bytes = new byte[length];
            Marshal.Copy(pointer, bytes, 0, length);
            return StrictUtf8.GetString(bytes);
        }
    }
}
