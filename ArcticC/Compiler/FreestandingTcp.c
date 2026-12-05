/* A single polling TCP client for IPv4 requests. Only contiguous data
   enters the receive buffer. Cumulative ACKs request missing bytes again. */
#include <cpuid.h>

enum
{
    NetTcpProtocol = 6,
    NetTcpHeader = 20,
    NetTcpMss = NetFrameCapacity - NetEthernetHeader - NetIpv4Header - NetTcpHeader,
    NetTcpFallbackMss = 536,
    NetTcpFinish = 0x01,
    NetTcpSynchronize = 0x02,
    NetTcpReset = 0x04,
    NetTcpPush = 0x08,
    NetTcpAck = 0x10,
    NetTcpBufferBytes = 4096,
    NetTcpEphemeralFirst = 49153,
    NetTcpAttempts = 2,
    NetTcpReadTicks = 3 * NetTicksPerSecond,
};

typedef enum NetTcpConnectResult
{
    NetTcpConnected,
    NetTcpConnectUnavailable,
    NetTcpMissingSubnetMask,
    NetTcpPeerOffLink,
    NetTcpArpUnresolved,
    NetTcpSynNotSent,
    NetTcpSynTimedOut,
    NetTcpConnectionRefused,
} NetTcpConnectResult;

struct NetTcpSegment
{
    const unsigned char *payload;
    unsigned length;
    unsigned sequence;
    unsigned ack;
    unsigned flags;
    unsigned window;
    unsigned maximumSegment;
};

struct NetTcpConnection
{
    const BootNetDriver *driver;
    NetArpResolution arp;
    unsigned source;
    unsigned destination;
    unsigned localPort;
    unsigned remotePort;
    unsigned char peerMac[NetMacBytes];
    unsigned sendNext;
    unsigned sendUnacked;
    unsigned sendWindow;
    unsigned windowSequence;
    unsigned windowAck;
    unsigned sendMss;
    unsigned receiveNext;
    unsigned bufferOffset;
    unsigned buffered;
    int active;
    int failed;
    int receivedFin;
    unsigned char buffer[NetTcpBufferBytes];
};

static struct NetTcpConnection netTcp;
static unsigned netTcpSequence;

static int net_tcp_before(unsigned left, unsigned right)
{
    return (left - right) > 0x7fffffffu;
}

static unsigned net_tcp_seed(unsigned peer, unsigned port)
{
    netTcpSequence += 0x9e3779b9u;
    unsigned seed = boot_get_ticks() * 0x45d9f3bu ^ net_read32(netMac + 2) ^ netTcpSequence ^ peer ^ port;
    unsigned eax, ebx, ecx, edx;
    if (__get_cpuid(1, &eax, &ebx, &ecx, &edx))
    {
        if ((ecx & bit_RDRND) != 0)
        {
            for (unsigned attempt = 0; attempt < 4; ++attempt)
            {
                unsigned random;
                unsigned char valid;
                __asm__ volatile ("rdrand %0\n\tsetc %1" : "=r"(random), "=qm"(valid) : : "cc");
                if (valid)
                    return seed ^ random;
            }
        }
        /* CPUs without RDRAND can still vary the local client's starting
           sequence and port using cycle timing. */
        if ((edx & (1u << 4)) != 0)
        {
            __asm__ volatile ("rdtsc" : "=a"(eax), "=d"(edx));
            seed ^= eax ^ edx;
        }
    }
    seed ^= seed >> 16;
    seed *= 0x7feb352du;
    seed ^= seed >> 15;
    seed *= 0x846ca68bu;
    return seed ^ (seed >> 16);
}

static unsigned net_tcp_checksum(const unsigned char *ip, const unsigned char *tcp, unsigned length)
{
    unsigned sum = net_checksum_add(NetTcpProtocol + length, ip + 12, 8);
    return net_checksum_finish(net_checksum_add(sum, tcp, length));
}

