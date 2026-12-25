/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

/* Appended to the native runtime when building the packaged executable.
 * See compiler/hosted/format.md. The program and its metadata are immutable
 * after decoding. Each invocation has private registers and GC roots. */
typedef struct AcHostedImage AcHostedImage;
typedef struct AcHostedBlock {
    const AcHostedImage *image;
    uint32_t variables, registers, calls, word_count;
    uint32_t *words;
    const unsigned char *entry;
} AcHostedBlock;

typedef struct {
    uint32_t count;
    const char **names;
    int has_positional;
} AcHostedNames;

typedef struct {
    const char *name;
    AcHostedNames parameters;
    uint32_t required, exported, body;
    AcValue *defaults;
} AcHostedFunction;

typedef struct {
    const char *name;
    AcHostedNames fields;
    uint32_t exported;
} AcHostedType;

typedef struct {
    const char *key, *alias;
    uint32_t slot, explicit_exports, body;
} AcHostedModule;

/* Image storage is independent of every thread's managed heap. Release it
 * only after ac_run has joined workers and finished disposing their scopes. */
typedef struct AcHostedStorage {
    struct AcHostedStorage *next;
    _Alignas(max_align_t) unsigned char data[];
} AcHostedStorage;

struct AcHostedImage {
    AcHostedStorage *storage;
    uint32_t string_count, span_count, literal_count, table_count;
    uint32_t function_count, type_count, module_count, block_count;
    AcText *strings;
    AcSpan *spans;
    AcValue *literals;
    AcHostedNames *tables;
    AcHostedFunction *functions;
    AcHostedType *types;
    AcHostedModule *modules;
    AcHostedBlock *blocks;
};

typedef struct {
    const unsigned char *data;
    size_t remaining;
} AcHostedReader;

static void ac_host_require(int valid)
{
    if (!valid)
        ac_fail(ac_runtime_span(), "Invalid or incomplete ArcticC hosted program.");
}

static void *ac_host_allocate(AcHostedImage *image, size_t count, size_t size)
{
    if (count == 0)
        return NULL;
    ac_host_require(count <= (SIZE_MAX - sizeof(AcHostedStorage)) / size);
    AcHostedStorage *storage = calloc(1, sizeof(*storage) + count * size);
    if (!storage)
        ac_fail(ac_runtime_span(), "Out of memory loading hosted program.");
    storage->next = image->storage;
    image->storage = storage;
    return storage->data;
}

static uint32_t ac_host_read(AcHostedReader *reader)
{
    const unsigned char *p = reader->data;
    ac_host_require(reader->remaining >= 4);
    reader->data += 4;
    reader->remaining -= 4;
    return (uint32_t)p[0] | (uint32_t)p[1] << 8 | (uint32_t)p[2] << 16 | (uint32_t)p[3] << 24;
}

static uint32_t ac_host_id(AcHostedReader *reader, uint32_t limit)
{
    uint32_t id = ac_host_read(reader);
    ac_host_require(id < limit);
    return id;
}

static uint32_t ac_host_count(AcHostedReader *reader, size_t minimum_words)
{
    uint32_t count = ac_host_read(reader);
    ac_host_require(count <= reader->remaining / 4 / minimum_words);
    return count;
}

static const char *ac_host_string(AcHostedReader *reader, const AcHostedImage *image)
{
    return image->strings[ac_host_id(reader, image->string_count)].bytes;
}

static AcValue ac_host_literal(AcHostedReader *reader, const AcHostedImage *image)
{
    uint32_t kind = ac_host_read(reader);
    uint32_t data = ac_host_read(reader);
    switch (kind) {
    case 0:
        return ac_null();
    case 1:
        ac_host_require(data <= 1);
        return ac_bool(data);
    case 2:
        return ac_int((int32_t)data);
    case 3: {
        ac_host_require(data < image->string_count);
        AcText text = image->strings[data];
        char *end;
        long double value = strtold(text.bytes, &end);
        ac_host_require(text.length && end == text.bytes + text.length && isfinite(value));
        return ac_num(value);
    }
    case 4:
    case 5: {
        ac_host_require(data < image->string_count);
        AcText text = image->strings[data];
        return ac_text(text.bytes, text.length, kind == 5);
    }
    default:
        ac_fail(ac_runtime_span(), "Invalid literal in ArcticC hosted program.");
    }
}

