/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

/* Network primitives for the hosted standard library. */
#ifdef _WIN32
#include <winsock2.h>
#include <ws2tcpip.h>
#ifdef ARCTICC_ENABLE_HTTP
#include <winhttp.h>
#endif
#else
#include <arpa/inet.h>
#include <fcntl.h>
#include <netdb.h>
#include <poll.h>
#include <sys/socket.h>
#include <unistd.h>
#ifdef ARCTICC_ENABLE_HTTP
#include <curl/curl.h>
#endif
#endif

#define AC_NETWORK_BODY_LIMIT ((size_t)4194304)
#define AC_NETWORK_HEADER_LIMIT ((size_t)16384)
#define AC_NETWORK_TIMEOUT_LIMIT 60000
#define AC_NETWORK_HOST_LENGTH 253
#define AC_NETWORK_CONTENT_TYPE_LENGTH 200
#define AC_NETWORK_URL_LENGTH 4096
#define AC_NETWORK_ADDRESS_COUNT 64
#define AC_NETWORK_ADDRESS_LENGTH 80

#ifdef _WIN32
typedef SOCKET AcNetworkSocket;
typedef int AcNetworkSockLength;
#define AC_NETWORK_BAD_SOCKET INVALID_SOCKET
#define AC_NETWORK_SHUTDOWN_SEND SD_SEND
#else
typedef int AcNetworkSocket;
typedef socklen_t AcNetworkSockLength;
#define AC_NETWORK_BAD_SOCKET (-1)
#define AC_NETWORK_SHUTDOWN_SEND SHUT_WR
#endif

typedef struct {
    char *bytes;
    size_t length;
    size_t capacity;
    const char *error;
} AcNetworkBuffer;

static void ac_network_validate_arity(const char *operation, const AcArray *args, size_t count, AcSpan span)
{
    if (args->count != count)
        ac_fail(span, "'%s' expects %zu argument(s).", operation, count);
}

static int ac_network_integer(AcValue value, const char *name, int maximum, AcSpan span)
{
    if (value.kind != AC_VALUE_NUMBER)
        ac_fail(span, "%s must be an integer from 1 to %d.", name, maximum);
    long double number = ac_number_value(&value);
    if (!isfinite(number) || number < 1 || number > maximum || truncl(number) != number)
        ac_fail(span, "%s must be an integer from 1 to %d.", name, maximum);
    return (int)number;
}

static void ac_network_identifier(AcValue value, const char *name, char *destination, size_t maximum,
    int allow_space, AcSpan span)
{
    AcText text = ac_require_string(value, name, 1, span);
    size_t index;
    unsigned char min = allow_space ? ' ' : '!';
    if (text.length == 0 || text.length > maximum)
        ac_fail(span, "%s must contain 1 to %zu printable ASCII characters.", name, maximum);
    for (index = 0; index < text.length; index++) {
        unsigned char character = (unsigned char)text.bytes[index];
        if (character < min || character > '~')
            ac_fail(span, "%s must contain 1 to %zu printable ASCII characters.", name, maximum);
    }
    memcpy(destination, text.bytes, text.length);
    destination[text.length] = '\0';
}

static AcText ac_network_body(AcValue value, AcSpan span)
{
    AcText body = ac_require_string(value, "network body", 1, span);
    if (body.length > AC_NETWORK_BODY_LIMIT)
        ac_fail(span, "Network body exceeds 4 MiB.");
    if (!ac_fs_utf8_valid((const unsigned char *)body.bytes, body.length))
        ac_fail(span, "Network body contains invalid UTF-8.");
    return body;
}

static AcValue ac_network_copy(const char *bytes, size_t length, AcSpan span)
{
    char *owned = (char *)ac_heap_allocate(length + 1, AC_HEAP_TEXT, span);
    if (length != 0)
        memcpy(owned, bytes, length);
    owned[length] = '\0';
    return ac_owned_text(owned, length);
}

static int ac_network_append(AcNetworkBuffer *buffer, const char *bytes, size_t length)
{
    size_t required;
    if (length > AC_NETWORK_BODY_LIMIT - buffer->length) {
        buffer->error = "Response body exceeds 4 MiB.";
        return 0;
    }
    required = buffer->length + length;
    if (required > buffer->capacity) {
        size_t capacity = buffer->capacity == 0 ? 8192 : buffer->capacity;
        char *expanded;
        while (capacity < required)
            capacity *= 2;
        expanded = (char *)realloc(buffer->bytes, capacity);
        if (expanded == NULL) {
            buffer->error = "Out of memory while reading network response.";
            return 0;
        }
        buffer->bytes = expanded;
        buffer->capacity = capacity;
    }
    if (length != 0)
        memcpy(buffer->bytes + buffer->length, bytes, length);
    buffer->length = required;
    return 1;
}

