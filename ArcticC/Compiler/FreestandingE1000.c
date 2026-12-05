/* QEMU's Intel 82540EM follows the Intel 8254x register and descriptor layout. */
enum
{
    E1000_82540EM_PCI_IDS = 0x100e8086,
    E1000_QEMU_PCI_SUBSYSTEM = 0x11001af4,

    E1000_CTRL = 0x0000,
    E1000_STATUS = 0x0008,
    E1000_ICR = 0x00c0,
    E1000_IMC = 0x00d8,
    E1000_RCTL = 0x0100,
    E1000_TCTL = 0x0400,
    E1000_TIPG = 0x0410,
    E1000_RDBAL = 0x2800,
    E1000_RDBAH = 0x2804,
    E1000_RDLEN = 0x2808,
    E1000_RDH = 0x2810,
    E1000_RDT = 0x2818,
    E1000_TDBAL = 0x3800,
    E1000_TDBAH = 0x3804,
    E1000_TDLEN = 0x3808,
    E1000_TDH = 0x3810,
    E1000_TDT = 0x3818,
    E1000_RAL = 0x5400,
    E1000_RAH = 0x5404,
    E1000_CTRL_SET_LINK_UP = 1u << 6,
    E1000_STATUS_LINK_UP = 1u << 1,
    E1000_RCTL_ENABLE = 1u << 1,
    E1000_RCTL_ACCEPT_BROADCAST = 1u << 15,
    E1000_RCTL_STRIP_CRC = 1u << 26,
    E1000_TCTL_ENABLE = 1u << 1,
    E1000_TCTL_PAD_SHORT = 1u << 3,
    E1000_TCTL_COLLISION_THRESHOLD = 15u << 4,
    E1000_TCTL_COLLISION_DISTANCE = 64u << 12,
    E1000_COPPER_INTERPACKET_GAP = 8u | (8u << 10) | (6u << 20),
    E1000_TX_END_OF_PACKET = 1u << 0,
    E1000_TX_INSERT_CRC = 1u << 1,
    E1000_TX_REPORT_STATUS = 1u << 3,
    E1000_DESC_DONE = 1u << 0,
    E1000_TX_ERRORS = (1u << 1) | (1u << 2) | (1u << 3),
    E1000_RX_END_OF_PACKET = 1u << 1,
    E1000_BAR_BYTES = 0x20000,
    E1000_RING_ALIGNMENT = 128,
    E1000_RX_COUNT = 16,
    E1000_TX_COUNT = 8,
    E1000_RX_BUFFER_BYTES = 2048,
    E1000_TX_SPINS = 65536,
    E1000_MAC_BYTES = 6,
    E1000_ETH_HEADER_BYTES = 14,
    E1000_ETH_MIN_BYTES = 60,
    E1000_ETH_MAX_BYTES = 1514,
};

#define E1000_RAH_VALID (1u << 31)
#define E1000_MMIO_START 0xc0000000u
#define E1000_MMIO_END 0xfec00000u

typedef struct
{
    unsigned addressLow;
    unsigned addressHigh;
    unsigned short length;
    unsigned short checksum;
    unsigned char status;
    unsigned char errors;
    unsigned short special;
} E1000ReceiveDescriptor;

typedef struct
{
    unsigned addressLow;
    unsigned addressHigh;
    unsigned short length;
    unsigned char checksumOffset;
    unsigned char command;
    unsigned char status;
    unsigned char checksumStart;
    unsigned short special;
} E1000TransmitDescriptor;

_Static_assert(sizeof(E1000ReceiveDescriptor) == 16, "e1000 receive descriptor size");
_Static_assert(sizeof(E1000TransmitDescriptor) == 16, "e1000 transmit descriptor size");
_Static_assert(sizeof(E1000ReceiveDescriptor) * E1000_RX_COUNT % E1000_RING_ALIGNMENT == 0,
    "e1000 receive ring length");
_Static_assert(sizeof(E1000TransmitDescriptor) * E1000_TX_COUNT % E1000_RING_ALIGNMENT == 0,
    "e1000 transmit ring length");

