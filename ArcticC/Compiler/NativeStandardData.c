/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

/* Hosted data format support. Concatenated after the collection runtime. */

#include <float.h>

#define AC_DATA_DEPTH 64

/* A failed hosted callback can unwind out of a conversion. Remember its
 * scratch buffers until released, including one sorted table per level. */
#ifdef ARCTICC_HOSTED_WEB
static AC_TLS void *ac_data_scratch[AC_DATA_DEPTH + 4];

static void ac_data_release_scratch(void)
{
    for (size_t i = 0; i < sizeof(ac_data_scratch) / sizeof(*ac_data_scratch); i++) {
        free(ac_data_scratch[i]);
        ac_data_scratch[i] = NULL;
    }
}

static void **ac_data_slot(void *pointer, AcSpan span)
{
    for (size_t i = 0; i < sizeof(ac_data_scratch) / sizeof(*ac_data_scratch); ++i)
        if (ac_data_scratch[i] == pointer)
            return &ac_data_scratch[i];
    ac_fail(span, "Too many temporary data buffers.");
}

static void ac_data_reserve(void **items, size_t *capacity, size_t count, size_t size, AcSpan span)
{
    if (count <= *capacity)
        return;
    void **slot = ac_web_deadline ? ac_data_slot(*items, span) : NULL;
    ac_reserve(items, capacity, count, size, span);
    if (slot)
        *slot = *items;
}

static void ac_data_free(void *items)
{
    if (ac_web_deadline && items)
        *ac_data_slot(items, ac_runtime_span()) = NULL;
    free(items);
}
#else
#define ac_data_reserve ac_reserve
#define ac_data_free free
#endif

typedef struct {
    const char *at;
    const char *end;
    AcSpan span;
    const char *error;
} AcDataInput;

static AcDataInput ac_data_input(AcText text, AcSpan span)
{
    return (AcDataInput){ text.bytes, text.bytes + text.length, span, NULL };
}

typedef struct {
    char *bytes;
    size_t length;
    size_t capacity;
} AcDataBuffer;

static void ac_data_append(AcDataBuffer *buffer, const char *bytes, size_t length, AcSpan span)
{
    if (length == 0)
        return;
    if (length > SIZE_MAX - buffer->length)
        ac_fail(span, "Data format output is too large.");
    ac_data_reserve((void **)&buffer->bytes, &buffer->capacity, buffer->length + length, 1, span);
    memcpy(buffer->bytes + buffer->length, bytes, length);
    buffer->length += length;
}

static void ac_data_byte(AcDataBuffer *buffer, char byte, AcSpan span)
{
    ac_data_append(buffer, &byte, 1, span);
}

static void ac_data_literal(AcDataBuffer *buffer, const char *value, AcSpan span)
{
    ac_data_append(buffer, value, strlen(value), span);
}

static AcValue ac_data_finish(AcDataBuffer *buffer, AcSpan span)
{
    AcValue value = ac_copy_input_text(buffer->bytes, buffer->length, span);
    ac_data_free(buffer->bytes);
    return value;
}

static AcText ac_data_text(AcValue value, AcSpan span)
{
    if (value.kind != AC_VALUE_TEXT || value.as.text.bytes == NULL)
        ac_fail(span, "Expected a string.");
    return value.as.text;
}

static int ac_data_space(char byte)
{
    return byte == ' ' || byte == '\t' || byte == '\r' || byte == '\n';
}

static void ac_data_skip_space(AcDataInput *input)
{
    while (input->at != input->end && ac_data_space(*input->at))
        input->at++;
}

static int ac_data_prefix(const AcDataInput *input, const char *literal)
{
    size_t length = strlen(literal);
    return (size_t)(input->end - input->at) >= length && memcmp(input->at, literal, length) == 0;
}

static int ac_data_take_literal(AcDataInput *input, const char *literal)
{
    if (!ac_data_prefix(input, literal))
        return 0;
    input->at += strlen(literal);
    return 1;
}

static int ac_data_take(AcDataInput *input, char byte)
{
    if (input->at == input->end || *input->at != byte)
        return 0;
    input->at++;
    return 1;
}

static int ac_data_digit(char byte)
{
    return byte >= '0' && byte <= '9';
}

static int ac_data_hex(char byte)
{
    if (ac_data_digit(byte))
        return byte - '0';
    if (byte >= 'a' && byte <= 'f')
        return byte - 'a' + 10;
    if (byte >= 'A' && byte <= 'F')
        return byte - 'A' + 10;
    return -1;
}

static uint32_t ac_data_bad_character(AcDataInput *input, const char *message)
{
    input->error = message;
    return 0;
}

static uint32_t ac_data_read_utf8(AcDataInput *input)
{
    unsigned char first = (unsigned char)*input->at++;
    unsigned int length;
    uint32_t value, minimum;

    if (first < 0x80)
        return first;
    if (first >= 0xc2 && first <= 0xdf) {
        length = 1;
        value = first & 0x1f;
        minimum = 0x80;
    } else if (first >= 0xe0 && first <= 0xef) {
        length = 2;
        value = first & 0x0f;
        minimum = 0x800;
    } else if (first >= 0xf0 && first <= 0xf4) {
        length = 3;
        value = first & 0x07;
        minimum = 0x10000;
    } else {
        return ac_data_bad_character(input, "Invalid UTF-8 data.");
    }

    if ((size_t)(input->end - input->at) < length)
        return ac_data_bad_character(input, "Incomplete UTF-8 sequence.");
    while (length-- > 0) {
        unsigned char byte = (unsigned char)*input->at++;
        if ((byte & 0xc0) != 0x80)
            return ac_data_bad_character(input, "Invalid UTF-8 continuation byte.");
        value = (value << 6) | (byte & 0x3f);
    }
    if (value < minimum || (value >= 0xd800 && value <= 0xdfff) || value > 0x10ffff)
        return ac_data_bad_character(input, "Invalid UTF-8 scalar.");
    return value;
}

static uint32_t ac_data_utf8(AcDataInput *input)
{
    uint32_t value = ac_data_read_utf8(input);
    if (input->error)
        ac_fail(input->span, "%s", input->error);
    return value;
}

static void ac_data_append_utf8(AcDataBuffer *buffer, uint32_t value, AcSpan span)
{
    char bytes[4];
    size_t length;

    if (value < 0x80) {
        bytes[0] = (char)value;
        length = 1;
    } else if (value < 0x800) {
        bytes[0] = (char)(0xc0 | (value >> 6));
        bytes[1] = (char)(0x80 | (value & 0x3f));
        length = 2;
    } else if (value < 0x10000) {
        bytes[0] = (char)(0xe0 | (value >> 12));
        bytes[1] = (char)(0x80 | ((value >> 6) & 0x3f));
        bytes[2] = (char)(0x80 | (value & 0x3f));
        length = 3;
    } else {
        bytes[0] = (char)(0xf0 | (value >> 18));
        bytes[1] = (char)(0x80 | ((value >> 12) & 0x3f));
        bytes[2] = (char)(0x80 | ((value >> 6) & 0x3f));
        bytes[3] = (char)(0x80 | (value & 0x3f));
        length = 4;
    }
    ac_data_append(buffer, bytes, length, span);
}

