/* Reference hardware-preview driver for 2.4 GHz, 20 MHz, one chain, and
   legacy infrastructure WPA2-Personal. Select the ETSI profile after the
   native PCI endpoint's identity DMA has been verified. Scanning starts
   device setup; selecting the profile alone does not write to the radio. */
enum
{
    Ar9565ScanChannels = (1u << 13) - 1,
    Ar9565AccessPointSlots = 6,
    Ar9565EtsiCtl = 0x30,
    Ar9565EtsiEirp = 40, /* Half-dBm. */
    Ar9565BoardAntennaGain = 99,
    Ar9565ScanTsfLow = 0x804c,
    Ar9565ScanRxFrameCycles = 0x80f0,
    Ar9565ScanRxBusyCycles = 0x80f4,
    Ar9565ScanTotalCycles = 0x80f8,
};

typedef enum BootAr9565DriverStatus
{
    Ar9565DriverOff,
    Ar9565DriverDmaUnverified,
    Ar9565DriverArmed,
    Ar9565DriverResources,
    Ar9565DriverWake,
    Ar9565DriverQueues,
    Ar9565DriverBoard,
    Ar9565DriverRadio,
    Ar9565DriverRfKill,
    Ar9565DriverMac,
    Ar9565DriverPower,
    Ar9565DriverTxCalibration,
    Ar9565DriverDma,
    Ar9565DriverScanReady,
    Ar9565DriverJoinFailed,
    Ar9565DriverConnected,
    Ar9565DriverDataTxStopped,
    Ar9565DriverDataRxStopped,
} BootAr9565DriverStatus;

typedef struct BootAr9565ScanSample
{
    unsigned tsf;
    unsigned rxCycles;
    unsigned busyCycles;
    unsigned totalCycles;
} BootAr9565ScanSample;

typedef struct BootAr9565Driver
{
    BootAr9565Platform platform;
    BootAr9565Dma dma;
    BootAr9565StationRadio radio;
    BootWifiStationIo station;
    BootWifiStationLink link;
    BootWifiStationTarget accessPoints[Ar9565AccessPointSlots];
    unsigned accessPointCount;
    unsigned scanChannel;
    unsigned scanChannelsReady;
    unsigned scanFrames;
    unsigned scanDmaCompleted;
    unsigned scanDmaDropped;
    unsigned scanPcuBeacons;
    unsigned scanPcuFcsFailures;
    BootAr9565ScanSample scanStart;
    unsigned scanRadioSamples;
    unsigned scanRxEnabled;
    unsigned scanListenUs;
    unsigned scanRxCycles;
    unsigned scanBusyCycles;
    unsigned scanTotalCycles;
    int scanNoiseMinDbm;
    int scanNoiseMaxDbm;
    unsigned scanNoiseLoaded;
    int scanning;
    unsigned lastRfTick;
    int rfKillProbed;
    BootAr9565RfKillStatus rfKillStatus;
    BootAr9565RfKillSample rfKillSample;
    unsigned char board[BootAr9565BoardImageBytes];
    int armed;
    int claimed;
    Ar9565DmaProof dmaProof;
    BootAr9565ClaimTrace claimTrace;
    BootAr9565DriverStatus status;
    BootWifiJoinTrace joinTrace;
    int joinAttempted;
} BootAr9565Driver;

static BootAr9565Driver bootAr9565Driver;
static int bootAr9565StartupChecked;

extern int boot_terminal_native_hardware(void) __asm__("boot_terminal_native_hardware");
extern volatile unsigned bootAr9565TimerTicks __asm__("boot_timer_ticks");
void boot_ar9565_tick(void) __asm__("boot_ar9565_tick");

