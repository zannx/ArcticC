/* Terminal formatting and argument handling for the freestanding network. */
typedef struct NetCommandArgument
{
    const char *text;
    unsigned length;
} NetCommandArgument;

extern int boot_network_command_argument(NetCommandArgument *argument) __asm__("boot_network_command_argument");
extern void boot_network_command_write(const char *text, unsigned length) __asm__("boot_network_command_write");

int boot_network_command_pci(void) __asm__("boot_network_command_pci");
int boot_network_command_ahci(void) __asm__("boot_network_command_ahci");
int boot_network_command_net(void) __asm__("boot_network_command_net");
int boot_network_command_wifi(void) __asm__("boot_network_command_wifi");
int boot_network_command_usb(void) __asm__("boot_network_command_usb");
int boot_network_command_http(void) __asm__("boot_network_command_http");
int boot_network_command_update(void) __asm__("boot_network_command_update");

static int boot_update_command(int operation);

#define NET_CMD_WRITE(literal) boot_network_command_write(literal, sizeof(literal) - 1)

static int net_cmd_equals(NetCommandArgument argument, const char *expected)
{
    unsigned offset = 0;
    while (offset < argument.length && *expected != '\0')
    {
        char ch = argument.text[offset++];
        if (ch >= 'A' && ch <= 'Z')
            ch += 'a' - 'A';
        if (ch != *expected++)
            return 0;
    }
    return offset == argument.length && *expected == '\0';
}

int boot_network_command_update(void)
{
    static const char *const operations[] = {"check", "download", "status", "discard"};
    NetCommandArgument argument, extra;
    if (boot_network_command_argument(&argument) == 1 && boot_network_command_argument(&extra) == 0)
    {
        for (unsigned index = 0; index < sizeof(operations) / sizeof(operations[0]); ++index)
            if (net_cmd_equals(argument, operations[index]))
                return boot_update_command((int)index);
    }
    NET_CMD_WRITE("Usage: update check | download | status | discard\n");
    return 1;
}

static void net_cmd_hex(unsigned value, unsigned digits)
{
    static const char hex[] = "0123456789abcdef";
    char text[8];
    for (unsigned index = digits; index != 0; value >>= 4)
        text[--index] = hex[value & 15];
    boot_network_command_write(text, digits);
}

static void net_cmd_hex64(unsigned long long value)
{
    unsigned high = (unsigned)(value >> 32);
    if (high)
        net_cmd_hex(high, 8);
    net_cmd_hex((unsigned)value, 8);
}

static void net_cmd_text(const char *text)
{
    unsigned length = 0;
    while (text[length] != '\0')
        ++length;
    boot_network_command_write(text, length);
}

static void net_cmd_unsigned(unsigned value)
{
    char digits[10];
    unsigned offset = sizeof(digits);
    do
    {
        digits[--offset] = (char)('0' + value % 10);
        value /= 10;
    } while (value);
    boot_network_command_write(digits + offset, sizeof(digits) - offset);
}

static void net_cmd_unsigned64(unsigned long long value)
{
    char digits[20];
    unsigned offset = sizeof(digits);
    do
    {
        /* Divide by ten without a 64-bit division runtime on freestanding x86. */
        unsigned long long quotient = 0;
        unsigned remainder = 0;
        for (unsigned bit = 0; bit < 64; ++bit)
        {
            remainder = (remainder << 1) | (unsigned)(value >> 63);
            value <<= 1;
            quotient <<= 1;
            if (remainder >= 10)
            {
                remainder -= 10;
                quotient |= 1;
            }
        }
        digits[--offset] = (char)('0' + remainder);
        value = quotient;
    } while (value);
    boot_network_command_write(digits + offset, sizeof(digits) - offset);
}

static void net_cmd_pci_location(unsigned address)
{
    net_cmd_hex(address >> 8, 2);
    NET_CMD_WRITE(":");
    net_cmd_hex(address >> 3 & 31, 2);
    NET_CMD_WRITE(".");
    net_cmd_hex(address & 7, 1);
}

static void net_cmd_hardware_id(unsigned vendor, unsigned device)
{
    net_cmd_hex(vendor, 4);
    NET_CMD_WRITE(":");
    net_cmd_hex(device, 4);
}

int boot_network_command_pci(void)
{
    NetCommandArgument subcommand;
    if (boot_network_command_argument(&subcommand) != 1 || !net_cmd_equals(subcommand, "list") ||
        boot_network_command_argument(&subcommand) != 0)
    {
        NET_CMD_WRITE("Usage: pci list\n");
        return 1;
    }

    NET_CMD_WRITE("PCI address  Vendor:Device  Class   Subsystem\n");
    BootPciDevice device;
    unsigned next = 0;
    while ((next = boot_pci_list(next, &device)) != 0)
    {
        net_cmd_pci_location(device.address);
        NET_CMD_WRITE("      ");
        net_cmd_hardware_id(device.ids & 0xffffu, device.ids >> 16);
        NET_CMD_WRITE("      ");
        net_cmd_hex(device.classRevision >> 8, 6);
        NET_CMD_WRITE("  ");
        if (device.subsystem != 0)
            net_cmd_hardware_id(device.subsystem & 0xffffu, device.subsystem >> 16);
        else
            NET_CMD_WRITE("-");
        const char *driver = boot_net_driver_name(&device);
        const BootWifiChip *chip = boot_wifi_identify(device.ids & 0xffffu, device.ids >> 16);
        if (driver != 0 || chip != 0)
        {
            NET_CMD_WRITE("  ");
            net_cmd_text(driver != 0 ? driver : chip->name);
        }
        NET_CMD_WRITE("\n");
    }
    return 1;
}

int boot_network_command_ahci(void)
{
    NetCommandArgument subcommand;
    if (boot_network_command_argument(&subcommand) != 1 || !net_cmd_equals(subcommand, "probe") ||
        boot_network_command_argument(&subcommand) != 0)
    {
        NET_CMD_WRITE("Usage: ahci probe\n");
        return 1;
    }

    NET_CMD_WRITE("AHCI read-only probe.\n");
    BootAhciProbe result;
    int identified = boot_ahci_probe(&result);
    if (result.address <= 0xffffu)
    {
        NET_CMD_WRITE("AHCI controller: ");
        net_cmd_pci_location(result.address);
        NET_CMD_WRITE(" ");
        net_cmd_hardware_id(result.ids & 0xffffu, result.ids >> 16);
        if (result.port < 32)
        {
            NET_CMD_WRITE(" | port ");
            net_cmd_unsigned(result.port);
        }
        NET_CMD_WRITE("\n");
        if (!identified)
        {
            NET_CMD_WRITE("AHCI BAR5: 0x");
            net_cmd_hex(result.bar5, 8);
            NET_CMD_WRITE(" | PCI command: 0x");
            net_cmd_hex(result.pciCommand, 4);
            NET_CMD_WRITE("\n");
        }
    }
    if (identified)
    {
        NET_CMD_WRITE("AHCI model: ");
        net_cmd_text(result.model);
        NET_CMD_WRITE("\nAHCI capacity: ");
        net_cmd_unsigned64(result.bytes);
        NET_CMD_WRITE(" bytes\nAHCI logical sector: ");
        net_cmd_unsigned(result.sectorBytes);
        NET_CMD_WRITE(" bytes\n");
        if (result.sectorRead)
        {
            NET_CMD_WRITE("AHCI read LBA 0: OK | CRC32 ");
            net_cmd_hex(result.sectorCrc32, 8);
            NET_CMD_WRITE("\n");
        }
        else
            NET_CMD_WRITE("AHCI read LBA 0: failed.\n");
    }
    if (result.status)
    {
        NET_CMD_WRITE("AHCI status: ");
        net_cmd_text(result.status);
        NET_CMD_WRITE("\n");
    }
    if (result.dmaProof != Ar9565DmaProofNone && result.dmaProof != Ar9565DmaProofVerified)
    {
        NET_CMD_WRITE("AHCI DMA check code: ");
        net_cmd_unsigned(result.dmaProof);
        NET_CMD_WRITE("\n");
    }
    return 1;
}