static uint32_t ac_data_json_hex_quad(AcDataInput *input)
{
    uint32_t value = 0;
    unsigned int digit;
    if ((size_t)(input->end - input->at) < 4)
        return ac_data_bad_character(input, "Incomplete JSON Unicode escape.");
    for (digit = 0; digit < 4; digit++) {
        int hex = ac_data_hex(*input->at++);
        if (hex < 0)
            return ac_data_bad_character(input, "Invalid JSON Unicode escape.");
        value = value * 16 + (uint32_t)hex;
    }
    return value;
}

static uint32_t ac_data_json_escape(AcDataInput *input)
{
    uint32_t value, low;
    if (input->at == input->end)
        return ac_data_bad_character(input, "Incomplete JSON string escape.");
    switch (*input->at++) {
    case '"': return '"';
    case '\\': return '\\';
    case '/': return '/';
    case 'b': return '\b';
    case 'f': return '\f';
    case 'n': return '\n';
    case 'r': return '\r';
    case 't': return '\t';
    case 'u':
        value = ac_data_json_hex_quad(input);
        if (value < 0xd800 || value > 0xdfff)
            return value;
        if (value >= 0xdc00 || !ac_data_take_literal(input, "\\u"))
            return ac_data_bad_character(input, "Unpaired surrogate in JSON string.");
        low = ac_data_json_hex_quad(input);
        if (input->error)
            return 0;
        if (low < 0xdc00 || low > 0xdfff)
            return ac_data_bad_character(input, "Unpaired surrogate in JSON string.");
        return 0x10000 + ((value - 0xd800) << 10) + (low - 0xdc00);
    default:
        return ac_data_bad_character(input, "Invalid JSON string escape.");
    }
}

/* Only data errors are recoverable. Type and allocation failures still use ac_fail. */
static AcValue ac_data_json_error(AcDataInput *input, const char *message)
{
    input->error = message;
    return ac_null();
}

static AcValue ac_data_json_string(AcDataInput *input)
{
    AcDataBuffer buffer = {0};
    if (!ac_data_take(input, '"'))
        return ac_data_json_error(input, "Expected a JSON string.");
    while (input->at != input->end) {
        uint32_t character = ac_data_read_utf8(input);
        if (input->error)
            break;
        if (character == '"')
            return ac_data_finish(&buffer, input->span);
        if (character == '\\') {
            character = ac_data_json_escape(input);
            if (input->error)
                break;
        } else if (character < 0x20) {
            input->error = "Unescaped control character in JSON string.";
            break;
        }
        ac_data_append_utf8(&buffer, character, input->span);
    }
    ac_data_free(buffer.bytes);
    return ac_data_json_error(input, input->error ? input->error : "Unterminated JSON string.");
}

static AcValue ac_data_number(AcDataInput *input, const char *begin)
{
    AcValue storage = ac_copy_input_text(begin, (size_t)(input->at - begin), input->span);
    char *parsed;
    long double number = strtold(storage.as.text.bytes, &parsed);
    if (parsed != storage.as.text.bytes + storage.as.text.length || !isfinite(number) ||
        fabsl(number) > 79228162514264337593543950335.0L)
        return ac_data_json_error(input, "Number is out of the supported decimal range.");
    if (fabsl(number) < 0.00000000000000000000000000005L)
        return ac_int(0);
    return ac_num(number);
}

static AcValue ac_data_json_number(AcDataInput *input)
{
    const char *begin = input->at;
    ac_data_take(input, '-');
    if (input->at == input->end || !ac_data_digit(*input->at))
        return ac_data_json_error(input, "Expected a JSON value.");
    if (!ac_data_take(input, '0')) {
        while (input->at != input->end && ac_data_digit(*input->at))
            input->at++;
    }
    if (ac_data_take(input, '.')) {
        if (input->at == input->end || !ac_data_digit(*input->at))
            return ac_data_json_error(input, "Expected a digit after a JSON decimal point.");
        while (input->at != input->end && ac_data_digit(*input->at))
            input->at++;
    }
    if (ac_data_take(input, 'e') || ac_data_take(input, 'E')) {
        if (!ac_data_take(input, '+'))
            ac_data_take(input, '-');
        if (input->at == input->end || !ac_data_digit(*input->at))
            return ac_data_json_error(input, "Expected a JSON exponent.");
        while (input->at != input->end && ac_data_digit(*input->at))
            input->at++;
    }
    return ac_data_number(input, begin);
}

static AcValue ac_data_json_value(AcDataInput *input, unsigned int depth);

static AcValue ac_data_json_list(AcDataInput *input, unsigned int depth)
{
    AcValue list = ac_list_new(input->span);
    ac_data_skip_space(input);
    if (ac_data_take(input, ']'))
        return list;
    for (;;) {
        AcValue value = ac_data_json_value(input, depth + 1);
        if (input->error)
            return ac_null();
        ac_list_push(list, value, input->span);
        ac_data_skip_space(input);
        if (ac_data_take(input, ']'))
            return list;
        if (!ac_data_take(input, ','))
            return ac_data_json_error(input, "Expected ',' or ']' in a JSON array.");
    }
}

static AcValue ac_data_json_dictionary(AcDataInput *input, unsigned int depth)
{
    AcValue dictionary = ac_dict_new(input->span);
    ac_data_skip_space(input);
    if (ac_data_take(input, '}'))
        return dictionary;
    for (;;) {
        AcValue key, value;
        ac_data_skip_space(input);
        key = ac_data_json_string(input);
        if (input->error)
            return ac_null();
        ac_data_skip_space(input);
        if (!ac_data_take(input, ':'))
            return ac_data_json_error(input, "Expected ':' after a JSON object key.");
        value = ac_data_json_value(input, depth + 1);
        if (input->error)
            return ac_null();
        ac_dict_set(dictionary.as.dict, key, value, input->span);
        ac_data_skip_space(input);
        if (ac_data_take(input, '}'))
            return dictionary;
        if (!ac_data_take(input, ','))
            return ac_data_json_error(input, "Expected ',' or '}' in a JSON object.");
    }
}

