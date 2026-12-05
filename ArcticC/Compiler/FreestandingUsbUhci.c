/* A bounded USB descriptor inventory for QEMU's PIIX3 UHCI controller.
   Register and DMA layout follow the Intel UHCI 1.1 design guide. */
typedef struct BootUsbDevice
{
    unsigned port;
    unsigned vendor;
    unsigned device;
} BootUsbDevice;

enum
{
    UhciPiix3Ids = 0x70208086,
    UhciPciClass = 0x0c0300,
    UhciPciBar = 0x20,
    UhciPciIo = 1u,
    UhciIoWindow = 0x20,
    UhciMinPciIoAddress = 0xc000,
    UhciLastPciIoAddress = 0x10000 - UhciIoWindow,
    UhciCommand = 0,
    UhciStatus = 2,
    UhciInterrupts = 4,
    UhciFrameNumber = 6,
    UhciFrameBase = 8,
    UhciPort1 = 0x10,
    UhciRun = 1u,
    UhciConfigure = 1u << 6,
    UhciMaxPacket64 = 1u << 7,
    UhciStoppedCommandBits = UhciConfigure | UhciMaxPacket64,
    UhciHalted = 1u << 5,
    UhciStatusEvents = UhciHalted - 1u,
    UhciPortConnected = 1u,
    UhciPortEnabled = 1u << 2,
    UhciPortResuming = 1u << 6,
    UhciPortLowSpeed = 1u << 8,
    UhciPortReset = 1u << 9,
    UhciPortSuspended = 1u << 12,
    UhciPortBusy = UhciPortEnabled | UhciPortResuming | UhciPortReset | UhciPortSuspended,
    UhciTerminate = 1u,
    UhciQueueLink = 2u,
    UhciDepthFirst = 4u,
    UhciLengthMask = 0x7ff,
    UhciTdErrors = (1u << 23) - (1u << 17),
    UhciTdActive = 1u << 23,
    UhciTdLowSpeed = 1u << 26,
    UhciTdRetries = 3u << 27,
    UhciData1 = 1u << 19,
    UhciPidSetup = 0x2d,
    UhciPidOut = 0xe1,
    UhciPidIn = 0x69,
    UhciFrameCount = 1024,
    UhciRootPorts = 2,
    UhciSetupBytes = 8,
    UhciDeviceDescriptorBytes = 18,
    UhciMaxTds = 5,
    UhciPollLimit = 20000000,
    UhciTransferTicks = 20,
    UhciResetTicks = 6,
    UhciRecoveryTicks = 3,
};

typedef struct UhciTransfer
{
    unsigned next;
    unsigned status;
    unsigned token;
    unsigned buffer;
} UhciTransfer;

typedef struct UhciQueue
{
    unsigned next;
    unsigned transfer;
} UhciQueue;

_Static_assert(sizeof(unsigned) == 4 && sizeof(UhciTransfer) == 16, "UHCI requires 32-bit DMA entries");
static unsigned uhciFrames[UhciFrameCount] __attribute__((aligned(4096)));
static volatile UhciQueue uhciQueue __attribute__((aligned(16)));
static volatile UhciTransfer uhciTransfers[UhciMaxTds] __attribute__((aligned(16)));
static unsigned char uhciSetup[UhciSetupBytes];
static volatile unsigned char uhciDescriptor[UhciDeviceDescriptorBytes];

extern unsigned boot_get_ticks(void) __asm__("boot_get_ticks");
extern int boot_terminal_reference_qemu(void) __asm__("boot_terminal_reference_qemu");

static unsigned uhci_physical(const volatile void *pointer)
{
    return (unsigned)(__UINTPTR_TYPE__)pointer;
}

static unsigned short uhci_read16(unsigned base, unsigned offset)
{
    unsigned short port = (unsigned short)(base + offset);
    unsigned short value;
    __asm__ volatile ("inw %%dx, %%ax" : "=a"(value) : "d"(port) : "memory");
    return value;
}

static void uhci_write16(unsigned base, unsigned offset, unsigned short value)
{
    unsigned short port = (unsigned short)(base + offset);
    __asm__ volatile ("outw %%ax, %%dx" : : "a"(value), "d"(port) : "memory");
}

static unsigned uhci_read_base(unsigned io)
{
    unsigned short port = (unsigned short)(io + UhciFrameBase);
    unsigned value;
    __asm__ volatile ("inl %%dx, %%eax" : "=a"(value) : "d"(port) : "memory");
    return value;
}

static void uhci_write_base(unsigned io, unsigned value)
{
    unsigned short port = (unsigned short)(io + UhciFrameBase);
    __asm__ volatile ("outl %%eax, %%dx" : : "a"(value), "d"(port) : "memory");
}

