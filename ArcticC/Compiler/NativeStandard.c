/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

/* Hosted standard-library dispatch and shared I/O, filesystem, and timer operations. */

#ifndef _WIN32
#include <dirent.h>
#endif

#ifdef ARCTICC_ENABLE_FORMATS
static AcValue ac_standard_data(const char *operation, AcArray *args, AcSpan span);
#endif
#ifdef ARCTICC_ENABLE_NETWORK
static AcValue ac_standard_network(const char *operation, AcArray *args, AcSpan span);
#endif
#ifdef ARCTICC_ENABLE_TIME
static AcValue ac_standard_time_crypto(const char *operation, AcArray *args, AcSpan span);
#endif

static AcValue ac_std_path(const char *operation, AcArray *args, AcSpan span);
static AcValue ac_std_glob(AcArray *args, AcSpan span);
static AcValue ac_std_diff(const char *operation, AcArray *args, AcSpan span);

static void ac_std_arity(const char *operation, AcArray *args, size_t count, AcSpan span)
{
    ac_check_arity(operation, count, args->count, span);
}

static int ac_std_integer(AcValue value, const char *operation, int min, int max, AcSpan span)
{
    long double number = value.kind == AC_VALUE_NUMBER ? ac_number_value(&value) : NAN;
    if (!isfinite(number) || number < min || number > max || truncl(number) != number)
        ac_fail(span, "'%s' requires a whole number from %d to %d.", operation, min, max);
    return (int)number;
}

#define AC_REGEX_SCALAR_LIMIT 1000000
#define AC_REGEX_OUTPUT_BYTES ((size_t)16 * 1024 * 1024)

static AcText ac_std_regex_string(AcValue value, AcSpan span)
{
    if (value.kind != AC_VALUE_TEXT || value.as.text.is_char)
        ac_fail(span, "'Regex' requires a string argument.");
    return ac_require_string(value, "Regex", 1, span);
}

/* Decode the next scalar after the complete input has passed UTF-8 validation. */
static uint32_t ac_std_regex_decode(const unsigned char **next)
{
    uint32_t first = *(*next)++;
    uint32_t scalar;
    unsigned int continuation;
    if (first < 0x80)
        return first;
    if (first < 0xe0) {
        scalar = first & 0x1f;
        continuation = 1;
    } else if (first < 0xf0) {
        scalar = first & 0x0f;
        continuation = 2;
    } else {
        scalar = first & 0x07;
        continuation = 3;
    }
    for (unsigned int index = 0; index < continuation; index++)
        scalar = (scalar << 6) | (*(*next)++ & 0x3f);
    return scalar;
}

static AcValue ac_std_regex_points(AcText text, AcSpan span)
{
    const unsigned char *bytes = (const unsigned char *)text.bytes;
    if (text.length > 4 * (size_t)AC_REGEX_SCALAR_LIMIT)
        ac_fail(span, "Regex text exceeds 1,000,000 Unicode scalars.");
    if (!ac_fs_utf8_valid(bytes, text.length))
        ac_fail(span, "Regex text must be valid Unicode.");
    size_t count = 0;
    for (size_t index = 0; index < text.length; index++) {
        if ((bytes[index] & 0xc0) != 0x80)
            count++;
    }
    if (count > AC_REGEX_SCALAR_LIMIT)
        ac_fail(span, "Regex text exceeds 1,000,000 Unicode scalars.");

    AcArray *points = ac_heap_allocate(sizeof(*points) + count * sizeof(*points->values), AC_HEAP_ARRAY, span);
    points->count = count;
    for (size_t index = 0; index < count; index++)
        points->values[index] = ac_int((int32_t)ac_std_regex_decode(&bytes));
    return ac_array_value(points);
}

