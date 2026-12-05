/* Temporary AHCI diagnostic for the supported Intel SATA controller, with
   one command slot and no filesystem or ATA write command. Register offsets
   and command engine transitions follow AHCI 1.3.1, sections 3 and 10.3. */
enum
{
    AhciClass = 0x010601,
    AhciLynxPoint = 0x9c038086,
    AhciIch9 = 0x29228086,
    AhciQemuSubsystem = 0x11001af4,
    AhciBarOffset = PCI_BAR0 + 5 * 4,
    AhciBarBytes = 2048,
    AhciCap = 0x00, AhciGhc = 0x04, AhciPi = 0x0c, AhciVersion = 0x10,
    AhciCap2 = 0x24, AhciBohc = 0x28,
    AhciHostReset = 1u, AhciEnable = 1u << 31,
    AhciHandoff = 1u, AhciBiosOwns = 1u, AhciBiosBusy = 1u << 4,
    AhciPortStart = 0x100, AhciPortStride = 0x80,
    AhciClb = 0x00, AhciClbu = 0x04, AhciFb = 0x08, AhciFbu = 0x0c,
    AhciIs = 0x10, AhciIe = 0x14, AhciCmd = 0x18, AhciTfd = 0x20,
    AhciSig = 0x24, AhciSsts = 0x28, AhciSact = 0x34, AhciCi = 0x38,
    AhciSt = 1u, AhciClo = 1u << 3, AhciFre = 1u << 4,
    AhciFr = 1u << 14, AhciCr = 1u << 15,
    AhciPortMultiplier = 1u << 17,
    AhciTfdBusy = (1u << 7) | (1u << 3),
    AhciPortErrors = (1u << 30) | (1u << 29) | (1u << 28) | (1u << 27) | (1u << 24),
    AhciInternalPortMask = (1u << 18) | (1u << 21), /* HPCP or ESP */
    AhciAtaSignature = 0x00000101,
    AhciIdentifyDevice = 0xec, AhciReadDmaExt = 0x25,
    AhciIdentifyBytes = 512, AhciMaxSectorBytes = 4096,
    AhciPollLimit = 2000000, AhciWaitTicks = 200,
    AhciAcpiViot = 0x544f4956u,
    AhciQemuI440Fx = 0x12378086u,
    AhciQemuFwSelector = 0x510, AhciQemuFwData = 0x511,
    AhciQemuFwFiles = 0x19, AhciQemuFwMaxFiles = 512,
    AhciQemuRawRecordBytes = 20, AhciQemuRawMapBytes = 64 * AhciQemuRawRecordBytes,
};

typedef struct BootAhciProbe
{
    char model[41];
    unsigned address, ids, port, sectorBytes;
    unsigned bar5, pciCommand;
    unsigned long long bytes;
    Ar9565DmaProof dmaProof;
    const char *status;
    int sectorRead;
    unsigned sectorCrc32;
} BootAhciProbe;

typedef struct AhciPortState
{
    unsigned clb, clbu, fb, fbu, interrupts, events, command;
} AhciPortState;

typedef struct AhciDmaMemory
{
    unsigned commandList[1024 / sizeof(unsigned)];
    unsigned char receivedFis[256];
    unsigned char commandFis[128];
    unsigned prdt[4];
    unsigned char buffer[AhciMaxSectorBytes];
} AhciDmaMemory;

typedef struct AhciQemuAcpi
{
    const unsigned char *firmwareMap;
    unsigned firmwareBytes, rawBytes;
    unsigned char rawMap[AhciQemuRawMapBytes];
} AhciQemuAcpi;

_Static_assert(__builtin_offsetof(AhciDmaMemory, commandFis) % 128 == 0, "AHCI command table alignment");
_Static_assert(__builtin_offsetof(AhciDmaMemory, prdt) - __builtin_offsetof(AhciDmaMemory, commandFis) == 128,
    "AHCI PRDT alignment");

