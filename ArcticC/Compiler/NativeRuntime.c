/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

#define __USE_MINGW_ANSI_STDIO 1
#ifndef _WIN32
#define _POSIX_C_SOURCE 200809L
#endif

#include <limits.h>
#include <stddef.h>
#include <stdint.h>
#ifndef ARCTICC_MODULE_UNIT
#include <errno.h>
#include <math.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <wchar.h>

#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <fcntl.h>
#include <io.h>
#endif
#endif

#define AC_MAX_CALL_DEPTH 256
#define AC_NUMBER_DIGITS 18
#define AC_NO_VARIABLE_SLOT SIZE_MAX

#if defined(ARCTICC_HOSTED) && defined(ARCTICC_ENABLE_HTTP)
#define ARCTICC_HOSTED_WEB 1
#endif

typedef struct AcScope AcScope;
typedef struct AcArray AcArray;
typedef struct AcObject AcObject;
typedef struct AcModule AcModule;
typedef struct AcType AcType;
typedef struct AcList AcList;
typedef struct AcDict AcDict;
typedef struct AcAllocation AcAllocation;

typedef enum {
    AC_HEAP_TEXT,
    AC_HEAP_ARRAY,
    AC_HEAP_OBJECT,
    AC_HEAP_LIST,
    AC_HEAP_DICT
} AcHeapKind;

#ifdef _WIN32
typedef wchar_t AcArgumentChar;
#else
typedef char AcArgumentChar;
#endif

typedef enum {
    AC_VALUE_NULL,
    AC_VALUE_NUMBER,
    AC_VALUE_BOOL,
    AC_VALUE_TEXT,
    AC_VALUE_ARRAY,
    AC_VALUE_OBJECT,
    AC_VALUE_MODULE,
    AC_VALUE_LIST,
    AC_VALUE_DICT
} AcValueKind;

typedef struct {
    const char *bytes;
    size_t length;
    int is_char;
} AcText;

typedef struct {
    AcValueKind kind;
    int is_integer; /* Selects the payload for AC_VALUE_NUMBER. */
    AcAllocation *allocation;
    union {
        long double number;
        int32_t integer;
        int boolean;
        AcText text;
        AcArray *array;
        AcObject *object;
        AcModule *module;
        AcList *list;
        AcDict *dict;
    } as;
} AcValue;

typedef struct AcRootFrame {
    struct AcRootFrame *previous;
    AcScope *scope;
    AcValue *slots;
    size_t slot_count;
#ifdef ARCTICC_HOSTED_WEB
    void *calls; /* Also release prepared calls on a handler error. */
#endif
} AcRootFrame;

typedef struct {
    const char *file;
    int line;
    int column;
} AcSpan;

typedef enum {
    AC_NEXT,
    AC_BREAK,
    AC_CONTINUE,
    AC_FALLTHROUGH,
    AC_RETURN
} AcFlowKind;

typedef struct {
    AcFlowKind kind;
    AcValue value;
} AcFlow;

/* The packaged host shares the normal closure, module and worker machinery.
 * Its immutable block and literal tables live as long as the loaded image. */
#ifdef ARCTICC_HOSTED
typedef const struct AcHostedBlock *AcBlock;
typedef const AcValue *AcDefaults;
static AcFlow ac_execute(AcBlock block, AcScope *scope, int call_depth);
#define AC_DEFAULT_AT(function, index) ((function)->default_value[(index) - (function)->required])
#else
typedef AcFlow (*AcBlock)(AcScope *, int call_depth);
typedef AcValue (*AcDefaults)(size_t);
#define ac_execute(block, scope, depth) ((block)((scope), (depth)))
#define AC_DEFAULT_AT(function, index) ((function)->default_value(index))
#endif

typedef struct AcFunction AcFunction;

typedef enum {
    AC_CALL_USER,
    AC_CALL_PRINT,
    AC_CALL_ABS,
    AC_CALL_FLOOR,
    AC_CALL_SIN,
    AC_CALL_COS,
    AC_CALL_SQRT,
    AC_CALL_POW,
    AC_CALL_SLEEP,
    AC_CALL_LEN,
    AC_CALL_LIST,
    AC_CALL_PUSH,
    AC_CALL_POP,
    AC_CALL_DICT,
    AC_CALL_HAS,
    AC_CALL_REMOVE,
    AC_CALL_KEYS,
    AC_CALL_ASSERT,
    AC_CALL_READ,
    AC_CALL_ARGS,
    AC_CALL_STRING_TRIM,
    AC_CALL_STRING_SPLIT,
    AC_CALL_STRING_PARSE_NUMBER,
    AC_CALL_FS_READ,
    AC_CALL_FS_WRITE,
    AC_CALL_STANDARD_LIBRARY,
    AC_CALL_TYPE
} AcCallableKind;

typedef struct {
    AcCallableKind kind;
    const AcFunction *function;
    const AcType *type;
    const char *name;
    size_t arity;
    const char *const *labels;
} AcCallable;

typedef struct {
    const char *name;
    AcValue value;
} AcVariable;

struct AcFunction {
    const char *name;
    const char *const *parameters;
    size_t required;
    AcDefaults default_value;
    size_t parameter_count;
    size_t variable_count;
    AcBlock body;
    AcScope *closure;
    AcSpan span;
    int is_exported;
};

struct AcType {
    const char *name;
    const char *const *fields;
    size_t field_count;
    AcSpan span;
    int is_exported;
};

struct AcArray {
    size_t count;
    AcValue values[];
};

struct AcObject {
    const char *type_name;
    const char *const *field_names;
    size_t field_count;
    AcValue fields[];
};

struct AcScope {
    AcScope *parent;
    AcVariable *variables;
    size_t variable_count;
    AcFunction *functions;
    size_t function_count;
    size_t function_capacity;
    AcType *types;
    size_t type_count;
    size_t type_capacity;
};

struct AcModule {
    const char *key;
    AcScope scope;
    int state;
    int has_explicit_exports;
};

/* Borrowed only for a read-only loop with no calls, allocations or resizes.
 * The owning variable remains a GC root throughout the loop. */
typedef struct {
    const AcValue *values;
    int32_t count;
} AcIntegerSequence;

typedef enum {
    AC_BINARY_EQUAL,
    AC_BINARY_NOT_EQUAL,
    AC_BINARY_XOR,
    AC_BINARY_LESS,
    AC_BINARY_LESS_EQUAL,
    AC_BINARY_GREATER,
    AC_BINARY_GREATER_EQUAL,
    AC_BINARY_ADD,
    AC_BINARY_SUBTRACT,
    AC_BINARY_MULTIPLY,
    AC_BINARY_DIVIDE,
    AC_BINARY_REMAINDER
} AcBinaryOperator;

/* Only this interface crosses translation units in an incremental build.
 * The runtime and all its mutable state live in a single object. Ordinary
 * builds keep internal linkage and the existing inlining opportunities. */
#ifdef ARCTICC_INCREMENTAL
#define AC_API
#define AC_API_INLINE
AcValue ac_null(void);
AcValue ac_int(int32_t integer);
AcValue ac_num(long double number);
AcValue ac_bool(int boolean);
AcValue ac_text(const char *bytes, size_t length, int is_char);
AcFlow ac_next(void);
AcFlow ac_break(void);
AcFlow ac_continue(void);
AcFlow ac_fallthrough(void);
AcFlow ac_return(AcValue value);
_Noreturn void ac_fail(AcSpan span, const char *format, ...);
AcValue ac_get(AcScope *scope, size_t slot, const char *name, AcSpan span);
void ac_assign(AcScope *scope, size_t slot, const char *name, AcValue value, AcSpan span);
void ac_define(AcScope *scope, const char *name, const char *const *parameters, size_t required,
    AcDefaults default_value, size_t count, size_t variable_count, int is_exported, AcBlock body, AcSpan span);
void ac_define_type(AcScope *scope, const char *name, const char *const *fields, size_t count, int is_exported,
    AcSpan span);
AcValue ac_array(const AcValue *elements, size_t count, AcSpan span);
AcValue ac_index_get(AcValue target, AcValue index, AcSpan span);
void ac_check_index_assignment(AcValue target, AcValue index, AcSpan span);
void ac_index_assign(AcValue target, AcValue index, AcValue value, AcSpan span);
AcValue *ac_member_slot(AcValue target, const char *name, AcSpan span);
AcValue ac_member_get(AcValue target, const char *name, AcSpan span);
void ac_load_module(AcScope *scope, const char *key, const char *alias, size_t alias_slot,
    size_t variable_count, int has_explicit_exports, AcBlock body, int call_depth, AcSpan span);
int ac_equal(AcValue left, AcValue right);
AcValue ac_unary(const char *operation, AcValue operand, AcSpan span);
AcValue ac_binary(AcBinaryOperator operation, const AcValue *left, const AcValue *right, AcSpan span);
int ac_truth(AcValue value, const char *context, AcSpan span);
int ac_matches_call(AcScope *scope, const char *name, AcBlock expected);
AcCallable ac_prepare_call(AcScope *scope, const char *name, size_t count, const char *const *labels,
    int call_depth, AcSpan span);
AcCallable ac_prepare_member_call(AcValue target, const char *name, size_t count, const char *const *labels,
    int call_depth, AcSpan span);
AcValue ac_invoke(AcCallable callable, const AcValue *arguments, int call_depth, AcSpan span);
int ac_run(AcBlock entry, size_t variable_count, int argc, AcArgumentChar **argv);
int ac_integer_sequence(const AcVariable *variable, AcIntegerSequence *sequence);
void ac_gc_enter(AcRootFrame *frame, AcScope *scope, AcValue *slots, size_t slot_count);
AcFlow ac_gc_leave(AcRootFrame *frame, AcFlow flow);
void ac_gc_safepoint(AcRootFrame *frame);
#else
#define AC_API static
#define AC_API_INLINE static inline
static _Noreturn void ac_fail(AcSpan span, const char *format, ...);
#endif

