/* Bind the AR9565 transport to an x86 PCIe function and a private DMA pool.
   The caller serializes access and verifies identity DMA on this platform
   before permitting bus mastering. CPU identity mapping alone does not
   establish identity DMA through a host bridge or an IOMMU. */
enum
{
    AR9565_PLATFORM_PCI_IO = 1u,
    AR9565_PLATFORM_PCI_CAPABILITIES = 1u << 20,
    AR9565_PLATFORM_PCI_CAP_LIST = 0x34,
    AR9565_PLATFORM_PCI_CAP_MSI = 0x05,
    AR9565_PLATFORM_PCI_CAP_PCIE = 0x10,
    AR9565_PLATFORM_PCI_CAP_MSIX = 0x11,
    AR9565_PLATFORM_PCI_MSI_ENABLE = 0x0001,
    AR9565_PLATFORM_PCI_MSIX_ENABLE = 0x8000,
    AR9565_PLATFORM_PCI_CAP_PCIE_STATUS = 8,
    AR9565_PLATFORM_PCI_TRANSACTIONS_PENDING = 1u << 21,
    AR9565_PLATFORM_PCI_UNORDERED_DMA = (1u << 4) | (1u << 11),
    AR9565_PLATFORM_BAR_REQUIRED = 0x20048,
    AR9565_PLATFORM_BAR_MIN_ADDRESS = 0x100000,
    AR9565_PLATFORM_SREV = 0x4020,
    AR9565_PLATFORM_QSTATUS = 0x0a00,
    AR9565_PLATFORM_QSTATUS_PENDING = 3,
    AR9565_PLATFORM_BTCOEX_CONTROL = 0x18ac,
    AR9565_PLATFORM_MCI_ENABLED = 1u << 2,
    AR9565_PLATFORM_PCU_MISC = 0x8120,
    AR9565_PLATFORM_PCU_BT_ANT_PREVENT_RX = 1u << 20,
    AR9565_PLATFORM_RX_STRIDE = (BootAr9565DmaRxBytes + BootAr9565DmaAlign - 1) & ~(BootAr9565DmaAlign - 1),
    AR9565_PLATFORM_QUIESCE_POLLS = 100,
    AR9565_PLATFORM_QUIESCE_POLL_US = 100,
    AR9565_PLATFORM_TAKEOVER_POLL_US = 1000,
};

typedef enum BootAr9565ClaimFailure
{
    Ar9565ClaimOk,
    Ar9565ClaimEndpoint,
    Ar9565ClaimBusMaster,
    Ar9565ClaimCapability,
    Ar9565ClaimPending,
    Ar9565ClaimDmaPool,
    Ar9565ClaimDisableDecode,
    Ar9565ClaimBarSize,
    Ar9565ClaimBarRestore,
    Ar9565ClaimBarAccess,
    Ar9565ClaimBarCache,
    Ar9565ClaimDmaOrdering,
    Ar9565ClaimEnableDecode,
    Ar9565ClaimInterruptMode,
} BootAr9565ClaimFailure;

typedef struct BootAr9565ClaimTrace
{
    BootAr9565ClaimFailure failure;
    unsigned pciCommand;
    unsigned barLow;
    unsigned barHigh;
    unsigned barSize;
    unsigned maskLow;
    unsigned maskHigh;
    unsigned dmaPool;
} BootAr9565ClaimTrace;

typedef struct BootAr9565PlatformAccess
{
    void *context;
    unsigned (*readConfig)(void *context, unsigned bdf, unsigned offset);
    void (*writeConfig)(void *context, unsigned bdf, unsigned offset, unsigned value);
    void (*writeCommand)(void *context, unsigned bdf, unsigned short value);
    void (*writeMessageControl)(void *context, unsigned bdf, unsigned capability, unsigned short value);
    int (*validateMmio)(void *context, unsigned physical, unsigned bytes);
    int (*mapDma)(void *context, const void *pool, unsigned bytes, unsigned *busAddress);
    unsigned (*readRegister)(void *context, unsigned base, unsigned offset);
    void (*writeRegister)(void *context, unsigned base, unsigned offset, unsigned value);
    int (*delay)(void *context, unsigned microseconds);
    void (*fence)(void *context);
} BootAr9565PlatformAccess;

typedef struct BootAr9565PciCapabilities
{
    unsigned pcie;
    unsigned msi;
    unsigned msix;
} BootAr9565PciCapabilities;

typedef struct BootAr9565Platform
{
    BootAr9565PlatformAccess access;
    BootAr9565Io io;
    BootAr9565DmaSync sync;
    BootAr9565DmaRegion regions[BootAr9565DmaRegionCount];
    unsigned bdf;
    BootAr9565PciCapabilities capabilities;
    unsigned bar;
    unsigned barSize;
    unsigned short releaseCommand;
    unsigned short originalDeviceControl;
    unsigned short command;
    int identityVerified;
    int dmaEnabled;
    int ioFault;
    int quarantined;
} BootAr9565Platform;

typedef struct BootAr9565PlatformBuffers
{
    _Alignas(BootAr9565DmaAlign) unsigned char rx[2 * BootAr9565DmaRxSlots][AR9565_PLATFORM_RX_STRIDE];
    _Alignas(BootAr9565DmaAlign) unsigned char txDescriptor[BootAr9565DmaTxDescriptorBytes];
    _Alignas(BootAr9565DmaAlign) unsigned char txFrame[BootAr9565DmaFrameBytes];
    _Alignas(BootAr9565DmaAlign) unsigned char txStatus[BootAr9565DmaTxRingBytes];
} BootAr9565PlatformBuffers;

static BootAr9565PlatformBuffers bootAr9565PlatformBuffers;
static BootAr9565Platform *bootAr9565PlatformOwner;

static unsigned ar9565_platform_read(void *context, unsigned offset)
{
    BootAr9565Platform *platform = context;
    if (platform != bootAr9565PlatformOwner || platform->ioFault || platform->quarantined ||
        (offset & 3u) != 0 || offset > platform->barSize - 4)
        return ~0u;
    return platform->access.readRegister(platform->access.context, platform->bar, offset);
}

static void ar9565_platform_write(void *context, unsigned offset, unsigned value)
{
    BootAr9565Platform *platform = context;
    if (platform == bootAr9565PlatformOwner && !platform->ioFault && !platform->quarantined &&
        (offset & 3u) == 0 && offset <= platform->barSize - 4)
        platform->access.writeRegister(platform->access.context, platform->bar, offset, value);
}

static void ar9565_platform_delay(void *context, unsigned microseconds)
{
    BootAr9565Platform *platform = context;
    /* A device read flushes posted MMIO writes before the delay begins. */
    if (ar9565_platform_read(platform, AR9565_PLATFORM_SREV) == ~0u ||
        !platform->access.delay(platform->access.context, microseconds))
        platform->ioFault = 1;
}

static void ar9565_platform_fence(void *context)
{
    BootAr9565Platform *platform = context;
    platform->access.fence(platform->access.context);
}

static int ar9565_platform_capabilities(const BootAr9565PlatformAccess *access, unsigned bdf, unsigned command,
    BootAr9565PciCapabilities *caps)
{
    *caps = (BootAr9565PciCapabilities){0};
    if (!(command & AR9565_PLATFORM_PCI_CAPABILITIES))
        return 0;
    unsigned offset = access->readConfig(access->context, bdf, AR9565_PLATFORM_PCI_CAP_LIST) & 255;
    for (unsigned count = 0; offset != 0; ++count)
    {
        if (count == 48 || offset < 0x40 || offset > 0xfc || (offset & 3u) != 0)
            return 0;
        unsigned value = access->readConfig(access->context, bdf, offset);
        unsigned id = value & 255;
        if (id == 255)
            return 0;
        if (id == AR9565_PLATFORM_PCI_CAP_PCIE)
        {
            unsigned type = (value >> 20) & 15;
            if (caps->pcie != 0 || offset > 0xf4 || type > 1)
                return 0;
            caps->pcie = offset;
        }
        else if (id == AR9565_PLATFORM_PCI_CAP_MSI)
        {
            if (caps->msi != 0)
                return 0;
            caps->msi = offset;
        }
        else if (id == AR9565_PLATFORM_PCI_CAP_MSIX)
        {
            if (caps->msix != 0)
                return 0;
            caps->msix = offset;
        }
        offset = (value >> 8) & 255;
    }
    return caps->pcie != 0;
}