/* Never allocated to another user, even if the HBA cannot be stopped. */
static AhciDmaMemory bootAhciDma __attribute__((aligned(1024)));
static int bootAhciQuarantined;

extern int boot_terminal_native_hardware(void) __asm__("boot_terminal_native_hardware");

static unsigned ahci_read(unsigned base, unsigned offset)
{
    return ar9565_platform_native_read(0, base, offset);
}

static void ahci_write(unsigned base, unsigned offset, unsigned value)
{
    ar9565_platform_native_write(0, base, offset, value);
}

static int ahci_wait_state(unsigned base, unsigned offset, unsigned mask, unsigned expected)
{
    unsigned start = boot_get_ticks();
    for (unsigned poll = 0; poll < AhciPollLimit; ++poll)
    {
        unsigned value = ahci_read(base, offset);
        if (value == ~0u)
            return 0;
        if ((value & mask) == expected)
            return 1;
        if (((boot_get_ticks() - start) & 0x7fffffffu) >= AhciWaitTicks)
            break;
        __asm__ volatile ("pause");
    }
    return 0;
}

static int ahci_wait_clear(unsigned base, unsigned offset, unsigned mask)
{
    return ahci_wait_state(base, offset, mask, 0);
}

static int ahci_pci_interrupts_disabled(unsigned bdf, unsigned command)
{
    if (!(command & (1u << 20))) /* PCI_STATUS capabilities bit. */
        return 1;
    unsigned offset = boot_pci_read(bdf, 0x34) & 255u;
    if (!offset)
        return 0;
    for (unsigned count = 0; offset && count < 48; ++count)
    {
        if (offset < 0x40 || offset > 0xfc || (offset & 3u))
            return 0;
        unsigned cap = boot_pci_read(bdf, offset);
        unsigned id = cap & 255u;
        if (id == 255 || (id == 5 && (cap & (1u << 16))) || (id == 17 && (cap & (1u << 31))))
            return 0;
        offset = (cap >> 8) & 255u;
    }
    return offset == 0;
}

static int ahci_set_pci_command(unsigned bdf, unsigned short command)
{
    boot_pci_write_command(bdf, command);
    unsigned check = boot_pci_read(bdf, PCI_COMMAND);
    unsigned mask = PCI_CMD_MEMORY | PCI_CMD_MASTER | PCI_CMD_MASK_INTX;
    return check != ~0u && (check & mask) == (command & mask);
}

static void ahci_fw_cfg_select(unsigned short selector)
{
    __asm__ volatile ("outw %w0, %w1" : : "a"(selector), "d"((unsigned short)AhciQemuFwSelector) : "memory");
}

static unsigned char ahci_fw_cfg_byte(void)
{
    unsigned char value;
    __asm__ volatile ("inb %w1, %0" : "=a"(value) : "d"((unsigned short)AhciQemuFwData) : "memory");
    return value;
}

/* QEMU fw_cfg's etc/e820 is emitted before SeaBIOS reserves its high table
   allocation as E820 type 2. Bound directory/record reads; never use fw_cfg
   DMA or write any fw_cfg data. */
static int ahci_qemu_raw_map(AhciQemuAcpi *memory)
{
    ahci_fw_cfg_select(0);
    static const char signature[] = "QEMU";
    for (unsigned index = 0; index < sizeof(signature) - 1; ++index)
        if (ahci_fw_cfg_byte() != signature[index])
            return 0;
    ahci_fw_cfg_select(AhciQemuFwFiles);
    unsigned count = 0;
    for (unsigned index = 0; index < 4; ++index)
        count = (count << 8) | ahci_fw_cfg_byte();
    if (!count || count > AhciQemuFwMaxFiles)
        return 0;

    unsigned selector = 0;
    static const char path[] = "etc/e820";
    for (unsigned file = 0; file < count; ++file)
    {
        unsigned size = 0, select = 0;
        for (unsigned index = 0; index < 4; ++index)
            size = (size << 8) | ahci_fw_cfg_byte();
        for (unsigned index = 0; index < 2; ++index)
            select = (select << 8) | ahci_fw_cfg_byte();
        ahci_fw_cfg_byte();
        ahci_fw_cfg_byte();
        int match = 1;
        for (unsigned index = 0; index < 56; ++index)
        {
            unsigned char character = ahci_fw_cfg_byte();
            if (index < sizeof(path) && character != path[index])
                match = 0;
        }
        if (!match)
            continue;
        if (selector || select < 0x20 || select >= 0x4000 || !size || size > sizeof(memory->rawMap) ||
            size % AhciQemuRawRecordBytes)
            return 0;
        selector = select;
        memory->rawBytes = size;
    }
    if (!selector)
        return 0;
    ahci_fw_cfg_select((unsigned short)selector);
    for (unsigned index = 0; index < memory->rawBytes; ++index)
        memory->rawMap[index] = ahci_fw_cfg_byte();
    return 1;
}

