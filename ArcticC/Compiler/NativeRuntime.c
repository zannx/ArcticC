#define __USE_MINGW_ANSI_STDIO 1
#ifndef _WIN32
#define _POSIX_C_SOURCE 200809L
#endif

#include <errno.h>
#include <limits.h>
#include <math.h>
#include <stdarg.h>
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#endif

#define AC_MAX_CALL_DEPTH 256
#define AC_NUMBER_DIGITS 18

typedef struct AcScope AcScope;

typedef enum {
    AC_VALUE_NULL,
    AC_VALUE_NUMBER,
    AC_VALUE_BOOL,
    AC_VALUE_TEXT
} AcValueKind;

typedef struct {
    const char *bytes;
    size_t length;
    int is_char;
} AcText;

typedef struct {
    AcValueKind kind;
    union {
        long double number;
        int boolean;
        AcText text;
    } as;
} AcValue;

typedef struct {
    const char *file;
    int line;
    int column;
} AcSpan;

typedef enum {
    AC_NEXT,
    AC_BREAK,
    AC_CONTINUE,
    AC_RETURN
} AcFlowKind;

typedef struct {
    AcFlowKind kind;
    AcValue value;
} AcFlow;

typedef AcFlow (*AcBlock)(AcScope *, int call_depth);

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
    AC_CALL_SLEEP
} AcCallableKind;

typedef struct {
    AcCallableKind kind;
    const AcFunction *function;
    const char *name;
    size_t arity;
} AcCallable;

typedef struct {
    const char *name;
    AcValue value;
} AcVariable;

struct AcFunction {
    const char *name;
    const char *const *parameters;
    size_t parameter_count;
    AcBlock body;
    AcScope *closure;
    AcSpan span;
};

struct AcScope {
    AcScope *parent;
    AcVariable *variables;
    size_t variable_count;
    size_t variable_capacity;
    AcFunction *functions;
    size_t function_count;
    size_t function_capacity;
};

static _Noreturn void ac_fail(AcSpan span, const char *format, ...);

static AcValue ac_null(void)
{
    AcValue value;
    memset(&value, 0, sizeof(value));
    value.kind = AC_VALUE_NULL;
    return value;
}

static AcValue ac_num(long double number)
{
    AcValue value = ac_null();
    value.kind = AC_VALUE_NUMBER;
    value.as.number = number;
    return value;
}

static AcValue ac_bool(int boolean)
{
    AcValue value = ac_null();
    value.kind = AC_VALUE_BOOL;
    value.as.boolean = boolean != 0;
    return value;
}

static AcValue ac_text(const char *bytes, size_t length, int is_char)
{
    AcValue value = ac_null();
    value.kind = AC_VALUE_TEXT;
    value.as.text.bytes = bytes;
    value.as.text.length = length;
    value.as.text.is_char = is_char != 0;
    return value;
}

static AcFlow ac_next(void)
{
    AcFlow flow = { AC_NEXT, ac_null() };
    return flow;
}

static AcFlow ac_break(void)
{
    AcFlow flow = { AC_BREAK, ac_null() };
    return flow;
}

static AcFlow ac_continue(void)
{
    AcFlow flow = { AC_CONTINUE, ac_null() };
    return flow;
}

static AcFlow ac_return(AcValue value)
{
    AcFlow flow = { AC_RETURN, value };
    return flow;
}

static AcSpan ac_runtime_span(void)
{
    AcSpan span = { "<native>", 1, 1 };
    return span;
}

static _Noreturn void ac_fail(AcSpan span, const char *format, ...)
{
    const char *file = span.file != NULL ? span.file : "<native>";
    int line = span.line > 0 ? span.line : 1;
    int column = span.column > 0 ? span.column : 1;
    va_list arguments;

    (void)fflush(stdout);
    fprintf(stderr, "%s:%d:%d: error: ", file, line, column);
    va_start(arguments, format);
    vfprintf(stderr, format, arguments);
    va_end(arguments);
    fputc('\n', stderr);
    (void)fflush(stderr);
    exit(EXIT_FAILURE);
}

static void ac_write_stdout(const char *bytes, size_t length)
{
    if (length == 0)
        return;
    if (bytes == NULL)
        ac_fail(ac_runtime_span(), "Cannot write a null text buffer.");

#ifdef _WIN32
    {
        HANDLE output = GetStdHandle(STD_OUTPUT_HANDLE);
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
                    ac_fail(ac_runtime_span(), "Could not write to standard output.");
                }
                offset += written;
            }

            free(wide);
            return;
        }
    }
#endif

    if (fwrite(bytes, 1, length, stdout) != length)
        ac_fail(ac_runtime_span(), "Could not write to standard output.");
}

static void ac_print_value(AcValue value)
{
    char buffer[128];
    int length;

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
        if (!isfinite(value.as.number))
            ac_fail(ac_runtime_span(), "Cannot print a non-finite number.");
        if (value.as.number == 0.0L)
            value.as.number = 0.0L;
        length = snprintf(buffer, sizeof(buffer), "%.*Lg", AC_NUMBER_DIGITS, value.as.number);
        if (length < 0 || (size_t)length >= sizeof(buffer))
            ac_fail(ac_runtime_span(), "Could not format a number.");
        ac_write_stdout(buffer, (size_t)length);
        return;
    case AC_VALUE_TEXT:
        ac_write_stdout(value.as.text.bytes, value.as.text.length);
        return;
    default:
        ac_fail(ac_runtime_span(), "Invalid runtime value.");
    }
}