/* A raw bit in PCI_COMMAND masks only INTx. The MSI and MSI-X Message
   Control words each have an independent enable bit (Linux pci_regs.h). */
static int ar9565_platform_message_off(const BootAr9565PlatformAccess *access, unsigned bdf,
    unsigned capability, unsigned id, unsigned enableMask, int disable)
{
    if (capability == 0)
        return 1;
    void *context = access->context;
    unsigned value = access->readConfig(context, bdf, capability);
    if ((value & 255u) != id)
        return 0;
    unsigned control = value >> 16;
    if (control & enableMask)
    {
        if (!disable || !access->writeMessageControl)
            return 0;
        access->writeMessageControl(context, bdf, capability, (unsigned short)(control & ~enableMask));
        value = access->readConfig(context, bdf, capability);
    }
    return (value & 255u) == id && !(value & (enableMask << 16));
}

static int ar9565_platform_message_interrupts_off(const BootAr9565PlatformAccess *access, unsigned bdf,
    const BootAr9565PciCapabilities *caps, int disable)
{
    return ar9565_platform_message_off(access, bdf, caps->msi,
            AR9565_PLATFORM_PCI_CAP_MSI, AR9565_PLATFORM_PCI_MSI_ENABLE, disable) &&
        ar9565_platform_message_off(access, bdf, caps->msix,
            AR9565_PLATFORM_PCI_CAP_MSIX, AR9565_PLATFORM_PCI_MSIX_ENABLE, disable);
}

static int ar9565_platform_pci_command(const BootAr9565PlatformAccess *access, unsigned bdf, unsigned short command)
{
    access->writeCommand(access->context, bdf, command);
    unsigned check = access->readConfig(access->context, bdf, PCI_COMMAND);
    /* Some legacy devices hardwire unrelated bits in PCI_COMMAND. */
    enum { Relevant = AR9565_PLATFORM_PCI_IO | PCI_CMD_MEMORY | PCI_CMD_MASTER | PCI_CMD_MASK_INTX };
    return check != ~0u && (check & Relevant) == (command & Relevant);
}

static int ar9565_platform_pcie_control(const BootAr9565PlatformAccess *access, unsigned bdf,
    unsigned capability, unsigned short control)
{
    unsigned offset = capability + AR9565_PLATFORM_PCI_CAP_PCIE_STATUS;
    /* Status is W1C/RO, so write zeros in the upper half. Never set FLR. */
    access->writeConfig(access->context, bdf, offset, control & 0x7fffu);
    unsigned check = access->readConfig(access->context, bdf, offset);
    return check != ~0u && (check & AR9565_PLATFORM_PCI_UNORDERED_DMA) ==
        (control & AR9565_PLATFORM_PCI_UNORDERED_DMA);
}

/* Size BAR0 with both address decoding and mastering disabled. Restore the
   original assignment before any operation on the endpoint's registers. */
static int ar9565_platform_size_bar(const BootAr9565PlatformAccess *access, unsigned bdf, unsigned *bar,
    unsigned *size, BootAr9565ClaimTrace *trace)
{
    void *context = access->context;
    unsigned original = access->readConfig(context, bdf, PCI_BAR0);
    unsigned type = original & AR9565_PCI_BAR_MEMORY_TYPE;
    if ((type != AR9565_PCI_BAR_MEMORY_32 && type != AR9565_PCI_BAR_MEMORY_64) || (original & 8u))
        return 0;
    if (type == AR9565_PCI_BAR_MEMORY_64 && trace->barHigh != 0)
        return 0; /* Kernel and device DMA in this profile live below 4 GiB. */

    access->writeConfig(context, bdf, PCI_BAR0, ~0u);
    if (type == AR9565_PCI_BAR_MEMORY_64)
        access->writeConfig(context, bdf, PCI_BAR0 + 4, ~0u);
    unsigned mask = access->readConfig(context, bdf, PCI_BAR0) & ~(unsigned)AR9565_PCI_BAR_ADDRESS_FLAGS;
    unsigned highMask = ~0u;
    if (type == AR9565_PCI_BAR_MEMORY_64)
    {
        highMask = access->readConfig(context, bdf, PCI_BAR0 + 4);
        access->writeConfig(context, bdf, PCI_BAR0 + 4, 0);
    }
    access->writeConfig(context, bdf, PCI_BAR0, original);
    trace->maskLow = mask;
    trace->maskHigh = highMask;
    if (access->readConfig(context, bdf, PCI_BAR0) != original ||
        (type == AR9565_PCI_BAR_MEMORY_64 && access->readConfig(context, bdf, PCI_BAR0 + 4) != 0))
        return -1;

    unsigned bytes = 0u - mask;
    unsigned base = original & ~(unsigned)AR9565_PCI_BAR_ADDRESS_FLAGS;
    if (highMask != ~0u || bytes < AR9565_PLATFORM_BAR_REQUIRED || (bytes & (bytes - 1)) != 0 ||
        (base & (bytes - 1)) != 0 || base < AR9565_PLATFORM_BAR_MIN_ADDRESS || base > ~0u - bytes)
        return 0;
    *bar = base;
    *size = bytes;
    return 1;
}

static BootAr9565DmaRegion ar9565_platform_dma_region(unsigned char *pointer, unsigned poolBus, unsigned length)
{
    __UINTPTR_TYPE__ offset = (__UINTPTR_TYPE__)pointer - (__UINTPTR_TYPE__)&bootAr9565PlatformBuffers;
    return (BootAr9565DmaRegion){pointer, poolBus + (unsigned)offset, length};
}

static void ar9565_platform_dma_regions(BootAr9565Platform *platform, unsigned bus)
{
    BootAr9565PlatformBuffers *pool = &bootAr9565PlatformBuffers;
    for (unsigned row = 0; row < 2 * BootAr9565DmaRxSlots; ++row)
        platform->regions[row] = ar9565_platform_dma_region(pool->rx[row], bus, sizeof(pool->rx[row]));
    platform->regions[BootAr9565DmaTxDescriptor] =
        ar9565_platform_dma_region(pool->txDescriptor, bus, sizeof(pool->txDescriptor));
    platform->regions[BootAr9565DmaTxFrame] =
        ar9565_platform_dma_region(pool->txFrame, bus, sizeof(pool->txFrame));
    platform->regions[BootAr9565DmaTxStatus] =
        ar9565_platform_dma_region(pool->txStatus, bus, sizeof(pool->txStatus));
}

