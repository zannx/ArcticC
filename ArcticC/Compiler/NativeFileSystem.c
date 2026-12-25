/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

/* Native std:fs support. This file is concatenated after NativeRuntime.c. */

#ifndef _WIN32
#include <fcntl.h>
#include <sys/stat.h>
#include <sys/types.h>
#include <unistd.h>
#endif

#define AC_FS_BUFFER_CHUNK ((size_t)65536)
#define AC_FS_TEMP_ATTEMPTS 128

typedef struct {
    unsigned char *bytes;
    size_t length;
    size_t capacity;
} AcFsBuffer;

#ifdef ARCTICC_ENABLE_WORKERS
static atomic_ulong ac_fs_temp_serial;
#else
static unsigned long ac_fs_temp_serial;
#endif

static int ac_fs_utf8_valid(const unsigned char *bytes, size_t length)
{
    size_t index = 0;

    if (length != 0 && bytes == NULL)
        return 0;

    while (index < length) {
        unsigned char first = bytes[index++];
        size_t remaining = length - index;

        if (first <= 0x7f)
            continue;

        if (first >= 0xc2 && first <= 0xdf) {
            if (remaining < 1 || bytes[index] < 0x80 || bytes[index] > 0xbf)
                return 0;
            index += 1;
            continue;
        }

        if (first >= 0xe0 && first <= 0xef) {
            unsigned char second;
            if (remaining < 2)
                return 0;
            second = bytes[index];
            if (bytes[index + 1] < 0x80 || bytes[index + 1] > 0xbf)
                return 0;
            if (first == 0xe0) {
                if (second < 0xa0 || second > 0xbf)
                    return 0;
            } else if (first == 0xed) {
                if (second < 0x80 || second > 0x9f)
                    return 0;
            } else if (second < 0x80 || second > 0xbf) {
                return 0;
            }
            index += 2;
            continue;
        }

        if (first >= 0xf0 && first <= 0xf4) {
            unsigned char second;
            if (remaining < 3)
                return 0;
            second = bytes[index];
            if (bytes[index + 1] < 0x80 || bytes[index + 1] > 0xbf ||
                bytes[index + 2] < 0x80 || bytes[index + 2] > 0xbf)
                return 0;
            if (first == 0xf0) {
                if (second < 0x90 || second > 0xbf)
                    return 0;
            } else if (first == 0xf4) {
                if (second < 0x80 || second > 0x8f)
                    return 0;
            } else if (second < 0x80 || second > 0xbf) {
                return 0;
            }
            index += 3;
            continue;
        }

        return 0;
    }

    return 1;
}

static AcText ac_fs_require_string(AcValue value, const char *description, AcSpan span)
{
    if (value.kind != AC_VALUE_TEXT || value.as.text.is_char)
        ac_fail(span, "%s must be a string.", description);
    if (value.as.text.length != 0 && value.as.text.bytes == NULL)
        ac_fail(span, "Invalid string value for %s.", description);
    return value.as.text;
}

static const char *ac_fs_path_error(AcText path)
{
    if (path.length == 0)
        return "File path cannot be empty.";
    if (path.bytes == NULL)
        return "File path is invalid.";
    if (memchr(path.bytes, '\0', path.length) != NULL)
        return "File path cannot contain a NUL byte.";
    if (!ac_fs_utf8_valid((const unsigned char *)path.bytes, path.length))
        return "File path is not valid UTF-8.";
    return NULL;
}

static AcValue ac_fs_message(const char *message)
{
    return ac_text(message, strlen(message), 0);
}

static AcValue ac_fs_read_result(int status, AcValue text, AcSpan span)
{
    AcValue elements[2];
    elements[0] = ac_num((long double)status);
    elements[1] = text;
    return ac_array(elements, 2, span);
}

static AcValue ac_fs_read_error(int status, const char *message, AcSpan span)
{
    return ac_fs_read_result(status, ac_fs_message(message), span);
}

static void ac_fs_buffer_dispose(AcFsBuffer *buffer)
{
    free(buffer->bytes);
    buffer->bytes = NULL;
    buffer->length = 0;
    buffer->capacity = 0;
}