static unsigned uhci_elapsed(unsigned start)
{
    return (boot_get_ticks() - start) & 0x7fffffffu;
}

static int uhci_wait(unsigned ticks)
{
    unsigned start = boot_get_ticks();
    for (unsigned poll = 0; poll < UhciPollLimit; ++poll)
    {
        if (uhci_elapsed(start) >= ticks)
            return 1;
        __asm__ volatile ("pause");
    }
    return 0;
}

static void uhci_td(unsigned index, unsigned token, unsigned length, const volatile void *buffer, int lowSpeed)
{
    volatile UhciTransfer *transfer = &uhciTransfers[index];
    transfer->next = UhciTerminate;
    transfer->status = UhciTdActive | UhciTdRetries | UhciLengthMask | (lowSpeed ? UhciTdLowSpeed : 0u);
    transfer->token = token | (((length - 1u) & UhciLengthMask) << 21);
    transfer->buffer = uhci_physical(buffer);
    if (index != 0)
        uhciTransfers[index - 1].next = uhci_physical(transfer) | UhciDepthFirst;
}

static void uhci_halt(unsigned io, unsigned short command)
{
    uhci_write16(io, UhciCommand, command);
    /* Poll the hardware, not the queue. QEMU acknowledges Run/Stop immediately. */
    for (unsigned poll = 0; poll < 1000 && !(uhci_read16(io, UhciStatus) & UhciHalted); ++poll)
        __asm__ volatile ("pause");
}

static int uhci_get_descriptor(unsigned io, unsigned short command, unsigned length, unsigned packetSize, int lowSpeed)
{
    /* Standard GET_DESCRIPTOR(Device), default address and control endpoint. */
    uhciSetup[0] = 0x80;
    uhciSetup[1] = 6;
    uhciSetup[2] = 0;
    uhciSetup[3] = 1;
    uhciSetup[4] = 0;
    uhciSetup[5] = 0;
    uhciSetup[6] = (unsigned char)length;
    uhciSetup[7] = 0;
    for (unsigned offset = 0; offset < length; ++offset)
        uhciDescriptor[offset] = 0;

    unsigned expected[UhciMaxTds] = { UhciSetupBytes };
    uhci_td(0, UhciPidSetup, UhciSetupBytes, uhciSetup, lowSpeed);
    unsigned count = 1;
    unsigned toggle = UhciData1;
    for (unsigned offset = 0; offset < length;)
    {
        unsigned remaining = length - offset;
        unsigned chunk = remaining < packetSize ? remaining : packetSize;
        expected[count] = chunk;
        uhci_td(count++, UhciPidIn | toggle, chunk, uhciDescriptor + offset, lowSpeed);
        toggle ^= UhciData1;
        offset += chunk;
    }
    uhci_td(count, UhciPidOut | UhciData1, 0, 0, lowSpeed);

    uhciQueue.transfer = uhci_physical(uhciTransfers);
    uhci_write16(io, UhciCommand, command | UhciRun);

    unsigned start = boot_get_ticks();
    for (unsigned poll = 0; poll < UhciPollLimit && uhci_elapsed(start) < UhciTransferTicks; ++poll)
    {
        if ((uhciTransfers[count].status & UhciTdActive) == 0)
            break;
        if (uhci_read16(io, UhciStatus) & UhciHalted)
            break;
        __asm__ volatile ("pause");
    }
    uhci_halt(io, command);
    if (!(uhci_read16(io, UhciStatus) & UhciHalted))
        return 0;

    for (unsigned index = 0; index <= count; ++index)
    {
        unsigned status = uhciTransfers[index].status;
        if ((status & (UhciTdActive | UhciTdErrors)) || ((status + 1u) & UhciLengthMask) != expected[index])
            return 0;
    }
    return 1;
}

