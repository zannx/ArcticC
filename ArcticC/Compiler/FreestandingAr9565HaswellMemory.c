/* Intel Mobile 4th Generation Core U/Y Datasheet Volume 2 (329002-002),
   §§2.3, 2.5–2.9 and 3.1–3.3, and Specification Update 328903 table 4.
   The proof is for CPU reads only. The caller verifies the ACPI provenance
   and memory-map permissions before using this host-bridge information.
   https://www.intel.com/content/dam/www/public/us/en/documents/datasheets/4th-gen-core-family-mobile-u-y-processor-lines-vol-2-datasheet.pdf */

typedef enum Ar9565HaswellReadCheck
{
    Ar9565HaswellReadNotRun,
    Ar9565HaswellReadAllowed,
    Ar9565HaswellReadFirmwareMap,
    Ar9565HaswellReadHost,
    Ar9565HaswellReadDramLimits,
    Ar9565HaswellReadHostBars,
    Ar9565HaswellReadEcam,
    Ar9565HaswellReadManagementEngine,
    Ar9565HaswellReadGraphics,
    Ar9565HaswellReadAudio,
    Ar9565HaswellReadPeg,
    Ar9565HaswellReadThermal,
    Ar9565HaswellReadOtherFunction,
    Ar9565HaswellReadFramebuffer,
    Ar9565HaswellReadApic,
} Ar9565HaswellReadCheck;

static unsigned long long ar9565_haswell_config64(Ar9565DmarReadConfig readConfig,
    void *context, unsigned bdf, unsigned offset)
{
    unsigned low = readConfig(context, bdf, offset);
    unsigned high = readConfig(context, bdf, offset + 4);
    return low | (unsigned long long)high << 32;
}

static int ar9565_haswell_disjoint(unsigned physical, unsigned end,
    unsigned long long base, unsigned long long length)
{
    return end <= base || base + length <= physical;
}

static int ar9565_haswell_bridge_bar_disjoint(unsigned physical, unsigned end,
    unsigned long long bar, unsigned length, unsigned lowFlags)
{
    unsigned long long baseMask = ((1ull << 39) - 1) & ~((unsigned long long)length - 1);
    return !(bar & ~(baseMask | lowFlags)) &&
        ar9565_haswell_disjoint(physical, end, bar & baseMask, length);
}

/* Type 1 memory windows are bounded in configuration space. An active
   optional local BAR or expansion ROM has no proven size here. */
static int ar9565_haswell_peg_disjoint(Ar9565DmarReadConfig readConfig, void *context,
    unsigned bdf, unsigned physical, unsigned end)
{
    if ((readConfig(context, bdf, 0) & 0xffffu) == 0xffffu ||
        !(readConfig(context, bdf, 4) & 2u))
        return 1;
    if ((readConfig(context, bdf, 8) >> 16) != 0x0604u ||
        (readConfig(context, bdf, 12) & 0x007f0000u) != 0x00010000u ||
        readConfig(context, bdf, 0x10) != 0 || readConfig(context, bdf, 0x14) != 0 ||
        (readConfig(context, bdf, 0x38) & 1u))
        return 0;
    unsigned memory = readConfig(context, bdf, 0x20);
    unsigned prefetch = readConfig(context, bdf, 0x24);
    unsigned prefetchType = prefetch & 15;
    if ((memory & 0x000f000fu) || prefetchType > 1 || ((prefetch >> 16) & 15) != prefetchType)
        return 0;
    unsigned memoryBase = (memory & 0xfff0u) << 16;
    unsigned memoryLimit = memory & 0xfff00000u;
    if (memoryBase <= memoryLimit &&
        !ar9565_haswell_disjoint(physical, end, memoryBase, (unsigned long long)memoryLimit - memoryBase + 0x100000u))
        return 0;

    unsigned long long prefetchBase = (prefetch & 0xfff0u) << 16;
    unsigned long long prefetchLimit = (prefetch & 0xfff00000u) | 0xfffffu;
    if (prefetchType == 1)
    {
        prefetchBase |= (unsigned long long)readConfig(context, bdf, 0x28) << 32;
        prefetchLimit |= (unsigned long long)readConfig(context, bdf, 0x2c) << 32;
    }
    return prefetchBase > prefetchLimit || end <= prefetchBase || prefetchLimit < physical;
}

static int ar9565_haswell_igd_disjoint(Ar9565DmarReadConfig readConfig, void *context,
    unsigned physical, unsigned end)
{
    unsigned ids = readConfig(context, 0x10, 0);
    if ((ids & 0xffffu) == 0xffffu || !(readConfig(context, 0x10, 4) & 2u))
        return 1;
    if (ids != 0x0a068086u && ids != 0x0a168086u)
        return 0;
    unsigned aperture = readConfig(context, 0x10, 0x60) >> 17 & 3u;
    if (aperture == 2)
        return 0;
    unsigned apertureBytes = (128u << (aperture == 3 ? 2 : aperture)) * 0x100000u;
    unsigned long long gtt = ar9565_haswell_config64(readConfig, context, 0x10, 0x10);
    unsigned long long graphics = ar9565_haswell_config64(readConfig, context, 0x10, 0x18);
    return (gtt & 15u) == 4u && (graphics & 15u) == 12u &&
        ar9565_haswell_bridge_bar_disjoint(physical, end, gtt, 0x400000u, 15) &&
        ar9565_haswell_bridge_bar_disjoint(physical, end, graphics, apertureBytes, 15);
}