static int ar9565_driver_cpuid(unsigned leaf, unsigned *outEcx)
{
    unsigned flags;
    unsigned changed;
    __asm__ volatile ("pushfl\n\tpopl %0\n\tmovl %0, %1\n\txorl $0x200000, %1\n\tpushl %1\n\tpopfl\n\t"
        "pushfl\n\tpopl %1\n\tpushl %0\n\tpopfl" : "=&r"(flags), "=&r"(changed) : : "cc");
    if (((flags ^ changed) & 0x200000u) == 0)
        return 0;
    unsigned eax;
    unsigned ebx;
    unsigned ecx;
    unsigned edx;
    __asm__ volatile ("cpuid" : "=a"(eax), "=b"(ebx), "=c"(ecx), "=d"(edx) : "a"(0), "c"(0));
    if (eax < leaf)
        return 0;
    __asm__ volatile ("cpuid" : "=a"(eax), "=b"(ebx), "=c"(ecx), "=d"(edx) : "a"(leaf), "c"(0));
    *outEcx = ecx;
    return 1;
}

static int ar9565_driver_random(void *context, unsigned char *output, unsigned length)
{
    (void)context;
    unsigned ecx;
    if (!ar9565_driver_cpuid(1, &ecx) || (ecx & (1u << 30)) == 0)
        return 0;
    unsigned word = 0;
    unsigned previous = 0;
    for (unsigned offset = 0; offset < length; offset += 4)
    {
        unsigned char valid = 0;
        for (unsigned retry = 0; retry < 10 && !valid; ++retry)
        {
            __asm__ volatile ("rdrand %0\n\tsetc %1" : "=r"(word), "=qm"(valid) : : "cc");
            if (word == 0 || word == ~0u || (offset != 0 && word == previous))
                valid = 0;
        }
        if (!valid)
        {
            boot_wpa2_clear(output, length);
            return 0;
        }
        for (unsigned index = 0; index < 4 && offset + index < length; ++index)
            output[offset + index] = (unsigned char)(word >> (8 * index));
        previous = word;
    }
    return 1;
}

static BootAr9565ScanSample ar9565_driver_scan_sample(const BootAr9565Io *io)
{
    return (BootAr9565ScanSample){
        .tsf = io->read(io->context, Ar9565ScanTsfLow),
        .rxCycles = io->read(io->context, Ar9565ScanRxFrameCycles),
        .busyCycles = io->read(io->context, Ar9565ScanRxBusyCycles),
        .totalCycles = io->read(io->context, Ar9565ScanTotalCycles),
    };
}

static void ar9565_driver_record_receive(BootAr9565Driver *driver)
{
    const BootAr9565Io *io = &driver->platform.io;
    BootAr9565ScanSample end = ar9565_driver_scan_sample(io);
    BootAr9565ScanSample start = driver->scanStart;
    if (start.tsf != ~0u && end.tsf != ~0u && start.rxCycles != ~0u && end.rxCycles != ~0u &&
        start.busyCycles != ~0u && end.busyCycles != ~0u && start.totalCycles != ~0u && end.totalCycles != ~0u &&
        end.rxCycles >= start.rxCycles && end.busyCycles >= start.busyCycles && end.totalCycles >= start.totalCycles)
    {
        ++driver->scanRadioSamples;
        driver->scanListenUs += end.tsf - start.tsf;
        driver->scanRxCycles += end.rxCycles - start.rxCycles;
        driver->scanBusyCycles += end.busyCycles - start.busyCycles;
        driver->scanTotalCycles += end.totalCycles - start.totalCycles;
    }
    unsigned beacons = io->read(io->context, AR9565_DMA_BEACONS);
    unsigned fcsFailures = io->read(io->context, AR9565_DMA_FCS_FAILURES);
    driver->scanDmaCompleted += driver->dma.rxCompleted;
    driver->scanDmaDropped += driver->dma.rxDropped;
    if (beacons != ~0u)
        driver->scanPcuBeacons += beacons;
    if (fcsFailures != ~0u)
        driver->scanPcuFcsFailures += fcsFailures;
}