static size_t ac_std_regex_encode(char *bytes, uint32_t scalar)
{
    static const unsigned char prefix[] = { 0, 0xc0, 0xe0, 0xf0 };
    size_t width = 1;
    if (scalar >= 0x10000)
        width = 4;
    else if (scalar >= 0x800)
        width = 3;
    else if (scalar >= 0x80)
        width = 2;

    if (bytes != NULL) {
        for (size_t index = width - 1; index > 0; index--) {
            bytes[index] = (char)(0x80 | (scalar & 0x3f));
            scalar >>= 6;
        }
        bytes[0] = (char)(prefix[width - 1] | scalar);
    }
    return width;
}

static AcValue ac_std_regex_text(AcArray *args, AcSpan span)
{
    AcValue value = args->values[0];
    if (value.kind != AC_VALUE_ARRAY || value.as.array == NULL)
        ac_fail(span, "Regex text requires an array of Unicode scalars.");
    AcArray *points = value.as.array;
    int capacity = points->count > INT_MAX ? INT_MAX : (int)points->count;
    int start = ac_std_integer(args->values[1], "string.regexText", 0, capacity, span);
    int end = ac_std_integer(args->values[2], "string.regexText", start, capacity, span);
    if (end - start > AC_REGEX_SCALAR_LIMIT)
        ac_fail(span, "Regex text exceeds 1,000,000 Unicode scalars.");

    size_t length = 0;
    for (int index = start; index < end; index++) {
        AcValue point = points->values[index];
        long double scalar = point.kind == AC_VALUE_NUMBER ? ac_number_value(&point) : NAN;
        if (!isfinite(scalar) || scalar < 0 || scalar > 0x10ffff || truncl(scalar) != scalar ||
            (scalar >= 0xd800 && scalar <= 0xdfff))
            ac_fail(span, "Invalid Unicode scalar in regex text.");
        length += ac_std_regex_encode(NULL, (uint32_t)scalar);
    }
    if (length == 0)
        return ac_text("", 0, 0);

    char *bytes = ac_heap_allocate(length + 1, AC_HEAP_TEXT, span);
    size_t offset = 0;
    for (int index = start; index < end; index++)
        offset += ac_std_regex_encode(bytes + offset, (uint32_t)ac_number_value(&points->values[index]));
    bytes[length] = '\0';
    return ac_owned_text(bytes, length);
}

static AcValue ac_std_regex_join(AcValue value, AcSpan span)
{
    if (value.kind != AC_VALUE_LIST || value.as.list == NULL)
        ac_fail(span, "Regex join requires a list of strings.");
    AcList *parts = value.as.list;
    size_t length = 0;
    for (size_t index = 0; index < parts->count; index++) {
        AcText part = ac_std_regex_string(parts->values[index], span);
        if (part.length > AC_REGEX_OUTPUT_BYTES - length)
            ac_fail(span, "Regex output exceeds 16 MiB.");
        if (!ac_fs_utf8_valid((const unsigned char *)part.bytes, part.length))
            ac_fail(span, "Regex text must be valid Unicode.");
        length += part.length;
    }
    if (length == 0)
        return ac_text("", 0, 0);

    char *bytes = ac_heap_allocate(length + 1, AC_HEAP_TEXT, span);
    size_t offset = 0;
    for (size_t index = 0; index < parts->count; index++) {
        AcText part = parts->values[index].as.text;
        if (part.length != 0) {
            memcpy(bytes + offset, part.bytes, part.length);
            offset += part.length;
        }
    }
    bytes[length] = '\0';
    return ac_owned_text(bytes, length);
}

static AcValue ac_std_string(const char *operation, AcArray *args, AcSpan span)
{
    if (strcmp(operation, "string.regexCodePoints") == 0) {
        ac_std_arity(operation, args, 1, span);
        return ac_std_regex_points(ac_std_regex_string(args->values[0], span), span);
    }
    if (strcmp(operation, "string.regexText") == 0) {
        ac_std_arity(operation, args, 3, span);
        return ac_std_regex_text(args, span);
    }
    if (strcmp(operation, "string.regexJoin") == 0) {
        ac_std_arity(operation, args, 1, span);
        return ac_std_regex_join(args->values[0], span);
    }
    if (strcmp(operation, "string.regexError") == 0) {
        ac_std_arity(operation, args, 1, span);
        AcText message = ac_std_regex_string(args->values[0], span);
        if (message.length != 0 && memchr(message.bytes, '\0', message.length) != NULL)
            ac_fail(span, "Invalid regex diagnostic.");
        int length = message.length > INT_MAX ? INT_MAX : (int)message.length;
        ac_fail(span, "%.*s", length, message.bytes == NULL ? "" : message.bytes);
    }
    ac_fail(span, "Unknown standard library operation '%s'.", operation);
}

