/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

/* Lexical path operations shared by hosted Windows and POSIX builds. */

#ifdef _WIN32
typedef wchar_t AcPathChar;
#define AC_PATH_SEPARATOR L'\\'
#define ac_path_length wcslen
#else
typedef char AcPathChar;
#define AC_PATH_SEPARATOR '/'
#define ac_path_length strlen
#endif

typedef enum {
    AC_PATH_RELATIVE,
    AC_PATH_DRIVE_RELATIVE,
    AC_PATH_CURRENT_DRIVE_ROOT,
    AC_PATH_ABSOLUTE
} AcPathKind;

typedef struct {
    size_t length;
    AcPathKind kind;
} AcPathRoot;

typedef struct {
    size_t start;
    size_t length;
} AcPathSegment;

static void *ac_path_allocate(size_t count, size_t width, AcSpan span)
{
    if (count > SIZE_MAX / width)
        ac_fail(span, "Path is too large.");
    void *result = malloc(count * width);
    if (result == NULL)
        ac_fail(span, "Out of memory while processing a path.");
    return result;
}

static AcPathChar *ac_path_read(AcValue value, const char *operation, AcSpan span)
{
    if (value.kind != AC_VALUE_TEXT || value.as.text.is_char)
        ac_fail(span, "'%s' requires a string argument.", operation);
    AcText text = ac_fs_require_string(value, operation, span);
    if (text.length != 0 && memchr(text.bytes, '\0', text.length) != NULL)
        ac_fail(span, "Path cannot contain NUL.");
    if (!ac_fs_utf8_valid((const unsigned char *)text.bytes, text.length))
        ac_fail(span, "Path must be valid Unicode.");

#ifdef _WIN32
    if (text.length != 0) {
        const char *error;
        AcPathChar *path = ac_fs_wide_path(text, &error, span);
        if (path == NULL)
            ac_fail(span, "%s", error);
        for (AcPathChar *next = path; *next != '\0'; next++) {
            if (*next == '/')
                *next = AC_PATH_SEPARATOR;
        }
        return path;
    }
    AcPathChar *empty = ac_path_allocate(1, sizeof(*empty), span);
    empty[0] = '\0';
    return empty;
#else
    if (text.length == SIZE_MAX)
        ac_fail(span, "Path is too large.");
    AcPathChar *path = ac_path_allocate(text.length + 1, sizeof(*path), span);
    if (text.length != 0)
        memcpy(path, text.bytes, text.length);
    path[text.length] = '\0';
    return path;
#endif
}

static AcValue ac_path_text(const AcPathChar *path, size_t length, AcSpan span)
{
#ifdef _WIN32
    return ac_owned_wide_text(path, length, "Path", span);
#else
    return ac_copy_input_text(path, length, span);
#endif
}

static AcPathRoot ac_path_root(const AcPathChar *path, size_t length, AcSpan span)
{
#ifdef _WIN32
    if (length >= 2 && path[1] == ':' &&
        ((path[0] >= 'A' && path[0] <= 'Z') || (path[0] >= 'a' && path[0] <= 'z'))) {
        return length >= 3 && path[2] == AC_PATH_SEPARATOR
            ? (AcPathRoot){3, AC_PATH_ABSOLUTE} : (AcPathRoot){2, AC_PATH_DRIVE_RELATIVE};
    }
    if (length > 0 && path[0] == AC_PATH_SEPARATOR) {
        if (length < 2 || path[1] != AC_PATH_SEPARATOR)
            return (AcPathRoot){1, AC_PATH_CURRENT_DRIVE_ROOT};

        size_t server_end = 2;
        while (server_end < length && path[server_end] != AC_PATH_SEPARATOR)
            server_end++;
        if (server_end == 2 || server_end >= length - 1 || path[server_end + 1] == AC_PATH_SEPARATOR)
            ac_fail(span, "A UNC path requires a server and share.");
        if (server_end == 3 && (path[2] == '.' || path[2] == '?'))
            ac_fail(span, "Windows device paths are unavailable in std:path.");

        size_t share_end = server_end + 1;
        while (share_end < length && path[share_end] != AC_PATH_SEPARATOR)
            share_end++;
        return (AcPathRoot){share_end, AC_PATH_ABSOLUTE};
    }
#else
    (void)span;
    if (length > 0 && path[0] == AC_PATH_SEPARATOR)
        return (AcPathRoot){1, AC_PATH_ABSOLUTE};
#endif
    return (AcPathRoot){0, AC_PATH_RELATIVE};
}

static int ac_path_next(const AcPathChar *path, size_t length, size_t *cursor, AcPathSegment *segment)
{
    while (*cursor < length && path[*cursor] == AC_PATH_SEPARATOR)
        (*cursor)++;
    if (*cursor == length)
        return 0;
    segment->start = *cursor;
    while (*cursor < length && path[*cursor] != AC_PATH_SEPARATOR)
        (*cursor)++;
    segment->length = *cursor - segment->start;
    return 1;
}