static int ar9565_driver_idle(BootAr9565Driver *driver)
{
    if (!driver->claimed)
        return 1;
    int measureReceive = driver->scanning && (driver->dma.state == BootAr9565DmaRunning || driver->dma.rxCompleted != 0);
    if (!driver->platform.ioFault)
        boot_ar9565_mac_replies(&driver->platform.io, 0);
    boot_ar9565_dma_request_stop(&driver->dma);
    if (!boot_ar9565_platform_quiesce(&driver->platform))
        return 0;
    if (measureReceive)
        ar9565_driver_record_receive(driver);
    boot_wpa2_clear(&driver->dma, sizeof(driver->dma));
    return 1;
}

static int boot_ar9565_driver_off(void)
{
    BootAr9565Driver *driver = &bootAr9565Driver;
    bootAr9565StartupChecked = 1;
    driver->armed = 0;
    boot_wpa2_clear(&driver->link, sizeof(driver->link));
    if (driver->claimed && (!ar9565_driver_idle(driver) || !boot_ar9565_platform_release(&driver->platform)))
    {
        driver->status = Ar9565DriverDma;
        return 0;
    }
    boot_wpa2_clear(driver, sizeof(*driver));
    return 1;
}

static unsigned boot_ar9565_driver_pci_address(void)
{
    unsigned next = 0;
    BootPciDevice device;
    while ((next = boot_pci_list(next, &device)) != 0)
    {
        if (device.ids == AR9565_PCI_IDS && (device.classRevision >> 16) == AR9565_PCI_NETWORK_CLASS)
            return device.address;
    }
    return ~0u;
}

static int boot_ar9565_driver_allow_etsi(void)
{
    BootAr9565Driver *driver = &bootAr9565Driver;
    bootAr9565StartupChecked = 1;
    if (!boot_terminal_native_hardware())
        return 0;
    if (driver->armed)
        return !driver->platform.quarantined;
    unsigned bdf = boot_ar9565_driver_pci_address();
    if (bdf == ~0u)
        return 0;
    driver->dmaProof = driver->claimed ? Ar9565DmaProofRegisters :
        boot_ar9565_platform_identity_status(bdf, &bootAr9565AcpiTrace);
    if (driver->dmaProof != Ar9565DmaProofVerified)
    {
        driver->status = Ar9565DriverDmaUnverified;
        return 0;
    }
    driver->armed = 1;
    driver->status = Ar9565DriverArmed;
    return 1;
}

static void boot_ar9565_driver_initialize(void)
{
    if (!bootAr9565StartupChecked)
        boot_ar9565_driver_allow_etsi();
}

static int boot_ar9565_available(void)
{
    return bootAr9565Driver.armed && !bootAr9565Driver.platform.quarantined;
}

static void ar9565_driver_wait(void *context)
{
    BootAr9565Driver *driver = context;
    BootAr9565Io *io = &driver->platform.io;
    boot_wifi_service_wait();
    io->delayMicroseconds(io->context, 1000);
}