static void ac_host_metadata(AcHostedReader *reader, AcHostedImage *image)
{
    image->string_count = ac_host_count(reader, 1);
    image->strings = ac_host_allocate(image, image->string_count, sizeof(*image->strings));
    for (uint32_t i = 0; i < image->string_count; ++i) {
        size_t length = ac_host_read(reader);
        ac_host_require(length <= reader->remaining);
        char *bytes = ac_host_allocate(image, length + 1, 1);
        memcpy(bytes, reader->data, length);
        image->strings[i] = (AcText){ bytes, length, 0 };
        reader->data += length;
        reader->remaining -= length;
    }
    ac_host_require(image->string_count && image->strings[0].length == 0);

    image->span_count = ac_host_count(reader, 3);
    image->spans = ac_host_allocate(image, image->span_count, sizeof(*image->spans));
    for (uint32_t i = 0; i < image->span_count; ++i) {
        image->spans[i].file = ac_host_string(reader, image);
        image->spans[i].line = (int)ac_host_read(reader);
        image->spans[i].column = (int)ac_host_read(reader);
    }

    image->literal_count = ac_host_count(reader, 2);
    image->literals = ac_host_allocate(image, image->literal_count, sizeof(*image->literals));
    for (uint32_t i = 0; i < image->literal_count; ++i)
        image->literals[i] = ac_host_literal(reader, image);
    ac_host_require(image->literal_count && image->literals[0].kind == AC_VALUE_NULL);

    image->table_count = ac_host_count(reader, 1);
    image->tables = ac_host_allocate(image, image->table_count, sizeof(*image->tables));
    for (uint32_t i = 0; i < image->table_count; ++i) {
        AcHostedNames *table = &image->tables[i];
        table->count = ac_host_count(reader, 1);
        table->names = ac_host_allocate(image, table->count, sizeof(*table->names));
        for (uint32_t j = 0; j < table->count; ++j) {
            uint32_t id = ac_host_id(reader, image->string_count);
            if (id == 0)
                table->has_positional = 1;
            else
                table->names[j] = image->strings[id].bytes;
        }
    }
    ac_host_require(image->table_count && image->tables[0].count == 0);

    image->function_count = ac_host_count(reader, 5);
    image->functions = ac_host_allocate(image, image->function_count, sizeof(*image->functions));
    for (uint32_t i = 0; i < image->function_count; ++i) {
        AcHostedFunction *function = &image->functions[i];
        function->name = ac_host_string(reader, image);
        function->parameters = image->tables[ac_host_id(reader, image->table_count)];
        function->required = ac_host_read(reader);
        ac_host_require(!function->parameters.has_positional && function->required <= function->parameters.count);
        function->exported = ac_host_id(reader, 2);
        function->body = ac_host_read(reader);
        uint32_t optional = function->parameters.count - function->required;
        ac_host_require(optional <= reader->remaining / 4);
        function->defaults = ac_host_allocate(image, optional, sizeof(*function->defaults));
        for (uint32_t j = 0; j < optional; ++j)
            function->defaults[j] = image->literals[ac_host_id(reader, image->literal_count)];
    }

    image->type_count = ac_host_count(reader, 3);
    image->types = ac_host_allocate(image, image->type_count, sizeof(*image->types));
    for (uint32_t i = 0; i < image->type_count; ++i) {
        AcHostedType *type = &image->types[i];
        type->name = ac_host_string(reader, image);
        type->fields = image->tables[ac_host_id(reader, image->table_count)];
        ac_host_require(!type->fields.has_positional);
        type->exported = ac_host_id(reader, 2);
    }

    image->module_count = ac_host_count(reader, 5);
    image->modules = ac_host_allocate(image, image->module_count, sizeof(*image->modules));
    for (uint32_t i = 0; i < image->module_count; ++i) {
        AcHostedModule *module = &image->modules[i];
        module->key = ac_host_string(reader, image);
        module->alias = ac_host_string(reader, image);
        module->slot = ac_host_read(reader);
        module->explicit_exports = ac_host_id(reader, 2);
        module->body = ac_host_read(reader);
    }
}

typedef enum {
    AC_OP_END, AC_OP_LITERAL, AC_OP_GET, AC_OP_UNARY, AC_OP_BINARY,
    AC_OP_ARRAY, AC_OP_INDEX, AC_OP_MEMBER, AC_OP_PREPARE, AC_OP_PREPARE_MEMBER,
    AC_OP_INVOKE, AC_OP_TRUTH, AC_OP_BRANCH_FALSE, AC_OP_BRANCH_TRUE, AC_OP_JUMP,
    AC_OP_BRANCH_EQUAL, AC_OP_ASSIGN, AC_OP_CHECK_INDEX, AC_OP_SET_INDEX,
    AC_OP_CHECK_MEMBER, AC_OP_SET_MEMBER, AC_OP_DEFINE, AC_OP_DEFINE_TYPE,
    AC_OP_LOAD_MODULE, AC_OP_RETURN, AC_OP_SAFE, AC_OP_CHECK_RETURN
} AcHostedOpcode;