/* All overlapping records must agree with the requested policy and one
   record must positively cover the entire range. */
static int ahci_qemu_acpi_range(const unsigned char *map, unsigned length,
    unsigned physical, unsigned end, int firmware)
{
    int covered = 0;
    while (length)
    {
        unsigned prefix = firmware ? 4 : 0;
        if (length < prefix + AhciQemuRawRecordBytes)
            return 0;
        unsigned payload = firmware ? ar9565_platform_read_le32(map) : AhciQemuRawRecordBytes;
        if (payload < AhciQemuRawRecordBytes || payload > length - prefix)
            return 0;
        const unsigned char *record = map + prefix;
        unsigned long long begin = acpi_memory_u64(record);
        unsigned long long bytes = acpi_memory_u64(record + 8);
        if (bytes > ~0ull - begin)
            return 0;
        unsigned long long limit = begin + bytes;
        if (bytes && begin < end && physical < limit)
        {
            unsigned type = ar9565_platform_read_le32(record + 16);
            if (firmware ? (type < 2 || type > 4) : type != 1)
                return 0;
            if (begin <= physical && end <= limit)
                covered = 1;
        }
        map += prefix + payload;
        length -= prefix + payload;
    }
    return covered;
}

static const unsigned char *ahci_qemu_acpi_read(void *context, unsigned physical, unsigned bytes)
{
    const AhciQemuAcpi *memory = context;
    if (physical < 0x100000 || !bytes || bytes > ~0u - physical)
        return 0;
    unsigned end = physical + bytes;
    if ((ar9565BootFramebuffer && ar9565BootFramebufferEnd > ar9565BootFramebuffer &&
            physical < ar9565BootFramebufferEnd && ar9565BootFramebuffer < end) ||
        !ahci_qemu_acpi_range(memory->rawMap, memory->rawBytes, physical, end, 0) ||
        !ahci_qemu_acpi_range(memory->firmwareMap, memory->firmwareBytes, physical, end, 1))
        return 0;
    return (const unsigned char *)(__UINTPTR_TYPE__)physical;
}

/* This is deliberately tied to the reference BIOS-only i440FX TCG setup.
   A real SATA endpoint uses the generic BDF-specific DMA proof below. */