static AcValue ac_network_finish_text(AcNetworkBuffer *buffer, const char *operation, AcSpan span)
{
    AcValue value;
    if (buffer->error != NULL || !ac_fs_utf8_valid((const unsigned char *)buffer->bytes, buffer->length)) {
        const char *error = buffer->error != NULL ? buffer->error : "Response is not valid UTF-8.";
        free(buffer->bytes);
        ac_fail(span, "'%s' failed: %s", operation, error);
    }
    value = ac_network_copy(buffer->bytes, buffer->length, span);
    free(buffer->bytes);
    return value;
}

static int ac_network_socket_system_start(void)
{
#ifdef _WIN32
    WSADATA data;
    return WSAStartup(MAKEWORD(2, 2), &data) == 0;
#else
    return 1;
#endif
}

static void ac_network_socket_system_stop(void)
{
#ifdef _WIN32
    WSACleanup();
#endif
}

static void ac_network_close(AcNetworkSocket socket_fd)
{
    if (socket_fd == AC_NETWORK_BAD_SOCKET)
        return;
#ifdef _WIN32
    closesocket(socket_fd);
#else
    close(socket_fd);
#endif
}

static uint64_t ac_network_now(void)
{
#ifdef _WIN32
    return GetTickCount64();
#else
    struct timespec value = {0, 0};
    (void)clock_gettime(CLOCK_MONOTONIC, &value);
    return (uint64_t)value.tv_sec * 1000 + (uint64_t)value.tv_nsec / 1000000;
#endif
}

static int ac_network_remaining(uint64_t deadline)
{
    uint64_t now = ac_network_now();
    return now >= deadline ? 0 : (int)(deadline - now);
}

static int ac_network_timeout(AcValue value, AcSpan span)
{
    int timeout = ac_network_integer(value, "Timeout in milliseconds", AC_NETWORK_TIMEOUT_LIMIT, span);
#ifdef ARCTICC_HOSTED_WEB
    if (ac_web_deadline) {
        int remaining = ac_network_remaining(ac_web_deadline);
        if (!remaining)
            ac_fail(span, "Web handler timed out.");
        if (timeout > remaining)
            return remaining;
    }
#endif
    return timeout;
}

static int ac_network_nonblocking(AcNetworkSocket socket_fd)
{
#ifdef _WIN32
    u_long enabled = 1;
    return ioctlsocket(socket_fd, FIONBIO, &enabled) == 0;
#else
    int flags = fcntl(socket_fd, F_GETFL);
    return flags >= 0 && fcntl(socket_fd, F_SETFL, flags | O_NONBLOCK) == 0;
#endif
}

static int ac_network_interrupted(void)
{
#ifdef _WIN32
    return WSAGetLastError() == WSAEINTR;
#else
    return errno == EINTR;
#endif
}

static int ac_network_pending(void)
{
#ifdef _WIN32
    int error = WSAGetLastError();
    return error == WSAEWOULDBLOCK || error == WSAEINPROGRESS || error == WSAEALREADY;
#else
    return errno == EAGAIN || errno == EWOULDBLOCK || errno == EINPROGRESS || errno == EALREADY;
#endif
}

/* 1: ready, 0: timed out, -1: failed. */
static int ac_network_wait(AcNetworkSocket socket_fd, int want_write, uint64_t deadline)
{
    for (;;) {
        int remaining = ac_network_remaining(deadline);
        int ready;
        if (remaining == 0)
            return 0;
#ifdef _WIN32
        fd_set read_set;
        fd_set write_set;
        fd_set error_set;
        struct timeval timeout = {remaining / 1000, (remaining % 1000) * 1000};
        FD_ZERO(&read_set);
        FD_ZERO(&write_set);
        FD_ZERO(&error_set);
        if (want_write)
            FD_SET(socket_fd, &write_set);
        else
            FD_SET(socket_fd, &read_set);
        FD_SET(socket_fd, &error_set);
        ready = select(0, want_write ? NULL : &read_set, want_write ? &write_set : NULL, &error_set, &timeout);
#else
        struct pollfd descriptor = { socket_fd, want_write ? POLLOUT : POLLIN, 0 };
        ready = poll(&descriptor, 1, remaining);
#endif
        if (ready >= 0)
            return ready == 0 ? 0 : 1;
        if (!ac_network_interrupted())
            return -1;
    }
}

static const char *ac_network_socket_error(int result)
{
    return result == 0 ? "Operation timed out." : "Socket communication failed.";
}

