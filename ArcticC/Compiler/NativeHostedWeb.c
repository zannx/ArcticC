/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

/* Local std:web service for packaged programs. Buffer a bounded number of
 * requests, then run one handler at a time on the program's own thread. */
#ifdef ARCTICC_HOSTED_WEB
#include <setjmp.h>

#define AC_WEB_CLIENTS 8
#define AC_WEB_TIMEOUT 15000
#define AC_WEB_TARGET 2048
#define AC_WEB_BODY 16384

typedef struct {
    AcCallable handler;
    int post;
    size_t count;
    char **parts;
} AcWebRoute;

typedef struct {
    AcNetworkSocket socket;
    uint64_t deadline;
    size_t used, body, length;
    char *target, *type;
    int head;
    char bytes[AC_NETWORK_HEADER_LIMIT + AC_WEB_BODY + 1];
} AcWebPeer;

static int ac_web_alnum(char c)
{
    return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || ac_data_digit(c);
}

static int ac_web_string(AcValue value)
{
    return value.kind == AC_VALUE_TEXT && !value.as.text.is_char;
}

static AcValue ac_web_copy(const char *text, AcSpan span)
{
    return ac_copy_input_text(text, strlen(text), span);
}

/* Split in place, preserving empty segments and the final slash. */
static char *ac_web_take(char **cursor, char separator)
{
    char *text = *cursor;
    *cursor = strchr(text, separator);
    if (*cursor)
        *(*cursor)++ = '\0';
    return text;
}

/* Snapshot patterns at startup. The caller can later modify the list or
 * its entries, and any strings it held could be reclaimed by the GC. */
static AcWebRoute *ac_web_routes(AcValue value, size_t *count, AcSpan span)
{
    if (!ac_entry_scope || (value.kind != AC_VALUE_ARRAY && value.kind != AC_VALUE_LIST))
        ac_fail(span, "Expected a list of routes in the main program.");
    const AcValue *items = ac_data_sequence(value, count, span);
    if (!*count)
        ac_fail(span, "Register at least one route before starting the server.");
    AcWebRoute *routes = calloc(*count, sizeof(*routes));
    if (!routes)
        ac_fail(span, "Out of memory registering routes.");
    AcValue shapes = ac_dict_new(span);
    for (size_t i = 0; i < *count; i++) {
        AcWebRoute *route = &routes[i];
        if (items[i].kind != AC_VALUE_ARRAY || items[i].as.array->count != 3)
            ac_fail(span, "Expected web.route with a method, path and handler name.");
        const AcValue *fields = items[i].as.array->values;
        for (size_t j = 0; j < 3; j++)
            if (!ac_web_string(fields[j]) || memchr(fields[j].as.text.bytes, 0, fields[j].as.text.length))
                ac_fail(span, "Expected three strings in web.route.");
        AcText path = fields[1].as.text;
        route->post = ac_data_equals_literal(fields[0].as.text, "POST");
        if ((!route->post && !ac_data_equals_literal(fields[0].as.text, "GET")) ||
            !path.length || path.length > AC_WEB_TARGET || path.bytes[0] != '/' ||
            memchr(path.bytes, '?', path.length) || memchr(path.bytes, '#', path.length))
            ac_fail(span, "Expected web.route with GET or POST, a path and a handler name.");

        const char *name = ac_copy_input_text(fields[2].as.text.bytes, fields[2].as.text.length, span).as.text.bytes;
        AcFunction *function = ac_find_local_function(ac_entry_scope, name);
        if (!function || function->parameter_count != 1)
            ac_fail(span, "Expected a top-level function '%s' with one request argument.", name);
        route->handler = (AcCallable){ AC_CALL_USER, function, NULL, function->name, 1, NULL };

        size_t segments = 0;
        for (size_t j = 0; j < path.length; j++)
            segments += path.bytes[j] == '/';
        route->parts = calloc(segments, sizeof(*route->parts));
        char *cursor = malloc(path.length);
        if (!route->parts || !cursor)
            ac_fail(span, "Out of memory registering routes.");
        memcpy(cursor, path.bytes + 1, path.length - 1);
        cursor[path.length - 1] = '\0';
        const char *method = route->post ? "POST" : "GET";
        char shape[AC_WEB_TARGET + 5];
        size_t length = strlen(method);
        memcpy(shape, method, length);
        while (cursor) {
            char *part = ac_web_take(&cursor, '/');
            route->parts[route->count] = part;
            if (*part == ':') {
                int valid = part[1] != '\0';
                for (const char *c = part + 1; valid && *c; c++)
                    valid = ac_web_alnum(*c) || *c == '_';
                for (size_t j = 0; valid && j < route->count; j++)
                    valid = strcmp(route->parts[j], part) != 0;
                if (!valid)
                    ac_fail(span, "Invalid or repeated parameter '%s'.", part);
                part = ":";
            }
            size_t size = strlen(part);
            shape[length++] = '/';
            memcpy(shape + length, part, size);
            length += size;
            route->count++;
        }
        AcValue key = ac_copy_input_text(shape, length, span);
        if (ac_dict_has(shapes, key, span).as.boolean)
            ac_fail(span, "Duplicate %s route '%.*s'.", method, (int)path.length, path.bytes);
        ac_dict_set(shapes.as.dict, key, ac_bool(1), span);
    }
    return routes;
}

