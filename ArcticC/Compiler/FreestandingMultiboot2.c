/* Normalize the bounded Multiboot2 handoff into the kernel's existing
   Multiboot1 information layout. The copied ACPI root remains separate
   from the memory map regardless of where the loader put its input. */

unsigned char bootMultiboot2Rsdp[36] __asm__("boot_multiboot2_rsdp");
unsigned bootMultiboot2RsdpSize __asm__("boot_multiboot2_rsdp_size");
unsigned bootMultiboot2Present __asm__("boot_multiboot2_present");
unsigned bootMultiboot2EfiMap __asm__("boot_multiboot2_efi_map");
unsigned bootMultiboot2EfiBytes __asm__("boot_multiboot2_efi_bytes");
unsigned bootMultiboot2EfiStride __asm__("boot_multiboot2_efi_stride");

#ifdef ARCTICC_NATIVE_MULTIBOOT2
enum
{
    Mb2RamLimit = 0x80000000u,
    Mb2InformationLimit = 1024 * 1024,
    Mb2MemoryMapLimit = 65536,
    Mb2StringLimit = 4096,
    Mb2MemoryRecord = 24,
    Mb2RecordCount = Mb2MemoryMapLimit / Mb2MemoryRecord,
    Mb2EfiMapHeader = 16,
    Mb2EfiDescriptorSize = 40,
    Mb2EfiDescriptorVersion = 1,
    Mb2EfiPageSize = 4096,
    Mb2FlagCmdline = 1u << 2,
    Mb2FlagModules = 1u << 3,
    Mb2FlagMemoryMap = 1u << 6,
    Mb2FlagLoader = 1u << 9,
    Mb2FlagFramebuffer = 1u << 12,
    Mb2TagEnd = 0,
    Mb2TagCmdline = 1,
    Mb2TagLoader = 2,
    Mb2TagModule = 3,
    Mb2TagMemoryMap = 6,
    Mb2TagFramebuffer = 8,
    Mb2TagAcpiOld = 14,
    Mb2TagAcpiNew = 15,
    Mb2TagEfiMap = 17,
    Mb2TagEfiBootServices = 18,
};

typedef struct BootMultiboot2Tags
{
    const unsigned char *map;
    const unsigned char *framebuffer;
    const unsigned char *rsdpOld;
    const unsigned char *rsdpNew;
    const unsigned char *efiMap;
    int duplicateEfiMap;
    unsigned cmdlineOffset;
    unsigned loaderOffset;
    unsigned modules;
} BootMultiboot2Tags;

typedef struct BootMultiboot2Normalized
{
    _Alignas(4) unsigned char information[118];
    _Alignas(4) unsigned char map[Mb2RecordCount * Mb2MemoryRecord];
    unsigned char rsdp[36];
    unsigned rsdpSize;
    unsigned efiMap;
    unsigned efiBytes;
    unsigned efiStride;
} BootMultiboot2Normalized;

static BootMultiboot2Normalized bootMultiboot2Normalized;
unsigned bootMultiboot2InfoEnd __asm__("boot_multiboot2_info_end");
unsigned boot_multiboot2_normalize(unsigned address) __asm__("boot_multiboot2_normalize");

static unsigned boot_mb2_u32(const unsigned char *source)
{
    return (unsigned)source[0] | (unsigned)source[1] << 8 |
        (unsigned)source[2] << 16 | (unsigned)source[3] << 24;
}

static unsigned long long boot_mb2_u64(const unsigned char *source)
{
    return (unsigned long long)boot_mb2_u32(source + 4) << 32 | boot_mb2_u32(source);
}

static void boot_mb2_set_u32(unsigned char *target, unsigned value)
{
    for (unsigned index = 0; index < 4; ++index)
        target[index] = (unsigned char)(value >> (index * 8));
}

static void boot_mb2_copy(unsigned char *target, const unsigned char *source, unsigned bytes)
{
    for (unsigned index = 0; index < bytes; ++index)
        target[index] = source[index];
}

static int boot_mb2_string(const unsigned char *data, unsigned bytes)
{
    if (bytes > Mb2StringLimit)
        return 0;
    for (unsigned index = 0; index < bytes; ++index)
        if (data[index] == 0)
            return 1;
    return 0;
}