static int ar9565_driver_tune(void *context, unsigned channel, int permitTransmit,
    unsigned char *powers, unsigned *rates)
{
    BootAr9565Driver *driver = context;
    BootAr9565Io *io = &driver->platform.io;
    *rates = 0;
    if (driver->scanning)
        driver->scanChannel = channel;
    driver->status = Ar9565DriverDma;
    if (!ar9565_driver_idle(driver))
        return 0;
    BootAr9565Silicon silicon;
    driver->status = Ar9565DriverRadio;
    if (boot_ar9565_reset_wake(io, &silicon) != BootAr9565PowerAwake)
        return 0;
    int noiseDbm;
    int radioReady = boot_ar9565_phy_start(io, driver->board, sizeof(driver->board), channel, Ar9565ScanChannels, &noiseDbm);
    if (driver->scanning && noiseDbm != 0)
    {
        if (driver->scanNoiseMinDbm == 0 || noiseDbm < driver->scanNoiseMinDbm)
            driver->scanNoiseMinDbm = noiseDbm;
        if (driver->scanNoiseMaxDbm == 0 || noiseDbm > driver->scanNoiseMaxDbm)
            driver->scanNoiseMaxDbm = noiseDbm;
        driver->scanNoiseLoaded += radioReady;
    }
    if (!radioReady)
        return 0;
    driver->rfKillProbed = 1;
    driver->rfKillStatus = boot_ar9565_rfkill_probe(io, driver->board, sizeof(driver->board), 1, &driver->rfKillSample);
    if (driver->rfKillStatus == BootAr9565RfKillBlocked || driver->rfKillStatus == BootAr9565RfKillUnavailable)
    {
        io->write(io->context, AR9565_PHY_ACTIVE, 0);
        driver->status = Ar9565DriverRfKill;
        return 0;
    }
    driver->status = Ar9565DriverMac;
    if (!boot_ar9565_mac_prepare(io, driver->board + 2))
        return 0;

    unsigned limit = 0;
    if (permitTransmit)
    {
        driver->status = Ar9565DriverPower;
        int antenna = (signed char)driver->board[Ar9565BoardAntennaGain];
        if (antenna >= Ar9565EtsiEirp / 2)
            return 0;
        limit = (unsigned)(Ar9565EtsiEirp - (antenna > 0 ? 2 * antenna : 0));
        if (!boot_ar9565_program_tx_power(io, driver->board, sizeof(driver->board), channel,
                Ar9565EtsiCtl, limit, powers, rates))
            return 0;
        driver->status = Ar9565DriverTxCalibration;
        if (!boot_ar9565_phy_calibrate_tx(io))
            return 0;
        driver->status = Ar9565DriverPower;
        if (!boot_ar9565_tx_rf_enabled(io, driver->board, sizeof(driver->board)))
            return 0;
    }
    driver->status = Ar9565DriverDma;
    if (!boot_ar9565_platform_prepare_dma(&driver->platform) ||
        !boot_ar9565_dma_prepare(&driver->dma, io, &driver->platform.sync, driver->platform.regions, 0, permitTransmit, limit) ||
        !boot_ar9565_platform_enable_dma(&driver->platform, &driver->dma) ||
        !boot_ar9565_dma_start(&driver->dma))
    {
        ar9565_driver_idle(driver);
        return 0;
    }
    if (driver->scanning)
    {
        driver->scanStart = ar9565_driver_scan_sample(io);
        unsigned command = io->read(io->context, AR9565_DMA_CR);
        if (command != ~0u && (command & AR9565_DMA_RX_ENABLED))
            ++driver->scanRxEnabled;
        ++driver->scanChannelsReady;
    }
    else
        driver->status = Ar9565DriverJoinFailed;
    return 1;
}

static int ar9565_driver_set_bss(void *context, const unsigned char *bssid, unsigned aid)
{
    BootAr9565Driver *driver = context;
    BootAr9565Io *io = &driver->platform.io;
    if (bssid == 0)
    {
        boot_ar9565_mac_replies(io, 0);
        return boot_ar9565_mac_set_bss(io, 0, 0);
    }
    return driver->dma.txPermitted && boot_ar9565_tx_rf_enabled(io, driver->board, sizeof(driver->board)) &&
        boot_ar9565_mac_set_bss(io, bssid, aid) && boot_ar9565_mac_replies(io, 1);
}

static int ar9565_driver_rf_enabled(BootAr9565Driver *driver)
{
    if (boot_ar9565_tx_rf_enabled(&driver->platform.io, driver->board, sizeof(driver->board)))
        return 1;
    ar9565_driver_idle(driver);
    boot_wpa2_clear(&driver->link, sizeof(driver->link));
    driver->status = Ar9565DriverPower;
    return 0;
}