static void ac_fs_buffer_append(
    AcFsBuffer *buffer,
    const unsigned char *bytes,
    size_t count,
    AcSpan span)
{
    size_t required;
    size_t capacity;
    unsigned char *grown;

    if (count == 0)
        return;
    if (bytes == NULL || count > SIZE_MAX - buffer->length) {
        ac_fs_buffer_dispose(buffer);
        ac_fail(span, "File is too large.");
    }

    required = buffer->length + count;
    if (required > buffer->capacity) {
        capacity = buffer->capacity == 0 ? AC_FS_BUFFER_CHUNK : buffer->capacity;
        while (capacity < required) {
            if (capacity > SIZE_MAX / 2) {
                capacity = required;
                break;
            }
            capacity *= 2;
        }

        grown = (unsigned char *)realloc(buffer->bytes, capacity);
        if (grown == NULL) {
            ac_fs_buffer_dispose(buffer);
            ac_fail(span, "Out of memory while reading a file.");
        }
        buffer->bytes = grown;
        buffer->capacity = capacity;
    }

    memcpy(buffer->bytes + buffer->length, bytes, count);
    buffer->length = required;
}

static AcValue ac_fs_read_success(AcFsBuffer *buffer, AcSpan span)
{
    const unsigned char *bytes = buffer->bytes;
    size_t length = buffer->length;
    AcValue text;

    if (length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf) {
        bytes += 3;
        length -= 3;
    }

    if (!ac_fs_utf8_valid(bytes, length)) {
        ac_fs_buffer_dispose(buffer);
        return ac_fs_read_error(2, "File contents are not valid UTF-8.", span);
    }

    text = length == 0
        ? ac_text("", 0, 0)
        : ac_copy_input_text(bytes, length, span);
    ac_fs_buffer_dispose(buffer);
    return ac_fs_read_result(0, text, span);
}

#ifdef _WIN32

static wchar_t *ac_fs_wide_path(AcText path, const char **error, AcSpan span)
{
    int wide_length;
    int converted;
    wchar_t *wide;

    *error = NULL;
    if (path.length > (size_t)INT_MAX) {
        *error = "File path is too long.";
        return NULL;
    }

    wide_length = MultiByteToWideChar(
        CP_UTF8, MB_ERR_INVALID_CHARS, path.bytes, (int)path.length, NULL, 0);
    if (wide_length <= 0) {
        *error = "File path is not valid UTF-8.";
        return NULL;
    }
    if ((size_t)wide_length > (SIZE_MAX / sizeof(*wide)) - 1)
        ac_fail(span, "File path is too large.");

    wide = (wchar_t *)malloc(((size_t)wide_length + 1) * sizeof(*wide));
    if (wide == NULL)
        ac_fail(span, "Out of memory while processing a file path.");
    converted = MultiByteToWideChar(
        CP_UTF8, MB_ERR_INVALID_CHARS, path.bytes, (int)path.length, wide, wide_length);
    if (converted != wide_length) {
        free(wide);
        *error = "File path could not be converted to UTF-16.";
        return NULL;
    }
    wide[wide_length] = L'\0';
    return wide;
}

static int ac_fs_windows_missing_error(DWORD error)
{
    return error == ERROR_FILE_NOT_FOUND ||
        error == ERROR_PATH_NOT_FOUND ||
        error == ERROR_INVALID_DRIVE;
}

