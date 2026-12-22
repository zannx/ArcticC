/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

/* Bounded project-relative file matching and traversal for the hosted runtime. */

#define AC_GLOB_PATTERN_BYTES 1024
#define AC_GLOB_DEPTH 64
#define AC_GLOB_PATH_BYTES 4096
#define AC_GLOB_ENTRIES 100000
#define AC_GLOB_MATCHES 10000
#define AC_GLOB_RESULT_BYTES ((size_t)16 * 1024 * 1024)

typedef struct {
    const unsigned char *text;
    size_t length;
} AcGlobSegment;

typedef struct {
    AcSpan span;
    unsigned char pattern[AC_GLOB_PATTERN_BYTES + 1];
    AcGlobSegment segments[AC_GLOB_DEPTH];
    size_t segment_count;
    unsigned char relative[AC_GLOB_PATH_BYTES + 1];
    AcValue matches;
    size_t entries;
    size_t result_bytes;
} AcGlob;

static _Noreturn void ac_glob_limit(AcGlob *glob)
{
    ac_fail(glob->span, "Glob exceeded its directory traversal or result limit.");
}

static _Noreturn void ac_glob_root_error(AcSpan span)
{
    ac_fail(span, "Glob root must be a readable directory without a symbolic link.");
}

static void ac_glob_parse(AcGlob *glob, AcText logical)
{
    if (logical.length == 0 || logical.length > AC_GLOB_PATTERN_BYTES)
        ac_fail(glob->span, "Glob patterns must be nonempty relative paths of at most 1024 UTF-8 bytes.");
    if (!ac_fs_utf8_valid((const unsigned char *)logical.bytes, logical.length))
        ac_fail(glob->span, "Glob patterns must be valid Unicode.");

    for (size_t index = 0; index < logical.length; index++) {
        unsigned char byte = (unsigned char)logical.bytes[index];
        if (byte < ' ' || byte == 0x7f || byte == ':')
            ac_fail(glob->span, "Glob patterns must be nonempty relative paths of at most 1024 UTF-8 bytes.");
        glob->pattern[index] = byte == '\\' ? '/' : byte;
    }
    size_t start = 0;
    for (size_t index = 0; index <= logical.length; index++) {
        if (index != logical.length && glob->pattern[index] != '/')
            continue;
        size_t length = index - start;
        const unsigned char *segment = glob->pattern + start;
        if (glob->segment_count == AC_GLOB_DEPTH || length == 0 ||
            (segment[0] == '.' && (length == 1 || (length == 2 && segment[1] == '.')))) {
            ac_fail(glob->span, "Glob patterns must contain 1 to 64 relative path segments, without empty, '.' or '..' segments.");
        }
        for (size_t character = 1; character < length; character++) {
            if (length != 2 && segment[character - 1] == '*' && segment[character] == '*')
                ac_fail(glob->span, "Use '**' as a complete glob path segment.");
        }
        glob->segments[glob->segment_count++] = (AcGlobSegment){segment, length};
        start = index + 1;
    }
}

/* All names and patterns have been validated as UTF-8. */
static size_t ac_glob_scalar_width(unsigned char leading)
{
    if (leading < 0x80)
        return 1;
    if (leading < 0xe0)
        return 2;
    return leading < 0xf0 ? 3 : 4;
}

static int ac_glob_equal_scalar(const unsigned char *pattern, size_t pattern_size, const unsigned char *name, size_t name_size)
{
    if (pattern_size == name_size && memcmp(pattern, name, pattern_size) == 0)
        return 1;
#ifdef _WIN32
    if (pattern_size == 1 && name_size == 1) {
        unsigned char left = *pattern;
        unsigned char right = *name;
        if (left >= 'A' && left <= 'Z')
            left += 'a' - 'A';
        if (right >= 'A' && right <= 'Z')
            right += 'a' - 'A';
        return left == right;
    }
    wchar_t left[2], right[2];
    int left_size = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, (const char *)pattern, (int)pattern_size, left, 2);
    int right_size = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, (const char *)name, (int)name_size, right, 2);
    return left_size > 0 && right_size > 0 && CompareStringOrdinal(left, left_size, right, right_size, TRUE) == CSTR_EQUAL;