static long double ac_std_monotonic(AcSpan span)
{
#ifdef _WIN32
    (void)span;
    return (long double)GetTickCount64();
#else
    struct timespec time;
    if (clock_gettime(CLOCK_MONOTONIC, &time) != 0)
        ac_fail(span, "Could not read the monotonic clock.");
    return (long double)time.tv_sec * 1000 + time.tv_nsec / 1000000;
#endif
}

#ifdef _WIN32
static AcValue ac_std_current_directory(AcSpan span)
{
    DWORD capacity = GetCurrentDirectoryW(0, NULL);
    if (capacity == 0 || (size_t)capacity > SIZE_MAX / sizeof(wchar_t))
        ac_fail(span, "Could not read the working directory.");
    wchar_t *buffer = malloc((size_t)capacity * sizeof(*buffer));
    if (buffer == NULL)
        ac_fail(span, "Out of memory while reading the working directory.");
    DWORD length = GetCurrentDirectoryW(capacity, buffer);
    if (length == 0 || length >= capacity) {
        free(buffer);
        ac_fail(span, "Could not read the working directory.");
    }
    AcValue result = ac_owned_wide_text(buffer, length, "Directory name", span);
    free(buffer);
    return result;
}

static AcValue ac_std_directory_entries(wchar_t *path, DWORD attributes, AcSpan span)
{
    if (attributes == INVALID_FILE_ATTRIBUTES || !(attributes & FILE_ATTRIBUTE_DIRECTORY)) {
        free(path);
        ac_fail(span, "Could not list directory.");
    }
    size_t length = wcslen(path);
    if (length > SIZE_MAX / sizeof(*path) - 3) {
        free(path);
        ac_fail(span, "Directory path is too long.");
    }
    wchar_t *pattern = realloc(path, (length + 3) * sizeof(*pattern));
    if (pattern == NULL) {
        free(path);
        ac_fail(span, "Out of memory while listing a directory.");
    }
    if (pattern[length - 1] != L'\\' && pattern[length - 1] != L'/')
        pattern[length++] = L'\\';
    pattern[length++] = L'*';
    pattern[length] = L'\0';

    WIN32_FIND_DATAW entry;
    HANDLE find = FindFirstFileW(pattern, &entry);
    DWORD error = find == INVALID_HANDLE_VALUE ? GetLastError() : ERROR_SUCCESS;
    free(pattern);
    if (find == INVALID_HANDLE_VALUE) {
        if (error == ERROR_FILE_NOT_FOUND)
            return ac_array(NULL, 0, span);
        ac_fail(span, "Could not list directory (error %lu).", (unsigned long)error);
    }

    AcValue result = ac_list_new(span);
    do {
        if (wcscmp(entry.cFileName, L".") != 0 && wcscmp(entry.cFileName, L"..") != 0) {
            AcValue name = ac_owned_wide_text(entry.cFileName, wcslen(entry.cFileName), "Directory entry", span);
            (void)ac_list_push(result, name, span);
        }
    } while (FindNextFileW(find, &entry));
    error = GetLastError();
    FindClose(find);
    if (error != ERROR_NO_MORE_FILES)
        ac_fail(span, "Could not finish listing a directory (error %lu).", (unsigned long)error);
    return ac_array(result.as.list->values, result.as.list->count, span);
}
#else
static AcValue ac_std_current_directory(AcSpan span)
{
    char *path = getcwd(NULL, 0);
    if (path == NULL)
        ac_fail(span, "Could not read the working directory.");
    size_t length = strlen(path);
    if (!ac_fs_utf8_valid((const unsigned char *)path, length)) {
        free(path);
        ac_fail(span, "The working directory is not valid UTF-8.");
    }
    AcValue result = ac_copy_input_text(path, length, span);
    free(path);
    return result;
}