/* The boot image uses identity addresses and keeps these DMA areas in kernel memory. */
static volatile E1000ReceiveDescriptor e1000_rx[E1000_RX_COUNT] __attribute__((aligned(E1000_RING_ALIGNMENT)));
static volatile E1000TransmitDescriptor e1000_tx[E1000_TX_COUNT] __attribute__((aligned(E1000_RING_ALIGNMENT)));
static unsigned char e1000_rx_data[E1000_RX_COUNT][E1000_RX_BUFFER_BYTES] __attribute__((aligned(16)));
static unsigned char e1000_tx_data[E1000_TX_COUNT][E1000_ETH_MAX_BYTES];
static unsigned char e1000_mac_address[E1000_MAC_BYTES];
static volatile unsigned *e1000_registers;
static unsigned e1000_rx_next;
static unsigned e1000_tx_next;
static int e1000_rx_discard;

static void e1000_prepare_rings(volatile unsigned *registers)
{
    for (unsigned i = 0; i < E1000_RX_COUNT; ++i)
    {
        e1000_rx[i].addressLow = (unsigned)(__UINTPTR_TYPE__)e1000_rx_data[i];
        e1000_rx[i].addressHigh = 0;
        e1000_rx[i].status = 0;
    }
    for (unsigned i = 0; i < E1000_TX_COUNT; ++i)
    {
        e1000_tx[i].addressLow = (unsigned)(__UINTPTR_TYPE__)e1000_tx_data[i];
        e1000_tx[i].addressHigh = 0;
        e1000_tx[i].status = E1000_DESC_DONE;
    }

    registers[E1000_RDBAL / 4] = (unsigned)(__UINTPTR_TYPE__)e1000_rx;
    registers[E1000_RDBAH / 4] = 0;
    registers[E1000_RDLEN / 4] = sizeof(e1000_rx);
    registers[E1000_RDH / 4] = 0;
    registers[E1000_RDT / 4] = E1000_RX_COUNT - 1;
    registers[E1000_TDBAL / 4] = (unsigned)(__UINTPTR_TYPE__)e1000_tx;
    registers[E1000_TDBAH / 4] = 0;
    registers[E1000_TDLEN / 4] = sizeof(e1000_tx);
    registers[E1000_TDH / 4] = 0;
    registers[E1000_TDT / 4] = 0;
}

/* The driver registry checks the PCI and QEMU platform IDs before invoking this callback. */
static int e1000_open_device(const BootPciDevice *device)
{
    unsigned bdf = device->address;
    unsigned bar = boot_pci_read(bdf, PCI_BAR0);
    /* Firmware has assigned this 128 KiB range in the reference PC's PCI aperture. */
    if ((bar & (E1000_BAR_BYTES - 1)) != 0 || bar < E1000_MMIO_START || bar >= E1000_MMIO_END)
        return 0;

    unsigned short command = (unsigned short)boot_pci_read(bdf, PCI_COMMAND);
    unsigned short memoryOnly = (command | PCI_CMD_MEMORY | PCI_CMD_MASK_INTX) & ~PCI_CMD_MASTER;
    boot_pci_write_command(bdf, memoryOnly);
    volatile unsigned *regs = (volatile unsigned *)(__UINTPTR_TYPE__)bar;
    unsigned enabled = boot_pci_read(bdf, PCI_COMMAND);
    if ((enabled & (PCI_CMD_MEMORY | PCI_CMD_MASTER)) != PCI_CMD_MEMORY)
        goto failed;

    unsigned status = regs[E1000_STATUS / 4];
    unsigned low = regs[E1000_RAL / 4];
    unsigned high = regs[E1000_RAH / 4];
    if (status == 0 || status == ~0u || (high & E1000_RAH_VALID) == 0 ||
        (low & 1u) != 0 || (low | (high & 0xffffu)) == 0)
        goto failed;

    regs[E1000_IMC / 4] = ~0u;
    (void)regs[E1000_ICR / 4];
    regs[E1000_RCTL / 4] = 0;
    regs[E1000_TCTL / 4] = 0;
    e1000_prepare_rings(regs);

    // On x86 these memory operations also precede the MMIO and port writes.
    __asm__ volatile ("" : : : "memory");
    boot_pci_write_command(bdf, memoryOnly | PCI_CMD_MASTER);
    if ((boot_pci_read(bdf, PCI_COMMAND) & PCI_CMD_MASTER) == 0)
        goto failed;

    regs[E1000_CTRL / 4] |= E1000_CTRL_SET_LINK_UP;
    regs[E1000_TIPG / 4] = E1000_COPPER_INTERPACKET_GAP;
    regs[E1000_TCTL / 4] = E1000_TCTL_ENABLE | E1000_TCTL_PAD_SHORT
        | E1000_TCTL_COLLISION_THRESHOLD | E1000_TCTL_COLLISION_DISTANCE;
    regs[E1000_RCTL / 4] = E1000_RCTL_ENABLE | E1000_RCTL_ACCEPT_BROADCAST | E1000_RCTL_STRIP_CRC;

    for (unsigned i = 0; i < 4; ++i)
        e1000_mac_address[i] = (unsigned char)(low >> (i * 8));
    e1000_mac_address[4] = (unsigned char)high;
    e1000_mac_address[5] = (unsigned char)(high >> 8);
    e1000_registers = regs;
    return 1;

failed:
    boot_pci_write_command(bdf, command & ~PCI_CMD_MASTER);
    return 0;
}

