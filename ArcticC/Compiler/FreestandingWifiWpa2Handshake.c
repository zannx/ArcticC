/* Initial RSN four-way exchange for PSK with CCMP-128 and a version 2
   EAPOL-Key descriptor. References: hostap src/common/wpa_common.[ch],
   src/rsn_supp/wpa.c, and src/crypto/sha1-prf.c. */
enum
{
    BootWpa2NonceBytes = 32,
    BootWpa2MacBytes = 6,
    BootWpa2KeyBytes = 16,
    BootWpa2ReplayBytes = 8,
    BootWpa2MaxRsnBytes = 257,
    BootWpa2MaxWrappedBytes = 512,

    BootWpa2EapolFixedBytes = 99,
    BootWpa2EapolInfo = 5,
    BootWpa2EapolReplay = 9,
    BootWpa2EapolNonce = 17,
    BootWpa2EapolRsc = 65,
    BootWpa2EapolMic = 81,
    BootWpa2EapolDataLength = 97,

    BootWpa2Message1 = 0x008a,
    BootWpa2Message2 = 0x010a,
    BootWpa2Message3 = 0x13ca,
    BootWpa2Message4 = 0x030a,

    BootWpa2WaitingForM1 = 1,
    BootWpa2WaitingForM3,
    BootWpa2KeysInstalled,
};

static const unsigned char bootWpa2StationRsn[] =
{
    48, 20, 1, 0,
    0, 0x0f, 0xac, 4,
    1, 0, 0, 0x0f, 0xac, 4,
    1, 0, 0, 0x0f, 0xac, 2,
    0, 0,
};

typedef struct BootWpa2Handshake
{
    unsigned stage;
    unsigned apRsnLength;
    unsigned char apRsn[BootWpa2MaxRsnBytes];
    unsigned char ap[BootWpa2MacBytes];
    unsigned char station[BootWpa2MacBytes];
    unsigned char pmk[BootWpa2PmkBytes];
    unsigned char snonce[BootWpa2NonceBytes];
    unsigned char anonce[BootWpa2NonceBytes];
    unsigned char replay[BootWpa2ReplayBytes];
    unsigned char kck[BootWpa2KeyBytes];
    unsigned char kek[BootWpa2KeyBytes];
    unsigned char tk[BootWpa2KeyBytes];
    unsigned char message3Id[BootWpa2KeyBytes];
} BootWpa2Handshake;

/* The callback must install both keys together or discard them on failure.
   The caller keeps data blocked until it has successfully sent message 4. */
typedef int (*BootWpa2InstallKeys)(void *context, const unsigned char *tk,
    const BootWpa2Gtk *gtk, const unsigned char *receiveSequenceCounter);

static void boot_wpa2_copy(unsigned char *dst, const unsigned char *src, unsigned length)
{
    for (unsigned index = 0; index < length; ++index)
        dst[index] = src[index];
}

static int boot_wpa2_compare(const unsigned char *left, const unsigned char *right, unsigned length)
{
    for (unsigned index = 0; index < length; ++index)
    {
        int difference = (int)left[index] - right[index];
        if (difference != 0)
            return difference;
    }
    return 0;
}

static int boot_wpa2_match_mic(const unsigned char *left, const unsigned char *right)
{
    unsigned difference = 0;
    for (unsigned index = 0; index < BootWpa2KeyBytes; ++index)
        difference |= left[index] ^ right[index];
    return difference == 0;
}

static unsigned boot_wpa2_read_be16(const unsigned char *bytes)
{
    return (unsigned)bytes[0] << 8 | bytes[1];
}

static void boot_wpa2_write_be16(unsigned char *bytes, unsigned value)
{
    bytes[0] = (unsigned char)(value >> 8);
    bytes[1] = (unsigned char)value;
}

static void boot_wpa2_order_pair(unsigned char *out, const unsigned char *a, const unsigned char *b, unsigned length)
{
    if (boot_wpa2_compare(a, b, length) > 0)
    {
        const unsigned char *first = a;
        a = b;
        b = first;
    }
    boot_wpa2_copy(out, a, length);
    boot_wpa2_copy(out + length, b, length);
}