static void ac_scope_init(AcScope *scope, AcScope *parent)
{
    memset(scope, 0, sizeof(*scope));
    scope->parent = parent;
}

static void ac_scope_dispose(AcScope *scope)
{
    free(scope->variables);
    free(scope->functions);
    scope->variables = NULL;
    scope->functions = NULL;
    scope->variable_count = 0;
    scope->function_count = 0;
    scope->variable_capacity = 0;
    scope->function_capacity = 0;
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

static AcScope *ac_find_variable_scope(AcScope *scope, const char *name)
{
    AcScope *current;
    size_t index;

    for (current = scope; current != NULL; current = current->parent) {
        for (index = 0; index < current->variable_count; index++) {
            if (strcmp(current->variables[index].name, name) == 0)
                return current;
        }
    }
    return NULL;
}

static AcVariable *ac_find_local_variable(AcScope *scope, const char *name)
{
    size_t index;
    for (index = 0; index < scope->variable_count; index++) {
        if (strcmp(scope->variables[index].name, name) == 0)
            return &scope->variables[index];
    }
    return NULL;
}

static void ac_bind_local(AcScope *scope, const char *name, AcValue value, AcSpan span)
{
    if (ac_find_local_variable(scope, name) != NULL)
        ac_fail(span, "Parameter '%s' is already bound.", name);
    if (scope->variable_count == SIZE_MAX)
        ac_fail(span, "Runtime storage is too large.");

    ac_reserve(
        (void **)&scope->variables,
        &scope->variable_capacity,
        scope->variable_count + 1,
        sizeof(*scope->variables),
        span);
    scope->variables[scope->variable_count].name = name;
    scope->variables[scope->variable_count].value = value;
    scope->variable_count++;
}

static AcValue ac_get(AcScope *scope, const char *name, AcSpan span)
{
    AcScope *owner;
    AcVariable *variable;

    if (scope == NULL || name == NULL)
        ac_fail(span, "Invalid variable lookup.");

    owner = ac_find_variable_scope(scope, name);
    if (owner == NULL)
        ac_fail(span, "Unknown variable '%s'.", name);

    variable = ac_find_local_variable(owner, name);
    return variable->value;
}

static void ac_assign(AcScope *scope, const char *name, AcValue value, AcSpan span)
{
    AcScope *owner;
    AcVariable *variable;

    if (scope == NULL || name == NULL)
        ac_fail(span, "Invalid variable assignment.");

    owner = ac_find_variable_scope(scope, name);
    if (owner == NULL) {
        ac_bind_local(scope, name, value, span);
        return;
    }

    variable = ac_find_local_variable(owner, name);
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

static void ac_define(
    AcScope *scope,
    const char *name,
    const char *const *parameters,
    size_t count,
    AcBlock body,
    AcSpan span)
{
    AcFunction *function;

    if (scope == NULL || name == NULL || body == NULL || (count != 0 && parameters == NULL))
        ac_fail(span, "Invalid function declaration.");
    if (strcmp(name, "izpisi") == 0 || ac_find_local_function(scope, name) != NULL)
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
    function->parameter_count = count;
    function->body = body;
    function->closure = scope;
    function->span = span;
}

static long double ac_require_number(AcValue value, const char *operation, AcSpan span)
{
    if (value.kind != AC_VALUE_NUMBER)
        ac_fail(span, "Operator '%s' requires numbers.", operation);
    return value.as.number;
}

static int ac_require_boolean(AcValue value, const char *operation, AcSpan span)
{
    if (value.kind != AC_VALUE_BOOL)
        ac_fail(span, "Operator '%s' requires boolean values.", operation);
    return value.as.boolean != 0;
}

static int ac_equal(AcValue left, AcValue right)
{
    if (left.kind != right.kind)
        return 0;

    switch (left.kind) {
    case AC_VALUE_NULL:
        return 1;
    case AC_VALUE_NUMBER:
        return left.as.number == right.as.number;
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
    default:
        return 0;
    }
}

static AcValue ac_unary(const char *operation, AcValue operand, AcSpan span)
{
    long double number;

    if (operation == NULL)
        ac_fail(span, "Invalid unary operator.");
    if (strcmp(operation, "+") == 0)
        return ac_num(ac_require_number(operand, operation, span));
    if (strcmp(operation, "-") == 0) {
        number = -ac_require_number(operand, operation, span);
        if (!isfinite(number))
            ac_fail(span, "Number is out of range.");
        return ac_num(number);
    }
    if (strcmp(operation, "!") == 0 || strcmp(operation, "not") == 0)
        return ac_bool(!ac_require_boolean(operand, operation, span));

    ac_fail(span, "Unexpected unary operator '%s'.", operation);
}

static AcValue ac_binary(
    const char *operation,
    AcValue left,
    AcValue right,
    AcSpan span)
{
    long double a;
    long double b;
    long double result;

    if (operation == NULL)
        ac_fail(span, "Invalid binary operator.");
    if (strcmp(operation, "==") == 0)
        return ac_bool(ac_equal(left, right));
    if (strcmp(operation, "!=") == 0)
        return ac_bool(!ac_equal(left, right));
    if (strcmp(operation, "xor") == 0)
        return ac_bool(
            ac_require_boolean(left, operation, span) ^
            ac_require_boolean(right, operation, span));

    a = ac_require_number(left, operation, span);
    b = ac_require_number(right, operation, span);

    if (strcmp(operation, "<") == 0)
        return ac_bool(a < b);
    if (strcmp(operation, "<=") == 0)
        return ac_bool(a <= b);
    if (strcmp(operation, ">") == 0)
        return ac_bool(a > b);
    if (strcmp(operation, ">=") == 0)
        return ac_bool(a >= b);
    if (strcmp(operation, "/") == 0 && b == 0.0L)
        ac_fail(span, "Cannot divide by zero.");
    if (strcmp(operation, "%") == 0 && b == 0.0L)
        ac_fail(span, "Cannot take the remainder with a zero divisor.");

    if (strcmp(operation, "+") == 0)
        result = a + b;
    else if (strcmp(operation, "-") == 0)
        result = a - b;
    else if (strcmp(operation, "*") == 0)
        result = a * b;
    else if (strcmp(operation, "/") == 0)
        result = a / b;
    else if (strcmp(operation, "%") == 0)
        result = fmodl(a, b);
    else
        ac_fail(span, "Unexpected binary operator '%s'.", operation);

    if (!isfinite(result))
        ac_fail(span, "Number is out of range.");
    return ac_num(result);
}

static int ac_truth(AcValue value, const char *context, AcSpan span)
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
    if (strcmp(name, "abs") == 0) {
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

static AcCallable ac_prepare_call(
    AcScope *scope,
    const char *name,
    size_t count,
    int call_depth,
    AcSpan span)
{
    AcCallable callable;
    AcFunction *function;
    AcCallableKind builtin_kind;
    size_t arity;

    memset(&callable, 0, sizeof(callable));
    callable.name = name;

    if (scope == NULL || name == NULL)
        ac_fail(span, "Invalid function call.");

    if (strcmp(name, "izpisi") == 0) {
        callable.kind = AC_CALL_PRINT;
        callable.arity = 1;
        ac_check_arity(name, callable.arity, count, span);
        return callable;
    }

    function = ac_find_function(scope, name);
    if (function != NULL) {
        callable.kind = AC_CALL_USER;
        callable.function = function;
        callable.arity = function->parameter_count;
        ac_check_arity(name, callable.arity, count, span);
        if (call_depth >= AC_MAX_CALL_DEPTH)
            ac_fail(span, "Maximum function call depth exceeded.");
        return callable;
    }

    if (!ac_builtin(name, &builtin_kind, &arity))
        ac_fail(span, "Unknown function '%s'.", name);

    callable.kind = builtin_kind;
    callable.arity = arity;
    ac_check_arity(name, arity, count, span);
    return callable;
}

static long double ac_number_argument(
    AcCallable callable,
    const AcValue *arguments,
    size_t index,
    AcSpan span)
{
    if (arguments[index].kind != AC_VALUE_NUMBER)
        ac_fail(span,
            "Argument %zu of '%s' must be a number.",
            index + 1,
            callable.name);
    return arguments[index].as.number;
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

static AcValue ac_invoke(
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

            ac_scope_init(&local, callable.function->closure);
            for (index = 0; index < callable.function->parameter_count; index++)
                ac_bind_local(
                    &local,
                    callable.function->parameters[index],
                    arguments[index],
                    span);

            flow = callable.function->body(&local, call_depth + 1);
            ac_scope_dispose(&local);

            if (flow.kind == AC_NEXT)
                return ac_null();
            if (flow.kind == AC_RETURN)
                return flow.value;
            if (flow.kind == AC_BREAK)
                ac_fail(span, "'break' is only valid inside a loop or switch.");
            ac_fail(span, "'continue' is only valid inside a loop.");
        }
    case AC_CALL_PRINT:
        ac_print_value(arguments[0]);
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
    default:
        ac_fail(span, "Invalid callable.");
    }
}

static int ac_run(AcBlock entry)
{
    AcScope global;
    AcFlow flow;

    if (entry == NULL)
        ac_fail(ac_runtime_span(), "Native entry point is missing.");

    ac_scope_init(&global, NULL);
    flow = entry(&global, 0);
    ac_scope_dispose(&global);

    if (flow.kind == AC_BREAK)
        ac_fail(ac_runtime_span(), "'break' is only valid inside a loop or switch.");
    if (flow.kind == AC_CONTINUE)
        ac_fail(ac_runtime_span(), "'continue' is only valid inside a loop.");
    if (flow.kind == AC_RETURN)
        ac_fail(ac_runtime_span(), "'return' is only valid inside a function.");
    return EXIT_SUCCESS;
}