static const unsigned char *e1000_mac(void)
{
    return e1000_registers != 0 ? e1000_mac_address : 0;
}

static int e1000_send(const unsigned char *frame, unsigned length)
{
    if (e1000_registers == 0 || frame == 0 || length < E1000_ETH_HEADER_BYTES
        || length > E1000_ETH_MAX_BYTES || (e1000_registers[E1000_STATUS / 4] & E1000_STATUS_LINK_UP) == 0)
        return 0;

    unsigned index = e1000_tx_next;
    unsigned previous = (index + E1000_TX_COUNT - 1) % E1000_TX_COUNT;
    volatile E1000TransmitDescriptor *descriptor = &e1000_tx[index];
    if ((e1000_tx[previous].status & E1000_DESC_DONE) == 0 || (descriptor->status & E1000_DESC_DONE) == 0)
        return 0;

    unsigned wireLength = length < E1000_ETH_MIN_BYTES ? E1000_ETH_MIN_BYTES : length;
    for (unsigned i = 0; i < wireLength; ++i)
        e1000_tx_data[index][i] = i < length ? frame[i] : 0;

    descriptor->length = (unsigned short)wireLength;
    descriptor->command = E1000_TX_END_OF_PACKET | E1000_TX_INSERT_CRC | E1000_TX_REPORT_STATUS;
    descriptor->status = 0;
    __asm__ volatile ("" : : : "memory");
    e1000_tx_next = (index + 1) % E1000_TX_COUNT;
    e1000_registers[E1000_TDT / 4] = e1000_tx_next;
    for (unsigned wait = 0; wait < E1000_TX_SPINS; ++wait)
    {
        unsigned char status = descriptor->status;
        if ((status & E1000_DESC_DONE) != 0)
            return (status & E1000_TX_ERRORS) == 0;
    }
    return 0;
}

static unsigned e1000_receive(unsigned char *frame, unsigned capacity)
{
    if (e1000_registers == 0 || frame == 0 || capacity < E1000_ETH_HEADER_BYTES)
        return 0;

    for (unsigned packets = 0; packets < E1000_RX_COUNT; ++packets)
    {
        unsigned index = e1000_rx_next;
        volatile E1000ReceiveDescriptor *descriptor = &e1000_rx[index];
        unsigned char status = descriptor->status;
        if ((status & E1000_DESC_DONE) == 0)
            return 0;

        __asm__ volatile ("" : : : "memory");
        unsigned length = descriptor->length;
        int last = (status & E1000_RX_END_OF_PACKET) != 0;
        int valid = !e1000_rx_discard && last && descriptor->errors == 0
            && length >= E1000_ETH_HEADER_BYTES && length <= E1000_ETH_MAX_BYTES && length <= capacity;
        if (valid)
        {
            for (unsigned i = 0; i < length; ++i)
                frame[i] = e1000_rx_data[index][i];
        }
        e1000_rx_discard = !last;
        descriptor->status = 0;
        __asm__ volatile ("" : : : "memory");
        e1000_rx_next = (index + 1) % E1000_RX_COUNT;
        e1000_registers[E1000_RDT / 4] = index;
        if (valid)
            return length;
    }
    return 0;
}