#ifndef ARCTICC_MODULE_UNIT
#ifdef ARCTICC_ENABLE_WORKERS
#include <stdatomic.h>
#ifndef _WIN32
#include <sched.h>
#endif
static void ac_wait_turn(atomic_flag *flag)
{
    while (atomic_flag_test_and_set_explicit(flag, memory_order_acquire)) {
#ifdef _WIN32
        SwitchToThread();
#else
        sched_yield();
#endif
    }
}
static atomic_flag ac_printing = ATOMIC_FLAG_INIT;
static atomic_flag ac_fatal = ATOMIC_FLAG_INIT;
#define AC_TLS _Thread_local
static AC_TLS AcScope *ac_entry_scope;
static void ac_workers_finish(void);
static AcValue ac_worker_operation(const char *name, AcArray *args, AcSpan span);
#else
#define AC_TLS
#endif
static AC_TLS AcModule **ac_modules;
static AC_TLS size_t ac_module_count;
static AC_TLS size_t ac_module_capacity;
static AC_TLS AcArray *ac_command_arguments;
static AC_TLS int ac_input_skip_lf;
static AC_TLS int ac_byte_input_at_start;
#ifdef ARCTICC_HOSTED_WEB
static AC_TLS uint64_t ac_web_deadline;
static AC_TLS int ac_web_printing;
static _Noreturn void ac_web_abort(void);
static int ac_network_remaining(uint64_t deadline);
#endif
#ifdef _WIN32
static AC_TLS int ac_stdin_binary;
#endif

static void ac_runtime_cleanup(void);
static void ac_scope_dispose(AcScope *scope);
static AcValue ac_fs_read(AcValue path, AcSpan span);
static AcValue ac_fs_write(AcValue path, AcValue content, AcSpan span);
static AcValue ac_stdlib(AcValue operation, AcValue arguments, AcSpan span);
static void *ac_heap_allocate(size_t size, AcHeapKind kind, AcSpan span);
static AcAllocation *ac_heap_owner(void *payload);
static void ac_heap_account_resize(void *owner, size_t old_bytes, size_t new_bytes, AcSpan span);
static void ac_heap_dispose(void);
static void ac_gc_mark(AcValue value);
static AcValue ac_list_new(AcSpan span);
static AcValue ac_list_push(AcValue target, AcValue value, AcSpan span);
static AcValue ac_list_pop(AcValue target, AcSpan span);
static AcValue ac_dict_new(AcSpan span);
static AcValue ac_dict_has(AcValue target, AcValue key, AcSpan span);
static AcValue ac_dict_remove(AcValue target, AcValue key, AcSpan span);
static AcValue ac_dict_keys(AcValue target, AcSpan span);
static size_t ac_collection_length(AcValue target, AcSpan span);
static AcValue ac_collection_get(AcValue target, AcValue index, AcSpan span);
static void ac_collection_check_assignment(AcValue target, AcValue index, AcSpan span);
static void ac_collection_assign(AcValue target, AcValue index, AcValue value, AcSpan span);
static void ac_list_trace(AcList *list);
static void ac_dict_trace(AcDict *dict);
static void ac_list_dispose(AcList *list);
static void ac_dict_dispose(AcDict *dict);

AC_API AcValue ac_null(void)
{
    AcValue value;
    memset(&value, 0, sizeof(value));
    value.kind = AC_VALUE_NULL;
    return value;
}

AC_API_INLINE AcValue ac_int(int32_t integer)
{
    AcValue value = ac_null();
    value.kind = AC_VALUE_NUMBER;
    value.is_integer = 1;
    value.as.integer = integer;
    return value;
}

AC_API AcValue ac_num(long double number)
{
    AcValue value = ac_null();
    if (number >= (long double)INT32_MIN && number <= (long double)INT32_MAX) {
        int32_t integer = (int32_t)number;
        if ((long double)integer == number && (integer != 0 || !signbit(number)))
            return ac_int(integer);
    }
    value.kind = AC_VALUE_NUMBER;
    value.as.number = number;
    return value;
}

static inline long double ac_number_value(const AcValue *value)
{
    return value->is_integer ? (long double)value->as.integer : value->as.number;
}

AC_API AcValue ac_bool(int boolean)
{
    AcValue value = ac_null();
    value.kind = AC_VALUE_BOOL;
    value.as.boolean = boolean != 0;
    return value;
}

AC_API AcValue ac_text(const char *bytes, size_t length, int is_char)
{
    AcValue value = ac_null();
    value.kind = AC_VALUE_TEXT;
    value.as.text.bytes = bytes;
    value.as.text.length = length;
    value.as.text.is_char = is_char != 0;
    return value;
}

static AcValue ac_owned_text(char *bytes, size_t length)
{
    AcValue value = ac_text(bytes, length, 0);
    value.allocation = ac_heap_owner(bytes);
    return value;
}

static AcValue ac_array_value(AcArray *array)
{
    AcValue value = ac_null();
    value.kind = AC_VALUE_ARRAY;
    value.allocation = ac_heap_owner(array);
    value.as.array = array;
    return value;
}

static AcValue ac_object_value(AcObject *object)
{
    AcValue value = ac_null();
    value.kind = AC_VALUE_OBJECT;
    value.allocation = ac_heap_owner(object);
    value.as.object = object;
    return value;
}

static AcValue ac_module_value(AcModule *module)
{
    AcValue value = ac_null();
    value.kind = AC_VALUE_MODULE;
    value.as.module = module;
    return value;
}

AC_API AcFlow ac_next(void)
{
    AcFlow flow = { AC_NEXT, ac_null() };
    return flow;
}

AC_API AcFlow ac_break(void)
{
    AcFlow flow = { AC_BREAK, ac_null() };
    return flow;
}

AC_API AcFlow ac_continue(void)
{
    AcFlow flow = { AC_CONTINUE, ac_null() };
    return flow;
}

AC_API AcFlow ac_fallthrough(void)
{
    AcFlow flow = { AC_FALLTHROUGH, ac_null() };
    return flow;
}

AC_API AcFlow ac_return(AcValue value)
{
    AcFlow flow = { AC_RETURN, value };
    return flow;
}

static AcSpan ac_runtime_span(void)
{
    AcSpan span = { "<native>", 1, 1 };
    return span;
}

AC_API _Noreturn void ac_fail(AcSpan span, const char *format, ...)
{
    const char *file = span.file != NULL ? span.file : "<native>";
    int line = span.line > 0 ? span.line : 1;
    int column = span.column > 0 ? span.column : 1;
    va_list arguments;

#ifdef ARCTICC_ENABLE_WORKERS
    // Outside a routed handler only the first failing thread reports and exits.
#ifdef ARCTICC_HOSTED_WEB
    if (ac_web_deadline)
        fputs("Web handler: ", stderr);
    else
#endif
        ac_wait_turn(&ac_fatal);
#endif
    (void)fflush(stdout);
    fprintf(stderr, "%s:%d:%d: error: ", file, line, column);
    va_start(arguments, format);
    vfprintf(stderr, format, arguments);
    va_end(arguments);
    fputc('\n', stderr);
    (void)fflush(stderr);
#ifdef ARCTICC_HOSTED_WEB
    if (ac_web_deadline)
        ac_web_abort();
#endif
#ifdef ARCTICC_ENABLE_WORKERS
    _Exit(EXIT_FAILURE);
#else
    ac_runtime_cleanup();
    exit(EXIT_FAILURE);
#endif
}

static void ac_write_stream(FILE *stream, const char *bytes, size_t length)
{
    if (length == 0)
        return;
    if (bytes == NULL)
        ac_fail(ac_runtime_span(), "Cannot write a null text buffer.");

#ifdef _WIN32
    {
        HANDLE output = GetStdHandle(stream == stderr ? STD_ERROR_HANDLE : STD_OUTPUT_HANDLE);
        DWORD mode;
        if (output != NULL && output != INVALID_HANDLE_VALUE && GetConsoleMode(output, &mode)) {
            int wide_length;
            WCHAR *wide;
            int converted;
            size_t offset;

            if (length > (size_t)INT_MAX)
                ac_fail(ac_runtime_span(), "Output value is too large.");

            wide_length = MultiByteToWideChar(
                CP_UTF8, MB_ERR_INVALID_CHARS, bytes, (int)length, NULL, 0);
            if (wide_length <= 0)
                ac_fail(ac_runtime_span(), "Output contains invalid UTF-8.");

            wide = (WCHAR *)malloc((size_t)wide_length * sizeof(WCHAR));
            if (wide == NULL)
                ac_fail(ac_runtime_span(), "Out of memory while writing output.");

            converted = MultiByteToWideChar(
                CP_UTF8, MB_ERR_INVALID_CHARS, bytes, (int)length, wide, wide_length);
            if (converted != wide_length) {
                free(wide);
                ac_fail(ac_runtime_span(), "Could not convert UTF-8 output.");
            }

            offset = 0;
            while (offset < (size_t)wide_length) {
                DWORD chunk = (DWORD)(((size_t)wide_length - offset) > 16384
                    ? 16384
                    : ((size_t)wide_length - offset));
                DWORD written = 0;
                if (!WriteConsoleW(output, wide + offset, chunk, &written, NULL) || written == 0) {
                    free(wide);
                    ac_fail(ac_runtime_span(), "Could not write to the console.");
                }
                offset += written;
            }

            free(wide);
            return;
        }
    }
#endif

    if (fwrite(bytes, 1, length, stream) != length)
        ac_fail(ac_runtime_span(), "Could not write to the output stream.");
}

static void ac_write_stdout(const char *bytes, size_t length)
{
    ac_write_stream(stdout, bytes, length);
}

static size_t ac_format_number(long double number, char *buffer, size_t capacity, AcSpan span)
{
    int length;

    if (!isfinite(number))
        ac_fail(span, "Cannot format a non-finite number.");
    if (number == 0.0L)
        number = 0.0L;
    length = snprintf(buffer, capacity, "%.*Lg", AC_NUMBER_DIGITS, number);
    if (length < 0 || (size_t)length >= capacity)
        ac_fail(span, "Could not format a number.");
    return (size_t)length;
}