/* Sizes in words, including opcode and span. */
static const uint8_t ac_host_width[] = {
    [AC_OP_END] = 2, [AC_OP_LITERAL] = 4, [AC_OP_GET] = 5, [AC_OP_UNARY] = 5,
    [AC_OP_BINARY] = 6, [AC_OP_ARRAY] = 5, [AC_OP_INDEX] = 5, [AC_OP_MEMBER] = 5,
    [AC_OP_PREPARE] = 6, [AC_OP_PREPARE_MEMBER] = 7, [AC_OP_INVOKE] = 6,
    [AC_OP_TRUTH] = 5, [AC_OP_BRANCH_FALSE] = 5, [AC_OP_BRANCH_TRUE] = 5,
    [AC_OP_JUMP] = 3, [AC_OP_BRANCH_EQUAL] = 5, [AC_OP_ASSIGN] = 5,
    [AC_OP_CHECK_INDEX] = 4, [AC_OP_SET_INDEX] = 5, [AC_OP_CHECK_MEMBER] = 4,
    [AC_OP_SET_MEMBER] = 5, [AC_OP_DEFINE] = 3, [AC_OP_DEFINE_TYPE] = 3,
    [AC_OP_LOAD_MODULE] = 3, [AC_OP_RETURN] = 3, [AC_OP_SAFE] = 2, [AC_OP_CHECK_RETURN] = 2
};

static int ac_host_range(uint32_t base, uint32_t count, uint32_t registers)
{
    return !count || (base < registers && count <= registers - base);
}

/* Check operands before executing any program code. A second pass over the
 * branch targets distinguishes an instruction from a word inside its operands. */
static void ac_host_validate(AcHostedBlock *block)
{
    const AcHostedImage *image = block->image;
    const uint32_t n = block->word_count, r = block->registers, s = image->string_count;
    ac_host_require(n >= 2 && r <= n && block->variables <= s);
    unsigned char *starts = calloc(n, 1);
    if (!starts)
        ac_fail(ac_runtime_span(), "Out of memory validating hosted program.");

    for (uint32_t pc = 0; pc < n; ) {
        starts[pc] = 1;
        uint32_t op = block->words[pc];
        ac_host_require(op <= AC_OP_CHECK_RETURN && ac_host_width[op] <= n - pc);
        ac_host_require(block->words[pc + 1] < image->span_count);
        const uint32_t *a = block->words + pc + 2;
        pc += ac_host_width[op];
        ac_host_require((op == AC_OP_END) == (pc == n));
        switch (op) {
        case AC_OP_LITERAL:
            ac_host_require(a[0] < r && a[1] < image->literal_count);
            break;
        case AC_OP_GET:
            ac_host_require(a[0] < r && (a[1] == UINT32_MAX || a[1] < block->variables) && a[2] < s);
            break;
        case AC_OP_UNARY:
        case AC_OP_TRUTH:
        case AC_OP_SET_MEMBER:
            ac_host_require(a[0] < r && a[1] < s && a[2] < r);
            break;
        case AC_OP_BINARY:
            ac_host_require(a[0] < r && a[1] <= AC_BINARY_REMAINDER && a[2] < r && a[3] < r);
            break;
        case AC_OP_ARRAY:
            ac_host_require(a[0] < r && ac_host_range(a[1], a[2], r));
            break;
        case AC_OP_INDEX:
        case AC_OP_SET_INDEX:
            ac_host_require(a[0] < r && a[1] < r && a[2] < r);
            break;
        case AC_OP_MEMBER:
            ac_host_require(a[0] < r && a[1] < r && a[2] < s);
            break;
        case AC_OP_PREPARE:
        case AC_OP_PREPARE_MEMBER: {
            const uint32_t *call = a + (op == AC_OP_PREPARE_MEMBER ? 2 : 1);
            ac_host_require(a[0] < r && (op == AC_OP_PREPARE || a[1] < r));
            ac_host_require(call[0] < s && call[1] <= r && call[2] < image->table_count);
            ac_host_require(!call[2] || image->tables[call[2]].count == call[1]);
            if (block->calls <= a[0])
                block->calls = a[0] + 1;
            break;
        }
        case AC_OP_INVOKE:
            ac_host_require(a[0] < r && a[1] < block->calls && ac_host_range(a[2], a[3], r));
            break;
        case AC_OP_BRANCH_FALSE:
        case AC_OP_BRANCH_TRUE:
            ac_host_require(a[0] < s && a[1] < r);
            break;
        case AC_OP_BRANCH_EQUAL:
        case AC_OP_CHECK_INDEX:
            ac_host_require(a[0] < r && a[1] < r);
            break;
        case AC_OP_ASSIGN:
            ac_host_require(a[0] < block->variables && a[1] < s && a[2] < r);
            break;
        case AC_OP_CHECK_MEMBER:
            ac_host_require(a[0] < r && a[1] < s);
            break;
        case AC_OP_DEFINE:
            ac_host_require(a[0] < image->function_count);
            break;
        case AC_OP_DEFINE_TYPE:
            ac_host_require(a[0] < image->type_count);
            break;
        case AC_OP_LOAD_MODULE:
            ac_host_require(a[0] < image->module_count && image->modules[a[0]].slot < block->variables);
            break;
        case AC_OP_RETURN:
            ac_host_require(a[0] < r);
            break;
        }
    }
    for (uint32_t pc = 0; pc < n; ) {
        uint32_t op = block->words[pc];
        pc += ac_host_width[op];
        if (op == AC_OP_JUMP || op == AC_OP_BRANCH_TRUE ||
            op == AC_OP_BRANCH_FALSE || op == AC_OP_BRANCH_EQUAL) {
            uint32_t target = block->words[pc - 1];
            ac_host_require(target < n && starts[target]);
        }
    }
    free(starts);
}


