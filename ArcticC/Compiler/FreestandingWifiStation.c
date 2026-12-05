/* A legacy 2.4 GHz infrastructure station. The transport supplies complete
   MPDUs without FCS, hardware ACKs, timing, and a cryptographic nonce. */
enum
{
    StationMacBytes = 6,
    StationHeaderBytes = 24,
    StationSnapBytes = 8,
    StationEtherHeaderBytes = 14,
    StationMaxEtherBytes = 1514,
    StationMaxFrameBytes = 1600,
    StationScanMilliseconds = 130,
    StationResponseMilliseconds = 500,
    StationKeyMilliseconds = 3000,
};

static const unsigned char stationRates[] = {2, 4, 11, 22, 12, 18, 24, 36, 48, 72, 96, 108};
static const unsigned char stationSnap[] = {0xaa, 0xaa, 3, 0, 0, 0};

typedef struct BootWifiStationTarget
{
    BootWifiSsid ssid;
    BootWifiSecurity security;
    unsigned char bssid[StationMacBytes];
    unsigned channel;
    unsigned capabilities;
    unsigned rates;
    unsigned basicRates;
    unsigned rsnLength;
    unsigned char rsn[BootWpa2MaxRsnBytes];
} BootWifiStationTarget;

typedef struct BootWifiStationIo
{
    void *context;
    /* Configure a channel before receive. Joining also requires that
       the channel is permitted for transmission, not only listening. */
    int (*channel)(void *context, unsigned channel, int permitTransmit);
    /* A null BSSID releases the current association. */
    int (*setBss)(void *context, const unsigned char *bssid, unsigned associationId);
    /* Return success only when a submitted unicast frame was ACKed. */
    int (*transmit)(void *context, const unsigned char *frame, unsigned length, unsigned rate);
    int (*receive)(void *context, unsigned char *frame, unsigned capacity);
    void (*waitMillisecond)(void *context);
    int (*random)(void *context, unsigned char *out, unsigned length);
} BootWifiStationIo;

typedef struct BootWifiStationLink
{
    unsigned sequence;
    unsigned basicRate;
    unsigned associationId;
    int ready;
    int encrypted;
    unsigned char mac[StationMacBytes];
    unsigned char bssid[StationMacBytes];
    BootWpa2Handshake handshake;
    BootCcmpKey pairwise;
    BootCcmpKey group;
} BootWifiStationLink;

typedef enum BootWifiJoinPhase
{
    BootWifiJoinTarget,
    BootWifiJoinChannel,
    BootWifiJoinConfigureBss,
    BootWifiJoinAuthTx,
    BootWifiJoinAuthResponse,
    BootWifiJoinAssocTx,
    BootWifiJoinAssocResponse,
    BootWifiJoinSetAid,
    BootWifiJoinNonce,
    BootWifiJoinKeyM1,
    BootWifiJoinKeyM2Tx,
    BootWifiJoinKeyM3,
    BootWifiJoinKeyM4Tx,
    BootWifiJoinComplete,
} BootWifiJoinPhase;

typedef struct BootWifiJoinTrace
{
    BootWifiJoinPhase phase;
    unsigned responseStatus;
} BootWifiJoinTrace;

static void station_write_le16(unsigned char *out, unsigned value)
{
    out[0] = (unsigned char)value;
    out[1] = (unsigned char)(value >> 8);
}

static int station_rates(BootWifiStationTarget *target, const unsigned char *rates, unsigned count)
{
    if (count == 0)
        return 0;
    for (unsigned index = 0; index < count; ++index)
    {
        unsigned value = rates[index] & 127;
        unsigned bit = 0;
        while (bit < sizeof(stationRates) && stationRates[bit] != value)
            ++bit;
        if (bit < sizeof(stationRates))
        {
            target->rates |= 1u << bit;
            if (rates[index] & 128)
                target->basicRates |= 1u << bit;
        }
        else if (rates[index] & 128)
            return 0; /* The AP requires a rate or a feature that this station lacks. */
    }
    return 1;
}

