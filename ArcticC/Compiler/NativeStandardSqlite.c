/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

/* Hosted std:sqlite. Release hosts link SQLite into the executable.
 * Connections and statements are private to a single standard-library call. */
#ifndef _WIN32
#include <strings.h>
#endif

#ifdef ARCTICC_STATIC_SQLITE
#include "sqlite3.h"
#else
typedef struct sqlite3 sqlite3;
typedef struct sqlite3_stmt sqlite3_stmt;
#ifdef _WIN32
typedef FARPROC AcSqliteSymbol;
#define AC_SQLITE_LOOKUP(name) GetProcAddress(library, name)
#else
#include <dlfcn.h>
typedef void *AcSqliteSymbol;
#define AC_SQLITE_LOOKUP(name) dlsym(library, name)
#endif
#endif

typedef int (*AcSqliteAuthorizer)(void *, int, const char *, const char *, const char *, const char *);

#define AC_SQLITE_FUNCTIONS(X) \
    X(int, open_v2, (const char *, sqlite3 **, int, const char *)) \
    X(int, close_v2, (sqlite3 *)) \
    X(const char *, errmsg, (sqlite3 *)) \
    X(void, progress_handler, (sqlite3 *, int, int (*)(void *), void *)) \
    X(int, busy_timeout, (sqlite3 *, int)) \
    X(int, limit, (sqlite3 *, int, int)) \
    X(int, set_authorizer, (sqlite3 *, AcSqliteAuthorizer, void *)) \
    X(int, total_changes, (sqlite3 *)) \
    X(int, prepare_v2, (sqlite3 *, const char *, int, sqlite3_stmt **, const char **)) \
    X(int, finalize, (sqlite3_stmt *)) \
    X(int, stmt_readonly, (sqlite3_stmt *)) \
    X(int, step, (sqlite3_stmt *)) \
    X(int, bind_parameter_count, (sqlite3_stmt *)) \
    X(const char *, bind_parameter_name, (sqlite3_stmt *, int)) \
    X(int, bind_null, (sqlite3_stmt *, int)) \
    X(int, bind_int64, (sqlite3_stmt *, int, long long)) \
    X(int, bind_double, (sqlite3_stmt *, int, double)) \
    X(int, bind_text, (sqlite3_stmt *, int, const char *, int, void (*)(void *))) \
    X(int, column_count, (sqlite3_stmt *)) \
    X(const char *, column_name, (sqlite3_stmt *, int)) \
    X(int, column_type, (sqlite3_stmt *, int)) \
    X(long long, column_int64, (sqlite3_stmt *, int)) \
    X(double, column_double, (sqlite3_stmt *, int)) \
    X(const unsigned char *, column_text, (sqlite3_stmt *, int)) \
    X(int, column_bytes, (sqlite3_stmt *, int))

#define AC_SQLITE_FIELD(result, name, args) result (*name) args;
typedef struct {
    AC_SQLITE_FUNCTIONS(AC_SQLITE_FIELD)
} AcSqliteApi;
#undef AC_SQLITE_FIELD

#ifdef ARCTICC_STATIC_SQLITE
#define AC_SQLITE_LINK(result, name, args) .name = sqlite3_##name,
static const AcSqliteApi ac_sqlite = {
    AC_SQLITE_FUNCTIONS(AC_SQLITE_LINK)
};
#undef AC_SQLITE_LINK
#else
static AcSqliteApi ac_sqlite;

static int ac_sqlite_load(void)
{
#ifdef _WIN32
    HMODULE library = LoadLibraryExW(L"winsqlite3.dll", NULL, LOAD_LIBRARY_SEARCH_SYSTEM32);
#else
    void *library = dlopen("libsqlite3.so.0", RTLD_NOW | RTLD_LOCAL);
#endif
    if (library == NULL)
        return 0;

    /* Keep this reference for the lifetime of the process. */
#define AC_SQLITE_RESOLVE(result, name, args) do { \
        AcSqliteSymbol address = AC_SQLITE_LOOKUP("sqlite3_" #name); \
        if (address == NULL) \
            return 0; \
        memcpy(&ac_sqlite.name, &address, sizeof(address)); \
    } while (0);
    AC_SQLITE_FUNCTIONS(AC_SQLITE_RESOLVE)
#undef AC_SQLITE_RESOLVE
#undef AC_SQLITE_LOOKUP
    return 1;
}