/* One ABI entry and unwind record covers all compiler-generated function
 * bodies. This section is linked read/execute only. The compiler fills the
 * reserved area in its output file, never in the running process. */
enum { AC_AOT_CAPACITY = 524288 };
extern const unsigned char ac_aot_code[];
extern void ac_aot_enter(void *frame, const unsigned char *entry);
__asm__(
#ifdef _WIN32
    ".section .accode,\"xr\"\n"
    ".globl ac_aot_enter\n"
    ".seh_proc ac_aot_enter\n"
    "ac_aot_enter:\n"
    "pushq %rbx\n"
    ".seh_pushreg %rbx\n"
    "subq $32, %rsp\n"
    ".seh_stackalloc 32\n"
    ".seh_endprologue\n"
    "movq %rcx, %rbx\n"
    "jmp *%rdx\n"
#else
    ".pushsection .accode,\"ax\",@progbits\n"
    ".hidden ac_aot_enter,ac_aot_code\n"
    ".globl ac_aot_enter\n"
    ".type ac_aot_enter, @function\n"
    "ac_aot_enter:\n"
    ".cfi_startproc\n"
    "pushq %rbx\n"
    ".cfi_def_cfa_offset 16\n"
    ".cfi_offset %rbx, -16\n"
    "subq $32, %rsp\n"
    ".cfi_def_cfa_offset 48\n"
    "movq %rdi, %rbx\n"
    "jmp *%rsi\n"
#endif
    ".balign 16\n"
    ".ascii \"ArcticC-aot-x641\"\n"
    ".globl ac_aot_code\n"
    "ac_aot_code:\n"
    ".space 524288, 0xcc\n"
    "addq $32, %rsp\n"
#ifndef _WIN32
    ".cfi_def_cfa_offset 16\n"
#endif
    "popq %rbx\n"
#ifndef _WIN32
    ".cfi_def_cfa_offset 8\n"
    ".cfi_restore %rbx\n"
#endif
    "ret\n"
#ifdef _WIN32
    ".seh_endproc\n"
    ".text\n"
#else
    ".cfi_endproc\n"
    ".size ac_aot_enter, .-ac_aot_enter\n"
    ".popsection\n"
#endif
);

static void ac_host_decode(AcHostedReader *reader, AcHostedImage *image, int native)
{
    ac_host_metadata(reader, image);
    image->block_count = ac_host_count(reader, 5);
    ac_host_require(image->block_count != 0);
    image->blocks = ac_host_allocate(image, image->block_count, sizeof(*image->blocks));
    for (uint32_t i = 0; i < image->block_count; ++i) {
        AcHostedBlock *block = &image->blocks[i];
        block->image = image;
        block->variables = ac_host_read(reader);
        block->registers = ac_host_read(reader);
        if (native) {
            block->calls = ac_host_read(reader);
            uint32_t start = ac_host_read(reader);
            uint32_t end = ac_host_read(reader);
            ac_host_require(start < end && end <= AC_AOT_CAPACITY && end - start >= 9 &&
                block->variables <= image->string_count && block->registers <= AC_AOT_CAPACITY &&
                block->calls <= block->registers && !(start & 3) &&
                !memcmp(ac_aot_code + start, "\xf3\x0f\x1e\xfa", 4));
            block->entry = ac_aot_code + start;
            continue;
        }
        block->word_count = ac_host_count(reader, 1);
        block->words = ac_host_allocate(image, block->word_count, sizeof(*block->words));
        for (uint32_t j = 0; j < block->word_count; ++j)
            block->words[j] = ac_host_read(reader);
        ac_host_validate(block);
    }
    ac_host_require(reader->remaining == 0);
    for (uint32_t i = 0; i < image->function_count; ++i) {
        const AcHostedFunction *function = &image->functions[i];
        ac_host_require(function->body < image->block_count &&
            function->parameters.count <= image->blocks[function->body].variables);
    }
    for (uint32_t i = 0; i < image->module_count; ++i)
        ac_host_require(image->modules[i].body < image->block_count);
}