static void boot_wpa2_make_ptk(BootWpa2Handshake *handshake)
{
    static const unsigned char label[] = "Pairwise key expansion";
    unsigned char input[sizeof(label) + 2 * BootWpa2MacBytes + 2 * BootWpa2NonceBytes + 1];
    unsigned char ptk[3 * BootWpa2KeyBytes];
    boot_wpa2_copy(input, label, sizeof(label));
    boot_wpa2_order_pair(input + sizeof(label), handshake->ap, handshake->station, BootWpa2MacBytes);
    boot_wpa2_order_pair(input + sizeof(label) + 2 * BootWpa2MacBytes,
        handshake->anonce, handshake->snonce, BootWpa2NonceBytes);

    BootWpa2Hmac hmac;
    boot_wpa2_hmac_prepare(&hmac, handshake->pmk, sizeof(handshake->pmk));
    for (unsigned offset = 0; offset < sizeof(ptk); offset += BootWpa2Sha1Bytes)
    {
        unsigned char digest[BootWpa2Sha1Bytes];
        input[sizeof(input) - 1] = (unsigned char)(offset / sizeof(digest));
        boot_wpa2_hmac(&hmac, input, sizeof(input), digest);
        unsigned count = sizeof(ptk) - offset;
        boot_wpa2_copy(ptk + offset, digest, count < sizeof(digest) ? count : sizeof(digest));
        boot_wpa2_clear(digest, sizeof(digest));
    }

    boot_wpa2_copy(handshake->kck, ptk, BootWpa2KeyBytes);
    boot_wpa2_copy(handshake->kek, ptk + BootWpa2KeyBytes, BootWpa2KeyBytes);
    boot_wpa2_copy(handshake->tk, ptk + 2 * BootWpa2KeyBytes, BootWpa2KeyBytes);
    boot_wpa2_clear(ptk, sizeof(ptk));
    boot_wpa2_clear(&hmac, sizeof(hmac));
    boot_wpa2_clear(handshake->pmk, sizeof(handshake->pmk));
}

/* The caller supplies a new cryptographically random SNonce for every new
   attempt and the entire AP RSN element from its selected BSS snapshot. */
static int boot_wpa2_handshake_begin(BootWpa2Handshake *handshake, const unsigned char *pmk,
    const unsigned char *station, const unsigned char *ap, const unsigned char *snonce,
    const unsigned char *apRsn, unsigned apRsnLength)
{
    if (handshake == 0)
        return 0;
    boot_wpa2_clear(handshake, sizeof(*handshake));
    if (pmk == 0 || station == 0 || ap == 0 || snonce == 0 || apRsn == 0 ||
        apRsnLength < 4 || apRsnLength > sizeof(handshake->apRsn) ||
        apRsn[0] != 48 || (unsigned)apRsn[1] != apRsnLength - 2)
        return 0;

    BootWifiSecurity security;
    if (!boot_wifi_beacon_read_rsn(apRsn + 2, apRsnLength - 2, &security) || security != BootWifiWpa2Personal)
        return 0;

    handshake->stage = BootWpa2WaitingForM1;
    handshake->apRsnLength = apRsnLength;
    boot_wpa2_copy(handshake->apRsn, apRsn, apRsnLength);
    boot_wpa2_copy(handshake->ap, ap, BootWpa2MacBytes);
    boot_wpa2_copy(handshake->station, station, BootWpa2MacBytes);
    boot_wpa2_copy(handshake->pmk, pmk, BootWpa2PmkBytes);
    boot_wpa2_copy(handshake->snonce, snonce, BootWpa2NonceBytes);
    return 1;
}

static void boot_wpa2_eapol_mic(const unsigned char *kck, const unsigned char *frame,
    unsigned length, unsigned char *mic)
{
    BootWpa2Hmac hmac;
    unsigned char digest[BootWpa2Sha1Bytes];
    boot_wpa2_hmac_prepare(&hmac, kck, BootWpa2KeyBytes);
    boot_wpa2_hmac(&hmac, frame, length, digest);
    boot_wpa2_copy(mic, digest, BootWpa2KeyBytes);
    boot_wpa2_clear(digest, sizeof(digest));
    boot_wpa2_clear(&hmac, sizeof(hmac));
}