static size_t ac_display_length(AcValue value, AcSpan span)
{
    char buffer[128];
    size_t name_length;

    switch (value.kind) {
    case AC_VALUE_NULL:
        return 0;
    case AC_VALUE_BOOL:
        return value.as.boolean ? 4 : 5;
    case AC_VALUE_NUMBER:
        return ac_format_number(ac_number_value(&value), buffer, sizeof(buffer), span);
    case AC_VALUE_TEXT:
        return value.as.text.length;
    case AC_VALUE_ARRAY:
        return 7;
    case AC_VALUE_LIST:
    case AC_VALUE_DICT:
        return 6;
    case AC_VALUE_MODULE:
        return 8;
    case AC_VALUE_OBJECT:
        if (value.as.object == NULL || value.as.object->type_name == NULL)
            ac_fail(span, "Invalid object value.");
        name_length = strlen(value.as.object->type_name);
        if (name_length > SIZE_MAX - 2)
            ac_fail(span, "Runtime text is too large.");
        return name_length + 2;
    default:
        ac_fail(span, "Invalid runtime value.");
    }
}

static size_t ac_append_display(char *destination, AcValue value, AcSpan span)
{
    char buffer[128];
    const char *bytes = NULL;
    size_t length = 0;

    switch (value.kind) {
    case AC_VALUE_NULL:
        return 0;
    case AC_VALUE_BOOL:
        bytes = value.as.boolean ? "true" : "false";
        length = value.as.boolean ? 4 : 5;
        break;
    case AC_VALUE_NUMBER:
        length = ac_format_number(ac_number_value(&value), buffer, sizeof(buffer), span);
        bytes = buffer;
        break;
    case AC_VALUE_TEXT:
        bytes = value.as.text.bytes;
        length = value.as.text.length;
        break;
    case AC_VALUE_ARRAY:
        bytes = "<array>";
        length = 7;
        break;
    case AC_VALUE_LIST:
        bytes = "<list>";
        length = 6;
        break;
    case AC_VALUE_DICT:
        bytes = "<dict>";
        length = 6;
        break;
    case AC_VALUE_MODULE:
        bytes = "<module>";
        length = 8;
        break;
    case AC_VALUE_OBJECT:
        {
            size_t name_length;
            if (value.as.object == NULL || value.as.object->type_name == NULL)
                ac_fail(span, "Invalid object value.");
            name_length = strlen(value.as.object->type_name);
            destination[0] = '<';
            if (name_length != 0)
                memcpy(destination + 1, value.as.object->type_name, name_length);
            destination[name_length + 1] = '>';
            return name_length + 2;
        }
    default:
        ac_fail(span, "Invalid runtime value.");
    }

    if (length != 0) {
        if (bytes == NULL)
            ac_fail(span, "Invalid text value.");
        memcpy(destination, bytes, length);
    }
    return length;
}

static AcValue ac_concat(AcValue left, AcValue right, AcSpan span)
{
    size_t left_length = ac_display_length(left, span);
    size_t right_length = ac_display_length(right, span);
    size_t total;
    char *bytes;
    size_t offset;

    if (left_length > SIZE_MAX - right_length || left_length + right_length == SIZE_MAX)
        ac_fail(span, "Runtime text is too large.");
    total = left_length + right_length;
    bytes = (char *)ac_heap_allocate(total + 1, AC_HEAP_TEXT, span);
    offset = ac_append_display(bytes, left, span);
    offset += ac_append_display(bytes + offset, right, span);
    bytes[offset] = '\0';
    return ac_owned_text(bytes, total);
}

static void ac_print_value(AcValue value)
{
    char buffer[128];
    size_t length;

    switch (value.kind) {
    case AC_VALUE_NULL:
        return;
    case AC_VALUE_BOOL:
        if (value.as.boolean)
            ac_write_stdout("true", 4);
        else
            ac_write_stdout("false", 5);
        return;
    case AC_VALUE_NUMBER:
        length = ac_format_number(ac_number_value(&value), buffer, sizeof(buffer), ac_runtime_span());
        ac_write_stdout(buffer, length);
        return;
    case AC_VALUE_TEXT:
        ac_write_stdout(value.as.text.bytes, value.as.text.length);
        return;
    case AC_VALUE_ARRAY:
        ac_write_stdout("<array>", 7);
        return;
    case AC_VALUE_LIST:
        ac_write_stdout("<list>", 6);
        return;
    case AC_VALUE_DICT:
        ac_write_stdout("<dict>", 6);
        return;
    case AC_VALUE_MODULE:
        ac_write_stdout("<module>", 8);
        return;
    case AC_VALUE_OBJECT:
        if (value.as.object == NULL || value.as.object->type_name == NULL)
            ac_fail(ac_runtime_span(), "Invalid object value.");
        ac_write_stdout("<", 1);
        ac_write_stdout(value.as.object->type_name, strlen(value.as.object->type_name));
        ac_write_stdout(">", 1);
        return;
    default:
        ac_fail(ac_runtime_span(), "Invalid runtime value.");
    }
}

static void ac_scope_init(AcScope *scope, AcScope *parent, size_t variable_count, AcSpan span)
{
    memset(scope, 0, sizeof(*scope));
    scope->parent = parent;
    if (variable_count == 0)
        return;
    if (variable_count > SIZE_MAX / sizeof(*scope->variables))
        ac_fail(span, "Runtime storage is too large.");
    scope->variables = (AcVariable *)calloc(variable_count, sizeof(*scope->variables));
    if (scope->variables == NULL)
        ac_fail(span, "Out of memory.");
    scope->variable_count = variable_count;
}

static void ac_scope_dispose(AcScope *scope)
{
    free(scope->variables);
    free(scope->functions);
    free(scope->types);
    scope->variables = NULL;
    scope->functions = NULL;
    scope->types = NULL;
    scope->variable_count = 0;
    scope->function_count = 0;
    scope->function_capacity = 0;
    scope->type_count = 0;
    scope->type_capacity = 0;
}

static void ac_runtime_cleanup(void)
{
    size_t index;

    for (index = 0; index < ac_module_count; index++) {
        ac_scope_dispose(&ac_modules[index]->scope);
        free(ac_modules[index]);
    }
    free(ac_modules);
    ac_modules = NULL;
    ac_module_count = 0;
    ac_module_capacity = 0;
    ac_command_arguments = NULL;

    ac_heap_dispose();
    ac_input_skip_lf = 0;
    ac_byte_input_at_start = 0;
}

static void ac_reserve(
    void **items,
    size_t *capacity,
    size_t required,
    size_t item_size,
    AcSpan span)
{
    size_t next;
    void *grown;

    if (required <= *capacity)
        return;

    next = *capacity == 0 ? 8 : *capacity;
    while (next < required) {
        if (next > SIZE_MAX / 2)
            ac_fail(span, "Runtime storage is too large.");
        next *= 2;
    }
    if (item_size != 0 && next > SIZE_MAX / item_size)
        ac_fail(span, "Runtime storage is too large.");

    grown = realloc(*items, next * item_size);
    if (grown == NULL)
        ac_fail(span, "Out of memory.");

    *items = grown;
    *capacity = next;
}

static AcValue ac_copy_input_text(const void *bytes, size_t length, AcSpan span)
{
    char *owned;

    if (length == 0)
        return ac_text("", 0, 0);
    if (bytes == NULL || length == SIZE_MAX)
        ac_fail(span, "Input line is too large.");
    owned = (char *)ac_heap_allocate(length + 1, AC_HEAP_TEXT, span);
    memcpy(owned, bytes, length);
    owned[length] = '\0';
    return ac_owned_text(owned, length);
}

static int ac_read_input_byte(AcSpan span, void *temporary)
{
    int character;

    errno = 0;
    character = fgetc(stdin);
    if (character == EOF && ferror(stdin)) {
        int error = errno;
        free(temporary);
        if (error != 0)
            ac_fail(span, "Could not read from standard input: %s.", strerror(error));
        ac_fail(span, "Could not read from standard input.");
    }
    return character;
}

static void ac_append_input_byte(
    unsigned char **buffer,
    size_t *count,
    size_t *capacity,
    int character,
    AcSpan span)
{
    if (*count == SIZE_MAX) {
        free(*buffer);
        ac_fail(span, "Input line is too large.");
    }
    ac_reserve(
        (void **)buffer,
        capacity,
        *count + 1,
        sizeof(**buffer),
        span);
    (*buffer)[(*count)++] = (unsigned char)character;
}

static AcValue ac_read_byte_line(AcSpan span)
{
    unsigned char *buffer = NULL;
    size_t count = 0;
    size_t capacity = 0;
    AcValue result;

    for (;;) {
        int character = ac_read_input_byte(span, buffer);

        if (ac_byte_input_at_start) {
            ac_byte_input_at_start = 0;
            if (character == 0xEF) {
                int second = ac_read_input_byte(span, buffer);
                if (second == EOF) {
                    ac_append_input_byte(&buffer, &count, &capacity, character, span);
                    break;
                }
                if (second == 0xBB) {
                    int third = ac_read_input_byte(span, buffer);
                    if (third == EOF) {
                        ac_append_input_byte(&buffer, &count, &capacity, character, span);
                        ac_append_input_byte(&buffer, &count, &capacity, second, span);
                        break;
                    }
                    if (third == 0xBF)
                        continue;
                    ac_append_input_byte(&buffer, &count, &capacity, character, span);
                    ac_append_input_byte(&buffer, &count, &capacity, second, span);
                    character = third;
                } else {
                    ac_append_input_byte(&buffer, &count, &capacity, character, span);
                    character = second;
                }
            }
        }

        if (character == EOF) {
            if (count == 0) {
                free(buffer);
                return ac_null();
            }
            break;
        }

        if (ac_input_skip_lf) {
            ac_input_skip_lf = 0;
            if (character == '\n')
                continue;
        }
        if (character == '\n')
            break;
        if (character == '\r') {
            ac_input_skip_lf = 1;
            break;
        }

        ac_append_input_byte(&buffer, &count, &capacity, character, span);
    }

    result = ac_copy_input_text(buffer, count, span);
    free(buffer);
    return result;
}