/* Only the initial thread of an explicitly started debug image owns the
 * console. Background worker tasks never compete for debugger commands. */
static AC_TLS int ac_debug_active, ac_debug_step, ac_debug_depth, ac_debug_target;
static AC_TLS AcSpan ac_debug_previous, ac_debug_origin;
static AC_TLS AcSpan ac_debug_breaks[64];
static AC_TLS size_t ac_debug_count;

/* File pointers refer to interned image strings, which outlive the session.
 * A line without a filename applies in every file. */
static void ac_debug_add(const AcHostedImage *image, char *spec)
{
    char *colon = strrchr(spec, ':');
    char *number = colon ? colon + 1 : spec;
    char *end;
    errno = 0;
    long line = strtol(number, &end, 10);
    if (errno || end == number || *end || line < 0 || line > INT_MAX ||
        (colon && (colon == spec || !line))) {
        fputs("Expected a line number or file:line (0 clears all).\n", stderr);
        return;
    }
    if (!line) { ac_debug_count = 0; return; }
    const char *file = NULL;
    if (colon) {
        *colon = 0;
        size_t length = strlen(spec);
        for (uint32_t i = 0; i < image->span_count; ++i) {
            const char *path = image->spans[i].file;
            size_t n = strlen(path);
            if (n < length || strcmp(path + n - length, spec)) continue;
            if (n > length && path[n - length - 1] != '/' && path[n - length - 1] != '\\') continue;
            if (file && file != path) {
                fputs("Ambiguous filename. Use the complete source path.\n", stderr);
                return;
            }
            file = path;
        }
        if (!file) { fputs("Unknown source file.\n", stderr); return; }
    }
    for (size_t i = 0; i < ac_debug_count; ++i)
        if (ac_debug_breaks[i].file == file && ac_debug_breaks[i].line == line) return;
    if (ac_debug_count == sizeof(ac_debug_breaks) / sizeof(*ac_debug_breaks)) {
        fputs("Breakpoint list full. Use b 0 to clear.\n", stderr);
        return;
    }
    ac_debug_breaks[ac_debug_count++] = (AcSpan){ .file = file, .line = (int)line };
}

static void ac_debug_locals(const AcScope *scope)
{
    for (size_t i = 0; i < scope->variable_count; ++i) {
        const AcVariable *variable = &scope->variables[i];
        if (!variable->name) continue;
        const AcValue *value = &variable->value;
        fprintf(stderr, "%s = ", variable->name);
        switch (value->kind) {
        case AC_VALUE_BOOL: fputs(value->as.boolean ? "true" : "false", stderr); break;
        case AC_VALUE_NULL: fputs("null", stderr); break;
        case AC_VALUE_NUMBER: {
            char text[128];
            size_t n = ac_format_number(ac_number_value(value), text, sizeof(text), ac_runtime_span());
            fwrite(text, 1, n, stderr);
            break;
        }
        case AC_VALUE_TEXT:
            for (size_t j = 0; j < value->as.text.length && j < 128; j++) {
                unsigned char ch = (unsigned char)value->as.text.bytes[j];
                fputc(ch < 32 || ch == 127 ? '?' : ch, stderr);
            }
            if (value->as.text.length > 128) fputs("...", stderr);
            break;
        case AC_VALUE_ARRAY: fputs("<array>", stderr); break;
        case AC_VALUE_LIST: fputs("<list>", stderr); break;
        case AC_VALUE_DICT: fputs("<dict>", stderr); break;
        default: fputs("<object>", stderr); break;
        }
        fputc('\n', stderr);
    }
}