static int ar9565_platform_claim_access(BootAr9565Platform *platform, const BootPciDevice *device,
    int dmaIdentityVerified, int allowFirmwareTakeover, const BootAr9565PlatformAccess *access,
    BootAr9565ClaimTrace *trace)
{
    *trace = (BootAr9565ClaimTrace){.failure = Ar9565ClaimEndpoint};
    if (!platform || !device || !access || bootAr9565PlatformOwner ||
        device->address >= PCI_FUNCTION_COUNT || device->ids != AR9565_PCI_IDS ||
        device->classRevision >> 16 != AR9565_PCI_NETWORK_CLASS)
        return 0;
    void *context = access->context;
    unsigned bdf = device->address;
    if (access->readConfig(context, bdf, PCI_ID) != AR9565_PCI_IDS ||
        access->readConfig(context, bdf, PCI_CLASS_REVISION) >> 16 != AR9565_PCI_NETWORK_CLASS ||
        (access->readConfig(context, bdf, PCI_HEADER) & 0x007f0000u) != 0)
        return 0;
    unsigned command = access->readConfig(context, bdf, PCI_COMMAND);
    if (command == ~0u)
        return 0;
    trace->pciCommand = (unsigned short)command;
    trace->barLow = access->readConfig(context, bdf, PCI_BAR0);
    if ((trace->barLow & AR9565_PCI_BAR_MEMORY_TYPE) == AR9565_PCI_BAR_MEMORY_64)
        trace->barHigh = access->readConfig(context, bdf, PCI_BAR0 + 4);
    int firmwareMaster = (command & PCI_CMD_MASTER) != 0;
    if (firmwareMaster && (!allowFirmwareTakeover || !dmaIdentityVerified))
    {
        trace->failure = Ar9565ClaimBusMaster;
        return 0;
    }
    trace->failure = Ar9565ClaimCapability;
    BootAr9565PciCapabilities capabilities;
    if (!ar9565_platform_capabilities(access, bdf, command, &capabilities))
        return 0;
    /* Only the explicit UEFI handoff may revoke an inherited grant. Once
       taken over, release leaves the unhandled IRQs and BME disabled. */
    unsigned short releaseCommand = (unsigned short)((command | PCI_CMD_MASK_INTX) & ~PCI_CMD_MASTER);
    if (firmwareMaster && !ar9565_platform_pci_command(access, bdf, releaseCommand))
    {
        trace->failure = Ar9565ClaimBusMaster;
        return 0;
    }
    unsigned statusOffset = capabilities.pcie + AR9565_PLATFORM_PCI_CAP_PCIE_STATUS;
    trace->failure = Ar9565ClaimPending;
    unsigned deviceControl;
    for (unsigned attempt = 0; ; ++attempt)
    {
        deviceControl = access->readConfig(context, bdf, statusOffset);
        if (deviceControl == ~0u)
            return 0;
        if (!(deviceControl & AR9565_PLATFORM_PCI_TRANSACTIONS_PENDING))
            break;
        if (!allowFirmwareTakeover || !dmaIdentityVerified || attempt == AR9565_PLATFORM_QUIESCE_POLLS ||
            !access->delay(context, AR9565_PLATFORM_TAKEOVER_POLL_US))
            return 0;
    }

    unsigned bus = 0;
    trace->failure = Ar9565ClaimDmaPool;
    trace->dmaPool = (unsigned)(__UINTPTR_TYPE__)&bootAr9565PlatformBuffers;
    if (dmaIdentityVerified && (!access->mapDma(context, &bootAr9565PlatformBuffers,
            sizeof(bootAr9565PlatformBuffers), &bus) || !bus || (bus & (BootAr9565DmaAlign - 1)) != 0 ||
            bus > ~0u - sizeof(bootAr9565PlatformBuffers)))
        return 0;

    unsigned short disabled = releaseCommand &
        ~(AR9565_PLATFORM_PCI_IO | PCI_CMD_MEMORY | PCI_CMD_MASTER);
    trace->failure = Ar9565ClaimDisableDecode;
    if (!ar9565_platform_pci_command(access, bdf, disabled))
    {
        ar9565_platform_pci_command(access, bdf, releaseCommand);
        return 0;
    }
    trace->failure = Ar9565ClaimInterruptMode;
    if (!ar9565_platform_message_interrupts_off(access, bdf, &capabilities, 1))
        return 0;
    unsigned bar;
    unsigned size;
    trace->failure = Ar9565ClaimBarSize;
    int sized = ar9565_platform_size_bar(access, bdf, &bar, &size, trace);
    if (sized < 0)
    {
        trace->failure = Ar9565ClaimBarRestore;
        return 0; /* An assignment that failed to restore must never decode. */
    }
    if (sized > 0)
    {
        trace->barSize = size;
        trace->failure = Ar9565ClaimBarAccess;
    }
    if (sized == 0 || !access->validateMmio(context, bar, size))
    {
        ar9565_platform_pci_command(access, bdf, releaseCommand);
        return 0;
    }
    unsigned short originalControl = (unsigned short)deviceControl;
    int changeControl = dmaIdentityVerified && (originalControl & AR9565_PLATFORM_PCI_UNORDERED_DMA);
    int ordered = !changeControl || ar9565_platform_pcie_control(access, bdf, capabilities.pcie,
        originalControl & ~AR9565_PLATFORM_PCI_UNORDERED_DMA);
    trace->failure = ordered ? Ar9565ClaimEnableDecode : Ar9565ClaimDmaOrdering;
    if (!ordered || !ar9565_platform_pci_command(access, bdf, disabled | PCI_CMD_MEMORY))
    {
        if (changeControl)
            ar9565_platform_pcie_control(access, bdf, capabilities.pcie, originalControl);
        ar9565_platform_pci_command(access, bdf, releaseCommand);
        return 0;
    }

    *platform = (BootAr9565Platform)
    {
        .access = *access,
        .io = {platform, ar9565_platform_read, ar9565_platform_write, ar9565_platform_delay},
        .sync = {platform, ar9565_platform_fence, ar9565_platform_fence},
        .bdf = bdf,
        .capabilities = capabilities,
        .bar = bar,
        .barSize = size,
        .releaseCommand = releaseCommand,
        .originalDeviceControl = originalControl,
        .command = disabled | PCI_CMD_MEMORY,
        .identityVerified = dmaIdentityVerified != 0,
    };
    if (dmaIdentityVerified)
        ar9565_platform_dma_regions(platform, bus);
    bootAr9565PlatformOwner = platform;
    trace->failure = Ar9565ClaimOk;
    return 1;
}

static int boot_ar9565_platform_enable_dma(BootAr9565Platform *platform, const BootAr9565Dma *dma)
{
    if (!platform || platform != bootAr9565PlatformOwner || !platform->identityVerified ||
        platform->dmaEnabled || platform->ioFault || platform->quarantined ||
        !dma || dma->state != BootAr9565DmaPrepared || dma->io.context != platform ||
        !boot_ar9565_dma_regions_valid(platform->regions))
        return 0;
    for (unsigned index = 0; index < BootAr9565DmaRegionCount; ++index)
        if (dma->regions[index].cpu != platform->regions[index].cpu || dma->regions[index].bus != platform->regions[index].bus)
            return 0;
    unsigned command = platform->access.readConfig(platform->access.context, platform->bdf, PCI_COMMAND);
    unsigned deviceControl = platform->access.readConfig(platform->access.context, platform->bdf,
        platform->capabilities.pcie + AR9565_PLATFORM_PCI_CAP_PCIE_STATUS);
    unsigned diag = ar9565_platform_read(platform, AR9565_DMA_DIAG);
    unsigned coexistence = ar9565_platform_read(platform, AR9565_PLATFORM_BTCOEX_CONTROL);
    unsigned pcuMisc = ar9565_platform_read(platform, AR9565_PLATFORM_PCU_MISC);
    if ((command & (PCI_CMD_MASTER | PCI_CMD_MEMORY | PCI_CMD_MASK_INTX)) != (PCI_CMD_MEMORY | PCI_CMD_MASK_INTX) ||
        (deviceControl & (AR9565_PLATFORM_PCI_UNORDERED_DMA | AR9565_PLATFORM_PCI_TRANSACTIONS_PENDING)) ||
        diag == ~0u || diag == 0xdeadbeefu || (diag & AR9565_DMA_DIAG_RX_BLOCK) != AR9565_DMA_DIAG_RX_BLOCK ||
        coexistence == ~0u || coexistence == 0xdeadbeefu || (coexistence & AR9565_PLATFORM_MCI_ENABLED) ||
        pcuMisc == ~0u || pcuMisc == 0xdeadbeefu || (pcuMisc & AR9565_PLATFORM_PCU_BT_ANT_PREVENT_RX) ||
        !ar9565_platform_message_interrupts_off(&platform->access, platform->bdf, &platform->capabilities, 0))
        return 0;

    /* An unsuccessful status read cannot prove that the write was ignored. */
    platform->dmaEnabled = 1;
    platform->access.fence(platform->access.context);
    return ar9565_platform_pci_command(&platform->access, platform->bdf, platform->command | PCI_CMD_MASTER);
}

static int ar9565_platform_mac_idle(BootAr9565Platform *platform)
{
    unsigned rx = ar9565_platform_read(platform, AR9565_DMA_CR);
    unsigned tx = ar9565_platform_read(platform, AR9565_DMA_TX_ENABLE);
    if ((rx & AR9565_DMA_RX_ENABLED) || (tx & AR9565_DMA_TX_ENABLE_MASK))
        return 0;
    for (unsigned queue = 0; queue < 10; ++queue)
        if (ar9565_platform_read(platform, AR9565_PLATFORM_QSTATUS + 4 * queue) & AR9565_PLATFORM_QSTATUS_PENDING)
            return 0;
    return 1;
}

