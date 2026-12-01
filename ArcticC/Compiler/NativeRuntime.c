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
typedef struct AcArray AcArray;
typedef struct AcObject AcObject;
typedef struct AcModule AcModule;
typedef struct AcType AcType;

typedef enum {
    AC_VALUE_NULL,
    AC_VALUE_NUMBER,
    AC_VALUE_BOOL,
    AC_VALUE_TEXT,
    AC_VALUE_ARRAY,
    AC_VALUE_OBJECT,
    AC_VALUE_MODULE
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
        AcArray *array;
        AcObject *object;
        AcModule *module;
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
    AC_FALLTHROUGH,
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
    AC_CALL_SLEEP,
    AC_CALL_LEN,
    AC_CALL_TYPE
} AcCallableKind;

typedef struct {
    AcCallableKind kind;
    const AcFunction *function;
    const AcType *type;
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

struct AcType {
    const char *name;
    const char *const *fields;
    size_t field_count;
    AcSpan span;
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
    size_t variable_capacity;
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
};

typedef struct AcAllocation {
    void *pointer;
    struct AcAllocation *next;
} AcAllocation;

static AcAllocation *ac_allocations;
static AcModule **ac_modules;
static size_t ac_module_count;
static size_t ac_module_capacity;

static _Noreturn void ac_fail(AcSpan span, const char *format, ...);
static void ac_runtime_cleanup(void);
static void ac_scope_dispose(AcScope *scope);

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

static AcValue ac_array_value(AcArray *array)
{
    AcValue value = ac_null();
    value.kind = AC_VALUE_ARRAY;
    value.as.array = array;
    return value;
}

static AcValue ac_object_value(AcObject *object)
{
    AcValue value = ac_null();
    value.kind = AC_VALUE_OBJECT;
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

static AcFlow ac_fallthrough(void)
{
    AcFlow flow = { AC_FALLTHROUGH, ac_null() };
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

static void *ac_heap_allocate(size_t size, AcSpan span)
{
    AcAllocation *allocation;
    void *pointer;

    if (size == 0)
        size = 1;
    pointer = calloc(1, size);
    if (pointer == NULL)
        ac_fail(span, "Out of memory.");
    allocation = (AcAllocation *)malloc(sizeof(*allocation));
    if (allocation == NULL) {
        free(pointer);
        ac_fail(span, "Out of memory.");
    }
    allocation->pointer = pointer;
    allocation->next = ac_allocations;
    ac_allocations = allocation;
    return pointer;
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
    ac_runtime_cleanup();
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
        return ac_format_number(value.as.number, buffer, sizeof(buffer), span);
    case AC_VALUE_TEXT:
        return value.as.text.length;
    case AC_VALUE_ARRAY:
        return 7;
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
        length = ac_format_number(value.as.number, buffer, sizeof(buffer), span);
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
    bytes = (char *)ac_heap_allocate(total + 1, span);
    offset = ac_append_display(bytes, left, span);
    offset += ac_append_display(bytes + offset, right, span);
    bytes[offset] = '\0';
    return ac_text(bytes, total, 0);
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
        length = ac_format_number(value.as.number, buffer, sizeof(buffer), ac_runtime_span());
        ac_write_stdout(buffer, length);
        return;
    case AC_VALUE_TEXT:
        ac_write_stdout(value.as.text.bytes, value.as.text.length);
        return;
    case AC_VALUE_ARRAY:
        ac_write_stdout("<array>", 7);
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

static void ac_scope_init(AcScope *scope, AcScope *parent)
{
    memset(scope, 0, sizeof(*scope));
    scope->parent = parent;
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
    scope->variable_capacity = 0;
    scope->function_capacity = 0;
    scope->type_count = 0;
    scope->type_capacity = 0;
}

static void ac_runtime_cleanup(void)
{
    AcAllocation *allocation;
    size_t index;

    for (index = 0; index < ac_module_count; index++) {
        if (ac_modules[index] != NULL)
            ac_scope_dispose(&ac_modules[index]->scope);
    }
    free(ac_modules);
    ac_modules = NULL;
    ac_module_count = 0;
    ac_module_capacity = 0;

    while (ac_allocations != NULL) {
        allocation = ac_allocations;
        ac_allocations = allocation->next;
        free(allocation->pointer);
        free(allocation);
    }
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
    if (strcmp(name, "izpisi") == 0 || ac_find_local_function(scope, name) != NULL ||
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
    function->parameter_count = count;
    function->body = body;
    function->closure = scope;
    function->span = span;
}

static void ac_define_type(
    AcScope *scope,
    const char *name,
    const char *const *fields,
    size_t count,
    AcSpan span)
{
    AcType *type;

    if (scope == NULL || name == NULL || (count != 0 && fields == NULL))
        ac_fail(span, "Invalid type declaration.");
    if (strcmp(name, "izpisi") == 0 || ac_find_local_function(scope, name) != NULL ||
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
}

static AcValue ac_array(const AcValue *elements, size_t count, AcSpan span)
{
    AcArray *array;
    size_t bytes;

    if (count != 0 && elements == NULL)
        ac_fail(span, "Missing array elements.");
    if (count > (SIZE_MAX - sizeof(*array)) / sizeof(*array->values))
        ac_fail(span, "Array is too large.");
    bytes = sizeof(*array) + count * sizeof(*array->values);
    array = (AcArray *)ac_heap_allocate(bytes, span);
    array->count = count;
    if (count != 0)
        memcpy(array->values, elements, count * sizeof(*elements));
    return ac_array_value(array);
}

static AcValue *ac_index_slot(AcValue target, AcValue index, AcSpan span)
{
    long double number;
    size_t position;

    if (target.kind != AC_VALUE_ARRAY || target.as.array == NULL)
        ac_fail(span, "Only arrays can be indexed.");
    if (index.kind != AC_VALUE_NUMBER || !isfinite(index.as.number) ||
        truncl(index.as.number) != index.as.number || index.as.number < 0.0L ||
        index.as.number > (long double)SIZE_MAX)
        ac_fail(span, "Array index must be a non-negative whole number.");
    number = index.as.number;
    position = (size_t)number;
    if (position >= target.as.array->count)
        ac_fail(span, "Array index %zu is out of range for length %zu.",
            position, target.as.array->count);
    return &target.as.array->values[position];
}

static AcValue ac_index_get(AcValue target, AcValue index, AcSpan span)
{
    return *ac_index_slot(target, index, span);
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

static AcValue *ac_member_slot(AcValue target, const char *name, AcSpan span)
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

static AcValue ac_member_get(AcValue target, const char *name, AcSpan span)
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
    AcModule *module,
    AcSpan span)
{
    AcVariable *existing;

    if (scope == NULL || alias == NULL || module == NULL)
        ac_fail(span, "Invalid module binding.");
    existing = ac_find_local_variable(scope, alias);
    if (existing != NULL) {
        if (existing->value.kind == AC_VALUE_MODULE && existing->value.as.module == module)
            return;
        ac_fail(span, "Name '%s' is already bound to another value.", alias);
    }
    ac_bind_local(scope, alias, ac_module_value(module), span);
}

static void ac_load_module(
    AcScope *scope,
    const char *key,
    const char *alias,
    AcBlock body,
    int call_depth,
    AcSpan span)
{
    AcModule *module;
    AcVariable *existing;
    AcFlow flow;

    (void)call_depth;
    if (scope == NULL || key == NULL || alias == NULL || body == NULL)
        ac_fail(span, "Invalid module declaration.");

    module = ac_find_module(key);
    existing = ac_find_local_variable(scope, alias);
    if (existing != NULL) {
        if (module != NULL && existing->value.kind == AC_VALUE_MODULE &&
            existing->value.as.module == module)
            return;
        ac_fail(span, "Module alias '%s' is already bound.", alias);
    }
    if (module != NULL) {
        if (module->state == 1)
            ac_fail(span, "Circular module initialization for '%s'.", key);
        ac_bind_module_alias(scope, alias, module, span);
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
    module = (AcModule *)ac_heap_allocate(sizeof(*module), span);
    module->key = key;
    module->state = 1;
    ac_scope_init(&module->scope, NULL);
    ac_modules[ac_module_count++] = module;

    flow = body(&module->scope, 0);
    if (flow.kind == AC_BREAK)
        ac_fail(span, "'break' is only valid inside a loop or switch.");
    if (flow.kind == AC_CONTINUE)
        ac_fail(span, "'continue' is only valid inside a loop.");
    if (flow.kind == AC_FALLTHROUGH)
        ac_fail(span, "'fallthrough' is only valid inside a switch.");
    if (flow.kind == AC_RETURN)
        ac_fail(span, "'return' is only valid inside a function.");
    module->state = 2;
    ac_bind_module_alias(scope, alias, module, span);
}

static int ac_try_number(AcValue value, long double *result)
{
    size_t index;
    size_t digits = 0;
    int dot = 0;
    char *text;
    char *end;
    long double parsed;

    if (value.kind == AC_VALUE_NUMBER) {
        *result = value.as.number;
        return 1;
    }
    if (value.kind != AC_VALUE_TEXT || value.as.text.is_char ||
        value.as.text.bytes == NULL || value.as.text.length == 0)
        return 0;

    index = 0;
    if (value.as.text.bytes[index] == '+' || value.as.text.bytes[index] == '-') {
        index++;
        if (index == value.as.text.length)
            return 0;
    }
    for (; index < value.as.text.length; index++) {
        unsigned char character = (unsigned char)value.as.text.bytes[index];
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
    if (digits == 0 || value.as.text.length == SIZE_MAX)
        return 0;

    text = (char *)malloc(value.as.text.length + 1);
    if (text == NULL)
        ac_fail(ac_runtime_span(), "Out of memory.");
    memcpy(text, value.as.text.bytes, value.as.text.length);
    text[value.as.text.length] = '\0';
    errno = 0;
    end = NULL;
    parsed = strtold(text, &end);
    if (errno == ERANGE || end != text + value.as.text.length || !isfinite(parsed)) {
        free(text);
        return 0;
    }
    free(text);
    *result = parsed;
    return 1;
}

static long double ac_require_number(AcValue value, const char *operation, AcSpan span)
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
    case AC_VALUE_ARRAY:
        return left.as.array == right.as.array;
    case AC_VALUE_OBJECT:
        return left.as.object == right.as.object;
    case AC_VALUE_MODULE:
        return left.as.module == right.as.module;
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
    if (strcmp(operation, "+") == 0 &&
        ((left.kind == AC_VALUE_TEXT && !left.as.text.is_char) ||
         (right.kind == AC_VALUE_TEXT && !right.as.text.is_char)))
        return ac_concat(left, right, span);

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
    } else if (strcmp(name, "len") == 0) {
        *kind = AC_CALL_LEN;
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

static AcCallable ac_prepare_call_in_scope(
    AcScope *scope,
    const char *name,
    size_t count,
    int call_depth,
    AcSpan span,
    int allow_builtins)
{
    AcCallable callable;
    AcScope *current;
    AcFunction *function = NULL;
    AcType *type = NULL;
    AcCallableKind builtin_kind;
    size_t arity;

    memset(&callable, 0, sizeof(callable));
    callable.name = name;

    if (scope == NULL || name == NULL)
        ac_fail(span, "Invalid function call.");

    if (allow_builtins && strcmp(name, "izpisi") == 0) {
        callable.kind = AC_CALL_PRINT;
        callable.arity = 1;
        ac_check_arity(name, callable.arity, count, span);
        return callable;
    }

    for (current = scope; current != NULL; current = current->parent) {
        function = ac_find_local_function(current, name);
        type = ac_find_local_type(current, name);
        if (function != NULL || type != NULL)
            break;
    }
    if (function != NULL || type != NULL) {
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
        ac_check_arity(name, callable.arity, count, span);
        return callable;
    }

    if (!allow_builtins || !ac_builtin(name, &builtin_kind, &arity))
        ac_fail(span, "Unknown function '%s'.", name);

    callable.kind = builtin_kind;
    callable.arity = arity;
    ac_check_arity(name, arity, count, span);
    return callable;
}

static AcCallable ac_prepare_call(
    AcScope *scope,
    const char *name,
    size_t count,
    int call_depth,
    AcSpan span)
{
    return ac_prepare_call_in_scope(scope, name, count, call_depth, span, 1);
}

static AcCallable ac_prepare_member_call(
    AcValue target,
    const char *name,
    size_t count,
    int call_depth,
    AcSpan span)
{
    if (target.kind != AC_VALUE_MODULE || target.as.module == NULL)
        ac_fail(span, "Only modules provide callable members.");
    if (target.as.module->state != 2)
        ac_fail(span, "Module callable '%s' is unavailable while loading.", name);
    return ac_prepare_call_in_scope(
        &target.as.module->scope, name, count, call_depth, span, 0);
}

static long double ac_number_argument(
    AcCallable callable,
    const AcValue *arguments,
    size_t index,
    AcSpan span)
{
    long double number;
    if (!ac_try_number(arguments[index], &number))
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
            object = (AcObject *)ac_heap_allocate(bytes, span);
            object->type_name = callable.type->name;
            object->field_names = callable.type->fields;
            object->field_count = callable.type->field_count;
            if (object->field_count != 0)
                memcpy(object->fields, arguments,
                    object->field_count * sizeof(*arguments));
            return ac_object_value(object);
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
    case AC_CALL_LEN:
        if (arguments[0].kind != AC_VALUE_ARRAY || arguments[0].as.array == NULL)
            ac_fail(span, "Argument 1 of 'len' must be an array.");
        return ac_num((long double)arguments[0].as.array->count);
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
    if (flow.kind == AC_FALLTHROUGH)
        ac_fail(ac_runtime_span(), "'fallthrough' is only valid inside a switch.");
    if (flow.kind == AC_RETURN)
        ac_fail(ac_runtime_span(), "'return' is only valid inside a function.");
    ac_runtime_cleanup();
    return EXIT_SUCCESS;
}
