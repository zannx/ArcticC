/* Read-only AMD IOMMU identity-DMA proof for PCI segment zero.
 * Register and table layouts follow AMD publication 48882, sections
 * 3.2, 3.3 and 5.2. The caller verifies the CPU vendor and the ACPI root.
 */
enum
{
    AmdIvrsHeaderBytes = 48,
    AmdIvrsMaximumBytes = 1024 * 1024,
    AmdIvrsMaxUnits = 16,
    AmdIommuBarBytes = 0x4000,
    AmdIommuControl = 0x18,
    AmdIommuCapability = 0x0f,
    AmdIommuCapabilityType = 3,
    AmdIommuRangeValid = 1u << 7,
};

typedef enum Ar9565AmdDmaProof
{
    Ar9565AmdDmaInvalid,
    Ar9565AmdDmaVerified,
    Ar9565AmdDmaNoCoverage,
    Ar9565AmdDmaUnreadable,
    Ar9565AmdDmaActive,
} Ar9565AmdDmaProof;

typedef struct Ar9565AmdDmaAccess
{
    void *context;
    unsigned (*readConfig)(void *context, unsigned bdf, unsigned offset);
    int (*validateMmio)(void *context, unsigned physical, unsigned bytes);
    unsigned (*readMmio)(void *context, unsigned base, unsigned offset);
} Ar9565AmdDmaAccess;

typedef struct Ar9565AmdIommu
{
    unsigned bdf;
    unsigned capability;
    unsigned base;
    unsigned format;
    unsigned formatsSeen;
    int coversRequester;
    int matchHardwareRange;
} Ar9565AmdIommu;

static unsigned ar9565_amd_read_le16(const unsigned char *data)
{
    return (unsigned)data[0] | (unsigned)data[1] << 8;
}

static unsigned ar9565_amd_read_le32(const unsigned char *data)
{
    return ar9565_amd_read_le16(data) | ar9565_amd_read_le16(data + 2) << 16;
}

static int ar9565_amd_ivhd_scope(const unsigned char *entry, unsigned length, unsigned requester,
    int allowNamedDevices, int *coversRequester, int *matchHardwareRange)
{
    *coversRequester = 0;
    *matchHardwareRange = 0;
    if (length == 0)
        return 0;

    while (length != 0)
    {
        unsigned kind = entry[0];
        unsigned bytes = kind < 0x40 ? 4 : 8;
        if (kind == 0xf0)
        {
            if (!allowNamedDevices || length < 22 || entry[20] > 2 ||
                (entry[20] == 0 && entry[21] != 0))
                return 0;
            bytes = 22u + entry[21];
        }
        if (length < bytes)
            return 0;

        unsigned first = ar9565_amd_read_le16(entry + 1);
        switch (kind)
        {
        case 0x00: /* Padding. */
        case 0x40:
        case 0x41:
        case 0x48: /* Special IOAPIC or HPET device. */
        case 0xf0: /* ACPI HID is not a PCI requester declaration. */
            break;
        case 0x01: /* Applies to devices actually governed by this unit. */
            *matchHardwareRange = 1;
            break;
        case 0x02: /* Select. */
        case 0x42: /* Alias select. */
        case 0x46: /* Extended select. */
            if (requester == first)
                *coversRequester = 1;
            break;
        case 0x03: /* Start of range. */
        case 0x43: /* Alias range. */
        case 0x47: /* Extended range. */
        {
            if (length - bytes < 4 || entry[bytes] != 0x04)
                return 0;
            unsigned last = ar9565_amd_read_le16(entry + bytes + 1);
            if (last < first)
                return 0;
            if (requester >= first && requester <= last)
                *coversRequester = 1;
            bytes += 4;
            break;
        }
        default:
            return 0;
        }
        entry += bytes;
        length -= bytes;
    }
    return 1;
}