static void ac_debug_line(const AcHostedImage *image, AcSpan span, const AcScope *scope, int depth)
{
    if (span.line < 1 || (ac_debug_previous.file == span.file &&
        ac_debug_previous.line == span.line && ac_debug_depth == depth)) return;
    ac_debug_previous = span;
    ac_debug_depth = depth;
    int stop = ac_debug_step == 's' || (ac_debug_step == 'f' && depth < ac_debug_target) ||
        (ac_debug_step == 'n' && (depth < ac_debug_target || (depth == ac_debug_target &&
            (span.file != ac_debug_origin.file || span.line != ac_debug_origin.line))));
    for (size_t i = 0; !stop && i < ac_debug_count; ++i)
        stop = ac_debug_breaks[i].line == span.line &&
            (!ac_debug_breaks[i].file || ac_debug_breaks[i].file == span.file);
    if (!stop) return;
    fflush(stdout);
    fprintf(stderr, "Stopped at %s:%d:%d (depth %d)\n", span.file, span.line, span.column, depth);
    for (;;) {
        fputs("[s]tep [n]ext [f]inish [c]ontinue [b [file:]N] break [l]ocals [q]uit > ", stderr);
        fflush(stderr);
        char command[1024];
        if (!fgets(command, sizeof(command), stdin)) { ac_debug_active = 0; return; }
        if (!strchr(command, '\n') && !feof(stdin)) {
            int ch;
            while ((ch = getchar()) != '\n' && ch != EOF) { }
            fputs("Debugger command too long.\n", stderr);
            continue;
        }
        command[strcspn(command, "\r\n")] = 0;
        if (!strcmp(command, "q")) exit(130);
        if (!strcmp(command, "f") && !depth) {
            fputs("Already at the outermost frame.\n", stderr);
            continue;
        }
        if (command[0] && !command[1] && strchr("scnf", command[0])) {
            ac_debug_step = command[0];
            ac_debug_target = depth;
            ac_debug_origin = span;
            return;
        }
        if (!strcmp(command, "l")) ac_debug_locals(scope);
        else if (!strcmp(command, "b")) {
            fprintf(stderr, "Breakpoints: %zu\n", ac_debug_count);
            for (size_t i = 0; i < ac_debug_count; ++i)
                fprintf(stderr, "%s:%d\n", ac_debug_breaks[i].file ? ac_debug_breaks[i].file : "*",
                    ac_debug_breaks[i].line);
        } else if (command[0] == 'b' && command[1] == ' ') ac_debug_add(image, command + 2);
    }
}

typedef struct AcNativeFrame AcNativeFrame;
typedef int (*AcNativeOperation)(AcNativeFrame *, const uint32_t *);
struct AcNativeFrame {
    const AcNativeOperation *operations; /* first field, used by emitted x64 calls */
    const AcHostedImage *image;
    AcScope *scope;
    int depth;
    AcRootFrame *roots;
    AcValue *values;
    AcCallable *calls;
    uint32_t pending;
    AcFlow flow;
};

/* The compiler emits a direct call to a specialized routine for each
 * operation. The bytecode fallback shares the same semantics. */
