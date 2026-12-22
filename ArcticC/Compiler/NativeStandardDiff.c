/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

/* Hosted std:diff support. This source follows NativeStandard.c. */

#define AC_DIFF_MAX_BYTES ((size_t)4 * 1024 * 1024)
#define AC_DIFF_MAX_LINES 50000
#define AC_DIFF_MAX_CELLS ((size_t)1000000)

typedef struct {
    const char *text;
    size_t length;
    size_t token;
} AcDiffLine;

static size_t ac_diff_split_lines(AcText input, AcDiffLine *lines, AcSpan span)
{
    if (input.length == 0)
        return 0;

    size_t count = 0;
    size_t start = 0;
    for (;;) {
        size_t end = start;
        while (end < input.length && input.bytes[end] != '\r' && input.bytes[end] != '\n')
            end++;
        if (count == AC_DIFF_MAX_LINES)
            ac_fail(span, "Line diff inputs cannot exceed 50,000 lines.");
        if (lines != NULL)
            lines[count] = (AcDiffLine){input.bytes + start, end - start, 0};
        count++;
        if (end == input.length)
            return count;

        start = end + 1;
        if (input.bytes[end] == '\r' && start < input.length && input.bytes[start] == '\n')
            start++;
    }
}

static int ac_diff_compare_lines(const AcDiffLine *left, const AcDiffLine *right)
{
    if (left->length != right->length)
        return left->length < right->length ? -1 : 1;
    return memcmp(left->text, right->text, left->length);
}

static int ac_diff_compare_pointers(const void *left, const void *right)
{
    return ac_diff_compare_lines(*(AcDiffLine *const *)left, *(AcDiffLine *const *)right);
}

/* Compare long or repeated line contents once before the quadratic edit table. */
static void ac_diff_index_lines(AcDiffLine *left, size_t left_count, AcDiffLine *right, size_t right_count, AcSpan span)
{
    size_t total = left_count + right_count;
    AcDiffLine **ordered = malloc(total * sizeof(*ordered));
    if (ordered == NULL)
        ac_fail(span, "Out of memory.");
    for (size_t index = 0; index < left_count; index++)
        ordered[index] = &left[index];
    for (size_t index = 0; index < right_count; index++)
        ordered[left_count + index] = &right[index];
    qsort(ordered, total, sizeof(*ordered), ac_diff_compare_pointers);

    ordered[0]->token = 0;
    for (size_t index = 1; index < total; index++) {
        AcDiffLine *previous = ordered[index - 1];
        AcDiffLine *current = ordered[index];
        current->token = previous->token + (ac_diff_compare_lines(previous, current) != 0);
    }
    free(ordered);
}

static uint16_t *ac_diff_edit_table(AcDiffLine *left, size_t left_count, AcDiffLine *right, size_t right_count, AcSpan span)
{
    size_t columns = right_count + 1;
    if (left_count == 0 || right_count == 0 || left_count + 1 > AC_DIFF_MAX_CELLS / columns)
        return NULL;

    ac_diff_index_lines(left, left_count, right, right_count, span);
    /* With at most a million cells, an LCS has fewer than 1,000 lines. */
    uint16_t *table = calloc((left_count + 1) * columns, sizeof(*table));
    if (table == NULL)
        ac_fail(span, "Out of memory.");
    for (size_t before = left_count; before != 0; before--) {
        size_t row = (before - 1) * columns;
        for (size_t after = right_count; after != 0; after--) {
            size_t cell = row + after - 1;
            if (left[before - 1].token == right[after - 1].token) {
                table[cell] = (uint16_t)(table[cell + columns + 1] + 1);
            } else {
                uint16_t removing = table[cell + columns];
                uint16_t adding = table[cell + 1];
                table[cell] = removing > adding ? removing : adding;
            }
        }
    }
    return table;
}