static unsigned boot_wpa2_handshake_reply(const BootWpa2Handshake *handshake, unsigned version,
    unsigned message, unsigned char *reply)
{
    unsigned dataLength = message == BootWpa2Message2 ? sizeof(bootWpa2StationRsn) : 0;
    unsigned length = BootWpa2EapolFixedBytes + dataLength;
    for (unsigned index = 0; index < length; ++index)
        reply[index] = 0;
    reply[0] = (unsigned char)version;
    reply[1] = 3; /* EAPOL-Key */
    boot_wpa2_write_be16(reply + 2, length - 4);
    reply[4] = 2; /* RSN */
    boot_wpa2_write_be16(reply + BootWpa2EapolInfo, message);
    boot_wpa2_copy(reply + BootWpa2EapolReplay, handshake->replay, sizeof(handshake->replay));
    if (dataLength != 0)
    {
        boot_wpa2_copy(reply + BootWpa2EapolNonce, handshake->snonce, sizeof(handshake->snonce));
        boot_wpa2_write_be16(reply + BootWpa2EapolDataLength, dataLength);
        boot_wpa2_copy(reply + BootWpa2EapolFixedBytes, bootWpa2StationRsn, dataLength);
    }
    boot_wpa2_eapol_mic(handshake->kck, reply, length, reply + BootWpa2EapolMic);
    return length;
}

static int boot_wpa2_has_ap_rsn(const BootWpa2Handshake *handshake, const unsigned char *data, unsigned length)
{
    int matched = 0;
    while (length >= 2 && (data[0] != 0xdd || data[1] != 0))
    {
        unsigned elementLength = (unsigned)data[1] + 2;
        if (elementLength > length)
            return 0;
        if (data[0] == 48)
        {
            if (matched || elementLength != handshake->apRsnLength ||
                boot_wpa2_compare(data, handshake->apRsn, elementLength) != 0)
                return 0;
            matched = 1;
        }
        data += elementLength;
        length -= elementLength;
    }
    return matched;
}

static int boot_wpa2_install_m3(BootWpa2Handshake *handshake, const unsigned char *frame,
    unsigned length, BootWpa2InstallKeys install, void *context)
{
    unsigned char plain[BootWpa2MaxWrappedBytes - 8];
    BootWpa2Gtk gtk;
    unsigned plainLength = boot_wpa2_unwrap_key_data(handshake->kek, frame + BootWpa2EapolFixedBytes,
        length - BootWpa2EapolFixedBytes, plain, sizeof(plain));
    int valid = plainLength != 0 && boot_wpa2_has_ap_rsn(handshake, plain, plainLength) &&
        boot_wpa2_find_gtk(plain, plainLength, &gtk);
    int installed = valid && install(context, handshake->tk, &gtk, frame + BootWpa2EapolRsc);
    boot_wpa2_clear(&gtk, sizeof(gtk));
    boot_wpa2_clear(plain, sizeof(plain));
    if (!valid)
        return 0;
    if (!installed)
    {
        boot_wpa2_clear(handshake, sizeof(*handshake));
        return 0;
    }
    boot_wpa2_clear(handshake->kek, sizeof(handshake->kek));
    boot_wpa2_clear(handshake->tk, sizeof(handshake->tk));
    handshake->stage = BootWpa2KeysInstalled;
    return 1;
}

/* Feed an EAPOL PDU from the associated AP, without link-layer padding.
   Returns the length of the reply, or zero. The buffers must not overlap. */