static const char *ac_web_reason(int status)
{
    switch (status) {
    case 200: return "OK";
    case 201: return "Created";
    case 400: return "Bad Request";
    case 403: return "Forbidden";
    case 404: return "Not Found";
    case 405: return "Method Not Allowed";
    case 409: return "Conflict";
    case 411: return "Length Required";
    case 413: return "Content Too Large";
    case 415: return "Unsupported Media Type";
    case 417: return "Expectation Failed";
    case 431: return "Request Header Fields Too Large";
    default: return "Internal Server Error";
    }
}

static void ac_web_send(AcWebPeer *peer, int status, const char *media, const char *bytes,
    size_t length, const char *allow)
{
    char header[640];
    int size = snprintf(header, sizeof(header),
        "HTTP/1.1 %d %s\r\nContent-Type: %s; charset=utf-8\r\nContent-Length: %zu\r\n"
        "%sConnection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n"
        "Referrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'none'; "
        "style-src 'unsafe-inline'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'; "
        "img-src data:%s\r\n\r\n", status, ac_web_reason(status), media, length, allow,
        strcmp(media, "text/html") == 0 ? "; script-src 'self'; connect-src 'self'" : "");
    if (size > 0 && size < (int)sizeof(header) &&
        ac_network_send(peer->socket, header, (size_t)size, peer->deadline) == 1 && !peer->head)
        (void)ac_network_send(peer->socket, bytes, length, peer->deadline);
}

static void ac_web_error(AcWebPeer *peer, int status, const char *message)
{
    /* Only runtime literals reach this helper. Never reflect request bytes. */
    char body[96];
    int length = snprintf(body, sizeof(body), "{\"error\":\"%s\"}", message);
    if (length > 0 && length < (int)sizeof(body))
        ac_web_send(peer, status, "application/json", body, (size_t)length, "");
}

static int ac_web_token(const char *text)
{
    if (!*text)
        return 0;
    for (; *text; text++)
        if (!ac_web_alnum(*text) && !strchr("!#$%&'*+-.^_`|~", *text))
            return 0;
    return 1;
}

static int ac_web_equal(const char *a, const char *b)
{
    return strlen(a) == strlen(b) && ac_network_equals_ignore_case(a, b, strlen(b));
}

static char *ac_web_trim(char *value)
{
    value += strspn(value, " \t");
    size_t length = strlen(value);
    while (length && (value[length - 1] == ' ' || value[length - 1] == '\t'))
        value[--length] = '\0';
    return value;
}

