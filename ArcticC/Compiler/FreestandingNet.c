/* The boot terminal owns this polling IPv4 client. Frame addresses are
   numeric network-order values; packets are decoded a byte at a time. */
unsigned boot_get_ticks(void) __asm__("boot_get_ticks");

int boot_net_dhcp(void) __asm__("boot_net_dhcp");
unsigned boot_net_address(void) __asm__("boot_net_address");
int boot_net_echo(unsigned ipv4, unsigned port) __asm__("boot_net_echo");

enum
{
    NetEthernetHeader = 14,
    NetIpv4Header = 20,
    NetUdpHeader = 8,
    NetUdpData = NetEthernetHeader + NetIpv4Header + NetUdpHeader,
    NetFrameCapacity = 1514,
    NetMacBytes = 6,
    NetEtherIpv4 = 0x0800,
    NetEtherArp = 0x0806,
    NetUdpProtocol = 17,
    NetDhcpServerPort = 67,
    NetDhcpClientPort = 68,
    NetEchoPort = 49152,
    NetArpRequest = 1,
    NetArpReply = 2,
    NetArpFrameBytes = 42,
    NetDhcpOptions = 240,
    NetDhcpRequestBytes = 300,
    NetDhcpDiscover = 1,
    NetDhcpOffer = 2,
    NetDhcpRequest = 3,
    NetDhcpAck = 5,
    NetDhcpNak = 6,
    NetDhcpMagic = 0x63825363,
    NetDhcpOptionPad = 0,
    NetDhcpOptionMask = 1,
    NetDhcpOptionRouter = 3,
    NetDhcpOptionDns = 6,
    NetDhcpOptionRequestedIp = 50,
    NetDhcpOptionLeaseTime = 51,
    NetDhcpOptionMessage = 53,
    NetDhcpOptionServer = 54,
    NetDhcpOptionParameterList = 55,
    NetDhcpOptionClientId = 61,
    NetDhcpOptionEnd = 255,
    NetDhcpRouters = 4,
    NetDnsServers = 2,
    NetRetries = 2,
    NetPollLimit = 20000000,
    NetTicksPerSecond = 100,
    NetTicksMask = 0x7fffffffu,
    NetMaxLeaseTicks = 0x3fffffffu,
};

struct NetDatagram
{
    const unsigned char *payload;
    unsigned length;
    unsigned source;
    unsigned destination;
    unsigned sourcePort;
    unsigned destinationPort;
};

struct NetDhcpReply
{
    unsigned address;
    unsigned server;
    unsigned mask;
    unsigned leaseSeconds;
    unsigned message;
    unsigned routers[NetDhcpRouters];
    unsigned dns[NetDnsServers];
    unsigned routerCount;
    unsigned dnsCount;
};

struct NetLease
{
    unsigned address;
    unsigned mask;
    unsigned router;
    unsigned dns[NetDnsServers];
    unsigned start;
    unsigned ticks;
};

static const unsigned char netBroadcastMac[NetMacBytes] = { 255, 255, 255, 255, 255, 255 };
static const unsigned char netEmptyMac[NetMacBytes] = { 0 };
static const unsigned char netEchoPayload[] = "ArcticC e1000";
static const unsigned netBroadcastAddress = 0xffffffffu;
static const BootNetDriver *netDriver;
static unsigned char netMac[NetMacBytes];
static unsigned char netTx[NetFrameCapacity];
static unsigned char netRx[NetFrameCapacity];
static struct NetLease netLease;
static unsigned netDhcpSequence;
static unsigned netPacketId;

static unsigned net_read16(const unsigned char *bytes)
{
    return (unsigned)bytes[0] << 8 | (unsigned)bytes[1];
}

static unsigned net_read32(const unsigned char *bytes)
{
    return net_read16(bytes) << 16 | net_read16(bytes + 2);
}

static void net_write16(unsigned char *bytes, unsigned value)
{
    bytes[0] = (unsigned char)(value >> 8);
    bytes[1] = (unsigned char)value;
}

static void net_write32(unsigned char *bytes, unsigned value)
{
    net_write16(bytes, value >> 16);
    net_write16(bytes + 2, value);
}

static void net_copy(unsigned char *destination, const unsigned char *source, unsigned length)
{
    for (unsigned index = 0; index < length; ++index)
        destination[index] = source[index];
}