static int boot_ar9565_platform_prepare_dma(BootAr9565Platform *platform)
{
    if (!platform || platform != bootAr9565PlatformOwner || !platform->identityVerified ||
        platform->dmaEnabled || platform->ioFault || platform->quarantined)
        return 0;
    unsigned command = platform->access.readConfig(platform->access.context, platform->bdf, PCI_COMMAND);
    if ((command & (PCI_CMD_MASTER | PCI_CMD_MEMORY | PCI_CMD_MASK_INTX)) != (PCI_CMD_MEMORY | PCI_CMD_MASK_INTX) ||
        !ar9565_platform_mac_idle(platform))
        return 0;
    unsigned diag = ar9565_platform_read(platform, AR9565_DMA_DIAG);
    if (diag == ~0u || diag == 0xdeadbeefu || (diag & AR9565_DMA_DIAG_RX_BLOCK) != AR9565_DMA_DIAG_RX_BLOCK)
        return 0;
    /* ath9k's MCI shutdown turns off coexistence DMA. ArcticC never sets up
       the companion Bluetooth message rings, so they must stay disabled. */
    unsigned coexistence = ar9565_platform_read(platform, AR9565_PLATFORM_BTCOEX_CONTROL);
    if (coexistence == ~0u || coexistence == 0xdeadbeefu)
        return 0;
    if (coexistence & AR9565_PLATFORM_MCI_ENABLED)
    {
        ar9565_platform_write(platform, AR9565_PLATFORM_BTCOEX_CONTROL, 0);
        coexistence = ar9565_platform_read(platform, AR9565_PLATFORM_BTCOEX_CONTROL);
    }
    if (coexistence == ~0u || coexistence == 0xdeadbeefu || (coexistence & AR9565_PLATFORM_MCI_ENABLED))
        return 0;

    /* With MCI off, do not let the 2.4 GHz INI's Bluetooth antenna gate
       prevent Wi-Fi reception. ath9k clears this same PCU bit when it takes
       ownership of coexistence (ar9003_mci.c and btcoex.c). */
    unsigned pcuMisc = ar9565_platform_read(platform, AR9565_PLATFORM_PCU_MISC);
    if (pcuMisc == ~0u || pcuMisc == 0xdeadbeefu)
        return 0;
    if (pcuMisc & AR9565_PLATFORM_PCU_BT_ANT_PREVENT_RX)
    {
        ar9565_platform_write(platform, AR9565_PLATFORM_PCU_MISC, pcuMisc & ~(unsigned)AR9565_PLATFORM_PCU_BT_ANT_PREVENT_RX);
        pcuMisc = ar9565_platform_read(platform, AR9565_PLATFORM_PCU_MISC);
    }
    return pcuMisc != ~0u && pcuMisc != 0xdeadbeefu && !(pcuMisc & AR9565_PLATFORM_PCU_BT_ANT_PREVENT_RX);
}

/* Called after the transport has requested a MAC stop. The static pool is
   never released if the NIC or PCIe reports outstanding transactions. */
static int boot_ar9565_platform_quiesce(BootAr9565Platform *platform)
{
    if (!platform || platform != bootAr9565PlatformOwner || platform->quarantined)
        return 0;
    int idle = !platform->dmaEnabled;
    for (unsigned attempt = 0; !idle && attempt < AR9565_PLATFORM_QUIESCE_POLLS; ++attempt)
    {
        idle = ar9565_platform_mac_idle(platform);
        if (!idle)
            ar9565_platform_delay(platform, AR9565_PLATFORM_QUIESCE_POLL_US);
        if (platform->ioFault)
            break;
    }

    if (!ar9565_platform_pci_command(&platform->access, platform->bdf, platform->command) || !idle)
        goto failed;
    for (unsigned attempt = 0; attempt < AR9565_PLATFORM_QUIESCE_POLLS; ++attempt)
    {
        unsigned status = platform->access.readConfig(platform->access.context, platform->bdf,
            platform->capabilities.pcie + AR9565_PLATFORM_PCI_CAP_PCIE_STATUS);
        if (status != ~0u && !(status & AR9565_PLATFORM_PCI_TRANSACTIONS_PENDING))
        {
            /* Let a final posted DMA write retire after the producer stopped. */
            ar9565_platform_fence(platform);
            if (platform->dmaEnabled)
                ar9565_platform_delay(platform, AR9565_PLATFORM_QUIESCE_POLL_US);
            if (!platform->ioFault || !platform->dmaEnabled)
            {
                platform->dmaEnabled = 0;
                return 1;
            }
            break;
        }
        ar9565_platform_delay(platform, AR9565_PLATFORM_QUIESCE_POLL_US);
        if (platform->ioFault)
            break;
    }

failed:
    platform->quarantined = 1;
    return 0;
}

static int boot_ar9565_platform_release(BootAr9565Platform *platform)
{
    if (!boot_ar9565_platform_quiesce(platform))
        return 0;
    if (platform->identityVerified && (platform->originalDeviceControl & AR9565_PLATFORM_PCI_UNORDERED_DMA) &&
        !ar9565_platform_pcie_control(&platform->access, platform->bdf, platform->capabilities.pcie,
            platform->originalDeviceControl))
    {
        platform->quarantined = 1;
        return 0;
    }
    if (!ar9565_platform_message_interrupts_off(&platform->access, platform->bdf, &platform->capabilities, 1) ||
        !ar9565_platform_pci_command(&platform->access, platform->bdf, platform->releaseCommand))
    {
        platform->quarantined = 1;
        return 0;
    }
    bootAr9565PlatformOwner = 0;
    return 1;
}

static unsigned ar9565_platform_read_le32(const unsigned char *data)
{
    return (unsigned)data[0] | (unsigned)data[1] << 8 |
        (unsigned)data[2] << 16 | (unsigned)data[3] << 24;
}

static int ar9565_platform_memory_range(const unsigned char *map, unsigned mapLength,
    unsigned physical, unsigned bytes, int dmaRam)
{
    if (!map || !mapLength || !bytes || physical > ~0u - bytes)
        return 0;
    unsigned end = physical + bytes;
    unsigned covered = physical;
    unsigned previous;
    do
    {
        previous = covered;
        for (unsigned offset = 0; offset < mapLength;)
        {
            if (mapLength - offset < 24)
                return 0;
            const unsigned char *record = map + offset;
            unsigned recordLength = ar9565_platform_read_le32(record);
            if (recordLength < 20 || recordLength > mapLength - offset - 4)
                return 0;
            unsigned long long start = ar9565_platform_read_le32(record + 4) |
                (unsigned long long)ar9565_platform_read_le32(record + 8) << 32;
            unsigned long long length = ar9565_platform_read_le32(record + 12) |
                (unsigned long long)ar9565_platform_read_le32(record + 16) << 32;
            if (start > ~0ull - length)
                return 0;
            unsigned long long limit = start + length;
            if (length && start < end && physical < limit)
            {
                unsigned type = ar9565_platform_read_le32(record + 20);
                if (type != (dmaRam ? 1u : 2u))
                    return 0;
                if (dmaRam && start <= covered && limit > covered)
                    covered = limit > end ? end : (unsigned)limit;
            }
            offset += recordLength + 4;
        }
    } while (dmaRam && covered < end && covered > previous);
    return !dmaRam || covered == end;
}

typedef const unsigned char *(*Ar9565AcpiRead)(void *context, unsigned physical, unsigned bytes);
typedef int (*Ar9565VtdDisabled)(void *context, unsigned registerBase);
#include "FreestandingAr9565DmarScope.c"
#include "FreestandingAr9565AmdDma.c"
#include "FreestandingAcpiMemory.c"
#include "FreestandingAr9565HaswellMemory.c"

typedef enum Ar9565DmaProof
{
    Ar9565DmaProofNone,
    Ar9565DmaProofVerified,
    Ar9565DmaProofCpu,
    Ar9565DmaProofGuest,
    Ar9565DmaProofMap,
    Ar9565DmaProofRsdpMissing,
    Ar9565DmaProofRsdpInvalid,
    Ar9565DmaProofRoot,
    Ar9565DmaProofTableMissing,
    Ar9565DmaProofTableInvalid,
    Ar9565DmaProofScope,
    Ar9565DmaProofRegisters,
    Ar9565DmaProofTranslationActive,
} Ar9565DmaProof;