#ifdef _WIN32
static AcValue ac_owned_wide_text(
    const wchar_t *text,
    size_t length,
    const char *context,
    AcSpan span)
{
    char *utf8;
    int utf8_length;
    int converted;

    if (length == 0)
        return ac_text("", 0, 0);
    if (text == NULL || context == NULL || length > (size_t)INT_MAX)
        ac_fail(span, "%s is too large.", context != NULL ? context : "Wide text");
    utf8_length = WideCharToMultiByte(
        CP_UTF8, WC_ERR_INVALID_CHARS, text, (int)length, NULL, 0, NULL, NULL);
    if (utf8_length <= 0)
        ac_fail(span, "Could not convert %s to UTF-8 (error %lu).",
            context, (unsigned long)GetLastError());
    utf8 = (char *)ac_heap_allocate((size_t)utf8_length + 1, AC_HEAP_TEXT, span);
    converted = WideCharToMultiByte(
        CP_UTF8, WC_ERR_INVALID_CHARS, text, (int)length,
        utf8, utf8_length, NULL, NULL);
    if (converted != utf8_length)
        ac_fail(span, "Could not convert %s to UTF-8 (error %lu).",
            context, (unsigned long)GetLastError());
    utf8[utf8_length] = '\0';
    return ac_owned_text(utf8, (size_t)utf8_length);
}

static AcValue ac_read_console_line(HANDLE input, AcSpan span)
{
    WCHAR *buffer = NULL;
    size_t count = 0;
    size_t capacity = 0;
    AcValue result;

    for (;;) {
        WCHAR character;
        DWORD read = 0;
        if (!ReadConsoleW(input, &character, 1, &read, NULL)) {
            DWORD error = GetLastError();
            free(buffer);
            ac_fail(span, "Could not read from the Windows console (error %lu).",
                (unsigned long)error);
        }
        if (read == 0) {
            if (count == 0) {
                free(buffer);
                return ac_null();
            }
            break;
        }

        if (ac_input_skip_lf) {
            ac_input_skip_lf = 0;
            if (character == L'\n')
                continue;
        }
        if (character == L'\n')
            break;
        if (character == L'\r') {
            ac_input_skip_lf = 1;
            break;
        }

        if (count == SIZE_MAX) {
            free(buffer);
            ac_fail(span, "Input line is too large.");
        }
        ac_reserve(
            (void **)&buffer,
            &capacity,
            count + 1,
            sizeof(*buffer),
            span);
        buffer[count++] = character;
    }

    result = ac_owned_wide_text(buffer, count, "Windows console input", span);
    free(buffer);
    return result;
}
#endif

static AcValue ac_read_line(AcSpan span)
{
    if (fflush(stdout) != 0) {
        int error = errno;
        if (error != 0)
            ac_fail(span, "Could not flush standard output before reading input: %s.",
                strerror(error));
        ac_fail(span, "Could not flush standard output before reading input.");
    }

#ifdef _WIN32
    {
        HANDLE input = GetStdHandle(STD_INPUT_HANDLE);
        DWORD mode;
        if (input != NULL && input != INVALID_HANDLE_VALUE && GetConsoleMode(input, &mode))
            return ac_read_console_line(input, span);
    }
    if (!ac_stdin_binary) {
        int descriptor = _fileno(stdin);
        if (descriptor < 0 || _setmode(descriptor, _O_BINARY) == -1) {
            int error = errno;
            if (error != 0)
                ac_fail(span, "Could not configure standard input: %s.", strerror(error));
            ac_fail(span, "Could not configure standard input.");
        }
        ac_stdin_binary = 1;
    }
#endif

    return ac_read_byte_line(span);
}

static AcVariable *ac_find_local_variable(AcScope *scope, const char *name)
{
    size_t index;
    for (index = 0; index < scope->variable_count; index++) {
        AcVariable *variable = &scope->variables[index];
        if (variable->name != NULL &&
            (variable->name == name || strcmp(variable->name, name) == 0))
            return variable;
    }
    return NULL;
}

static AcVariable *ac_find_variable(AcScope *scope, const char *name)
{
    AcScope *current;

    for (current = scope; current != NULL; current = current->parent) {
        AcVariable *variable = ac_find_local_variable(current, name);
        if (variable != NULL)
            return variable;
    }
    return NULL;
}

static void ac_bind_local(AcScope *scope, size_t slot, const char *name, AcValue value, AcSpan span)
{
    AcVariable *variable;

    if (slot >= scope->variable_count)
        ac_fail(span, "Invalid variable slot.");
    variable = &scope->variables[slot];
    if (variable->name != NULL)
        ac_fail(span, "Parameter '%s' is already bound.", name);
    variable->name = name;
    variable->value = value;
}

AC_API_INLINE AcValue ac_get(AcScope *scope, size_t slot, const char *name, AcSpan span)
{
    AcVariable *variable;

    if (scope == NULL || name == NULL)
        ac_fail(span, "Invalid variable lookup.");

    if (slot < scope->variable_count && scope->variables[slot].name != NULL)
        return scope->variables[slot].value;

    // A reserved slot does not shadow a parent until it is actually bound.
    variable = ac_find_variable(scope->parent, name);
    if (variable == NULL)
        ac_fail(span, "Unknown variable '%s'.", name);

    return variable->value;
}

AC_API_INLINE void ac_assign(AcScope *scope, size_t slot, const char *name, AcValue value, AcSpan span)
{
    AcVariable *variable;

    if (scope == NULL || name == NULL)
        ac_fail(span, "Invalid variable assignment.");

    if (slot >= scope->variable_count)
        ac_fail(span, "Invalid variable slot.");
    variable = &scope->variables[slot];
    if (variable->name == NULL) {
        AcVariable *outer = ac_find_variable(scope->parent, name);
        if (outer != NULL) {
            outer->value = value;
            return;
        }
        variable->name = name;
    }

    variable->value = value;
}

static AcFunction *ac_find_local_function(AcScope *scope, const char *name)
{
    size_t index;
    for (index = 0; index < scope->function_count; index++) {
        if (strcmp(scope->functions[index].name, name) == 0)
            return &scope->functions[index];
    }
    return NULL;
}

static AcFunction *ac_find_function(AcScope *scope, const char *name)
{
    AcScope *current;
    AcFunction *function;

    for (current = scope; current != NULL; current = current->parent) {
        function = ac_find_local_function(current, name);
        if (function != NULL)
            return function;
    }
    return NULL;
}

static AcType *ac_find_local_type(AcScope *scope, const char *name)
{
    size_t index;
    for (index = 0; index < scope->type_count; index++) {
        if (strcmp(scope->types[index].name, name) == 0)
            return &scope->types[index];
    }
    return NULL;
}

static AcType *ac_find_type(AcScope *scope, const char *name)
{
    AcScope *current;
    AcType *type;

    for (current = scope; current != NULL; current = current->parent) {
        type = ac_find_local_type(current, name);
        if (type != NULL)
            return type;
    }
    return NULL;
}

static int ac_is_print_alias(const char *name)
{
    /* Emitted identifiers use UTF-8 bytes for izpiši, independent of the C execution charset. */
    return strcmp(name, "izpi\xc5\xa1i") == 0 || strcmp(name, "izpisi") == 0;
}

AC_API void ac_define(
    AcScope *scope,
    const char *name,
    const char *const *parameters,
    size_t required,
    AcDefaults default_value,
    size_t count,
    size_t variable_count,
    int is_exported,
    AcBlock body,
    AcSpan span)
{
    AcFunction *function;

    if (scope == NULL || name == NULL || body == NULL || count > variable_count ||
        (count != 0 && parameters == NULL))
        ac_fail(span, "Invalid function declaration.");
    if (ac_is_print_alias(name) || ac_find_local_function(scope, name) != NULL ||
        ac_find_local_type(scope, name) != NULL)
        ac_fail(span, "Function '%s' is already defined.", name);
    if (scope->function_count == SIZE_MAX)
        ac_fail(span, "Runtime storage is too large.");

    ac_reserve(
        (void **)&scope->functions,
        &scope->function_capacity,
        scope->function_count + 1,
        sizeof(*scope->functions),
        span);
    function = &scope->functions[scope->function_count++];
    function->name = name;
    function->parameters = parameters;
    function->required = required;
    function->default_value = default_value;
    function->parameter_count = count;
    function->variable_count = variable_count;
    function->body = body;
    function->closure = scope;
    function->span = span;
    function->is_exported = is_exported;
}

AC_API void ac_define_type(
    AcScope *scope,
    const char *name,
    const char *const *fields,
    size_t count,
    int is_exported,
    AcSpan span)
{
    AcType *type;

    if (scope == NULL || name == NULL || (count != 0 && fields == NULL))
        ac_fail(span, "Invalid type declaration.");
    if (ac_is_print_alias(name) || ac_find_local_function(scope, name) != NULL ||
        ac_find_local_type(scope, name) != NULL)
        ac_fail(span, "Type '%s' is already defined.", name);
    if (scope->type_count == SIZE_MAX)
        ac_fail(span, "Runtime storage is too large.");

    ac_reserve(
        (void **)&scope->types,
        &scope->type_capacity,
        scope->type_count + 1,
        sizeof(*scope->types),
        span);
    type = &scope->types[scope->type_count++];
    type->name = name;
    type->fields = fields;
    type->field_count = count;
    type->span = span;
    type->is_exported = is_exported;
}

AC_API AcValue ac_array(const AcValue *elements, size_t count, AcSpan span)
{
    AcArray *array;
    size_t bytes;

    if (count != 0 && elements == NULL)
        ac_fail(span, "Missing array elements.");
    if (count > (SIZE_MAX - sizeof(*array)) / sizeof(*array->values))
        ac_fail(span, "Array is too large.");
    bytes = sizeof(*array) + count * sizeof(*array->values);
    array = (AcArray *)ac_heap_allocate(bytes, AC_HEAP_ARRAY, span);
    array->count = count;
    if (count != 0)
        memcpy(array->values, elements, count * sizeof(*elements));
    return ac_array_value(array);
}