static AcValue ac_data_json_value(AcDataInput *input, unsigned int depth)
{
    if (depth > AC_DATA_DEPTH)
        return ac_data_json_error(input, "JSON is nested too deeply.");
    ac_data_skip_space(input);
    if (input->at == input->end)
        return ac_data_json_error(input, "Expected a JSON value.");
    if (*input->at == '"')
        return ac_data_json_string(input);
    if (ac_data_take(input, '[')) {
        if (depth == AC_DATA_DEPTH)
            return ac_data_json_error(input, "JSON is nested too deeply.");
        return ac_data_json_list(input, depth);
    }
    if (ac_data_take(input, '{')) {
        if (depth == AC_DATA_DEPTH)
            return ac_data_json_error(input, "JSON is nested too deeply.");
        return ac_data_json_dictionary(input, depth);
    }
    if (ac_data_take_literal(input, "null"))
        return ac_null();
    if (ac_data_take_literal(input, "true"))
        return ac_bool(1);
    if (ac_data_take_literal(input, "false"))
        return ac_bool(0);
    return ac_data_json_number(input);
}

static AcValue ac_data_read_json(AcDataInput *input)
{
    AcValue value = ac_data_json_value(input, 0);
    if (input->error)
        return ac_null();
    ac_data_skip_space(input);
    if (input->at != input->end)
        return ac_data_json_error(input, "Unexpected input after a JSON value.");
    return value;
}

static AcValue ac_data_parse_json(AcText text, AcSpan span)
{
    AcDataInput input = ac_data_input(text, span);
    AcValue value = ac_data_read_json(&input);
    if (input.error)
        ac_fail(span, "%s", input.error);
    return value;
}

static AcValue ac_data_try_parse_json(AcText text, AcSpan span)
{
    AcDataInput input = ac_data_input(text, span);
    AcValue value = ac_data_read_json(&input);
    AcValue fields[] = {
        ac_bool(input.error == NULL), value,
        input.error ? ac_text(input.error, strlen(input.error), 0) : ac_null()
    };
    return ac_array(fields, 3, span);
}

static const AcValue *ac_data_sequence(AcValue sequence, size_t *count, AcSpan span)
{
    if (sequence.kind == AC_VALUE_LIST) {
        *count = sequence.as.list->count;
        return sequence.as.list->values;
    }
    if (sequence.kind == AC_VALUE_ARRAY) {
        *count = sequence.as.array->count;
        return sequence.as.array->values;
    }
    ac_fail(span, "Expected an array or list.");
}

static int ac_data_compare_keys(const void *left, const void *right)
{
    AcText a = (*(const AcDictEntry *const *)left)->key.as.text;
    AcText b = (*(const AcDictEntry *const *)right)->key.as.text;
    size_t length = a.length < b.length ? a.length : b.length;
    int comparison = memcmp(a.bytes, b.bytes, length);
    if (comparison != 0)
        return comparison;
    return (a.length > b.length) - (a.length < b.length);
}

static const AcDictEntry **ac_data_ordered_entries(const AcDict *dictionary, AcSpan span)
{
    const AcDictEntry **ordered;
    size_t index, count = 0;
    if (dictionary->count == 0)
        return NULL;
#ifdef ARCTICC_HOSTED_WEB
    void **slot = ac_web_deadline ? ac_data_slot(NULL, span) : NULL;
#endif
    ordered = malloc(ac_collection_bytes(dictionary->count, sizeof(*ordered), span));
    if (ordered == NULL)
        ac_fail(span, "Out of memory ordering dictionary keys.");
#ifdef ARCTICC_HOSTED_WEB
    if (slot)
        *slot = ordered;
#endif
    for (index = 0; index < dictionary->capacity; index++) {
        if (dictionary->entries[index].state == AC_DICT_OCCUPIED)
            ordered[count++] = &dictionary->entries[index];
    }
    qsort(ordered, count, sizeof(*ordered), ac_data_compare_keys);
    return ordered;
}

static void ac_data_write_json_string(AcDataBuffer *buffer, AcText text, AcSpan span)
{
    AcDataInput input = ac_data_input(text, span);
    const char *hex = "0123456789abcdef";
    ac_data_byte(buffer, '"', span);
    while (input.at != input.end) {
        uint32_t character = ac_data_utf8(&input);
        switch (character) {
        case '"': ac_data_literal(buffer, "\\\"", span); break;
        case '\\': ac_data_literal(buffer, "\\\\", span); break;
        case '\b': ac_data_literal(buffer, "\\b", span); break;
        case '\f': ac_data_literal(buffer, "\\f", span); break;
        case '\n': ac_data_literal(buffer, "\\n", span); break;
        case '\r': ac_data_literal(buffer, "\\r", span); break;
        case '\t': ac_data_literal(buffer, "\\t", span); break;
        default:
            if (character < 0x20) {
                char escaped[] = { '\\', 'u', '0', '0', hex[character / 16], hex[character % 16] };
                ac_data_append(buffer, escaped, sizeof(escaped), span);
            } else {
                ac_data_append_utf8(buffer, character, span);
            }
            break;
        }
    }
    ac_data_byte(buffer, '"', span);
}

static size_t ac_data_write_json_number(long double value, char *buffer, size_t capacity, AcSpan span)
{
    size_t length = ac_format_number(value, buffer, capacity, span);
    int digits = AC_NUMBER_DIGITS;
    while (digits < LDBL_DECIMAL_DIG && strtold(buffer, NULL) != value) {
        int written = snprintf(buffer, capacity, "%.*Lg", ++digits, value);
        if (written < 0 || (size_t)written >= capacity)
            ac_fail(span, "Could not format a JSON number.");
        length = (size_t)written;
    }
    return length;
}

static void ac_data_write_json(AcDataBuffer *buffer, AcValue value, AcSpan span, unsigned int depth)
{
    size_t index, count;
    const AcValue *items;
    const AcDictEntry **ordered;
    char number[128];
    if (depth > AC_DATA_DEPTH || (depth == AC_DATA_DEPTH &&
        (value.kind == AC_VALUE_ARRAY || value.kind == AC_VALUE_LIST || value.kind == AC_VALUE_DICT)))
        ac_fail(span, "Data is nested too deeply or contains a cycle.");
    switch (value.kind) {
    case AC_VALUE_NULL:
        ac_data_literal(buffer, "null", span);
        break;
    case AC_VALUE_BOOL:
        ac_data_literal(buffer, value.as.boolean ? "true" : "false", span);
        break;
    case AC_VALUE_NUMBER:
        count = ac_data_write_json_number(ac_number_value(&value), number, sizeof(number), span);
        ac_data_append(buffer, number, count, span);
        break;
    case AC_VALUE_TEXT:
        ac_data_write_json_string(buffer, ac_data_text(value, span), span);
        break;
    case AC_VALUE_ARRAY:
    case AC_VALUE_LIST:
        items = ac_data_sequence(value, &count, span);
        ac_data_byte(buffer, '[', span);
        for (index = 0; index < count; index++) {
            if (index != 0)
                ac_data_byte(buffer, ',', span);
            ac_data_write_json(buffer, items[index], span, depth + 1);
        }
        ac_data_byte(buffer, ']', span);
        break;
    case AC_VALUE_DICT:
        ordered = ac_data_ordered_entries(value.as.dict, span);
        ac_data_byte(buffer, '{', span);
        for (index = 0; index < value.as.dict->count; index++) {
            if (index != 0)
                ac_data_byte(buffer, ',', span);
            ac_data_write_json_string(buffer, ordered[index]->key.as.text, span);
            ac_data_byte(buffer, ':', span);
            ac_data_write_json(buffer, ordered[index]->value, span, depth + 1);
        }
        ac_data_byte(buffer, '}', span);
        ac_data_free(ordered);
        break;
    default:
        ac_fail(span, "Expected a null, boolean, number, string, array, list, or dictionary.");
    }
}