static void net_zero(unsigned char *bytes, unsigned length)
{
    for (unsigned index = 0; index < length; ++index)
        bytes[index] = 0;
}

static int net_equal(const unsigned char *left, const unsigned char *right, unsigned length)
{
    for (unsigned index = 0; index < length; ++index)
    {
        if (left[index] != right[index])
            return 0;
    }
    return 1;
}

static unsigned net_checksum_add(unsigned sum, const unsigned char *bytes, unsigned length)
{
    while (length >= 2)
    {
        sum += net_read16(bytes);
        bytes += 2;
        length -= 2;
    }
    if (length)
        sum += (unsigned)bytes[0] << 8;
    return sum;
}

static unsigned net_checksum_finish(unsigned sum)
{
    sum = (sum & 0xffffu) + (sum >> 16);
    sum = (sum & 0xffffu) + (sum >> 16);
    return (~sum) & 0xffffu;
}

static unsigned net_udp_checksum(const unsigned char *ip, const unsigned char *udp, unsigned length)
{
    unsigned sum = net_checksum_add(NetUdpProtocol + length, ip + 12, 8);
    return net_checksum_finish(net_checksum_add(sum, udp, length));
}

static unsigned net_elapsed(unsigned start)
{
    return (boot_get_ticks() - start) & NetTicksMask;
}

static int net_poll(unsigned start, unsigned ticks, unsigned *polls)
{
    if (*polls == NetPollLimit || net_elapsed(start) >= ticks)
        return 0;
    ++*polls;
    __asm__ volatile ("pause");
    return 1;
}

static int net_unicast_address(unsigned address)
{
    unsigned first = address >> 24;
    return first != 0 && first != 127 && first < 224;
}

static int net_peer_is_on_link(unsigned address, unsigned peer, unsigned mask)
{
    unsigned hosts = ~mask;
    unsigned host = peer & hosts;
    return mask && address != peer && net_unicast_address(peer) &&
        ((peer ^ address) & mask) == 0 && (hosts <= 1 || (host && host != hosts));
}

static int net_link_source_valid(const unsigned char *address)
{
    return !(address[0] & 1u) && !net_equal(address, netEmptyMac, NetMacBytes);
}

static int net_frame_valid(unsigned length, unsigned type)
{
    return length >= NetEthernetHeader && net_read16(netRx + 12) == type &&
        net_link_source_valid(netRx + 6) &&
        (net_equal(netRx, netMac, NetMacBytes) || net_equal(netRx, netBroadcastMac, NetMacBytes));
}

static void net_ether_header(unsigned type, const unsigned char *destination)
{
    net_copy(netTx, destination, NetMacBytes);
    net_copy(netTx + 6, netMac, NetMacBytes);
    net_write16(netTx + 12, type);
}

static unsigned char *net_build_ipv4(const unsigned char *destinationMac, unsigned source,
    unsigned destination, unsigned protocol, unsigned payloadLength)
{
    net_ether_header(NetEtherIpv4, destinationMac);

    unsigned char *ip = netTx + NetEthernetHeader;
    net_zero(ip, NetIpv4Header);
    ip[0] = 0x45;
    net_write16(ip + 2, NetIpv4Header + payloadLength);
    net_write16(ip + 4, ++netPacketId);
    net_write16(ip + 6, 0x4000);
    ip[8] = 64;
    ip[9] = (unsigned char)protocol;
    net_write32(ip + 12, source);
    net_write32(ip + 16, destination);
    net_write16(ip + 10, net_checksum_finish(net_checksum_add(0, ip, NetIpv4Header)));
    return ip;
}

/* The caller writes the payload at NetUdpData before submitting the frame. */
static int net_send_udp(const unsigned char *destinationMac, unsigned source, unsigned destination,
    unsigned sourcePort, unsigned destinationPort, unsigned length)
{
    unsigned udpLength = NetUdpHeader + length;
    unsigned char *ip = net_build_ipv4(destinationMac, source, destination, NetUdpProtocol, udpLength);
    unsigned char *udp = ip + NetIpv4Header;

    net_write16(udp, sourcePort);
    net_write16(udp + 2, destinationPort);
    net_write16(udp + 4, udpLength);
    net_write16(udp + 6, 0);
    unsigned checksum = net_udp_checksum(ip, udp, udpLength);
    net_write16(udp + 6, checksum ? checksum : 0xffff);
    return netDriver->send(netTx, NetUdpData + length);
}