#else
    return 0;
#endif
}

static int ac_glob_match_segment(AcGlobSegment pattern, AcGlobSegment name)
{
    size_t pattern_index = 0;
    size_t name_index = 0;
    size_t star = SIZE_MAX;
    size_t star_end = 0;
    while (name_index < name.length) {
        if (pattern_index < pattern.length && pattern.text[pattern_index] == '*') {
            star = pattern_index++;
            star_end = name_index;
            continue;
        }

        size_t name_size = ac_glob_scalar_width(name.text[name_index]);
        if (pattern_index < pattern.length) {
            size_t pattern_size = ac_glob_scalar_width(pattern.text[pattern_index]);
            if (pattern.text[pattern_index] == '?' ||
                ac_glob_equal_scalar(pattern.text + pattern_index, pattern_size, name.text + name_index, name_size)) {
                pattern_index += pattern_size;
                name_index += name_size;
                continue;
            }
        }

        if (star == SIZE_MAX)
            return 0;
        pattern_index = star + 1;
        star_end += ac_glob_scalar_width(name.text[star_end]);
        name_index = star_end;
    }
    while (pattern_index < pattern.length && pattern.text[pattern_index] == '*')
        pattern_index++;
    return pattern_index == pattern.length;
}

static int ac_glob_recursive(AcGlobSegment segment)
{
    return segment.length == 2 && segment.text[0] == '*' && segment.text[1] == '*';
}

static int ac_glob_matches(const AcGlob *glob, size_t length, int descendants)
{
    AcGlobSegment names[AC_GLOB_DEPTH];
    size_t name_count = 0;
    size_t start = 0;
    for (size_t index = 0; index <= length; index++) {
        if (index == length || glob->relative[index] == '/') {
            names[name_count++] = (AcGlobSegment){glob->relative + start, index - start};
            start = index + 1;
        }
    }

    size_t pattern_index = 0;
    size_t name_index = 0;
    size_t recursive_index = SIZE_MAX;
    size_t recursive_end = 0;
    while (name_index < name_count) {
        if (pattern_index < glob->segment_count && ac_glob_recursive(glob->segments[pattern_index])) {
            if (descendants)
                return 1;
            recursive_index = pattern_index++;
            recursive_end = name_index;
        } else if (pattern_index < glob->segment_count &&
            ac_glob_match_segment(glob->segments[pattern_index], names[name_index])) {
            pattern_index++;
            name_index++;
        } else if (recursive_index != SIZE_MAX) {
            pattern_index = recursive_index + 1;
            name_index = ++recursive_end;
        } else {
            return 0;
        }
    }
    if (descendants)
        return pattern_index < glob->segment_count;
    while (pattern_index < glob->segment_count && ac_glob_recursive(glob->segments[pattern_index]))
        pattern_index++;
    return pattern_index == glob->segment_count;
}

static size_t ac_glob_consider(AcGlob *glob, size_t parent_length, const char *entry, size_t entry_length, int is_directory)
{
    size_t start = parent_length == 0 ? 0 : parent_length + 1;
    if (start > AC_GLOB_PATH_BYTES || entry_length > AC_GLOB_PATH_BYTES - start)
        ac_glob_limit(glob);
    if (parent_length != 0)
        glob->relative[parent_length] = '/';
    memcpy(glob->relative + start, entry, entry_length);
    size_t length = start + entry_length;
    if (is_directory)
        return ac_glob_matches(glob, length, 1) ? length : 0;
    if (ac_glob_matches(glob, length, 0)) {
        if (glob->matches.as.list->count == AC_GLOB_MATCHES || length > AC_GLOB_RESULT_BYTES - glob->result_bytes)
            ac_glob_limit(glob);
        glob->result_bytes += length;
        (void)ac_list_push(glob->matches, ac_copy_input_text(glob->relative, length, glob->span), glob->span);
    }
    return 0;
}

