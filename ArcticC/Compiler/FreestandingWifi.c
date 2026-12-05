/* The console and desktop share PCI discovery. Only a registered radio
   provider can populate this bounded snapshot or attempt an association. */
enum
{
    BootWifiMaxNetworks = 6,
    BootWifiNoAdapter = 0,
    BootWifiNoDriver = 1,
    BootWifiScanReady = 2,
    BootWifiScanError = 3,
};

static BootWifiNetwork bootWifiNetworks[BootWifiMaxNetworks];
static BootWifiSsid bootWifiDisplayNames[BootWifiMaxNetworks];
static unsigned bootWifiCount;
static unsigned bootWifiSelected = ~0u;
static unsigned bootWifiScanStatus;
static BootPciDevice bootWifiDevice;
static const BootNetDriver *bootWifiDriver;
static BootPciDevice bootWifiConnectedDevice;
static const BootNetDriver *bootWifiConnectedDriver;
static void (*bootWifiWaitService)(void);
static unsigned bootWifiLastServiceTick = ~0u;
static int bootWifiWaitActive;

#ifdef ARCTICC_NATIVE_AR9565
static void boot_ar9565_driver_initialize(void);
#endif

void boot_wifi_initialize(void) __asm__("boot_wifi_initialize");
int boot_wifi_available(void) __asm__("boot_wifi_available");
unsigned boot_wifi_scan(void) __asm__("boot_wifi_scan");
unsigned boot_wifi_scan_status(void) __asm__("boot_wifi_scan_status");
unsigned boot_wifi_count(void) __asm__("boot_wifi_count");
unsigned boot_wifi_selected(void) __asm__("boot_wifi_selected");
const unsigned char *boot_wifi_name(unsigned index) __asm__("boot_wifi_name");
unsigned boot_wifi_protected(unsigned index) __asm__("boot_wifi_protected");
int boot_wifi_select(unsigned index) __asm__("boot_wifi_select");
int boot_wifi_join(const unsigned char *password, unsigned length) __asm__("boot_wifi_join");
int boot_wifi_dhcp(void) __asm__("boot_wifi_dhcp");
void boot_wifi_set_wait_service(void (*service)(void)) __asm__("boot_wifi_set_wait_service");

void boot_wifi_initialize(void)
{
#ifdef ARCTICC_NATIVE_AR9565
    boot_ar9565_driver_initialize();
#endif
}

int boot_wifi_available(void)
{
#ifdef ARCTICC_NATIVE_AR9565
    return boot_ar9565_available();
#else
    return 0;
#endif
}

void boot_wifi_set_wait_service(void (*service)(void))
{
    bootWifiWaitService = service;
    bootWifiLastServiceTick = ~0u;
}

/* The GUI callback may update input state and the cursor, never dispatch actions. */
static void boot_wifi_service_wait(void)
{
    if (!bootWifiWaitActive || !bootWifiWaitService)
        return;

    unsigned tick = boot_get_ticks();
    if (tick != bootWifiLastServiceTick)
    {
        bootWifiLastServiceTick = tick;
        bootWifiWaitService();
    }
}