static unsigned ar9565_amd_pci_find_capability(const Ar9565AmdDmaAccess *access, unsigned bdf, unsigned id)
{
    unsigned commandStatus = access->readConfig(access->context, bdf, 4);
    if (commandStatus == ~0u || (commandStatus & (1u << 20)) == 0)
        return 0;
    unsigned pointer = access->readConfig(access->context, bdf, 0x34) & 0xff;
    for (unsigned count = 0; count < 48 && pointer >= 0x40 && pointer <= 0xfc && (pointer & 3) == 0; ++count)
    {
        unsigned value = access->readConfig(access->context, bdf, pointer);
        if (value == ~0u)
            return 0;
        if ((value & 0xff) == id)
            return pointer;
        pointer = value >> 8 & 0xff;
    }
    return 0;
}

/* An IVHD "all" entry alone does not establish that the requester uses this
 * unit. The locked PCI range can identify it or an associated root port.
 */
static int ar9565_amd_hardware_range_covers(const Ar9565AmdDmaAccess *access,
    const Ar9565AmdIommu *unit, unsigned requester)
{
    unsigned range = access->readConfig(access->context, unit->bdf, unit->capability + 0x0c);
    if (range == ~0u || (range & AmdIommuRangeValid) == 0)
        return 0;
    unsigned bus = range >> 8 & 0xff;
    unsigned first = range >> 16 & 0xff;
    unsigned last = range >> 24;
    if (first > last)
        return 0;
    unsigned targetBus = requester >> 8;
    if (targetBus == bus)
        return (requester & 0xff) >= first && (requester & 0xff) <= last;

    unsigned rootPorts = 0;
    for (unsigned devfn = first; devfn <= last; ++devfn)
    {
        unsigned bdf = bus << 8 | devfn;
        if (access->readConfig(access->context, bdf, 8) >> 16 != 0x0604 ||
            (access->readConfig(access->context, bdf, 0x0c) >> 16 & 0x7f) != 1)
            continue;
        unsigned buses = access->readConfig(access->context, bdf, 0x18);
        unsigned secondary = buses >> 8 & 0xff;
        unsigned subordinate = buses >> 16 & 0xff;
        if ((buses & 0xff) != bus || secondary == 0 || targetBus < secondary || targetBus > subordinate)
            continue;
        unsigned capability = ar9565_amd_pci_find_capability(access, bdf, 0x10);
        if (capability && (access->readConfig(access->context, bdf, capability) >> 20 & 0xf) == 4)
            ++rootPorts;
    }
    return rootPorts == 1;
}

static Ar9565AmdDmaProof ar9565_amd_prove_unit(const Ar9565AmdDmaAccess *access, const Ar9565AmdIommu *unit)
{
    unsigned bdf = unit->bdf;
    unsigned cap = unit->capability;
    if ((access->readConfig(access->context, bdf, 0) & 0xffff) != 0x1022 ||
        ar9565_amd_pci_find_capability(access, bdf, AmdIommuCapability) != cap)
        return Ar9565AmdDmaUnreadable;
    unsigned header = access->readConfig(access->context, bdf, cap);
    unsigned baseLow = access->readConfig(access->context, bdf, cap + 4);
    unsigned baseHigh = access->readConfig(access->context, bdf, cap + 8);
    if ((header >> 16 & 7) != AmdIommuCapabilityType || (baseLow & 1) == 0 ||
        (baseLow & ~(AmdIommuBarBytes - 1u)) != unit->base || baseHigh != 0 ||
        !access->validateMmio(access->context, unit->base, AmdIommuBarBytes))
        return Ar9565AmdDmaUnreadable;

    unsigned control = access->readMmio(access->context, unit->base, AmdIommuControl);
    if (control == ~0u)
        return Ar9565AmdDmaUnreadable;
    /* IommuEn=0 passes upstream transactions without translation or remapping. */
    return (control & 1) ? Ar9565AmdDmaActive : Ar9565AmdDmaVerified;
}