static int ac_data_csv_separator(char character)
{
    return character == ',' || character == '\r' || character == '\n';
}

static AcValue ac_data_csv_field(AcDataInput *input)
{
    const char *start = input->at;
    AcDataBuffer buffer = {0};
    if (!ac_data_take(input, '"')) {
        while (input->at != input->end && !ac_data_csv_separator(*input->at)) {
            if (*input->at++ == '"')
                ac_fail(input->span, "Unexpected quote in an unquoted CSV field.");
        }
        return ac_copy_input_text(start, (size_t)(input->at - start), input->span);
    }

    while (input->at != input->end) {
        char character = *input->at++;
        if (character == '"') {
            if (input->at == input->end || ac_data_csv_separator(*input->at))
                return ac_data_finish(&buffer, input->span);
            if (!ac_data_take(input, '"'))
                ac_fail(input->span, "Expected a CSV delimiter after a quoted field.");
        }
        ac_data_byte(&buffer, character, input->span);
    }
    ac_fail(input->span, "Unterminated quoted CSV field.");
}

static AcValue ac_data_parse_csv(AcText text, AcSpan span)
{
    AcDataInput input = ac_data_input(text, span);
    AcValue rows = ac_list_new(span);
    while (input.at != input.end) {
        AcValue row = ac_list_new(span);
        do {
            ac_list_push(row, ac_data_csv_field(&input), span);
        } while (ac_data_take(&input, ','));
        ac_list_push(rows, row, span);
        if (ac_data_take(&input, '\r'))
            ac_data_take(&input, '\n');
        else
            ac_data_take(&input, '\n');
    }
    return rows;
}

static void ac_data_write_csv_field(AcDataBuffer *buffer, AcText text, AcSpan span)
{
    size_t index;
    int quoted = text.length == 0;
    for (index = 0; !quoted && index < text.length; index++)
        quoted = ac_data_csv_separator(text.bytes[index]) || text.bytes[index] == '"';
    if (!quoted) {
        ac_data_append(buffer, text.bytes, text.length, span);
        return;
    }
    ac_data_byte(buffer, '"', span);
    for (index = 0; index < text.length; index++) {
        if (text.bytes[index] == '"')
            ac_data_byte(buffer, '"', span);
        ac_data_byte(buffer, text.bytes[index], span);
    }
    ac_data_byte(buffer, '"', span);
}

static void ac_data_write_csv(AcDataBuffer *buffer, AcValue rows, AcSpan span)
{
    size_t count, row, column, columns;
    const AcValue *lines = ac_data_sequence(rows, &count, span);
    for (row = 0; row < count; row++) {
        const AcValue *fields = ac_data_sequence(lines[row], &columns, span);
        if (columns == 0)
            ac_fail(span, "Each CSV row must contain at least one field.");
        for (column = 0; column < columns; column++) {
            if (column != 0)
                ac_data_byte(buffer, ',', span);
            ac_data_write_csv_field(buffer, ac_data_text(fields[column], span), span);
        }
        ac_data_byte(buffer, '\n', span);
    }
}

static int ac_data_xml_character(uint32_t value)
{
    return value == 9 || value == 10 || value == 13 ||
        (value >= 0x20 && value <= 0xd7ff) || (value >= 0xe000 && value <= 0xfffd) || value >= 0x10000;
}

static int ac_data_xml_name_start(uint32_t value)
{
    return value == ':' || value == '_' || (value >= 'A' && value <= 'Z') ||
        (value >= 'a' && value <= 'z') || (value >= 0xc0 && value <= 0xd6) ||
        (value >= 0xd8 && value <= 0xf6) || (value >= 0xf8 && value <= 0x2ff) ||
        (value >= 0x370 && value <= 0x37d) || (value >= 0x37f && value <= 0x1fff) ||
        (value >= 0x200c && value <= 0x200d) || (value >= 0x2070 && value <= 0x218f) ||
        (value >= 0x2c00 && value <= 0x2fef) || (value >= 0x3001 && value <= 0xd7ff) ||
        (value >= 0xf900 && value <= 0xfdcf) || (value >= 0xfdf0 && value <= 0xfffd) ||
        (value >= 0x10000 && value <= 0xeffff);
}

static int ac_data_xml_name_part(uint32_t value)
{
    return ac_data_xml_name_start(value) || value == '-' || value == '.' ||
        (value >= '0' && value <= '9') || value == 0xb7 ||
        (value >= 0x300 && value <= 0x36f) || (value >= 0x203f && value <= 0x2040);
}

static AcText ac_data_xml_name(AcDataInput *input)
{
    const char *begin = input->at;
    AcText name;
    if (input->at == input->end || !ac_data_xml_name_start(ac_data_utf8(input)))
        ac_fail(input->span, "Expected an XML name.");
    while (input->at != input->end) {
        const char *previous = input->at;
        if (!ac_data_xml_name_part(ac_data_utf8(input))) {
            input->at = previous;
            break;
        }
    }

    name.bytes = begin;
    name.length = (size_t)(input->at - begin);
    name.is_char = 0;
    return name;
}

static int ac_data_text_equal(AcText left, AcText right)
{
    return left.length == right.length && memcmp(left.bytes, right.bytes, left.length) == 0;
}

static uint32_t ac_data_xml_reference(AcDataInput *input)
{
    uint32_t result = 0;
    unsigned int base;
    int found_digit = 0;
    if (ac_data_take_literal(input, "amp;")) return '&';
    if (ac_data_take_literal(input, "lt;")) return '<';
    if (ac_data_take_literal(input, "gt;")) return '>';
    if (ac_data_take_literal(input, "quot;")) return '"';
    if (ac_data_take_literal(input, "apos;")) return '\'';
    if (!ac_data_take(input, '#'))
        ac_fail(input->span, "Only predefined and numeric XML entities are supported.");
    base = ac_data_take(input, 'x') ? 16 : 10;
    while (input->at != input->end && *input->at != ';') {
        int digit = base == 16 ? ac_data_hex(*input->at) :
            (ac_data_digit(*input->at) ? *input->at - '0' : -1);
        if (digit < 0 || result > (0x10ffffu - (unsigned int)digit) / base)
            ac_fail(input->span, "Invalid XML character reference.");
        result = result * base + (unsigned int)digit;
        input->at++;
        found_digit = 1;
    }
    if (!found_digit || !ac_data_take(input, ';') || !ac_data_xml_character(result))
        ac_fail(input->span, "Invalid XML character reference.");
    return result;
}

