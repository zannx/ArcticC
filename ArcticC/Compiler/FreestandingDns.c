/* IPv4 stub resolver for the DNS servers supplied by DHCP. DNS records are
   decoded within the received message and followed only from the queried name. */
enum
{
    NetDnsPort = 53,
    NetDnsHeaderBytes = 12,
    NetDnsNameBytes = 255,
    NetDnsLabelBytes = 63,
    NetDnsQuestionBytes = 4,
    NetDnsRecordHeaderBytes = 10,
    NetDnsMaxAnswers = 64,
    NetDnsMaxPointers = 16,
    NetDnsMaxAliases = 8,
    NetDnsQueryLimit = 5,
    NetDnsTcpBytes = 2048,
    NetDnsTcpTicks = 5 * NetTicksPerSecond,
    NetDnsA = 1,
    NetDnsCname = 5,
    NetDnsIn = 1,
};

enum NetDnsResult
{
    NetDnsIgnore,
    NetDnsAnswer,
    NetDnsAlias,
    NetDnsNoAnswer,
    NetDnsTruncated,
    NetDnsRetry,
};

typedef struct NetDnsName
{
    unsigned length;
    unsigned char bytes[NetDnsNameBytes];
} NetDnsName;

typedef struct NetDnsRecord
{
    unsigned owner;
    unsigned type;
    unsigned class;
    unsigned data;
    unsigned length;
} NetDnsRecord;

typedef struct NetDnsQuery
{
    NetDnsName name;
    NetDnsName alias;
    unsigned id;
    unsigned address;
} NetDnsQuery;

static unsigned char dns_lower(unsigned char value)
{
    return value >= 'A' && value <= 'Z' ? (unsigned char)(value + ('a' - 'A')) : value;
}

static int boot_dns_name_valid(const char *hostname, unsigned length)
{
    if (!hostname || !length)
        return 0;
    if (hostname[length - 1] == '.')
        --length;
    if (!length || length > NetDnsNameBytes - 2)
        return 0;
    unsigned label = 0;
    for (unsigned index = 0; index <= length; ++index)
    {
        if (index == length || hostname[index] == '.')
        {
            if (!label || hostname[index - 1] == '-')
                return 0;
            label = 0;
            continue;
        }
        unsigned char value = dns_lower((unsigned char)hostname[index]);
        if ((value < 'a' || value > 'z') && (value < '0' || value > '9') && (value != '-' || !label))
            return 0;
        if (++label > NetDnsLabelBytes)
            return 0;
    }
    return 1;
}

static void dns_encode_name(NetDnsName *name, const char *hostname, unsigned length)
{
    if (hostname[length - 1] == '.')
        --length;
    unsigned used = 0;
    for (unsigned start = 0; start < length;)
    {
        unsigned end = start;
        while (end < length && hostname[end] != '.')
            ++end;
        name->bytes[used++] = (unsigned char)(end - start);
        for (unsigned index = start; index < end; ++index)
            name->bytes[used++] = dns_lower((unsigned char)hostname[index]);
        start = end + 1;
    }
    name->bytes[used++] = 0;
    name->length = used;
}

static int dns_decode_name(const unsigned char *message, unsigned length, unsigned *offset, NetDnsName *name)
{
    unsigned cursor = *offset;
    unsigned resume = 0;
    unsigned pointerLimit = length;
    unsigned pointers = 0;
    unsigned used = 0;
    while (cursor < length)
    {
        unsigned label = message[cursor];
        if (!label)
        {
            name->bytes[used++] = 0;
            name->length = used;
            *offset = resume ? resume : cursor + 1;
            return 1;
        }
        if ((label & 0xc0u) == 0xc0u)
        {
            if (length - cursor < 2 || ++pointers > NetDnsMaxPointers)
                return 0;
            unsigned target = ((label & 0x3fu) << 8) | message[cursor + 1];
            if (target < NetDnsHeaderBytes || target >= cursor || target >= pointerLimit)
                return 0;
            if (!resume)
                resume = cursor + 2;
            pointerLimit = target;
            cursor = target;
            continue;
        }
        ++cursor;
        if (label > NetDnsLabelBytes || label > length - cursor || label + 1 >= NetDnsNameBytes - used)
            return 0;
        name->bytes[used++] = (unsigned char)label;
        for (unsigned index = 0; index < label; ++index)
            name->bytes[used++] = dns_lower(message[cursor++]);
    }
    return 0;
}