static int ac_network_send(AcNetworkSocket socket_fd, const char *bytes, size_t length, uint64_t deadline)
{
    size_t offset = 0;
    while (offset < length) {
        int chunk_length = (int)(length - offset);
        int ready = ac_network_wait(socket_fd, 1, deadline);
        int sent;
        if (ready <= 0)
            return ready;
#ifdef MSG_NOSIGNAL
        sent = (int)send(socket_fd, bytes + offset, chunk_length, MSG_NOSIGNAL);
#else
        sent = (int)send(socket_fd, bytes + offset, chunk_length, 0);
#endif
        if (sent > 0) {
            offset += (size_t)sent;
        } else if (sent == 0 || (!ac_network_pending() && !ac_network_interrupted())) {
            return -1;
        }
    }
    return 1;
}

static int ac_network_receive(AcNetworkSocket socket_fd, char *bytes, int length, uint64_t deadline)
{
    for (;;) {
        int ready = ac_network_wait(socket_fd, 0, deadline);
        int received;
        if (ready <= 0)
            return ready == 0 ? -2 : -1;
        received = (int)recv(socket_fd, bytes, length, 0);
        if (received >= 0)
            return received;
        if (!ac_network_pending() && !ac_network_interrupted())
            return -1;
    }
}

static AcValue ac_network_resolve(const AcArray *args, AcSpan span)
{
    char host[AC_NETWORK_HOST_LENGTH + 1];
    char addresses[AC_NETWORK_ADDRESS_COUNT][AC_NETWORK_ADDRESS_LENGTH];
    AcValue results[AC_NETWORK_ADDRESS_COUNT];
    size_t count = 0;
    size_t index;
    struct addrinfo hints = {0};
    struct addrinfo *list = NULL;
    const struct addrinfo *address;
    int lookup;

    ac_network_identifier(args->values[0], "Host", host, AC_NETWORK_HOST_LENGTH, 0, span);
    if (!ac_network_socket_system_start())
        ac_fail(span, "Could not initialize socket support.");
    hints.ai_family = AF_UNSPEC;
    hints.ai_socktype = SOCK_STREAM;
    lookup = getaddrinfo(host, NULL, &hints, &list);
    for (address = list; address != NULL && count < AC_NETWORK_ADDRESS_COUNT; address = address->ai_next) {
        char numeric[AC_NETWORK_ADDRESS_LENGTH];
        if (getnameinfo(address->ai_addr, (AcNetworkSockLength)address->ai_addrlen, numeric, sizeof(numeric),
            NULL, 0, NI_NUMERICHOST) != 0)
            continue;
        for (index = 0; index < count && strcmp(addresses[index], numeric) != 0; index++) { }
        if (index == count)
            strcpy(addresses[count++], numeric);
    }
    if (list != NULL)
        freeaddrinfo(list);
    ac_network_socket_system_stop();
    if (lookup != 0)
        ac_fail(span, "'net.resolve' could not resolve the host.");
    for (index = 0; index < count; index++)
        results[index] = ac_network_copy(addresses[index], strlen(addresses[index]), span);
    return ac_array(results, count, span);
}

static AcNetworkSocket ac_network_connect(const struct addrinfo *addresses, uint64_t deadline)
{
    const struct addrinfo *address;
    for (address = addresses; address != NULL && ac_network_remaining(deadline) != 0; address = address->ai_next) {
        AcNetworkSocket socket_fd = socket(address->ai_family, address->ai_socktype, address->ai_protocol);
        if (socket_fd == AC_NETWORK_BAD_SOCKET)
            continue;
        if (ac_network_nonblocking(socket_fd)) {
            int connected = connect(socket_fd, address->ai_addr, (AcNetworkSockLength)address->ai_addrlen);
            if (connected == 0)
                return socket_fd;
            if ((ac_network_pending() || ac_network_interrupted()) && ac_network_wait(socket_fd, 1, deadline) == 1) {
                int error;
                AcNetworkSockLength length = (AcNetworkSockLength)sizeof(error);
                if (getsockopt(socket_fd, SOL_SOCKET, SO_ERROR, (char *)&error, &length) == 0 && error == 0)
                    return socket_fd;
            }
        }
        ac_network_close(socket_fd);
    }
    return AC_NETWORK_BAD_SOCKET;
}