static AcValue ac_std_directory_entries(char *path, AcSpan span)
{
    DIR *directory = opendir(path);
    free(path);
    if (directory == NULL)
        ac_fail(span, "Could not list directory.");

    AcValue result = ac_list_new(span);
    int error;
    while (1) {
        errno = 0;
        struct dirent *entry = readdir(directory);
        if (entry == NULL) {
            error = errno;
            break;
        }
        if (strcmp(entry->d_name, ".") == 0 || strcmp(entry->d_name, "..") == 0)
            continue;
        size_t length = strlen(entry->d_name);
        if (!ac_fs_utf8_valid((const unsigned char *)entry->d_name, length)) {
            closedir(directory);
            ac_fail(span, "A directory entry is not valid UTF-8.");
        }
        (void)ac_list_push(result, ac_copy_input_text(entry->d_name, length, span), span);
    }
    closedir(directory);
    if (error != 0)
        ac_fail(span, "Could not finish listing a directory.");
    return ac_array(result.as.list->values, result.as.list->count, span);
}
#endif

static AcValue ac_std_filesystem(const char *operation, AcArray *args, AcSpan span)
{
    if (strcmp(operation, "fs.currentDirectory") == 0) {
        ac_std_arity(operation, args, 0, span);
        return ac_std_current_directory(span);
    }

    ac_std_arity(operation, args, 1, span);
    AcText path = ac_require_string(args->values[0], operation, 1, span);
    const char *path_error = ac_fs_path_error(path);
    if (path_error != NULL)
        ac_fail(span, "%s", path_error);
    int file_exists;
    int directory_exists;
#ifdef _WIN32
    wchar_t *native_path = ac_fs_wide_path(path, &path_error, span);
    if (native_path == NULL)
        ac_fail(span, "%s", path_error);
    DWORD attributes = GetFileAttributesW(native_path);
    file_exists = attributes != INVALID_FILE_ATTRIBUTES && !(attributes & FILE_ATTRIBUTE_DIRECTORY);
    directory_exists = attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY);
    if (strcmp(operation, "fs.entries") == 0)
        return ac_std_directory_entries(native_path, attributes, span);
    if (strcmp(operation, "fs.makeDirectory") == 0) {
        int created = directory_exists || CreateDirectoryW(native_path, NULL);
        if (!created && GetLastError() == ERROR_ALREADY_EXISTS) {
            attributes = GetFileAttributesW(native_path);
            created = attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY);
        }
        free(native_path);
        return ac_bool(created);
    }
#else
    char *native_path = ac_fs_posix_path(path, span);
    if (strcmp(operation, "fs.entries") == 0)
        return ac_std_directory_entries(native_path, span);
    struct stat status;
    int exists = stat(native_path, &status) == 0;
    directory_exists = exists && S_ISDIR(status.st_mode);
    file_exists = exists && !directory_exists;
    if (strcmp(operation, "fs.makeDirectory") == 0) {
        int created = directory_exists || mkdir(native_path, 0777) == 0;
        if (!created && errno == EEXIST)
            created = stat(native_path, &status) == 0 && S_ISDIR(status.st_mode);
        free(native_path);
        return ac_bool(created);
    }
#endif
    free(native_path);
    if (strcmp(operation, "fs.isFile") == 0)
        return ac_bool(file_exists);
    if (strcmp(operation, "fs.isDirectory") == 0)
        return ac_bool(directory_exists);
    ac_fail(span, "Unknown standard library operation '%s'.", operation);
}

#ifdef ARCTICC_HOSTED
static AcValue ac_standard_sqlite(const char *operation, AcArray *args, AcSpan span);
#endif