static int uhci_read_port(unsigned io, unsigned short command, unsigned port, BootUsbDevice *device)
{
    unsigned portRegister = UhciPort1 + port * 2;
    if (!(uhci_read16(io, portRegister) & UhciPortConnected))
        return 0;

    uhci_write16(io, portRegister, UhciPortReset);
    int ready = uhci_wait(UhciResetTicks);
    uhci_write16(io, portRegister, 0);
    if (!ready || !uhci_wait(UhciRecoveryTicks))
        return 0;
    unsigned portStatus = uhci_read16(io, portRegister);
    if (!(portStatus & UhciPortConnected))
        return 0;

    uhci_write16(io, portRegister, UhciPortEnabled);
    int lowSpeed = (portStatus & UhciPortLowSpeed) != 0;
    int success = uhci_get_descriptor(io, command, UhciSetupBytes, UhciSetupBytes, lowSpeed);
    unsigned packetSize = uhciDescriptor[7];
    if (success && uhciDescriptor[0] == UhciDeviceDescriptorBytes && uhciDescriptor[1] == 1 &&
        (packetSize == 8 || (!lowSpeed && (packetSize == 16 || packetSize == 32 || packetSize == 64))))
        success = uhci_get_descriptor(io, command, UhciDeviceDescriptorBytes, packetSize, lowSpeed);
    else
        success = 0;
    uhci_write16(io, portRegister, 0);

    if (!success || uhciDescriptor[0] != UhciDeviceDescriptorBytes || uhciDescriptor[1] != 1)
        return 0;
    device->port = port + 1;
    device->vendor = uhciDescriptor[8] | (unsigned)uhciDescriptor[9] << 8;
    device->device = uhciDescriptor[10] | (unsigned)uhciDescriptor[11] << 8;
    return device->vendor != 0;
}

static unsigned uhci_inventory_controller(unsigned bdf, unsigned io, unsigned short pciCommand, BootUsbDevice *out,
    unsigned capacity)
{
    unsigned short oldCommand = uhci_read16(io, UhciCommand);
    unsigned short oldStatus = uhci_read16(io, UhciStatus);
    if ((oldCommand & ~UhciStoppedCommandBits) || !(oldStatus & UhciHalted))
        return 0;

    /* Only take an idle schedule with idle root ports. */
    unsigned short ports = uhci_read16(io, UhciPort1) | uhci_read16(io, UhciPort1 + 2);
    if ((ports & UhciPortBusy) || !(ports & UhciPortConnected))
        return 0;

    unsigned short oldInterrupts = uhci_read16(io, UhciInterrupts);
    unsigned short oldFrame = uhci_read16(io, UhciFrameNumber);
    unsigned oldBase = uhci_read_base(io);
    unsigned short command = UhciConfigure | UhciMaxPacket64;
    uhciQueue.next = UhciTerminate;
    uhciQueue.transfer = UhciTerminate;
    for (unsigned frame = 0; frame < UhciFrameCount; ++frame)
        uhciFrames[frame] = uhci_physical(&uhciQueue) | UhciQueueLink;

    uhci_write16(io, UhciInterrupts, 0);
    uhci_write16(io, UhciFrameNumber, 0);
    uhci_write_base(io, uhci_physical(uhciFrames));
    boot_pci_write_command(bdf, pciCommand | PCI_CMD_MASTER | PCI_CMD_MASK_INTX);

    unsigned found = 0;
    for (unsigned port = 0; port < UhciRootPorts && found < capacity; ++port)
    {
        if (uhci_read_port(io, command, port, &out[found]))
            ++found;
        if (!(uhci_read16(io, UhciStatus) & UhciHalted))
            break;
    }

    uhci_halt(io, oldCommand);
    if (uhci_read16(io, UhciStatus) & UhciHalted)
    {
        uhci_write_base(io, oldBase);
        uhci_write16(io, UhciFrameNumber, oldFrame);
        uhci_write16(io, UhciStatus, uhci_read16(io, UhciStatus) & ~oldStatus & UhciStatusEvents);
        uhci_write16(io, UhciInterrupts, oldInterrupts);
        boot_pci_write_command(bdf, pciCommand);
    }
    else
    {
        /* Fail closed if a schedule did not stop as expected. */
        boot_pci_write_command(bdf, pciCommand & ~PCI_CMD_MASTER);
        return 0;
    }
    return found;
}

static unsigned boot_usb_inventory(BootUsbDevice *out, unsigned capacity)
{
    if (out == 0 || capacity == 0 || !boot_terminal_reference_qemu())
        return 0;

    BootPciDevice device;
    unsigned next = 0;
    while ((next = boot_pci_list(next, &device)) != 0)
    {
        if (device.ids != UhciPiix3Ids || device.classRevision >> 8 != UhciPciClass)
            continue;
        unsigned bar = boot_pci_read(device.address, UhciPciBar);
        unsigned io = bar & ~(UhciIoWindow - 1u);
        if ((bar & (UhciIoWindow - 1u)) != UhciPciIo || io < UhciMinPciIoAddress || io > UhciLastPciIoAddress)
            continue;

        unsigned short original = (unsigned short)boot_pci_read(device.address, PCI_COMMAND);
        if (!(original & UhciPciIo))
            continue;
        unsigned found = uhci_inventory_controller(device.address, io, original, out, capacity);
        if (found != 0)
            return found;
    }
    return 0;
}