static int ac_web_headers(AcWebPeer *peer, int port)
{
    char *line = strstr(peer->bytes, "\r\n");
    if (!line)
        return 400;
    *line = '\0';
    line += 2;
    char *cursor = peer->bytes;
    char *method = ac_web_take(&cursor, ' ');
    peer->head = strcmp(method, "HEAD") == 0;
    if (!cursor || !ac_web_token(method))
        return 400;
    peer->target = ac_web_take(&cursor, ' ');
    if (!cursor || (strcmp(cursor, "HTTP/1.0") && strcmp(cursor, "HTTP/1.1")) ||
        *peer->target != '/' || strlen(peer->target) > AC_WEB_TARGET)
        return 400;
    for (const char *p = peer->target; *p; p++)
        if ((unsigned char)*p < '!' || (unsigned char)*p > '~')
            return 400;

    const char *host = NULL, *origin = NULL;
    int has_length = 0;
    while (line) {
        char *name = line;
        line = strstr(line, "\r\n");
        if (line) {
            *line = '\0';
            line += 2;
        }
        char *value = strchr(name, ':');
        if (!value)
            return 400;
        *value++ = '\0';
        if (!ac_web_token(name))
            return 400;
        value = ac_web_trim(value);
        for (const char *p = value; *p; p++)
            if (((unsigned char)*p < ' ' && *p != '\t') || *p == 127)
                return 400;
        if (ac_web_equal(name, "Host")) {
            if (host)
                return 400;
            host = value;
        } else if (ac_web_equal(name, "Origin")) {
            if (origin)
                return 400;
            origin = value;
        } else if (ac_web_equal(name, "Content-Type")) {
            if (peer->type)
                return 400;
            peer->type = ac_web_trim(ac_web_take(&value, ';'));
        } else if (ac_web_equal(name, "Content-Length")) {
            if (has_length || !*value)
                return 400;
            has_length = 1;
            for (; *value; value++) {
                if (!ac_data_digit(*value))
                    return 400;
                peer->length = peer->length * 10 + (size_t)(*value - '0');
                if (peer->length > AC_WEB_BODY)
                    return 413;
            }
        } else if (ac_web_equal(name, "Transfer-Encoding")) {
            return 400;
        } else if (ac_web_equal(name, "Expect")) {
            return 417;
        }
    }

    char ip[24], local[24];
    snprintf(ip, sizeof(ip), "127.0.0.1:%d", port);
    snprintf(local, sizeof(local), "localhost:%d", port);
    if (!host || (!ac_web_equal(host, ip) && !ac_web_equal(host, local) &&
        !(port == 80 && (ac_web_equal(host, "127.0.0.1") || ac_web_equal(host, "localhost")))))
        return 400;
    if (strcmp(method, "POST") == 0) {
        if (!has_length)
            return 411;
    } else if (peer->length) {
        return 400;
    }
    if (origin && (!ac_network_equals_ignore_case(origin, "http://", 7) || !ac_web_equal(origin + 7, host)))
        return 403;
    return 0;
}

static int ac_web_decode(char *text, int query, AcSpan span)
{
    char *out = text;
    for (char *p = text; *p; p++) {
        char c = *p;
        if (c == '%') {
            int hi = ac_data_hex(p[1]);
            if (hi < 0 || ac_data_hex(p[2]) < 0)
                return 0;
            c = (char)(hi * 16 + ac_data_hex(p[2]));
            p += 2;
        } else if (query && c == '+') {
            c = ' ';
        }
        if (!query && (c == '/' || c == '\\'))
            return 0;
        *out++ = c;
    }
    *out = '\0';
    AcDataInput input = { text, out, span, NULL };
    while (input.at < input.end) {
        uint32_t c = ac_data_read_utf8(&input);
        if (input.error || c < 32 || (c >= 127 && c <= 159))
            return 0;
    }
    return 1;
}