static AcValue ac_network_exchange(const AcArray *args, AcSpan span)
{
    char host[AC_NETWORK_HOST_LENGTH + 1];
    char service[6];
    struct addrinfo hints = {0};
    struct addrinfo *list = NULL;
    AcNetworkSocket socket_fd;
    AcNetworkBuffer response = {0};
    int lookup;
    int ready;
    int port = ac_network_integer(args->values[1], "Port", 65535, span);
    AcText body = ac_network_body(args->values[2], span);
    int timeout = ac_network_timeout(args->values[3], span);
    uint64_t deadline = ac_network_now() + (uint64_t)timeout;

    ac_network_identifier(args->values[0], "Host", host, AC_NETWORK_HOST_LENGTH, 0, span);
    (void)snprintf(service, sizeof(service), "%d", port);
    if (!ac_network_socket_system_start())
        ac_fail(span, "Could not initialize socket support.");
    hints.ai_family = AF_UNSPEC;
    hints.ai_socktype = SOCK_STREAM;
    hints.ai_flags = AI_NUMERICSERV;
    lookup = getaddrinfo(host, service, &hints, &list);
    socket_fd = lookup == 0 ? ac_network_connect(list, deadline) : AC_NETWORK_BAD_SOCKET;
    if (list != NULL)
        freeaddrinfo(list);

    if (socket_fd == AC_NETWORK_BAD_SOCKET) {
        response.error = ac_network_remaining(deadline) == 0 ? "Operation timed out." : "Could not connect to the host.";
    } else {
        ready = ac_network_send(socket_fd, body.bytes, body.length, deadline);
        if (ready == 1 && shutdown(socket_fd, AC_NETWORK_SHUTDOWN_SEND) != 0)
            ready = -1;
        if (ready != 1) {
            response.error = ac_network_socket_error(ready);
        } else {
            for (;;) {
                char bytes[8192];
                int length = ac_network_receive(socket_fd, bytes, sizeof(bytes), deadline);
                if (length < 0)
                    response.error = ac_network_socket_error(length == -2 ? 0 : -1);
                if (length <= 0 || !ac_network_append(&response, bytes, (size_t)length))
                    break;
            }
        }
    }

    ac_network_close(socket_fd);
    ac_network_socket_system_stop();
    return ac_network_finish_text(&response, "net.exchange", span);
}

#ifdef ARCTICC_ENABLE_HTTP
static unsigned char ac_network_ascii_lower(unsigned char value)
{
    return value >= 'A' && value <= 'Z' ? (unsigned char)(value + 'a' - 'A') : value;
}

static int ac_network_equals_ignore_case(const char *left, const char *right, size_t count)
{
    size_t index;
    for (index = 0; index < count; index++) {
        unsigned char a = ac_network_ascii_lower((unsigned char)left[index]);
        unsigned char b = ac_network_ascii_lower((unsigned char)right[index]);
        if (a == 0 || a != b)
            return 0;
    }
    return 1;
}

static void ac_network_url(AcValue value, char *url, AcSpan span)
{
    const char *authority;
    size_t length;
    ac_network_identifier(value, "URL", url, AC_NETWORK_URL_LENGTH, 0, span);
    if (ac_network_equals_ignore_case(url, "http://", 7))
        authority = url + 7;
    else if (ac_network_equals_ignore_case(url, "https://", 8))
        authority = url + 8;
    else
        authority = "";
    length = strcspn(authority, "/?");
    if (length == 0 || strchr(url, '#') != NULL || strchr(url, '\\') != NULL ||
        memchr(authority, '@', length) != NULL)
        ac_fail(span, "URL must be an absolute HTTP or HTTPS URL without user info or fragments.");
}

static AcValue ac_network_http_response(int status, AcNetworkBuffer *body, const char *operation, AcSpan span)
{
    AcValue result[2];
    result[0] = ac_num(status);
    result[1] = ac_network_finish_text(body, operation, span);
    return ac_array(result, 2, span);
}

#ifdef _WIN32
static int ac_network_winhttp_limit(HINTERNET handle, uint64_t deadline)
{
    int remaining = ac_network_remaining(deadline);
    return remaining != 0 && WinHttpSetTimeouts(handle, remaining, remaining, remaining, remaining);
}

static void ac_network_ascii_wide(const char *source, wchar_t *target)
{
    while (*source != '\0')
        *target++ = (unsigned char)*source++;
    *target = L'\0';
}