static int ac_sqlite_available(void)
{
    static int loaded = -1;
#ifdef ARCTICC_ENABLE_WORKERS
    static atomic_flag loading = ATOMIC_FLAG_INIT;
    ac_wait_turn(&loading);
#endif
    if (loaded < 0)
        loaded = ac_sqlite_load();
#ifdef ARCTICC_ENABLE_WORKERS
    atomic_flag_clear_explicit(&loading, memory_order_release);
#endif
    return loaded;
}
#endif
#undef AC_SQLITE_FUNCTIONS

enum {
    AC_SQLITE_READONLY = 1, AC_SQLITE_READWRITE = 2, AC_SQLITE_CREATE = 4,
    AC_SQLITE_AUTH = 23, AC_SQLITE_ROW = 100, AC_SQLITE_DONE = 101,
    AC_SQLITE_BYTES = 4 * 1024 * 1024
};

typedef struct {
    sqlite3 *db;
    AcSpan span;
    char diagnostic[512];
} AcSqliteSession;

static int ac_sqlite_authorize(void *context, int action, const char *first, const char *second,
    const char *database, const char *trigger)
{
    (void)context; (void)first; (void)second; (void)database; (void)trigger;
    /* Deny PRAGMA, TRANSACTION, ATTACH, DETACH and SAVEPOINT. */
    return action == 19 || action == 22 || action == 24 || action == 25 || action == 32;
}

#ifdef ARCTICC_HOSTED_WEB
static int ac_sqlite_cancelled(void *context)
{
    (void)context;
    return ac_web_deadline && !ac_network_remaining(ac_web_deadline);
}
#endif

static const char *ac_sqlite_error(AcSqliteSession *session, int code)
{
    if (code == AC_SQLITE_AUTH)
        return "SQLite rejected transaction control, a PRAGMA or an attached database.";
    const char *detail = session->db ? ac_sqlite.errmsg(session->db) : "Cannot open database";
    snprintf(session->diagnostic, sizeof(session->diagnostic), "SQLite error %d: %s", code, detail);
    if (!ac_fs_utf8_valid((const unsigned char *)session->diagnostic, strlen(session->diagnostic)))
        snprintf(session->diagnostic, sizeof(session->diagnostic), "SQLite error %d", code);
    return session->diagnostic;
}

/* The path and SQL have passed UTF-8 validation. Match String.IsNullOrWhiteSpace
 * for the database name and for the unconsumed SQL after a semicolon. */
static int ac_sqlite_blank(const char *text, size_t length)
{
    const unsigned char *next = (const unsigned char *)text;
    const unsigned char *end = next + length;
    while (next < end) {
        uint32_t c = ac_std_regex_decode(&next);
        if (!((c >= 9 && c <= 13) || c == 32 || c == 0x85 || c == 0xa0 || c == 0x1680 ||
              (c >= 0x2000 && c <= 0x200a) || c == 0x2028 || c == 0x2029 || c == 0x202f ||
              c == 0x205f || c == 0x3000))
            return 0;
    }
    return 1;
}

static int ac_sqlite_path_valid(AcValue path)
{
    if (path.kind != AC_VALUE_TEXT || path.as.text.is_char || ac_fs_path_error(path.as.text))
        return 0;
    AcText text = path.as.text;
    if (ac_sqlite_blank(text.bytes, text.length) ||
        (text.length == 8 && memcmp(text.bytes, ":memory:", 8) == 0))
        return 0;
#ifdef _WIN32
    return text.length < 5 || _strnicmp(text.bytes, "file:", 5) != 0;
#else
    return text.length < 5 || strncasecmp(text.bytes, "file:", 5) != 0;
#endif
}

static int ac_sqlite_sequence(AcValue value, const AcValue **items, size_t *count)
{
    if (value.kind == AC_VALUE_ARRAY) {
        *items = value.as.array->values;
        *count = value.as.array->count;
    } else if (value.kind == AC_VALUE_LIST) {
        *items = value.as.list->values;
        *count = value.as.list->count;
    } else {
        return 0;
    }
    return 1;
}