static unsigned net_cmd_hex_digit(unsigned char ch)
{
    unsigned digit = (unsigned)(ch - '0');
    if (digit <= 9)
        return digit;
    digit = (unsigned)((ch | 32) - 'a');
    return digit <= 5 ? digit + 10 : 16;
}

static int net_cmd_hex_id(const char *text, unsigned *out)
{
    unsigned value = 0;
    for (unsigned index = 0; index < 4; ++index)
    {
        unsigned digit = net_cmd_hex_digit((unsigned char)text[index]);
        if (digit > 15)
            return 0;
        value = value << 4 | digit;
    }
    *out = value;
    return 1;
}

static void net_cmd_write_wifi_chip(const BootWifiChip *chip)
{
    net_cmd_text(chip->name);
    NET_CMD_WRITE("  ");
    net_cmd_text(chip->family);
    NET_CMD_WRITE("  ");
}

static void net_cmd_wifi_list(void)
{
    BootPciDevice device;
    unsigned next = 0;
    int found = 0;
    while ((next = boot_pci_list(next, &device)) != 0)
    {
        const BootWifiChip *chip = boot_wifi_identify(device.ids & 0xffffu, device.ids >> 16);
        if (chip == 0 && (device.classRevision >> 16) != 0x0280)
            continue;

        found = 1;
        net_cmd_pci_location(device.address);
        NET_CMD_WRITE("  ");
        net_cmd_hardware_id(device.ids & 0xffffu, device.ids >> 16);
        NET_CMD_WRITE("  ");
        if (chip == 0)
        {
            NET_CMD_WRITE("unidentified network controller\n");
            continue;
        }
        net_cmd_write_wifi_chip(chip);
        const char *driver = boot_net_driver_name(&device);
        if (driver != 0)
        {
            NET_CMD_WRITE("driver: ");
            net_cmd_text(driver);
            NET_CMD_WRITE("\n");
        }
        else
            NET_CMD_WRITE("driver unavailable\n");
    }
    if (!found)
        NET_CMD_WRITE("No PCI Wi-Fi adapter detected.\n");
}

static int net_cmd_wifi_identify(void)
{
    NetCommandArgument id;
    if (boot_network_command_argument(&id) != 1)
        return 0;
    int usb = net_cmd_equals(id, "usb");
    if (usb && boot_network_command_argument(&id) != 1)
        return 0;
    unsigned vendor;
    unsigned device;
    if (id.length != 9 || id.text[4] != ':' ||
        !net_cmd_hex_id(id.text, &vendor) || !net_cmd_hex_id(id.text + 5, &device))
        return 0;
    NetCommandArgument extra;
    if (boot_network_command_argument(&extra) != 0)
        return 0;

    net_cmd_hardware_id(vendor, device);
    NET_CMD_WRITE("  ");
    const BootWifiChip *chip = usb ? boot_wifi_identify_usb(vendor, device) : boot_wifi_identify(vendor, device);
    if (chip != 0)
    {
        net_cmd_write_wifi_chip(chip);
        NET_CMD_WRITE("catalog match\n");
    }
    else
        NET_CMD_WRITE("unknown Wi-Fi model\n");
    return 1;
}

static void net_cmd_wifi_probe(void)
{
    BootPciDevice device;
    unsigned next = 0;
    int found = 0;
    while ((next = boot_pci_list(next, &device)) != 0)
    {
        BootAr9565Pci pci;
        if (!boot_ar9565_read_pci(&device, &pci))
            continue;

        found = 1;
        NET_CMD_WRITE("Qualcomm Atheros AR9565  ");
        net_cmd_pci_location(device.address);
        NET_CMD_WRITE("  subsystem ");
        net_cmd_hardware_id(device.subsystem & 0xffffu, device.subsystem >> 16);
        NET_CMD_WRITE("  revision ");
        net_cmd_hex(device.classRevision & 255, 2);
        NET_CMD_WRITE("\n  PCI BAR0 0x");
        net_cmd_hex(pci.barLow, 8);
        if (pci.barHigh != 0)
        {
            NET_CMD_WRITE("  BAR0 high 0x");
            net_cmd_hex(pci.barHigh, 8);
        }
        NET_CMD_WRITE("  PCI command 0x");
        net_cmd_hex(pci.command, 4);
        if (boot_ar9565_available())
            NET_CMD_WRITE("  native scan armed\n");
        else
            NET_CMD_WRITE("  native radio off\n");
    }
    if (!found)
        NET_CMD_WRITE("No Qualcomm Atheros AR9565 detected.\n");
}

static void net_cmd_write_wifi_beacon(const BootWifiBeacon *beacon)
{
    NET_CMD_WRITE("Wi-Fi beacon: ");
    char name[BootWifiSsidBytes];
    if (beacon->ssid.length == 0)
        NET_CMD_WRITE("<hidden>");
    else
    {
        for (unsigned index = 0; index < beacon->ssid.length; ++index)
        {
            unsigned char ch = beacon->ssid.bytes[index];
            name[index] = ch >= ' ' && ch <= '~' ? (char)ch : '?';
        }
        boot_network_command_write(name, beacon->ssid.length);
    }

    NET_CMD_WRITE(" | channel ");
    unsigned channel = beacon->channel;
    if (channel == 0)
        NET_CMD_WRITE("unknown");
    else
        net_cmd_unsigned(channel);

    if (beacon->security == BootWifiWpa2Personal)
        NET_CMD_WRITE(" | WPA2-Personal (CCMP)\n");
    else if (beacon->security == BootWifiOpen)
        NET_CMD_WRITE(" | open\n");
    else
        NET_CMD_WRITE(" | protected (other)\n");
}

static int net_cmd_wifi_inspect(void)
{
    NetCommandArgument encoded;
    NetCommandArgument extra;
    if (boot_network_command_argument(&encoded) != 1 || boot_network_command_argument(&extra) != 0)
        return 0;

    unsigned char frame[192];
    unsigned length = encoded.length / 2;
    int valid = (encoded.length & 1u) == 0 && length <= sizeof(frame);
    for (unsigned index = 0; valid && index < length; ++index)
    {
        unsigned high = net_cmd_hex_digit((unsigned char)encoded.text[index * 2]);
        unsigned low = net_cmd_hex_digit((unsigned char)encoded.text[index * 2 + 1]);
        valid = high <= 15 && low <= 15;
        frame[index] = (unsigned char)(high << 4 | low);
    }
    BootWifiBeacon beacon;
    if (valid && boot_wifi_parse_beacon(frame, length, &beacon))
        net_cmd_write_wifi_beacon(&beacon);
    else
        NET_CMD_WRITE("Invalid Wi-Fi beacon or probe response.\n");
    return 1;
}