static unsigned boot_wpa2_handshake_receive(BootWpa2Handshake *handshake,
    const unsigned char *sender, const unsigned char *frame, unsigned length,
    unsigned char *reply, unsigned replyCapacity, BootWpa2InstallKeys install, void *context)
{
    if (handshake == 0 || handshake->stage == 0 || frame == 0 || reply == 0 || sender == 0 ||
        boot_wpa2_compare(sender, handshake->ap, BootWpa2MacBytes) != 0 ||
        length < BootWpa2EapolFixedBytes || length > BootWpa2EapolFixedBytes + BootWpa2MaxWrappedBytes ||
        (frame[0] != 1 && frame[0] != 2) || frame[1] != 3 || frame[4] != 2 ||
        boot_wpa2_read_be16(frame + 2) != length - 4 ||
        boot_wpa2_read_be16(frame + BootWpa2EapolDataLength) != length - BootWpa2EapolFixedBytes ||
        boot_wpa2_read_be16(frame + BootWpa2EapolInfo + 2) != BootWpa2KeyBytes)
        return 0;

    const unsigned char *nonce = frame + BootWpa2EapolNonce;
    const unsigned char *replay = frame + BootWpa2EapolReplay;
    int replayOrder = boot_wpa2_compare(replay, handshake->replay, sizeof(handshake->replay));
    unsigned message = boot_wpa2_read_be16(frame + BootWpa2EapolInfo);
    if (message == BootWpa2Message1)
    {
        if (handshake->stage == BootWpa2KeysInstalled ||
            replyCapacity < BootWpa2EapolFixedBytes + sizeof(bootWpa2StationRsn))
            return 0;
        if (handshake->stage == BootWpa2WaitingForM1)
        {
            static const unsigned char emptyNonce[BootWpa2NonceBytes];
            if (boot_wpa2_compare(nonce, emptyNonce, sizeof(emptyNonce)) == 0)
                return 0;
            boot_wpa2_copy(handshake->anonce, nonce, sizeof(handshake->anonce));
            boot_wpa2_make_ptk(handshake);
            handshake->stage = BootWpa2WaitingForM3;
        }
        else if (replayOrder < 0 || boot_wpa2_compare(nonce, handshake->anonce, sizeof(handshake->anonce)) != 0)
            return 0;
        boot_wpa2_copy(handshake->replay, replay, sizeof(handshake->replay));
        return boot_wpa2_handshake_reply(handshake, frame[0], BootWpa2Message2, reply);
    }

    if (message != BootWpa2Message3 || handshake->stage == BootWpa2WaitingForM1 ||
        replyCapacity < BootWpa2EapolFixedBytes || replayOrder < 0 ||
        (handshake->stage == BootWpa2WaitingForM3 && (replayOrder == 0 || install == 0)) ||
        boot_wpa2_compare(nonce, handshake->anonce, sizeof(handshake->anonce)) != 0)
        return 0;

    unsigned char authenticated[BootWpa2EapolFixedBytes + BootWpa2MaxWrappedBytes];
    unsigned char packetMic[BootWpa2KeyBytes];
    boot_wpa2_copy(authenticated, frame, length);
    boot_wpa2_clear(authenticated + BootWpa2EapolMic, sizeof(packetMic));
    boot_wpa2_eapol_mic(handshake->kck, authenticated, length, packetMic);
    if (!boot_wpa2_match_mic(packetMic, frame + BootWpa2EapolMic))
        return 0;

    /* A retry may advance the replay counter and report a newer group
       receive sequence. Neither can reset a key that's already installed. */
    boot_wpa2_clear(authenticated + BootWpa2EapolReplay, sizeof(handshake->replay));
    boot_wpa2_clear(authenticated + BootWpa2EapolRsc, BootWpa2ReplayBytes);
    boot_wpa2_eapol_mic(handshake->kck, authenticated, length, packetMic);
    if (handshake->stage == BootWpa2KeysInstalled)
    {
        if (!boot_wpa2_match_mic(packetMic, handshake->message3Id))
            return 0;
    }
    else
    {
        if (!boot_wpa2_install_m3(handshake, frame, length, install, context))
            return 0;
        boot_wpa2_copy(handshake->message3Id, packetMic, sizeof(packetMic));
    }
    boot_wpa2_copy(handshake->replay, replay, sizeof(handshake->replay));
    return boot_wpa2_handshake_reply(handshake, frame[0], BootWpa2Message4, reply);
}