static const unsigned char *net_parse_ipv4(unsigned length, unsigned protocol,
    unsigned minimumPayload, unsigned *payloadLength)
{
    if (length < NetEthernetHeader + NetIpv4Header + minimumPayload || !net_frame_valid(length, NetEtherIpv4))
        return 0;

    const unsigned char *ip = netRx + NetEthernetHeader;
    unsigned ipHeader = (ip[0] & 15u) * 4;
    unsigned ipLength = net_read16(ip + 2);
    if (ip[0] >> 4 != 4 || ipHeader < NetIpv4Header || ipLength < ipHeader + minimumPayload ||
        ipLength > length - NetEthernetHeader || ip[9] != protocol || !ip[8] ||
        (net_read16(ip + 6) & 0xbfffu) || net_checksum_finish(net_checksum_add(0, ip, ipHeader)))
        return 0;

    *payloadLength = ipLength - ipHeader;
    return ip + ipHeader;
}

static int net_parse_udp(unsigned length, struct NetDatagram *datagram)
{
    unsigned payloadLength;
    const unsigned char *udp = net_parse_ipv4(length, NetUdpProtocol, NetUdpHeader, &payloadLength);
    if (!udp)
        return 0;

    const unsigned char *ip = netRx + NetEthernetHeader;
    unsigned udpLength = net_read16(udp + 4);
    if (udpLength != payloadLength || (net_read16(udp + 6) && net_udp_checksum(ip, udp, udpLength)))
        return 0;

    datagram->payload = udp + NetUdpHeader;
    datagram->length = udpLength - NetUdpHeader;
    datagram->source = net_read32(ip + 12);
    datagram->destination = net_read32(ip + 16);
    datagram->sourcePort = net_read16(udp);
    datagram->destinationPort = net_read16(udp + 2);
    return 1;
}

static int net_send_dhcp(unsigned transaction, unsigned message, unsigned requested, unsigned server)
{
    unsigned char *payload = netTx + NetUdpData;
    net_zero(payload, NetDhcpRequestBytes);
    payload[0] = 1;
    payload[1] = 1;
    payload[2] = NetMacBytes;
    net_write32(payload + 4, transaction);
    net_write16(payload + 10, 0x8000);
    net_copy(payload + 28, netMac, NetMacBytes);
    net_write32(payload + 236, NetDhcpMagic);

    unsigned char *option = payload + NetDhcpOptions;
    *option++ = NetDhcpOptionMessage;
    *option++ = 1;
    *option++ = (unsigned char)message;
    *option++ = NetDhcpOptionClientId;
    *option++ = NetMacBytes + 1;
    *option++ = 1;
    net_copy(option, netMac, NetMacBytes);
    option += NetMacBytes;
    if (message == NetDhcpRequest)
    {
        *option++ = NetDhcpOptionRequestedIp;
        *option++ = 4;
        net_write32(option, requested);
        option += 4;
        *option++ = NetDhcpOptionServer;
        *option++ = 4;
        net_write32(option, server);
        option += 4;
    }
    *option++ = NetDhcpOptionParameterList;
    *option++ = 3;
    *option++ = NetDhcpOptionMask;
    *option++ = NetDhcpOptionRouter;
    *option++ = NetDhcpOptionDns;
    *option = NetDhcpOptionEnd;
    return net_send_udp(netBroadcastMac, 0, netBroadcastAddress,
        NetDhcpClientPort, NetDhcpServerPort, NetDhcpRequestBytes);
}

static void net_dhcp_addresses(unsigned *addresses, unsigned capacity, unsigned *count,
    const unsigned char *data, unsigned length)
{
    if (length % 4)
        return;
    for (unsigned offset = 0; offset < length && *count < capacity; offset += 4)
    {
        unsigned value = net_read32(data + offset);
        if (!net_unicast_address(value))
            continue;
        unsigned duplicate = 0;
        while (duplicate < *count && addresses[duplicate] != value)
            ++duplicate;
        if (duplicate == *count)
            addresses[(*count)++] = value;
    }
}