static wchar_t *ac_fs_windows_temp_path(const wchar_t *path, AcSpan span)
{
    wchar_t suffix[96];
    size_t path_length = wcslen(path);
    size_t prefix_length = 0;
    size_t suffix_length;
    size_t index;
    int printed;
    wchar_t *temporary;
    unsigned long serial = ++ac_fs_temp_serial;

    for (index = path_length; index > 0; index--) {
        if (path[index - 1] == L'\\' || path[index - 1] == L'/') {
            prefix_length = index;
            break;
        }
    }
    if (prefix_length == 0 && path_length >= 2 && path[1] == L':')
        prefix_length = 2;

    if (serial == 0)
        serial = ++ac_fs_temp_serial;
    printed = swprintf(
        suffix,
        sizeof(suffix) / sizeof(suffix[0]),
        L".arcticc.tmp.%lu.%lu",
        (unsigned long)GetCurrentProcessId(),
        serial);
    if (printed <= 0)
        ac_fail(span, "Could not construct a temporary file name.");
    suffix_length = (size_t)printed;
    if (prefix_length > SIZE_MAX - suffix_length - 1 ||
        prefix_length + suffix_length > (SIZE_MAX / sizeof(*temporary)) - 1)
        ac_fail(span, "File path is too large.");

    temporary = (wchar_t *)malloc(
        (prefix_length + suffix_length + 1) * sizeof(*temporary));
    if (temporary == NULL)
        ac_fail(span, "Out of memory while constructing a temporary file name.");
    if (prefix_length != 0)
        memcpy(temporary, path, prefix_length * sizeof(*temporary));
    memcpy(temporary + prefix_length, suffix, (suffix_length + 1) * sizeof(*temporary));
    return temporary;
}

static AcValue ac_fs_read(AcValue path_value, AcSpan span)
{
    AcText path = ac_fs_require_string(path_value, "File path", span);
    const char *error = ac_fs_path_error(path);
    wchar_t *wide;
    HANDLE file;
    AcFsBuffer buffer = { NULL, 0, 0 };

    if (error != NULL)
        return ac_fs_read_error(2, error, span);

    wide = ac_fs_wide_path(path, &error, span);
    if (wide == NULL)
        return ac_fs_read_error(2, error, span);

    file = CreateFileW(
        wide,
        GENERIC_READ,
        FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
        NULL,
        OPEN_EXISTING,
        FILE_ATTRIBUTE_NORMAL | FILE_FLAG_SEQUENTIAL_SCAN,
        NULL);
    if (file == INVALID_HANDLE_VALUE) {
        DWORD code = GetLastError();
        int missing = ac_fs_windows_missing_error(code);
        free(wide);
        return ac_fs_read_error(
            missing ? 1 : 2,
            missing ? "File or parent directory was not found."
                    : "Could not open file for reading.",
            span);
    }
    free(wide);

    for (;;) {
        unsigned char chunk[AC_FS_BUFFER_CHUNK];
        DWORD count = 0;
        if (!ReadFile(file, chunk, (DWORD)sizeof(chunk), &count, NULL)) {
            (void)CloseHandle(file);
            ac_fs_buffer_dispose(&buffer);
            return ac_fs_read_error(2, "Could not read file.", span);
        }
        if (count == 0)
            break;
        ac_fs_buffer_append(&buffer, chunk, (size_t)count, span);
    }

    if (!CloseHandle(file)) {
        ac_fs_buffer_dispose(&buffer);
        return ac_fs_read_error(2, "Could not close file after reading.", span);
    }
    return ac_fs_read_success(&buffer, span);
}