static int ac_path_parent_segment(const AcPathChar *path, AcPathSegment segment)
{
    return segment.length == 2 && path[segment.start] == '.' && path[segment.start + 1] == '.';
}

static AcPathChar *ac_path_normalize(const AcPathChar *path, AcSpan span)
{
    size_t length = ac_path_length(path);
    if (length > SIZE_MAX - 2)
        ac_fail(span, "Path is too large.");
    AcPathRoot root = ac_path_root(path, length, span);
    AcPathSegment *parts = ac_path_allocate(length / 2 + 1, sizeof(*parts), span);
    size_t count = 0;
    size_t cursor = root.length;
    AcPathSegment segment;
    while (ac_path_next(path, length, &cursor, &segment)) {
        if (segment.length == 1 && path[segment.start] == '.')
            continue;
        if (ac_path_parent_segment(path, segment)) {
            if (count != 0 && !ac_path_parent_segment(path, parts[count - 1])) {
                count--;
                continue;
            }
            if (root.kind == AC_PATH_CURRENT_DRIVE_ROOT || root.kind == AC_PATH_ABSOLUTE)
                continue;
        }
        parts[count++] = segment;
    }

    AcPathChar *result = ac_path_allocate(length + 2, sizeof(*result), span);
    memcpy(result, path, root.length * sizeof(*result));
    size_t used = root.length;
    if (count == 0 && used == 0)
        result[used++] = '.';
    for (size_t index = 0; index < count; index++) {
        if (index != 0 || (root.kind == AC_PATH_ABSOLUTE && result[used - 1] != AC_PATH_SEPARATOR))
            result[used++] = AC_PATH_SEPARATOR;
        memcpy(result + used, path + parts[index].start, parts[index].length * sizeof(*result));
        used += parts[index].length;
    }
    free(parts);
    result[used] = '\0';
    return result;
}

static AcPathChar *ac_path_join(const AcPathChar *base, const AcPathChar *part, AcSpan span)
{
    size_t base_length = ac_path_length(base);
    size_t part_length = ac_path_length(part);
    if (part_length == 0)
        return ac_path_normalize(base, span);
    AcPathRoot root = ac_path_root(base, base_length, span);
    if (base_length == 0 || ac_path_root(part, part_length, span).kind != AC_PATH_RELATIVE)
        return ac_path_normalize(part, span);
    if (part_length > SIZE_MAX - 2 || base_length > SIZE_MAX - 2 - part_length)
        ac_fail(span, "Path is too large.");

    AcPathChar *joined = ac_path_allocate(base_length + part_length + 2, sizeof(*joined), span);
    memcpy(joined, base, base_length * sizeof(*joined));
    size_t offset = base_length;
    if (base[base_length - 1] != AC_PATH_SEPARATOR &&
        (root.kind != AC_PATH_DRIVE_RELATIVE || base_length != root.length))
        joined[offset++] = AC_PATH_SEPARATOR;
    memcpy(joined + offset, part, (part_length + 1) * sizeof(*joined));
    AcPathChar *result = ac_path_normalize(joined, span);
    free(joined);
    return result;
}

static AcPathChar *ac_path_full(const AcPathChar *path, AcSpan span)
{
    if (ac_path_root(path, ac_path_length(path), span).kind == AC_PATH_ABSOLUTE)
        return ac_path_normalize(path, span);
#ifdef _WIN32
    if (*path == '\0')
        path = L".";
    DWORD capacity = GetFullPathNameW(path, 0, NULL, NULL);
    if (capacity == 0)
        ac_fail(span, "Could not resolve path against the working directory.");
    AcPathChar *full = ac_path_allocate(capacity, sizeof(*full), span);
    DWORD length = GetFullPathNameW(path, capacity, full, NULL);
    if (length == 0 || length >= capacity) {
        free(full);
        ac_fail(span, "Could not resolve path against the working directory.");
    }
    AcPathChar *result = ac_path_normalize(full, span);
#else
    AcPathChar *full = getcwd(NULL, 0);
    if (full == NULL)
        ac_fail(span, "Could not resolve path against the working directory.");
    if (!ac_fs_utf8_valid((const unsigned char *)full, strlen(full))) {
        free(full);
        ac_fail(span, "Path must be valid Unicode.");
    }
    AcPathChar *result = ac_path_join(full, path, span);
#endif
    free(full);
    return result;
}

static int ac_path_equals(const AcPathChar *left, size_t left_count, const AcPathChar *right, size_t right_count)
{
    if (left_count != right_count)
        return 0;
#ifdef _WIN32
    return left_count <= INT_MAX &&
        CompareStringOrdinal(left, (int)left_count, right, (int)right_count, TRUE) == CSTR_EQUAL;
#else
    return memcmp(left, right, left_count) == 0;
#endif
}

