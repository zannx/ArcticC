/* The AR9565 uses BAR0 for the register aperture and a 32-bit DMA mask.
   Reference: Linux ath9k, drivers/net/wireless/ath/ath9k/pci.c. */
enum
{
    AR9565_PCI_IDS = 0x0036168c,
    AR9565_PCI_NETWORK_CLASS = 0x0280,
    AR9565_PCI_BAR_ADDRESS_FLAGS = 0x0f,
    AR9565_PCI_BAR_MEMORY_TYPE = 0x07,
    AR9565_PCI_BAR_MEMORY_32 = 0x00,
    AR9565_PCI_BAR_MEMORY_64 = 0x04,
};

typedef struct BootAr9565Pci
{
    unsigned barLow;
    unsigned barHigh;
    unsigned command;
    unsigned registerBase;
} BootAr9565Pci;

/* Report the assigned address without changing configuration. A driver must
   still reserve and map the full aperture before dereferencing registerBase. */
static int boot_ar9565_read_pci(const BootPciDevice *device, BootAr9565Pci *out)
{
    if (device == 0 || out == 0 || device->ids != AR9565_PCI_IDS ||
        device->classRevision >> 16 != AR9565_PCI_NETWORK_CLASS)
        return 0;

    unsigned barLow = boot_pci_read(device->address, PCI_BAR0);
    unsigned type = barLow & AR9565_PCI_BAR_MEMORY_TYPE;
    unsigned barHigh = type == AR9565_PCI_BAR_MEMORY_64 ? boot_pci_read(device->address, PCI_BAR0 + 4) : 0;
    unsigned base = 0;
    if (type == AR9565_PCI_BAR_MEMORY_32 || (type == AR9565_PCI_BAR_MEMORY_64 && barHigh == 0))
        base = barLow & ~(unsigned)AR9565_PCI_BAR_ADDRESS_FLAGS;

    out->barLow = barLow;
    out->barHigh = barHigh;
    out->command = boot_pci_read(device->address, PCI_COMMAND) & 0xffffu;
    out->registerBase = base;
    return 1;
}