static int ac_web_query(char *cursor, AcValue query, AcSpan span)
{
    if (!cursor || !*cursor)
        return 1;
    while (cursor) {
        char *value = ac_web_take(&cursor, '&');
        char *name = ac_web_take(&value, '=');
        if (!*name || !ac_web_decode(name, 1, span) || (value && !ac_web_decode(value, 1, span)))
            return 0;
        AcValue key = ac_web_copy(name, span);
        if (ac_dict_has(query, key, span).as.boolean)
            return 0;
        ac_dict_set(query.as.dict, key, ac_web_copy(value ? value : "", span), span);
    }
    return 1;
}

/* The exception boundary is active only during ac_invoke and response
 * validation. Unwind live C frames before longjmp invalidates their locals.
 * Module scopes (no parent) and the enclosing entry program remain roots. */
static AC_TLS jmp_buf ac_web_recovery;
static AC_TLS AcRootFrame *ac_web_outer;

static _Noreturn void ac_web_abort(void)
{
    ac_web_deadline = 0;
    if (ac_web_printing) {
        ac_web_printing = 0;
        atomic_flag_clear_explicit(&ac_printing, memory_order_release);
    }
    ac_data_release_scratch();
    while (ac_gc_roots != ac_web_outer) {
        AcRootFrame *frame = ac_gc_roots;
        ac_gc_roots = frame->previous;
        free(frame->calls);
        free(frame->slots);
        if (frame->scope->parent)
            ac_scope_dispose(frame->scope);
    }
    longjmp(ac_web_recovery, 1);
}

static int ac_web_status(AcValue value)
{
    if (value.kind != AC_VALUE_NUMBER)
        return 0;
    long double n = ac_number_value(&value);
    return n == 200 || n == 201 || n == 400 || n == 403 || n == 404 || n == 409 || n == 500 ? (int)n : 0;
}

static const char *ac_web_media(AcValue value)
{
    static const char *const types[] = { "application/json", "text/html", "text/javascript", "text/plain" };
    if (ac_web_string(value))
        for (size_t i = 0; i < sizeof(types) / sizeof(*types); i++)
            if (ac_data_equals_literal(value.as.text, types[i]))
                return types[i];
    return NULL;
}

static void ac_web_call(AcWebPeer *peer, const AcWebRoute *route, AcValue request)
{
    ac_web_outer = ac_gc_roots;
    if (setjmp(ac_web_recovery)) {
        ac_web_error(peer, 500, "Handler failed");
        return;
    }
    ac_web_deadline = peer->deadline;
    AcSpan span = route->handler.function->span;
    AcValue response = ac_invoke(route->handler, &request, 0, span);
    if (response.kind != AC_VALUE_ARRAY || response.as.array->count != 3)
        ac_fail(span, "Invalid response from '%s'.", route->handler.name);
    const AcValue *fields = response.as.array->values;
    int status = ac_web_status(fields[0]);
    const char *media = ac_web_media(fields[1]);
    if (!status || !media || !ac_web_string(fields[2]))
        ac_fail(span, "Invalid response from '%s'.", route->handler.name);
    AcText content = ac_network_body(fields[2], span);
    ac_web_deadline = 0;
    ac_web_send(peer, status, media, content.bytes, content.length, "");
}