static AcValue ac_fs_write(AcValue path_value, AcValue content_value, AcSpan span)
{
    AcText path = ac_fs_require_string(path_value, "File path", span);
    AcText content = ac_fs_require_string(content_value, "File content", span);
    const char *error = ac_fs_path_error(path);
    wchar_t *wide;
    wchar_t *temporary = NULL;
    HANDLE file = INVALID_HANDLE_VALUE;
    int owns_temporary = 0;
    int attempt;

    if (error != NULL)
        return ac_fs_message(error);
    if (!ac_fs_utf8_valid((const unsigned char *)content.bytes, content.length))
        return ac_fs_message("File content is not valid UTF-8.");

    wide = ac_fs_wide_path(path, &error, span);
    if (wide == NULL)
        return ac_fs_message(error);

    for (attempt = 0; attempt < AC_FS_TEMP_ATTEMPTS; attempt++) {
        DWORD code;
        temporary = ac_fs_windows_temp_path(wide, span);
        file = CreateFileW(
            temporary, GENERIC_WRITE, 0, NULL, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, NULL);
        if (file != INVALID_HANDLE_VALUE) {
            owns_temporary = 1;
            break;
        }
        code = GetLastError();
        free(temporary);
        temporary = NULL;
        if (code != ERROR_FILE_EXISTS && code != ERROR_ALREADY_EXISTS) {
            free(wide);
            return ac_fs_message(
                ac_fs_windows_missing_error(code)
                    ? "Parent directory was not found."
                    : "Could not create a temporary file for writing.");
        }
    }

    if (file == INVALID_HANDLE_VALUE) {
        free(wide);
        return ac_fs_message("Could not create a unique temporary file for writing.");
    }

    {
        size_t offset = 0;
        while (offset < content.length) {
            size_t remaining = content.length - offset;
            DWORD requested = (DWORD)(remaining > AC_FS_BUFFER_CHUNK
                ? AC_FS_BUFFER_CHUNK
                : remaining);
            DWORD written = 0;
            if (!WriteFile(file, content.bytes + offset, requested, &written, NULL) ||
                written == 0) {
                (void)CloseHandle(file);
                if (owns_temporary)
                    (void)DeleteFileW(temporary);
                free(temporary);
                free(wide);
                return ac_fs_message("Could not write file contents.");
            }
            offset += (size_t)written;
        }
    }

    if (!FlushFileBuffers(file)) {
        (void)CloseHandle(file);
        if (owns_temporary)
            (void)DeleteFileW(temporary);
        free(temporary);
        free(wide);
        return ac_fs_message("Could not flush file contents.");
    }
    if (!CloseHandle(file)) {
        if (owns_temporary)
            (void)DeleteFileW(temporary);
        free(temporary);
        free(wide);
        return ac_fs_message("Could not close the temporary file.");
    }

    if (!MoveFileExW(
        temporary, wide, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH)) {
        if (owns_temporary)
            (void)DeleteFileW(temporary);
        free(temporary);
        free(wide);
        return ac_fs_message("Could not replace the destination file.");
    }

    free(temporary);
    free(wide);
    return ac_null();
}

#else

static char *ac_fs_posix_path(AcText path, AcSpan span)
{
    char *result;

    if (path.length == SIZE_MAX)
        ac_fail(span, "File path is too large.");
    result = (char *)malloc(path.length + 1);
    if (result == NULL)
        ac_fail(span, "Out of memory while processing a file path.");
    memcpy(result, path.bytes, path.length);
    result[path.length] = '\0';
    return result;
}

static char *ac_fs_posix_temp_path(const char *path, AcSpan span)
{
    char suffix[96];
    size_t path_length = strlen(path);
    size_t prefix_length = 0;
    size_t suffix_length;
    size_t index;
    int printed;
    char *temporary;
    unsigned long serial = ++ac_fs_temp_serial;

    for (index = path_length; index > 0; index--) {
        if (path[index - 1] == '/') {
            prefix_length = index;
            break;
        }
    }

    if (serial == 0)
        serial = ++ac_fs_temp_serial;
    printed = snprintf(
        suffix,
        sizeof(suffix),
        ".arcticc.tmp.%ld.%lu",
        (long)getpid(),
        serial);
    if (printed <= 0 || (size_t)printed >= sizeof(suffix))
        ac_fail(span, "Could not construct a temporary file name.");
    suffix_length = (size_t)printed;
    if (prefix_length > SIZE_MAX - suffix_length - 1)
        ac_fail(span, "File path is too large.");

    temporary = (char *)malloc(prefix_length + suffix_length + 1);
    if (temporary == NULL)
        ac_fail(span, "Out of memory while constructing a temporary file name.");
    if (prefix_length != 0)
        memcpy(temporary, path, prefix_length);
    memcpy(temporary + prefix_length, suffix, suffix_length + 1);
    return temporary;
}