static uint32_t ac_data_xml_next_character(AcDataInput *input)
{
    uint32_t character = ac_data_utf8(input);
    if (!ac_data_xml_character(character))
        ac_fail(input->span, "Invalid character in XML.");
    if (character == '\r') {
        ac_data_take(input, '\n');
        return '\n';
    }
    return character;
}

static AcValue ac_data_xml_content(AcDataInput *input, char quote)
{
    AcDataBuffer buffer = {0};
    while (input->at != input->end) {
        uint32_t character;
        if (quote != '\0') {
            if (ac_data_take(input, quote))
                return ac_data_finish(&buffer, input->span);
            if (*input->at == '<')
                ac_fail(input->span, "Unexpected '<' in an XML attribute.");
        } else {
            if (*input->at == '<')
                return ac_data_finish(&buffer, input->span);
            if (ac_data_prefix(input, "]]>"))
                ac_fail(input->span, "Unexpected CDATA terminator in XML text.");
        }

        if (ac_data_take(input, '&')) {
            character = ac_data_xml_reference(input);
        } else {
            character = ac_data_xml_next_character(input);
            if (quote != '\0' && (character == '\n' || character == '\t'))
                character = ' ';
        }
        ac_data_append_utf8(&buffer, character, input->span);
    }
    if (quote != '\0')
        ac_fail(input->span, "Unterminated XML attribute value.");
    return ac_data_finish(&buffer, input->span);
}

static int ac_data_xml_comment(AcDataInput *input)
{
    if (!ac_data_take_literal(input, "<!--"))
        return 0;
    while (input->at != input->end) {
        if (ac_data_take_literal(input, "-->"))
            return 1;
        if (ac_data_prefix(input, "--"))
            ac_fail(input->span, "Unexpected '--' in an XML comment.");
        ac_data_xml_next_character(input);
    }
    ac_fail(input->span, "Unterminated XML comment.");
}

static char ac_data_ascii_lower(char character)
{
    return character >= 'A' && character <= 'Z' ? (char)(character + ('a' - 'A')) : character;
}

static int ac_data_xml_instruction(AcDataInput *input)
{
    AcText target;
    if (!ac_data_take_literal(input, "<?"))
        return 0;
    target = ac_data_xml_name(input);
    if (target.length == 3 && ac_data_ascii_lower(target.bytes[0]) == 'x' &&
        ac_data_ascii_lower(target.bytes[1]) == 'm' && ac_data_ascii_lower(target.bytes[2]) == 'l')
        ac_fail(input->span, "An XML declaration is only allowed at the start.");
    if (!ac_data_prefix(input, "?>") && (input->at == input->end || !ac_data_space(*input->at)))
        ac_fail(input->span, "Expected whitespace after the XML processing instruction target.");
    while (input->at != input->end) {
        if (ac_data_take_literal(input, "?>"))
            return 1;
        ac_data_xml_next_character(input);
    }
    ac_fail(input->span, "Unterminated XML processing instruction.");
}

static AcValue ac_data_xml_cdata(AcDataInput *input)
{
    AcDataBuffer buffer = {0};
    while (input->at != input->end) {
        if (ac_data_take_literal(input, "]]>"))
            return ac_data_finish(&buffer, input->span);
        ac_data_append_utf8(&buffer, ac_data_xml_next_character(input), input->span);
    }
    ac_fail(input->span, "Unterminated XML CDATA section.");
}

static AcValue ac_data_xml_attribute(AcDataInput *input)
{
    char quote;
    ac_data_skip_space(input);
    if (!ac_data_take(input, '='))
        ac_fail(input->span, "Expected '=' after an XML attribute name.");
    ac_data_skip_space(input);
    if (input->at == input->end || (*input->at != '"' && *input->at != '\''))
        ac_fail(input->span, "XML attribute values must be quoted.");
    quote = *input->at++;
    return ac_data_xml_content(input, quote);
}

static void ac_data_xml_set(AcValue dictionary, const char *name, AcValue value, AcSpan span)
{
    ac_dict_set(dictionary.as.dict, ac_text(name, strlen(name), 0), value, span);
}

static AcDictEntry *ac_data_dict_find(AcDict *dictionary, AcText key, AcSpan span)
{
    return ac_dict_find(dictionary, key.bytes, key.length, ac_dict_hash(key.bytes, key.length), span);
}

static AcValue ac_data_xml_element(AcDataInput *input, unsigned int depth)
{
    AcValue element, attributes, children;
    AcText name;
    if (depth >= AC_DATA_DEPTH)
        ac_fail(input->span, "XML is nested too deeply.");
    if (!ac_data_take(input, '<'))
        ac_fail(input->span, "Expected an XML element.");
    name = ac_data_xml_name(input);
    attributes = ac_dict_new(input->span);
    children = ac_list_new(input->span);
    element = ac_dict_new(input->span);
    ac_data_xml_set(element, "name", ac_copy_input_text(name.bytes, name.length, input->span), input->span);
    ac_data_xml_set(element, "attributes", attributes, input->span);
    ac_data_xml_set(element, "children", children, input->span);
    for (;;) {
        int separated = input->at != input->end && ac_data_space(*input->at);
        AcText key;
        ac_data_skip_space(input);
        if (ac_data_take_literal(input, "/>"))
            return element;
        if (ac_data_take(input, '>'))
            break;
        if (!separated)
            ac_fail(input->span, "Expected whitespace before an XML attribute.");
        key = ac_data_xml_name(input);
        if (ac_data_dict_find(attributes.as.dict, key, input->span) != NULL)
            ac_fail(input->span, "Duplicate XML attribute.");
        ac_dict_set(attributes.as.dict, ac_copy_input_text(key.bytes, key.length, input->span),
            ac_data_xml_attribute(input), input->span);
    }

    while (input->at != input->end) {
        AcValue child;
        if (ac_data_take_literal(input, "</")) {
            AcText closing_name = ac_data_xml_name(input);
            ac_data_skip_space(input);
            if (!ac_data_text_equal(name, closing_name) || !ac_data_take(input, '>'))
                ac_fail(input->span, "Mismatched XML closing element.");
            return element;
        }
        if (ac_data_xml_comment(input) || ac_data_xml_instruction(input))
            continue;
        if (ac_data_take_literal(input, "<![CDATA["))
            child = ac_data_xml_cdata(input);
        else if (*input->at == '<')
            child = ac_data_xml_element(input, depth + 1);
        else
            child = ac_data_xml_content(input, '\0');
        ac_list_push(children, child, input->span);
    }
    ac_fail(input->span, "Missing XML closing element.");
}