static int station_read_target(const unsigned char *frame, unsigned length, unsigned channel, BootWifiStationTarget *target)
{
    BootWifiBeacon beacon = {0};
    if (!boot_wifi_parse_beacon(frame, length, &beacon) || beacon.ssid.length == 0 ||
        (beacon.channel != 0 && beacon.channel != channel) || (beacon.bssid[0] & 1))
        return 0;

    unsigned capabilities = boot_wifi_beacon_read_u16(frame + 34);
    if ((capabilities & 3) != 1)
        return 0; /* Infrastructure BSS only. */
    static const unsigned char empty[BootWifiSsidBytes];
    if (boot_wpa2_compare(beacon.ssid.bytes, empty, beacon.ssid.length) == 0 ||
        boot_wpa2_compare(beacon.bssid, empty, StationMacBytes) == 0)
        return 0;

    target->ssid = beacon.ssid;
    target->security = beacon.security;
    target->channel = channel;
    target->capabilities = capabilities;
    target->rates = 0;
    target->basicRates = 0;
    target->rsnLength = 0;
    boot_wpa2_copy(target->bssid, beacon.bssid, StationMacBytes);
    int haveRates = 0;
    for (unsigned offset = 36; offset < length;)
    {
        unsigned type = frame[offset];
        unsigned size = frame[offset + 1];
        if (type == 1)
        {
            if (haveRates || size > 8 || !station_rates(target, frame + offset + 2, size))
                return 0;
            haveRates = 1;
        }
        if (type == 50 && !station_rates(target, frame + offset + 2, size))
            return 0;
        if (type == 48)
        {
            target->rsnLength = size + 2;
            boot_wpa2_copy(target->rsn, frame + offset, target->rsnLength);
        }
        offset += size + 2;
    }
    return haveRates && target->basicRates != 0;
}

/* Passive scanning only. A card supplies the locally allowed channel mask. */
static int boot_wifi_station_scan(const BootWifiStationIo *io, unsigned channelMask,
    BootWifiStationTarget *targets, unsigned capacity)
{
    if (!io || !io->channel || !io->receive || !io->waitMillisecond || !targets || capacity == 0)
        return -1;
    unsigned count = 0;
    for (unsigned channel = 1; channel <= 13 && count < capacity; ++channel)
    {
        if ((channelMask & (1u << (channel - 1))) == 0)
            continue;
        if (!io->channel(io->context, channel, 0))
            return -1;
        for (unsigned poll = 0; poll < StationScanMilliseconds && count < capacity; ++poll)
        {
            unsigned char frame[StationMaxFrameBytes];
            int length = io->receive(io->context, frame, sizeof(frame));
            if (length < 0 || (unsigned)length > sizeof(frame))
                return -1;

            BootWifiStationTarget *entry = targets + count;
            if (length != 0 && station_read_target(frame, (unsigned)length, channel, entry))
            {
                unsigned index = 0;
                while (index < count && boot_wpa2_compare(targets[index].bssid, entry->bssid, StationMacBytes) != 0)
                    ++index;
                if (index == count)
                    ++count;
            }
            io->waitMillisecond(io->context);
        }
    }
    return (int)count;
}

static void station_header(BootWifiStationLink *link, unsigned char *frame, unsigned flags,
    const unsigned char *destination)
{
    station_write_le16(frame, flags);
    station_write_le16(frame + 2, 0);
    boot_wpa2_copy(frame + 4, link->bssid, StationMacBytes);
    boot_wpa2_copy(frame + 10, link->mac, StationMacBytes);
    boot_wpa2_copy(frame + 16, destination, StationMacBytes);
    station_write_le16(frame + 22, (link->sequence++ & 4095) << 4);
}

static unsigned station_authenticate(BootWifiStationLink *link, unsigned char *frame)
{
    station_header(link, frame, 0xb0, link->bssid);
    station_write_le16(frame + 24, 0); /* Open System before the RSN exchange. */
    station_write_le16(frame + 26, 1);
    station_write_le16(frame + 28, 0);
    return 30;
}