static AcValue ac_network_http_client(const char *operation, const char *url, const char *content_type,
    AcText upload, int timeout, AcSpan span)
{
    wchar_t wide_url[AC_NETWORK_URL_LENGTH + 1];
    wchar_t host[AC_NETWORK_URL_LENGTH + 1];
    wchar_t target[AC_NETWORK_URL_LENGTH + 2];
    URL_COMPONENTS parts = {0};
    HINTERNET session = NULL;
    HINTERNET connection = NULL;
    HINTERNET request = NULL;
    AcNetworkBuffer body = {0};
    DWORD status = 0;
    DWORD size = sizeof(status);
    DWORD redirects = WINHTTP_OPTION_REDIRECT_POLICY_NEVER;
    DWORD disabled = WINHTTP_DISABLE_COOKIES | WINHTTP_DISABLE_AUTHENTICATION;
    DWORD max_headers = 65536;
    DWORD protocols = WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_2 | WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_3;
    DWORD error = ERROR_SUCCESS;
    size_t target_length;
    uint64_t deadline = ac_network_now() + (uint64_t)timeout;

    ac_network_ascii_wide(url, wide_url);
    parts.dwStructSize = sizeof(parts);
    parts.dwHostNameLength = (DWORD)-1;
    parts.dwUrlPathLength = (DWORD)-1;
    parts.dwExtraInfoLength = (DWORD)-1;
    if (!WinHttpCrackUrl(wide_url, 0, ICU_REJECT_USERPWD, &parts) || parts.dwHostNameLength == 0 || parts.nPort == 0)
        ac_fail(span, "URL must be a valid absolute HTTP or HTTPS URL.");
    wmemcpy(host, parts.lpszHostName, parts.dwHostNameLength);
    host[parts.dwHostNameLength] = L'\0';
    if (parts.dwUrlPathLength == 0) {
        target[0] = L'/';
        target_length = 1;
    } else {
        wmemcpy(target, parts.lpszUrlPath, parts.dwUrlPathLength);
        target_length = parts.dwUrlPathLength;
    }
    if (parts.dwExtraInfoLength > 0) {
        wmemcpy(target + target_length, parts.lpszExtraInfo, parts.dwExtraInfoLength);
        target_length += parts.dwExtraInfoLength;
    }
    target[target_length] = L'\0';

    session = WinHttpOpen(L"ArcticC", WINHTTP_ACCESS_TYPE_NO_PROXY, WINHTTP_NO_PROXY_NAME,
        WINHTTP_NO_PROXY_BYPASS, 0);
    if (session == NULL)
        goto failed;
    if (!WinHttpSetOption(session, WINHTTP_OPTION_SECURE_PROTOCOLS, &protocols, sizeof(protocols))) {
        protocols = WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_2;
        if (!WinHttpSetOption(session, WINHTTP_OPTION_SECURE_PROTOCOLS, &protocols, sizeof(protocols)))
            goto failed;
    }
    if (!ac_network_winhttp_limit(session, deadline))
        goto failed;
    connection = WinHttpConnect(session, host, parts.nPort, 0);
    if (connection == NULL)
        goto failed;
    request = WinHttpOpenRequest(connection, content_type == NULL ? L"GET" : L"POST", target,
        NULL, WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES,
        parts.nScheme == INTERNET_SCHEME_HTTPS ? WINHTTP_FLAG_SECURE : 0);
    if (request == NULL ||
        !WinHttpSetOption(request, WINHTTP_OPTION_REDIRECT_POLICY, &redirects, sizeof(redirects)) ||
        !WinHttpSetOption(request, WINHTTP_OPTION_DISABLE_FEATURE, &disabled, sizeof(disabled)) ||
        !WinHttpSetOption(request, WINHTTP_OPTION_MAX_RESPONSE_HEADER_SIZE, &max_headers, sizeof(max_headers)))
        goto failed;
    if (content_type != NULL) {
        wchar_t header[AC_NETWORK_CONTENT_TYPE_LENGTH + 16] = L"Content-Type: ";
        ac_network_ascii_wide(content_type, header + 14);
        if (!WinHttpAddRequestHeaders(request, header, (DWORD)-1L, WINHTTP_ADDREQ_FLAG_ADD))
            goto failed;
    }
    if (!ac_network_winhttp_limit(request, deadline) ||
        !WinHttpSendRequest(request, WINHTTP_NO_ADDITIONAL_HEADERS, 0, (void *)upload.bytes,
            (DWORD)upload.length, (DWORD)upload.length, 0) ||
        !ac_network_winhttp_limit(request, deadline) ||
        !WinHttpReceiveResponse(request, NULL) ||
        !WinHttpQueryHeaders(request, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
            WINHTTP_HEADER_NAME_BY_INDEX, &status, &size, WINHTTP_NO_HEADER_INDEX))
        goto failed;
    for (;;) {
        char bytes[8192];
        DWORD length;
        if (!ac_network_winhttp_limit(request, deadline) ||
            !WinHttpReadData(request, bytes, sizeof(bytes), &length))
            goto failed;
        if (length == 0 || !ac_network_append(&body, bytes, length))
            break;
    }
    goto cleanup;

failed:
    error = GetLastError();
    body.error = ac_network_remaining(deadline) == 0 ? "HTTP request timed out." : "HTTP request failed.";
cleanup:
    if (request != NULL)
        WinHttpCloseHandle(request);
    if (connection != NULL)
        WinHttpCloseHandle(connection);
    if (session != NULL)
        WinHttpCloseHandle(session);
    if (error != ERROR_SUCCESS && body.error != NULL) {
        free(body.bytes);
        ac_fail(span, "'%s' failed: %s Windows error %lu.", operation, body.error, (unsigned long)error);
    }
    return ac_network_http_response((int)status, &body, operation, span);
}
#else
static size_t ac_network_curl_write(char *bytes, size_t size, size_t count, void *target)
{
    AcNetworkBuffer *buffer = (AcNetworkBuffer *)target;
    if (size != 0 && count > SIZE_MAX / size) {
        buffer->error = "Response body exceeds 4 MiB.";
        return 0;
    }
    return ac_network_append(buffer, bytes, size * count) ? size * count : 0;
}