static int dns_same_name(const NetDnsName *left, const NetDnsName *right)
{
    return left->length == right->length && net_equal(left->bytes, right->bytes, left->length);
}

static int dns_read_record(const unsigned char *message, unsigned length, unsigned *cursor, NetDnsRecord *record)
{
    NetDnsName owner;
    record->owner = *cursor;
    if (!dns_decode_name(message, length, cursor, &owner) || length - *cursor < NetDnsRecordHeaderBytes)
        return 0;
    record->type = net_read16(message + *cursor);
    record->class = net_read16(message + *cursor + 2);
    record->length = net_read16(message + *cursor + 8);
    record->data = *cursor + NetDnsRecordHeaderBytes;
    if (record->length > length - record->data)
        return 0;
    *cursor = record->data + record->length;
    return 1;
}

static int dns_read_answers(const unsigned char *message, unsigned length, unsigned cursor, NetDnsQuery *query)
{
    unsigned answers = net_read16(message + 6);
    if (answers > NetDnsMaxAnswers)
        return NetDnsIgnore;
    NetDnsRecord records[NetDnsMaxAnswers];
    for (unsigned index = 0; index < answers; ++index)
        if (!dns_read_record(message, length, &cursor, &records[index]))
            return NetDnsIgnore;

    NetDnsName wanted = query->name;
    for (unsigned hop = 0; hop <= NetDnsMaxAliases; ++hop)
    {
        const NetDnsRecord *alias = 0;
        for (unsigned index = 0; index < answers; ++index)
        {
            const NetDnsRecord *record = &records[index];
            if (record->class != NetDnsIn || (record->type != NetDnsA && record->type != NetDnsCname))
                continue;
            NetDnsName owner;
            unsigned offset = record->owner;
            if (!dns_decode_name(message, length, &offset, &owner) || !dns_same_name(&wanted, &owner))
                continue;
            if (record->type == NetDnsA && record->length == 4)
            {
                unsigned address = net_read32(message + record->data);
                if (net_unicast_address(address))
                {
                    query->address = address;
                    return NetDnsAnswer;
                }
            }
            else if (record->type == NetDnsCname && !alias)
                alias = record;
        }
        if (!alias)
        {
            if (!hop)
                return NetDnsNoAnswer;
            query->alias = wanted;
            return NetDnsAlias;
        }
        NetDnsName canonical = {0};
        unsigned offset = alias->data;
        if (!dns_decode_name(message, length, &offset, &canonical) || offset != alias->data + alias->length ||
            canonical.length == 1 || dns_same_name(&wanted, &canonical) || dns_same_name(&query->name, &canonical))
            return NetDnsIgnore;
        wanted = canonical;
    }
    return NetDnsIgnore;
}

static int dns_read_reply(const unsigned char *message, unsigned length, void *context)
{
    NetDnsQuery *query = context;
    if (length < NetDnsHeaderBytes || net_read16(message) != query->id || net_read16(message + 4) != 1)
        return NetDnsIgnore;
    unsigned flags = net_read16(message + 2);
    if ((flags & 0xf840u) != 0x8000u)
        return NetDnsIgnore;
    unsigned cursor = NetDnsHeaderBytes;
    NetDnsName question;
    if (!dns_decode_name(message, length, &cursor, &question) || !dns_same_name(&query->name, &question) ||
        length - cursor < NetDnsQuestionBytes || net_read16(message + cursor) != NetDnsA ||
        net_read16(message + cursor + 2) != NetDnsIn)
        return NetDnsIgnore;
    if ((flags & 0x0fu) == 3)
        return NetDnsNoAnswer;
    if (flags & 0x0fu)
        return NetDnsRetry;
    if (flags & 0x0200u)
        return NetDnsTruncated;
    return dns_read_answers(message, length, cursor + NetDnsQuestionBytes, query);
}