static AcValue ac_diff_row(const char *kind, int32_t old_line, int32_t new_line, const AcDiffLine *text, AcSpan span)
{
    AcValue fields[] = {
        ac_text(kind, strlen(kind), 0),
        old_line == 0 ? ac_null() : ac_int(old_line),
        new_line == 0 ? ac_null() : ac_int(new_line),
        ac_copy_input_text(text->text, text->length, span),
    };
    return ac_array(fields, sizeof(fields) / sizeof(fields[0]), span);
}

static AcValue ac_std_diff(const char *operation, AcArray *args, AcSpan span)
{
    if (strcmp(operation, "diff.lines") != 0)
        ac_fail(span, "Unknown standard library operation '%s'.", operation);
    ac_std_arity(operation, args, 2, span);
    AcText before = ac_require_string(args->values[0], operation, 1, span);
    AcText after = ac_require_string(args->values[1], operation, 2, span);
    if (before.length > AC_DIFF_MAX_BYTES || after.length > AC_DIFF_MAX_BYTES)
        ac_fail(span, "Line diff inputs cannot exceed 4 MiB of UTF-8.");
    if (!ac_fs_utf8_valid((const unsigned char *)before.bytes, before.length) ||
        !ac_fs_utf8_valid((const unsigned char *)after.bytes, after.length))
        ac_fail(span, "Line diff inputs must be valid Unicode.");

    size_t before_count = ac_diff_split_lines(before, NULL, span);
    size_t after_count = ac_diff_split_lines(after, NULL, span);
    if (before_count == 0 && after_count == 0)
        return ac_array(NULL, 0, span);

    AcDiffLine *left = malloc((before_count + after_count) * sizeof(*left));
    if (left == NULL)
        ac_fail(span, "Out of memory.");
    AcDiffLine *right = left + before_count;
    (void)ac_diff_split_lines(before, left, span);
    (void)ac_diff_split_lines(after, right, span);

    size_t prefix = 0;
    while (prefix < before_count && prefix < after_count && ac_diff_compare_lines(&left[prefix], &right[prefix]) == 0)
        prefix++;
    size_t old_end = before_count;
    size_t new_end = after_count;
    while (old_end > prefix && new_end > prefix && ac_diff_compare_lines(&left[old_end - 1], &right[new_end - 1]) == 0) {
        old_end--;
        new_end--;
    }

    size_t columns = new_end - prefix + 1;
    uint16_t *table = ac_diff_edit_table(left + prefix, old_end - prefix, right + prefix, new_end - prefix, span);
    size_t row_count = old_end + after_count - prefix - (table != NULL ? table[0] : 0);
    AcArray *rows = ac_heap_allocate(sizeof(*rows) + row_count * sizeof(*rows->values), AC_HEAP_ARRAY, span);
    rows->count = row_count;

    size_t row = 0;
    for (size_t index = 0; index < prefix; index++) {
        int32_t line = (int32_t)index + 1;
        rows->values[row++] = ac_diff_row("equal", line, line, &left[index], span);
    }

    size_t old_index = prefix;
    size_t new_index = prefix;
    while (old_index < old_end || new_index < new_end) {
        if (table != NULL && old_index < old_end && new_index < new_end &&
            left[old_index].token == right[new_index].token) {
            rows->values[row++] = ac_diff_row("equal", (int32_t)old_index + 1, (int32_t)new_index + 1, &left[old_index], span);
            old_index++;
            new_index++;
        } else {
            size_t cell = (old_index - prefix) * columns + new_index - prefix;
            if (old_index < old_end &&
                (new_index == new_end || table == NULL || table[cell + columns] >= table[cell + 1])) {
                rows->values[row++] = ac_diff_row("remove", (int32_t)old_index + 1, 0, &left[old_index], span);
                old_index++;
            } else {
                rows->values[row++] = ac_diff_row("add", 0, (int32_t)new_index + 1, &right[new_index], span);
                new_index++;
            }
        }
    }

    while (old_index < before_count) {
        rows->values[row++] = ac_diff_row("equal", (int32_t)old_index + 1, (int32_t)new_index + 1, &left[old_index], span);
        old_index++;
        new_index++;
    }
    free(table);
    free(left);
    return ac_array_value(rows);
}