static void ac_web_dispatch(AcWebPeer *peer, const AcWebRoute *routes, size_t count, AcSpan span)
{
    char *parts[AC_WEB_TARGET];
    size_t segments = 0;
    char *cursor = peer->target;
    if (strchr(cursor, '#')) {
        ac_web_error(peer, 400, "Invalid path or query");
        return;
    }
    char *path = ac_web_take(&cursor, '?');
    AcValue raw = ac_web_copy(path, span);
    AcValue query = ac_dict_new(span);
    if (!ac_web_query(cursor, query, span)) {
        ac_web_error(peer, 400, "Invalid path or query");
        return;
    }
    cursor = path + 1;
    while (cursor) {
        char *part = ac_web_take(&cursor, '/');
        if (!ac_web_decode(part, 0, span)) {
            ac_web_error(peer, 400, "Invalid path or query");
            return;
        }
        parts[segments++] = part;
    }
    int get = peer->head || strcmp(peer->bytes, "GET") == 0;
    int post = strcmp(peer->bytes, "POST") == 0;
    int allow_get = 0, allow_post = 0;
    for (size_t i = 0; i < count; i++) {
        const AcWebRoute *route = &routes[i];
        if (route->count != segments)
            continue;
        size_t j = 0;
        for (; j < segments; j++) {
            const char *pattern = route->parts[j];
            if (*pattern == ':' ? !*parts[j] : strcmp(pattern, parts[j]) != 0)
                break;
        }
        if (j != segments)
            continue;
        allow_get |= !route->post;
        allow_post |= route->post;
        if (!(route->post ? post : get))
            continue;

        AcValue body = ac_null();
        if (post) {
            if (!peer->type || !ac_web_equal(peer->type, "application/json")) {
                ac_web_error(peer, 415, "Expected application/json");
                return;
            }
            const char *start = peer->bytes + peer->body;
            AcDataInput input = { start, start + peer->length, span, NULL };
            body = ac_data_read_json(&input);
            if (input.error) {
                ac_web_error(peer, 400, "Invalid JSON");
                return;
            }
        }
        AcValue params = ac_dict_new(span);
        for (j = 0; j < segments; j++)
            if (*route->parts[j] == ':')
                ac_dict_set(params.as.dict, ac_web_copy(route->parts[j] + 1, span), ac_web_copy(parts[j], span), span);
        AcValue data = ac_dict_new(span);
        ac_dict_set(data.as.dict, ac_text("method", 6, 0), ac_web_copy(peer->bytes, span), span);
        ac_dict_set(data.as.dict, ac_text("path", 4, 0), raw, span);
        ac_dict_set(data.as.dict, ac_text("query", 5, 0), query, span);
        ac_dict_set(data.as.dict, ac_text("params", 6, 0), params, span);
        ac_dict_set(data.as.dict, ac_text("body", 4, 0), body, span);
        ac_web_call(peer, route, data);
        return;
    }
    if (allow_get || allow_post) {
        const char *allow = allow_get && allow_post ? "Allow: GET, HEAD, POST\r\n" :
            allow_get ? "Allow: GET, HEAD\r\n" : "Allow: POST\r\n";
        const char *message = "Method not allowed.";
        ac_web_send(peer, 405, "text/plain", message, strlen(message), allow);
    } else {
        ac_web_error(peer, 404, "Route not found");
    }
}

/* Read once per ready socket. Never block all clients behind a browser's
 * idle preconnection. Return zero for incomplete data, 200 for a complete
 * request, a positive error status, or -1 for a disconnected client. */
static int ac_web_read(AcWebPeer *peer, int port)
{
    size_t before = peer->used;
    size_t limit = peer->body ? peer->body + peer->length : AC_NETWORK_HEADER_LIMIT;
    int n = (int)recv(peer->socket, peer->bytes + before, (int)(limit - before), 0);
    if (n < 0)
        return ac_network_pending() || ac_network_interrupted() ? 0 : -1;
    if (!n)
        return before ? 400 : -1;
    peer->used += (size_t)n;
    if (!peer->body) {
        size_t pos = before > 3 ? before - 3 : 0;
        while (pos + 4 <= peer->used && memcmp(peer->bytes + pos, "\r\n\r\n", 4))
            pos++;
        if (pos + 4 > peer->used)
            return peer->used == AC_NETWORK_HEADER_LIMIT ? 431 : 0;
        if (memchr(peer->bytes, '\0', pos))
            return 400;
        peer->bytes[pos] = '\0';
        peer->body = pos + 4;
        int error = ac_web_headers(peer, port);
        if (error)
            return error;
    }
    return peer->used >= peer->body + peer->length ? 200 : 0;
}