static Ar9565DmaProof ahci_qemu_identity(void)
{
    if (boot_pci_read(0, PCI_ID) != AhciQemuI440Fx || ar9565BootEfiBytes)
        return Ar9565DmaProofGuest;
    unsigned cr0;
    __asm__ volatile ("movl %%cr0, %0" : "=r"(cr0));
    if (cr0 & (1u << 31))
        return Ar9565DmaProofCpu;
    unsigned begin = ar9565BootMapBegin;
    unsigned end = ar9565BootMapEnd;
    if (!begin || end <= begin || end - begin > 0x100000u || end > 0x80000000u)
        return Ar9565DmaProofMap;
    if (!ar9565BootMb2Present || (ar9565BootRsdpSize != 20 && ar9565BootRsdpSize != 36) ||
        !ar9565_acpi_rsdp(ar9565BootRsdp))
        return Ar9565DmaProofRsdpInvalid;

    unsigned address = ar9565_platform_read_le32(ar9565BootRsdp + 16);
    unsigned stride = 4;
    if (ar9565BootRsdp[15] >= 2)
    {
        if (ar9565BootRsdpSize != 36 || ar9565_platform_read_le32(ar9565BootRsdp + 20) != 36 ||
            !ar9565_acpi_checksum(ar9565BootRsdp, 36) || ar9565_platform_read_le32(ar9565BootRsdp + 28))
            return Ar9565DmaProofRsdpInvalid;
        unsigned xsdt = ar9565_platform_read_le32(ar9565BootRsdp + 24);
        if (xsdt)
        {
            address = xsdt;
            stride = 8;
        }
    }

    AhciQemuAcpi memory;
    memory.firmwareMap = (const unsigned char *)(__UINTPTR_TYPE__)begin;
    memory.firmwareBytes = end - begin;
    if (!ahci_qemu_raw_map(&memory))
        return Ar9565DmaProofMap;
    unsigned length;
    const unsigned char *root = ar9565_acpi_table(ahci_qemu_acpi_read, &memory, address,
        stride == 8 ? AR9565_ACPI_XSDT : AR9565_ACPI_RSDT, 4096, &length, 0);
    if (!root || (length - AR9565_ACPI_HEADER_BYTES) % stride)
        return Ar9565DmaProofRoot;
    for (unsigned offset = AR9565_ACPI_HEADER_BYTES; offset < length; offset += stride)
    {
        address = ar9565_platform_read_le32(root + offset);
        if (stride == 8 && ar9565_platform_read_le32(root + offset + 4))
            return Ar9565DmaProofRoot;
        const unsigned char *entry = ahci_qemu_acpi_read(&memory, address, 4);
        if (!entry)
            return Ar9565DmaProofRoot;
        unsigned signature = ar9565_platform_read_le32(entry);
        if (signature == AR9565_ACPI_DMAR || signature == AR9565_ACPI_IVRS || signature == AhciAcpiViot)
            return Ar9565DmaProofGuest;
        unsigned entryLength;
        if (!ar9565_acpi_table(ahci_qemu_acpi_read, &memory, address, signature,
                AR9565_ACPI_MAX_LEGACY_CHILD_BYTES, &entryLength, 0))
            return Ar9565DmaProofRoot;
    }
    return Ar9565DmaProofVerified;
}

static Ar9565DmaProof ahci_identity(const BootPciDevice *device, int referenceQemu)
{
    if (referenceQemu)
        return ahci_qemu_identity();
    if (!ar9565BootMb2Present || !ar9565BootEfiBytes)
        return Ar9565DmaProofMap;
    Ar9565AcpiTrace trace = {0};
    return boot_ar9565_platform_identity_status(device->address, &trace);
}

static int ahci_port_commands_idle(unsigned port)
{
    return ahci_read(port, AhciCi) == 0 && ahci_read(port, AhciSact) == 0;
}

static int ahci_stop_port(unsigned port)
{
    unsigned command = ahci_read(port, AhciCmd);
    if (command == ~0u || (command & (AhciClo | 0xf0000000u)))
        return 0;
    ahci_write(port, AhciCmd, command & ~AhciSt);
    if (!ahci_wait_clear(port, AhciCmd, AhciCr | AhciSt))
        return 0;
    command = ahci_read(port, AhciCmd);
    if (command == ~0u || (command & (AhciClo | 0xf0000000u)))
        return 0;
    ahci_write(port, AhciCmd, command & ~AhciFre);
    return ahci_wait_clear(port, AhciCmd, AhciFr | AhciFre) && ahci_port_commands_idle(port);
}

static int ahci_start_port(unsigned port, unsigned command)
{
    if ((command & (AhciClo | 0xf0000000u)) || (command & (AhciSt | AhciFre)) == AhciSt)
        return 0;
    if (command & AhciFre)
        ahci_write(port, AhciCmd, command & ~AhciSt);
    if (command & AhciSt)
        ahci_write(port, AhciCmd, command);
    unsigned expected = (command & AhciFre ? AhciFre | AhciFr : 0) | (command & AhciSt ? AhciSt | AhciCr : 0);
    return ahci_wait_state(port, AhciCmd, AhciFre | AhciFr | AhciSt | AhciCr, expected);
}

