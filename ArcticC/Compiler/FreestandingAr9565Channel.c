#include "FreestandingAr9565Io.h"

enum
{
    AR9565_RF_BUS_GRANT = 0xa240,
    AR9565_RF_BUS_GRANTED = 1u,
    AR9565_SYNTH_CONTROL = 0xa340,
    AR9565_SYNTH_SHIFT_CONTROL = 0x1608c,
    AR9565_SYNTH_LONG_SHIFT = 1u,
    AR9565_SYNTH_CHANNEL = 0x16098,
    AR9565_SYNTH_2GHZ = 1u << 29,
    AR9565_SYNTH_FRACTIONAL = 1u << 30,
    AR9565_CHANNEL_MAX = 13,
};

/*
 * Program the RF synthesizer for a 20 MHz 2.4 GHz channel. The caller must
 * initialize the board from its calibration data, stop RX/TX, and acquire
 * the RF bus. Keep the bus through per-channel PHY setup and settling.
 * The caller supplies the channels allowed by the board and local rules,
 * with bit 0 for channel 1. Channel 14 requires a separate CCK setup.
 *
 * Register sequence: ath9k ar9003_hw_set_channel, AR9565 case.
 * Clock and divider: FreeBSD ar9300_set_channel, Aphrodite case.
 */
static int boot_ar9565_program_channel(const BootAr9565Io *io, unsigned channel,
    unsigned permittedChannels)
{
    if (io == 0 || io->read == 0 || io->write == 0 || channel == 0 ||
        channel > AR9565_CHANNEL_MAX || !(permittedChannels & (1u << (channel - 1))))
        return 0;

    unsigned grant = io->read(io->context, AR9565_RF_BUS_GRANT);
    if (grant == ~0u || !(grant & AR9565_RF_BUS_GRANTED))
        return 0;

    unsigned shiftControl = io->read(io->context, AR9565_SYNTH_SHIFT_CONTROL);
    if (shiftControl == ~0u)
        return 0;

    unsigned centerMhz = 2407 + channel * 5;
    /* A 40 MHz reference contributes 30 MHz per integer divider step. */
    unsigned divider = (centerMhz << 17) / 30;
    unsigned setting = (divider << 2) | AR9565_SYNTH_FRACTIONAL;
    io->write(io->context, AR9565_SYNTH_CONTROL, AR9565_SYNTH_2GHZ);
    io->write(io->context, AR9565_SYNTH_SHIFT_CONTROL, shiftControl | AR9565_SYNTH_LONG_SHIFT);
    io->write(io->context, AR9565_SYNTH_CHANNEL, setting);
    io->write(io->context, AR9565_SYNTH_CHANNEL, setting | (1u << 31));
    return 1;
}