static int net_parse_dhcp(unsigned length, unsigned transaction, struct NetDhcpReply *reply)
{
    struct NetDatagram datagram;
    if (!net_parse_udp(length, &datagram) ||
        datagram.sourcePort != NetDhcpServerPort || datagram.destinationPort != NetDhcpClientPort ||
        !net_unicast_address(datagram.source) || datagram.length <= NetDhcpOptions)
        return 0;

    const unsigned char *payload = datagram.payload;
    if (payload[0] != 2 || payload[1] != 1 || payload[2] != NetMacBytes ||
        net_read32(payload + 4) != transaction || net_read32(payload + 236) != NetDhcpMagic ||
        !net_equal(payload + 28, netMac, NetMacBytes))
        return 0;

    reply->address = net_read32(payload + 16);
    if (datagram.destination != netBroadcastAddress && datagram.destination != reply->address)
        return 0;

    reply->server = 0;
    reply->mask = 0;
    reply->leaseSeconds = 0;
    reply->message = 0;
    reply->routerCount = 0;
    reply->dnsCount = 0;
    unsigned index = NetDhcpOptions;
    while (index < datagram.length)
    {
        unsigned kind = payload[index++];
        if (kind == NetDhcpOptionEnd)
            return reply->message != 0 && net_unicast_address(reply->server);
        if (kind == NetDhcpOptionPad)
            continue;
        if (index == datagram.length)
            return 0;
        unsigned size = payload[index++];
        if (size > datagram.length - index)
            return 0;
        if (kind == NetDhcpOptionMessage && size == 1)
            reply->message = payload[index];
        else if (kind == NetDhcpOptionServer && size == 4)
            reply->server = net_read32(payload + index);
        else if (kind == NetDhcpOptionMask && size == 4)
            reply->mask = net_read32(payload + index);
        else if (kind == NetDhcpOptionRouter)
            net_dhcp_addresses(reply->routers, NetDhcpRouters, &reply->routerCount, payload + index, size);
        else if (kind == NetDhcpOptionDns)
            net_dhcp_addresses(reply->dns, NetDnsServers, &reply->dnsCount, payload + index, size);
        else if (kind == NetDhcpOptionLeaseTime && size == 4)
            reply->leaseSeconds = net_read32(payload + index);
        index += size;
    }
    return 0;
}

static int net_dhcp_exchange(unsigned transaction, unsigned message, const struct NetDhcpReply *selected,
    struct NetDhcpReply *reply, void (*serviceWait)(void))
{
    unsigned ticks = 350 + (transaction & 127u);
    for (unsigned attempt = 0; attempt < NetRetries; ++attempt)
    {
        if (!net_send_dhcp(transaction, message, selected ? selected->address : 0, selected ? selected->server : 0))
            continue;
        unsigned start = boot_get_ticks();
        unsigned polls = 0;
        while (net_poll(start, ticks, &polls))
        {
            if (serviceWait)
                serviceWait();
            unsigned length = netDriver->receive(netRx, sizeof(netRx));
            if (!net_parse_dhcp(length, transaction, reply))
                continue;
            if (!selected)
            {
                if (reply->message == NetDhcpOffer && net_unicast_address(reply->address))
                    return 1;
                continue;
            }
            if (reply->server != selected->server)
                continue;
            if (reply->message == NetDhcpNak)
                return 0;
            if (reply->message == NetDhcpAck && reply->address == selected->address && reply->leaseSeconds)
                return 1;
        }
        ticks *= 2;
    }
    return 0;
}

static const unsigned char *net_live_mac(const BootNetDriver *driver)
{
    return driver && driver->mac ? driver->mac() : 0;
}

static void net_forget_driver(const BootNetDriver *driver)
{
    if (driver && netDriver == driver)
    {
        netDriver = 0;
        netLease.address = 0;
    }
}

