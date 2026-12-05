/* Bind the legacy station to an initialized and calibrated AR9565 radio.
   The platform owns reset, the PCI mapping, and channel changes. */
typedef enum BootAr9565StationTx
{
    BootAr9565StationTxNone,
    BootAr9565StationTxFrameRejected,
    BootAr9565StationTxRateRejected,
    BootAr9565StationTxDmaRejected,
    BootAr9565StationTxConfirmed,
    BootAr9565StationTxHardwareRejected,
    BootAr9565StationTxBadCompletion,
    BootAr9565StationTxTimedOut,
} BootAr9565StationTx;

typedef struct BootAr9565StationRadio
{
    BootAr9565Dma *dma;
    void *context;
    /* A successful tune leaves DMA running with the requested TX permission.
       transmitPower contains calibrated half-dBm values for stationRates.
       Return the mask of rates authorized for transmission on this channel. */
    int (*tune)(void *context, unsigned channel, int permitTransmit,
        unsigned char *transmitPower, unsigned *authorizedRates);
    int (*setBss)(void *context, const unsigned char *bssid, unsigned associationId);
    int (*random)(void *context, unsigned char *output, unsigned length);
    void (*waitMillisecond)(void *context);
    unsigned char transmitPower[sizeof(stationRates)];
    unsigned authorizedRates;
    BootAr9565StationTx lastTx;
    unsigned lastTxLength;
    unsigned lastTxRate;
} BootAr9565StationRadio;

static int ar9565_station_channel(void *context, unsigned channel, int permitTransmit)
{
    BootAr9565StationRadio *radio = context;
    radio->authorizedRates = 0;
    if (!radio->tune(radio->context, channel, permitTransmit, radio->transmitPower, &radio->authorizedRates) ||
        radio->dma->state != BootAr9565DmaRunning || radio->dma->txPermitted != (permitTransmit != 0))
    {
        boot_ar9565_dma_request_stop(radio->dma);
        return 0;
    }
    if (!permitTransmit)
        radio->authorizedRates = 0;
    return 1;
}

static int ar9565_station_bss(void *context, const unsigned char *bssid, unsigned associationId)
{
    BootAr9565StationRadio *radio = context;
    return radio->setBss(radio->context, bssid, associationId);
}

static int ar9565_station_rate(const BootAr9565StationRadio *radio, unsigned rate, unsigned length, BootAr9565DmaRate *out)
{
    /* Atheros legacy codes and 20 MHz airtime from ath9k common-init.c and hw.c. */
    static const unsigned char code[] = {0x1b, 0x1a, 0x19, 0x18, 0x0b, 0x0f, 0x0a, 0x0e, 0x09, 0x0d, 0x08, 0x0c};
    _Static_assert(sizeof(code) == sizeof(stationRates), "Atheros codes must cover the station's rates");
    if (length < StationHeaderBytes || length > BootAr9565DmaFrameBytes)
        return 0;
    unsigned index = 0;
    while (index < sizeof(stationRates) && stationRates[index] != rate)
        ++index;
    if (index == sizeof(stationRates) || (radio->authorizedRates & (1u << index)) == 0)
        return 0;

    unsigned bits = (length + AR9565_RX_FCS_BYTES) * 8;
    unsigned duration;
    if (index < 4)
        duration = 10 + 192 + bits * 2 / rate;
    else
    {
        unsigned bitsPerSymbol = 2 * rate;
        duration = 16 + 20 + 4 * ((22 + bits + bitsPerSymbol - 1) / bitsPerSymbol);
    }
    *out = (BootAr9565DmaRate){.code = code[index], .power = radio->transmitPower[index], .duration = duration, .tries = 4};
    return 1;
}

static int ar9565_station_transmit(void *context, const unsigned char *frame, unsigned length, unsigned rate)
{
    BootAr9565StationRadio *radio = context;
    radio->lastTxLength = length;
    radio->lastTxRate = rate;
    radio->dma->txStatusValid = 0;
    BootAr9565DmaRate descriptor;
    if (!ar9565_station_rate(radio, rate, length, &descriptor))
    {
        radio->lastTx = BootAr9565StationTxRateRejected;
        return 0;
    }
    if (boot_ar9565_dma_transmit(radio->dma, frame, length, &descriptor) != BootAr9565DmaComplete)
    {
        radio->lastTx = BootAr9565StationTxDmaRejected;
        return 0;
    }
    radio->lastTx = BootAr9565StationTxTimedOut;
    for (unsigned elapsed = 0; elapsed < 100; ++elapsed)
    {
        int result = boot_ar9565_dma_poll_tx(radio->dma);
        if (result == BootAr9565DmaComplete || result == BootAr9565DmaDropped)
        {
            radio->lastTx = result == BootAr9565DmaComplete ?
                BootAr9565StationTxConfirmed : BootAr9565StationTxHardwareRejected;
            return result == BootAr9565DmaComplete;
        }
        if (result != BootAr9565DmaPending)
        {
            radio->lastTx = BootAr9565StationTxBadCompletion;
            break;
        }
        radio->waitMillisecond(radio->context);
    }
    boot_ar9565_dma_request_stop(radio->dma);
    return 0;
}

static int ar9565_station_receive(void *context, unsigned char *frame, unsigned capacity)
{
    BootAr9565StationRadio *radio = context;
    unsigned length;
    int result = boot_ar9565_dma_receive(radio->dma, frame, capacity, &length);
    return result == BootAr9565DmaComplete ? (int)length : result == BootAr9565DmaError ? -1 : 0;
}

static void ar9565_station_wait(void *context)
{
    BootAr9565StationRadio *radio = context;
    radio->waitMillisecond(radio->context);
}

static int ar9565_station_random(void *context, unsigned char *output, unsigned length)
{
    BootAr9565StationRadio *radio = context;
    return radio->random(radio->context, output, length);
}

static int boot_ar9565_station_io(BootAr9565StationRadio *radio, BootWifiStationIo *stationIo)
{
    if (!radio || !stationIo || !radio->dma || !radio->tune || !radio->setBss || !radio->waitMillisecond)
        return 0;
    *stationIo = (BootWifiStationIo)
    {
        .context = radio,
        .channel = ar9565_station_channel,
        .setBss = ar9565_station_bss,
        .transmit = ar9565_station_transmit,
        .receive = ar9565_station_receive,
        .waitMillisecond = ar9565_station_wait,
        .random = radio->random ? ar9565_station_random : 0,
    };
    return 1;
}