static int ahci_port_addresses_match(unsigned port, unsigned list, unsigned listHigh, unsigned fis, unsigned fisHigh)
{
    return ahci_read(port, AhciClb) == list && ahci_read(port, AhciClbu) == listHigh &&
        ahci_read(port, AhciFb) == fis && ahci_read(port, AhciFbu) == fisHigh;
}

static int ahci_set_port_addresses(unsigned port, unsigned list, unsigned listHigh, unsigned fis, unsigned fisHigh)
{
    ahci_write(port, AhciClb, list);
    ahci_write(port, AhciClbu, listHigh);
    ahci_write(port, AhciFb, fis);
    ahci_write(port, AhciFbu, fisHigh);
    return ahci_port_addresses_match(port, list, listHigh, fis, fisHigh);
}

static void ahci_clear_bytes(void *memory, unsigned bytes)
{
    unsigned char *out = memory;
    for (unsigned index = 0; index < bytes; ++index)
        out[index] = 0;
}

/* The only issued operations are ATA IDENTIFY and a fixed one-sector LBA0
   read. A command header always describes a device-to-host data transfer. */
static int ahci_read_command(unsigned port, unsigned bus, unsigned command, unsigned bytes)
{
    const unsigned running = AhciSt | AhciCr | AhciFre | AhciFr;
    if ((command != AhciIdentifyDevice && command != AhciReadDmaExt) || !bytes || bytes > AhciMaxSectorBytes ||
        (ahci_read(port, AhciCmd) & (running | AhciClo)) != running || ahci_read(port, AhciIe) != 0 ||
        !ahci_port_addresses_match(port, bus, 0, bus + __builtin_offsetof(AhciDmaMemory, receivedFis), 0) ||
        !ahci_port_commands_idle(port) || !ahci_wait_clear(port, AhciTfd, AhciTfdBusy))
        return 0;

    AhciDmaMemory *dma = &bootAhciDma;
    ahci_clear_bytes(dma->commandFis, sizeof(dma->commandFis));
    ahci_clear_bytes(dma->buffer, bytes);
    dma->commandList[0] = 5 | (1u << 16); /* Five FIS words, one PRDT entry. */
    dma->commandList[1] = 0;
    dma->commandList[2] = bus + __builtin_offsetof(AhciDmaMemory, commandFis);
    dma->commandList[3] = 0;
    dma->prdt[0] = bus + __builtin_offsetof(AhciDmaMemory, buffer);
    dma->prdt[1] = dma->prdt[2] = 0;
    dma->prdt[3] = bytes - 1;
    dma->commandFis[0] = 0x27;
    dma->commandFis[1] = 0x80;
    dma->commandFis[2] = (unsigned char)command;
    if (command == AhciReadDmaExt)
    {
        dma->commandFis[7] = 0x40; /* LBA mode. All LBA bytes remain zero. */
        dma->commandFis[12] = 1;
    }

    ar9565_platform_native_fence(0);
    ahci_write(port, AhciCi, 1);
    if (!ahci_wait_clear(port, AhciCi, 1))
        return 0;
    ar9565_platform_native_fence(0);
    return !(ahci_read(port, AhciIs) & AhciPortErrors) && !(ahci_read(port, AhciTfd) & (AhciTfdBusy | 1)) &&
        *(volatile unsigned *)&dma->commandList[1] == bytes;
}

static unsigned ahci_word(const unsigned char *identify, unsigned word)
{
    return identify[2 * word] | ((unsigned)identify[2 * word + 1] << 8);
}