static int ac_glob_compare_paths(const void *left, const void *right)
{
    /* Lexicographic UTF-8 byte order is Unicode scalar order. */
    return strcmp(((const AcValue *)left)->as.text.bytes, ((const AcValue *)right)->as.text.bytes);
}

#ifdef _WIN32
static wchar_t *ac_glob_windows_root(AcText root, AcSpan span)
{
    const char *error = NULL;
    wchar_t *raw = ac_fs_wide_path(root, &error, span);
    if (raw == NULL)
        ac_glob_root_error(span);
    DWORD capacity = GetFullPathNameW(raw, 0, NULL, NULL);
    if (capacity == 0 || capacity > 32767)
        ac_glob_root_error(span);
    wchar_t *path = malloc(((size_t)capacity + 8) * sizeof(*path));
    if (path == NULL)
        ac_fail(span, "Out of memory while reading glob root.");
    wchar_t *absolute = path + 8;
    DWORD length = GetFullPathNameW(raw, capacity, absolute, NULL);
    free(raw);
    if (length == 0 || length >= capacity || wcsncmp(absolute, L"\\\\.\\", 4) == 0)
        ac_glob_root_error(span);

    if (wcsncmp(absolute, L"\\\\?\\", 4) == 0) {
        if (_wcsnicmp(absolute + 4, L"UNC\\", 4) != 0 && (length < 7 || absolute[5] != L':'))
            ac_glob_root_error(span);
        size_t minimum = length >= 7 && absolute[5] == L':' ? 7 : 8;
        while (length > minimum && absolute[length - 1] == L'\\')
            length--;
        memmove(path, absolute, length * sizeof(*path));
    } else {
        while (length > 3 && absolute[length - 1] == L'\\')
            length--;
        if (absolute[0] == L'\\' && absolute[1] == L'\\') {
            memmove(path + 8, absolute + 2, (length - 2) * sizeof(*path));
            wmemcpy(path, L"\\\\?\\UNC\\", 8);
            length += 6;
        } else {
            memmove(path + 4, absolute, length * sizeof(*path));
            wmemcpy(path, L"\\\\?\\", 4);
            length += 4;
        }
    }
    path[length] = L'\0';
    return path;
}

