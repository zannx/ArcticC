/* Evaluate the firmware's effective MTRR type for a flat mapping above 1 MiB. */
enum
{
    AR9565_MTRR_CAPABILITIES = 0xfe,
    AR9565_MTRR_BASE0 = 0x200,
    AR9565_MTRR_DEFAULT_TYPE = 0x2ff,
    AR9565_MTRR_FIXED64K = 0x250,
    AR9565_MTRR_MAX_VARIABLE = (AR9565_MTRR_FIXED64K - AR9565_MTRR_BASE0) / 2,
    AR9565_MTRR_WC_SUPPORTED = 1u << 10,
    AR9565_MTRR_FIXED_ENABLED = 1u << 10,
    AR9565_MTRR_ENABLED = 1u << 11,
    AR9565_MTRR_TYPE_UC = 0,
    AR9565_MTRR_TYPE_WC = 1,
    AR9565_MTRR_TYPE_WT = 4,
    AR9565_MTRR_TYPE_WP = 5,
    AR9565_MTRR_TYPE_WB = 6,
};

static int ar9565_mtrr_valid_type(unsigned type, unsigned long long capabilities)
{
    return type == AR9565_MTRR_TYPE_UC || type == AR9565_MTRR_TYPE_WT ||
        type == AR9565_MTRR_TYPE_WP || type == AR9565_MTRR_TYPE_WB ||
        (type == AR9565_MTRR_TYPE_WC && (capabilities & AR9565_MTRR_WC_SUPPORTED));
}

static int ar9565_mtrr_uncached(unsigned long long (*readMsr)(void *context, unsigned msr),
    void *context, unsigned physicalBits, unsigned physical, unsigned bytes)
{
    if (!readMsr || physicalBits < 32 || physicalBits > 52 ||
        physical < 0x100000u || !bytes || bytes > ~0u - physical)
        return 0;

    unsigned long long capabilities = readMsr(context, AR9565_MTRR_CAPABILITIES);
    unsigned long long defaults = readMsr(context, AR9565_MTRR_DEFAULT_TYPE);
    unsigned defaultType = (unsigned)defaults & 255u;
    if ((defaults & ~(255ull | AR9565_MTRR_FIXED_ENABLED | AR9565_MTRR_ENABLED)) ||
        !ar9565_mtrr_valid_type(defaultType, capabilities))
        return 0;
    if (!(defaults & AR9565_MTRR_ENABLED))
        return 1;

    unsigned variableCount = (unsigned)capabilities & 255u;
    if (variableCount > AR9565_MTRR_MAX_VARIABLE)
        return 0;
    unsigned long long physicalLimit = 1ull << physicalBits;
    unsigned long long addressMask = (physicalLimit - 1) & ~4095ull;
    unsigned end = physical + bytes;
    struct
    {
        unsigned begin;
        unsigned end;
        unsigned type;
    } ranges[AR9565_MTRR_MAX_VARIABLE];
    unsigned count = 0;
    for (unsigned index = 0; index < variableCount; ++index)
    {
        unsigned baseMsr = AR9565_MTRR_BASE0 + 2 * index;
        unsigned long long mask = readMsr(context, baseMsr + 1);
        if (!(mask & AR9565_MTRR_ENABLED))
            continue;
        unsigned long long base = readMsr(context, baseMsr);
        unsigned type = (unsigned)base & 255u;
        if ((mask & ~(addressMask | AR9565_MTRR_ENABLED)) || (base & ~(addressMask | 255ull)) ||
            !ar9565_mtrr_valid_type(type, capabilities))
            return 0;

        unsigned long long length = (addressMask & ~mask) + 4096;
        base &= addressMask;
        if ((length & (length - 1)) || (base & (length - 1)) || length > physicalLimit - base)
            return 0;
        unsigned long long limit = base + length;
        if (base >= end || limit <= physical)
            continue;
        ranges[count].begin = base < physical ? physical : (unsigned)base;
        ranges[count].end = limit > end ? end : (unsigned)limit;
        ranges[count].type = type;
        ++count;
    }

    /* The effective type changes only at a range boundary. UC overrides every
       other matching type. The default applies only when no range matches. */
    for (unsigned at = physical; at < end;)
    {
        unsigned next = end;
        int covered = 0;
        int uncached = 0;
        for (unsigned index = 0; index < count; ++index)
        {
            if (at < ranges[index].begin)
            {
                if (ranges[index].begin < next)
                    next = ranges[index].begin;
            }
            else if (at < ranges[index].end)
            {
                covered = 1;
                uncached |= ranges[index].type == AR9565_MTRR_TYPE_UC;
                if (ranges[index].end < next)
                    next = ranges[index].end;
            }
        }
        if (!uncached && (covered || defaultType != AR9565_MTRR_TYPE_UC))
            return 0;
        at = next;
    }
    return 1;
}