static int net_tcp_emit(unsigned sequence, unsigned flags, const unsigned char *data, unsigned length)
{
    unsigned headerLength = NetTcpHeader + ((flags & NetTcpSynchronize) ? 4u : 0u);
    unsigned tcpLength = headerLength + length;
    unsigned char *ip = net_build_ipv4(netTcp.peerMac, netTcp.source, netTcp.destination, NetTcpProtocol, tcpLength);
    unsigned char *tcp = ip + NetIpv4Header;
    net_zero(tcp, headerLength);
    net_write16(tcp, netTcp.localPort);
    net_write16(tcp + 2, netTcp.remotePort);
    net_write32(tcp + 4, sequence);
    if ((flags & NetTcpAck) != 0)
        net_write32(tcp + 8, netTcp.receiveNext);
    tcp[12] = (unsigned char)((headerLength / 4) << 4);
    tcp[13] = (unsigned char)flags;
    net_write16(tcp + 14, sizeof(netTcp.buffer) - netTcp.buffered);
    if ((flags & NetTcpSynchronize) != 0)
    {
        tcp[20] = 2;
        tcp[21] = 4;
        net_write16(tcp + 22, NetTcpMss);
    }
    net_copy(tcp + headerLength, data, length);
    net_write16(tcp + 16, net_tcp_checksum(ip, tcp, tcpLength));
    return netTcp.driver->send(netTx, NetEthernetHeader + NetIpv4Header + tcpLength);
}

static unsigned net_tcp_mss_option(const unsigned char *options, unsigned remaining)
{
    unsigned mss = NetTcpFallbackMss;
    while (remaining)
    {
        unsigned kind = *options++;
        --remaining;
        if (kind == 0)
            break;
        if (kind == 1)
            continue;
        if (!remaining || options[0] < 2 || options[0] - 1u > remaining)
            return 0;
        unsigned size = options[0];
        if (kind == 2)
        {
            if (size != 4)
                return 0;
            mss = net_read16(options + 1);
        }
        options += size - 1;
        remaining -= size - 1;
    }
    return mss <= NetTcpMss ? mss : NetTcpMss;
}

static int net_tcp_read_segment(struct NetTcpSegment *segment)
{
    unsigned frameLength = netTcp.driver->receive(netRx, sizeof(netRx));
    unsigned tcpLength;
    const unsigned char *tcp = net_parse_ipv4(frameLength, NetTcpProtocol, NetTcpHeader, &tcpLength);
    if (!tcp)
    {
        net_process_arp(frameLength, netTcp.destination, 0);
        return 0;
    }

    const unsigned char *ip = netRx + NetEthernetHeader;
    unsigned headerLength = (tcp[12] >> 4) * 4;
    if (headerLength < NetTcpHeader || headerLength > tcpLength ||
        !net_equal(netRx, netMac, NetMacBytes) || !net_equal(netRx + 6, netTcp.peerMac, NetMacBytes) ||
        net_read32(ip + 12) != netTcp.destination || net_read32(ip + 16) != netTcp.source ||
        net_read16(tcp) != netTcp.remotePort || net_read16(tcp + 2) != netTcp.localPort ||
        net_tcp_checksum(ip, tcp, tcpLength))
        return 0;

    segment->flags = tcp[13];
    segment->maximumSegment = NetTcpFallbackMss;
    if ((segment->flags & NetTcpSynchronize) != 0)
    {
        segment->maximumSegment = net_tcp_mss_option(tcp + NetTcpHeader, headerLength - NetTcpHeader);
        if (!segment->maximumSegment)
            return 0;
    }
    segment->sequence = net_read32(tcp + 4);
    segment->ack = net_read32(tcp + 8);
    segment->window = net_read16(tcp + 14);
    segment->payload = tcp + headerLength;
    segment->length = tcpLength - headerLength;
    return 1;
}

static void net_tcp_acknowledge(void)
{
    /* A lost ACK is recovered when the peer retransmits. */
    net_tcp_emit(netTcp.sendNext, NetTcpAck, 0, 0);
}

static void net_tcp_enqueue(const struct NetTcpSegment *segment, unsigned skip)
{
    unsigned window = sizeof(netTcp.buffer) - netTcp.buffered;
    unsigned available = segment->length - skip;
    unsigned take = available <= window ? available : window;
    if (take)
    {
        if (netTcp.bufferOffset + netTcp.buffered + take > sizeof(netTcp.buffer))
        {
            net_copy(netTcp.buffer, netTcp.buffer + netTcp.bufferOffset, netTcp.buffered);
            netTcp.bufferOffset = 0;
        }
        net_copy(netTcp.buffer + netTcp.bufferOffset + netTcp.buffered, segment->payload + skip, take);
        netTcp.buffered += take;
        netTcp.receiveNext += take;
    }
    if ((segment->flags & NetTcpFinish) != 0 && take == available && take < window)
    {
        ++netTcp.receiveNext;
        netTcp.receivedFin = 1;
    }
}