typedef enum Ar9565AcpiFailure
{
    Ar9565AcpiOk,
    Ar9565AcpiAddressWidth,
    Ar9565AcpiReadDenied,
    Ar9565AcpiWrongSignature,
    Ar9565AcpiInvalidLength,
    Ar9565AcpiInvalidChecksum,
    Ar9565AcpiConflictingRemapper,
} Ar9565AcpiFailure;

typedef struct Ar9565AcpiTrace
{
    unsigned signature;
    unsigned entry;
    unsigned addressLow;
    unsigned addressHigh;
    unsigned bytes;
    BootAcpiMemoryTrace memory;
    unsigned remapperSignature;
    unsigned remapperAddress;
    unsigned legacyChildAddress;
    Ar9565HaswellReadCheck haswellReadCheck;
    Ar9565AcpiFailure failure;
} Ar9565AcpiTrace;

enum
{
    AR9565_ACPI_HEADER_BYTES = 36,
    AR9565_ACPI_DMAR_HEADER_BYTES = 48,
    AR9565_ACPI_MAX_TABLE_BYTES = 1024 * 1024,
    AR9565_ACPI_MAX_LEGACY_CHILD_BYTES = 64 * 1024,
    AR9565_ACPI_RSDP_MAX_SCAN_BYTES = 16 * 1024 * 1024,
    AR9565_ACPI_DMAR = 0x52414d44u,
    AR9565_ACPI_IVRS = 0x53525649u,
    AR9565_ACPI_RSDT = 0x54445352u,
    AR9565_ACPI_XSDT = 0x54445358u,
};

static int ar9565_acpi_checksum(const unsigned char *table, unsigned bytes)
{
    unsigned sum = 0;
    for (unsigned index = 0; index < bytes; ++index)
        sum += table[index];
    return (sum & 255) == 0;
}

static int ar9565_acpi_rsdp(const unsigned char *candidate)
{
    return candidate && ar9565_platform_read_le32(candidate) == 0x20445352u &&
        ar9565_platform_read_le32(candidate + 4) == 0x20525450u && ar9565_acpi_checksum(candidate, 20);
}

static unsigned ar9565_acpi_scan_rsdp(const unsigned char *map, unsigned mapLength, Ar9565AcpiRead read, void *context)
{
    unsigned found = 0;
    unsigned scanned = 0;
    while (mapLength >= 24)
    {
        unsigned recordLength = ar9565_platform_read_le32(map);
        if (recordLength < 20 || recordLength > mapLength - 4)
            return 0;
        unsigned type = ar9565_platform_read_le32(map + 20);
        if ((type == 3 || type == 4) && !ar9565_platform_read_le32(map + 8) &&
            !ar9565_platform_read_le32(map + 16))
        {
            unsigned start = ar9565_platform_read_le32(map + 4);
            unsigned size = ar9565_platform_read_le32(map + 12);
            if (size > AR9565_ACPI_RSDP_MAX_SCAN_BYTES - scanned || start > ~0u - size)
                return 0;
            scanned += size;
            const unsigned char *range = size >= 20 ? read(context, start, size) : 0;
            if (range)
                for (unsigned offset = (16 - (start & 15)) & 15; offset <= size - 20; offset += 16)
                    if (ar9565_acpi_rsdp(range + offset))
                    {
                        if (found != 0 && found != start + offset)
                            return 0;
                        found = start + offset;
                    }
        }
        map += recordLength + 4;
        mapLength -= recordLength + 4;
    }
    return mapLength == 0 ? found : 0;
}

static void ar9565_acpi_trace_address(Ar9565AcpiTrace *trace, unsigned signature, unsigned entry,
    unsigned low, unsigned high)
{
    if (trace)
        *trace = (Ar9565AcpiTrace){.signature = signature, .entry = entry, .addressLow = low,
            .addressHigh = high, .memory = {.e820Type = ~0u, .efiType = ~0u}};
}

static void ar9565_acpi_trace_failure(Ar9565AcpiTrace *trace, Ar9565AcpiFailure reason)
{
    if (trace)
        trace->failure = reason;
}

static const unsigned char *ar9565_acpi_read(Ar9565AcpiRead read, void *context,
    Ar9565AcpiTrace *trace, unsigned address, unsigned bytes)
{
    if (trace)
        trace->bytes = bytes;
    const unsigned char *data = address ? read(context, address, bytes) : 0;
    if (!data)
        ar9565_acpi_trace_failure(trace, Ar9565AcpiReadDenied);
    return data;
}

static const unsigned char *ar9565_acpi_table(Ar9565AcpiRead read, void *context, unsigned address,
    unsigned signature, unsigned maxBytes, unsigned *length, Ar9565AcpiTrace *trace)
{
    const unsigned char *header = ar9565_acpi_read(read, context, trace, address, AR9565_ACPI_HEADER_BYTES);
    if (!header)
        return 0;
    if (ar9565_platform_read_le32(header) != signature)
    {
        ar9565_acpi_trace_failure(trace, Ar9565AcpiWrongSignature);
        return 0;
    }
    unsigned bytes = ar9565_platform_read_le32(header + 4);
    if (bytes < AR9565_ACPI_HEADER_BYTES || bytes > maxBytes)
    {
        ar9565_acpi_trace_failure(trace, Ar9565AcpiInvalidLength);
        return 0;
    }
    const unsigned char *table = ar9565_acpi_read(read, context, trace, address, bytes);
    if (!table)
        return 0;
    if (!ar9565_acpi_checksum(table, bytes))
    {
        ar9565_acpi_trace_failure(trace, Ar9565AcpiInvalidChecksum);
        return 0;
    }
    *length = bytes;
    return table;
}

static const unsigned char *ar9565_acpi_legacy_child(Ar9565AcpiRead read, void *context,
    unsigned address, Ar9565AcpiTrace *trace)
{
    const unsigned char *signature = read(context, address, 4);
    if (!signature)
        return 0;
    for (unsigned index = 0; index < 4; ++index)
    {
        if (signature[index] < 0x21 || signature[index] > 0x7e)
        {
            ar9565_acpi_trace_failure(trace, Ar9565AcpiWrongSignature);
            return 0;
        }
    }
    unsigned bytes;
    return ar9565_acpi_table(read, context, address, ar9565_platform_read_le32(signature),
        AR9565_ACPI_MAX_LEGACY_CHILD_BYTES, &bytes, trace);
}