static unsigned station_associate(BootWifiStationLink *link, const BootWifiStationTarget *target, unsigned char *frame)
{
    station_header(link, frame, 0, link->bssid);
    unsigned capabilities = 1 | (target->capabilities & 0x0420);
    if (link->encrypted)
        capabilities |= 16;
    station_write_le16(frame + 24, capabilities);
    station_write_le16(frame + 26, 1); /* One beacon interval. */
    frame[28] = 0;
    frame[29] = (unsigned char)target->ssid.length;
    boot_wpa2_copy(frame + 30, target->ssid.bytes, target->ssid.length);
    unsigned end = 30 + target->ssid.length;

    unsigned char rates[sizeof(stationRates)];
    unsigned count = 0;
    for (unsigned index = 0; index < sizeof(stationRates); ++index)
        if (target->rates & (1u << index))
            rates[count++] = stationRates[index] | ((target->basicRates & (1u << index)) ? 128 : 0);
    unsigned first = count < 8 ? count : 8;
    frame[end++] = 1;
    frame[end++] = (unsigned char)first;
    boot_wpa2_copy(frame + end, rates, first);
    end += first;
    if (first < count)
    {
        frame[end++] = 50;
        frame[end++] = (unsigned char)(count - first);
        boot_wpa2_copy(frame + end, rates + first, count - first);
        end += count - first;
    }
    if (link->encrypted)
    {
        boot_wpa2_copy(frame + end, bootWpa2StationRsn, sizeof(bootWpa2StationRsn));
        end += sizeof(bootWpa2StationRsn);
    }
    return end;
}

static int station_await_management(const BootWifiStationIo *io, BootWifiStationLink *link, unsigned subtype,
    BootWifiJoinTrace *trace)
{
    for (unsigned poll = 0; poll < StationResponseMilliseconds; ++poll)
    {
        unsigned char frame[StationMaxFrameBytes];
        int length = io->receive(io->context, frame, sizeof(frame));
        if (length < 0 || (unsigned)length > sizeof(frame))
            return 0;
        if (length >= 30 && frame[0] == subtype && (frame[1] & 0xc7) == 0 && (frame[22] & 15) == 0 &&
            boot_wpa2_compare(frame + 4, link->mac, StationMacBytes) == 0 &&
            boot_wpa2_compare(frame + 10, link->bssid, StationMacBytes) == 0 &&
            boot_wpa2_compare(frame + 16, link->bssid, StationMacBytes) == 0)
        {
            if (subtype == 0xb0)
            {
                if (boot_wifi_beacon_read_u16(frame + 24) == 0 && boot_wifi_beacon_read_u16(frame + 26) == 2)
                {
                    trace->responseStatus = boot_wifi_beacon_read_u16(frame + 28);
                    return trace->responseStatus == 0;
                }
            }
            else
            {
                unsigned aid = boot_wifi_beacon_read_u16(frame + 28) & 0x3fff;
                trace->responseStatus = boot_wifi_beacon_read_u16(frame + 26);
                if (trace->responseStatus != 0 || aid == 0 || aid > 2007)
                    return 0;
                link->associationId = aid;
                return 1;
            }
        }
        io->waitMillisecond(io->context);
    }
    return 0;
}

static void station_snap_header(unsigned char *out, unsigned ethertype)
{
    boot_wpa2_copy(out, stationSnap, sizeof(stationSnap));
    boot_wpa2_write_be16(out + sizeof(stationSnap), ethertype);
}

static int station_incoming(const BootWifiStationLink *link, const unsigned char *frame, unsigned length)
{
    return length >= StationHeaderBytes && frame[0] == 8 && (frame[1] & 0x87) == 2 && (frame[22] & 15) == 0 &&
        boot_wpa2_compare(frame + 10, link->bssid, StationMacBytes) == 0 &&
        ((frame[4] & 1) || boot_wpa2_compare(frame + 4, link->mac, StationMacBytes) == 0);
}

static int station_install_keys(void *context, const unsigned char *tk, const BootWpa2Gtk *gtk, const unsigned char *rsc)
{
    BootWifiStationLink *link = context;
    if (!boot_ccmp_install(&link->pairwise, tk, 0, 0, link->mac, link->bssid, 0) ||
        !boot_ccmp_install(&link->group, gtk->key, gtk->index, 1, link->mac, link->bssid, rsc))
    {
        boot_ccmp_clear(&link->pairwise);
        boot_ccmp_clear(&link->group);
        return 0;
    }
    return 1;
}