static void ac_initialize_arguments(int argc, AcArgumentChar **argv)
{
    AcSpan span = ac_runtime_span();
    AcValue *values = NULL;
    AcValue array;
    size_t count;
    size_t index;

    if (argc < 0 || (argc != 0 && argv == NULL))
        ac_fail(span, "Invalid process arguments.");
    count = argc > 1 ? (size_t)(argc - 1) : 0;
    if (count != 0) {
        if (count > SIZE_MAX / sizeof(*values))
            ac_fail(span, "Process argument list is too large.");
        values = (AcValue *)malloc(count * sizeof(*values));
        if (values == NULL)
            ac_fail(span, "Out of memory while reading process arguments.");
    }

    for (index = 0; index < count; index++) {
        AcArgumentChar *argument = argv[index + 1];
        if (argument == NULL) {
            free(values);
            ac_fail(span, "Invalid process argument.");
        }
#ifdef _WIN32
        values[index] = ac_owned_wide_text(
            argument, wcslen(argument), "Windows command-line argument", span);
#else
        values[index] = ac_copy_input_text(argument, strlen(argument), span);
#endif
    }

    array = ac_array(values, count, span);
    free(values);
    ac_command_arguments = array.as.array;
}

static AcValue *ac_index_slot(AcValue target, AcValue index, AcSpan span)
{
    long double number;
    size_t position;

    if (target.kind != AC_VALUE_ARRAY || target.as.array == NULL)
        ac_fail(span, "Only arrays, lists, and dictionaries can be indexed.");
    if (index.kind != AC_VALUE_NUMBER)
        ac_fail(span, "Array index must be a non-negative whole number.");
    number = ac_number_value(&index);
    if (!isfinite(number) || truncl(number) != number || number < 0.0L ||
        number > (long double)SIZE_MAX)
        ac_fail(span, "Array index must be a non-negative whole number.");
    position = (size_t)number;
    if (position >= target.as.array->count)
        ac_fail(span, "Array index %zu is out of range for length %zu.",
            position, target.as.array->count);
    return &target.as.array->values[position];
}

AC_API AcValue ac_index_get(AcValue target, AcValue index, AcSpan span)
{
    if (target.kind == AC_VALUE_LIST || target.kind == AC_VALUE_DICT)
        return ac_collection_get(target, index, span);
    return *ac_index_slot(target, index, span);
}

AC_API void ac_check_index_assignment(AcValue target, AcValue index, AcSpan span)
{
    if (target.kind == AC_VALUE_LIST || target.kind == AC_VALUE_DICT)
        ac_collection_check_assignment(target, index, span);
    else
        (void)ac_index_slot(target, index, span);
}

AC_API void ac_index_assign(AcValue target, AcValue index, AcValue value, AcSpan span)
{
    if (target.kind == AC_VALUE_LIST || target.kind == AC_VALUE_DICT)
        ac_collection_assign(target, index, value, span);
    else
        *ac_index_slot(target, index, span) = value;
}

static size_t ac_object_field(AcObject *object, const char *name, AcSpan span)
{
    size_t index;

    if (object == NULL || name == NULL)
        ac_fail(span, "Invalid member access.");
    for (index = 0; index < object->field_count; index++) {
        if (strcmp(object->field_names[index], name) == 0)
            return index;
    }
    ac_fail(span, "Type '%s' has no field '%s'.", object->type_name, name);
}

AC_API AcValue *ac_member_slot(AcValue target, const char *name, AcSpan span)
{
    size_t index;

    if (name == NULL)
        ac_fail(span, "Invalid member assignment.");
    if (target.kind == AC_VALUE_MODULE)
        ac_fail(span, "Cannot assign module member '%s'.", name);
    if (target.kind != AC_VALUE_OBJECT || target.as.object == NULL)
        ac_fail(span, "Only constructed values have assignable members.");
    index = ac_object_field(target.as.object, name, span);
    return &target.as.object->fields[index];
}

AC_API AcValue ac_member_get(AcValue target, const char *name, AcSpan span)
{
    AcVariable *variable;
    size_t index;

    if (name == NULL)
        ac_fail(span, "Invalid member access.");
    if (target.kind == AC_VALUE_OBJECT) {
        index = ac_object_field(target.as.object, name, span);
        return target.as.object->fields[index];
    }
    if (target.kind == AC_VALUE_MODULE && target.as.module != NULL) {
        if (target.as.module->state != 2)
            ac_fail(span, "Module member '%s' is unavailable while loading.", name);
        variable = ac_find_local_variable(&target.as.module->scope, name);
        if (variable == NULL)
            ac_fail(span, "Module has no value member '%s'.", name);
        if (target.as.module->has_explicit_exports)
            ac_fail(span, "Module value '%s' is private.", name);
        return variable->value;
    }
    ac_fail(span, "Value has no member '%s'.", name);
}

static AcModule *ac_find_module(const char *key)
{
    size_t index;
    for (index = 0; index < ac_module_count; index++) {
        if (strcmp(ac_modules[index]->key, key) == 0)
            return ac_modules[index];
    }
    return NULL;
}

static void ac_bind_module_alias(
    AcScope *scope,
    const char *alias,
    size_t slot,
    AcModule *module,
    AcSpan span)
{
    AcVariable *existing;

    existing = &scope->variables[slot];
    if (existing->name != NULL) {
        if (existing->value.kind == AC_VALUE_MODULE && existing->value.as.module == module)
            return;
        ac_fail(span, "Name '%s' is already bound to another value.", alias);
    }
    ac_bind_local(scope, slot, alias, ac_module_value(module), span);
}

AC_API void ac_load_module(
    AcScope *scope,
    const char *key,
    const char *alias,
    size_t alias_slot,
    size_t variable_count,
    int has_explicit_exports,
    AcBlock body,
    int call_depth,
    AcSpan span)
{
    AcModule *module;
    AcVariable *existing;
    AcFlow flow;

    (void)call_depth;
    if (scope == NULL || key == NULL || alias == NULL || body == NULL ||
        alias_slot >= scope->variable_count)
        ac_fail(span, "Invalid module declaration.");

    module = ac_find_module(key);
    existing = &scope->variables[alias_slot];
    if (existing->name != NULL) {
        if (module != NULL && existing->value.kind == AC_VALUE_MODULE &&
            existing->value.as.module == module)
            return;
        ac_fail(span, "Module alias '%s' is already bound.", alias);
    }
    if (module != NULL) {
        if (module->state == 1)
            ac_fail(span, "Circular module initialization for '%s'.", key);
        ac_bind_module_alias(scope, alias, alias_slot, module, span);
        return;
    }

    if (ac_module_count == SIZE_MAX)
        ac_fail(span, "Too many modules.");
    ac_reserve(
        (void **)&ac_modules,
        &ac_module_capacity,
        ac_module_count + 1,
        sizeof(*ac_modules),
        span);
    module = (AcModule *)calloc(1, sizeof(*module));
    if (module == NULL)
        ac_fail(span, "Out of memory while loading a module.");
    module->key = key;
    module->state = 1;
    module->has_explicit_exports = has_explicit_exports;
    ac_modules[ac_module_count++] = module;
    ac_scope_init(&module->scope, NULL, variable_count, span);

    flow = ac_execute(body, &module->scope, 0);
    if (flow.kind == AC_BREAK)
        ac_fail(span, "'break' is only valid inside a loop or switch.");
    if (flow.kind == AC_CONTINUE)
        ac_fail(span, "'continue' is only valid inside a loop.");
    if (flow.kind == AC_FALLTHROUGH)
        ac_fail(span, "'fallthrough' is only valid inside a switch.");
    if (flow.kind == AC_RETURN)
        ac_fail(span, "'return' is only valid inside a function.");
    module->state = 2;
    ac_bind_module_alias(scope, alias, alias_slot, module, span);
}

static int ac_try_number(const AcValue *value, long double *result)
{
    size_t index;
    size_t digits = 0;
    int dot = 0;
    char *text;
    char *end;
    long double parsed;

    if (value->kind == AC_VALUE_NUMBER) {
        *result = ac_number_value(value);
        return 1;
    }
    if (value->kind != AC_VALUE_TEXT || value->as.text.is_char ||
        value->as.text.bytes == NULL || value->as.text.length == 0)
        return 0;

    index = 0;
    if (value->as.text.bytes[index] == '+' || value->as.text.bytes[index] == '-') {
        index++;
        if (index == value->as.text.length)
            return 0;
    }
    for (; index < value->as.text.length; index++) {
        unsigned char character = (unsigned char)value->as.text.bytes[index];
        if (character >= '0' && character <= '9') {
            digits++;
            continue;
        }
        if (character == '.' && !dot) {
            dot = 1;
            continue;
        }
        return 0;
    }
    if (digits == 0 || value->as.text.length == SIZE_MAX)
        return 0;

    text = (char *)malloc(value->as.text.length + 1);
    if (text == NULL)
        ac_fail(ac_runtime_span(), "Out of memory.");
    memcpy(text, value->as.text.bytes, value->as.text.length);
    text[value->as.text.length] = '\0';
    errno = 0;
    end = NULL;
    parsed = strtold(text, &end);
    if (errno == ERANGE || end != text + value->as.text.length || !isfinite(parsed)) {
        free(text);
        return 0;
    }
    free(text);
    *result = parsed;
    return 1;
}

static AcText ac_require_string(
    AcValue value,
    const char *function,
    size_t argument,
    AcSpan span)
{
    if (value.kind != AC_VALUE_TEXT || value.as.text.is_char)
        ac_fail(span, "Argument %zu of '%s' must be a string.", argument, function);
    if (value.as.text.length != 0 && value.as.text.bytes == NULL)
        ac_fail(span, "Invalid string argument %zu of '%s'.", argument, function);
    return value.as.text;
}

static int ac_is_trim_byte(unsigned char value)
{
    return value == ' ' || value == '\t' || value == '\n' || value == '\r' ||
        value == '\v' || value == '\f';
}

static AcValue ac_string_trim(AcValue value, AcSpan span)
{
    AcText text = ac_require_string(value, "__string_trim", 1, span);
    size_t start = 0;
    size_t end = text.length;

    while (start < end && ac_is_trim_byte((unsigned char)text.bytes[start]))
        start++;
    while (end > start && ac_is_trim_byte((unsigned char)text.bytes[end - 1]))
        end--;
    return ac_copy_input_text(
        text.bytes == NULL ? NULL : text.bytes + start,
        end - start,
        span);
}