static void net_tcp_poll_segment(void)
{
    struct NetTcpSegment segment;
    if (!net_tcp_read_segment(&segment))
        return;

    unsigned ahead = segment.sequence - netTcp.receiveNext;
    if ((segment.flags & NetTcpReset) != 0)
    {
        if (!ahead)
            netTcp.failed = 1;
        else if (ahead < sizeof(netTcp.buffer) - netTcp.buffered)
            net_tcp_acknowledge();
        return;
    }

    unsigned skip = netTcp.receiveNext - segment.sequence;
    if ((segment.flags & NetTcpSynchronize) != 0 || skip > segment.length ||
        (skip && skip == segment.length && (segment.flags & NetTcpFinish) == 0))
    {
        net_tcp_acknowledge();
        return;
    }
    if ((segment.flags & NetTcpAck) == 0)
        return;
    if (net_tcp_before(netTcp.sendNext, segment.ack))
    {
        net_tcp_acknowledge();
        return;
    }
    if (!net_tcp_before(segment.ack, netTcp.sendUnacked))
    {
        netTcp.sendUnacked = segment.ack;
        if (net_tcp_before(netTcp.windowSequence, segment.sequence) ||
            (netTcp.windowSequence == segment.sequence && !net_tcp_before(segment.ack, netTcp.windowAck)))
        {
            netTcp.windowSequence = segment.sequence;
            netTcp.windowAck = segment.ack;
            netTcp.sendWindow = segment.window;
        }
    }

    if (segment.length || (segment.flags & NetTcpFinish) != 0)
    {
        if (!netTcp.receivedFin)
            net_tcp_enqueue(&segment, skip);
        net_tcp_acknowledge();
    }
}

static NetTcpConnectResult net_tcp_connect(unsigned ipv4, unsigned port)
{
    unsigned source = boot_net_address();
    if (netTcp.active || !source || !port || port > 0xffff)
        return NetTcpConnectUnavailable;
    if (!netLease.mask)
        return NetTcpMissingSubnetMask;
    unsigned nextHop = net_next_hop(source, ipv4);
    if (!nextHop)
        return NetTcpPeerOffLink;

    net_zero((unsigned char *)&netTcp, sizeof(netTcp));
    netTcp.arp = net_resolve_peer(nextHop, netTcp.peerMac);
    if (!netTcp.arp.resolved)
        return NetTcpArpUnresolved;
    netTcp.driver = netDriver;
    netTcp.source = source;
    netTcp.destination = ipv4;
    netTcp.remotePort = port;
    unsigned initial = net_tcp_seed(ipv4, port);
    netTcp.localPort = NetTcpEphemeralFirst + initial % (65536u - NetTcpEphemeralFirst);
    netTcp.sendNext = initial + 1;
    netTcp.sendUnacked = initial;

    unsigned ticks = NetTicksPerSecond;
    int sentSyn = 0;
    for (unsigned attempt = 0; attempt < NetTcpAttempts; ++attempt, ticks *= 2)
    {
        if (!net_tcp_emit(initial, NetTcpSynchronize, 0, 0))
            continue;
        sentSyn = 1;
        unsigned start = boot_get_ticks();
        unsigned polls = 0;
        while (net_poll(start, ticks, &polls))
        {
            struct NetTcpSegment segment;
            if (!net_tcp_read_segment(&segment) || (segment.flags & NetTcpAck) == 0 || segment.ack != netTcp.sendNext)
                continue;
            if ((segment.flags & NetTcpReset) != 0)
                return NetTcpConnectionRefused;
            if ((segment.flags & NetTcpSynchronize) == 0 || (segment.flags & NetTcpFinish) != 0)
                continue;

            netTcp.sendUnacked = segment.ack;
            netTcp.sendWindow = segment.window;
            netTcp.windowSequence = segment.sequence;
            netTcp.windowAck = segment.ack;
            netTcp.sendMss = segment.maximumSegment;
            netTcp.receiveNext = segment.sequence + 1;
            net_tcp_enqueue(&segment, 0);
            net_tcp_acknowledge();
            netTcp.active = 1;
            return NetTcpConnected;
        }
    }
    return sentSyn ? NetTcpSynTimedOut : NetTcpSynNotSent;
}