static inline __attribute__((always_inline))
int ac_host_operation(AcNativeFrame *f, const uint32_t *operands, AcHostedOpcode op)
{
    const AcHostedImage *image = f->image;
    const AcText *strings = image->strings;
    AcValue *values = f->values;
    AcCallable *calls = f->calls;
    AcScope *scope = f->scope;
    int call_depth = f->depth;
    AcSpan span = image->spans[operands[0]];
    const uint32_t *a = operands + 1;
    if (ac_debug_active && operands[0]) ac_debug_line(image, span, scope, call_depth);
    switch (op) {
    case AC_OP_END:
    case AC_OP_JUMP:
        return 0;
    case AC_OP_LITERAL:
        values[a[0]] = image->literals[a[1]];
        break;
    case AC_OP_GET:
        values[a[0]] = ac_get(scope, a[1] == UINT32_MAX ? AC_NO_VARIABLE_SLOT : a[1],
            strings[a[2]].bytes, span);
        break;
    case AC_OP_UNARY:
        values[a[0]] = ac_unary(strings[a[1]].bytes, values[a[2]], span);
        break;
    case AC_OP_BINARY:
        values[a[0]] = ac_binary((AcBinaryOperator)a[1], &values[a[2]], &values[a[3]], span);
        break;
    case AC_OP_ARRAY:
        values[a[0]] = ac_array(a[2] ? values + a[1] : NULL, a[2], span);
        break;
    case AC_OP_INDEX:
        values[a[0]] = ac_index_get(values[a[1]], values[a[2]], span);
        break;
    case AC_OP_MEMBER:
        values[a[0]] = ac_member_get(values[a[1]], strings[a[2]].bytes, span);
        break;
    case AC_OP_PREPARE:
    case AC_OP_PREPARE_MEMBER: {
        /* Validate names and arity before evaluating argument expressions.
         * Nested calls keep their own prepared callable until consumed. */
        AcCallable *call = &calls[a[0]];
        ac_host_require(!call->name);
        if (op == AC_OP_PREPARE)
            *call = ac_prepare_call(scope, strings[a[1]].bytes, a[2],
                image->tables[a[3]].names, call_depth, span);
        else
            *call = ac_prepare_member_call(values[a[1]], strings[a[2]].bytes, a[3],
                image->tables[a[4]].names, call_depth, span);
        ++f->pending;
        break;
    }
    case AC_OP_INVOKE: {
        AcCallable *call = &calls[a[1]];
        ac_host_require(call->name && call->arity == a[3]);
        values[a[0]] = ac_invoke(*call, a[3] ? values + a[2] : NULL, call_depth, span);
        call->name = NULL;
        --f->pending;
        break;
    }
    case AC_OP_TRUTH:
        values[a[0]] = ac_bool(ac_truth(values[a[2]], strings[a[1]].bytes, span));
        break;
    case AC_OP_BRANCH_FALSE:
    case AC_OP_BRANCH_TRUE:
        return ac_truth(values[a[1]], strings[a[0]].bytes, span) == (op == AC_OP_BRANCH_TRUE);
    case AC_OP_BRANCH_EQUAL:
        return ac_equal(values[a[0]], values[a[1]]);
    case AC_OP_ASSIGN:
        ac_assign(scope, a[0], strings[a[1]].bytes, values[a[2]], span);
        break;
    case AC_OP_CHECK_INDEX:
        ac_check_index_assignment(values[a[0]], values[a[1]], span);
        break;
    case AC_OP_SET_INDEX:
        ac_index_assign(values[a[0]], values[a[1]], values[a[2]], span);
        break;
    case AC_OP_CHECK_MEMBER:
        (void)ac_member_slot(values[a[0]], strings[a[1]].bytes, span);
        break;
    case AC_OP_SET_MEMBER:
        *ac_member_slot(values[a[0]], strings[a[1]].bytes, span) = values[a[2]];
        break;
    case AC_OP_DEFINE: {
        /* Declaration tables can move when they grow. A prepared call
         * may reference those tables only within a single expression. */
        ac_host_require(!f->pending);
        const AcHostedFunction *function = &image->functions[a[0]];
        AcBlock body = &image->blocks[function->body];
        ac_define(scope, function->name, function->parameters.names, function->required,
            function->defaults, function->parameters.count, body->variables, function->exported, body, span);
        break;
    }
    case AC_OP_DEFINE_TYPE: {
        ac_host_require(!f->pending);
        const AcHostedType *type = &image->types[a[0]];
        ac_define_type(scope, type->name, type->fields.names, type->fields.count, type->exported, span);
        break;
    }
    case AC_OP_LOAD_MODULE: {
        const AcHostedModule *module = &image->modules[a[0]];
        AcBlock body = &image->blocks[module->body];
        ac_load_module(scope, module->key, module->alias, module->slot, body->variables,
            module->explicit_exports, body, call_depth, span);
        break;
    }
    case AC_OP_CHECK_RETURN:
        if (call_depth == 0)
            ac_fail(span, "'return' is only valid inside a function.");
        break;
    case AC_OP_RETURN:
        f->flow = ac_return(values[a[0]]);
        return 0;
    case AC_OP_SAFE:
        ac_host_require(!f->pending);
#ifdef ARCTICC_HOSTED_WEB
        if (ac_web_deadline && !ac_network_remaining(ac_web_deadline))
            ac_fail(span, "Web handler timed out.");
#endif
        ac_gc_safepoint(f->roots);
        break;
    }
    return 0;
}

#define AC_OPERATIONS(X) \
    X(LITERAL) X(GET) X(UNARY) X(BINARY) X(ARRAY) X(INDEX) X(MEMBER) \
    X(PREPARE) X(PREPARE_MEMBER) X(INVOKE) X(TRUTH) X(BRANCH_FALSE) X(BRANCH_TRUE) \
    X(JUMP) X(BRANCH_EQUAL) X(ASSIGN) X(CHECK_INDEX) X(SET_INDEX) X(CHECK_MEMBER) \
    X(SET_MEMBER) X(DEFINE) X(DEFINE_TYPE) X(LOAD_MODULE) X(RETURN) X(SAFE) X(CHECK_RETURN)