static AcValue ac_fs_read(AcValue path_value, AcSpan span)
{
    AcText path = ac_fs_require_string(path_value, "File path", span);
    const char *error = ac_fs_path_error(path);
    char *native_path;
    int file;
    AcFsBuffer buffer = { NULL, 0, 0 };

    if (error != NULL)
        return ac_fs_read_error(2, error, span);

    native_path = ac_fs_posix_path(path, span);
    do {
        file = open(native_path, O_RDONLY);
    } while (file < 0 && errno == EINTR);
    if (file < 0) {
        int code = errno;
        free(native_path);
        return ac_fs_read_error(
            code == ENOENT ? 1 : 2,
            code == ENOENT
                ? "File or parent directory was not found."
                : "Could not open file for reading.",
            span);
    }
    free(native_path);

    for (;;) {
        unsigned char chunk[AC_FS_BUFFER_CHUNK];
        ssize_t count = read(file, chunk, sizeof(chunk));
        if (count < 0) {
            if (errno == EINTR)
                continue;
            (void)close(file);
            ac_fs_buffer_dispose(&buffer);
            return ac_fs_read_error(2, "Could not read file.", span);
        }
        if (count == 0)
            break;
        ac_fs_buffer_append(&buffer, chunk, (size_t)count, span);
    }

    if (close(file) != 0) {
        ac_fs_buffer_dispose(&buffer);
        return ac_fs_read_error(2, "Could not close file after reading.", span);
    }
    return ac_fs_read_success(&buffer, span);
}

static AcValue ac_fs_write(AcValue path_value, AcValue content_value, AcSpan span)
{
    AcText path = ac_fs_require_string(path_value, "File path", span);
    AcText content = ac_fs_require_string(content_value, "File content", span);
    const char *error = ac_fs_path_error(path);
    char *native_path;
    char *temporary = NULL;
    int file = -1;
    int owns_temporary = 0;
    int attempt;

    if (error != NULL)
        return ac_fs_message(error);
    if (!ac_fs_utf8_valid((const unsigned char *)content.bytes, content.length))
        return ac_fs_message("File content is not valid UTF-8.");

    native_path = ac_fs_posix_path(path, span);
    for (attempt = 0; attempt < AC_FS_TEMP_ATTEMPTS; attempt++) {
        int flags = O_WRONLY | O_CREAT | O_EXCL;
#ifdef O_CLOEXEC
        flags |= O_CLOEXEC;
#endif
        temporary = ac_fs_posix_temp_path(native_path, span);
        do {
            file = open(temporary, flags, (mode_t)0666);
        } while (file < 0 && errno == EINTR);
        if (file >= 0) {
            owns_temporary = 1;
            break;
        }
        {
            int code = errno;
            free(temporary);
            temporary = NULL;
            if (code != EEXIST) {
                free(native_path);
                return ac_fs_message(
                    code == ENOENT
                        ? "Parent directory was not found."
                        : "Could not create a temporary file for writing.");
            }
        }
    }

    if (file < 0) {
        free(native_path);
        return ac_fs_message("Could not create a unique temporary file for writing.");
    }

    {
        size_t offset = 0;
        while (offset < content.length) {
            size_t remaining = content.length - offset;
            size_t requested = remaining > AC_FS_BUFFER_CHUNK
                ? AC_FS_BUFFER_CHUNK
                : remaining;
            ssize_t written = write(file, content.bytes + offset, requested);
            if (written < 0) {
                if (errno == EINTR)
                    continue;
                (void)close(file);
                if (owns_temporary)
                    (void)unlink(temporary);
                free(temporary);
                free(native_path);
                return ac_fs_message("Could not write file contents.");
            }
            if (written == 0) {
                (void)close(file);
                if (owns_temporary)
                    (void)unlink(temporary);
                free(temporary);
                free(native_path);
                return ac_fs_message("Could not write file contents.");
            }
            offset += (size_t)written;
        }
    }

    if (fsync(file) != 0) {
        (void)close(file);
        if (owns_temporary)
            (void)unlink(temporary);
        free(temporary);
        free(native_path);
        return ac_fs_message("Could not flush file contents.");
    }
    if (close(file) != 0) {
        if (owns_temporary)
            (void)unlink(temporary);
        free(temporary);
        free(native_path);
        return ac_fs_message("Could not close the temporary file.");
    }

    if (rename(temporary, native_path) != 0) {
        if (owns_temporary)
            (void)unlink(temporary);
        free(temporary);
        free(native_path);
        return ac_fs_message("Could not replace the destination file.");
    }

    free(temporary);
    free(native_path);
    return ac_null();
}

#endif