static Ar9565DmaProof ar9565_acpi_find_remapper(Ar9565AcpiRead read, Ar9565AcpiRead readLegacyChild, void *context,
    const unsigned char *rsdp, unsigned rsdpBytes, unsigned signature,
    const unsigned char **out, unsigned *outBytes, Ar9565AcpiTrace *trace)
{
    if (!rsdp)
        return Ar9565DmaProofRsdpMissing;
    if (rsdpBytes < 20 || !ar9565_acpi_rsdp(rsdp))
        return Ar9565DmaProofRsdpInvalid;
    unsigned rootAddress = ar9565_platform_read_le32(rsdp + 16);
    unsigned rootHigh = 0;
    unsigned pointerBytes = 4;
    if (rsdp[15] >= 2)
    {
        if (rsdpBytes < 36)
            return Ar9565DmaProofRsdpInvalid;
        unsigned bytes = ar9565_platform_read_le32(rsdp + 20);
        if (bytes < 36 || bytes > rsdpBytes || !ar9565_acpi_checksum(rsdp, bytes))
            return Ar9565DmaProofRsdpInvalid;
        unsigned xsdt = ar9565_platform_read_le32(rsdp + 24);
        rootHigh = ar9565_platform_read_le32(rsdp + 28);
        if (xsdt || rootHigh)
        {
            rootAddress = xsdt;
            pointerBytes = 8;
        }
    }

    unsigned rootSignature = pointerBytes == 8 ? AR9565_ACPI_XSDT : AR9565_ACPI_RSDT;
    ar9565_acpi_trace_address(trace, rootSignature, 0, rootAddress, rootHigh);
    if (rootHigh)
    {
        ar9565_acpi_trace_failure(trace, Ar9565AcpiAddressWidth);
        return Ar9565DmaProofRoot;
    }
    unsigned length;
    const unsigned char *root = ar9565_acpi_table(read, context, rootAddress, rootSignature,
        AR9565_ACPI_MAX_TABLE_BYTES, &length, trace);
    if (!root)
        return Ar9565DmaProofRoot;
    if ((length - AR9565_ACPI_HEADER_BYTES) % pointerBytes != 0)
    {
        ar9565_acpi_trace_failure(trace, Ar9565AcpiInvalidLength);
        return Ar9565DmaProofRoot;
    }
    unsigned remapper = 0;
    unsigned remapperEntry = 0;
    unsigned legacyChildAddress = 0;
    Ar9565AcpiTrace firstBlocked;
    int blocked = 0;
    for (unsigned offset = AR9565_ACPI_HEADER_BYTES; offset < length; offset += pointerBytes)
    {
        unsigned address = ar9565_platform_read_le32(root + offset);
        unsigned high = pointerBytes == 8 ? ar9565_platform_read_le32(root + offset + 4) : 0;
        if (!address && !high)
            continue;
        unsigned entry = (offset - AR9565_ACPI_HEADER_BYTES) / pointerBytes + 1;
        ar9565_acpi_trace_address(trace, rootSignature, entry, address, high);
        const unsigned char *header = 0;
        if (high)
            ar9565_acpi_trace_failure(trace, Ar9565AcpiAddressWidth);
        else
        {
            header = ar9565_acpi_read(read, context, trace, address, 4);
            if (!header && readLegacyChild && rootSignature == AR9565_ACPI_XSDT)
            {
                header = ar9565_acpi_legacy_child(readLegacyChild, context, address, trace);
                if (header)
                    legacyChildAddress = address;
            }
        }
        if (!header)
        {
            if (!trace)
                return Ar9565DmaProofRoot;
            if (!blocked)
                firstBlocked = *trace;
            blocked = 1;
            continue;
        }
        unsigned found = ar9565_platform_read_le32(header);
        if (found != AR9565_ACPI_DMAR && found != AR9565_ACPI_IVRS)
            continue;
        if (found != signature || (remapper && remapper != address))
        {
            ar9565_acpi_trace_failure(trace, Ar9565AcpiConflictingRemapper);
            return Ar9565DmaProofTableInvalid;
        }
        remapper = address;
        remapperEntry = entry;
    }
    /* A signature from a readable entry helps diagnose the failure. An
       unreadable entry still makes the complete remapping proof impossible. */
    if (blocked)
    {
        *trace = firstBlocked;
        if (remapper)
        {
            trace->remapperSignature = signature;
            trace->remapperAddress = remapper;
        }
        return Ar9565DmaProofRoot;
    }
    if (!remapper)
        return Ar9565DmaProofTableMissing;
    ar9565_acpi_trace_address(trace, signature, remapperEntry, remapper, 0);
    if (trace)
        trace->legacyChildAddress = legacyChildAddress;
    const unsigned char *table = ar9565_acpi_table(read, context, remapper, signature,
        AR9565_ACPI_MAX_TABLE_BYTES, &length, trace);
    if (!table)
        return Ar9565DmaProofTableInvalid;
    *out = table;
    *outBytes = length;
    return Ar9565DmaProofVerified;
}

static Ar9565DmaProof ar9565_acpi_dmar_status(const unsigned char *dmar, unsigned length,
    Ar9565VtdDisabled disabled, Ar9565DmarReadConfig readConfig, void *context, unsigned bdf)
{
    if (!dmar || length < AR9565_ACPI_DMAR_HEADER_BYTES)
        return Ar9565DmaProofTableInvalid;

    int includeAllSegment0 = 0;
    int explicitScope = 0;
    for (unsigned offset = AR9565_ACPI_DMAR_HEADER_BYTES; offset < length;)
    {
        if (length - offset < 4)
            return Ar9565DmaProofTableInvalid;
        const unsigned char *unit = dmar + offset;
        unsigned type = (unsigned)unit[0] | (unsigned)unit[1] << 8;
        unsigned bytes = (unsigned)unit[2] | (unsigned)unit[3] << 8;
        if (bytes < 4 || bytes > length - offset)
            return Ar9565DmaProofTableInvalid;
        if (type == 0) /* DMA Remapping Hardware Unit Definition */
        {
            if (bytes < 16)
                return Ar9565DmaProofTableInvalid;
            if (unit[6] != 0 || unit[7] != 0)
            {
                offset += bytes;
                continue; /* This PCI mechanism can only address segment zero. */
            }
            unsigned base = ar9565_platform_read_le32(unit + 8);
            if (!base || (base & 4095u) || ar9565_platform_read_le32(unit + 12))
                return Ar9565DmaProofTableInvalid;
            int result = disabled(context, base);
            if (result != 1)
                return result < 0 ? Ar9565DmaProofTranslationActive : Ar9565DmaProofRegisters;
            if (unit[4] & 1)
            {
                if (includeAllSegment0)
                    return Ar9565DmaProofTableInvalid;
                includeAllSegment0 = 1;
            }
            if (bdf <= 0xffffu)
            {
                int matched = ar9565_dmar_scope_matches(unit, bytes, bdf, readConfig, context);
                if (matched < 0 || (matched && explicitScope))
                    return Ar9565DmaProofTableInvalid;
                explicitScope |= matched;
            }
        }
        offset += bytes;
    }
    /* PCI configuration mechanism 1 is restricted to segment zero. */
    return includeAllSegment0 || explicitScope ? Ar9565DmaProofVerified : Ar9565DmaProofScope;
}

static const unsigned char *ar9565_acpi_read_rsdp(Ar9565AcpiRead read, void *context,
    unsigned address, unsigned *length)
{
    *length = 0;
    if (!address)
        return 0;
    const unsigned char *rsdp = read(context, address, 20);
    if (!rsdp)
        return 0;
    *length = 20;
    if (rsdp[15] < 2)
        return rsdp;
    const unsigned char *extended = read(context, address, 36);
    if (extended)
    {
        unsigned bytes = ar9565_platform_read_le32(extended + 20);
        if (bytes >= 36 && bytes <= 4096)
        {
            const unsigned char *whole = read(context, address, bytes);
            if (whole)
            {
                *length = bytes;
                return whole;
            }
        }
    }
    return rsdp;
}

static int ar9565_acpi_verified_vtd(Ar9565AcpiRead read, Ar9565VtdDisabled disabled, void *context, unsigned rsdpAddress)
{
    unsigned rsdpLength, tableLength;
    const unsigned char *rsdp = ar9565_acpi_read_rsdp(read, context, rsdpAddress, &rsdpLength);
    const unsigned char *dmar;
    return ar9565_acpi_find_remapper(read, 0, context, rsdp, rsdpLength, AR9565_ACPI_DMAR, &dmar, &tableLength, 0)
        == Ar9565DmaProofVerified && ar9565_acpi_dmar_status(dmar, tableLength, disabled, 0, context, ~0u)
        == Ar9565DmaProofVerified;
}

#if defined(__i386__)

/* These labels are emitted before the compiler support unit in the flat
   kernel. The boot memory code has validated the Multiboot memory map. */
extern const unsigned ar9565BootMapBegin __asm__("boot_map_begin");
extern const unsigned ar9565BootMapEnd __asm__("boot_map_end");
extern const unsigned ar9565BootFramebuffer __asm__("boot_framebuffer_address");
extern const unsigned ar9565BootFramebufferEnd __asm__("boot_framebuffer_end");
extern const unsigned char ar9565BootRsdp[36] __asm__("boot_multiboot2_rsdp");
extern const unsigned ar9565BootRsdpSize __asm__("boot_multiboot2_rsdp_size");
extern const unsigned ar9565BootMb2Present __asm__("boot_multiboot2_present");
extern const unsigned ar9565BootEfiMap __asm__("boot_multiboot2_efi_map");
extern const unsigned ar9565BootEfiBytes __asm__("boot_multiboot2_efi_bytes");
extern const unsigned ar9565BootEfiStride __asm__("boot_multiboot2_efi_stride");
static Ar9565AcpiTrace bootAr9565AcpiTrace;