static int ahci_identify(BootAhciProbe *result, const unsigned char *identify)
{
    if ((ahci_word(identify, 0) & 0x8000) || !(ahci_word(identify, 49) & (1u << 9)) ||
        (ahci_word(identify, 83) & 0xc400) != 0x4400 || ahci_word(identify, 103))
        return 0;

    if (identify[510] == 0xa5)
    {
        unsigned sum = 0;
        for (unsigned index = 0; index < AhciIdentifyBytes; ++index)
            sum += identify[index];
        if (sum & 255u)
            return 0;
    }

    unsigned long long sectors = ahci_word(identify, 100) | ((unsigned long long)ahci_word(identify, 101) << 16) |
        ((unsigned long long)ahci_word(identify, 102) << 32);
    if (!sectors)
        return 0;
    unsigned sectorBytes = 512;
    if ((ahci_word(identify, 106) & 0xd000) == 0x5000)
    {
        unsigned words = ahci_word(identify, 117) | (ahci_word(identify, 118) << 16);
        if (words <= 256 || words > AhciMaxSectorBytes / 2 || (words & (words - 1)))
            return 0;
        sectorBytes = words * 2;
    }

    unsigned length = 0;
    for (unsigned index = 0; index < 40; ++index)
    {
        unsigned ch = identify[54 + (index ^ 1u)];
        if (ch < 32 || ch > 126)
            return 0;
        if (ch != ' ' || length)
            result->model[length++] = (char)ch;
    }
    while (length && result->model[length - 1] == ' ')
        --length;
    result->model[length] = 0;
    if (!length)
        return 0;

    result->sectorBytes = sectorBytes;
    result->bytes = sectors * sectorBytes;
    return 1;
}

static unsigned ahci_crc32(const unsigned char *data, unsigned bytes)
{
    unsigned crc = ~0u;
    for (unsigned index = 0; index < bytes; ++index)
    {
        crc ^= data[index];
        for (unsigned bit = 0; bit < 8; ++bit)
            crc = (crc >> 1) ^ ((0u - (crc & 1u)) & 0xedb88320u);
    }
    return ~crc;
}