/* A client can reset its connection between poll and accept. */
static int ac_web_accept_retry(void)
{
#ifdef _WIN32
    int error = WSAGetLastError();
    return error == WSAECONNRESET || error == WSAECONNABORTED || ac_network_pending() || ac_network_interrupted();
#else
    return errno == ECONNRESET || errno == ECONNABORTED || ac_network_pending() || ac_network_interrupted();
#endif
}

static AcValue ac_hosted_web_serve(const AcArray *args, AcSpan span)
{
    ac_network_validate_arity("http.serve", args, 2, span);
    int port = ac_network_integer(args->values[0], "Port", 65535, span);
    size_t count;
    const AcWebRoute *routes = ac_web_routes(args->values[1], &count, span);
    AcWebPeer *peers = calloc(AC_WEB_CLIENTS, sizeof(*peers));
    if (!peers || !ac_network_socket_system_start())
        ac_fail(span, "Could not initialize local HTTP server.");
    AcNetworkSocket listener = ac_network_open_listener(port, 16);
    if (listener == AC_NETWORK_BAD_SOCKET)
        ac_fail(span, "Could not bind the listening port on 127.0.0.1.");
    printf("http://127.0.0.1:%d/\n", port);
    fflush(stdout);
    /* Disable nested servers, worker management and console input here. */
    ac_entry_scope = NULL;
    for (;;) {
        struct pollfd sockets[AC_WEB_CLIENTS + 1];
        AcWebPeer *active[AC_WEB_CLIENTS], *available = NULL;
        int used = 0, timeout = -1;
        for (size_t i = 0; i < AC_WEB_CLIENTS; i++) {
            AcWebPeer *peer = &peers[i];
            if (!peer->deadline) {
                available = peer;
                continue;
            }
            int remaining = ac_network_remaining(peer->deadline);
            if (timeout < 0 || remaining < timeout)
                timeout = remaining;
            active[used] = peer;
            sockets[used++] = (struct pollfd){ peer->socket, POLLIN, 0 };
        }
        if (available)
            sockets[used] = (struct pollfd){ listener, POLLIN, 0 };
        int total = used + (available != NULL);
#ifdef _WIN32
        int ready = WSAPoll(sockets, (ULONG)total, timeout);
#else
        int ready = poll(sockets, (nfds_t)total, timeout);
#endif
        if (ready < 0) {
            if (ac_network_interrupted())
                continue;
            ac_fail(span, "Could not wait for local HTTP requests.");
        }
        if (available && sockets[used].revents) {
            AcNetworkSocket client = accept(listener, NULL, NULL);
            if (client != AC_NETWORK_BAD_SOCKET) {
                if (ac_network_nonblocking(client)) {
                    memset(available, 0, sizeof(*available));
                    available->socket = client;
                    available->deadline = ac_network_now() + AC_WEB_TIMEOUT;
                } else {
                    ac_network_close(client);
                }
            } else if (!ac_web_accept_retry()) {
                ac_fail(span, "Could not accept local HTTP connection.");
            }
        }
        for (int i = 0; i < used; i++) {
            AcWebPeer *peer = active[i];
            if (ac_network_remaining(peer->deadline)) {
                if (!sockets[i].revents)
                    continue;
                int status = ac_web_read(peer, port);
                if (status == 0)
                    continue;
                if (status == 200)
                    ac_web_dispatch(peer, routes, count, span);
                else if (status == 403)
                    ac_web_error(peer, status, "Origin must match the local server");
                else if (status > 0) {
                    const char *reason = ac_web_reason(status);
                    ac_web_send(peer, status, "text/plain", reason, strlen(reason), "");
                }
            }
            ac_network_close(peer->socket);
            peer->deadline = 0;
            /* Invalid JSON and unmatched paths can allocate without entering
             * a handler. Collect those values at the request boundary too. */
            if (ac_gc_collection_due)
                ac_gc_collect();
        }
    }
}
#endif
