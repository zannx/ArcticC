/* Intel VT-d architecture specification, sections 8.3 and 8.3.1.
   Resolve explicit PCI scopes through segment-zero configuration space.
   The caller verifies the exact AR9565 endpoint and all relevant remappers. */
typedef unsigned (*Ar9565DmarReadConfig)(void *context, unsigned bdf, unsigned offset);

enum
{
    Ar9565DmarDrhdBytes = 16,
    Ar9565DmarScopeHeaderBytes = 6,
    Ar9565DmarPathBytes = 2,
    Ar9565DmarPciEndpoint = 1,
    Ar9565DmarPciSubHierarchy = 2,
};

static int ar9565_dmar_walk_scope(const unsigned char *scope, unsigned length, unsigned targetBdf,
    Ar9565DmarReadConfig readConfig, void *context)
{
    enum { PciId = 0, PciClassRevision = 8, PciHeader = 12, PciBridgeBusNumbers = 24 };
    unsigned bus = scope[5];
    unsigned lower = 0;
    unsigned upper = 255;
    unsigned targetBus = targetBdf >> 8;

    for (unsigned offset = Ar9565DmarScopeHeaderBytes; offset < length; offset += Ar9565DmarPathBytes)
    {
        unsigned bdf = (bus << 8) | ((unsigned)scope[offset] << 3) | scope[offset + 1];
        int last = offset + Ar9565DmarPathBytes == length;
        if (last && scope[0] == Ar9565DmarPciEndpoint)
            return bdf == targetBdf;

        if (!readConfig || (readConfig(context, bdf, PciId) & 0xffffu) == 0xffffu ||
            (readConfig(context, bdf, PciHeader) & 0x007f0000u) != 0x00010000u ||
            readConfig(context, bdf, PciClassRevision) >> 16 != 0x0604u)
            return -1;
        unsigned busNumbers = readConfig(context, bdf, PciBridgeBusNumbers);
        unsigned primary = busNumbers & 255u;
        unsigned secondary = (busNumbers >> 8) & 255u;
        unsigned subordinate = (busNumbers >> 16) & 255u;
        if (primary != bus || secondary == 0 || secondary > subordinate || secondary < lower ||
            subordinate > upper || (secondary <= bus && bus <= subordinate))
            return -1;
        if (targetBus < secondary || targetBus > subordinate)
            return 0;
        if (last)
            return 1;
        bus = secondary;
        lower = secondary;
        upper = subordinate;
    }
    return -1;
}

/* Return 1 when the AR9565 BDF is explicitly in this unit's scope, 0 when
   it is outside it, or -1 when the PCI topology or structure is invalid.
   INCLUDE_PCI_ALL and cross-unit conflicts are checked by the caller. */
static int ar9565_dmar_scope_matches(const unsigned char *drhd, unsigned bytes, unsigned targetBdf,
    Ar9565DmarReadConfig readConfig, void *context)
{
    if (!drhd || bytes < Ar9565DmarDrhdBytes || bytes > 65535u || targetBdf >= 65536u ||
        drhd[0] != 0 || drhd[1] != 0 || bytes != ((unsigned)drhd[2] | (unsigned)drhd[3] << 8))
        return -1;
    if (drhd[6] != 0 || drhd[7] != 0)
        return 0;

    int matched = 0;
    for (unsigned offset = Ar9565DmarDrhdBytes; offset < bytes;)
    {
        if (bytes - offset < Ar9565DmarScopeHeaderBytes)
            return -1;
        const unsigned char *scope = drhd + offset;
        unsigned length = scope[1];
        if (length < Ar9565DmarScopeHeaderBytes || length > bytes - offset)
            return -1;
        if (scope[0] == Ar9565DmarPciEndpoint || scope[0] == Ar9565DmarPciSubHierarchy)
        {
            if (length < Ar9565DmarScopeHeaderBytes + Ar9565DmarPathBytes ||
                (length - Ar9565DmarScopeHeaderBytes) % Ar9565DmarPathBytes != 0 || scope[3] != 0)
                return -1;
            for (unsigned path = Ar9565DmarScopeHeaderBytes; path < length; path += Ar9565DmarPathBytes)
                if (scope[path] > 31 || scope[path + 1] > 7)
                    return -1;
            int scopeMatch = ar9565_dmar_walk_scope(scope, length, targetBdf, readConfig, context);
            if (scopeMatch < 0)
                return -1;
            matched |= scopeMatch;
        }
        offset += length;
    }
    return matched;
}