static const char *ac_sqlite_bind(AcSqliteSession *session, sqlite3_stmt *statement, AcValue parameters)
{
    const AcValue *values = NULL;
    size_t count = 0, remaining = AC_SQLITE_BYTES;
    if (parameters.kind != AC_VALUE_NULL && !ac_sqlite_sequence(parameters, &values, &count))
        return "Expected an array or list.";
    int expected = ac_sqlite.bind_parameter_count(statement);
    if (count != (size_t)expected) {
        snprintf(session->diagnostic, sizeof(session->diagnostic), "Expected %d bound values.", expected);
        return session->diagnostic;
    }
    for (int i = 1; i <= expected; i++) {
        if (ac_sqlite.bind_parameter_name(statement, i) != NULL)
            return "Use anonymous ? placeholders.";
        AcValue value = values[i - 1];
        int code;
        if (value.kind == AC_VALUE_NULL) {
            code = ac_sqlite.bind_null(statement, i);
        } else if (value.kind == AC_VALUE_BOOL) {
            code = ac_sqlite.bind_int64(statement, i, value.as.boolean);
        } else if (value.kind == AC_VALUE_NUMBER) {
            long double number = ac_number_value(&value);
            if (!isfinite(number) || number < -0x1p63L || number >= 0x1p63L)
                return "SQLite integers must fit a signed 64-bit value.";
            code = truncl(number) == number
                ? ac_sqlite.bind_int64(statement, i, (long long)number)
                : ac_sqlite.bind_double(statement, i, (double)number);
        } else if (value.kind == AC_VALUE_TEXT && !value.as.text.is_char) {
            AcText text = value.as.text;
            if (text.length > remaining)
                return "Bound text exceeds 4 MiB.";
            if (!ac_fs_utf8_valid((const unsigned char *)text.bytes, text.length))
                return "Bound text must be valid UTF-8.";
            remaining -= text.length;
            /* No GC safe point occurs before finalize. A non-null empty string
             * keeps SQLite from treating it as SQL NULL. */
            code = ac_sqlite.bind_text(statement, i, text.length ? text.bytes : "", (int)text.length, NULL);
        } else {
            return "Bind only strings, numbers, booleans or null.";
        }
        if (code)
            return ac_sqlite_error(session, code);
    }
    return NULL;
}

static const char *ac_sqlite_column(sqlite3_stmt *statement, int index, int *remaining, AcValue *value, AcSpan span)
{
    switch (ac_sqlite.column_type(statement, index)) {
    case 1: /* INTEGER */
        *value = ac_num(ac_sqlite.column_int64(statement, index));
        break;
    case 2: { /* REAL */
        double number = ac_sqlite.column_double(statement, index);
        if (!isfinite(number) || fabs(number) >= 0x1p96)
            return "SQLite REAL is outside the decimal range.";
        /* Match the interpreter's conversion from double to decimal. */
        char text[64];
        snprintf(text, sizeof(text), fabs(number) < 1e-14 ? "%.28f" : "%.15g", number);
        *value = ac_num(strtold(text, NULL));
        break;
    }
    case 3: { /* TEXT */
        const unsigned char *text = ac_sqlite.column_text(statement, index);
        int length = ac_sqlite.column_bytes(statement, index);
        if (text == NULL || length > *remaining)
            return "Cannot read query text within 4 MiB.";
        if (!ac_fs_utf8_valid(text, (size_t)length))
            return "Query text must be valid UTF-8.";
        *remaining -= length;
        *value = ac_copy_input_text(text, (size_t)length, span);
        break;
    }
    case 5: /* NULL */
        *value = ac_null();
        break;
    default:
        return "BLOB columns require conversion, for example hex(data).";
    }
    return NULL;
}

