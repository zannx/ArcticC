/* Bounded preview of an HTTP/1.x response over the polling TCP client.
   RFC 9112 defines status lines, field syntax, and the message framing. */
enum
{
    BootHttpMaxHostBytes = 253,
    BootHttpMaxAuthorityBytes = BootHttpMaxHostBytes + 6,
    BootHttpMaxTargetBytes = 2048,
    BootHttpMaxUrlBytes = 8 + BootHttpMaxAuthorityBytes + BootHttpMaxTargetBytes,
    BootHttpMaxLineBytes = 4096,
    BootHttpMaxHeaderBytes = 16384,
    BootHttpMaxBodyBytes = 8192,
    BootHttpMaxWireBytes = 131072,
    BootHttpResponseTicks = 1200,
    BootHttpMaxTransferWireBytes = 20 * 1024 * 1024,
    BootHttpMaxTransferTicks = 12000,
    BootHttpTlsTransferOverheadBytes = 2 * 1024 * 1024,
    BootHttpMaxInterimResponses = 4,
    BootHttpMaxRedirects = 5,
};

typedef enum BootHttpResult
{
    BootHttpComplete = 1,
    BootHttpTruncated,
    BootHttpRedirected,
    BootHttpConnectFailed = -1,
    BootHttpSendFailed = -2,
    BootHttpReadFailed = -3,
    BootHttpMalformed = -4,
    BootHttpUnsupported = -5,
    BootHttpResponseLimit = -6,
    BootHttpTlsFailed = -7,
    BootHttpNoAddress = -8,
    BootHttpMissingPin = -9,
    BootHttpRedirectLimit = -10,
    BootHttpInvalidRedirect = -11,
    BootHttpRedirectPeer = -12,
    BootHttpRedirectDowngrade = -13,
    BootHttpDnsFailed = -14,
} BootHttpResult;

typedef void (*BootHttpWrite)(const char *bytes, unsigned length);

typedef struct BootHttpOutput
{
    BootHttpWrite terminal;
    unsigned char *body;
    unsigned capacity;
    unsigned length;
    unsigned status;
    unsigned char last;
} BootHttpOutput;

typedef struct BootHttpInput
{
    int (*receive)(unsigned char *, unsigned);
    unsigned char bytes[512];
    unsigned offset;
    unsigned count;
    unsigned wireLeft;
    unsigned started;
    unsigned timeoutTicks;
} BootHttpInput;

typedef struct BootHttpUrl
{
    unsigned address;
    unsigned port;
    unsigned hostnameLength;
    unsigned authorityLength;
    unsigned targetLength;
    int secure;
    char authority[BootHttpMaxAuthorityBytes];
    char hostname[BootHttpMaxHostBytes + 1];
    char target[BootHttpMaxTargetBytes];
} BootHttpUrl;

typedef struct BootHttpLocation
{
    unsigned length;
    char text[BootHttpMaxUrlBytes];
} BootHttpLocation;

typedef struct BootHttpTransfer
{
    NetTcpConnectResult connect;
    BootTlsResult tls;
    BootHttpLocation location;
} BootHttpTransfer;

typedef struct BootHttpFraming
{
    unsigned length;
    int hasLength;
    int chunked;
    int unsupported;
} BootHttpFraming;