static AcValue ac_network_http_client(const char *operation, const char *url, const char *content_type,
    AcText upload, int timeout, AcSpan span)
{
    CURL *request;
    CURLcode outcome;
    struct curl_slist *headers = NULL;
    AcNetworkBuffer body = {0};
    long status = 0;
    char content_type_header[AC_NETWORK_CONTENT_TYPE_LENGTH + 16];

    outcome = CURLE_OK;
    request = curl_easy_init();
    if (request == NULL) {
        ac_fail(span, "Could not initialize HTTP request.");
    }
    if (content_type != NULL) {
        (void)snprintf(content_type_header, sizeof(content_type_header), "Content-Type: %s", content_type);
        headers = curl_slist_append(NULL, content_type_header);
        if (headers == NULL)
            outcome = CURLE_OUT_OF_MEMORY;
    }
#define AC_NETWORK_CURL_SET(option, value) \
    do { if (outcome == CURLE_OK) outcome = curl_easy_setopt(request, option, value); } while (0)
    AC_NETWORK_CURL_SET(CURLOPT_URL, url);
#if LIBCURL_VERSION_NUM >= 0x075500
    AC_NETWORK_CURL_SET(CURLOPT_PROTOCOLS_STR, "http,https");
#else
    AC_NETWORK_CURL_SET(CURLOPT_PROTOCOLS, (long)(CURLPROTO_HTTP | CURLPROTO_HTTPS));
#endif
    AC_NETWORK_CURL_SET(CURLOPT_FOLLOWLOCATION, 0L);
    AC_NETWORK_CURL_SET(CURLOPT_PROXY, "");
    AC_NETWORK_CURL_SET(CURLOPT_TIMEOUT_MS, (long)timeout);
    AC_NETWORK_CURL_SET(CURLOPT_NOSIGNAL, 1L);
    AC_NETWORK_CURL_SET(CURLOPT_SSLVERSION, (long)CURL_SSLVERSION_TLSv1_2);
    AC_NETWORK_CURL_SET(CURLOPT_SSL_VERIFYPEER, 1L);
    AC_NETWORK_CURL_SET(CURLOPT_SSL_VERIFYHOST, 2L);
    AC_NETWORK_CURL_SET(CURLOPT_USERAGENT, "ArcticC");
    AC_NETWORK_CURL_SET(CURLOPT_WRITEFUNCTION, ac_network_curl_write);
    AC_NETWORK_CURL_SET(CURLOPT_WRITEDATA, &body);
    if (content_type != NULL) {
        AC_NETWORK_CURL_SET(CURLOPT_HTTPHEADER, headers);
        AC_NETWORK_CURL_SET(CURLOPT_POST, 1L);
        AC_NETWORK_CURL_SET(CURLOPT_POSTFIELDS, upload.bytes == NULL ? "" : upload.bytes);
        AC_NETWORK_CURL_SET(CURLOPT_POSTFIELDSIZE_LARGE, (curl_off_t)upload.length);
    }
#undef AC_NETWORK_CURL_SET
    if (outcome == CURLE_OK)
        outcome = curl_easy_perform(request);
    if (outcome == CURLE_OK)
        outcome = curl_easy_getinfo(request, CURLINFO_RESPONSE_CODE, &status);
    curl_slist_free_all(headers);
    curl_easy_cleanup(request);
    if (outcome != CURLE_OK && body.error == NULL)
        body.error = curl_easy_strerror(outcome);
    return ac_network_http_response((int)status, &body, operation, span);
}
#endif

static AcNetworkSocket ac_network_open_listener(int port, int backlog)
{
    struct sockaddr_in local = {0};
    AcNetworkSocket listener = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    int enabled = 1;
    if (listener == AC_NETWORK_BAD_SOCKET)
        return AC_NETWORK_BAD_SOCKET;
#ifdef _WIN32
    (void)setsockopt(listener, SOL_SOCKET, SO_EXCLUSIVEADDRUSE, (const char *)&enabled, sizeof(enabled));
#else
    (void)setsockopt(listener, SOL_SOCKET, SO_REUSEADDR, &enabled, sizeof(enabled));
#endif
    local.sin_family = AF_INET;
    local.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    local.sin_port = htons((unsigned short)port);
    if (!ac_network_nonblocking(listener) ||
        bind(listener, (const struct sockaddr *)&local, sizeof(local)) != 0 || listen(listener, backlog) != 0) {
        ac_network_close(listener);
        return AC_NETWORK_BAD_SOCKET;
    }
    return listener;
}