static int ar9565_driver_station_transmit(void *context, const unsigned char *frame, unsigned length, unsigned rate)
{
    BootAr9565StationRadio *radio = context;
    return ar9565_driver_rf_enabled(radio->context) && ar9565_station_transmit(context, frame, length, rate);
}

static int ar9565_driver_station_receive(void *context, unsigned char *frame, unsigned capacity)
{
    BootAr9565StationRadio *radio = context;
    BootAr9565Driver *driver = radio->context;
    if (radio->dma->txPermitted && !ar9565_driver_rf_enabled(radio->context))
        return -1;
    int length = ar9565_station_receive(context, frame, capacity);
    if (driver->scanning && length > 0)
        ++driver->scanFrames;
    return length;
}

void boot_ar9565_tick(void)
{
    BootAr9565Driver *driver = &bootAr9565Driver;
    if (!driver->link.ready)
        return;
    unsigned tick = bootAr9565TimerTicks;
    if (tick != driver->lastRfTick)
    {
        driver->lastRfTick = tick;
        ar9565_driver_rf_enabled(driver);
    }
}

static int ar9565_driver_prepare(BootAr9565Driver *driver, const BootPciDevice *device)
{
    if (!driver->armed)
        return 0;
    if (driver->claimed)
        return driver->platform.bdf == device->address && !driver->platform.quarantined;
    driver->status = Ar9565DriverResources;
    driver->dmaProof = boot_ar9565_platform_identity_status(device->address, &bootAr9565AcpiTrace);
    if (driver->dmaProof != Ar9565DmaProofVerified)
    {
        driver->status = Ar9565DriverDmaUnverified;
        return 0;
    }
    if (!boot_ar9565_platform_claim(&driver->platform, device, 1, &driver->claimTrace))
        return 0;

    driver->claimed = 1;
    BootAr9565Silicon silicon;
    driver->status = Ar9565DriverWake;
    int awake = boot_ar9565_reset_takeover(&driver->platform.io, &silicon) == BootAr9565PowerAwake;
    int idle = awake && ar9565_platform_mac_idle(&driver->platform);
    if (awake && !idle)
        driver->status = Ar9565DriverQueues;
    if (idle)
        driver->status = Ar9565DriverBoard;
    if (!idle || !boot_ar9565_load_board(&driver->platform.io, driver->board))
    {
        if (boot_ar9565_platform_release(&driver->platform))
            driver->claimed = 0;
        return 0;
    }
    driver->radio = (BootAr9565StationRadio)
    {
        .dma = &driver->dma,
        .context = driver,
        .tune = ar9565_driver_tune,
        .setBss = ar9565_driver_set_bss,
        .random = ar9565_driver_random,
        .waitMillisecond = ar9565_driver_wait,
    };
    if (!boot_ar9565_station_io(&driver->radio, &driver->station))
        return 0;
    driver->station.transmit = ar9565_driver_station_transmit;
    driver->station.receive = ar9565_driver_station_receive;
    return 1;
}