static void net_cmd_wifi_acpi_trace(const Ar9565AcpiTrace *trace)
{
    if (trace->failure == Ar9565AcpiOk)
        return;
    static const char *const errors[] =
    {
        [Ar9565AcpiAddressWidth] = "Address above 4 GiB.",
        [Ar9565AcpiReadDenied] = "Memory map does not prove a readable firmware range.",
        [Ar9565AcpiWrongSignature] = "Unexpected table signature.",
        [Ar9565AcpiInvalidLength] = "Invalid table length or entry alignment.",
        [Ar9565AcpiInvalidChecksum] = "Invalid table checksum.",
        [Ar9565AcpiConflictingRemapper] = "Conflicting DMA remapping table.",
    };
    char name[4];
    for (unsigned index = 0; index < sizeof(name); ++index)
        name[index] = (char)(trace->signature >> (8 * index));
    NET_CMD_WRITE("ACPI ");
    boot_network_command_write(name, sizeof(name));
    if (trace->entry)
    {
        NET_CMD_WRITE(" entry 0x");
        net_cmd_hex(trace->entry, 8);
    }
    NET_CMD_WRITE(" at 0x");
    unsigned long long address = (unsigned long long)trace->addressHigh << 32 | trace->addressLow;
    net_cmd_hex64(address);
    NET_CMD_WRITE("\n");
    net_cmd_text(errors[trace->failure]);
    NET_CMD_WRITE("\n");
    if (trace->failure == Ar9565AcpiReadDenied)
    {
        static const char *const checks[] =
        {
            [Ar9565HaswellReadFirmwareMap] = "reserved firmware map coverage",
            [Ar9565HaswellReadHost] = "processor bridge identity or address bounds",
            [Ar9565HaswellReadDramLimits] = "locked DRAM boundaries",
            [Ar9565HaswellReadHostBars] = "host register windows",
            [Ar9565HaswellReadEcam] = "PCIe configuration window",
            [Ar9565HaswellReadManagementEngine] = "Management Engine window",
            [Ar9565HaswellReadGraphics] = "integrated graphics windows",
            [Ar9565HaswellReadAudio] = "processor audio window",
            [Ar9565HaswellReadPeg] = "processor PCIe bridge windows",
            [Ar9565HaswellReadThermal] = "processor thermal window (00:04.0)",
            [Ar9565HaswellReadOtherFunction] = "processor device 00:07.0",
            [Ar9565HaswellReadFramebuffer] = "framebuffer overlap",
            [Ar9565HaswellReadApic] = "local APIC range",
        };
        if (trace->haswellReadCheck > Ar9565HaswellReadAllowed)
        {
            NET_CMD_WRITE("Haswell check failed at ");
            net_cmd_text(checks[trace->haswellReadCheck]);
            NET_CMD_WRITE(".\n");
        }
        NET_CMD_WRITE("Memory type E820 ");
        if (trace->memory.e820Type == ~0u)
            NET_CMD_WRITE("unknown");
        else
            net_cmd_hex(trace->memory.e820Type, 2);
        NET_CMD_WRITE(", UEFI ");
        if (trace->memory.efiType == ~0u)
            NET_CMD_WRITE("unknown");
        else
            net_cmd_hex(trace->memory.efiType, 2);
        NET_CMD_WRITE(", read size 0x");
        net_cmd_hex(trace->bytes, 8);
        NET_CMD_WRITE("\n");
        if (trace->memory.position && trace->memory.position != address)
        {
            NET_CMD_WRITE("First rejected byte at 0x");
            net_cmd_hex64(trace->memory.position);
            NET_CMD_WRITE("\n");
        }
        if (trace->memory.efiEnd)
        {
            NET_CMD_WRITE("UEFI range [0x");
            net_cmd_hex64(trace->memory.efiBegin);
            NET_CMD_WRITE(", 0x");
            net_cmd_hex64(trace->memory.efiEnd);
            NET_CMD_WRITE(")\nUEFI attributes 0x");
            net_cmd_hex64(trace->memory.efiAttributes);
            NET_CMD_WRITE("\n");
        }
    }
    if (trace->remapperSignature)
    {
        NET_CMD_WRITE("Readable ");
        net_cmd_text(trace->remapperSignature == AR9565_ACPI_DMAR ? "DMAR" : "IVRS");
        NET_CMD_WRITE(" signature at 0x");
        net_cmd_hex(trace->remapperAddress, 8);
        NET_CMD_WRITE("\n");
    }
}

static void net_cmd_wifi_dma_diagnostic(Ar9565DmaProof proof, const Ar9565AcpiTrace *trace)
{
    static const char *const reasons[] =
    {
        [Ar9565DmaProofNone] = "DMA verification has not run.",
        [Ar9565DmaProofVerified] = "Identity DMA verified from firmware and hardware status.",
        [Ar9565DmaProofCpu] = "This CPU or paging mode cannot be verified.",
        [Ar9565DmaProofGuest] = "A virtual machine cannot verify its host DMA mapping.",
        [Ar9565DmaProofMap] = "The bootloader memory map is missing or invalid.",
        [Ar9565DmaProofRsdpMissing] = "ACPI root pointer was not supplied or found in firmware memory.",
        [Ar9565DmaProofRsdpInvalid] = "The ACPI root pointer has an invalid size or checksum.",
        [Ar9565DmaProofRoot] = "An ACPI root table or a table address could not be verified.",
        [Ar9565DmaProofTableMissing] = "Firmware did not expose a matching DMAR or IVRS table.",
        [Ar9565DmaProofTableInvalid] = "The firmware DMA remapping table is invalid or ambiguous.",
        [Ar9565DmaProofScope] = "The DMA remapping table does not cover this PCI device.",
        [Ar9565DmaProofRegisters] = "The DMA remapping registers could not be read safely.",
        [Ar9565DmaProofTranslationActive] = "DMA translation or interrupt remapping is still enabled.",
    };
    if (ar9565BootRsdpSize != 0)
        NET_CMD_WRITE("ACPI root supplied by Multiboot2.\n");
    else if (ar9565BootMb2Present)
        NET_CMD_WRITE("Multiboot2 did not supply a valid ACPI root.\n");
    if (ar9565BootEfiBytes != 0)
        NET_CMD_WRITE("UEFI memory map supplied by Multiboot2.\n");
    net_cmd_text(reasons[proof]);
    NET_CMD_WRITE("\n");
    if (trace->legacyChildAddress)
    {
        NET_CMD_WRITE("Haswell-verified XSDT table at 0x");
        net_cmd_hex(trace->legacyChildAddress, 8);
        NET_CMD_WRITE("\n");
    }
    if (proof == Ar9565DmaProofRoot || proof == Ar9565DmaProofTableInvalid)
        net_cmd_wifi_acpi_trace(trace);
    if (proof == Ar9565DmaProofRoot)
    {
        unsigned ids = boot_pci_read(0, PCI_ID);
        unsigned vendor = ids & 0xffffu;
        unsigned classRevision = boot_pci_read(0, PCI_CLASS_REVISION);
        if (vendor && vendor != PCI_NO_VENDOR && (ids >> 16) != 0xffffu &&
            (classRevision >> 8) == 0x060000u && ((boot_pci_read(0, PCI_HEADER) >> 16) & 0x7fu) == 0)
        {
            NET_CMD_WRITE("PCI host bridge 00:00.0 ");
            net_cmd_hardware_id(vendor, ids >> 16);
            NET_CMD_WRITE(" rev ");
            net_cmd_hex(classRevision & 255, 2);
            NET_CMD_WRITE("\n");
            if (ids == 0x0a048086u && (classRevision & 255u) == 0x0bu)
            {
                NET_CMD_WRITE("Haswell TSEGMB 0x");
                net_cmd_hex(boot_pci_read(0, 0xb8), 8);
                NET_CMD_WRITE(", TOLUD 0x");
                net_cmd_hex(boot_pci_read(0, 0xbc), 8);
                NET_CMD_WRITE("\n");
                if (trace->haswellReadCheck == Ar9565HaswellReadDramLimits)
                {
                    NET_CMD_WRITE("Haswell BGSM 0x");
                    net_cmd_hex(boot_pci_read(0, 0xb4), 8);
                    NET_CMD_WRITE(", BDSM 0x");
                    net_cmd_hex(boot_pci_read(0, 0xb0), 8);
                    NET_CMD_WRITE("\n");
                }
            }
        }
    }
}