static int ar9565_haswell_thermal_disjoint(Ar9565DmarReadConfig readConfig, void *context, unsigned end)
{
    const unsigned thermal = 0x20; /* 00:04.0 */
    unsigned ids = readConfig(context, thermal, 0);
    if ((ids & 0xffffu) == 0xffffu || !(readConfig(context, thermal, 4) & 2u))
        return 1;
    if (ids != 0x0a038086u || (readConfig(context, thermal, 8) >> 8) != 0x118000u ||
        (readConfig(context, thermal, 0x0c) & 0x007f0000u) || (readConfig(context, thermal, 0x30) & 1u))
        return 0;
    for (unsigned offset = 0x18; offset <= 0x24; offset += 4)
        if (readConfig(context, thermal, offset) != 0)
            return 0;
    /* PCI Local Bus 3.0 §6.2.5.1. The entire read must precede the
       only active BAR's base, so it cannot overlap at any BAR size. */
    unsigned long long bar = ar9565_haswell_config64(readConfig, context, thermal, 0x10);
    return (bar & 15u) == 4u && end <= (bar & ~15ull) && !(bar >> 39);
}

static Ar9565HaswellReadCheck ar9565_haswell_acpi_dram(Ar9565DmarReadConfig readConfig, void *context,
    unsigned physical, unsigned bytes)
{
    if (!readConfig || !bytes || physical < 0x01000000u || physical >= 0xfec00000u ||
        bytes > 0xfec00000u - physical ||
        readConfig(context, 0, 0) != 0x0a048086u || readConfig(context, 0, 8) != 0x0600000bu ||
        (readConfig(context, 0, 12) & 0x00ff0000u) != 0)
        return Ar9565HaswellReadHost;
    unsigned end = physical + bytes;
    unsigned bdsm = readConfig(context, 0, 0xb0);
    unsigned bgsm = readConfig(context, 0, 0xb4);
    unsigned tseg = readConfig(context, 0, 0xb8);
    unsigned tolud = readConfig(context, 0, 0xbc);
    /* Each base has bits 31:20 and a write-once lock at bit 0. */
    if ((bdsm & 0xfffffu) != 1 || (bgsm & 0xfffffu) != 1 ||
        (tseg & 0xfffffu) != 1 || (tolud & 0xfffffu) != 1 ||
        tseg > bgsm || bgsm > bdsm || bdsm > tolud || end > (tseg & ~0xfffffu))
        return Ar9565HaswellReadDramLimits;

    /* The CPU normally prioritizes DRAM over programmable ranges. Reject
       explicit overlaps because the datasheet also allows undefined results. */
    static const struct { unsigned offset; unsigned length; } hostBars[] =
    {
        { 0x40, 0x1000 }, /* PXPEPBAR */
        { 0x48, 0x8000 }, /* MCHBAR */
        { 0x68, 0x1000 }, /* DMIBAR */
    };
    for (unsigned index = 0; index < sizeof(hostBars) / sizeof(hostBars[0]); ++index)
    {
        unsigned long long bar = ar9565_haswell_config64(readConfig, context, 0, hostBars[index].offset);
        if ((bar & 1u) &&
            !ar9565_haswell_bridge_bar_disjoint(physical, end, bar, hostBars[index].length, 1))
            return Ar9565HaswellReadHostBars;
    }
    unsigned long long ecam = ar9565_haswell_config64(readConfig, context, 0, 0x60);
    if (ecam & 1u)
    {
        unsigned width = (unsigned)(ecam >> 1) & 3u;
        if (width == 3 ||
            !ar9565_haswell_bridge_bar_disjoint(physical, end, ecam, 0x10000000u >> width, 7))
            return Ar9565HaswellReadEcam;
    }

    unsigned long long me = ar9565_haswell_config64(readConfig, context, 0, 0x78);
    if (me & 0x800u)
    {
        const unsigned long long baseMask = 0x7ffff00000ull;
        unsigned long long base = ar9565_haswell_config64(readConfig, context, 0, 0x70);
        unsigned long long addressMask = me & baseMask;
        unsigned long long length = (baseMask & ~addressMask) + 0x100000u;
        /* MESEG compares only selected address bits (Intel §3.1.20). */
        if ((me & ~(baseMask | 0xc00u)) || (base & ~baseMask) ||
            (length & (length - 1)) ||
            !ar9565_haswell_disjoint(physical, end, base & addressMask, length))
            return Ar9565HaswellReadManagementEngine;
    }
    if (!ar9565_haswell_igd_disjoint(readConfig, context, physical, end))
        return Ar9565HaswellReadGraphics;
    unsigned audio = readConfig(context, 0x18, 0);
    if ((audio & 0xffffu) != 0xffffu && (readConfig(context, 0x18, 4) & 2u))
    {
        unsigned long long bar = ar9565_haswell_config64(readConfig, context, 0x18, 0x10);
        if ((audio & 0xffffu) != 0x8086u || (readConfig(context, 0x18, 8) >> 16) != 0x0403u ||
            (bar & 15u) != 4u || !ar9565_haswell_bridge_bar_disjoint(physical, end, bar, 0x4000, 15))
            return Ar9565HaswellReadAudio;
    }
    static const unsigned pegPorts[] = { 0x08, 0x09, 0x0a, 0x30 };
    for (unsigned index = 0; index < sizeof(pegPorts) / sizeof(pegPorts[0]); ++index)
        if (!ar9565_haswell_peg_disjoint(readConfig, context, pegPorts[index], physical, end))
            return Ar9565HaswellReadPeg;
    if (!ar9565_haswell_thermal_disjoint(readConfig, context, end))
        return Ar9565HaswellReadThermal;
    /* No sizing writes or guesses for device 00:07.0. */
    if ((readConfig(context, 0x38, 0) & 0xffffu) != 0xffffu && (readConfig(context, 0x38, 4) & 2u))
        return Ar9565HaswellReadOtherFunction;
    return Ar9565HaswellReadAllowed;
}