static const char *ac_sqlite_rows(AcSqliteSession *session, sqlite3_stmt *statement, AcValue *result)
{
    if (!ac_sqlite.stmt_readonly(statement) || !ac_sqlite.column_count(statement))
        return "query requires a read-only statement returning rows.";

    /* The first step can recompile a statement after a schema change. Check
     * names on the current schema, including when there are zero rows. */
    int code = ac_sqlite.step(statement);
    if (code != AC_SQLITE_ROW && code != AC_SQLITE_DONE)
        return ac_sqlite_error(session, code);
    int columns = ac_sqlite.column_count(statement);
    AcSpan span = session->span;
    AcValue names = ac_list_new(span), seen = ac_dict_new(span);
    for (int i = 0; i < columns; i++) {
        const char *name = ac_sqlite.column_name(statement, i);
        if (!name || !*name || !ac_fs_utf8_valid((const unsigned char *)name, strlen(name)))
            return "Use AS to provide distinct, nonempty column names.";
        AcValue key = ac_copy_input_text(name, strlen(name), span);
        if (ac_dict_has(seen, key, span).as.boolean)
            return "Use AS to provide distinct, nonempty column names.";
        ac_dict_set(seen.as.dict, key, ac_null(), span);
        ac_list_push(names, key, span);
    }
    AcValue rows = ac_list_new(span);
    int remaining = AC_SQLITE_BYTES;
    while (code == AC_SQLITE_ROW) {
        size_t count = rows.as.list->count;
        if (count >= 10000 || (count + 1) * (size_t)columns > 100000)
            return "Too many query results. Use LIMIT or select fewer columns.";
        AcValue row = ac_dict_new(span);
        for (int i = 0; i < columns; i++) {
            AcValue value;
            const char *error = ac_sqlite_column(statement, i, &remaining, &value, span);
            if (error)
                return error;
            ac_dict_set(row.as.dict, names.as.list->values[i], value, span);
        }
        ac_list_push(rows, row, span);
        code = ac_sqlite.step(statement);
    }
    if (code != AC_SQLITE_DONE)
        return ac_sqlite_error(session, code);
    *result = rows;
    return NULL;
}

static const char *ac_sqlite_statement(AcSqliteSession *session, AcValue source, AcValue parameters, AcValue *rows)
{
#ifdef ARCTICC_HOSTED_WEB
    if (ac_sqlite_cancelled(NULL))
        return "Web handler timed out.";
#endif
    if (source.kind != AC_VALUE_TEXT || source.as.text.is_char)
        return "Expected SQL text of at most 64 KiB without NUL.";
    AcText sql = source.as.text;
    if (!sql.length)
        return "Expected exactly one SQL statement.";
    if (sql.length > 65536 || !ac_fs_utf8_valid((const unsigned char *)sql.bytes, sql.length) ||
        memchr(sql.bytes, '\0', sql.length))
        return "Expected SQL text of at most 64 KiB without NUL.";

    sqlite3_stmt *statement = NULL;
    const char *tail = NULL;
    const char *error = NULL;
    int code = ac_sqlite.prepare_v2(session->db, sql.bytes, (int)sql.length, &statement, &tail);
    if (code)
        error = ac_sqlite_error(session, code);
    else if (!statement || !ac_sqlite_blank(tail, (size_t)(sql.bytes + sql.length - tail)))
        error = "Expected exactly one SQL statement.";
    else
        error = ac_sqlite_bind(session, statement, parameters);
    if (!error) {
        if (rows)
            error = ac_sqlite_rows(session, statement, rows);
        else if (ac_sqlite.column_count(statement))
            error = "Statements returning rows require query.";
        else if ((code = ac_sqlite.step(statement)) != AC_SQLITE_DONE)
            error = ac_sqlite_error(session, code);
    }
    ac_sqlite.finalize(statement);
    return error;
}

static const char *ac_sqlite_control(AcSqliteSession *session, const char *sql)
{
    return ac_sqlite_statement(session, ac_text(sql, strlen(sql), 0), ac_null(), NULL);
}

static const char *ac_sqlite_batch(AcSqliteSession *session, AcValue batch)
{
    const AcValue *items;
    size_t count;
    if (!ac_sqlite_sequence(batch, &items, &count))
        return "Expected an array or list.";
    if (!count)
        return "Expected at least one sqlite.statement entry.";
    if (count > 1000)
        return "Expected up to 1000 sqlite.statement entries.";
    for (size_t i = 0; i < count; i++) {
        if (items[i].kind != AC_VALUE_ARRAY || items[i].as.array->count != 2)
            return "Expected up to 1000 sqlite.statement entries.";
        const AcValue *entry = items[i].as.array->values;
        const char *error = ac_sqlite_statement(session, entry[0], entry[1], NULL);
        if (error)
            return error;
    }
    return NULL;
}