static void ac_glob_scan_windows(AcGlob *glob, const wchar_t *directory, size_t parent_length, int depth)
{
    DWORD attributes = GetFileAttributesW(directory);
    if (attributes == INVALID_FILE_ATTRIBUTES ||
        (attributes & (FILE_ATTRIBUTE_DIRECTORY | FILE_ATTRIBUTE_REPARSE_POINT)) != FILE_ATTRIBUTE_DIRECTORY) {
        if (depth == 0)
            ac_glob_root_error(glob->span);
        return;
    }

    size_t directory_length = wcslen(directory);
    wchar_t *path = malloc((directory_length + MAX_PATH + 2) * sizeof(*path));
    if (path == NULL)
        ac_fail(glob->span, "Out of memory while scanning glob files.");
    wmemcpy(path, directory, directory_length);
    if (path[directory_length - 1] != L'\\')
        path[directory_length++] = L'\\';
    path[directory_length] = L'*';
    path[directory_length + 1] = L'\0';
    WIN32_FIND_DATAW entry;
    HANDLE iterator = FindFirstFileW(path, &entry);
    if (iterator == INVALID_HANDLE_VALUE) {
        DWORD error = GetLastError();
        free(path);
        if (depth == 0 && error != ERROR_FILE_NOT_FOUND)
            ac_glob_root_error(glob->span);
        return;
    }

    do {
        if (wcscmp(entry.cFileName, L".") == 0 || wcscmp(entry.cFileName, L"..") == 0)
            continue;
        if (++glob->entries > AC_GLOB_ENTRIES)
            ac_glob_limit(glob);
        if ((entry.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
            continue;
        char name[4 * MAX_PATH];
        int length = WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS, entry.cFileName, -1,
            name, sizeof(name), NULL, NULL);
        if (length <= 0)
            continue;
        size_t child_length = ac_glob_consider(glob, parent_length, name, (size_t)length - 1,
            (entry.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0);
        if (child_length != 0) {
            if (depth + 1 == AC_GLOB_DEPTH)
                ac_glob_limit(glob);
            wcscpy(path + directory_length, entry.cFileName);
            ac_glob_scan_windows(glob, path, child_length, depth + 1);
        }
    } while (FindNextFileW(iterator, &entry));
    DWORD error = GetLastError();
    FindClose(iterator);
    free(path);
    if (depth == 0 && error != ERROR_NO_MORE_FILES)
        ac_glob_root_error(glob->span);
}
#else
static void ac_glob_scan_posix(AcGlob *glob, int descriptor, size_t parent_length, int depth)
{
    DIR *directory = fdopendir(descriptor);
    if (directory == NULL) {
        close(descriptor);
        if (depth == 0)
            ac_glob_root_error(glob->span);
        return;
    }

    int error;
    for (;;) {
        errno = 0;
        struct dirent *entry = readdir(directory);
        if (entry == NULL) {
            error = errno;
            break;
        }
        if (strcmp(entry->d_name, ".") == 0 || strcmp(entry->d_name, "..") == 0)
            continue;
        if (++glob->entries > AC_GLOB_ENTRIES)
            ac_glob_limit(glob);
        struct stat status;
        if (fstatat(descriptor, entry->d_name, &status, AT_SYMLINK_NOFOLLOW) != 0 || S_ISLNK(status.st_mode))
            continue;
        size_t length = strlen(entry->d_name);
        if (!ac_fs_utf8_valid((const unsigned char *)entry->d_name, length))
            continue;
        size_t child_length = ac_glob_consider(glob, parent_length, entry->d_name, length, S_ISDIR(status.st_mode));
        if (child_length != 0) {
            if (depth + 1 == AC_GLOB_DEPTH)
                ac_glob_limit(glob);
            int child = openat(descriptor, entry->d_name, O_RDONLY | O_DIRECTORY | O_NOFOLLOW);
            if (child >= 0)
                ac_glob_scan_posix(glob, child, child_length, depth + 1);
        }
    }
    closedir(directory);
    if (depth == 0 && error != 0)
        ac_glob_root_error(glob->span);
}
#endif

static AcValue ac_std_glob(AcArray *args, AcSpan span)
{
    ac_std_arity("fs.glob", args, 2, span);
    AcText root = ac_require_string(args->values[0], "fs.glob", 1, span);
    AcText pattern = ac_require_string(args->values[1], "fs.glob", 2, span);
    AcGlob glob = {0};
    glob.span = span;
    ac_glob_parse(&glob, pattern);
    if (ac_fs_path_error(root) != NULL)
        ac_glob_root_error(span);
    glob.matches = ac_list_new(span);
#ifdef _WIN32
    wchar_t *path = ac_glob_windows_root(root, span);
    ac_glob_scan_windows(&glob, path, 0, 0);
    free(path);
#else
    char *path = ac_fs_posix_path(root, span);
    char *normalized = ac_path_normalize(path, span);
    free(path);
    int descriptor = open(normalized, O_RDONLY | O_DIRECTORY | O_NOFOLLOW);
    free(normalized);
    if (descriptor < 0)
        ac_glob_root_error(span);
    ac_glob_scan_posix(&glob, descriptor, 0, 0);
#endif
    AcList *matches = glob.matches.as.list;
    if (matches->count > 1)
        qsort(matches->values, matches->count, sizeof(*matches->values), ac_glob_compare_paths);
    return ac_array(matches->values, matches->count, span);
}
