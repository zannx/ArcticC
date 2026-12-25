using System.Runtime.InteropServices;

namespace ArcticC.Runtime;

// Keep native addresses private to the hosted runtime. Load SQLite lazily so other
// ArcticC programs do not need a database library installed.
internal static class SqliteNative
{
    private const string Library = "ArcticC.SystemSqlite";
    private const CallingConvention Cdecl = CallingConvention.Cdecl;

    static SqliteNative()
    {
        var library = new Lazy<nint>(() =>
        {
            string path = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "winsqlite3.dll")
                : OperatingSystem.IsLinux() ? "libsqlite3.so.0"
                : OperatingSystem.IsMacOS() ? "/usr/lib/libsqlite3.dylib"
                : throw new PlatformNotSupportedException("No system SQLite provider for this platform.");
            return NativeLibrary.Load(path);
        });
        NativeLibrary.SetDllImportResolver(typeof(SqliteNative).Assembly,
            (name, _, _) => name == Library ? library.Value : 0);
    }

    [UnmanagedFunctionPointer(Cdecl)]
    internal delegate int Authorizer(nint context, int action, nint arg1, nint arg2, nint db, nint trigger);
    [UnmanagedFunctionPointer(Cdecl)]
    internal delegate int Progress(nint context);

    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint db, int flags, nint vfs);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_close_v2(nint db);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern nint sqlite3_errmsg(nint db);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_limit(nint db, int id, int value);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_busy_timeout(nint db, int milliseconds);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern void sqlite3_progress_handler(nint db, int interval, Progress callback, nint context);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_set_authorizer(nint db, Authorizer? callback, nint context);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_total_changes(nint db);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_prepare_v2(nint db, nint sql, int bytes, out nint stmt, out nint tail);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_finalize(nint stmt);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_stmt_readonly(nint stmt);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_step(nint stmt);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_bind_parameter_count(nint stmt);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern nint sqlite3_bind_parameter_name(nint stmt, int position);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_bind_null(nint stmt, int position);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_bind_int64(nint stmt, int position, long value);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_bind_double(nint stmt, int position, double value);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_bind_text(nint stmt, int position, byte[] text, int bytes, nint destructor);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_column_count(nint stmt);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern nint sqlite3_column_name(nint stmt, int column);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_column_type(nint stmt, int column);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern long sqlite3_column_int64(nint stmt, int column);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern double sqlite3_column_double(nint stmt, int column);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern nint sqlite3_column_text(nint stmt, int column);
    [DllImport(Library, CallingConvention = Cdecl)]
    internal static extern int sqlite3_column_bytes(nint stmt, int column);
}