static void net_cmd_wifi_claim_trace(const BootAr9565ClaimTrace *trace)
{
    static const char *const reasons[] =
    {
        [Ar9565ClaimEndpoint] = "PCI endpoint identity or configuration read",
        [Ar9565ClaimBusMaster] = "PCI bus mastering still enabled before handoff",
        [Ar9565ClaimCapability] = "PCI Express endpoint capability",
        [Ar9565ClaimPending] = "PCI Express transactions pending",
        [Ar9565ClaimDmaPool] = "DMA pool is outside proven usable RAM",
        [Ar9565ClaimDisableDecode] = "could not disable PCI address decoding",
        [Ar9565ClaimBarSize] = "BAR0 address or size is unsupported",
        [Ar9565ClaimBarRestore] = "could not restore BAR0 assignment",
        [Ar9565ClaimBarAccess] = "BAR0 is outside a proven MMIO range",
        [Ar9565ClaimBarCache] = "BAR0 has pages without proven uncached access",
        [Ar9565ClaimDmaOrdering] = "could not configure PCIe DMA ordering",
        [Ar9565ClaimEnableDecode] = "could not enable PCI memory decoding",
        [Ar9565ClaimInterruptMode] = "could not disable PCI message-signaled interrupts",
    };
    if (trace->failure == Ar9565ClaimOk)
        return;
    NET_CMD_WRITE("PCI setup stopped at: ");
    net_cmd_text(reasons[trace->failure]);
    NET_CMD_WRITE(".\n");
    if (trace->failure == Ar9565ClaimEndpoint)
        return;
    NET_CMD_WRITE("PCI command 0x");
    net_cmd_hex(trace->pciCommand, 4);
    NET_CMD_WRITE(" | BAR0 0x");
    net_cmd_hex64((unsigned long long)trace->barHigh << 32 | trace->barLow);
    if (trace->barSize)
    {
        NET_CMD_WRITE(" | size 0x");
        net_cmd_hex(trace->barSize, 8);
    }
    NET_CMD_WRITE("\n");
    if (trace->failure == Ar9565ClaimDmaPool)
    {
        NET_CMD_WRITE("DMA pool 0x");
        net_cmd_hex(trace->dmaPool, 8);
        NET_CMD_WRITE("\n");
    }
    if ((trace->failure == Ar9565ClaimBarSize || trace->failure == Ar9565ClaimBarRestore) &&
        (trace->maskLow || trace->maskHigh))
    {
        NET_CMD_WRITE("BAR0 sizing mask 0x");
        net_cmd_hex64((unsigned long long)trace->maskHigh << 32 | trace->maskLow);
        NET_CMD_WRITE("\n");
    }
}

static void net_cmd_ar9565_data_dma(void)
{
    const BootAr9565Dma *dma = &bootAr9565Driver.dma;
    NET_CMD_WRITE("AR9565 DMA state: ");
    net_cmd_unsigned(dma->state);
    NET_CMD_WRITE(" | RX completed: ");
    net_cmd_unsigned(dma->rxCompleted);
    NET_CMD_WRITE(" | RX dropped: ");
    net_cmd_unsigned(dma->rxDropped);
    NET_CMD_WRITE("\n");
}

static void net_cmd_ar9565_data_tx(void)
{
    static const char *const outcomes[] = {
        [BootAr9565StationTxFrameRejected] = "stopped before DMA submit",
        [BootAr9565StationTxRateRejected] = "rate or frame length rejected",
        [BootAr9565StationTxDmaRejected] = "DMA submit rejected",
        [BootAr9565StationTxConfirmed] = "confirmed",
        [BootAr9565StationTxHardwareRejected] = "hardware reported failure",
        [BootAr9565StationTxBadCompletion] = "invalid completion",
        [BootAr9565StationTxTimedOut] = "completion timed out",
    };
    const BootAr9565StationRadio *radio = &bootAr9565Driver.radio;
    const BootAr9565Dma *dma = &bootAr9565Driver.dma;
    if (radio->lastTx == BootAr9565StationTxNone)
        return;
    NET_CMD_WRITE("AR9565 TX: ");
    net_cmd_text(outcomes[radio->lastTx]);
    if (radio->lastTxLength)
    {
        NET_CMD_WRITE(" | MPDU bytes: ");
        net_cmd_unsigned(radio->lastTxLength);
        NET_CMD_WRITE(" | rate kb/s: ");
        net_cmd_unsigned(radio->lastTxRate * 500);
    }
    NET_CMD_WRITE("\n");
    if (dma->txStatusValid)
    {
        NET_CMD_WRITE("AR9565 TX result: 0x");
        net_cmd_hex(dma->txLastResult, 8);
        NET_CMD_WRITE(" | completion: 0x");
        net_cmd_hex(dma->txLastCompletion, 8);
        NET_CMD_WRITE("\n");
    }
}

static void net_cmd_wifi_driver_status(void)
{
    static const char *const states[] =
    {
        [Ar9565DriverOff] = "AR9565 radio off.",
        [Ar9565DriverDmaUnverified] = "AR9565 identity DMA could not be verified.",
        [Ar9565DriverArmed] = "AR9565 ETSI enabled. Open Wi-Fi to scan.",
        [Ar9565DriverResources] = "AR9565 PCI register or DMA mapping unavailable.",
        [Ar9565DriverWake] = "AR9565 failed to wake or identify the radio.",
        [Ar9565DriverQueues] = "AR9565 queues did not become idle after reset.",
        [Ar9565DriverBoard] = "AR9565 board data unreadable or unsupported.",
        [Ar9565DriverRadio] = "AR9565 radio initialization or calibration failed.",
        [Ar9565DriverRfKill] = "AR9565 receive stopped at the hardware radio switch.",
        [Ar9565DriverMac] = "AR9565 MAC receive setup failed.",
        [Ar9565DriverPower] = "AR9565 RF disabled or the board power limits do not cover the channel.",
        [Ar9565DriverTxCalibration] = "AR9565 transmit calibration failed.",
        [Ar9565DriverDma] = "AR9565 receive DMA failed.",
        [Ar9565DriverScanReady] = "AR9565 scan complete.",
        [Ar9565DriverJoinFailed] = "AR9565 could not complete association or WPA2.",
        [Ar9565DriverConnected] = "AR9565 connected.",
        [Ar9565DriverDataTxStopped] = "AR9565 data DMA stopped during transmit. Reconnect Wi-Fi.",
        [Ar9565DriverDataRxStopped] = "AR9565 data DMA stopped during receive. Reconnect Wi-Fi.",
    };
    const BootAr9565Driver *driver = &bootAr9565Driver;
    net_cmd_text(states[driver->status]);
    NET_CMD_WRITE("\n");
    if (driver->status == Ar9565DriverConnected || driver->status == Ar9565DriverDataTxStopped ||
        driver->status == Ar9565DriverDataRxStopped)
    {
        net_cmd_ar9565_data_dma();
        net_cmd_ar9565_data_tx();
    }
    if (driver->status == Ar9565DriverResources)
        net_cmd_wifi_claim_trace(&driver->claimTrace);
    else if (driver->claimTrace.failure == Ar9565ClaimOk && (driver->claimTrace.pciCommand & PCI_CMD_MASTER))
        NET_CMD_WRITE("Firmware PCI bus mastering cleared during handoff.\n");
    if (driver->joinAttempted)
    {
        static const char *const joinPhases[] =
        {
            [BootWifiJoinTarget] = "network selection",
            [BootWifiJoinChannel] = "prepare radio for transmission",
            [BootWifiJoinConfigureBss] = "configure access point address",
            [BootWifiJoinAuthTx] = "send authentication request",
            [BootWifiJoinAuthResponse] = "authentication response",
            [BootWifiJoinAssocTx] = "send association request",
            [BootWifiJoinAssocResponse] = "association response",
            [BootWifiJoinSetAid] = "configure association ID",
            [BootWifiJoinNonce] = "initialize WPA2 exchange",
            [BootWifiJoinKeyM1] = "wait for WPA2 message 1",
            [BootWifiJoinKeyM2Tx] = "send WPA2 message 2",
            [BootWifiJoinKeyM3] = "wait for a valid WPA2 message 3",
            [BootWifiJoinKeyM4Tx] = "send WPA2 message 4",
            [BootWifiJoinComplete] = "Wi-Fi link established",
        };
        NET_CMD_WRITE("Last join: ");
        net_cmd_text(joinPhases[driver->joinTrace.phase]);
        if (driver->joinTrace.responseStatus != ~0u)
        {
            NET_CMD_WRITE(" | AP status: ");
            net_cmd_unsigned(driver->joinTrace.responseStatus);
        }
        NET_CMD_WRITE("\n");
    }
    if (driver->rfKillProbed)
    {
        static const char *const rfKillStates[] =
        {
            [BootAr9565RfKillUnavailable] = "input unavailable",
            [BootAr9565RfKillNotWired] = "not wired in EEPROM",
            [BootAr9565RfKillClear] = "radio allowed",
            [BootAr9565RfKillBlocked] = "radio blocked",
        };
        NET_CMD_WRITE("RF-kill: ");
        net_cmd_text(rfKillStates[driver->rfKillStatus]);
        if (driver->rfKillSample.gpio != ~0u)
        {
            NET_CMD_WRITE(" | GPIO ");
            net_cmd_unsigned(driver->rfKillSample.gpio);
            NET_CMD_WRITE(" | active level: ");
            net_cmd_unsigned(driver->rfKillSample.polarity);
        }
        NET_CMD_WRITE("\n");
    }
    if (driver->scanChannel != 0)
    {
        NET_CMD_WRITE("Scan channels ready: ");
        net_cmd_unsigned(driver->scanChannelsReady);
        NET_CMD_WRITE(" | last channel: ");
        net_cmd_unsigned(driver->scanChannel);
        NET_CMD_WRITE(" | RX frames: ");
        net_cmd_unsigned(driver->scanFrames);
        NET_CMD_WRITE("\n");
        NET_CMD_WRITE("RX DMA completed: ");
        net_cmd_unsigned(driver->scanDmaCompleted);
        NET_CMD_WRITE(" | dropped: ");
        net_cmd_unsigned(driver->scanDmaDropped);
        NET_CMD_WRITE("\nPCU beacons: ");
        net_cmd_unsigned(driver->scanPcuBeacons);
        NET_CMD_WRITE(" | FCS errors: ");
        net_cmd_unsigned(driver->scanPcuFcsFailures);
        NET_CMD_WRITE("\n");
        NET_CMD_WRITE("Radio samples: ");
        net_cmd_unsigned(driver->scanRadioSamples);
        NET_CMD_WRITE(" | RX enabled: ");
        net_cmd_unsigned(driver->scanRxEnabled);
        NET_CMD_WRITE(" | TSF ms: ");
        net_cmd_unsigned(driver->scanListenUs / 1000);
        NET_CMD_WRITE("\nPHY RX cycles: ");
        net_cmd_unsigned(driver->scanRxCycles);
        NET_CMD_WRITE(" | CCA busy cycles: ");
        net_cmd_unsigned(driver->scanBusyCycles);
        NET_CMD_WRITE(" / ");
        net_cmd_unsigned(driver->scanTotalCycles);
        NET_CMD_WRITE("\n");
        if (driver->scanNoiseMinDbm != 0)
        {
            NET_CMD_WRITE("Noise floor: -");
            net_cmd_unsigned((unsigned)-driver->scanNoiseMinDbm);
            NET_CMD_WRITE(" to -");
            net_cmd_unsigned((unsigned)-driver->scanNoiseMaxDbm);
            NET_CMD_WRITE(" dBm | loaded channels: ");
            net_cmd_unsigned(driver->scanNoiseLoaded);
            NET_CMD_WRITE("\n");
        }
    }
}