static int boot_mb2_tags(const unsigned char *block, unsigned total, BootMultiboot2Tags *tags)
{
    if (total < 16 || total > Mb2InformationLimit || (total & 7) != 0 ||
        boot_mb2_u32(block) != total || boot_mb2_u32(block + 4) != 0)
        return 0;
    for (unsigned offset = 8; offset < total;)
    {
        const unsigned char *tag = block + offset;
        unsigned type = boot_mb2_u32(tag);
        unsigned size = boot_mb2_u32(tag + 4);
        if (size < 8 || size > total - offset)
            return 0;
        unsigned stride = (size + 7) & ~7u;
        if (stride > total - offset)
            return 0;
        switch (type)
        {
        case Mb2TagEnd:
            return size == 8 && offset + 8 == total && tags->map != 0;
        case Mb2TagCmdline:
            if (tags->cmdlineOffset || !boot_mb2_string(tag + 8, size - 8))
                return 0;
            tags->cmdlineOffset = offset + 8;
            break;
        case Mb2TagLoader:
            if (tags->loaderOffset || !boot_mb2_string(tag + 8, size - 8))
                return 0;
            tags->loaderOffset = offset + 8;
            break;
        case Mb2TagModule:
            if (size < 16)
                return 0;
            ++tags->modules;
            break;
        case Mb2TagMemoryMap:
            if (tags->map || size < 16)
                return 0;
            tags->map = tag;
            break;
        case Mb2TagFramebuffer:
            if (tags->framebuffer || size < 32)
                return 0;
            tags->framebuffer = tag;
            break;
        case Mb2TagAcpiOld:
            if (tags->rsdpOld)
                return 0;
            tags->rsdpOld = tag;
            break;
        case Mb2TagAcpiNew:
            if (tags->rsdpNew)
                return 0;
            tags->rsdpNew = tag;
            break;
        case Mb2TagEfiMap:
            if (tags->efiMap)
                tags->duplicateEfiMap = 1;
            else
                tags->efiMap = tag;
            break;
        case Mb2TagEfiBootServices:
            return 0;
        }
        offset += stride;
    }
    return 0;
}

static unsigned boot_mb2_map(const unsigned char *tag, unsigned char *map)
{
    unsigned bytes = boot_mb2_u32(tag + 4) - 16;
    unsigned stride = boot_mb2_u32(tag + 8);
    if (boot_mb2_u32(tag + 12) != 0 || stride < Mb2MemoryRecord || stride > bytes ||
        bytes % stride != 0 || bytes / stride > Mb2RecordCount)
        return 0;
    unsigned length = 0;
    for (unsigned offset = 0; offset < bytes; offset += stride)
    {
        const unsigned char *record = tag + 16 + offset;
        unsigned long long base = boot_mb2_u64(record);
        unsigned long long span = boot_mb2_u64(record + 8);
        if (base > ~0ull - span)
            return 0;
        boot_mb2_set_u32(map + length, Mb2MemoryRecord - 4);
        boot_mb2_copy(map + length + 4, record, Mb2MemoryRecord - 4);
        length += Mb2MemoryRecord;
    }
    return length;
}

static int boot_mb2_framebuffer(const unsigned char *tag, unsigned char *info, unsigned input, unsigned total)
{
    static const unsigned char directColors[] = {16, 8, 8, 8, 0, 8};
    if (!tag || boot_mb2_u32(tag + 4) < 38 || boot_mb2_u32(tag + 12) != 0 ||
        tag[28] != 32 || tag[29] != 1)
        return 0;
    for (unsigned index = 0; index < sizeof(directColors); ++index)
        if (tag[32 + index] != directColors[index])
            return 0;
    unsigned base = boot_mb2_u32(tag + 8);
    unsigned pitch = boot_mb2_u32(tag + 16);
    unsigned width = boot_mb2_u32(tag + 20);
    unsigned height = boot_mb2_u32(tag + 24);
    unsigned long long end = (unsigned long long)pitch * height + base;
    if (!base || (base & 3) != 0 || !width || width > 0x3fffffffu || (pitch & 3) != 0 ||
        pitch < width * 4 || !height || end > 0xffffffffu ||
        (base < input + total && input < end))
        return 0;
    boot_mb2_copy(info + 88, tag + 8, 22);
    boot_mb2_copy(info + 110, directColors, sizeof(directColors));
    return 1;
}

static int boot_mb2_checksum(const unsigned char *data, unsigned bytes)
{
    unsigned sum = 0;
    for (unsigned index = 0; index < bytes; ++index)
        sum += data[index];
    return (sum & 255) == 0;
}

static unsigned boot_mb2_rsdp(const BootMultiboot2Tags *tags, unsigned char *copy)
{
    const unsigned char *tag = tags->rsdpNew ? tags->rsdpNew : tags->rsdpOld;
    unsigned bytes = tags->rsdpNew ? 36 : 20;
    if (!tag || boot_mb2_u32(tag + 4) < bytes + 8)
        return 0;
    const unsigned char *data = tag + 8;
    if (boot_mb2_u32(data) != 0x20445352u || boot_mb2_u32(data + 4) != 0x20525450u ||
        !boot_mb2_checksum(data, 20) || (data[15] >= 2) != (bytes == 36))
        return 0;
    if (bytes == 36 && (boot_mb2_u32(data + 20) != 36 || !boot_mb2_checksum(data, 36)))
        return 0;
    boot_mb2_copy(copy, data, bytes);
    return bytes;
}