static int station_consume_eapol(const BootWifiStationIo *io, BootWifiStationLink *link,
    const unsigned char *frame, unsigned length, BootWifiJoinTrace *trace)
{
    enum { Header = StationHeaderBytes + StationSnapBytes };
    if (length < Header || !station_incoming(link, frame, length) || (frame[1] & 64) ||
        boot_wpa2_compare(frame + 4, link->mac, StationMacBytes) != 0 ||
        boot_wpa2_compare(frame + 16, link->bssid, StationMacBytes) != 0 ||
        boot_wpa2_compare(frame + StationHeaderBytes, stationSnap, sizeof(stationSnap)) != 0 ||
        boot_wpa2_read_be16(frame + Header - 2) != 0x888e)
        return 0;

    unsigned char reply[Header + BootWpa2EapolFixedBytes + sizeof(bootWpa2StationRsn)];
    unsigned written = boot_wpa2_handshake_receive(&link->handshake, frame + 10, frame + Header,
        length - Header, reply + Header, sizeof(reply) - Header, station_install_keys, link);
    if (written == 0)
        return 0;
    int keysInstalled = link->handshake.stage == BootWpa2KeysInstalled;
    if (trace)
        trace->phase = keysInstalled ? BootWifiJoinKeyM4Tx : BootWifiJoinKeyM2Tx;
    station_header(link, reply, 0x0108, link->bssid);
    station_snap_header(reply + StationHeaderBytes, 0x888e);
    if (!io->transmit(io->context, reply, written + Header, link->basicRate))
        return -1;
    if (trace && !keysInstalled)
        trace->phase = BootWifiJoinKeyM3;
    return keysInstalled;
}

static int station_exchange_keys(const BootWifiStationIo *io, BootWifiStationLink *link,
    const BootWifiStationTarget *target, const unsigned char *pmk, BootWifiJoinTrace *trace)
{
    trace->phase = BootWifiJoinNonce;
    unsigned char nonce[BootWpa2NonceBytes];
    if (!io->random || !io->random(io->context, nonce, sizeof(nonce)) ||
        !boot_wpa2_handshake_begin(&link->handshake, pmk, link->mac, link->bssid, nonce, target->rsn, target->rsnLength))
    {
        boot_wpa2_clear(nonce, sizeof(nonce));
        return 0;
    }
    boot_wpa2_clear(nonce, sizeof(nonce));
    trace->phase = BootWifiJoinKeyM1;
    for (unsigned poll = 0; poll < StationKeyMilliseconds; ++poll)
    {
        unsigned char incoming[StationMaxFrameBytes];
        int length = io->receive(io->context, incoming, sizeof(incoming));
        if (length < 0 || (unsigned)length > sizeof(incoming))
            break;
        int status = station_consume_eapol(io, link, incoming, (unsigned)length, trace);
        if (status != 0)
            return status > 0;
        io->waitMillisecond(io->context);
    }
    return 0;
}

static void boot_wifi_station_disconnect(const BootWifiStationIo *io, BootWifiStationLink *link)
{
    io->setBss(io->context, 0, 0);
    boot_wpa2_clear(link, sizeof(*link));
}

static int boot_wifi_station_connect(const BootWifiStationIo *io, BootWifiStationLink *link,
    const unsigned char *mac, const BootWifiStationTarget *target, const unsigned char *pmk, BootWifiJoinTrace *trace)
{
    *trace = (BootWifiJoinTrace){.phase = BootWifiJoinTarget, .responseStatus = ~0u};
    if (!io || !io->channel || !io->setBss || !io->transmit || !io->receive || !io->waitMillisecond ||
        !link || !mac || !target || target->channel < 1 || target->channel > 13 ||
        target->basicRates == 0 || (target->basicRates & ~target->rates) != 0 ||
        target->rates >= (1u << sizeof(stationRates)) || target->ssid.length == 0 ||
        target->ssid.length > BootWifiSsidBytes || (target->security != BootWifiOpen &&
            (target->security != BootWifiWpa2Personal || !pmk || !io->random)))
        return 0;
    boot_wpa2_clear(link, sizeof(*link));
    link->encrypted = target->security == BootWifiWpa2Personal;
    boot_wpa2_copy(link->mac, mac, StationMacBytes);
    boot_wpa2_copy(link->bssid, target->bssid, StationMacBytes);
    for (unsigned index = 0; index < sizeof(stationRates); ++index)
        if ((target->basicRates & (1u << index)) && (link->basicRate == 0 || stationRates[index] < link->basicRate))
            link->basicRate = stationRates[index];

    unsigned char request[128];
    trace->phase = BootWifiJoinChannel;
    if (!io->channel(io->context, target->channel, 1))
        goto failed;
    trace->phase = BootWifiJoinConfigureBss;
    if (!io->setBss(io->context, link->bssid, 0))
        goto failed;
    trace->phase = BootWifiJoinAuthTx;
    if (!io->transmit(io->context, request, station_authenticate(link, request), link->basicRate))
        goto failed;
    trace->phase = BootWifiJoinAuthResponse;
    if (!station_await_management(io, link, 0xb0, trace))
        goto failed;
    trace->responseStatus = ~0u;
    trace->phase = BootWifiJoinAssocTx;
    if (!io->transmit(io->context, request, station_associate(link, target, request), link->basicRate))
        goto failed;
    trace->phase = BootWifiJoinAssocResponse;
    if (!station_await_management(io, link, 0x10, trace))
        goto failed;
    trace->responseStatus = ~0u;
    trace->phase = BootWifiJoinSetAid;
    if (!io->setBss(io->context, link->bssid, link->associationId) ||
        (link->encrypted && !station_exchange_keys(io, link, target, pmk, trace)))
        goto failed;
    link->ready = 1;
    trace->phase = BootWifiJoinComplete;
    return 1;

failed:
    boot_wifi_station_disconnect(io, link);
    return 0;
}