static int ac_data_equals_literal(AcText text, const char *literal)
{
    return ac_data_text_equal(text, (AcText){literal, strlen(literal), 0});
}

static void ac_data_xml_declaration(AcDataInput *input)
{
    AcText key, value;
    if (!ac_data_prefix(input, "<?xml") || (size_t)(input->end - input->at) == 5 ||
        !ac_data_space(input->at[5]))
        return;
    input->at += 5;
    ac_data_skip_space(input);
    key = ac_data_xml_name(input);
    value = ac_data_xml_attribute(input).as.text;
    if (!ac_data_equals_literal(key, "version") || !ac_data_equals_literal(value, "1.0"))
        ac_fail(input->span, "Expected XML declaration version '1.0'.");
    ac_data_skip_space(input);
    if (ac_data_prefix(input, "encoding")) {
        key = ac_data_xml_name(input);
        value = ac_data_xml_attribute(input).as.text;
        if (!ac_data_equals_literal(key, "encoding") || value.length == 0)
            ac_fail(input->span, "Invalid XML encoding declaration.");
        ac_data_skip_space(input);
    }
    if (ac_data_prefix(input, "standalone")) {
        key = ac_data_xml_name(input);
        value = ac_data_xml_attribute(input).as.text;
        if (!ac_data_equals_literal(key, "standalone") ||
            (!ac_data_equals_literal(value, "yes") && !ac_data_equals_literal(value, "no")))
            ac_fail(input->span, "Invalid XML standalone declaration.");
        ac_data_skip_space(input);
    }
    if (!ac_data_take_literal(input, "?>"))
        ac_fail(input->span, "Unterminated XML declaration.");
}

static void ac_data_xml_misc(AcDataInput *input)
{
    do {
        ac_data_skip_space(input);
    } while (ac_data_xml_comment(input) || ac_data_xml_instruction(input));
}

static AcValue ac_data_parse_xml(AcText text, AcSpan span)
{
    AcDataInput input = ac_data_input(text, span);
    AcValue element;
    ac_data_take_literal(&input, "\xef\xbb\xbf");
    ac_data_xml_declaration(&input);
    ac_data_xml_misc(&input);
    if (ac_data_prefix(&input, "<!DOCTYPE"))
        ac_fail(span, "DTD declarations are prohibited in XML.");
    element = ac_data_xml_element(&input, 0);
    ac_data_xml_misc(&input);
    if (input.at != input.end)
        ac_fail(span, "Unexpected input after the XML root element.");
    return element;
}

static AcValue ac_data_xml_get(AcValue dictionary, const char *name, AcSpan span)
{
    AcDictEntry *entry = ac_data_dict_find(dictionary.as.dict, (AcText){name, strlen(name), 0}, span);
    if (entry == NULL)
        ac_fail(span, "Expected XML element field '%s'.", name);
    return entry->value;
}

static void ac_data_xml_write_name(AcDataBuffer *buffer, AcText name, AcSpan span)
{
    AcDataInput input = ac_data_input(name, span);
    ac_data_xml_name(&input);
    if (input.at != input.end)
        ac_fail(span, "Invalid XML name.");
    ac_data_append(buffer, name.bytes, name.length, span);
}

static void ac_data_write_xml_text(AcDataBuffer *buffer, AcText text, int attribute, AcSpan span)
{
    AcDataInput input = ac_data_input(text, span);
    while (input.at != input.end) {
        uint32_t character = ac_data_utf8(&input);
        const char *escaped = NULL;
        if (!ac_data_xml_character(character))
            ac_fail(span, "Invalid character in XML.");
        switch (character) {
        case '&': escaped = "&amp;"; break;
        case '<': escaped = "&lt;"; break;
        case '>': escaped = "&gt;"; break;
        case '"': escaped = attribute ? "&quot;" : NULL; break;
        case '\r': escaped = "&#13;"; break;
        case '\n': escaped = attribute ? "&#10;" : NULL; break;
        case '\t': escaped = attribute ? "&#9;" : NULL; break;
        }
        if (escaped == NULL)
            ac_data_append_utf8(buffer, character, span);
        else
            ac_data_literal(buffer, escaped, span);
    }
}

static void ac_data_write_xml(AcDataBuffer *buffer, AcValue element, AcSpan span, unsigned int depth)
{
    AcValue attributes, children;
    AcText name;
    const AcValue *items;
    const AcDictEntry **ordered;
    size_t index, count;
    if (depth >= AC_DATA_DEPTH)
        ac_fail(span, "XML is nested too deeply or contains a cycle.");
    if (element.kind != AC_VALUE_DICT)
        ac_fail(span, "Expected an XML element with a name, attributes, and children.");
    name = ac_data_text(ac_data_xml_get(element, "name", span), span);
    attributes = ac_data_xml_get(element, "attributes", span);
    children = ac_data_xml_get(element, "children", span);
    if (attributes.kind != AC_VALUE_DICT)
        ac_fail(span, "Expected a dictionary of XML attributes.");
    ac_data_byte(buffer, '<', span);
    ac_data_xml_write_name(buffer, name, span);
    ordered = ac_data_ordered_entries(attributes.as.dict, span);
    for (index = 0; index < attributes.as.dict->count; index++) {
        ac_data_byte(buffer, ' ', span);
        ac_data_xml_write_name(buffer, ordered[index]->key.as.text, span);
        ac_data_literal(buffer, "=\"", span);
        ac_data_write_xml_text(buffer, ac_data_text(ordered[index]->value, span), 1, span);
        ac_data_byte(buffer, '"', span);
    }
    ac_data_free(ordered);
    items = ac_data_sequence(children, &count, span);
    if (count == 0) {
        ac_data_literal(buffer, "/>", span);
        return;
    }
    ac_data_byte(buffer, '>', span);
    for (index = 0; index < count; index++) {
        if (items[index].kind == AC_VALUE_DICT)
            ac_data_write_xml(buffer, items[index], span, depth + 1);
        else
            ac_data_write_xml_text(buffer, ac_data_text(items[index], span), 0, span);
    }
    ac_data_literal(buffer, "</", span);
    ac_data_append(buffer, name.bytes, name.length, span);
    ac_data_byte(buffer, '>', span);
}

typedef struct {
    size_t indent;
    AcText text;
} AcDataYamlLine;

typedef struct {
    AcDataYamlLine *lines;
    size_t position;
    size_t count;
    AcSpan span;
} AcDataYaml;

