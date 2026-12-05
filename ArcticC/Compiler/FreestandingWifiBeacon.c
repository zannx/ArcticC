typedef struct BootWifiBeacon
{
    BootWifiSsid ssid;
    unsigned char bssid[6];
    unsigned channel;
    BootWifiSecurity security;
} BootWifiBeacon;

static unsigned boot_wifi_beacon_read_u16(const unsigned char *data)
{
    return (unsigned)data[0] | ((unsigned)data[1] << 8);
}

static int boot_wifi_beacon_is_rsn_suite(const unsigned char *suite, unsigned type)
{
    return suite[0] == 0x00 && suite[1] == 0x0F && suite[2] == 0xAC && suite[3] == type;
}

static int boot_wifi_beacon_read_suite_list(
    const unsigned char **data, unsigned *length, unsigned type, int *matched)
{
    if (*length < 2)
    {
        return 0;
    }

    unsigned count = boot_wifi_beacon_read_u16(*data);
    *data += 2;
    *length -= 2;
    if (count == 0 || count > *length / 4)
    {
        return 0;
    }

    *matched = 0;
    for (unsigned index = 0; index < count; index++)
    {
        if (boot_wifi_beacon_is_rsn_suite(*data + 4 * index, type))
        {
            *matched = 1;
        }
    }

    *data += 4 * count;
    *length -= 4 * count;
    return 1;
}

static int boot_wifi_beacon_read_rsn(const unsigned char *data, unsigned length, BootWifiSecurity *security)
{
    if (length < 2)
    {
        return 0;
    }

    *security = BootWifiUnsupportedProtection;
    if (boot_wifi_beacon_read_u16(data) != 1)
    {
        return 1;
    }

    data += 2;
    length -= 2;
    // Omitted fields use RSN defaults. Require explicit suites before labeling PSK support.
    if (length == 0)
    {
        return 1;
    }
    if (length < 4)
    {
        return 0;
    }

    int groupCcmp = boot_wifi_beacon_is_rsn_suite(data, 4);
    data += 4;
    length -= 4;
    if (length == 0)
    {
        return 1;
    }

    int pairwiseCcmp;
    if (!boot_wifi_beacon_read_suite_list(&data, &length, 4, &pairwiseCcmp))
    {
        return 0;
    }
    if (length == 0)
    {
        return 1;
    }

    int psk;
    if (!boot_wifi_beacon_read_suite_list(&data, &length, 2, &psk))
    {
        return 0;
    }

    int managementProtectionRequired = 0;
    if (length != 0)
    {
        if (length < 2)
        {
            return 0;
        }
        managementProtectionRequired = (data[0] & (1u << 6)) != 0;
        data += 2; // RSN Capabilities
        length -= 2;
    }

    if (length != 0)
    {
        if (length < 2)
        {
            return 0;
        }
        unsigned pmkidCount = boot_wifi_beacon_read_u16(data);
        length -= 2;
        if (pmkidCount > length / 16)
        {
            return 0;
        }
        length -= 16 * pmkidCount;
        if (length != 0 && length != 4) // Optional group management cipher
        {
            return 0;
        }
    }

    if (groupCcmp && pairwiseCcmp && psk && !managementProtectionRequired)
    {
        *security = BootWifiWpa2Personal;
    }
    return 1;
}

// Parses an unfragmented management MPDU with its trailing frame check sequence removed.
static int boot_wifi_parse_beacon(const unsigned char *frame, unsigned length, BootWifiBeacon *out)
{
    enum { HeaderBytes = 24, FixedBytes = 12 };
    if (frame == 0 || out == 0 || length < HeaderBytes + FixedBytes
        || (frame[0] != 0x80 && frame[0] != 0x50)
        || (frame[1] & 0xC7) != 0 || (frame[22] & 0x0F) != 0)
    {
        return 0;
    }

    const unsigned char *ssid = 0;
    unsigned ssidLength = 0;
    unsigned channel = 0;
    int seenDs = 0;
    int seenHt = 0;
    int seenRsn = 0;
    int protectedNetwork = (frame[HeaderBytes + 10] & 0x10) != 0;
    BootWifiSecurity rsnSecurity = BootWifiUnsupportedProtection;

    unsigned offset = HeaderBytes + FixedBytes;
    while (offset < length)
    {
        if (length - offset < 2)
        {
            return 0;
        }
        unsigned id = frame[offset];
        unsigned size = frame[offset + 1];
        offset += 2;
        if (size > length - offset)
        {
            return 0;
        }

        const unsigned char *element = frame + offset;
        switch (id)
        {
        case 0: // SSID
            if (ssid != 0 || size > BootWifiSsidBytes)
            {
                return 0;
            }
            ssid = element;
            ssidLength = size;
            break;
        case 3: // DS Parameter Set
        case 61: // HT Operation
        {
            int *seen = id == 3 ? &seenDs : &seenHt;
            if (*seen || size != (id == 3 ? 1u : 22u)
                || element[0] == 0 || (channel != 0 && channel != element[0]))
            {
                return 0;
            }
            *seen = 1;
            channel = element[0];
            break;
        }
        case 48: // RSN
            if (seenRsn || !boot_wifi_beacon_read_rsn(element, size, &rsnSecurity))
            {
                return 0;
            }
            seenRsn = 1;
            break;
        case 221: // Vendor-specific WPA element
            if (size >= 4 && element[0] == 0x00 && element[1] == 0x50
                && element[2] == 0xF2 && element[3] == 0x01)
            {
                protectedNetwork = 1;
            }
            break;
        }

        offset += size;
    }

    if (ssid == 0)
    {
        return 0;
    }

    out->ssid.length = ssidLength;
    for (unsigned index = 0; index < ssidLength; index++)
    {
        out->ssid.bytes[index] = ssid[index];
    }
    out->ssid.bytes[ssidLength] = 0;
    for (unsigned index = 0; index < sizeof(out->bssid); ++index)
        out->bssid[index] = frame[16 + index];
    out->channel = channel;
    out->security = seenRsn ? rsnSecurity : (protectedNetwork ? BootWifiUnsupportedProtection : BootWifiOpen);
    return 1;
}