static AcNetworkSocket ac_network_accept(AcNetworkSocket listener, uint64_t deadline)
{
    for (;;) {
        AcNetworkSocket client;
        if (ac_network_wait(listener, 0, deadline) != 1)
            return AC_NETWORK_BAD_SOCKET;
        client = accept(listener, NULL, NULL);
        if (client != AC_NETWORK_BAD_SOCKET) {
            if (ac_network_nonblocking(client))
                return client;
            ac_network_close(client);
            return AC_NETWORK_BAD_SOCKET;
        }
        if (!ac_network_pending() && !ac_network_interrupted())
            return AC_NETWORK_BAD_SOCKET;
    }
}

static const char *ac_network_read_header(AcNetworkSocket peer, char *request, uint64_t deadline)
{
    size_t length = 0;
    while (length < AC_NETWORK_HEADER_LIMIT) {
        size_t start = length > 3 ? length - 3 : 0;
        int received = ac_network_receive(peer, request + length, (int)(AC_NETWORK_HEADER_LIMIT - length), deadline);
        char *end;
        if (received < 0)
            return ac_network_socket_error(received == -2 ? 0 : -1);
        if (received == 0)
            break;
        length += (size_t)received;
        request[length] = '\0';
        end = strstr(request + start, "\r\n\r\n");
        if (end != NULL) {
            if (memchr(request, '\0', (size_t)(end - request)) != NULL)
                return "Invalid NUL in HTTP request header.";
            *end = '\0';
            return NULL;
        }
    }
    return "Incomplete HTTP request or request headers exceed 16 KiB.";
}

static const char *ac_network_parse_request(char *request, const char **target)
{
    char *headers = strstr(request, "\r\n");
    char *space;
    char *version;
    char *character;
    if (headers != NULL) {
        *headers = '\0';
        headers += 2;
    }
    space = strchr(request, ' ');
    if (space == NULL)
        return "Invalid HTTP request line.";
    *space = '\0';
    *target = space + 1;
    version = strchr(space + 1, ' ');
    if (version == NULL)
        return "Invalid HTTP request line.";
    *version++ = '\0';
    if ((strcmp(request, "GET") != 0 && strcmp(request, "HEAD") != 0) || **target != '/' ||
        (strcmp(version, "HTTP/1.0") != 0 && strcmp(version, "HTTP/1.1") != 0))
        return "Expected an HTTP/1.x GET or HEAD request with an origin-form target.";
    for (character = space + 1; *character != '\0'; character++) {
        if ((unsigned char)*character < '!' || (unsigned char)*character > '~')
            return "Invalid HTTP request target.";
    }
    while (headers != NULL && *headers != '\0') {
        char *next = strstr(headers, "\r\n");
        char *separator;
        char *name_end;
        char *value;
        char *value_end;
        size_t name_length;
        if (next != NULL) {
            *next = '\0';
            next += 2;
        }
        separator = strchr(headers, ':');
        if (separator == NULL || separator == headers || *headers == ' ' || *headers == '\t')
            return "Invalid HTTP request header.";
        name_end = separator;
        while (name_end > headers && (name_end[-1] == ' ' || name_end[-1] == '\t'))
            name_end--;
        name_length = (size_t)(name_end - headers);
        value = separator + 1;
        while (*value == ' ' || *value == '\t')
            value++;
        value_end = value + strlen(value);
        while (value_end > value && (value_end[-1] == ' ' || value_end[-1] == '\t'))
            value_end--;
        if ((name_length == 17 && ac_network_equals_ignore_case(headers, "Transfer-Encoding", name_length)) ||
            (name_length == 14 && ac_network_equals_ignore_case(headers, "Content-Length", name_length) &&
             !(value_end - value == 1 && *value == '0')))
            return "This HTTP listener accepts requests without a body.";
        headers = next;
    }
    return NULL;
}

