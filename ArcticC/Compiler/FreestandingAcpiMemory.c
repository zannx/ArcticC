/* Metadata-only proof that a firmware table range is backed by ACPI memory.
   The caller may dereference a physical pointer only after this check. */
enum
{
    AcpiMemoryMapLimit = 1024 * 1024,
    AcpiMemoryReadLimit = 16 * 1024 * 1024,
    AcpiMemorySweepLimit = 1024,
    AcpiEfiDescriptorSize = 40,
    AcpiEfiPageShift = 12,
    AcpiE820Reserved = 2,
    AcpiE820Reclaim = 3,
    AcpiE820Nvs = 4,
    AcpiEfiReserved = 0,
    AcpiEfiRuntimeData = 6,
    AcpiEfiReclaim = 9,
    AcpiEfiNvs = 10,
};

typedef enum BootAcpiMemoryPolicy
{
    AcpiMemoryClassified,
    AcpiMemoryHaswellReserved,
} BootAcpiMemoryPolicy;

typedef struct BootAcpiMemoryTrace
{
    unsigned long long position;
    unsigned long long efiBegin;
    unsigned long long efiEnd;
    unsigned long long efiAttributes;
    unsigned e820Type;
    unsigned efiType;
} BootAcpiMemoryTrace;

typedef struct BootAcpiMemorySlice
{
    unsigned long long next;
    BootAcpiMemoryTrace trace;
    int e820Reserved;
    int e820Acpi;
    int efiAccepted;
} BootAcpiMemorySlice;

static unsigned acpi_memory_u32(const unsigned char *data)
{
    return (unsigned)data[0] | (unsigned)data[1] << 8 |
        (unsigned)data[2] << 16 | (unsigned)data[3] << 24;
}

static unsigned long long acpi_memory_u64(const unsigned char *data)
{
    return acpi_memory_u32(data) | (unsigned long long)acpi_memory_u32(data + 4) << 32;
}

/* Find the next start or end boundary and classify the current address.
   This also handles maps whose descriptors are not in address order. */
static int acpi_memory_slice_edge(unsigned long long begin, unsigned long long end,
    unsigned long long position, BootAcpiMemorySlice *slice)
{
    if (begin == end || end <= position || begin >= slice->next)
        return 0;
    if (position < begin)
    {
        slice->next = begin;
        return 0;
    }
    if (end < slice->next)
        slice->next = end;
    return 1;
}

static int acpi_memory_e820_slice(const unsigned char *map, unsigned length,
    unsigned long long position, BootAcpiMemorySlice *slice)
{
    while (length != 0)
    {
        if (length < 24)
            return 0;
        unsigned record = acpi_memory_u32(map);
        if (record < 20 || record > length - 4)
            return 0;
        unsigned long long begin = acpi_memory_u64(map + 4);
        unsigned long long bytes = acpi_memory_u64(map + 12);
        if (begin > ~0ull - bytes)
            return 0;
        if (acpi_memory_slice_edge(begin, begin + bytes, position, slice))
        {
            unsigned type = acpi_memory_u32(map + 20);
            slice->trace.e820Type = type;
            if (type == AcpiE820Reclaim || type == AcpiE820Nvs)
            {
                slice->e820Acpi = 1;
                if (slice->e820Reserved)
                    slice->trace.e820Type = AcpiE820Reserved;
            }
            else if (type == AcpiE820Reserved)
                slice->e820Reserved = 1;
            else
                return 0;
        }
        map += record + 4;
        length -= record + 4;
    }
    return 1;
}

static int acpi_memory_efi_slice(const unsigned char *map, unsigned length, unsigned stride,
    unsigned long long position, BootAcpiMemorySlice *slice, BootAcpiMemoryPolicy policy)
{
    for (unsigned offset = 0; offset < length; offset += stride)
    {
        const unsigned char *descriptor = map + offset;
        unsigned long long begin = acpi_memory_u64(descriptor + 8);
        unsigned long long pages = acpi_memory_u64(descriptor + 24);
        if ((begin & ((1u << AcpiEfiPageShift) - 1)) != 0 ||
            pages > ((~0ull - begin) >> AcpiEfiPageShift))
            return 0;
        unsigned long long end = begin + (pages << AcpiEfiPageShift);
        if (!acpi_memory_slice_edge(begin, end, position, slice))
            continue;
        unsigned type = acpi_memory_u32(descriptor);
        unsigned long long attributes = acpi_memory_u64(descriptor + 32);
        slice->trace.efiBegin = begin;
        slice->trace.efiEnd = end;
        slice->trace.efiAttributes = attributes;
        slice->trace.efiType = type;
        /* This compatibility policy only describes allocation metadata. A
           separate, chipset-specific decode proof must authorize CPU reads. */
        int accepted = policy == AcpiMemoryHaswellReserved ? type == AcpiEfiReserved && attributes == 0xfull :
            type == AcpiEfiReclaim || type == AcpiEfiNvs ||
                (type == AcpiEfiRuntimeData && (attributes & (1ull << 63)) != 0);
        if (!accepted)
            return 0;
        slice->efiAccepted = 1;
    }
    return 1;
}

/* E820 ACPI memory is sufficient on its own. Gaps and E820 Reserved
   require an EFI descriptor that positively identifies preserved RAM.
   Supplied EFI descriptors veto incompatible E820 coverage. */
static int boot_acpi_memory_check(const unsigned char *map, unsigned mapLength,
    const unsigned char *efiMap, unsigned efiBytes, unsigned efiStride,
    unsigned physical, unsigned bytes, BootAcpiMemoryTrace *trace, BootAcpiMemoryPolicy policy)
{
    if (trace)
        *trace = (BootAcpiMemoryTrace){.position = physical, .e820Type = ~0u, .efiType = ~0u};
    if (!physical || !bytes || bytes > AcpiMemoryReadLimit || physical > ~0u - bytes ||
        mapLength > AcpiMemoryMapLimit || (mapLength && !map) || efiBytes > AcpiMemoryMapLimit ||
        (efiBytes && (!efiMap || efiStride < AcpiEfiDescriptorSize || efiBytes % efiStride)))
        return 0;

    unsigned long long position = physical;
    unsigned long long end = position + bytes;
    for (unsigned count = 0; position < end && count < AcpiMemorySweepLimit; ++count)
    {
        BootAcpiMemorySlice slice =
        {
            .next = end,
            .trace = {.position = position, .e820Type = ~0u, .efiType = ~0u},
        };
        int e820Valid = acpi_memory_e820_slice(map, mapLength, position, &slice);
        int efiValid = acpi_memory_efi_slice(efiMap, efiBytes, efiStride, position, &slice, policy);
        if (trace)
            *trace = slice.trace;
        if (!e820Valid || !efiValid)
            return 0;
        if (policy == AcpiMemoryHaswellReserved ? !slice.e820Reserved || slice.e820Acpi || !slice.efiAccepted :
            (!slice.e820Acpi || slice.e820Reserved) && !slice.efiAccepted)
            return 0;
        position = slice.next;
    }
    return position == end;
}

static int boot_acpi_memory_readable(const unsigned char *map, unsigned mapLength,
    const unsigned char *efiMap, unsigned efiBytes, unsigned efiStride,
    unsigned physical, unsigned bytes, BootAcpiMemoryTrace *trace)
{
    return boot_acpi_memory_check(map, mapLength, efiMap, efiBytes, efiStride,
        physical, bytes, trace, AcpiMemoryClassified);
}