static void net_cmd_wifi_scan(void)
{
    switch (boot_wifi_scan())
    {
    case BootWifiNoAdapter: NET_CMD_WRITE("No Wi-Fi adapter detected.\n"); return;
    case BootWifiNoDriver: NET_CMD_WRITE("No Wi-Fi scan driver enabled.\n"); return;
    case BootWifiScanError: NET_CMD_WRITE("Wi-Fi scan failed.\n"); break;
    case BootWifiScanReady:
        NET_CMD_WRITE("Wi-Fi networks found: ");
        net_cmd_unsigned(boot_wifi_count());
        NET_CMD_WRITE("\n");
        for (unsigned index = 0; index < boot_wifi_count(); ++index)
        {
            const BootWifiSsid *name = (const BootWifiSsid *)boot_wifi_name(index);
            NET_CMD_WRITE("  ");
            boot_network_command_write((const char *)name->bytes, name->length);
            NET_CMD_WRITE("\n");
        }
        break;
    }
    if (boot_ar9565_available())
        net_cmd_wifi_driver_status();
}

static int net_cmd_wifi_native(void)
{
    NetCommandArgument action;
    NetCommandArgument extra;
    if (boot_network_command_argument(&action) != 1 || boot_network_command_argument(&extra) != 0)
        return 0;
    if (net_cmd_equals(action, "etsi"))
    {
        if (boot_ar9565_driver_allow_etsi())
            NET_CMD_WRITE("AR9565 ETSI enabled. Open Wi-Fi to scan.\n");
        else if (!boot_terminal_native_hardware())
            NET_CMD_WRITE("AR9565 native mode is available in hardware-preview images.\n");
        else if (bootAr9565Driver.platform.quarantined)
            NET_CMD_WRITE("AR9565 DMA quarantined. Restart before retrying.\n");
        else if (bootAr9565Driver.dmaProof == Ar9565DmaProofNone)
            NET_CMD_WRITE("No Qualcomm Atheros AR9565 detected.\n");
        else
        {
            NET_CMD_WRITE("AR9565 identity DMA could not be verified. Radio remains off.\n");
            net_cmd_wifi_dma_diagnostic(bootAr9565Driver.dmaProof, &bootAr9565AcpiTrace);
        }
        return 1;
    }
    if (net_cmd_equals(action, "diagnose"))
    {
        unsigned bdf = boot_ar9565_driver_pci_address();
        if (bdf == ~0u)
            NET_CMD_WRITE("No Qualcomm Atheros AR9565 detected.\n");
        else
        {
            NET_CMD_WRITE("AR9565 PCI device ");
            net_cmd_pci_location(bdf);
            NET_CMD_WRITE("\n");
            Ar9565AcpiTrace trace;
            Ar9565DmaProof proof = boot_ar9565_platform_identity_status(bdf, &trace);
            net_cmd_wifi_dma_diagnostic(proof, &trace);
        }
        return 1;
    }
    if (net_cmd_equals(action, "off"))
    {
        if (boot_ar9565_driver_off())
            NET_CMD_WRITE("AR9565 radio off.\n");
        else
            NET_CMD_WRITE("AR9565 DMA quarantined. Restart before retrying.\n");
        return 1;
    }
    if (!net_cmd_equals(action, "status"))
        return 0;

    net_cmd_wifi_driver_status();
    net_cmd_wifi_dma_diagnostic(bootAr9565Driver.dmaProof, &bootAr9565AcpiTrace);
    return 1;
}

int boot_network_command_wifi(void)
{
    NetCommandArgument subcommand;
    if (boot_network_command_argument(&subcommand) == 1)
    {
        NetCommandArgument extra;
        if (net_cmd_equals(subcommand, "list") && boot_network_command_argument(&extra) == 0)
        {
            net_cmd_wifi_list();
            return 1;
        }
        if (net_cmd_equals(subcommand, "scan") && boot_network_command_argument(&extra) == 0)
        {
            net_cmd_wifi_scan();
            return 1;
        }
        if (net_cmd_equals(subcommand, "identify") && net_cmd_wifi_identify())
            return 1;
        if (net_cmd_equals(subcommand, "probe") && boot_network_command_argument(&extra) == 0)
        {
            net_cmd_wifi_probe();
            return 1;
        }
        if (net_cmd_equals(subcommand, "inspect") && net_cmd_wifi_inspect())
            return 1;
        if (net_cmd_equals(subcommand, "native") && net_cmd_wifi_native())
            return 1;
    }
    NET_CMD_WRITE("Usage: wifi list | wifi scan | wifi identify [usb] vendor:device\n");
    NET_CMD_WRITE("       wifi probe | wifi inspect frame-hex\n");
    NET_CMD_WRITE("       wifi native etsi | off | status | diagnose\n");
    return 1;
}