static AcValue ac_stdlib(AcValue operation, AcValue arguments, AcSpan span)
{
    AcText text = ac_require_string(operation, "__stdlib", 1, span);
    char name[64];
    if (text.length == 0 || text.length >= sizeof(name) || memchr(text.bytes, '\0', text.length) != NULL)
        ac_fail(span, "Invalid standard library operation.");
    if (arguments.kind != AC_VALUE_ARRAY || arguments.as.array == NULL)
        ac_fail(span, "Standard library arguments must be an array.");
    memcpy(name, text.bytes, text.length);
    name[text.length] = '\0';
    AcArray *args = arguments.as.array;

#ifdef ARCTICC_HOSTED
    if (strncmp(name, "sqlite.", 7) == 0)
        return ac_standard_sqlite(name, args, span);
#endif
#ifdef ARCTICC_ENABLE_WORKERS
    if (strcmp(name, "async.spawn") == 0 || strcmp(name, "async.isDone") == 0 || strcmp(name, "async.join") == 0)
        return ac_worker_operation(name, args, span);
#endif
#ifdef ARCTICC_ENABLE_FORMATS
    if (strncmp(name, "json.", 5) == 0 || strncmp(name, "csv.", 4) == 0 ||
        strncmp(name, "xml.", 4) == 0 || strncmp(name, "yaml.", 5) == 0)
        return ac_standard_data(name, args, span);
#endif
#ifdef ARCTICC_ENABLE_NETWORK
    if (strncmp(name, "net.", 4) == 0 || strncmp(name, "http.", 5) == 0)
        return ac_standard_network(name, args, span);
#endif
#ifdef ARCTICC_ENABLE_TIME
    if (strncmp(name, "time.", 5) == 0 || strncmp(name, "crypto.", 7) == 0)
        return ac_standard_time_crypto(name, args, span);
#endif
    if (strcmp(name, "fs.glob") == 0)
        return ac_std_glob(args, span);
    if (strncmp(name, "fs.", 3) == 0)
        return ac_std_filesystem(name, args, span);
    if (strncmp(name, "path.", 5) == 0)
        return ac_std_path(name, args, span);
    if (strncmp(name, "string.", 7) == 0)
        return ac_std_string(name, args, span);
    if (strncmp(name, "diff.", 5) == 0)
        return ac_std_diff(name, args, span);
    if (strcmp(name, "io.writeError") == 0) {
        ac_std_arity(name, args, 1, span);
        AcText message = ac_require_string(args->values[0], name, 1, span);
        ac_write_stream(stderr, message.bytes, message.length);
        return ac_null();
    }
    if (strcmp(name, "io.flush") == 0) {
        ac_std_arity(name, args, 0, span);
        if (fflush(stdout) != 0 || fflush(stderr) != 0)
            ac_fail(span, "Could not flush the output streams.");
        return ac_null();
    }
    if (strcmp(name, "test.require") == 0) {
        ac_std_arity(name, args, 2, span);
        if (args->values[0].kind != AC_VALUE_BOOL)
            ac_fail(span, "test.require requires a boolean condition.");
        AcText message = ac_require_string(args->values[1], name, 2, span);
        if (!args->values[0].as.boolean) {
            int length = message.length > INT_MAX ? INT_MAX : (int)message.length;
            ac_fail(span, "Assertion failed: %.*s", length, message.bytes == NULL ? "" : message.bytes);
        }
        return ac_null();
    }
    if (strcmp(name, "async.after") == 0) {
        ac_std_arity(name, args, 1, span);
        int delay = ac_std_integer(args->values[0], name, 0, 60000, span);
        return ac_num(ac_std_monotonic(span) + delay);
    }
    if (strcmp(name, "async.remaining") == 0) {
        ac_std_arity(name, args, 1, span);
        AcValue timer = args->values[0];
        long double now = ac_std_monotonic(span);
        long double deadline = timer.kind == AC_VALUE_NUMBER ? ac_number_value(&timer) : NAN;
        if (!isfinite(deadline) || deadline < 0 || deadline > now + 60000 || truncl(deadline) != deadline)
            ac_fail(span, "Invalid timer.");
        return ac_num(deadline > now ? deadline - now : 0);
    }
    ac_fail(span, "Unknown standard library operation '%s'.", name);
}