static int boot_wifi_station_send(const BootWifiStationIo *io, BootWifiStationLink *link,
    const unsigned char *ethernet, unsigned length)
{
    if (!io || !io->transmit || !link || !link->ready || !ethernet || length < StationEtherHeaderBytes ||
        length > StationMaxEtherBytes || boot_wpa2_compare(ethernet + 6, link->mac, StationMacBytes) != 0)
        return 0;
    unsigned type = boot_wpa2_read_be16(ethernet + 12);
    if (type < 0x0600 || type == 0x888e)
        return 0;
    enum { Header = StationHeaderBytes + StationSnapBytes };
    unsigned char frame[StationMaxFrameBytes];
    station_header(link, frame, 0x0108, ethernet);
    station_snap_header(frame + StationHeaderBytes, type);
    boot_wpa2_copy(frame + Header, ethernet + StationEtherHeaderBytes, length - StationEtherHeaderBytes);
    unsigned written = Header + length - StationEtherHeaderBytes;
    if (!link->encrypted)
        return io->transmit(io->context, frame, written, link->basicRate);
    unsigned char encrypted[StationMaxFrameBytes];
    written = boot_ccmp_protect(&link->pairwise, frame, written, encrypted, sizeof(encrypted));
    return written != 0 && io->transmit(io->context, encrypted, written, link->basicRate);
}

static unsigned boot_wifi_station_receive(const BootWifiStationIo *io, BootWifiStationLink *link,
    unsigned char *ethernet, unsigned capacity)
{
    if (!io || !io->receive || !link || !link->ready || !ethernet || capacity < StationEtherHeaderBytes)
        return 0;
    unsigned char frame[StationMaxFrameBytes];
    int received = io->receive(io->context, frame, sizeof(frame));
    if (received <= 0 || (unsigned)received > sizeof(frame) || !station_incoming(link, frame, (unsigned)received))
        return 0;
    int protectedFrame = (frame[1] & 64) != 0;
    if (link->encrypted && !protectedFrame && io->transmit)
        station_consume_eapol(io, link, frame, (unsigned)received, 0);
    if (protectedFrame != link->encrypted)
        return 0;

    unsigned length = (unsigned)received;
    unsigned char clear[StationMaxFrameBytes];
    const unsigned char *plain = frame;
    if (link->encrypted)
    {
        BootCcmpKey *key = (frame[4] & 1) ? &link->group : &link->pairwise;
        length = boot_ccmp_unprotect(key, frame, length, clear, sizeof(clear));
        plain = clear;
    }
    unsigned remove = StationHeaderBytes + StationSnapBytes - StationEtherHeaderBytes;
    if (length < StationHeaderBytes + StationSnapBytes || length - remove > capacity ||
        length - remove > StationMaxEtherBytes || boot_wpa2_compare(plain + StationHeaderBytes, stationSnap, sizeof(stationSnap)) != 0)
        return 0;
    unsigned type = boot_wpa2_read_be16(plain + StationHeaderBytes + sizeof(stationSnap));
    if (type < 0x0600 || type == 0x888e)
        return 0;
    boot_wpa2_copy(ethernet, plain + 4, StationMacBytes);
    boot_wpa2_copy(ethernet + 6, plain + 16, StationMacBytes);
    boot_wpa2_copy(ethernet + 12, plain + StationHeaderBytes + sizeof(stationSnap), length - remove - 12);
    return length - remove;
}