int boot_network_command_usb(void)
{
    NetCommandArgument subcommand;
    if (boot_network_command_argument(&subcommand) != 1 || !net_cmd_equals(subcommand, "list") ||
        boot_network_command_argument(&subcommand) != 0)
    {
        NET_CMD_WRITE("Usage: usb list\n");
        return 1;
    }

    BootUsbDevice devices[2];
    unsigned count = boot_usb_inventory(devices, sizeof(devices) / sizeof(devices[0]));
    if (count == 0)
    {
        NET_CMD_WRITE("No devices found by UHCI inventory.\n");
        return 1;
    }

    NET_CMD_WRITE("USB port  Vendor:Product  Wi-Fi model\n");
    for (unsigned index = 0; index < count; ++index)
    {
        const BootUsbDevice *device = &devices[index];
        net_cmd_hex(device->port, 1);
        NET_CMD_WRITE("         ");
        net_cmd_hardware_id(device->vendor, device->device);
        const BootWifiChip *chip = boot_wifi_identify_usb(device->vendor, device->device);
        if (chip != 0)
        {
            NET_CMD_WRITE("       ");
            net_cmd_write_wifi_chip(chip);
            NET_CMD_WRITE("driver unavailable");
        }
        NET_CMD_WRITE("\n");
    }
    return 1;
}

static int net_cmd_decimal(const char *text, unsigned length, unsigned limit, unsigned *out)
{
    if (length == 0)
        return 0;
    unsigned value = 0;
    for (unsigned index = 0; index < length; ++index)
    {
        unsigned digit = (unsigned)(text[index] - '0');
        if (digit > 9)
            return 0;
        value = value * 10 + digit;
        if (value > limit)
            return 0;
    }
    *out = value;
    return 1;
}

static int net_cmd_read_ipv4(NetCommandArgument argument, unsigned *out)
{
    unsigned address = 0;
    unsigned offset = 0;
    for (unsigned part = 0; part < 4; ++part)
    {
        unsigned start = offset;
        while (offset < argument.length && argument.text[offset] != '.')
            ++offset;
        unsigned octet;
        if (offset - start > 3 || !net_cmd_decimal(argument.text + start, offset - start, 255, &octet))
            return 0;
        address = address << 8 | octet;
        if (part != 3 && offset++ == argument.length)
            return 0;
    }
    if (offset != argument.length)
        return 0;
    *out = address;
    return 1;
}

static void net_cmd_write_ipv4(unsigned address)
{
    char text[16];
    unsigned offset = 0;
    for (unsigned part = 0; part < 4; ++part)
    {
        unsigned octet = address >> (24 - 8 * part) & 255;
        if (octet >= 100)
            text[offset++] = (char)('0' + octet / 100);
        if (octet >= 10)
            text[offset++] = (char)('0' + octet / 10 % 10);
        text[offset++] = (char)('0' + octet % 10);
        text[offset++] = part == 3 ? '\n' : '.';
    }
    boot_network_command_write(text, offset);
}

static void net_cmd_dhcp(void)
{
    int result = boot_net_dhcp();
    if (result > 0)
    {
        NET_CMD_WRITE("DHCP IPv4: ");
        net_cmd_write_ipv4(boot_net_address());
    }
    else if (result == 0)
        NET_CMD_WRITE("No supported network link available.\n");
    else
        NET_CMD_WRITE("DHCP lease negotiation failed.\n");
}

static void net_cmd_ip(void)
{
    unsigned address = boot_net_address();
    if (address != 0)
    {
        NET_CMD_WRITE("IPv4: ");
        net_cmd_write_ipv4(address);
    }
    else
        NET_CMD_WRITE("IPv4 unavailable. Run net dhcp.\n");
}

static int net_cmd_echo(void)
{
    NetCommandArgument endpoint;
    unsigned address;
    unsigned port;
    if (boot_network_command_argument(&endpoint) != 1 || !net_cmd_read_ipv4(endpoint, &address) ||
        boot_network_command_argument(&endpoint) != 1 || !net_cmd_decimal(endpoint.text, endpoint.length, 65535, &port) ||
        port == 0 || boot_network_command_argument(&endpoint) != 0)
        return 0;

    int result = boot_net_echo(address, port);
    if (result > 0)
        NET_CMD_WRITE("UDP echo verified: ArcticC e1000\n");
    else if (result == 0)
        NET_CMD_WRITE("IPv4 unavailable. Run net dhcp.\n");
    else
        NET_CMD_WRITE("No matching UDP reply from the local network.\n");
    return 1;
}

int boot_network_command_net(void)
{
    NetCommandArgument subcommand;
    if (boot_network_command_argument(&subcommand) == 1)
    {
        NetCommandArgument extra;
        if (net_cmd_equals(subcommand, "dhcp") && boot_network_command_argument(&extra) == 0)
        {
            net_cmd_dhcp();
            return 1;
        }
        if (net_cmd_equals(subcommand, "ip") && boot_network_command_argument(&extra) == 0)
        {
            net_cmd_ip();
            return 1;
        }
        if (net_cmd_equals(subcommand, "echo") && net_cmd_echo())
            return 1;
        NetCommandArgument hostname;
        if (net_cmd_equals(subcommand, "dns") && boot_network_command_argument(&hostname) == 1 &&
            boot_network_command_argument(&extra) == 0 && boot_dns_name_valid(hostname.text, hostname.length))
        {
            unsigned address = boot_dns_resolve(hostname.text, hostname.length);
            if (address)
            {
                NET_CMD_WRITE("DNS IPv4: ");
                net_cmd_write_ipv4(address);
            }
            else
                NET_CMD_WRITE("DNS lookup failed.\n");
            return 1;
        }
    }
    NET_CMD_WRITE("Usage: net dhcp | net ip | net echo IPv4 port | net dns hostname\n");
    return 1;
}

static void net_cmd_http_arp_error(void)
{
    NET_CMD_WRITE("Could not resolve the target's MAC address through ARP.\n");
    NET_CMD_WRITE("ARP TX confirmed: ");
    net_cmd_unsigned(netTcp.arp.sent);
    NET_CMD_WRITE(" | TX failed: ");
    net_cmd_unsigned(netTcp.arp.sendFailed);
    NET_CMD_WRITE(" | RX frames: ");
    net_cmd_unsigned(netTcp.arp.rxFrames);
    NET_CMD_WRITE(" | RX ARP: ");
    net_cmd_unsigned(netTcp.arp.rxArp);
    NET_CMD_WRITE("\n");
#ifdef ARCTICC_NATIVE_AR9565
    if (netDriver && netDriver->wifi == &bootAr9565Wifi)
    {
        net_cmd_ar9565_data_dma();
        net_cmd_ar9565_data_tx();
    }
#endif
}

static const char *boot_http_connect_error_text(NetTcpConnectResult result)
{
    switch (result)
    {
    case NetTcpMissingSubnetMask: return "DHCP did not provide an IPv4 subnet mask.";
    case NetTcpPeerOffLink: return "Use a peer address on the local IPv4 subnet.";
    case NetTcpArpUnresolved: return "Could not resolve the target's MAC address through ARP.";
    case NetTcpSynNotSent: return "The network driver could not send the TCP SYN.";
    case NetTcpSynTimedOut: return "Timed out waiting for the TCP SYN-ACK.";
    case NetTcpConnectionRefused: return "The target refused the TCP connection.";
    case NetTcpConnectUnavailable: return "The TCP client is unavailable. Check net ip.";
    case NetTcpConnected: break;
    }
    return 0;
}

static void net_cmd_http_message(const char *text)
{
    if (text)
    {
        net_cmd_text(text);
        NET_CMD_WRITE("\n");
    }
}

static int net_cmd_http_pin(NetCommandArgument value, unsigned char *pin)
{
    if (value.length != 2 * BootTlsPinBytes)
        return 0;
    for (unsigned index = 0; index < BootTlsPinBytes; ++index)
    {
        unsigned high = http_digit((unsigned char)value.text[index * 2]);
        unsigned low = http_digit((unsigned char)value.text[index * 2 + 1]);
        if (high >= 16 || low >= 16)
            return 0;
        pin[index] = (unsigned char)((high << 4) | low);
    }
    return 1;
}