unsigned boot_wifi_scan(void)
{
    boot_wifi_initialize();
    bootWifiCount = 0;
    bootWifiSelected = ~0u;
    bootWifiDriver = 0;
    bootWifiScanStatus = BootWifiNoAdapter;

    BootPciDevice device;
    unsigned next = 0;
    while ((next = boot_pci_list(next, &device)) != 0)
    {
        const BootNetDriver *driver = boot_net_find_driver(&device);
        const BootWifiChip *chip = boot_wifi_identify(device.ids & 0xffffu, device.ids >> 16);
        if (bootWifiScanStatus == BootWifiNoAdapter && (chip || (device.classRevision >> 16) == 0x0280))
            bootWifiScanStatus = BootWifiNoDriver;
        if (driver == 0 || driver->wifi == 0 || driver->wifi->scan == 0 || driver->wifi->join == 0)
            continue;

        bootWifiWaitActive = 1;
        int scanned = driver->wifi->scan(&device, bootWifiNetworks, BootWifiMaxNetworks);
        bootWifiWaitActive = 0;
        if (scanned < 0 || scanned > BootWifiMaxNetworks)
        {
            bootWifiScanStatus = BootWifiScanError;
            continue;
        }

        for (int index = 0; index < scanned; ++index)
        {
            BootWifiNetwork *network = &bootWifiNetworks[index];
            if (network->ssid.length == 0 || network->ssid.length > BootWifiSsidBytes)
                continue;
            BootWifiSsid *display = &bootWifiDisplayNames[bootWifiCount];
            display->length = network->ssid.length;
            for (unsigned byte = 0; byte < display->length; ++byte)
            {
                unsigned char value = network->ssid.bytes[byte];
                display->bytes[byte] = value < 32 || value == 127 ? '?' : value;
            }
            display->bytes[display->length] = 0;
            bootWifiNetworks[bootWifiCount++] = *network;
        }
        bootWifiDevice = device;
        bootWifiDriver = driver;
        bootWifiScanStatus = BootWifiScanReady;
        break;
    }
    return bootWifiScanStatus;
}

unsigned boot_wifi_scan_status(void) { return bootWifiScanStatus; }
unsigned boot_wifi_count(void) { return bootWifiCount; }
unsigned boot_wifi_selected(void) { return bootWifiSelected; }

const unsigned char *boot_wifi_name(unsigned index)
{
    return index < bootWifiCount ? (const unsigned char *)&bootWifiDisplayNames[index] : 0;
}

unsigned boot_wifi_protected(unsigned index)
{
    return index < bootWifiCount && bootWifiNetworks[index].security != BootWifiOpen;
}

int boot_wifi_select(unsigned index)
{
    if (index >= bootWifiCount)
        return 0;
    bootWifiSelected = index;
    return 1;
}

static int boot_wifi_join_network(const BootWifiNetwork *network, const unsigned char *pmk)
{
    if (bootWifiConnectedDriver == bootWifiDriver)
    {
        net_forget_driver(bootWifiConnectedDriver);
        bootWifiConnectedDriver = 0;
    }
    bootWifiWaitActive = 1;
    int joined = bootWifiDriver->wifi->join(&bootWifiDevice, network->token, pmk);
    bootWifiWaitActive = 0;
    if (joined <= 0)
        return -3;

    bootWifiConnectedDevice = bootWifiDevice;
    bootWifiConnectedDriver = bootWifiDriver;
    return 1;
}

int boot_wifi_join(const unsigned char *password, unsigned length)
{
    if (!bootWifiDriver)
        return -1;
    if (bootWifiSelected >= bootWifiCount)
        return 0;

    const BootWifiNetwork *network = &bootWifiNetworks[bootWifiSelected];
    if (network->security == BootWifiOpen)
        return boot_wifi_join_network(network, 0);
    if (network->security != BootWifiWpa2Personal)
        return -4;

    unsigned char pmk[BootWpa2PmkBytes];
    if (!boot_wpa2_derive_pmk(password, length, network->ssid.bytes, network->ssid.length, pmk))
        return -2;
    int joined = boot_wifi_join_network(network, pmk);
    boot_wpa2_clear(pmk, sizeof(pmk));
    return joined;
}

int boot_wifi_dhcp(void)
{
    const BootNetDriver *driver = bootWifiConnectedDriver;
    if (!driver)
        return 0;
    if (!driver->open || !driver->open(&bootWifiConnectedDevice))
    {
        net_forget_driver(driver);
        bootWifiConnectedDriver = 0;
        return 0;
    }
    bootWifiWaitActive = 1;
    int result = net_dhcp_on_driver(driver, bootWifiWaitService ? boot_wifi_service_wait : 0);
    bootWifiWaitActive = 0;
    if (result < 0 && !net_live_mac(driver))
    {
        net_forget_driver(driver);
        bootWifiConnectedDriver = 0;
        return 0;
    }
    return result;
}