static Ar9565AmdDmaProof ar9565_amd_ivrs_prove(const unsigned char *ivrs, unsigned length, unsigned requesterBdf,
    const Ar9565AmdDmaAccess *access)
{
    if (!ivrs || length < AmdIvrsHeaderBytes || length > AmdIvrsMaximumBytes || requesterBdf > 0xffff ||
        !access || !access->readConfig || !access->validateMmio || !access->readMmio ||
        ar9565_amd_read_le32(ivrs) != 0x53525649u || ar9565_amd_read_le32(ivrs + 4) != length ||
        (ivrs[8] != 1 && ivrs[8] != 2))
        return Ar9565AmdDmaInvalid;
    unsigned checksum = 0;
    for (unsigned index = 0; index < length; ++index)
        checksum += ivrs[index];
    if ((checksum & 255) != 0)
        return Ar9565AmdDmaInvalid;

    Ar9565AmdIommu units[AmdIvrsMaxUnits];
    unsigned count = 0;
    for (unsigned offset = AmdIvrsHeaderBytes; offset < length;)
    {
        if (length - offset < 4)
            return Ar9565AmdDmaInvalid;
        const unsigned char *block = ivrs + offset;
        unsigned format = block[0];
        unsigned bytes = ar9565_amd_read_le16(block + 2);
        if (bytes < 4 || bytes > length - offset)
            return Ar9565AmdDmaInvalid;
        offset += bytes;

        if (format >= 0x20 && format <= 0x22)
        {
            if (bytes != 32)
                return Ar9565AmdDmaInvalid;
            continue; /* IVMD controls software mappings when the unit is enabled. */
        }
        unsigned header = format == 0x10 ? 24 : 40;
        unsigned formatBit = format == 0x10 ? 1 : format == 0x11 ? 2 : 4;
        if ((format != 0x10 && format != 0x11 && format != 0x40) ||
            (format == 0x40 && ivrs[8] != 2) || bytes < header + 4)
            return Ar9565AmdDmaInvalid;

        unsigned bdf = ar9565_amd_read_le16(block + 4);
        unsigned cap = ar9565_amd_read_le16(block + 6);
        unsigned base = ar9565_amd_read_le32(block + 8);
        if (ar9565_amd_read_le16(block + 16) != 0 || bdf == requesterBdf || cap < 0x40 || cap > 0xf0 ||
            (cap & 3) != 0 || base < 0x100000u || (base & (AmdIommuBarBytes - 1u)) != 0 ||
            ar9565_amd_read_le32(block + 12) != 0)
            return Ar9565AmdDmaInvalid;
        int covers;
        int matchRange;
        if (!ar9565_amd_ivhd_scope(block + header, bytes - header, requesterBdf, format == 0x40, &covers, &matchRange))
            return Ar9565AmdDmaInvalid;

        unsigned index = 0;
        while (index < count && units[index].bdf != bdf)
        {
            if (units[index].base == base)
                return Ar9565AmdDmaInvalid;
            ++index;
        }
        if (index == count)
        {
            if (count == AmdIvrsMaxUnits)
                return Ar9565AmdDmaInvalid;
            units[count++] = (Ar9565AmdIommu){bdf, cap, base, format, formatBit, covers, matchRange};
        }
        else
        {
            Ar9565AmdIommu *unit = &units[index];
            if (unit->base != base || unit->capability != cap || (unit->formatsSeen & formatBit))
                return Ar9565AmdDmaInvalid;
            unit->formatsSeen |= formatBit;
            if (format > unit->format)
            {
                unit->format = format;
                unit->coversRequester = covers;
                unit->matchHardwareRange = matchRange;
            }
        }
    }

    unsigned covered = 0;
    for (unsigned index = 0; index < count; ++index)
    {
        const Ar9565AmdIommu *unit = &units[index];
        Ar9565AmdDmaProof proof = ar9565_amd_prove_unit(access, unit);
        if (proof != Ar9565AmdDmaVerified)
            return proof;
        if (unit->coversRequester || (unit->matchHardwareRange && ar9565_amd_hardware_range_covers(access, unit, requesterBdf)))
            ++covered;
    }
    return covered == 1 ? Ar9565AmdDmaVerified : Ar9565AmdDmaNoCoverage;
}