#define AC_THUNK(name) \
    static int ac_op_##name(AcNativeFrame *f, const uint32_t *data) \
    { return ac_host_operation(f, data, AC_OP_##name); }
AC_OPERATIONS(AC_THUNK)
#undef AC_THUNK
#define AC_ENTRY(name) [AC_OP_##name] = ac_op_##name,
static const AcNativeOperation ac_operations[] = { AC_OPERATIONS(AC_ENTRY) };
#undef AC_ENTRY
#undef AC_OPERATIONS

static AcFlow ac_execute(AcBlock block, AcScope *scope, int call_depth)
{
    AcValue *values = block->registers ? calloc(block->registers, sizeof(*values)) : NULL;
    AcCallable *calls = block->calls ? calloc(block->calls, sizeof(*calls)) : NULL;
    if ((block->registers && !values) || (block->calls && !calls))
        ac_fail(ac_runtime_span(), "Out of memory entering hosted function.");

    AcRootFrame roots;
    ac_gc_enter(&roots, scope, values, block->registers);
#ifdef ARCTICC_HOSTED_WEB
    roots.calls = calls;
#endif
    AcNativeFrame frame = { ac_operations, block->image, scope, call_depth, &roots, values, calls, 0, ac_next() };
    if (block->entry) {
        ac_aot_enter(&frame, block->entry);
    } else {
        const uint32_t *ip = block->words;
        for (;;) {
            uint32_t op = ip[0];
            if (op == AC_OP_END) break;
            if (op == AC_OP_JUMP) {
                if (ac_debug_active) ac_op_JUMP(&frame, ip + 1);
                ip = block->words + ip[2];
                continue;
            }
            int branch = ac_operations[op](&frame, ip + 1);
            if (op == AC_OP_RETURN) break;
            ip = branch ? block->words + ip[4] : ip + ac_host_width[op];
        }
    }
    ac_host_require(!frame.pending);
    AcFlow result = ac_gc_leave(&roots, frame.flow);
    free(calls);
    free(values);
    return result;
}

static void ac_host_load(AcHostedImage *image)
{
#ifdef _WIN32
    wchar_t path[32768];
    DWORD length = GetModuleFileNameW(NULL, path, sizeof(path) / sizeof(*path));
    if (!length || length >= sizeof(path) / sizeof(*path))
        ac_fail(ac_runtime_span(), "Could not locate hosted executable.");
    FILE *file = _wfopen(path, L"rb");
#else
    FILE *file = fopen("/proc/self/exe", "rb");
#endif
    if (!file)
        ac_fail(ac_runtime_span(), "Could not open hosted executable: %s.", strerror(errno));

    unsigned char footer[12];
#ifdef _WIN32
    ac_host_require(_fseeki64(file, -(int64_t)sizeof(footer), SEEK_END) == 0);
#else
    ac_host_require(fseeko(file, -(int64_t)sizeof(footer), SEEK_END) == 0);
#endif
    ac_host_require(fread(footer, 1, sizeof(footer), file) == sizeof(footer));
    int native = !memcmp(footer + 4, "AC64A00", 7);
    int debugger = footer[11] == 'D';
    ac_host_require((native || !memcmp(footer + 4, "ACBC000", 7)) && (debugger || footer[11] == '1'));
    const char *debug = debugger ? getenv("ARCTICC_DEBUG") : NULL;
    ac_debug_active = debug && !strcmp(debug, "1");
    ac_debug_step = 's';
    AcHostedReader reader = { footer, sizeof(footer) };
    uint32_t count = ac_host_read(&reader);
    int64_t offset = -(int64_t)sizeof(footer) - count;
#ifdef _WIN32
    ac_host_require(count && _fseeki64(file, offset, SEEK_END) == 0);
#else
    ac_host_require(count && fseeko(file, offset, SEEK_END) == 0);
#endif
    unsigned char *payload = malloc(count);
    if (!payload)
        ac_fail(ac_runtime_span(), "Out of memory reading hosted program.");
    ac_host_require(fread(payload, 1, count, file) == count);
    fclose(file);
    reader = (AcHostedReader){ payload, count };
    ac_host_decode(&reader, image, native);
    free(payload);
}

#ifdef _WIN32
int wmain(int argc, AcArgumentChar **argv)
#else
int main(int argc, AcArgumentChar **argv)
#endif
{
    AcHostedImage image = { 0 };
    ac_host_load(&image);
    int result = ac_run(image.blocks, image.blocks[0].variables, argc, argv);
    while (image.storage) {
        AcHostedStorage *storage = image.storage;
        image.storage = storage->next;
        free(storage);
    }
    return result;
}