static void boot_mb2_efi_map(const BootMultiboot2Tags *tags, const unsigned char *block, unsigned input,
    BootMultiboot2Normalized *output)
{
    output->efiMap = 0;
    output->efiBytes = 0;
    output->efiStride = 0;
    const unsigned char *tag = tags->efiMap;
    if (!tag || tags->duplicateEfiMap || boot_mb2_u32(tag + 4) < Mb2EfiMapHeader)
        return;
    unsigned bytes = boot_mb2_u32(tag + 4) - Mb2EfiMapHeader;
    unsigned stride = boot_mb2_u32(tag + 8);
    if (boot_mb2_u32(tag + 12) != Mb2EfiDescriptorVersion || stride < Mb2EfiDescriptorSize ||
        (stride & 7) != 0 || stride > bytes || bytes % stride != 0)
        return;
    const unsigned char *descriptors = tag + Mb2EfiMapHeader;
    for (unsigned offset = 0; offset < bytes; offset += stride)
    {
        const unsigned char *descriptor = descriptors + offset;
        unsigned long long physical = boot_mb2_u64(descriptor + 8);
        unsigned long long pages = boot_mb2_u64(descriptor + 24);
        if ((physical & (Mb2EfiPageSize - 1)) != 0 || !pages ||
            pages > (~0ull - physical) / Mb2EfiPageSize)
            return;
    }

    /* Boot memory reserves the original handoff block through InfoEnd. */
    output->efiMap = input + (unsigned)(descriptors - block);
    output->efiBytes = bytes;
    output->efiStride = stride;
}

static int boot_mb2_convert(const unsigned char *block, unsigned total, unsigned input,
    unsigned mapAddress, BootMultiboot2Normalized *output)
{
    BootMultiboot2Tags tags = {0};
    if (!block || !output || !input || (input & 7) != 0 || input >= Mb2RamLimit ||
        total > Mb2RamLimit - input || !boot_mb2_tags(block, total, &tags))
        return 0;
    unsigned mapLength = boot_mb2_map(tags.map, output->map);
    if (!mapLength)
        return 0;
    unsigned flags = Mb2FlagMemoryMap;
    unsigned char *info = output->information;
    for (unsigned index = 0; index < sizeof(output->information); ++index)
        info[index] = 0;
    boot_mb2_set_u32(info + 44, mapLength);
    boot_mb2_set_u32(info + 48, mapAddress);
    if (tags.cmdlineOffset)
    {
        boot_mb2_set_u32(info + 16, input + tags.cmdlineOffset);
        flags |= Mb2FlagCmdline;
    }
    if (tags.loaderOffset)
    {
        boot_mb2_set_u32(info + 64, input + tags.loaderOffset);
        flags |= Mb2FlagLoader;
    }
    if (tags.modules)
    {
        boot_mb2_set_u32(info + 20, tags.modules);
        flags |= Mb2FlagModules;
    }
    if (boot_mb2_framebuffer(tags.framebuffer, info, input, total))
        flags |= Mb2FlagFramebuffer;
    boot_mb2_set_u32(info, flags);
    output->rsdpSize = boot_mb2_rsdp(&tags, output->rsdp);
    boot_mb2_efi_map(&tags, block, input, output);
    return 1;
}

unsigned boot_multiboot2_normalize(unsigned address)
{
    if (!address || (address & 7) != 0 || address > Mb2RamLimit - 8)
        return 0;
    const unsigned char *block = (const unsigned char *)(__UINTPTR_TYPE__)address;
    unsigned total = boot_mb2_u32(block);
    BootMultiboot2Normalized *output = &bootMultiboot2Normalized;
    if (!boot_mb2_convert(block, total, address, (unsigned)(__UINTPTR_TYPE__)output->map, output))
        return 0;
    bootMultiboot2InfoEnd = address + total;
    bootMultiboot2RsdpSize = output->rsdpSize;
    boot_mb2_copy(bootMultiboot2Rsdp, output->rsdp, output->rsdpSize);
    bootMultiboot2EfiMap = output->efiMap;
    bootMultiboot2EfiBytes = output->efiBytes;
    bootMultiboot2EfiStride = output->efiStride;
    bootMultiboot2Present = 1;
    return (unsigned)(__UINTPTR_TYPE__)output->information;
}
#endif