static int net_request_dhcp(const BootNetDriver *driver, void (*serviceWait)(void))
{
    netLease.address = 0;
    const unsigned char *mac = net_live_mac(driver);
    netDriver = mac ? driver : 0;
    if (!mac)
        return 0;
    net_copy(netMac, mac, NetMacBytes);
    netDhcpSequence += 0x9e3779b9u;
    unsigned transaction = boot_get_ticks() * 0x45d9f3bu ^ net_read32(netMac + 2) ^ netDhcpSequence;

    struct NetDhcpReply offer;
    struct NetDhcpReply ack;
    if (!net_dhcp_exchange(transaction, NetDhcpDiscover, 0, &offer, serviceWait) ||
        !net_dhcp_exchange(transaction, NetDhcpRequest, &offer, &ack, serviceWait))
        return -1;

    unsigned mask = ack.mask ? ack.mask : offer.mask;
    unsigned hosts = ~mask;
    unsigned host = ack.address & hosts;
    if (mask && ((hosts & (hosts + 1u)) || (hosts > 1 && (!host || host == hosts))))
        return -1;
    struct NetLease next = {0};
    next.address = ack.address;
    next.mask = mask;
    const struct NetDhcpReply *routers = ack.routerCount ? &ack : &offer;
    for (unsigned index = 0; index < routers->routerCount; ++index)
    {
        if (net_peer_is_on_link(next.address, routers->routers[index], mask))
        {
            next.router = routers->routers[index];
            break;
        }
    }
    const struct NetDhcpReply *dns = ack.dnsCount ? &ack : &offer;
    for (unsigned index = 0; index < dns->dnsCount; ++index)
        next.dns[index] = dns->dns[index];
    next.start = boot_get_ticks();
    next.ticks = ack.leaseSeconds > NetMaxLeaseTicks / NetTicksPerSecond ?
        NetMaxLeaseTicks : ack.leaseSeconds * NetTicksPerSecond;
    netLease = next;
    return 1;
}

unsigned boot_net_address(void)
{
    if (!netLease.address)
        return 0;

    const unsigned char *mac = net_live_mac(netDriver);
    if (!mac)
        net_forget_driver(netDriver);
    else if (!net_equal(mac, netMac, NetMacBytes) || net_elapsed(netLease.start) >= netLease.ticks)
        netLease.address = 0;
    return netLease.address;
}

static int net_dhcp_on_driver(const BootNetDriver *driver, void (*serviceWait)(void))
{
    if (driver == netDriver || !boot_net_address())
        return net_request_dhcp(driver, serviceWait);

    /* A failed request on another link must leave the current lease usable. */
    const BootNetDriver *previousDriver = netDriver;
    struct NetLease previousLease = netLease;
    unsigned char previousMac[NetMacBytes];
    net_copy(previousMac, netMac, sizeof(previousMac));

    int result = net_request_dhcp(driver, serviceWait);
    if (result <= 0)
    {
        netDriver = previousDriver;
        netLease = previousLease;
        net_copy(netMac, previousMac, sizeof(previousMac));
    }
    return result;
}

int boot_net_dhcp(void)
{
    const BootNetDriver *driver = netDriver;
    if (!net_live_mac(driver))
        driver = boot_net_open_driver();
    return net_dhcp_on_driver(driver, 0);
}

static int net_send_arp(unsigned operation, const unsigned char *destination, unsigned address)
{
    net_ether_header(NetEtherArp, destination);
    unsigned char *arp = netTx + NetEthernetHeader;
    net_write16(arp, 1);
    net_write16(arp + 2, NetEtherIpv4);
    arp[4] = NetMacBytes;
    arp[5] = 4;
    net_write16(arp + 6, operation);
    net_copy(arp + 8, netMac, NetMacBytes);
    net_write32(arp + 14, netLease.address);
    net_copy(arp + 18, operation == NetArpRequest ? netEmptyMac : destination, NetMacBytes);
    net_write32(arp + 24, address);
    return netDriver->send(netTx, NetArpFrameBytes);
}

static int net_process_arp(unsigned length, unsigned peer, unsigned char *resolvedMac)
{
    if (length < NetArpFrameBytes || !net_frame_valid(length, NetEtherArp))
        return 0;
    const unsigned char *arp = netRx + NetEthernetHeader;
    if (net_read16(arp) != 1 || net_read16(arp + 2) != NetEtherIpv4 || arp[4] != NetMacBytes || arp[5] != 4 ||
        !net_equal(netRx + 6, arp + 8, NetMacBytes) || net_read32(arp + 24) != netLease.address)
        return 0;

    unsigned sender = net_read32(arp + 14);
    unsigned operation = net_read16(arp + 6);
    if (operation == NetArpRequest && (!sender ||
        (net_unicast_address(sender) && ((sender ^ netLease.address) & netLease.mask) == 0)))
        net_send_arp(NetArpReply, arp + 8, sender);

    if (operation != NetArpReply || !resolvedMac || sender != peer || !net_equal(arp + 18, netMac, NetMacBytes))
        return 0;
    net_copy(resolvedMac, arp + 8, NetMacBytes);
    return 1;
}