static void ar9565_platform_cpuid(unsigned leaf, unsigned *eax, unsigned *edx)
{
    unsigned unusedEbx;
    unsigned unusedEcx;
    __asm__ volatile ("cpuid" : "=a"(*eax), "=b"(unusedEbx), "=c"(unusedEcx), "=d"(*edx) : "0"(leaf), "2"(0));
}

static int ar9565_platform_has_cpuid(void)
{
    unsigned original;
    unsigned changed;
    __asm__ volatile ("pushfl\n\tpopl %0\n\tmovl %0, %1\n\txorl $0x200000, %1\n\t"
        "pushl %1\n\tpopfl\n\tpushfl\n\tpopl %1\n\tpushl %0\n\tpopfl"
        : "=&r"(original), "=&r"(changed) : : "cc", "memory");
    return ((original ^ changed) & (1u << 21)) != 0;
}

static unsigned long long ar9565_platform_read_msr(unsigned index)
{
    unsigned low;
    unsigned high;
    __asm__ volatile ("rdmsr" : "=a"(low), "=d"(high) : "c"(index));
    return (unsigned long long)high << 32 | low;
}

#include "FreestandingAr9565Mtrr.c"

static unsigned long long ar9565_platform_native_mtrr(void *context, unsigned msr)
{
    (void)context;
    return ar9565_platform_read_msr(msr);
}

/* With paging off, the endpoint and remapper register accesses inherit MTRRs. */
static int ar9565_platform_native_uncached(unsigned physical, unsigned size)
{
    unsigned eax;
    unsigned edx;
    ar9565_platform_cpuid(0, &eax, &edx);
    if (eax < 1)
        return 0;
    ar9565_platform_cpuid(1, &eax, &edx);
    if ((edx & ((1u << 5) | (1u << 12))) != ((1u << 5) | (1u << 12)))
        return 0;
    unsigned physicalBits = 36;
    ar9565_platform_cpuid(0x80000000u, &eax, &edx);
    if (eax >= 0x80000008u)
    {
        ar9565_platform_cpuid(0x80000008u, &eax, &edx);
        physicalBits = eax & 255;
    }
    return ar9565_mtrr_uncached(ar9565_platform_native_mtrr, 0, physicalBits, physical, size);
}

static int ar9565_platform_native_memory(unsigned physical, unsigned size, int dmaRam)
{
    unsigned start = ar9565BootMapBegin;
    unsigned end = ar9565BootMapEnd;
    if (!start || end <= start || end - start > 0x100000u || end > 0x80000000u ||
        !ar9565_platform_memory_range((const unsigned char *)(__UINTPTR_TYPE__)start,
            end - start, physical, size, dmaRam))
        return 0;
    return ar9565BootFramebuffer == 0 || ar9565BootFramebufferEnd <= ar9565BootFramebuffer ||
        ar9565BootFramebuffer >= physical + size || physical >= ar9565BootFramebufferEnd;
}

static unsigned ar9565_platform_native_read_config(void *context, unsigned bdf, unsigned offset)
{
    (void)context;
    return boot_pci_read(bdf, offset);
}

static void ar9565_platform_native_write_config(void *context, unsigned bdf, unsigned offset, unsigned value)
{
    (void)context;
    unsigned selector = 0x80000000u | (bdf << 8) | offset;
    unsigned short port = PCI_CONFIG_ADDRESS;
    __asm__ volatile ("pushfl\n\tcli\n\toutl %%eax, %%dx\n\taddw $4, %%dx\n\tmovl %%ecx, %%eax\n\t"
        "outl %%eax, %%dx\n\tpopfl" : "+a"(selector), "+d"(port) : "c"(value) : "cc", "memory");
}

static void ar9565_platform_native_command(void *context, unsigned bdf, unsigned short command)
{
    (void)context;
    boot_pci_write_command(bdf, command);
}

static void ar9565_platform_native_message_control(void *context, unsigned bdf, unsigned capability, unsigned short control)
{
    (void)context;
    unsigned selector = 0x80000000u | (bdf << 8) | capability;
    unsigned short port = PCI_CONFIG_ADDRESS;
    /* Message Control is the upper word of the capability header DWORD. */
    __asm__ volatile ("pushfl\n\tcli\n\toutl %%eax, %%dx\n\taddw $6, %%dx\n\tmovw %%cx, %%ax\n\toutw %%ax, %%dx\n\tpopfl"
        : "+a"(selector), "+d"(port) : "c"(control) : "cc", "memory");
}

static int ar9565_platform_native_mmio(void *context, unsigned physical, unsigned size)
{
    if (!ar9565_platform_native_memory(physical, size, 0))
        return 0;
    int uncached = ar9565_platform_native_uncached(physical, size);
    if (!uncached && context)
        ((BootAr9565ClaimTrace *)context)->failure = Ar9565ClaimBarCache;
    return uncached;
}

static int ar9565_platform_native_map(void *context, const void *pool, unsigned size, unsigned *busAddress)
{
    (void)context;
    unsigned physical = (unsigned)(__UINTPTR_TYPE__)pool;
    if (!ar9565_platform_native_memory(physical, size, 1))
        return 0;
    *busAddress = physical; /* The claimant supplied the host-bridge identity contract. */
    return 1;
}

static unsigned ar9565_platform_native_read(void *context, unsigned base, unsigned offset)
{
    (void)context;
    return *(const volatile unsigned *)(__UINTPTR_TYPE__)(base + offset);
}

static const unsigned char *ar9565_acpi_native_read(void *context, unsigned physical, unsigned bytes)
{
    unsigned mapBegin = ar9565BootMapBegin;
    unsigned mapEnd = ar9565BootMapEnd;
    if (!mapBegin || mapEnd <= mapBegin || mapEnd - mapBegin > 0x100000u || mapEnd > 0x80000000u)
        return 0;
    Ar9565AcpiTrace *trace = context;
    const unsigned char *map = (const unsigned char *)(__UINTPTR_TYPE__)mapBegin;
    const unsigned char *efiMap = (const unsigned char *)(__UINTPTR_TYPE__)ar9565BootEfiMap;
    int readable = boot_acpi_memory_readable(map, mapEnd - mapBegin, efiMap, ar9565BootEfiBytes,
        ar9565BootEfiStride, physical, bytes, trace ? &trace->memory : 0);
    return readable ? (const unsigned char *)(__UINTPTR_TYPE__)physical : 0;
}

static const unsigned char *ar9565_acpi_native_read_legacy_child(void *context, unsigned physical, unsigned bytes)
{
    Ar9565AcpiTrace *trace = context;
    trace->haswellReadCheck = Ar9565HaswellReadFirmwareMap;
    unsigned begin = ar9565BootMapBegin;
    unsigned end = ar9565BootMapEnd;
    if (!begin || end <= begin || end - begin > 0x100000u || end > 0x80000000u ||
        !boot_acpi_memory_check((const unsigned char *)(__UINTPTR_TYPE__)begin, end - begin,
            (const unsigned char *)(__UINTPTR_TYPE__)ar9565BootEfiMap, ar9565BootEfiBytes, ar9565BootEfiStride,
            physical, bytes, 0, AcpiMemoryHaswellReserved))
        return 0;
    trace->haswellReadCheck = Ar9565HaswellReadFramebuffer;
    if (ar9565BootFramebuffer && ar9565BootFramebufferEnd > ar9565BootFramebuffer &&
        ar9565BootFramebuffer < physical + bytes && physical < ar9565BootFramebufferEnd)
        return 0;
    trace->haswellReadCheck = ar9565_haswell_acpi_dram(ar9565_platform_native_read_config, 0, physical, bytes);
    if (trace->haswellReadCheck != Ar9565HaswellReadAllowed)
        return 0;
    /* A firmware-relocated local xAPIC aperture can override the host decode. */
    trace->haswellReadCheck = Ar9565HaswellReadApic;
    unsigned eax, edx;
    ar9565_platform_cpuid(1, &eax, &edx);
    const unsigned apicAndMsr = (1u << 9) | (1u << 5);
    if ((edx & apicAndMsr) != apicAndMsr)
        return 0;
    unsigned long long apic = ar9565_platform_read_msr(0x1b);
    if ((apic & 0xc00u) == 0x800u &&
        !ar9565_haswell_disjoint(physical, physical + bytes, apic & 0x000ffffffffff000ull, 4096))
        return 0;
    trace->haswellReadCheck = Ar9565HaswellReadAllowed;
    return (const unsigned char *)(__UINTPTR_TYPE__)physical;
}