static AcValue ac_path_relative(const AcPathChar *base, const AcPathChar *part, AcSpan span)
{
    AcPathChar *from = ac_path_full(base, span);
    AcPathChar *to = ac_path_full(part, span);
    size_t from_length = ac_path_length(from);
    size_t to_length = ac_path_length(to);
    size_t from_cursor = ac_path_root(from, from_length, span).length;
    size_t to_cursor = ac_path_root(to, to_length, span).length;

    AcValue value;
    if (!ac_path_equals(from, from_cursor, to, to_cursor)) {
        value = ac_path_text(to, to_length, span);
    } else {
        AcPathSegment from_segment;
        AcPathSegment to_segment;
        while (1) {
            size_t next_from = from_cursor;
            size_t next_to = to_cursor;
            if (!ac_path_next(from, from_length, &next_from, &from_segment) ||
                !ac_path_next(to, to_length, &next_to, &to_segment) ||
                !ac_path_equals(from + from_segment.start, from_segment.length,
                    to + to_segment.start, to_segment.length))
                break;
            from_cursor = next_from;
            to_cursor = next_to;
        }

        size_t up = 0;
        while (ac_path_next(from, from_length, &from_cursor, &from_segment))
            up++;
        while (to_cursor < to_length && to[to_cursor] == AC_PATH_SEPARATOR)
            to_cursor++;
        size_t tail = to_length - to_cursor;
        if (tail > SIZE_MAX - 2 || up > (SIZE_MAX - tail - 2) / 3)
            ac_fail(span, "Path is too large.");

        AcPathChar *result = ac_path_allocate(up * 3 + tail + 2, sizeof(*result), span);
        size_t offset = 0;
        for (size_t index = 0; index < up; index++) {
            if (offset != 0)
                result[offset++] = AC_PATH_SEPARATOR;
            result[offset++] = '.';
            result[offset++] = '.';
        }
        if (tail != 0) {
            if (offset != 0)
                result[offset++] = AC_PATH_SEPARATOR;
            memcpy(result + offset, to + to_cursor, tail * sizeof(*result));
            offset += tail;
        }
        if (offset == 0)
            result[offset++] = '.';
        value = ac_path_text(result, offset, span);
        free(result);
    }

    free(from);
    free(to);
    return value;
}

static AcValue ac_path_component(const char *operation, const AcPathChar *path, AcSpan span)
{
    size_t end = ac_path_length(path);
    size_t root = ac_path_root(path, end, span).length;
    while (end > root && path[end - 1] == AC_PATH_SEPARATOR)
        end--;
    size_t start = end;
    while (start > root && path[start - 1] != AC_PATH_SEPARATOR)
        start--;

    if (strcmp(operation, "path.fileName") == 0)
        return ac_path_text(path + start, end - start, span);
    if (strcmp(operation, "path.extension") == 0) {
        size_t dot = end;
        while (dot > start && path[dot - 1] != '.')
            dot--;
        return dot > start + 1 && dot < end
            ? ac_path_text(path + dot - 1, end - dot + 1, span) : ac_text("", 0, 0);
    }
    while (start > root && path[start - 1] == AC_PATH_SEPARATOR)
        start--;
    return start == 0 ? ac_text(".", 1, 0) : ac_path_text(path, start, span);
}

static AcValue ac_std_path(const char *operation, AcArray *args, AcSpan span)
{
    int join = strcmp(operation, "path.join") == 0;
    int relative = strcmp(operation, "path.relative") == 0;
    ac_std_arity(operation, args, join || relative ? 2 : 1, span);
    AcPathChar *path = ac_path_read(args->values[0], operation, span);
    AcValue result;
    if (join || relative) {
        AcPathChar *part = ac_path_read(args->values[1], operation, span);
        if (join) {
            AcPathChar *joined = ac_path_join(path, part, span);
            result = ac_path_text(joined, ac_path_length(joined), span);
            free(joined);
        } else {
            result = ac_path_relative(path, part, span);
        }
        free(part);
    } else if (strcmp(operation, "path.normalize") == 0) {
        AcPathChar *normalized = ac_path_normalize(path, span);
        result = ac_path_text(normalized, ac_path_length(normalized), span);
        free(normalized);
    } else if (strcmp(operation, "path.isAbsolute") == 0) {
        result = ac_bool(ac_path_root(path, ac_path_length(path), span).kind == AC_PATH_ABSOLUTE);
    } else if (strcmp(operation, "path.directoryName") == 0 || strcmp(operation, "path.fileName") == 0 ||
        strcmp(operation, "path.extension") == 0) {
        result = ac_path_component(operation, path, span);
    } else {
        free(path);
        ac_fail(span, "Unknown standard library operation '%s'.", operation);
    }
    free(path);
    return result;
}