static const char *ac_sqlite_run(AcSqliteSession *session, AcArray *args, int query, int batch, AcValue *result)
{
    if (!ac_sqlite_path_valid(args->values[0]))
        return "Expected a database file path.";
#ifndef ARCTICC_STATIC_SQLITE
    if (!ac_sqlite_available())
        return "The system SQLite library is missing or incompatible.";
#endif

    AcText path = args->values[0].as.text;
    AcValue terminated = ac_copy_input_text(path.bytes, path.length, session->span);
    int flags = query ? AC_SQLITE_READONLY : AC_SQLITE_READWRITE | AC_SQLITE_CREATE;
    int code = ac_sqlite.open_v2(terminated.as.text.bytes, &session->db, flags, NULL);
    if (code)
        return ac_sqlite_error(session, code);
    int timeout = 1000;
#ifdef ARCTICC_HOSTED_WEB
    if (ac_web_deadline) {
        int remaining = ac_network_remaining(ac_web_deadline);
        if (remaining < timeout)
            timeout = remaining;
        ac_sqlite.progress_handler(session->db, 1000, ac_sqlite_cancelled, NULL);
    }
#endif
    code = ac_sqlite.busy_timeout(session->db, timeout);
    if (code)
        return ac_sqlite_error(session, code);
    ac_sqlite.limit(session->db, 0, AC_SQLITE_BYTES); /* SQLITE_LIMIT_LENGTH */
    ac_sqlite.limit(session->db, 9, 256);             /* SQLITE_LIMIT_VARIABLE_NUMBER */

    const char *error = ac_sqlite_control(session, "PRAGMA foreign_keys = ON");
    if (!error)
        error = ac_sqlite_control(session, "PRAGMA trusted_schema = OFF");
    if (!error && !query)
        error = ac_sqlite_control(session, "BEGIN IMMEDIATE");
    if (error)
        return error;

    code = ac_sqlite.set_authorizer(session->db, ac_sqlite_authorize, NULL);
    if (code)
        return ac_sqlite_error(session, code);
    if (query)
        return ac_sqlite_statement(session, args->values[1], args->values[2], result);
    error = batch ? ac_sqlite_batch(session, args->values[1])
                  : ac_sqlite_statement(session, args->values[1], args->values[2], NULL);
    if (error)
        return error;
    code = ac_sqlite.set_authorizer(session->db, NULL, NULL);
    if (code)
        return ac_sqlite_error(session, code);
    error = ac_sqlite_control(session, "COMMIT");
    if (!error)
        *result = ac_int(ac_sqlite.total_changes(session->db));
    return error;
}

static AcValue ac_standard_sqlite(const char *operation, AcArray *args, AcSpan span)
{
    int batch = !strcmp(operation, "sqlite.transaction") || !strcmp(operation, "sqlite.tryTransaction");
    int query = !strcmp(operation, "sqlite.query") || !strcmp(operation, "sqlite.tryQuery");
    if (!batch && !query && strcmp(operation, "sqlite.execute") && strcmp(operation, "sqlite.tryExecute"))
        ac_fail(span, "Unknown standard library operation '%s'.", operation);
    ac_std_arity(operation, args, batch ? 2 : 3, span);
    AcSqliteSession session = { .span = span };
    AcValue result = ac_null();
    const char *error = ac_sqlite_run(&session, args, query, batch, &result);
    /* All statements are finalized before closing. A failed operation
     * therefore rolls back before either kind of diagnostic is returned. */
    if (session.db)
        ac_sqlite.close_v2(session.db);
#ifdef ARCTICC_HOSTED_WEB
    if (ac_sqlite_cancelled(NULL))
        ac_fail(span, "Web handler timed out.");
#endif
    if (!strncmp(operation, "sqlite.try", 10)) {
        AcValue parts[] = { ac_bool(!error), result,
            error ? ac_copy_input_text(error, strlen(error), span) : ac_null() };
        return ac_array(parts, 3, span);
    }
    if (error)
        ac_fail(span, "%s: %s", operation, error);
    return result;
}