static int ahci_probe_port(const BootPciDevice *device, unsigned port, unsigned bus, unsigned originalCommand,
    int referenceQemu, BootAhciProbe *result)
{
    AhciPortState previous = {
        .clb = ahci_read(port, AhciClb), .clbu = ahci_read(port, AhciClbu),
        .fb = ahci_read(port, AhciFb), .fbu = ahci_read(port, AhciFbu),
        .interrupts = ahci_read(port, AhciIe), .events = ahci_read(port, AhciIs),
        .command = ahci_read(port, AhciCmd),
    };
    if ((previous.command & (AhciClo | AhciPortMultiplier | 0xf0000000u)) ||
        ((previous.command & (AhciSt | AhciFre)) == AhciSt) || (previous.events & AhciPortErrors) ||
        !ahci_port_commands_idle(port) || !ahci_wait_clear(port, AhciTfd, AhciTfdBusy))
    {
        result->status = "SATA port is busy or has a pending error.";
        return 0;
    }

    unsigned bdf = device->address;
    unsigned short maskedCommand = (unsigned short)(originalCommand | PCI_CMD_MASK_INTX);
    unsigned short stoppedPciCommand = maskedCommand & ~PCI_CMD_MASTER;
    if (!ahci_set_pci_command(bdf, maskedCommand))
    {
        ahci_set_pci_command(bdf, (unsigned short)originalCommand);
        result->status = "AHCI interrupt masking could not be verified.";
        return 0;
    }
    ahci_write(port, AhciIe, 0);
    if (!ahci_stop_port(port))
    {
        /* There are still no references to our buffer. Preserve the old
           addresses and refuse further attempts until restart. */
        if (!referenceQemu)
            ahci_set_pci_command(bdf, stoppedPciCommand);
        bootAhciQuarantined = 1;
        result->status = "Firmware command engine did not stop; restart before retrying.";
        return 0;
    }

    ahci_clear_bytes(&bootAhciDma, sizeof(bootAhciDma));
    int identified = 0;
    if (!ahci_set_port_addresses(port, bus, 0, bus + __builtin_offsetof(AhciDmaMemory, receivedFis), 0))
        result->status = "AHCI diagnostic DMA addresses did not read back.";
    else if (ahci_set_pci_command(bdf, maskedCommand | PCI_CMD_MASTER))
    {
        unsigned stoppedCommand = ahci_read(port, AhciCmd);
        if (ahci_start_port(port, stoppedCommand | AhciFre | AhciSt) &&
            ahci_read_command(port, bus, AhciIdentifyDevice, AhciIdentifyBytes) &&
            ahci_identify(result, bootAhciDma.buffer))
        {
            identified = 1;
            if (ahci_read_command(port, bus, AhciReadDmaExt, result->sectorBytes))
            {
                result->sectorCrc32 = ahci_crc32(bootAhciDma.buffer, result->sectorBytes);
                result->sectorRead = 1;
            }
        }
        result->status = !identified ? "ATA IDENTIFY failed or the disk format is unsupported." :
            result->sectorRead ? "Ready." : "Disk identified, but the LBA0 read could not be verified.";
    }
    else
        result->status = "AHCI bus mastering could not be verified.";

    if (!ahci_stop_port(port))
    {
        ahci_set_pci_command(bdf, stoppedPciCommand);
        bootAhciQuarantined = 1;
        result->status = "AHCI command engine is quarantined; restart before retrying.";
        return identified;
    }

    unsigned events = ahci_read(port, AhciIs);
    if (events != ~0u && (events & ~previous.events))
        ahci_write(port, AhciIs, events & ~previous.events);
    if (!referenceQemu)
    {
        /* ExitBootServices can release the firmware's old DMA buffers.
           Restore the inactive registers with the engine and interrupts off. */
        if (!ahci_set_pci_command(bdf, stoppedPciCommand) || ahci_read(port, AhciIe) != 0 ||
            !ahci_set_port_addresses(port, previous.clb, previous.clbu, previous.fb, previous.fbu))
        {
            bootAhciQuarantined = 1;
            result->status = "AHCI controller could not be left quiescent; restart before retrying.";
        }
        return identified;
    }
    if (!ahci_set_pci_command(bdf, maskedCommand) ||
        !ahci_set_port_addresses(port, previous.clb, previous.clbu, previous.fb, previous.fbu) ||
        !ahci_start_port(port, previous.command))
    {
        ahci_set_pci_command(bdf, stoppedPciCommand);
        bootAhciQuarantined = 1;
        result->status = "Original AHCI port state could not be restored; restart before retrying.";
        return identified;
    }
    ahci_write(port, AhciIe, previous.interrupts);
    if (!ahci_set_pci_command(bdf, (unsigned short)originalCommand) || ahci_read(port, AhciIe) != previous.interrupts)
    {
        bootAhciQuarantined = 1;
        result->status = "Original AHCI interrupt state did not restore; restart before retrying.";
    }
    return identified;
}