static unsigned net_cmd_http_part(const char *text, unsigned length, char delimiter)
{
    unsigned index = 0;
    while (index < length && text[index] != delimiter)
        ++index;
    return index;
}

static int net_cmd_http_target(BootHttpUrl *url, unsigned prefixLength, const char *suffix, unsigned suffixLength)
{
    if (suffixLength > sizeof(url->target) - prefixLength)
        return 0;
    net_copy((unsigned char *)url->target + prefixLength, (const unsigned char *)suffix, suffixLength);
    url->targetLength = prefixLength + suffixLength;
    return http_target_valid(url->target, url->targetLength);
}

static unsigned net_cmd_http_authority_length(NetCommandArgument input)
{
    unsigned length = 0;
    while (length < input.length && input.text[length] != '/' && input.text[length] != '?' && input.text[length] != '#')
        ++length;
    return length;
}

static int net_cmd_http_authority(NetCommandArgument input, int secure, BootHttpUrl *url)
{
    unsigned authorityLength = net_cmd_http_authority_length(input);
    if (!authorityLength || authorityLength > BootHttpMaxAuthorityBytes + 1)
        return 0;

    unsigned originalHostLength = net_cmd_http_part(input.text, authorityLength, ':');
    unsigned hostLength = originalHostLength;
    const char *host = input.text;
    url->hostnameLength = 0;
    url->address = 0;
    if (!net_cmd_read_ipv4((NetCommandArgument){host, hostLength}, &url->address))
    {
        if (!boot_dns_name_valid(host, hostLength))
            return 0;
        hostLength -= host[hostLength - 1] == '.';
        if (hostLength > BootHttpMaxHostBytes)
            return 0;
        for (unsigned index = 0; index < hostLength; ++index)
        {
            unsigned char ch = (unsigned char)host[index];
            url->hostname[index] = (char)(ch >= 'A' && ch <= 'Z' ? ch | 32 : ch);
        }
        url->hostname[hostLength] = 0;
        url->hostnameLength = hostLength;
        host = url->hostname;
    }

    url->secure = secure;
    url->port = secure ? 443 : 80;
    unsigned portSuffix = authorityLength - originalHostLength;
    if (portSuffix)
    {
        unsigned portLength = portSuffix - 1;
        if (portLength > 5 || !net_cmd_decimal(input.text + originalHostLength + 1, portLength, 65535, &url->port) ||
            !url->port)
            return 0;
    }

    const char *target = input.text + authorityLength;
    unsigned targetLength = input.length - authorityLength;
    unsigned prefixLength = !targetLength || target[0] != '/';
    url->authorityLength = hostLength + portSuffix;
    if (url->authorityLength > sizeof(url->authority))
        return 0;
    net_copy((unsigned char *)url->authority, (const unsigned char *)host, hostLength);
    net_copy((unsigned char *)url->authority + hostLength, (const unsigned char *)input.text + originalHostLength, portSuffix);
    url->target[0] = '/';
    return net_cmd_http_target(url, prefixLength, target, targetLength);
}

static int net_cmd_http_url(NetCommandArgument input, BootHttpUrl *url)
{
    unsigned schemeLength = 0;
    int secure = 0;
    if (input.length >= 8 && http_equal(input.text, 8, "https://"))
    {
        schemeLength = 8;
        secure = 1;
    }
    else if (input.length >= 7 && http_equal(input.text, 7, "http://"))
        schemeLength = 7;
    if (!schemeLength)
        return 0;

    return net_cmd_http_authority((NetCommandArgument){input.text + schemeLength, input.length - schemeLength},
        secure, url);
}

/* Remove literal dot segments without decoding percent escapes or altering the query. */
static void net_cmd_http_normalize_path(BootHttpUrl *url)
{
    unsigned pathLength = net_cmd_http_part(url->target, url->targetLength, '?');
    unsigned offset = 0;
    unsigned output = 0;
    while (offset < pathLength)
    {
        unsigned start = ++offset;
        offset += net_cmd_http_part(url->target + offset, pathLength - offset, '/');
        unsigned count = offset - start;
        if (count == 1 && url->target[start] == '.')
        {
            if (offset == pathLength)
                url->target[output++] = '/';
        }
        else if (count == 2 && url->target[start] == '.' && url->target[start + 1] == '.')
        {
            while (output && url->target[--output] != '/')
                ;
            if (offset == pathLength)
                url->target[output++] = '/';
        }
        else
        {
            url->target[output++] = '/';
            net_copy((unsigned char *)url->target + output, (const unsigned char *)url->target + start, count);
            output += count;
        }
    }
    unsigned queryLength = url->targetLength - pathLength;
    net_copy((unsigned char *)url->target + output, (const unsigned char *)url->target + pathLength, queryLength);
    url->targetLength = output + queryLength;
}

static int net_cmd_http_redirect(const BootHttpLocation *location, const BootHttpUrl *current, BootHttpUrl *next)
{
    const char *reference = location->text;
    unsigned length = net_cmd_http_part(reference, location->length, '#');
    if (!length)
        return 0;
    if (net_cmd_http_url((NetCommandArgument){reference, length}, next))
        return 1;
    if (length >= 2 && reference[0] == '/' && reference[1] == '/')
        return net_cmd_http_authority((NetCommandArgument){reference + 2, length - 2}, current->secure, next);

    *next = *current;
    unsigned prefix = net_cmd_http_part(current->target, current->targetLength, '?');
    if (reference[0] == '/')
        prefix = 0;
    else if (reference[0] != '?')
    {
        unsigned first = net_cmd_http_part(reference, length, '/');
        first = net_cmd_http_part(reference, first, '?');
        if (net_cmd_http_part(reference, first, ':') != first)
            return 0;
        while (prefix && current->target[prefix - 1] != '/')
            --prefix;
    }
    return net_cmd_http_target(next, prefix, reference, length);
}

static const char *boot_http_tls_error_text(BootTlsResult result)
{
    switch (result)
    {
    case BootTlsTrustFailed: return "HTTPS certificate pin mismatch.";
    case BootTlsChainFailed: return "HTTPS certificate or hostname could not be verified.";
    case BootTlsEntropyUnavailable: return "HTTPS needs a secure random source.";
    case BootTlsHandshakeFailed: return "TLS handshake failed.";
    case BootTlsReady: break;
    }
    return 0;
}

static const char *boot_http_error_text(int result, const BootHttpTransfer *transfer)
{
    switch (result)
    {
    case BootHttpConnectFailed: return boot_http_connect_error_text(transfer->connect);
    case BootHttpSendFailed: return "HTTP request could not be sent.";
    case BootHttpReadFailed: return "HTTP response timed out or ended early.";
    case BootHttpMalformed: return "Invalid HTTP response.";
    case BootHttpUnsupported: return "Unsupported HTTP protocol or content encoding.";
    case BootHttpResponseLimit: return "HTTP response exceeded the size limit.";
    case BootHttpTlsFailed: return boot_http_tls_error_text(transfer->tls);
    case BootHttpNoAddress: return "IPv4 unavailable. Run net dhcp.";
    case BootHttpMissingPin: return "HTTPS requires a trusted SHA-256 certificate pin.";
    case BootHttpRedirectLimit: return "HTTP redirect limit reached.";
    case BootHttpInvalidRedirect: return "Invalid or unsupported HTTP redirect URL.";
    case BootHttpRedirectPeer: return "HTTP redirect changes the target IPv4 address.";
    case BootHttpRedirectDowngrade: return "HTTPS redirect would downgrade to HTTP.";
    case BootHttpDnsFailed: return "DNS lookup failed. Check the hostname and network.";
    default: return 0;
    }
}