static int boot_ar9565_scan(const BootPciDevice *device, BootWifiNetwork *networks, unsigned capacity)
{
    BootAr9565Driver *driver = &bootAr9565Driver;
    if (!driver->link.ready)
    {
        driver->scanChannel = 0;
        driver->scanChannelsReady = 0;
        driver->scanFrames = 0;
        driver->scanDmaCompleted = 0;
        driver->scanDmaDropped = 0;
        driver->scanPcuBeacons = 0;
        driver->scanPcuFcsFailures = 0;
        driver->scanRadioSamples = 0;
        driver->scanRxEnabled = 0;
        driver->scanListenUs = 0;
        driver->scanRxCycles = 0;
        driver->scanBusyCycles = 0;
        driver->scanTotalCycles = 0;
        driver->scanNoiseMinDbm = 0;
        driver->scanNoiseMaxDbm = 0;
        driver->scanNoiseLoaded = 0;
        driver->rfKillProbed = 0;
    }
    if (!ar9565_driver_prepare(driver, device) || !networks || capacity == 0)
        return -1;
    if (capacity > Ar9565AccessPointSlots)
        capacity = Ar9565AccessPointSlots;
    if (!driver->link.ready)
    {
        driver->accessPointCount = 0;
        driver->scanning = 1;
        int count = boot_wifi_station_scan(&driver->station, Ar9565ScanChannels, driver->accessPoints, capacity);
        int idle = ar9565_driver_idle(driver);
        driver->scanning = 0;
        if (!idle || count < 0)
        {
            if (driver->platform.quarantined)
                driver->status = Ar9565DriverDma;
            return -1;
        }
        driver->accessPointCount = (unsigned)count;
        driver->status = Ar9565DriverScanReady;
    }
    unsigned count = driver->accessPointCount < capacity ? driver->accessPointCount : capacity;
    for (unsigned index = 0; index < count; ++index)
        networks[index] = (BootWifiNetwork){driver->accessPoints[index].ssid, index, driver->accessPoints[index].security};
    return (int)count;
}

static int boot_ar9565_join(const BootPciDevice *device, unsigned token, const unsigned char *pmk)
{
    BootAr9565Driver *driver = &bootAr9565Driver;
    driver->joinAttempted = 1;
    driver->joinTrace = (BootWifiJoinTrace){.phase = BootWifiJoinTarget, .responseStatus = ~0u};
    if (!ar9565_driver_prepare(driver, device) || token >= driver->accessPointCount)
        return 0;
    if (boot_wifi_station_connect(&driver->station, &driver->link, driver->board + 2,
            &driver->accessPoints[token], pmk, &driver->joinTrace))
    {
        driver->status = Ar9565DriverConnected;
        return 1;
    }
    ar9565_driver_idle(driver);
    return 0;
}

static int ar9565_driver_data_ready(const BootAr9565Driver *driver)
{
    return driver->link.ready && driver->dma.state == BootAr9565DmaRunning && driver->dma.txPermitted;
}

static void ar9565_driver_check_data_dma(BootAr9565Driver *driver, BootAr9565DriverStatus failure)
{
    if (!driver->link.ready || ar9565_driver_data_ready(driver))
        return;
    driver->link.ready = 0;
    boot_ar9565_dma_request_stop(&driver->dma);
    boot_wpa2_clear(&driver->link, sizeof(driver->link));
    driver->status = failure;
}

static int boot_ar9565_net_open(const BootPciDevice *device)
{
    return bootAr9565Driver.armed && ar9565_driver_data_ready(&bootAr9565Driver) &&
        bootAr9565Driver.platform.bdf == device->address;
}

static const unsigned char *boot_ar9565_net_mac(void)
{
    return ar9565_driver_data_ready(&bootAr9565Driver) ? bootAr9565Driver.link.mac : 0;
}

static int boot_ar9565_net_send(const unsigned char *frame, unsigned length)
{
    BootAr9565Driver *driver = &bootAr9565Driver;
    if (ar9565_driver_data_ready(driver))
    {
        driver->radio.lastTx = BootAr9565StationTxFrameRejected;
        driver->radio.lastTxLength = 0;
        driver->radio.lastTxRate = 0;
        driver->dma.txStatusValid = 0;
    }
    int sent = boot_wifi_station_send(&driver->station, &driver->link, frame, length);
    ar9565_driver_check_data_dma(driver, Ar9565DriverDataTxStopped);
    return sent;
}

static unsigned boot_ar9565_net_receive(unsigned char *frame, unsigned capacity)
{
    BootAr9565Driver *driver = &bootAr9565Driver;
    if (!driver->link.ready || !ar9565_driver_rf_enabled(driver))
        return 0;
    unsigned received = boot_wifi_station_receive(&driver->station, &driver->link, frame, capacity);
    ar9565_driver_check_data_dma(driver, Ar9565DriverDataRxStopped);
    return received;
}