static int http_alphanumeric(unsigned ch)
{
    return (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z');
}

static int http_contains_char(const char *chars, unsigned ch)
{
    for (; *chars; ++chars)
        if ((unsigned char)*chars == ch)
            return 1;
    return 0;
}

static unsigned http_digit(unsigned ch)
{
    if (ch >= '0' && ch <= '9')
        return ch - '0';
    ch |= 32;
    return ch >= 'a' && ch <= 'f' ? ch - 'a' + 10 : 16;
}

static int http_target_valid(const char *target, unsigned length)
{
    if (length > BootHttpMaxTargetBytes || (length != 0 && target[0] != '/' && target[0] != '?'))
        return 0;
    for (unsigned i = 0; i < length; ++i)
    {
        unsigned ch = (unsigned char)target[i];
        if (ch == '%')
        {
            if (length - i < 3 || http_digit((unsigned char)target[i + 1]) >= 16 ||
                http_digit((unsigned char)target[i + 2]) >= 16)
                return 0;
            i += 2;
        }
        else if (!http_alphanumeric(ch) && !http_contains_char("-._~!$&'()*+,;=:@/?", ch))
            return 0;
    }
    return 1;
}

static int http_equal(const char *text, unsigned length, const char *lower)
{
    for (unsigned i = 0; i < length; ++i)
    {
        unsigned ch = (unsigned char)text[i];
        if (ch >= 'A' && ch <= 'Z')
            ch += 'a' - 'A';
        if (!*lower || ch != (unsigned char)*lower++)
            return 0;
    }
    return *lower == 0;
}

static int http_ows(unsigned ch)
{
    return ch == ' ' || ch == '\t';
}

static int http_number(const char *input, unsigned length, unsigned base, unsigned *out)
{
    if (length == 0)
        return 0;
    unsigned number = 0;
    for (unsigned i = 0; i < length; ++i)
    {
        unsigned digit = http_digit((unsigned char)input[i]);
        if (digit >= base || number > (~0u - digit) / base)
            return 0;
        number = number * base + digit;
    }
    *out = number;
    return 1;
}

/* Return buffered bytes, clean EOF, or a negative BootHttpResult. */
static int http_available(BootHttpInput *input)
{
    if (input->offset < input->count)
        return (int)(input->count - input->offset);
    if (!input->wireLeft)
        return BootHttpResponseLimit;
    if (net_elapsed(input->started) >= input->timeoutTicks)
        return BootHttpReadFailed;

    unsigned capacity = sizeof(input->bytes);
    if (capacity > input->wireLeft)
        capacity = input->wireLeft;
    int received = input->receive(input->bytes, capacity);
    if (received < 0 || (unsigned)received > capacity)
        return BootHttpReadFailed;
    input->offset = 0;
    input->count = (unsigned)received;
    input->wireLeft -= (unsigned)received;
    return received;
}

static int http_read_line(BootHttpInput *input, char *line, unsigned *length)
{
    unsigned size = 0;
    int cr = 0;
    for (;;)
    {
        int available = http_available(input);
        if (available <= 0)
            return available ? available : BootHttpReadFailed;
        unsigned char ch = input->bytes[input->offset++];
        if (cr)
        {
            if (ch != '\n')
                return BootHttpMalformed;
            *length = size;
            return BootHttpComplete;
        }
        if (ch == '\r')
            cr = 1;
        else
        {
            if ((ch < 32 && ch != '\t') || ch == 127)
                return BootHttpMalformed;
            if (size == BootHttpMaxLineBytes)
                return BootHttpResponseLimit;
            line[size++] = (char)ch;
        }
    }
}

/* A null framing output validates and discards trailer fields. */
static int http_read_fields(BootHttpInput *input, unsigned *remaining, BootHttpFraming *framing,
    BootHttpLocation *location)
{
    char line[BootHttpMaxLineBytes];
    for (;;)
    {
        unsigned length;
        int result = http_read_line(input, line, &length);
        if (result != BootHttpComplete)
            return result;
        if (length + 2 > *remaining)
            return BootHttpResponseLimit;
        *remaining -= length + 2;
        if (!length)
            return BootHttpComplete;

        unsigned nameLength = 0;
        while (nameLength < length && line[nameLength] != ':')
        {
            unsigned ch = (unsigned char)line[nameLength++];
            if (!http_alphanumeric(ch) && !http_contains_char("!#$%&'*+-.^_`|~", ch))
                return BootHttpMalformed;
        }
        if (nameLength == 0 || nameLength == length)
            return BootHttpMalformed;
        if (!framing)
            continue;

        unsigned start = nameLength + 1;
        while (start < length && http_ows((unsigned char)line[start]))
            ++start;
        while (length > start && http_ows((unsigned char)line[length - 1]))
            --length;
        const char *value = line + start;
        unsigned valueLength = length - start;
        if (http_equal(line, nameLength, "content-length"))
        {
            unsigned contentLength;
            if (!http_number(value, valueLength, 10, &contentLength) ||
                (framing->hasLength && framing->length != contentLength))
                return BootHttpMalformed;
            framing->length = contentLength;
            framing->hasLength = 1;
        }
        else if (http_equal(line, nameLength, "transfer-encoding"))
        {
            if (framing->chunked || !http_equal(value, valueLength, "chunked"))
                framing->unsupported = 1;
            framing->chunked = 1;
        }
        else if (http_equal(line, nameLength, "content-encoding") &&
            !http_equal(value, valueLength, "identity"))
            framing->unsupported = 1;
        else if (location && http_equal(line, nameLength, "location"))
        {
            if (location->length || !valueLength)
                return BootHttpMalformed;
            if (valueLength > sizeof(location->text))
                return BootHttpResponseLimit;
            net_copy((unsigned char *)location->text, (const unsigned char *)value, valueLength);
            location->length = valueLength;
        }
    }
}

/* Never send remote terminal controls or arbitrary bytes to the serial log. */
static void http_write_safe(unsigned char *bytes, unsigned length, BootHttpWrite write, unsigned char *last)
{
    unsigned visible = 0;
    for (unsigned i = 0; i < length; ++i)
    {
        unsigned char ch = bytes[i];
        if (ch == '\r')
            continue;
        if (ch == '\t')
            ch = ' ';
        if (ch != '\n' && (ch < 32 || ch >= 127))
            ch = '?';
        bytes[visible++] = ch;
    }
    if (visible)
    {
        *last = bytes[visible - 1];
        write((const char *)bytes, visible);
    }
}

static int http_read_body(BootHttpInput *input, unsigned length, int untilEof, BootHttpOutput *output)
{
    while (length || untilEof)
    {
        unsigned displayLeft = output->capacity - output->length;
        if (!displayLeft && !untilEof)
            return BootHttpTruncated;
        int available = http_available(input);
        if (available <= 0)
            return available ? available : untilEof ? BootHttpComplete : BootHttpReadFailed;
        unsigned count = (unsigned)available;
        if (!untilEof && count > length)
            count = length;
        unsigned preview = count < displayLeft ? count : displayLeft;
        if (output->terminal)
            http_write_safe(input->bytes + input->offset, preview, output->terminal, &output->last);
        else if (preview)
            net_copy(output->body + output->length, input->bytes + input->offset, preview);
        input->offset += preview;
        output->length += preview;
        if (preview < count)
            return BootHttpTruncated;
        if (!untilEof)
            length -= count;
    }
    return BootHttpComplete;
}

static int http_read_chunks(BootHttpInput *input, unsigned headerLeft, BootHttpOutput *output)
{
    char line[BootHttpMaxLineBytes];
    for (;;)
    {
        unsigned length, count;
        int result = http_read_line(input, line, &length);
        if (result != BootHttpComplete)
            return result;
        unsigned cursor = 0;
        while (cursor < length && http_digit((unsigned char)line[cursor]) < 16)
            ++cursor;
        if (!http_number(line, cursor, 16, &count))
            return BootHttpMalformed;
        while (cursor < length && http_ows((unsigned char)line[cursor]))
            ++cursor;
        if (cursor < length && line[cursor] != ';')
            return BootHttpMalformed;
        if (!count)
            return http_read_fields(input, &headerLeft, 0, 0);

        result = http_read_body(input, count, 0, output);
        if (result != BootHttpComplete)
            return result;
        result = http_read_line(input, line, &length);
        if (result != BootHttpComplete)
            return result;
        if (length != 0)
            return BootHttpMalformed;
    }
}

static int http_read_response(BootHttpInput *input, BootHttpOutput *output, BootHttpLocation *location)
{
    char line[BootHttpMaxLineBytes];
    unsigned headerLeft = BootHttpMaxHeaderBytes;
    for (unsigned interim = 0; interim <= BootHttpMaxInterimResponses; ++interim)
    {
        unsigned length, status;
        int result = http_read_line(input, line, &length);
        if (result != BootHttpComplete)
            return result;
        if (length + 2 > headerLeft)
            return BootHttpResponseLimit;
        headerLeft -= length + 2;
        if (length < 12 || !http_equal(line, 7, "http/1.") || (line[7] != '0' && line[7] != '1') ||
            line[8] != ' ' || !http_number(line + 9, 3, 10, &status) || status < 100 || status > 599 ||
            (length > 12 && line[12] != ' '))
            return BootHttpMalformed;

        BootHttpFraming framing = {0};
        int redirect = status == 301 || status == 302 || status == 303 || status == 307 || status == 308;
        result = http_read_fields(input, &headerLeft, &framing, redirect ? location : 0);
        if (result != BootHttpComplete)
            return result;
        if (status != 101 && status < 200)
            continue;

        output->status = status;
        if (output->terminal)
        {
            http_write_safe((unsigned char *)line, length, output->terminal, &output->last);
            output->terminal("\n", 1);
            output->last = '\n';
        }
        if (status == 101)
            return BootHttpUnsupported;
        if (status == 204 || status == 205 || status == 304)
            return BootHttpComplete;
        if (framing.chunked && framing.hasLength)
            return BootHttpMalformed;
        if (redirect && location->length)
            return BootHttpRedirected;
        if (framing.unsupported || (framing.chunked && line[7] != '1'))
            return BootHttpUnsupported;
        if (framing.chunked)
            return http_read_chunks(input, headerLeft, output);
        return http_read_body(input, framing.length, !framing.hasLength, output);
    }
    return BootHttpResponseLimit;
}

static void http_append(unsigned char *request, unsigned *used, const char *part, unsigned length)
{
    net_copy(request + *used, (const unsigned char *)part, length);
    *used += length;
}

static int boot_http_get_bounded(const BootHttpUrl *url, const unsigned char *pin, BootHttpOutput *output,
    BootHttpTransfer *transfer, unsigned wireLimit, unsigned timeoutTicks)
{
    transfer->location.length = 0;
    output->length = 0;
    output->status = 0;
    output->last = '\n';
    if (!wireLimit || wireLimit > BootHttpMaxTransferWireBytes ||
        !timeoutTicks || timeoutTicks > BootHttpMaxTransferTicks)
        return BootHttpResponseLimit;

    static const char prefix[] = "GET ";
    static const char host[] = " HTTP/1.1\r\nHost: ";
    static const char end[] = "\r\nUser-Agent: ArcticC/1.0\r\nConnection: close\r\nAccept-Encoding: identity\r\n\r\n";
    unsigned char request[sizeof(prefix) + BootHttpMaxTargetBytes + sizeof(host) + BootHttpMaxAuthorityBytes + sizeof(end)];
    unsigned used = 0;
    http_append(request, &used, prefix, sizeof(prefix) - 1);
    http_append(request, &used, url->target, url->targetLength);
    http_append(request, &used, host, sizeof(host) - 1);
    http_append(request, &used, url->authority, url->authorityLength);
    http_append(request, &used, end, sizeof(end) - 1);

    transfer->connect = net_tcp_connect(url->address, url->port);
    if (transfer->connect != NetTcpConnected)
        return BootHttpConnectFailed;
    if (url->secure)
    {
        transfer->tls = boot_tls_open(pin, url->hostnameLength ? url->hostname : 0);
        if (transfer->tls != BootTlsReady)
        {
            net_tcp_close();
            return BootHttpTlsFailed;
        }
        if (wireLimit > BootHttpMaxWireBytes &&
            !boot_tls_extend_incoming(wireLimit + BootHttpTlsTransferOverheadBytes))
        {
            boot_tls_close();
            net_tcp_close();
            return BootHttpResponseLimit;
        }
    }

    int result = BootHttpSendFailed;
    if (url->secure ? boot_tls_send(request, used) : net_tcp_send(request, used))
    {
        BootHttpInput input;
        input.receive = url->secure ? boot_tls_receive : net_tcp_receive;
        input.offset = 0;
        input.count = 0;
        input.wireLeft = wireLimit;
        input.started = boot_get_ticks();
        input.timeoutTicks = timeoutTicks;
        result = http_read_response(&input, output, &transfer->location);
        if (output->terminal && output->last != '\n')
            output->terminal("\n", 1);
    }
    if (url->secure)
        boot_tls_close();
    net_tcp_close();
    return result;
}

static int boot_http_get(const BootHttpUrl *url, const unsigned char *pin, BootHttpOutput *output,
    BootHttpTransfer *transfer)
{
    return boot_http_get_bounded(url, pin, output, transfer, BootHttpMaxWireBytes, BootHttpResponseTicks);
}
