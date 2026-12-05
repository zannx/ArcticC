/* PCI configuration mechanism 1 in the freestanding x86 kernel. */
enum
{
    PCI_ID = 0x00,
    PCI_COMMAND = 0x04,
    PCI_CLASS_REVISION = 0x08,
    PCI_HEADER = 0x0c,
    PCI_BAR0 = 0x10,
    PCI_SUBSYSTEM = 0x2c,
    PCI_CONFIG_ADDRESS = 0xcf8,
    PCI_CMD_MEMORY = 1u << 1,
    PCI_CMD_MASTER = 1u << 2,
    PCI_CMD_MASK_INTX = 1u << 10,
    PCI_FUNCTION_COUNT = 1u << 16,
    PCI_FUNCTIONS_PER_SLOT = 8,
    PCI_MULTIFUNCTION = 0x80,
    PCI_NO_VENDOR = 0xffff,
    PCI_ETHERNET_CLASS = 0x0200,
};

typedef struct BootPciDevice
{
    unsigned address;
    unsigned ids;
    unsigned classRevision;
    unsigned subsystem;
} BootPciDevice;

static unsigned boot_pci_read(unsigned bdf, unsigned offset)
{
    unsigned value = 0x80000000u | (bdf << 8) | offset;
    unsigned short port = PCI_CONFIG_ADDRESS;
    /* Preserve IF and keep the shared selector/data cycle together. */
    __asm__ volatile ("pushfl\n\tcli\n\toutl %%eax, %%dx\n\taddw $4, %%dx\n\tinl %%dx, %%eax\n\tpopfl"
        : "+a"(value), "+d"(port) : : "cc", "memory");
    return value;
}

static void boot_pci_write_command(unsigned bdf, unsigned short command)
{
    unsigned selector = 0x80000000u | (bdf << 8) | PCI_COMMAND;
    unsigned short port = PCI_CONFIG_ADDRESS;
    /* A 16-bit write avoids acknowledging the adjacent status bits. */
    __asm__ volatile ("pushfl\n\tcli\n\toutl %%eax, %%dx\n\taddw $4, %%dx\n\tmovw %%cx, %%ax\n\toutw %%ax, %%dx\n\tpopfl"
        : "+a"(selector), "+d"(port) : "c"(command) : "cc", "memory");
}

/* Start at the inclusive packed BDF and return the next starting point, or zero. */
static unsigned boot_pci_list(unsigned start, BootPciDevice *out)
{
    if (out == 0 || start >= PCI_FUNCTION_COUNT)
        return 0;

    for (unsigned slot = start & ~7u; slot < PCI_FUNCTION_COUNT; slot += PCI_FUNCTIONS_PER_SLOT)
    {
        unsigned ids = boot_pci_read(slot, PCI_ID);
        if ((ids & PCI_NO_VENDOR) == PCI_NO_VENDOR)
            continue;

        unsigned header = boot_pci_read(slot, PCI_HEADER) >> 16;
        unsigned functions = (header & PCI_MULTIFUNCTION) ? PCI_FUNCTIONS_PER_SLOT : 1;
        unsigned firstFunction = slot < start ? start - slot : 0;
        for (unsigned function = firstFunction; function < functions; ++function)
        {
            unsigned bdf = slot + function;
            unsigned deviceIds = function == 0 ? ids : boot_pci_read(bdf, PCI_ID);
            if ((deviceIds & PCI_NO_VENDOR) == PCI_NO_VENDOR)
                continue;

            unsigned deviceHeader = function == 0 ? header : boot_pci_read(bdf, PCI_HEADER) >> 16;
            out->address = bdf;
            out->ids = deviceIds;
            out->classRevision = boot_pci_read(bdf, PCI_CLASS_REVISION);
            out->subsystem = (deviceHeader & 0x7fu) == 0 ? boot_pci_read(bdf, PCI_SUBSYSTEM) : 0;
            return bdf + 1;
        }
    }

    return 0;
}