static int boot_ahci_probe(BootAhciProbe *result)
{
    *result = (BootAhciProbe){.address = ~0u, .port = ~0u, .status = "No supported Intel AHCI controller detected."};
    if (bootAhciQuarantined)
    {
        result->status = "AHCI driver is quarantined; restart before retrying.";
        return 0;
    }
    if (!boot_terminal_native_hardware())
    {
        result->status = "AHCI diagnostics require the hardware preview image.";
        return 0;
    }

    int qemu = boot_terminal_reference_qemu();
    BootPciDevice device;
    unsigned next = 0;
    while ((next = boot_pci_list(next, &device)) != 0)
    {
        if ((device.classRevision >> 8) == AhciClass && ((!qemu && device.ids == AhciLynxPoint) ||
            (qemu && device.ids == AhciIch9 && device.subsystem == AhciQemuSubsystem)))
            break;
    }
    if (!next)
        return 0;
    result->address = device.address;
    result->ids = device.ids;

    unsigned command = boot_pci_read(device.address, PCI_COMMAND);
    unsigned bar = boot_pci_read(device.address, AhciBarOffset);
    result->bar5 = bar;
    result->pciCommand = command & 0xffffu;
    unsigned base = bar & ~15u;
    if (command == ~0u || (boot_pci_read(device.address, PCI_HEADER) & 0x007f0000u) ||
        (bar & 15u) || base < 0x01000000u || (base & (AhciBarBytes - 1)))
    {
        result->status = "AHCI BAR5 does not describe a valid aligned PCI MMIO aperture.";
        return 0;
    }
    if (!ar9565_platform_native_memory(base, AhciBarBytes, 0))
    {
        result->status = "AHCI BAR5 overlaps RAM or an unverified region.";
        return 0;
    }
    if (!ar9565_platform_native_uncached(base, AhciBarBytes))
    {
        result->status = "AHCI BAR5 uncached MTRR type could not be verified.";
        return 0;
    }
    if (!(command & PCI_CMD_MEMORY))
    {
        result->status = "AHCI firmware left PCI memory decoding disabled.";
        return 0;
    }
    result->dmaProof = ahci_identity(&device, qemu);
    unsigned bus;
    if (result->dmaProof != Ar9565DmaProofVerified ||
        !ar9565_platform_native_map(0, &bootAhciDma, sizeof(bootAhciDma), &bus) || (bus & 1023u))
    {
        result->status = "AHCI identity DMA or reserved buffer could not be verified.";
        return 0;
    }
    if (!ahci_pci_interrupts_disabled(device.address, command))
    {
        result->status = "AHCI firmware message interrupts are still enabled.";
        return 0;
    }

    unsigned ghc = ahci_read(base, AhciGhc);
    unsigned version = ahci_read(base, AhciVersion);
    unsigned capabilities = ahci_read(base, AhciCap);
    unsigned ports = ahci_read(base, AhciPi);
    if (ghc == ~0u || (ghc & (AhciEnable | AhciHostReset)) != AhciEnable ||
        (version >> 16) != 1 || (version & 0xffffu) > 0x0301 || capabilities == ~0u ||
        ports == 0 || (ports & ~0x3fu))
    {
        result->status = "AHCI mode, controller version or port map is unsupported.";
        return 0;
    }
    if (version >= 0x00010200u && (ahci_read(base, AhciCap2) & AhciHandoff) &&
        (ahci_read(base, AhciBohc) & (AhciBiosOwns | AhciBiosBusy)))
    {
        result->status = "AHCI controller is still owned by firmware.";
        return 0;
    }

    result->status = "No active internal SATA disk detected.";
    for (unsigned index = 0; index < 6; ++index)
    {
        if (!(ports & (1u << index)))
            continue;
        unsigned port = base + AhciPortStart + index * AhciPortStride;
        if (!ahci_port_commands_idle(port))
        {
            result->status = "AHCI controller has pending firmware commands.";
            return 0;
        }
    }
    for (unsigned index = 0; index < 6; ++index)
    {
        if (!(ports & (1u << index)))
            continue;
        unsigned port = base + AhciPortStart + index * AhciPortStride;
        if ((ahci_read(port, AhciSsts) & 0xf0f) != 0x103 || ahci_read(port, AhciSig) != AhciAtaSignature ||
            (ahci_read(port, AhciCmd) & AhciInternalPortMask))
            continue;
        result->port = index;
        if (!qemu || !(command & PCI_CMD_MASTER))
        {
            for (unsigned peer = 0; peer < 6; ++peer)
            {
                if (peer == index || !(ports & (1u << peer)))
                    continue;
                unsigned peerPort = base + AhciPortStart + peer * AhciPortStride;
                if (ahci_read(peerPort, AhciCmd) & (AhciSt | AhciCr | AhciFre | AhciFr))
                {
                    result->status = "Another AHCI port still holds firmware DMA addresses.";
                    return 0;
                }
            }
        }
        return ahci_probe_port(&device, port, bus, command, qemu, result);
    }
    return 0;
}
