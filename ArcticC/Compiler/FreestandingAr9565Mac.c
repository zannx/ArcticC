/* Legacy infrastructure PCU and QCU0 setup. Register definitions and queue
   defaults follow ath9k v6.18 hw.c, mac.c, and reg.h. */
enum
{
    Ar9565MacConfig = 0x0014,
    Ar9565MacRxConfig = 0x0034,
    Ar9565MacInterruptEnable = 0x0024,
    Ar9565MacInterruptMask = 0x00a0,
    Ar9565MacQcuCbr = 0x08c0,
    Ar9565MacQcuReady = 0x0900,
    Ar9565MacQcuMisc = 0x09c0,
    Ar9565MacDcuMask = 0x1000,
    Ar9565MacDcuIfs = 0x1040,
    Ar9565MacDcuRetry = 0x1080,
    Ar9565MacDcuChannelTime = 0x10c0,
    Ar9565MacDcuMisc = 0x1100,
    Ar9565MacHostSyncEnable = 0x402c,
    Ar9565MacHostAsyncEnable = 0x403c,
    Ar9565MacStaLow = 0x8000,
    Ar9565MacStaHigh = 0x8004,
    Ar9565MacBssLow = 0x8008,
    Ar9565MacBssHigh = 0x800c,
    Ar9565MacRxFilter = 0x803c,
    Ar9565MacMulticastLow = 0x8040,
    Ar9565MacMulticastHigh = 0x8044,
    Ar9565MacDiag = 0x8048,
    Ar9565MacAntenna = 0x8058,
    Ar9565MacBssMaskLow = 0x80e0,
    Ar9565MacBssMaskHigh = 0x80e4,
    Ar9565MacPhyError = 0x810c,
    Ar9565MacNoReplies = 0x06,
    Ar9565MacSoftwareCrypto = 0x18,
    Ar9565MacBlockRx = 0x02000020,
};

static unsigned ar9565_mac_low(const unsigned char *address)
{
    return (unsigned)address[0] | (unsigned)address[1] << 8 |
        (unsigned)address[2] << 16 | (unsigned)address[3] << 24;
}

static unsigned ar9565_mac_high(const unsigned char *address)
{
    return (unsigned)address[4] | (unsigned)address[5] << 8;
}

static int boot_ar9565_mac_set_bss(const BootAr9565Io *io, const unsigned char *bssid, unsigned aid)
{
    if (!io || !io->write || !io->read || aid > 2007 ||
        (bssid == 0 ? aid != 0 : (bssid[0] & 1u) != 0) || io->read(io->context, Ar9565MacDiag) == ~0u)
        return 0;
    io->write(io->context, Ar9565MacBssLow, bssid != 0 ? ar9565_mac_low(bssid) : 0);
    io->write(io->context, Ar9565MacBssHigh, bssid != 0 ? ar9565_mac_high(bssid) | (aid << 16) : 0);
    return 1;
}

/* Preserve the receive block across setup. Software generates CCMP, sequence
   numbers, and retry policy. Leave interrupts and automatic replies disabled. */
static int boot_ar9565_mac_prepare(const BootAr9565Io *io, const unsigned char *address)
{
    if (!io || !io->read || !io->write || !address || (address[0] & 1u) != 0)
        return 0;
    unsigned diag = io->read(io->context, Ar9565MacDiag);
    unsigned cfg = io->read(io->context, Ar9565MacConfig);
    unsigned rx = io->read(io->context, Ar9565MacRxConfig);
    if (diag == ~0u || cfg == ~0u || rx == ~0u || (diag & Ar9565MacBlockRx) != Ar9565MacBlockRx)
        return 0;

    io->write(io->context, Ar9565MacDiag, diag | Ar9565MacNoReplies | Ar9565MacSoftwareCrypto);
    static const unsigned interruptRegisters[] =
    {
        Ar9565MacInterruptEnable, Ar9565MacInterruptMask, Ar9565MacHostAsyncEnable, Ar9565MacHostSyncEnable,
    };
    /* Polling mode requires both the MAC and host interrupt sources masked. */
    for (unsigned index = 0; index < sizeof(interruptRegisters) / sizeof(interruptRegisters[0]); ++index)
        io->write(io->context, interruptRegisters[index], 0);
    unsigned interruptState = 0;
    for (unsigned index = 0; index < sizeof(interruptRegisters) / sizeof(interruptRegisters[0]); ++index)
        interruptState |= io->read(io->context, interruptRegisters[index]);
    if (interruptState != 0)
        return 0;

    io->write(io->context, Ar9565MacConfig, cfg & ~0x20u);
    io->write(io->context, Ar9565MacStaLow, ar9565_mac_low(address));
    io->write(io->context, Ar9565MacStaHigh, ar9565_mac_high(address) | 0x20880000u);
    io->write(io->context, Ar9565MacBssMaskLow, ~0u);
    io->write(io->context, Ar9565MacBssMaskHigh, 0xffffu);
    if (!boot_ar9565_mac_set_bss(io, 0, 0))
        return 0;
    io->write(io->context, Ar9565MacAntenna, 1);
    io->write(io->context, Ar9565MacRxConfig, rx & ~0x10u);
    io->write(io->context, Ar9565MacPhyError, 0);
    io->write(io->context, Ar9565MacMulticastLow, ~0u);
    io->write(io->context, Ar9565MacMulticastHigh, ~0u);
    io->write(io->context, Ar9565MacRxFilter, 0x17u); /* Beacon, broadcast, multicast and unicast. */

    for (unsigned queue = 0; queue < 10; ++queue)
        io->write(io->context, Ar9565MacDcuMask + 4 * queue, queue == 0);
    io->write(io->context, Ar9565MacDcuIfs, (3u << 20) | (1023u << 10) | 15u);
    io->write(io->context, Ar9565MacDcuRetry, (32u << 14) | (32u << 8) | 10u);
    io->write(io->context, Ar9565MacQcuMisc, 0x800);
    io->write(io->context, Ar9565MacDcuMisc, 0x1102);
    io->write(io->context, Ar9565MacQcuCbr, 0);
    io->write(io->context, Ar9565MacQcuReady, 0);
    io->write(io->context, Ar9565MacDcuChannelTime, 0);
    return 1;
}

static int boot_ar9565_mac_replies(const BootAr9565Io *io, int enabled)
{
    unsigned diag = io->read(io->context, Ar9565MacDiag);
    if (diag == ~0u)
        return 0;
    io->write(io->context, Ar9565MacDiag, enabled ? diag & ~(unsigned)Ar9565MacNoReplies : diag | Ar9565MacNoReplies);
    return 1;
}