static size_t ac_find_bytes(
    const char *text,
    size_t text_length,
    size_t start,
    const char *delimiter,
    size_t delimiter_length)
{
    size_t index;

    if (start > text_length || delimiter_length > text_length - start)
        return SIZE_MAX;
    for (index = start; index <= text_length - delimiter_length; index++) {
        if (memcmp(text + index, delimiter, delimiter_length) == 0)
            return index;
    }
    return SIZE_MAX;
}

static AcValue ac_string_split(AcValue value, AcValue separator, AcSpan span)
{
    AcText text = ac_require_string(value, "__string_split", 1, span);
    AcText delimiter = ac_require_string(separator, "__string_split", 2, span);
    AcValue *entries;
    AcValue result;
    size_t entry_count = 1;
    size_t position = 0;
    size_t found;
    size_t index;

    if (delimiter.length == 0)
        ac_fail(span, "Argument 2 of '__string_split' must not be an empty string.");
    while ((found = ac_find_bytes(
        text.bytes, text.length, position, delimiter.bytes, delimiter.length)) != SIZE_MAX) {
        if (entry_count == SIZE_MAX)
            ac_fail(span, "Split result is too large.");
        entry_count++;
        position = found + delimiter.length;
    }
    if (entry_count > SIZE_MAX / sizeof(*entries))
        ac_fail(span, "Split result is too large.");
    entries = (AcValue *)malloc(entry_count * sizeof(*entries));
    if (entries == NULL)
        ac_fail(span, "Out of memory while splitting a string.");

    position = 0;
    for (index = 0; index + 1 < entry_count; index++) {
        found = ac_find_bytes(
            text.bytes, text.length, position, delimiter.bytes, delimiter.length);
        if (found == SIZE_MAX) {
            free(entries);
            ac_fail(span, "Invalid split state.");
        }
        entries[index] = ac_copy_input_text(
            text.bytes == NULL ? NULL : text.bytes + position,
            found - position,
            span);
        position = found + delimiter.length;
    }
    entries[entry_count - 1] = ac_copy_input_text(
        text.bytes == NULL ? NULL : text.bytes + position,
        text.length - position,
        span);
    result = ac_array(entries, entry_count, span);
    free(entries);
    return result;
}

static AcValue ac_string_parse_number(AcValue value, AcSpan span)
{
    long double number;

    (void)ac_require_string(value, "__string_parseNumber", 1, span);
    if (!ac_try_number(&value, &number))
        return ac_null();
    if (fabsl(number) > 79228162514264337593543950335.0L)
        return ac_null();
    return ac_num(number);
}

static long double ac_require_number(const AcValue *value, const char *operation, AcSpan span)
{
    long double number;
    if (!ac_try_number(value, &number))
        ac_fail(span, "Operator '%s' requires numbers.", operation);
    return number;
}

static int ac_require_boolean(AcValue value, const char *operation, AcSpan span)
{
    if (value.kind != AC_VALUE_BOOL)
        ac_fail(span, "Operator '%s' requires boolean values.", operation);
    return value.as.boolean != 0;
}

AC_API int ac_equal(AcValue left, AcValue right)
{
    if (left.kind != right.kind)
        return 0;

    switch (left.kind) {
    case AC_VALUE_NULL:
        return 1;
    case AC_VALUE_NUMBER:
        if (left.is_integer && right.is_integer)
            return left.as.integer == right.as.integer;
        return ac_number_value(&left) == ac_number_value(&right);
    case AC_VALUE_BOOL:
        return (left.as.boolean != 0) == (right.as.boolean != 0);
    case AC_VALUE_TEXT:
        if (left.as.text.is_char != right.as.text.is_char ||
            left.as.text.length != right.as.text.length)
            return 0;
        if (left.as.text.length == 0)
            return 1;
        if (left.as.text.bytes == NULL || right.as.text.bytes == NULL)
            return 0;
        return memcmp(left.as.text.bytes, right.as.text.bytes, left.as.text.length) == 0;
    case AC_VALUE_ARRAY:
        return left.as.array == right.as.array;
    case AC_VALUE_LIST:
        return left.as.list == right.as.list;
    case AC_VALUE_DICT:
        return left.as.dict == right.as.dict;
    case AC_VALUE_OBJECT:
        return left.as.object == right.as.object;
    case AC_VALUE_MODULE:
        return left.as.module == right.as.module;
    default:
        return 0;
    }
}

AC_API AcValue ac_unary(const char *operation, AcValue operand, AcSpan span)
{
    long double number;

    if (operation == NULL)
        ac_fail(span, "Invalid unary operator.");
    if (strcmp(operation, "+") == 0)
        return ac_num(ac_require_number(&operand, operation, span));
    if (strcmp(operation, "-") == 0) {
        number = -ac_require_number(&operand, operation, span);
        if (!isfinite(number))
            ac_fail(span, "Number is out of range.");
        return ac_num(number);
    }
    if (strcmp(operation, "!") == 0 || strcmp(operation, "not") == 0)
        return ac_bool(!ac_require_boolean(operand, operation, span));

    ac_fail(span, "Unexpected unary operator '%s'.", operation);
}

static const char *const ac_binary_spellings[] = {
    [AC_BINARY_EQUAL] = "==",
    [AC_BINARY_NOT_EQUAL] = "!=",
    [AC_BINARY_XOR] = "xor",
    [AC_BINARY_LESS] = "<",
    [AC_BINARY_LESS_EQUAL] = "<=",
    [AC_BINARY_GREATER] = ">",
    [AC_BINARY_GREATER_EQUAL] = ">=",
    [AC_BINARY_ADD] = "+",
    [AC_BINARY_SUBTRACT] = "-",
    [AC_BINARY_MULTIPLY] = "*",
    [AC_BINARY_DIVIDE] = "/",
    [AC_BINARY_REMAINDER] = "%"
};

static inline AcValue ac_integer_result(int64_t number)
{
    if (number >= INT32_MIN && number <= INT32_MAX)
        return ac_int((int32_t)number);
    return ac_num((long double)number);
}

AC_API AcValue ac_binary(
    AcBinaryOperator operation,
    const AcValue *left,
    const AcValue *right,
    AcSpan span)
{
    long double a;
    long double b;
    long double result;

    if (operation == AC_BINARY_EQUAL)
        return ac_bool(ac_equal(*left, *right));
    if (operation == AC_BINARY_NOT_EQUAL)
        return ac_bool(!ac_equal(*left, *right));
    if (operation == AC_BINARY_XOR)
        return ac_bool(
            ac_require_boolean(*left, "xor", span) ^
            ac_require_boolean(*right, "xor", span));
    if (operation == AC_BINARY_ADD &&
        ((left->kind == AC_VALUE_TEXT && !left->as.text.is_char) ||
         (right->kind == AC_VALUE_TEXT && !right->as.text.is_char)))
        return ac_concat(*left, *right, span);

    if (left->is_integer && right->is_integer) {
        /* Widen before arithmetic, including INT32_MIN % -1. */
        int64_t integer_left = left->as.integer;
        int64_t integer_right = right->as.integer;
        switch (operation) {
        case AC_BINARY_LESS:
            return ac_bool(integer_left < integer_right);
        case AC_BINARY_LESS_EQUAL:
            return ac_bool(integer_left <= integer_right);
        case AC_BINARY_GREATER:
            return ac_bool(integer_left > integer_right);
        case AC_BINARY_GREATER_EQUAL:
            return ac_bool(integer_left >= integer_right);
        case AC_BINARY_ADD:
            return ac_integer_result(integer_left + integer_right);
        case AC_BINARY_SUBTRACT:
            return ac_integer_result(integer_left - integer_right);
        case AC_BINARY_MULTIPLY:
            if ((integer_left == 0 && integer_right < 0) ||
                (integer_left < 0 && integer_right == 0))
                return ac_num(-0.0L);
            return ac_integer_result(integer_left * integer_right);
        case AC_BINARY_REMAINDER: {
            int64_t remainder;
            if (integer_right == 0)
                ac_fail(span, "Cannot take the remainder with a zero divisor.");
            remainder = integer_left % integer_right;
            if (remainder == 0 && integer_left < 0)
                return ac_num(-0.0L);
            return ac_int((int32_t)remainder);
        }
        default:
            break;
        }
    }

    a = ac_require_number(left, ac_binary_spellings[operation], span);
    b = ac_require_number(right, ac_binary_spellings[operation], span);

    switch (operation) {
    case AC_BINARY_LESS:
        return ac_bool(a < b);
    case AC_BINARY_LESS_EQUAL:
        return ac_bool(a <= b);
    case AC_BINARY_GREATER:
        return ac_bool(a > b);
    case AC_BINARY_GREATER_EQUAL:
        return ac_bool(a >= b);
    case AC_BINARY_ADD:
        result = a + b;
        break;
    case AC_BINARY_SUBTRACT:
        result = a - b;
        break;
    case AC_BINARY_MULTIPLY:
        result = a * b;
        break;
    case AC_BINARY_DIVIDE:
        if (b == 0.0L)
            ac_fail(span, "Cannot divide by zero.");
        result = a / b;
        break;
    case AC_BINARY_REMAINDER:
        if (b == 0.0L)
            ac_fail(span, "Cannot take the remainder with a zero divisor.");
        result = fmodl(a, b);
        break;
    default:
        ac_fail(span, "Invalid binary operator.");
    }

    if (!isfinite(result))
        ac_fail(span, "Number is out of range.");
    return ac_num(result);
}

AC_API int ac_truth(AcValue value, const char *context, AcSpan span)
{
    if (value.kind == AC_VALUE_BOOL)
        return value.as.boolean != 0;

    if (context != NULL &&
        (strcmp(context, "if") == 0 ||
         strcmp(context, "while") == 0 ||
         strcmp(context, "for") == 0))
        ac_fail(span, "The %s condition must be a boolean.", context);

    ac_fail(span, "Operator '%s' requires boolean values.",
        context != NULL ? context : "logical");
}