static unsigned dns_build_question(unsigned char *message, const NetDnsQuery *query)
{
    net_zero(message, NetDnsHeaderBytes);
    net_write16(message, query->id);
    net_write16(message + 2, 0x0100);
    net_write16(message + 4, 1);
    net_copy(message + NetDnsHeaderBytes, query->name.bytes, query->name.length);
    unsigned type = NetDnsHeaderBytes + query->name.length;
    net_write16(message + type, NetDnsA);
    net_write16(message + type + 2, NetDnsIn);
    return type + NetDnsQuestionBytes;
}

static int dns_tcp_receive_exact(unsigned char *data, unsigned length, unsigned start)
{
    while (length && net_elapsed(start) < NetDnsTcpTicks)
    {
        int received = net_tcp_receive(data, length);
        if (received <= 0)
            return 0;
        data += received;
        length -= (unsigned)received;
    }
    return length == 0;
}

static int dns_tcp_reply(unsigned server, unsigned char *message, unsigned length, NetDnsQuery *query)
{
    static unsigned char reply[NetDnsTcpBytes];
    if (net_tcp_connect(server, NetDnsPort) != NetTcpConnected)
        return NetDnsRetry;
    net_write16(message, length);
    unsigned char prefix[2];
    int result = NetDnsRetry;
    unsigned start = boot_get_ticks();
    if (net_tcp_send(message, length + 2) && dns_tcp_receive_exact(prefix, sizeof(prefix), start))
    {
        unsigned bytes = net_read16(prefix);
        if (bytes >= NetDnsHeaderBytes && bytes <= sizeof(reply) && dns_tcp_receive_exact(reply, bytes, start))
            result = dns_read_reply(reply, bytes, query);
    }
    net_tcp_close();
    return result;
}

static int dns_exchange(unsigned server, NetDnsQuery *query)
{
    unsigned hop = net_next_hop(boot_net_address(), server);
    unsigned char mac[NetMacBytes];
    if (!hop || !net_resolve_peer(hop, mac).resolved)
        return NetDnsRetry;
    unsigned char message[2 + NetDnsHeaderBytes + NetDnsNameBytes + NetDnsQuestionBytes];
    for (unsigned attempt = 0; attempt < NetRetries; ++attempt)
    {
        query->id = net_tcp_seed(server, NetDnsPort) & 0xffffu;
        unsigned port = NetTcpEphemeralFirst + net_tcp_seed(server, query->id) % (65536u - NetTcpEphemeralFirst);
        unsigned length = dns_build_question(message + 2, query);
        int result = net_udp_query(mac, server, port, NetDnsPort, message + 2, length, NetTicksPerSecond << attempt,
            dns_read_reply, query);
        if (result == NetDnsTruncated)
            result = dns_tcp_reply(server, message, length, query);
        if (result == NetDnsAnswer || result == NetDnsAlias || result == NetDnsNoAnswer)
            return result;
        if (result == NetDnsRetry)
            break;
    }
    return NetDnsRetry;
}

static unsigned boot_dns_resolve(const char *hostname, unsigned length)
{
    if (!boot_dns_name_valid(hostname, length) || !boot_net_address())
        return 0;
    NetDnsQuery query = {0};
    dns_encode_name(&query.name, hostname, length);
    for (unsigned hop = 0; hop < NetDnsQueryLimit; ++hop)
    {
        int result = NetDnsRetry;
        for (unsigned index = 0; index < NetDnsServers && netLease.dns[index] && result == NetDnsRetry; ++index)
            result = dns_exchange(netLease.dns[index], &query);
        if (result == NetDnsAnswer)
            return query.address;
        if (result != NetDnsAlias)
            break;
        query.name = query.alias;
    }
    return 0;
}