static int ac_data_yaml_space(char character)
{
    return character == ' ' || character == '\t';
}

static AcText ac_data_yaml_trim(AcText text, int left)
{
    while (text.length != 0 && left && ac_data_yaml_space(*text.bytes)) {
        text.bytes++;
        text.length--;
    }
    while (text.length != 0 && ac_data_yaml_space(text.bytes[text.length - 1]))
        text.length--;
    return text;
}

static int ac_data_yaml_quote_escape(AcText text, size_t index, char quote)
{
    char character = text.bytes[index];
    return (quote == '"' && character == '\\') ||
        (quote == '\'' && character == '\'' && index + 1 < text.length && text.bytes[index + 1] == '\'');
}

static AcDataYamlLine ac_data_yaml_line(const char *begin, const char *end, AcSpan span)
{
    AcDataYamlLine line;
    size_t index;
    char quote = '\0';
    const char *content = begin;
    while (content != end && *content == ' ')
        content++;
    if (content != end && *content == '\t')
        ac_fail(span, "Indent YAML using spaces.");
    line.indent = (size_t)(content - begin);
    line.text = (AcText){content, (size_t)(end - content), 0};
    for (index = 0; index < line.text.length; index++) {
        char character = content[index];
        if (quote == '\0') {
            if ((character == '"' || character == '\'') &&
                (index == 0 || strchr(" \t[{,:-", content[index - 1]) != NULL)) {
                quote = character;
            } else if (character == '#' && (index == 0 || ac_data_yaml_space(content[index - 1]))) {
                line.text.length = index;
                break;
            }
        } else if (ac_data_yaml_quote_escape(line.text, index, quote)) {
            index++;
        } else if (character == quote) {
            quote = '\0';
        }
    }
    line.text = ac_data_yaml_trim(line.text, 0);
    return line;
}

static size_t ac_data_yaml_colon(AcText text)
{
    size_t index = 0;
    if (text.length == 0 || text.bytes[0] == '[' || text.bytes[0] == '{')
        return SIZE_MAX;
    if (text.bytes[0] == '"' || text.bytes[0] == '\'') {
        char quote = text.bytes[index++];
        while (index < text.length) {
            if (ac_data_yaml_quote_escape(text, index, quote))
                index++;
            else if (text.bytes[index] == quote) {
                index++;
                break;
            }
            index++;
        }
    }
    for (; index < text.length; index++) {
        if (text.bytes[index] == ':' &&
            (index + 1 == text.length || ac_data_yaml_space(text.bytes[index + 1])))
            return index;
    }
    return SIZE_MAX;
}

static int ac_data_yaml_dash(AcText text)
{
    return text.length != 0 && text.bytes[0] == '-' &&
        (text.length == 1 || ac_data_yaml_space(text.bytes[1]));
}

static int ac_data_yaml_equal_ignore_case(AcText text, const char *literal)
{
    size_t index;
    if (text.length != strlen(literal))
        return 0;
    for (index = 0; index < text.length; index++) {
        if (ac_data_ascii_lower(text.bytes[index]) != literal[index])
            return 0;
    }
    return 1;
}

static void ac_data_yaml_verify_plain(AcText text, AcSpan span)
{
    if (ac_data_equals_literal(text, "---") || ac_data_equals_literal(text, "...") ||
        strchr("&*!|>%@\x60", text.bytes[0]) != NULL ||
        ((text.bytes[0] == '?' || text.bytes[0] == ':') &&
            (text.length == 1 || ac_data_yaml_space(text.bytes[1]))) ||
        ac_data_yaml_colon(text) != SIZE_MAX)
        ac_fail(span, "Unsupported YAML syntax.");
}

static int ac_data_yaml_number_syntax(AcText text)
{
    AcDataInput input = ac_data_input(text, (AcSpan){NULL, 0, 0});
    size_t digits = 0;
    if (!ac_data_take(&input, '+'))
        ac_data_take(&input, '-');
    while (input.at != input.end && ac_data_digit(*input.at)) {
        digits++;
        input.at++;
    }
    if (ac_data_take(&input, '.')) {
        while (input.at != input.end && ac_data_digit(*input.at)) {
            digits++;
            input.at++;
        }
    }
    if (digits == 0)
        return 0;
    if (ac_data_take(&input, 'e') || ac_data_take(&input, 'E')) {
        if (!ac_data_take(&input, '+'))
            ac_data_take(&input, '-');
        if (input.at == input.end || !ac_data_digit(*input.at))
            return 0;
        while (input.at != input.end && ac_data_digit(*input.at))
            input.at++;
    }
    return input.at == input.end;
}

static AcValue ac_data_yaml_scalar(AcText text, AcSpan span)
{
    char first = text.bytes[0];
    if (first == '"' || first == '[' || first == '{')
        return ac_data_parse_json(text, span);
    if (first == '\'') {
        AcDataBuffer buffer = {0};
        size_t index;
        if (text.length < 2 || text.bytes[text.length - 1] != '\'')
            ac_fail(span, "Unterminated quoted YAML string.");
        for (index = 1; index < text.length - 1; index++) {
            char character = text.bytes[index];
            if (character == '\'' && (++index >= text.length - 1 || text.bytes[index] != '\''))
                ac_fail(span, "Expected an escaped quote in a YAML string.");
            ac_data_byte(&buffer, character, span);
        }
        return ac_data_finish(&buffer, span);
    }
    ac_data_yaml_verify_plain(text, span);
    if (ac_data_equals_literal(text, "~") || ac_data_yaml_equal_ignore_case(text, "null"))
        return ac_null();
    if (ac_data_yaml_equal_ignore_case(text, "true"))
        return ac_bool(1);
    if (ac_data_yaml_equal_ignore_case(text, "false"))
        return ac_bool(0);
    if (ac_data_yaml_number_syntax(text)) {
        AcValue storage = ac_copy_input_text(text.bytes, text.length, span);
        char *end;
        long double parsed = strtold(storage.as.text.bytes, &end);
        if (end == storage.as.text.bytes + storage.as.text.length &&
            isfinite(parsed) && fabsl(parsed) <= 79228162514264337593543950335.0L) {
            if (fabsl(parsed) < 0.00000000000000000000000000005L)
                return ac_int(0);
            return ac_num(parsed);
        }
        return storage;
    }
    return ac_copy_input_text(text.bytes, text.length, span);
}

static AcValue ac_data_yaml_key(AcText text, AcSpan span)
{
    if (text.length == 0 || ac_data_equals_literal(text, "<<"))
        ac_fail(span, "Expected a simple YAML mapping key.");
    if (text.bytes[0] == '"' || text.bytes[0] == '\'')
        return ac_data_yaml_scalar(text, span);
    ac_data_yaml_verify_plain(text, span);
    return ac_copy_input_text(text.bytes, text.length, span);
}