static int ac_builtin(const char *name, AcCallableKind *kind, size_t *arity)
{
    if (strcmp(name, "print") == 0) {
        *kind = AC_CALL_PRINT;
        *arity = 1;
    } else if (strcmp(name, "abs") == 0) {
        *kind = AC_CALL_ABS;
        *arity = 1;
    } else if (strcmp(name, "floor") == 0) {
        *kind = AC_CALL_FLOOR;
        *arity = 1;
    } else if (strcmp(name, "sin") == 0) {
        *kind = AC_CALL_SIN;
        *arity = 1;
    } else if (strcmp(name, "cos") == 0) {
        *kind = AC_CALL_COS;
        *arity = 1;
    } else if (strcmp(name, "sqrt") == 0) {
        *kind = AC_CALL_SQRT;
        *arity = 1;
    } else if (strcmp(name, "pow") == 0) {
        *kind = AC_CALL_POW;
        *arity = 2;
    } else if (strcmp(name, "sleep") == 0) {
        *kind = AC_CALL_SLEEP;
        *arity = 1;
    } else if (strcmp(name, "len") == 0 || strcmp(name, "$count") == 0) {
        *kind = AC_CALL_LEN;
        *arity = 1;
    } else if (strcmp(name, "list") == 0) {
        *kind = AC_CALL_LIST;
        *arity = 0;
    } else if (strcmp(name, "push") == 0) {
        *kind = AC_CALL_PUSH;
        *arity = 2;
    } else if (strcmp(name, "pop") == 0) {
        *kind = AC_CALL_POP;
        *arity = 1;
    } else if (strcmp(name, "dict") == 0) {
        *kind = AC_CALL_DICT;
        *arity = 0;
    } else if (strcmp(name, "has") == 0) {
        *kind = AC_CALL_HAS;
        *arity = 2;
    } else if (strcmp(name, "remove") == 0) {
        *kind = AC_CALL_REMOVE;
        *arity = 2;
    } else if (strcmp(name, "keys") == 0) {
        *kind = AC_CALL_KEYS;
        *arity = 1;
    } else if (strcmp(name, "assert") == 0) {
        *kind = AC_CALL_ASSERT;
        *arity = 1;
    } else if (strcmp(name, "readLine") == 0 || strcmp(name, "preberi") == 0) {
        *kind = AC_CALL_READ;
        *arity = 0;
    } else if (strcmp(name, "args") == 0) {
        *kind = AC_CALL_ARGS;
        *arity = 0;
    } else if (strcmp(name, "__string_trim") == 0) {
        *kind = AC_CALL_STRING_TRIM;
        *arity = 1;
    } else if (strcmp(name, "__string_split") == 0) {
        *kind = AC_CALL_STRING_SPLIT;
        *arity = 2;
    } else if (strcmp(name, "__string_parseNumber") == 0) {
        *kind = AC_CALL_STRING_PARSE_NUMBER;
        *arity = 1;
    } else if (strcmp(name, "__fs_readText") == 0) {
        *kind = AC_CALL_FS_READ;
        *arity = 1;
    } else if (strcmp(name, "__fs_writeText") == 0) {
        *kind = AC_CALL_FS_WRITE;
        *arity = 2;
    } else if (strcmp(name, "__stdlib") == 0) {
        *kind = AC_CALL_STANDARD_LIBRARY;
        *arity = 2;
    } else {
        return 0;
    }
    return 1;
}

static void ac_check_arity(const char *name, size_t expected, size_t actual, AcSpan span)
{
    if (expected != actual)
        ac_fail(span,
            "Function '%s' expects %zu argument(s), got %zu.",
            name,
            expected,
            actual);
}

/* Expressions stay in source order. Validate the entire call before evaluating
 * arguments, then select values by parameter when constructing the frame. */
static size_t ac_argument_index(AcCallable call, size_t index, const char *name)
{
    if (call.labels == NULL)
        return index < call.arity ? index : SIZE_MAX;
    for (size_t i = 0; i < call.arity; i++) {
        if (call.labels[i] == NULL ? i == index : strcmp(call.labels[i], name) == 0)
            return i;
    }
    return SIZE_MAX;
}

static AcCallable ac_validate_call(AcCallable callable, size_t count, AcSpan span)
{
    if (callable.kind == AC_CALL_USER || callable.kind == AC_CALL_TYPE) {
        size_t expected = callable.arity;
        size_t required = callable.function ? callable.function->required : expected;
        const char *const *params = callable.function ? callable.function->parameters : callable.type->fields;
        if (count > expected || (required == expected && callable.labels == NULL && count != expected))
            ac_check_arity(callable.name, expected, count, span);
        callable.arity = count;
        if (callable.labels == NULL && count >= required)
            return callable;
        for (size_t i = 0; i < count && callable.labels != NULL; i++) {
            const char *label = callable.labels[i];
            if (label == NULL)
                continue;
            size_t p = 0;
            while (p < expected && strcmp(params[p], label) != 0)
                p++;
            if (p == expected)
                ac_fail(span, "Unknown argument '%s' for '%s'.", label, callable.name);
            if (ac_argument_index(callable, p, label) != i)
                ac_fail(span, "Duplicate argument '%s' for '%s'.", label, callable.name);
        }
        for (size_t p = 0; p < required; p++)
            if (ac_argument_index(callable, p, params[p]) == SIZE_MAX)
                ac_fail(span, "Missing argument '%s' for '%s'.", params[p], callable.name);
        return callable;
    }
    if (callable.labels != NULL)
        ac_fail(span, "Built-in '%s' does not accept named arguments.", callable.name);
    if (callable.kind != AC_CALL_PRINT || count < callable.arity)
        ac_check_arity(callable.name, callable.arity, count, span);
    callable.arity = count;
    return callable;
}

/* Functions and constructors share one namespace. Both ordinary dispatch and
 * speculative loop guards must stop at the nearest declaration of either. */
static AcFunction *ac_lookup_callable(AcScope *scope, const char *name, AcType **type)
{
    for (AcScope *current = scope; current != NULL; current = current->parent) {
        AcFunction *function = ac_find_local_function(current, name);
        *type = ac_find_local_type(current, name);
        if (function != NULL || *type != NULL)
            return function;
    }
    *type = NULL;
    return NULL;
}

/* A failed guard must not diagnose a call that a zero-trip loop never makes.
 * A NULL expected body denotes the built-in len or internal $count. */
AC_API_INLINE int ac_matches_call(AcScope *scope, const char *name, AcBlock expected)
{
    AcType *type;
    AcFunction *function = ac_lookup_callable(scope, name, &type);
    if (expected == NULL)
        return function == NULL && type == NULL;
    return function != NULL && function->body == expected;
}

static AcCallable ac_prepare_call_in_scope(
    AcScope *scope,
    const char *name,
    size_t count,
    const char *const *labels,
    int call_depth,
    AcSpan span,
    int allow_builtins,
    int require_export)
{
    AcCallable callable;
    AcFunction *function;
    AcType *type;
    AcCallableKind builtin_kind;
    size_t arity;

    memset(&callable, 0, sizeof(callable));
    callable.name = name;
    callable.labels = labels;

    if (scope == NULL || name == NULL)
        ac_fail(span, "Invalid function call.");

    if (allow_builtins && ac_is_print_alias(name)) {
        callable.kind = AC_CALL_PRINT;
        callable.arity = 1;
        return ac_validate_call(callable, count, span);
    }

    function = ac_lookup_callable(scope, name, &type);
    if (function != NULL || type != NULL) {
        if (require_export && (function != NULL ? !function->is_exported : !type->is_exported))
            ac_fail(span, "Module callable '%s' is private.", name);
        if (function != NULL) {
            callable.kind = AC_CALL_USER;
            callable.function = function;
            callable.arity = function->parameter_count;
            if (call_depth >= AC_MAX_CALL_DEPTH)
                ac_fail(span, "Maximum function call depth exceeded.");
        } else {
            callable.kind = AC_CALL_TYPE;
            callable.type = type;
            callable.arity = type->field_count;
        }
        return ac_validate_call(callable, count, span);
    }

    if (!allow_builtins || !ac_builtin(name, &builtin_kind, &arity))
        ac_fail(span, "Unknown function '%s'.", name);

    callable.kind = builtin_kind;
    callable.arity = arity;
    return ac_validate_call(callable, count, span);
}

AC_API AcCallable ac_prepare_call(
    AcScope *scope,
    const char *name,
    size_t count,
    const char *const *labels,
    int call_depth,
    AcSpan span)
{
    return ac_prepare_call_in_scope(scope, name, count, labels, call_depth, span, 1, 0);
}

AC_API AcCallable ac_prepare_member_call(
    AcValue target,
    const char *name,
    size_t count,
    const char *const *labels,
    int call_depth,
    AcSpan span)
{
    if (target.kind != AC_VALUE_MODULE || target.as.module == NULL)
        ac_fail(span, "Only modules provide callable members.");
    if (target.as.module->state != 2)
        ac_fail(span, "Module callable '%s' is unavailable while loading.", name);
    return ac_prepare_call_in_scope(
        &target.as.module->scope, name, count, labels, call_depth, span, 0,
        target.as.module->has_explicit_exports);
}

static long double ac_number_argument(
    AcCallable callable,
    const AcValue *arguments,
    size_t index,
    AcSpan span)
{
    long double number;
    if (!ac_try_number(&arguments[index], &number))
        ac_fail(span,
            "Argument %zu of '%s' must be a number.",
            index + 1,
            callable.name);
    return number;
}

static _Noreturn void ac_undefined(AcCallable callable, AcSpan span)
{
    ac_fail(span, "'%s' is undefined for the given argument(s).", callable.name);
}

static long double ac_finite_result(long double result, AcCallable callable, AcSpan span)
{
    if (isnan(result))
        ac_undefined(callable, span);
    if (!isfinite(result))
        ac_fail(span, "Result of '%s' is outside the number range.", callable.name);
    return result;
}

static void ac_sleep(long double milliseconds, AcSpan span)
{
    if (!isfinite(milliseconds) || milliseconds < 0.0L || milliseconds > 60000.0L ||
        truncl(milliseconds) != milliseconds)
        ac_fail(span,
            "'sleep' requires a whole number of milliseconds from 0 to 60000.");

    if (fflush(stdout) != 0)
        ac_fail(span, "Could not flush standard output.");
#ifdef ARCTICC_HOSTED_WEB
    if (ac_web_deadline) {
        int remaining = ac_network_remaining(ac_web_deadline);
        if (milliseconds > remaining)
            milliseconds = remaining;
    }
#endif
    if (milliseconds == 0.0L)
        return;

#ifdef _WIN32
    Sleep((DWORD)milliseconds);
#else
    {
        struct timespec remaining;
        struct timespec requested;
        requested.tv_sec = (time_t)(milliseconds / 1000.0L);
        requested.tv_nsec = (long)fmodl(milliseconds, 1000.0L) * 1000000L;
        while (nanosleep(&requested, &remaining) != 0) {
            if (errno != EINTR)
                ac_fail(span, "Could not sleep.");
            requested = remaining;
        }
    }
#endif
}