static void net_cmd_http_result(int result, const BootHttpTransfer *transfer)
{
    switch (result)
    {
    case BootHttpComplete: break;
    case BootHttpTruncated:
        NET_CMD_WRITE("[HTTP body truncated at ");
        net_cmd_unsigned(BootHttpMaxBodyBytes);
        NET_CMD_WRITE(" bytes]\n");
        break;
    case BootHttpConnectFailed:
        NET_CMD_WRITE("HTTP connection failed.\n");
        if (transfer->connect == NetTcpArpUnresolved)
            net_cmd_http_arp_error();
        else
            net_cmd_http_message(boot_http_connect_error_text(transfer->connect));
        break;
    default:
        net_cmd_http_message(boot_http_error_text(result, transfer));
        break;
    }
}

static int boot_http_parse_url(NetCommandArgument argument, BootHttpUrl *url)
{
    argument.length = net_cmd_http_part(argument.text, argument.length, '#');
    return argument.length <= BootHttpMaxUrlBytes && net_cmd_http_url(argument, url);
}

static int boot_http_same_host(const BootHttpUrl *first, const BootHttpUrl *second)
{
    if (first->hostnameLength != second->hostnameLength)
        return 0;
    if (!first->hostnameLength)
        return first->address == second->address;
    return net_equal((const unsigned char *)first->hostname, (const unsigned char *)second->hostname, first->hostnameLength);
}

static int boot_http_same_origin(const BootHttpUrl *first, const BootHttpUrl *second)
{
    return first->secure == second->secure && first->port == second->port && boot_http_same_host(first, second);
}

static int boot_http_follow(BootHttpUrl *url, const unsigned char *explicitPin,
    BootHttpOutput *output, BootHttpTransfer *transfer, int sameOrigin)
{
    if (!boot_net_address())
        return BootHttpNoAddress;

    for (unsigned redirects = 0; ; ++redirects)
    {
        if (url->hostnameLength)
        {
            url->address = boot_dns_resolve(url->hostname, url->hostnameLength);
            if (!url->address)
                return BootHttpDnsFailed;
        }
        const unsigned char *pin = explicitPin;
#ifdef ARCTICC_HTTPS_TRUST_SHA256
        unsigned char configuredPin[BootTlsPinBytes];
        if (!pin && url->secure && !url->hostnameLength && url->address == ARCTICC_HTTPS_TRUST_IPV4 &&
            url->port == ARCTICC_HTTPS_TRUST_PORT &&
            net_cmd_http_pin((NetCommandArgument){ARCTICC_HTTPS_TRUST_SHA256, 2 * BootTlsPinBytes}, configuredPin))
            pin = configuredPin;
#endif
        if (url->secure && !pin && !url->hostnameLength)
            return BootHttpMissingPin;

        int result = boot_http_get(url, pin, output, transfer);
        if (result != BootHttpRedirected)
            return result;
        if (redirects == BootHttpMaxRedirects)
            return BootHttpRedirectLimit;
        BootHttpUrl next;
        if (!net_cmd_http_redirect(&transfer->location, url, &next))
            return BootHttpInvalidRedirect;
        if ((!url->hostnameLength || !next.hostnameLength || explicitPin) && !boot_http_same_host(url, &next))
            return BootHttpRedirectPeer;
        if (sameOrigin && !boot_http_same_origin(url, &next))
            return BootHttpInvalidRedirect;
        if (url->secure && !next.secure)
            return BootHttpRedirectDowngrade;
        net_cmd_http_normalize_path(&next);
        *url = next;
    }
}

static int net_cmd_http_get(NetCommandArgument argument, const unsigned char *explicitPin)
{
    BootHttpUrl url;
    if (!boot_http_parse_url(argument, &url))
        return 0;
    BootHttpOutput output = {.terminal = boot_network_command_write, .capacity = BootHttpMaxBodyBytes};
    BootHttpTransfer transfer;
    int result = boot_http_follow(&url, explicitPin, &output, &transfer, 0);
    net_cmd_http_result(result, &transfer);
    return 1;
}

static int boot_http_url_text(const char *text, BootHttpUrl *url)
{
    if (!text)
        return 0;
    unsigned length = 0;
    while (length <= BootHttpMaxUrlBytes && text[length])
        ++length;
    return length <= BootHttpMaxUrlBytes && boot_http_parse_url((NetCommandArgument){text, length}, url);
}

static int boot_http_format_url(const BootHttpUrl *url, char *out, unsigned capacity)
{
    const char *scheme = url->secure ? "https://" : "http://";
    unsigned prefix = url->secure ? 8 : 7;
    unsigned length = prefix + url->authorityLength + url->targetLength;
    if (length >= capacity)
        return 0;

    net_copy((unsigned char *)out, (const unsigned char *)scheme, prefix);
    net_copy((unsigned char *)out + prefix, (const unsigned char *)url->authority, url->authorityLength);
    net_copy((unsigned char *)out + prefix + url->authorityLength, (const unsigned char *)url->target, url->targetLength);
    out[length] = 0;
    return 1;
}

static unsigned boot_browser_fetch(const char *address, char *effectiveUrl, unsigned effectiveCapacity,
    unsigned char *body, unsigned capacity, unsigned *length, const char **error)
{
    *length = 0;
    *error = 0;
    BootHttpUrl url;
    if (!boot_http_url_text(address, &url))
    {
        *error = "Enter an HTTP or HTTPS URL with a hostname or IPv4 address.";
        return 0;
    }

    BootHttpOutput output = {.body = body, .capacity = capacity};
    BootHttpTransfer transfer;
    int result = boot_http_follow(&url, 0, &output, &transfer, 0);
    if (result != BootHttpComplete && result != BootHttpTruncated)
    {
        *error = boot_http_error_text(result, &transfer);
        return 0;
    }
    if (!boot_http_format_url(&url, effectiveUrl, effectiveCapacity))
    {
        *error = "The final URL exceeds the address field limit.";
        return 0;
    }

    *length = output.length;
    if (result == BootHttpTruncated)
        *error = "Page preview truncated.";
    return output.status;
}

static int boot_browser_resolve_url(const char *base, const char *href, char *out, unsigned capacity)
{
    BootHttpUrl current, next;
    if (!href || !boot_http_url_text(base, &current))
        return 0;
    BootHttpLocation reference;
    unsigned length = 0;
    while (length < sizeof(reference.text) && href[length])
    {
        reference.text[length] = href[length];
        ++length;
    }
    if (!length || href[length])
        return 0;
    reference.length = length;
    if (!net_cmd_http_redirect(&reference, &current, &next))
        return 0;
    net_cmd_http_normalize_path(&next);
    return boot_http_format_url(&next, out, capacity);
}

static unsigned boot_browser_fetch_asset(const char *base, const char *href, unsigned char *body, unsigned capacity)
{
    BootHttpUrl document, asset;
    char address[BootHttpMaxUrlBytes + 1];
    if (!boot_http_url_text(base, &document) ||
        !boot_browser_resolve_url(base, href, address, sizeof(address)) ||
        !boot_http_url_text(address, &asset) || !boot_http_same_origin(&document, &asset))
        return 0;
    BootHttpOutput output = {.body = body, .capacity = capacity};
    BootHttpTransfer transfer;
    int result = boot_http_follow(&asset, 0, &output, &transfer, 1);
    return result == BootHttpComplete && output.status >= 200 && output.status < 300 ? output.length : 0;
}

int boot_network_command_http(void)
{
    NetCommandArgument subcommand, url, pinArgument, extra;
    if (boot_network_command_argument(&subcommand) == 1 && net_cmd_equals(subcommand, "get") &&
        boot_network_command_argument(&url) == 1)
    {
        unsigned char pin[BootTlsPinBytes];
        int havePin = boot_network_command_argument(&pinArgument);
        if ((!havePin || (havePin == 1 && net_cmd_http_pin(pinArgument, pin) &&
                boot_network_command_argument(&extra) == 0)) &&
            net_cmd_http_get(url, havePin ? pin : 0))
            return 1;
    }
    NET_CMD_WRITE("Usage: http get http[s]://host[:port][/path][?query] [SHA256-pin]\n");
    return 1;
}

#undef NET_CMD_WRITE