static AcValue ac_network_serve_once(const AcArray *args, AcSpan span)
{
    char content_type[AC_NETWORK_CONTENT_TYPE_LENGTH + 1];
    char request[AC_NETWORK_HEADER_LIMIT + 1];
    AcNetworkSocket listener;
    AcNetworkSocket peer = AC_NETWORK_BAD_SOCKET;
    const char *target = "";
    const char *error = NULL;
    AcValue result[2];
    int port = ac_network_integer(args->values[0], "Port", 65535, span);
    AcText body = ac_network_body(args->values[2], span);
    int timeout = ac_network_timeout(args->values[3], span);
    uint64_t deadline = ac_network_now() + (uint64_t)timeout;
    ac_network_identifier(args->values[1], "Content type", content_type, AC_NETWORK_CONTENT_TYPE_LENGTH, 1, span);
    if (!ac_network_socket_system_start())
        ac_fail(span, "Could not initialize socket support.");
    listener = ac_network_open_listener(port, 1);
    if (listener == AC_NETWORK_BAD_SOCKET) {
        error = "Could not bind the listening port on 127.0.0.1.";
    } else {
        peer = ac_network_accept(listener, deadline);
        if (peer == AC_NETWORK_BAD_SOCKET)
            error = ac_network_remaining(deadline) == 0 ? "Operation timed out." : "Could not accept connection.";
    }
    ac_network_close(listener);
    if (error == NULL)
        error = ac_network_read_header(peer, request, deadline);
    if (error == NULL)
        error = ac_network_parse_request(request, &target);
    if (error == NULL) {
        char header[AC_NETWORK_CONTENT_TYPE_LENGTH + 90];
        int room = snprintf(header, sizeof(header), "HTTP/1.1 200 OK\r\nContent-Type: %s\r\n"
            "Content-Length: %zu\r\nConnection: close\r\n\r\n", content_type, body.length);
        int sent = room >= 0 && room < (int)sizeof(header)
            ? ac_network_send(peer, header, (size_t)room, deadline) : -1;
        if (sent == 1 && strcmp(request, "GET") == 0)
            sent = ac_network_send(peer, body.bytes, body.length, deadline);
        if (sent != 1)
            error = ac_network_socket_error(sent);
    }
    ac_network_close(peer);
    ac_network_socket_system_stop();
    if (error != NULL)
        ac_fail(span, "'http.serveOnce' failed: %s", error);
    result[0] = ac_network_copy(request, strlen(request), span);
    result[1] = ac_network_copy(target, strlen(target), span);
    return ac_array(result, 2, span);
}
#endif

#ifdef ARCTICC_HOSTED_WEB
static AcValue ac_hosted_web_serve(const AcArray *args, AcSpan span);
#endif

static AcValue ac_standard_network(const char *operation, AcArray *args, AcSpan span)
{
    if (strcmp(operation, "net.resolve") == 0) {
        ac_network_validate_arity(operation, args, 1, span);
        return ac_network_resolve(args, span);
    }
    if (strcmp(operation, "net.exchange") == 0) {
        ac_network_validate_arity(operation, args, 4, span);
        return ac_network_exchange(args, span);
    }
#ifdef ARCTICC_ENABLE_HTTP
    if (strcmp(operation, "http.valueType") == 0) {
        ac_network_validate_arity(operation, args, 1, span);
        const char *name = "other";
        switch (args->values[0].kind) {
        case AC_VALUE_NULL: name = "null"; break;
        case AC_VALUE_NUMBER: name = "number"; break;
        case AC_VALUE_BOOL: name = "boolean"; break;
        case AC_VALUE_TEXT: if (!args->values[0].as.text.is_char) name = "string"; break;
        case AC_VALUE_LIST:
        case AC_VALUE_ARRAY: name = "array"; break;
        case AC_VALUE_DICT: name = "object"; break;
        default: break;
        }
        return ac_text(name, strlen(name), 0);
    }
    if (strcmp(operation, "http.serve") == 0)
#ifdef ARCTICC_HOSTED
        return ac_hosted_web_serve(args, span);
#else
        ac_fail(span, "Use the bundled hosted compiler or 'arcticc run' for routed web servers.");
#endif
    if (strcmp(operation, "http.get") == 0 || strcmp(operation, "http.post") == 0) {
        char url[AC_NETWORK_URL_LENGTH + 1];
        char content_type[AC_NETWORK_CONTENT_TYPE_LENGTH + 1];
        AcText upload = {0};
        int is_post = strcmp(operation, "http.post") == 0;
        int timeout;
        ac_network_validate_arity(operation, args, is_post ? 4 : 2, span);
        ac_network_url(args->values[0], url, span);
        timeout = ac_network_timeout(args->values[is_post ? 3 : 1], span);
        if (is_post) {
            ac_network_identifier(args->values[1], "Content type", content_type,
                AC_NETWORK_CONTENT_TYPE_LENGTH, 1, span);
            upload = ac_network_body(args->values[2], span);
        }
        return ac_network_http_client(operation, url, is_post ? content_type : NULL, upload, timeout, span);
    }
    if (strcmp(operation, "http.serveOnce") == 0) {
        ac_network_validate_arity(operation, args, 4, span);
        return ac_network_serve_once(args, span);
    }
#endif
    ac_fail(span, "Unknown or unavailable network operation '%s'.", operation);
}