AC_API AcValue ac_invoke(
    AcCallable callable,
    const AcValue *arguments,
    int call_depth,
    AcSpan span)
{
    long double first;
    long double second;
    long double result;

    if (callable.arity != 0 && arguments == NULL)
        ac_fail(span, "Missing function arguments.");

    switch (callable.kind) {
    case AC_CALL_USER:
        {
            AcScope local;
            AcFlow flow;
            size_t index;

            if (callable.function == NULL)
                ac_fail(span, "Invalid user function.");
            if (call_depth >= AC_MAX_CALL_DEPTH)
                ac_fail(span, "Maximum function call depth exceeded.");

            ac_scope_init(&local, callable.function->closure, callable.function->variable_count, span);
            for (index = 0; index < callable.function->parameter_count; index++) {
                const char *name = callable.function->parameters[index];
                size_t source = ac_argument_index(callable, index, name);
                AcValue value = source == SIZE_MAX
                    ? AC_DEFAULT_AT(callable.function, index) : arguments[source];
                ac_bind_local(&local, index, name, value, span);
            }

            flow = ac_execute(callable.function->body, &local, call_depth + 1);
            ac_scope_dispose(&local);

            if (flow.kind == AC_NEXT)
                return ac_null();
            if (flow.kind == AC_RETURN)
                return flow.value;
            if (flow.kind == AC_BREAK)
                ac_fail(span, "'break' is only valid inside a loop or switch.");
            if (flow.kind == AC_CONTINUE)
                ac_fail(span, "'continue' is only valid inside a loop.");
            ac_fail(span, "'fallthrough' is only valid inside a switch.");
        }
    case AC_CALL_TYPE:
        {
            AcObject *object;
            size_t bytes;

            if (callable.type == NULL)
                ac_fail(span, "Invalid type constructor.");
            if (callable.type->field_count >
                (SIZE_MAX - sizeof(*object)) / sizeof(*object->fields))
                ac_fail(span, "Constructed value is too large.");
            bytes = sizeof(*object) +
                callable.type->field_count * sizeof(*object->fields);
            object = (AcObject *)ac_heap_allocate(bytes, AC_HEAP_OBJECT, span);
            object->type_name = callable.type->name;
            object->field_names = callable.type->fields;
            object->field_count = callable.type->field_count;
            for (size_t i = 0; i < object->field_count; i++)
                object->fields[i] = arguments[ac_argument_index(callable, i, object->field_names[i])];
            return ac_object_value(object);
        }
    case AC_CALL_PRINT:
#ifdef ARCTICC_ENABLE_WORKERS
        ac_wait_turn(&ac_printing);
#ifdef ARCTICC_HOSTED_WEB
        ac_web_printing = 1;
#endif
#endif
        for (size_t index = 0; index < callable.arity; index++) {
            if (index != 0)
                ac_write_stdout(",", 1);
            ac_print_value(arguments[index]);
        }
#ifdef ARCTICC_ENABLE_WORKERS
#ifdef ARCTICC_HOSTED_WEB
        ac_web_printing = 0;
#endif
        atomic_flag_clear_explicit(&ac_printing, memory_order_release);
#endif
        return ac_null();
    case AC_CALL_ABS:
        first = ac_number_argument(callable, arguments, 0, span);
        result = fabsl(first);
        return ac_num(ac_finite_result(result, callable, span));
    case AC_CALL_FLOOR:
        first = ac_number_argument(callable, arguments, 0, span);
        result = floorl(first);
        return ac_num(ac_finite_result(result, callable, span));
    case AC_CALL_SIN:
        first = ac_number_argument(callable, arguments, 0, span);
        result = sinl(first);
        return ac_num(ac_finite_result(result, callable, span));
    case AC_CALL_COS:
        first = ac_number_argument(callable, arguments, 0, span);
        result = cosl(first);
        return ac_num(ac_finite_result(result, callable, span));
    case AC_CALL_SQRT:
        first = ac_number_argument(callable, arguments, 0, span);
        if (first < 0.0L)
            ac_undefined(callable, span);
        result = sqrtl(first);
        return ac_num(ac_finite_result(result, callable, span));
    case AC_CALL_POW:
        first = ac_number_argument(callable, arguments, 0, span);
        second = ac_number_argument(callable, arguments, 1, span);
        if ((first == 0.0L && second < 0.0L) ||
            (first < 0.0L && truncl(second) != second))
            ac_undefined(callable, span);
        errno = 0;
        result = powl(first, second);
        if (isnan(result) || errno == EDOM)
            ac_undefined(callable, span);
        return ac_num(ac_finite_result(result, callable, span));
    case AC_CALL_SLEEP:
        first = ac_number_argument(callable, arguments, 0, span);
        ac_sleep(first, span);
        return ac_null();
    case AC_CALL_LEN:
        if (strcmp(callable.name, "$count") == 0 && arguments[0].kind != AC_VALUE_ARRAY &&
            arguments[0].kind != AC_VALUE_LIST)
            ac_fail(span, "Element iteration requires an array or list.");
        if (arguments[0].kind == AC_VALUE_LIST || arguments[0].kind == AC_VALUE_DICT)
            return ac_num((long double)ac_collection_length(arguments[0], span));
        if (arguments[0].kind != AC_VALUE_ARRAY || arguments[0].as.array == NULL)
            ac_fail(span, "Argument 1 of 'len' must be an array, list, or dictionary.");
        return ac_num((long double)arguments[0].as.array->count);
    case AC_CALL_LIST:
        return ac_list_new(span);
    case AC_CALL_PUSH:
        return ac_list_push(arguments[0], arguments[1], span);
    case AC_CALL_POP:
        return ac_list_pop(arguments[0], span);
    case AC_CALL_DICT:
        return ac_dict_new(span);
    case AC_CALL_HAS:
        return ac_dict_has(arguments[0], arguments[1], span);
    case AC_CALL_REMOVE:
        return ac_dict_remove(arguments[0], arguments[1], span);
    case AC_CALL_KEYS:
        return ac_dict_keys(arguments[0], span);
    case AC_CALL_ASSERT:
        if (arguments[0].kind != AC_VALUE_BOOL)
            ac_fail(span, "Argument 1 of 'assert' must be a boolean.");
        if (!arguments[0].as.boolean)
            ac_fail(span, "Assertion failed.");
        return ac_null();
    case AC_CALL_READ:
#ifdef ARCTICC_ENABLE_WORKERS
        if (ac_entry_scope == NULL)
            return ac_null();
#endif
        return ac_read_line(span);
    case AC_CALL_ARGS:
        if (ac_command_arguments == NULL)
            ac_fail(span, "Process arguments are unavailable.");
        return ac_array(
            ac_command_arguments->values,
            ac_command_arguments->count,
            span);
    case AC_CALL_STRING_TRIM:
        return ac_string_trim(arguments[0], span);
    case AC_CALL_STRING_SPLIT:
        return ac_string_split(arguments[0], arguments[1], span);
    case AC_CALL_STRING_PARSE_NUMBER:
        return ac_string_parse_number(arguments[0], span);
    case AC_CALL_FS_READ:
        return ac_fs_read(arguments[0], span);
    case AC_CALL_FS_WRITE:
        return ac_fs_write(arguments[0], arguments[1], span);
    case AC_CALL_STANDARD_LIBRARY:
        return ac_stdlib(arguments[0], arguments[1], span);
    default:
        ac_fail(span, "Invalid callable.");
    }
}

#if defined(ARCTICC_ENABLE_HTTP) && !defined(_WIN32)
#include <curl/curl.h>
#endif

AC_API int ac_run(AcBlock entry, size_t variable_count, int argc, AcArgumentChar **argv)
{
    AcScope global;
    AcFlow flow;

    if (entry == NULL)
        ac_fail(ac_runtime_span(), "Native entry point is missing.");

#ifdef ARCTICC_NATIVE_DEBUG
    // Show writes immediately when the debugger stops before the next statement.
    (void)setvbuf(stdout, NULL, _IONBF, 0);
#endif
    ac_input_skip_lf = 0;
    ac_byte_input_at_start = 1;
    ac_initialize_arguments(argc, argv);
    ac_scope_init(&global, NULL, variable_count, ac_runtime_span());
#if defined(ARCTICC_ENABLE_HTTP) && !defined(_WIN32)
    CURLcode outcome = curl_global_init(CURL_GLOBAL_DEFAULT);
    if (outcome != CURLE_OK)
        ac_fail(ac_runtime_span(), "Could not initialize libcurl: %s.", curl_easy_strerror(outcome));
#endif
#ifdef ARCTICC_ENABLE_WORKERS
    ac_entry_scope = &global;
#endif
    flow = ac_execute(entry, &global, 0);
#ifdef ARCTICC_ENABLE_WORKERS
    ac_workers_finish();
    ac_entry_scope = NULL;
#endif
#if defined(ARCTICC_ENABLE_HTTP) && !defined(_WIN32)
    curl_global_cleanup();
#endif
    ac_scope_dispose(&global);

    if (flow.kind == AC_BREAK)
        ac_fail(ac_runtime_span(), "'break' is only valid inside a loop or switch.");
    if (flow.kind == AC_CONTINUE)
        ac_fail(ac_runtime_span(), "'continue' is only valid inside a loop.");
    if (flow.kind == AC_FALLTHROUGH)
        ac_fail(ac_runtime_span(), "'fallthrough' is only valid inside a switch.");
    if (flow.kind == AC_RETURN)
        ac_fail(ac_runtime_span(), "'return' is only valid inside a function.");
    ac_runtime_cleanup();
    return EXIT_SUCCESS;
}
#endif /* !ARCTICC_MODULE_UNIT */