typedef struct NetArpResolution
{
    unsigned sent;
    unsigned sendFailed;
    unsigned rxFrames;
    unsigned rxArp;
    int resolved;
} NetArpResolution;

static NetArpResolution net_resolve_peer(unsigned peer, unsigned char *mac)
{
    NetArpResolution resolution = {0};
    for (unsigned attempt = 0; attempt < NetRetries; ++attempt)
    {
        if (net_send_arp(NetArpRequest, netBroadcastMac, peer))
            ++resolution.sent;
        else
            ++resolution.sendFailed;
        if (!net_live_mac(netDriver))
            break;
        /* A missed link ACK can coexist with a valid ARP reply. */
        unsigned start = boot_get_ticks();
        unsigned polls = 0;
        while (net_poll(start, NetTicksPerSecond, &polls))
        {
            unsigned length = netDriver->receive(netRx, sizeof(netRx));
            if (length)
                ++resolution.rxFrames;
            if (length >= NetEthernetHeader && net_read16(netRx + 12) == NetEtherArp)
                ++resolution.rxArp;
            if (net_process_arp(length, peer, mac))
            {
                resolution.resolved = 1;
                return resolution;
            }
        }
    }
    return resolution;
}

static unsigned net_next_hop(unsigned address, unsigned peer)
{
    if (!address || !netLease.mask || !net_unicast_address(peer) || peer == address)
        return 0;
    if (((peer ^ address) & netLease.mask) == 0)
        return net_peer_is_on_link(address, peer, netLease.mask) ? peer : 0;
    return netLease.router;
}

/* A synchronous UDP exchange is bound to the peer's addresses, transport ports
   and next-hop MAC. The protocol callback checks the application payload. */
static int net_udp_query(const unsigned char *peerMac, unsigned peer, unsigned sourcePort, unsigned destinationPort,
    const unsigned char *payload, unsigned payloadBytes, unsigned ticks,
    int (*process)(const unsigned char *, unsigned, void *), void *context)
{
    unsigned address = boot_net_address();
    if (!address || payloadBytes > NetFrameCapacity - NetUdpData)
        return 0;
    net_copy(netTx + NetUdpData, payload, payloadBytes);
    if (!net_send_udp(peerMac, address, peer, sourcePort, destinationPort, payloadBytes))
        return 0;

    unsigned start = boot_get_ticks();
    unsigned polls = 0;
    while (net_poll(start, ticks, &polls))
    {
        unsigned length = netDriver->receive(netRx, sizeof(netRx));
        struct NetDatagram reply;
        if (net_parse_udp(length, &reply) && net_equal(netRx, netMac, NetMacBytes) &&
            net_equal(netRx + 6, peerMac, NetMacBytes) && reply.source == peer && reply.destination == address &&
            reply.sourcePort == destinationPort && reply.destinationPort == sourcePort)
        {
            int result = process(reply.payload, reply.length, context);
            if (result)
                return result;
        }
        net_process_arp(length, peer, 0);
    }
    return 0;
}

static int net_echo_reply(const unsigned char *payload, unsigned length, void *context)
{
    (void)context;
    return length == sizeof(netEchoPayload) - 1 && net_equal(payload, netEchoPayload, length);
}

int boot_net_echo(unsigned ipv4, unsigned port)
{
    unsigned address = boot_net_address();
    if (!address)
        return 0;
    if (!port || port > 0xffff || !net_peer_is_on_link(address, ipv4, netLease.mask))
        return -1;

    unsigned char peerMac[NetMacBytes];
    if (!net_resolve_peer(ipv4, peerMac).resolved)
        return -1;

    for (unsigned attempt = 0; attempt < NetRetries; ++attempt)
        if (net_udp_query(peerMac, ipv4, NetEchoPort, port, netEchoPayload, sizeof(netEchoPayload) - 1,
                NetTicksPerSecond, net_echo_reply, 0))
            return 1;
    return -1;
}
