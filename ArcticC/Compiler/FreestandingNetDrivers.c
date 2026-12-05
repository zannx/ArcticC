/* Drivers exchange Ethernet frames with the IPv4 stack. A driver with a
   wireless link can provide that same data path once it associates. */
enum { BootWifiSsidBytes = 32 };

typedef enum BootWifiSecurity
{
    BootWifiOpen,
    BootWifiWpa2Personal,
    BootWifiUnsupportedProtection,
} BootWifiSecurity;

typedef struct BootWifiSsid
{
    unsigned length;
    unsigned char bytes[BootWifiSsidBytes + 1];
} BootWifiSsid;

typedef struct BootWifiNetwork
{
    BootWifiSsid ssid;
    unsigned token;
    BootWifiSecurity security;
} BootWifiNetwork;

typedef struct BootWifiOperations
{
    /* Return the number of entries written, or a negative error. */
    int (*scan)(const BootPciDevice *device, BootWifiNetwork *networks, unsigned capacity);
    /* A WPA2 PMK is borrowed for this call. It is null for an open network.
       Report success only when the data path is authorized and its keys are active. */
    int (*join)(const BootPciDevice *device, unsigned token, const unsigned char *pmk);
} BootWifiOperations;

typedef struct BootNetDriver
{
    unsigned pciIds;
    unsigned pciClass;
    unsigned subsystem;
    const char *name;
    int (*platformAvailable)(void);
    int (*open)(const BootPciDevice *device);
    const unsigned char *(*mac)(void);
    int (*send)(const unsigned char *frame, unsigned length);
    unsigned (*receive)(unsigned char *frame, unsigned capacity);
    const BootWifiOperations *wifi;
} BootNetDriver;

extern int boot_terminal_reference_qemu(void) __asm__("boot_terminal_reference_qemu");

#ifdef ARCTICC_NATIVE_AR9565
static int boot_ar9565_available(void);
static int boot_ar9565_scan(const BootPciDevice *, BootWifiNetwork *, unsigned);
static int boot_ar9565_join(const BootPciDevice *, unsigned, const unsigned char *);
static int boot_ar9565_net_open(const BootPciDevice *);
static const unsigned char *boot_ar9565_net_mac(void);
static int boot_ar9565_net_send(const unsigned char *, unsigned);
static unsigned boot_ar9565_net_receive(unsigned char *, unsigned);
static const BootWifiOperations bootAr9565Wifi = {.scan = boot_ar9565_scan, .join = boot_ar9565_join};
#endif

/* Register a device only after its callbacks and platform checks are ready. */
static const BootNetDriver bootNetDrivers[] =
{
    {
        .pciIds = E1000_82540EM_PCI_IDS,
        .pciClass = PCI_ETHERNET_CLASS,
        .subsystem = E1000_QEMU_PCI_SUBSYSTEM,
        .name = "e1000",
        .platformAvailable = boot_terminal_reference_qemu,
        .open = e1000_open_device,
        .mac = e1000_mac,
        .send = e1000_send,
        .receive = e1000_receive,
    },
#ifdef ARCTICC_NATIVE_AR9565
    {
        .pciIds = AR9565_PCI_IDS,
        .pciClass = AR9565_PCI_NETWORK_CLASS,
        .name = "ar9565",
        .platformAvailable = boot_ar9565_available,
        .open = boot_ar9565_net_open,
        .mac = boot_ar9565_net_mac,
        .send = boot_ar9565_net_send,
        .receive = boot_ar9565_net_receive,
        .wifi = &bootAr9565Wifi,
    },
#endif
};

static const BootNetDriver *boot_net_find_driver(const BootPciDevice *device)
{
    for (unsigned index = 0; index < sizeof(bootNetDrivers) / sizeof(bootNetDrivers[0]); ++index)
    {
        const BootNetDriver *driver = &bootNetDrivers[index];
        if (driver->pciIds == device->ids && driver->pciClass == (device->classRevision >> 16) &&
            (!driver->subsystem || driver->subsystem == device->subsystem) &&
            (!driver->platformAvailable || driver->platformAvailable()))
            return driver;
    }
    return 0;
}

/* Discovery runs only identity checks. Activation is an explicit action. */
static const char *boot_net_driver_name(const BootPciDevice *device)
{
    const BootNetDriver *driver = boot_net_find_driver(device);
    return driver ? driver->name : 0;
}

static const BootNetDriver *boot_net_open_driver(void)
{
    BootPciDevice device;
    unsigned next = 0;
    while ((next = boot_pci_list(next, &device)) != 0)
    {
        const BootNetDriver *driver = boot_net_find_driver(&device);
        if (driver && driver->open && driver->open(&device))
            return driver;
    }
    return 0;
}