static int ar9565_acpi_native_vtd_disabled(void *context, unsigned registerBase)
{
    if (!ar9565_platform_native_mmio(context, registerBase, 4096))
        return 0;
    unsigned version = ar9565_platform_native_read(context, registerBase, 0);
    unsigned status = ar9565_platform_native_read(context, registerBase, 0x1c);
    /* Intel VT-d GSTS reports translation at bit 31 and interrupt
       remapping at bit 25. Bits 22:0 are hardwired zero. */
    if (version < 0x10 || version > 0xff || (status & 0x007fffffu) != 0)
        return 0;
    return (status & 0x82000000u) != 0 ? -1 : 1;
}

/* Prefer the RSDP copied by the loader. On a Multiboot1 entry, restrict
   discovery to map-verified ACPI reclaim and NVS ranges. */
static Ar9565DmaProof boot_ar9565_platform_identity_status(unsigned bdf, Ar9565AcpiTrace *trace)
{
    trace->failure = Ar9565AcpiOk;
    trace->legacyChildAddress = 0;
    trace->haswellReadCheck = Ar9565HaswellReadNotRun;
    unsigned cr0;
    __asm__ volatile ("movl %%cr0, %0" : "=r"(cr0));
    if ((cr0 & (1u << 31)) || !ar9565_platform_has_cpuid())
        return Ar9565DmaProofCpu;
    unsigned eax, ebx, ecx, edx;
    __asm__ volatile ("cpuid" : "=a"(eax), "=b"(ebx), "=c"(ecx), "=d"(edx) : "0"(0), "2"(0));
    int intel = ebx == 0x756e6547u && edx == 0x49656e69u && ecx == 0x6c65746eu;
    int amd = ebx == 0x68747541u && edx == 0x69746e65u && ecx == 0x444d4163u;
    if (eax < 1 || (!intel && !amd))
        return Ar9565DmaProofCpu;
    __asm__ volatile ("cpuid" : "=a"(eax), "=b"(ebx), "=c"(ecx), "=d"(edx) : "0"(1), "2"(0));
    if (ecx & (1u << 31))
        return Ar9565DmaProofGuest; /* A guest cannot attest its outer DMA mapping. */
    unsigned begin = ar9565BootMapBegin;
    unsigned end = ar9565BootMapEnd;
    if (!begin || end <= begin || end - begin > 0x100000u || end > 0x80000000u)
        return Ar9565DmaProofMap;
    const unsigned char *map = (const unsigned char *)(__UINTPTR_TYPE__)begin;
    unsigned length = ar9565BootRsdpSize;
    if (length != 0 && length != 20 && length != sizeof(ar9565BootRsdp))
        return Ar9565DmaProofRsdpInvalid;
    const unsigned char *rsdp = ar9565BootRsdp;
    if (length == 0)
    {
        unsigned address = ar9565_acpi_scan_rsdp(map, end - begin, ar9565_acpi_native_read, 0);
        rsdp = ar9565_acpi_read_rsdp(ar9565_acpi_native_read, 0, address, &length);
    }
    unsigned tableLength;
    const unsigned char *table;
    Ar9565AcpiRead legacyChild = intel && ar9565BootMb2Present && ar9565BootEfiBytes ?
        ar9565_acpi_native_read_legacy_child : 0;
    Ar9565DmaProof result = ar9565_acpi_find_remapper(ar9565_acpi_native_read, legacyChild, trace, rsdp, length,
        intel ? AR9565_ACPI_DMAR : AR9565_ACPI_IVRS, &table, &tableLength, trace);
    if (result != Ar9565DmaProofVerified)
        return result;
    if (intel)
        return ar9565_acpi_dmar_status(table, tableLength, ar9565_acpi_native_vtd_disabled,
            ar9565_platform_native_read_config, 0, bdf);
    if (bdf > 0xffffu)
        return Ar9565DmaProofScope;
    const Ar9565AmdDmaAccess access =
    {
        .readConfig = ar9565_platform_native_read_config,
        .validateMmio = ar9565_platform_native_mmio,
        .readMmio = ar9565_platform_native_read,
    };
    switch (ar9565_amd_ivrs_prove(table, tableLength, bdf, &access))
    {
    case Ar9565AmdDmaVerified: return Ar9565DmaProofVerified;
    case Ar9565AmdDmaNoCoverage: return Ar9565DmaProofScope;
    case Ar9565AmdDmaUnreadable: return Ar9565DmaProofRegisters;
    case Ar9565AmdDmaActive: return Ar9565DmaProofTranslationActive;
    default: return Ar9565DmaProofTableInvalid;
    }
}

static void ar9565_platform_native_write(void *context, unsigned base, unsigned offset, unsigned value)
{
    (void)context;
    *(volatile unsigned *)(__UINTPTR_TYPE__)(base + offset) = value;
}

static unsigned char ar9565_platform_port_read(unsigned short port)
{
    unsigned char value;
    __asm__ volatile ("inb %w1, %0" : "=a"(value) : "Nd"(port) : "memory");
    return value;
}

static void ar9565_platform_port_write(unsigned short port, unsigned char value)
{
    __asm__ volatile ("outb %0, %w1" : : "a"(value), "Nd"(port) : "memory");
}

static int ar9565_platform_native_delay(void *context, unsigned microseconds)
{
    (void)context;
    enum { PitMode = 0x43, PitChannel2 = 0x42, PitGate = 0x61, GateWritable = 0x0f, CounterGate = 1, CounterOut = 1u << 5 };
    while (microseconds != 0)
    {
        unsigned duration = microseconds <= 50000 ? microseconds : 50000;
        unsigned count = (duration * 1194 + 999) / 1000; /* Rounded up at 1.194 MHz. */
        /* Intel PCH NMI_SC requires zero in the upper status bits on writes. */
        unsigned char gate = ar9565_platform_port_read(PitGate) & GateWritable;
        if ((gate & 3) != 0)
            return 0; /* Preserve legacy speaker/timer use. Channel 0 is independent. */
        ar9565_platform_port_write(PitMode, 0xb0);
        ar9565_platform_port_write(PitChannel2, (unsigned char)count);
        ar9565_platform_port_write(PitChannel2, (unsigned char)(count >> 8));
        ar9565_platform_port_write(PitGate, gate | CounterGate);
        unsigned polls = 0;
        while (!(ar9565_platform_port_read(PitGate) & CounterOut))
            if (++polls == 1000000)
                break;
        ar9565_platform_port_write(PitGate, gate);
        if (polls == 1000000)
            return 0;
        microseconds -= duration;
    }
    return 1;
}

static void ar9565_platform_native_fence(void *context)
{
    (void)context;
    __asm__ volatile ("lock; addl $0, (%%esp)" : : : "cc", "memory");
}

static int boot_ar9565_platform_claim(BootAr9565Platform *platform, const BootPciDevice *device,
    int dmaIdentityVerified, BootAr9565ClaimTrace *trace)
{
    unsigned cr0;
    __asm__ volatile ("movl %%cr0, %0" : "=r"(cr0));
    if ((cr0 & (1u << 31)) || !ar9565_platform_has_cpuid())
    {
        *trace = (BootAr9565ClaimTrace){.failure = Ar9565ClaimEndpoint};
        return 0;
    }
    const BootAr9565PlatformAccess access =
    {
        .context = trace,
        .readConfig = ar9565_platform_native_read_config,
        .writeConfig = ar9565_platform_native_write_config,
        .writeCommand = ar9565_platform_native_command,
        .writeMessageControl = ar9565_platform_native_message_control,
        .validateMmio = ar9565_platform_native_mmio,
        .mapDma = ar9565_platform_native_map,
        .readRegister = ar9565_platform_native_read,
        .writeRegister = ar9565_platform_native_write,
        .delay = ar9565_platform_native_delay,
        .fence = ar9565_platform_native_fence,
    };
    int firmwareExited = ar9565BootMb2Present && ar9565BootEfiBytes != 0;
    return ar9565_platform_claim_access(platform, device, dmaIdentityVerified, firmwareExited, &access, trace);
}

#endif