static int net_tcp_usable(void)
{
    return netTcp.active && !netTcp.failed && netDriver == netTcp.driver && boot_net_address() == netTcp.source;
}

static int net_tcp_wait_for_window(void)
{
    unsigned start = boot_get_ticks();
    unsigned polls = 0;
    while (!netTcp.sendWindow && !netTcp.failed && net_poll(start, NetTcpReadTicks, &polls))
        net_tcp_poll_segment();
    return !netTcp.failed && netTcp.sendWindow != 0;
}

static int net_tcp_send_segment(const unsigned char *data, unsigned length)
{
    unsigned sequence = netTcp.sendNext;
    netTcp.sendNext += length;
    unsigned ticks = NetTicksPerSecond;
    for (unsigned attempt = 0; attempt < NetTcpAttempts; ++attempt, ticks *= 2)
    {
        unsigned delivered = netTcp.sendUnacked - sequence;
        if (!net_tcp_emit(netTcp.sendUnacked, NetTcpAck | NetTcpPush, data + delivered, length - delivered))
            continue;
        unsigned start = boot_get_ticks();
        unsigned polls = 0;
        while (!netTcp.failed && net_poll(start, ticks, &polls))
        {
            net_tcp_poll_segment();
            if (!netTcp.failed && netTcp.sendUnacked == netTcp.sendNext)
                return 1;
        }
        if (netTcp.failed)
            break;
    }
    return 0;
}

static int net_tcp_send(const unsigned char *data, unsigned length)
{
    if (!net_tcp_usable() || (length && !data))
        return 0;
    while (length)
    {
        if (!net_tcp_wait_for_window())
            return 0;
        unsigned take = length <= netTcp.sendMss ? length : netTcp.sendMss;
        if (take > netTcp.sendWindow)
            take = netTcp.sendWindow;
        if (!net_tcp_send_segment(data, take))
        {
            netTcp.failed = 1;
            return 0;
        }
        data += take;
        length -= take;
    }
    return 1;
}

static int net_tcp_receive(unsigned char *data, unsigned capacity)
{
    if (!data || !capacity || !net_tcp_usable())
        return -1;
    unsigned start = boot_get_ticks();
    unsigned polls = 0;
    while (!netTcp.buffered && !netTcp.receivedFin && !netTcp.failed && net_poll(start, NetTcpReadTicks, &polls))
        net_tcp_poll_segment();
    if (!netTcp.buffered)
        return netTcp.receivedFin && !netTcp.failed ? 0 : -1;

    unsigned previousWindow = sizeof(netTcp.buffer) - netTcp.buffered;
    unsigned take = netTcp.buffered <= capacity ? netTcp.buffered : capacity;
    net_copy(data, netTcp.buffer + netTcp.bufferOffset, take);
    netTcp.buffered -= take;
    netTcp.bufferOffset = netTcp.buffered ? netTcp.bufferOffset + take : 0;
    if (!netTcp.receivedFin && !netTcp.failed &&
        (!previousWindow || (previousWindow < NetTcpMss && previousWindow + take >= NetTcpMss)))
        net_tcp_acknowledge();
    return (int)take;
}

static void net_tcp_close(void)
{
    if (net_tcp_usable())
    {
        unsigned fin = netTcp.sendNext++;
        netTcp.buffered = 0;
        netTcp.bufferOffset = 0;
        if (net_tcp_emit(fin, NetTcpFinish | NetTcpAck, 0, 0))
        {
            unsigned start = boot_get_ticks();
            unsigned polls = 0;
            while (!netTcp.failed && (netTcp.sendUnacked != netTcp.sendNext || !netTcp.receivedFin) &&
                net_poll(start, NetTicksPerSecond, &polls))
                net_tcp_poll_segment();
        }
    }
    netTcp.active = 0;
}