static AcValue ac_data_yaml_block(AcDataYaml *yaml, size_t indent, unsigned int depth);

static AcValue ac_data_yaml_content(AcDataYaml *yaml, AcText content, size_t indent, unsigned int depth)
{
    if (content.length != 0)
        return ac_data_yaml_scalar(content, yaml->span);
    if (yaml->position < yaml->count && yaml->lines[yaml->position].indent > indent)
        return ac_data_yaml_block(yaml, yaml->lines[yaml->position].indent, depth + 1);
    return ac_null();
}

static AcValue ac_data_yaml_block(AcDataYaml *yaml, size_t indent, unsigned int depth)
{
    AcText first = yaml->lines[yaml->position].text;
    AcValue result;
    AcSpan span = yaml->span;
    if (depth >= AC_DATA_DEPTH)
        ac_fail(span, "YAML is nested too deeply.");
    if (ac_data_yaml_dash(first)) {
        result = ac_list_new(span);
        while (yaml->position < yaml->count && yaml->lines[yaml->position].indent == indent &&
            ac_data_yaml_dash(yaml->lines[yaml->position].text)) {
            AcDataYamlLine *line = &yaml->lines[yaml->position];
            AcText raw = {line->text.bytes + 1, line->text.length - 1, 0};
            AcText content = ac_data_yaml_trim(raw, 1);
            AcValue item;
            if (ac_data_yaml_colon(content) != SIZE_MAX) {
                line->indent = indent + (size_t)(content.bytes - line->text.bytes);
                line->text = content;
                item = ac_data_yaml_block(yaml, line->indent, depth + 1);
            } else {
                yaml->position++;
                item = ac_data_yaml_content(yaml, content, indent, depth);
            }
            ac_list_push(result, item, span);
        }
        return result;
    }
    if (ac_data_yaml_colon(first) == SIZE_MAX) {
        yaml->position++;
        return ac_data_yaml_scalar(first, span);
    }

    result = ac_dict_new(span);
    while (yaml->position < yaml->count && yaml->lines[yaml->position].indent == indent) {
        AcText entry = yaml->lines[yaml->position].text;
        size_t colon = ac_data_yaml_colon(entry);
        AcValue key;
        AcText content;
        if (colon == SIZE_MAX || ac_data_yaml_dash(entry))
            break;
        key = ac_data_yaml_key(ac_data_yaml_trim((AcText){entry.bytes, colon, 0}, 1), span);
        if (ac_data_dict_find(result.as.dict, key.as.text, span) != NULL)
            ac_fail(span, "Duplicate YAML mapping key.");
        yaml->position++;
        content = ac_data_yaml_trim((AcText){entry.bytes + colon + 1, entry.length - colon - 1, 0}, 1);
        ac_dict_set(result.as.dict, key, ac_data_yaml_content(yaml, content, indent, depth), span);
    }
    return result;
}

static AcValue ac_data_parse_yaml(AcText text, AcSpan span)
{
    AcDataInput input = ac_data_input(text, span);
    AcDataYaml yaml = { NULL, 0, 0, span };
    size_t capacity = 0, limit;
    AcValue value;
    while (input.at != input.end) {
        if (!ac_data_xml_character(ac_data_utf8(&input)))
            ac_fail(span, "Invalid character in YAML.");
    }
    input.at = text.bytes;
    ac_data_take_literal(&input, "\xef\xbb\xbf");
    while (input.at != input.end) {
        const char *begin = input.at;
        AcDataYamlLine line;
        while (input.at != input.end && *input.at != '\r' && *input.at != '\n')
            input.at++;
        line = ac_data_yaml_line(begin, input.at, span);
        ac_data_take(&input, '\r');
        ac_data_take(&input, '\n');
        if (line.text.length == 0)
            continue;
        ac_data_reserve((void **)&yaml.lines, &capacity, yaml.count + 1, sizeof(*yaml.lines), span);
        yaml.lines[yaml.count++] = line;
    }
    if (yaml.count != 0 && yaml.lines[0].indent == 0 && ac_data_equals_literal(yaml.lines[0].text, "---"))
        yaml.position++;
    if (yaml.count > yaml.position && yaml.lines[yaml.count - 1].indent == 0 &&
        ac_data_equals_literal(yaml.lines[yaml.count - 1].text, "..."))
        yaml.count--;
    if (yaml.position == yaml.count) {
        value = ac_null();
    } else if (yaml.lines[yaml.position].text.bytes[0] == '[' || yaml.lines[yaml.position].text.bytes[0] == '{') {
        AcDataBuffer buffer = {0};
        for (limit = yaml.position; limit < yaml.count; limit++) {
            ac_data_append(&buffer, yaml.lines[limit].text.bytes, yaml.lines[limit].text.length, span);
            ac_data_byte(&buffer, '\n', span);
        }
        value = ac_data_parse_json((AcText){buffer.bytes, buffer.length, 0}, span);
        ac_data_free(buffer.bytes);
    } else {
        value = ac_data_yaml_block(&yaml, yaml.lines[yaml.position].indent, 0);
        if (yaml.position != yaml.count)
            ac_fail(span, "Invalid indentation or unsupported YAML document syntax.");
    }
    ac_data_free(yaml.lines);
    return value;
}

static AcValue ac_standard_data(const char *operation, AcArray *args, AcSpan span)
{
    AcDataBuffer output = {0};
    AcValue value;
    ac_std_arity(operation, args, 1, span);
    value = args->values[0];
    if (strcmp(operation, "json.parse") == 0)
        return ac_data_parse_json(ac_require_string(value, operation, 1, span), span);
    if (strcmp(operation, "json.tryParse") == 0)
        return ac_data_try_parse_json(ac_require_string(value, operation, 1, span), span);
    if (strcmp(operation, "csv.parse") == 0)
        return ac_data_parse_csv(ac_require_string(value, operation, 1, span), span);
    if (strcmp(operation, "xml.parse") == 0)
        return ac_data_parse_xml(ac_require_string(value, operation, 1, span), span);
    if (strcmp(operation, "yaml.parse") == 0)
        return ac_data_parse_yaml(ac_require_string(value, operation, 1, span), span);
    if (strcmp(operation, "json.stringify") == 0 || strcmp(operation, "yaml.stringify") == 0)
        ac_data_write_json(&output, value, span, 0);
    else if (strcmp(operation, "csv.stringify") == 0)
        ac_data_write_csv(&output, value, span);
    else if (strcmp(operation, "xml.stringify") == 0)
        ac_data_write_xml(&output, value, span, 0);
    else
        ac_fail(span, "Unknown standard library operation '%s'.", operation);
    return ac_data_finish(&output, span);
}
