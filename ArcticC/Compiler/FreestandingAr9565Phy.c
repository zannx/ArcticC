/*
 * AR9565 PLL, channel, and calibration sequencing adapted from Linux v6.18
 * ath9k hw.c, ar9003_phy.c, ar9003_calib.c, reg.h, and ar9003_phy.h.
 * https://github.com/torvalds/linux/tree/v6.18/drivers/net/wireless/ath/ath9k
 *
 * Copyright (c) 2008-2011 Atheros Communications Inc.
 *
 * Permission to use, copy, modify, and/or distribute this software for any
 * purpose with or without fee is hereby granted, provided that the above
 * copyright notice and this permission notice appear in all copies.
 *
 * THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
 * WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
 * MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
 * ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
 * WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
 * ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
 * OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.
 */

#include "FreestandingAr9565Io.h"

enum
{
    AR9565_PHY_MAC_COMMAND = 0x0008,
    AR9565_PHY_TX_TIMEOUT = 0x0064,
    AR9565_PHY_CARRIER_TIMEOUT = 0x006c,
    AR9565_PHY_Q_ENABLE = 0x0840,
    AR9565_PHY_CLOCK = 0x7014,
    AR9565_PHY_SLEEP_CLOCK = 0x7048,
    AR9565_PHY_DIAG = 0x8048,
    AR9565_PHY_MAC_WIDTH = 0x8318,
    AR9565_PHY_SELFGEN_MASK = 0x832c,
    AR9565_PHY_TIMING3 = 0x9808,
    AR9565_PHY_TIMING4 = 0x980c,
    AR9565_PHY_TIMING11 = 0x9818,
    AR9565_PHY_SPUR_CONTROL = 0x981c,
    AR9565_PHY_CORR_EXT = 0x982c,
    AR9565_PHY_SPUR_PILOT = 0x9c0c,
    AR9565_PHY_SPUR_CHANNEL = 0x9c10,
    AR9565_PHY_SGI_DELTA = 0x9c14,
    AR9565_PHY_CHANNEL_MODE = 0xa204,
    AR9565_PHY_RF_MODE = 0xa208,
    AR9565_PHY_ACTIVE = 0xa20c,
    AR9565_PHY_SPUR_MASK_A = 0xa220,
    AR9565_PHY_SPUR_MASK_B = 0xa224,
    AR9565_PHY_RF_REQUEST = 0xa23c,
    AR9565_PHY_RX_DELAY = 0xa254,
    AR9565_PHY_RX_CHAIN = 0xa2a0,
    AR9565_PHY_CAL_CHAIN = 0xa2c0,
    AR9565_PHY_AGC = 0xa2c4,
    AR9565_PHY_CL_CAL = 0xa2d8,
    AR9565_PHY_TXIQ = 0xa644,
    AR9565_PHY_ANALOG_RX_GAIN = 0x16008,
    AR9565_PHY_ANALOG_AGC = 0x1600c,
    AR9565_PHY_ANALOG_RXTX = 0x16104,
    AR9565_PHY_DPLL1 = 0x16180,
    AR9565_PHY_DPLL2 = 0x16184,
    AR9565_PHY_DPLL3 = 0x16188,
    AR9565_PHY_REGULATOR_MODE = 0x2002c,

    AR9565_PHY_RX_ENABLED = 0x0c,
    AR9565_PHY_QUEUE_MASK = 0x3ff,
    AR9565_PHY_ACK_CTS_BLOCK = 0x06,
    AR9565_PHY_RX_BLOCK = 0x02000020,
    AR9565_PHY_DPLL_POWER_DOWN = 1u << 16,
    AR9565_PHY_TXIQ_ENABLE = 1u << 31,
    AR9565_PHY_AGC_BUSY = 0x03,
    AR9565_PHY_AGC_START = 1,
    AR9565_PHY_AGC_OFFSET = 0x0800,
    AR9565_PHY_AGC_TX_FILTER = 0x00010000,
    AR9565_PHY_AGC_CL_SUCCESS = 0x00080000,
    AR9565_PHY_CL_ENABLE = 2,
    AR9565_PHY_RX_DELAY_MASK = 0x3fff,
    AR9565_PHY_ANALOG_CAL_DAC = 0x01f80000,
    AR9565_PHY_ANALOG_AGC_OUT = 4,
    AR9565_PHY_BOARD_SPURS = 75,
    AR9565_PHY_BOARD_SPUR_COUNT = 5,
    AR9565_PHY_POLL_US = 10,
    AR9565_PHY_TIMEOUT_US = 100000,
};

static int boot_ar9565_phy_mask(const BootAr9565Io *io, unsigned reg, unsigned mask, unsigned value)
{
    unsigned old = io->read(io->context, reg);
    if (old == ~0u)
        return 0;
    io->write(io->context, reg, (old & ~mask) | (value & mask));
    return 1;
}

static int boot_ar9565_phy_wait(const BootAr9565Io *io, unsigned reg, unsigned mask, unsigned expect)
{
    for (unsigned elapsed = 0; elapsed <= AR9565_PHY_TIMEOUT_US; elapsed += AR9565_PHY_POLL_US)
    {
        unsigned value = io->read(io->context, reg);
        if (value == ~0u)
            return 0;
        if ((value & mask) == expect)
            return 1;
        if (elapsed != AR9565_PHY_TIMEOUT_US)
            io->delayMicroseconds(io->context, AR9565_PHY_POLL_US);
    }
    return 0;
}

static int boot_ar9565_phy_io_valid(const BootAr9565Io *io)
{
    return io != 0 && io->read != 0 && io->write != 0 && io->delayMicroseconds != 0;
}

static int boot_ar9565_phy_idle(const BootAr9565Io *io)
{
    unsigned command = io->read(io->context, AR9565_PHY_MAC_COMMAND);
    unsigned queues = io->read(io->context, AR9565_PHY_Q_ENABLE);
    return (command & AR9565_PHY_RX_ENABLED) == 0 && (queues & AR9565_PHY_QUEUE_MASK) == 0;
}

static int boot_ar9565_phy_block(const BootAr9565Io *io)
{
    unsigned mask = AR9565_PHY_RX_BLOCK | AR9565_PHY_ACK_CTS_BLOCK;
    return boot_ar9565_phy_mask(io, AR9565_PHY_DIAG, mask, mask);
}

static int boot_ar9565_phy_pll(const BootAr9565Io *io)
{
    if (!boot_ar9565_phy_mask(io, AR9565_PHY_DPLL2, AR9565_PHY_DPLL_POWER_DOWN, AR9565_PHY_DPLL_POWER_DOWN) ||
        !boot_ar9565_phy_mask(io, AR9565_PHY_DPLL2, 0x3ff80000u, (4u << 26) | (0x40u << 19)))
        return 0;
    io->write(io->context, AR9565_PHY_DPLL1, (5u << 27) | (0x58u << 18));
    if (!boot_ar9565_phy_mask(io, AR9565_PHY_DPLL2, 0x4004e000u, 0x40042000u) ||
        !boot_ar9565_phy_mask(io, AR9565_PHY_DPLL3, 0x3f800000u, 6u << 23) ||
        !boot_ar9565_phy_mask(io, AR9565_PHY_DPLL2, AR9565_PHY_DPLL_POWER_DOWN, 0))
        return 0;
    io->delayMicroseconds(io->context, 1000);
    io->write(io->context, AR9565_PHY_CLOCK, 0x4142cu);
    io->delayMicroseconds(io->context, 100);
    io->write(io->context, AR9565_PHY_SLEEP_CLOCK, 2);
    return 1;
}

static void boot_ar9565_phy_delta_fields(unsigned coefficient, unsigned *mantissa, unsigned *exponent)
{
    /* For the 2.4 GHz coefficients the shift is well within one word. */
    unsigned leadingBit = 0;
    for (unsigned bits = coefficient; bits > 1; bits >>= 1)
        ++leadingBit;
    unsigned shift = leadingBit - 14;
    *mantissa = (coefficient + (1u << (shift - 1))) >> shift;
    *exponent = 22 - leadingBit;
}

static int boot_ar9565_phy_timings(const BootAr9565Io *io, unsigned channel)
{
    unsigned coefficient = 0x64000000u / (2407 + 5 * channel);
    unsigned mantissa;
    unsigned exponent;
    boot_ar9565_phy_delta_fields(coefficient, &mantissa, &exponent);
    if (!boot_ar9565_phy_mask(io, AR9565_PHY_TIMING3, 0xffffe000u, mantissa << 17 | exponent << 13))
        return 0;
    boot_ar9565_phy_delta_fields(9 * coefficient / 10, &mantissa, &exponent);
    return boot_ar9565_phy_mask(io, AR9565_PHY_SGI_DELTA, 0x0007ffffu, mantissa << 4 | exponent);
}

static unsigned boot_ar9565_phy_spur_index(int offset)
{
    int index = offset * 16 / 5;
    if (index < 0)
        --index;
    return (unsigned)index & 127;
}

static int boot_ar9565_phy_spur(const BootAr9565Io *io, const unsigned char *boardImage, unsigned channel)
{
    /* AR9565 uses EEPROM OFDM spurs only, with up to two filters.
       The channel-6 workaround leaves the self-correlation filter off. */
    int center = (int)(2407 + 5 * channel);
    const unsigned char *bins = boardImage + AR9565_PHY_BOARD_SPURS;
    unsigned main = 0;
    unsigned extra = 0;
    unsigned timing = 0;
    unsigned enable = 0;
    for (unsigned index = 0; index < AR9565_PHY_BOARD_SPUR_COUNT && bins[index] != 0; ++index)
    {
        int offset = 2300 + bins[index] - center;
        if (offset <= -10 || offset >= 10)
            continue;
        main = boot_ar9565_phy_spur_index(offset);
        unsigned frequency = (unsigned)(offset * 512 / 11) & 0x3ffu;
        unsigned phase = (unsigned)(offset * 262144 / 5) & 0xfffffu;
        timing = 0x40000000u | frequency << 20 | phase;
        if (channel != 6)
            timing |= 0x80000000u;
        enable = 1;
        if (index + 1 < AR9565_PHY_BOARD_SPUR_COUNT && bins[index + 1] != 0)
        {
            int next = 2300 + bins[index + 1] - center;
            if (next > -10 && next < 10)
                extra = 0xe000u | boot_ar9565_phy_spur_index(next) << 17;
        }
        break;
    }

    unsigned mask = enable ? extra | main << 5 | 12 : 0;
    if (!boot_ar9565_phy_mask(io, AR9565_PHY_TIMING11, ~0u, timing) ||
        !boot_ar9565_phy_mask(io, AR9565_PHY_CORR_EXT, 0x10000000u, 0) ||
        !boot_ar9565_phy_mask(io, AR9565_PHY_SPUR_PILOT, 0x00ffffffu, mask) ||
        !boot_ar9565_phy_mask(io, AR9565_PHY_SPUR_CHANNEL, 0x00ffffffu, mask) ||
        !boot_ar9565_phy_mask(io, AR9565_PHY_SPUR_MASK_A, 0x0001ffffu, enable ? main << 10 | 0xa0u : 0) ||
        !boot_ar9565_phy_mask(io, AR9565_PHY_SPUR_MASK_B, 0x0001ffffu, extra ? (extra >> 17) << 10 | 0xa0u : 0) ||
        !boot_ar9565_phy_mask(io, AR9565_PHY_SPUR_CONTROL, 0x07fe0100u, enable ? 0x07fe0100u : 0) ||
        (enable && !boot_ar9565_phy_mask(io, AR9565_PHY_SPUR_CONTROL, 0xffu, 34)))
        return 0;
    return boot_ar9565_phy_mask(io, AR9565_PHY_TIMING4, 0xf0000000u, enable ? 0xf0000000u : 0);
}

static int boot_ar9565_phy_single_chain(const BootAr9565Io *io)
{
    /* Retain modal INI and DAC FIFO bits, select 20 MHz, and suppress greenfield detection. */
    if (!boot_ar9565_phy_mask(io, AR9565_PHY_CHANNEL_MODE, 0x06ffu, 0x02c0u))
        return 0;
    io->write(io->context, AR9565_PHY_MAC_WIDTH, 0);
    io->write(io->context, AR9565_PHY_TX_TIMEOUT, 25u << 16);
    io->write(io->context, AR9565_PHY_CARRIER_TIMEOUT, 15u << 16);
    io->write(io->context, AR9565_PHY_RX_CHAIN, 1);
    io->write(io->context, AR9565_PHY_CAL_CHAIN, 1);
    io->write(io->context, AR9565_PHY_SELFGEN_MASK, 1);
    io->write(io->context, AR9565_PHY_RF_MODE, 4);
    io->write(io->context, AR9565_PHY_REGULATOR_MODE, 3);
    return 1;
}

static int boot_ar9565_phy_tune(const BootAr9565Io *io, unsigned channel, unsigned permittedChannels)
{
    io->write(io->context, AR9565_PHY_RF_REQUEST, 1);
    int tuned = boot_ar9565_phy_wait(io, AR9565_RF_BUS_GRANT, AR9565_RF_BUS_GRANTED, AR9565_RF_BUS_GRANTED) &&
        boot_ar9565_program_channel(io, channel, permittedChannels);
    unsigned rxDelay = tuned ? io->read(io->context, AR9565_PHY_RX_DELAY) : ~0u;
    if (rxDelay != ~0u)
    {
        unsigned settle = (rxDelay & AR9565_PHY_RX_DELAY_MASK) / 10 + 100;
        /* Activating the baseband starts the synthesizer. Keep the RF bus
           through both baseband settling and the delay before handoff. */
        io->write(io->context, AR9565_PHY_ACTIVE, 1);
        io->delayMicroseconds(io->context, settle);
        io->delayMicroseconds(io->context, settle);
    }
    io->write(io->context, AR9565_PHY_RF_REQUEST, 0);
    return rxDelay != ~0u;
}

static int boot_ar9565_phy_peak_detector(const BootAr9565Io *io)
{
    unsigned gain = io->read(io->context, AR9565_PHY_ANALOG_RX_GAIN);
    unsigned rxtx = io->read(io->context, AR9565_PHY_ANALOG_RXTX);
    unsigned agc = io->read(io->context, AR9565_PHY_ANALOG_AGC);
    if (gain == ~0u || rxtx == ~0u || agc == ~0u)
        return 0;

    unsigned gainOverride = (gain & ~0x70000002u) | 0x80000000u;
    unsigned rxOverride = (rxtx & ~0x0800u) | 0x1000u;
    unsigned agcOverride = ((agc & ~(0x1e000000u | AR9565_PHY_ANALOG_CAL_DAC)) | 0xe0000000u);
    io->write(io->context, AR9565_PHY_ANALOG_RX_GAIN, gainOverride);
    io->write(io->context, AR9565_PHY_ANALOG_RXTX, rxOverride);
    unsigned dac = 0;
    for (unsigned bit = 32; bit != 0; bit >>= 1)
    {
        io->write(io->context, AR9565_PHY_ANALOG_AGC, agcOverride | (dac | bit) << 19);
        io->delayMicroseconds(io->context, 100);
        unsigned measured = io->read(io->context, AR9565_PHY_ANALOG_AGC);
        if (measured == ~0u)
        {
            io->write(io->context, AR9565_PHY_ANALOG_RX_GAIN, gain);
            io->write(io->context, AR9565_PHY_ANALOG_RXTX, rxtx);
            io->write(io->context, AR9565_PHY_ANALOG_AGC, agc);
            return 0;
        }
        if (!(measured & AR9565_PHY_ANALOG_AGC_OUT))
            dac |= bit;
    }

    io->write(io->context, AR9565_PHY_ANALOG_RX_GAIN, gainOverride & 0x7fffffffu);
    io->write(io->context, AR9565_PHY_ANALOG_RXTX, rxOverride & ~0x1000u);
    io->write(io->context, AR9565_PHY_ANALOG_AGC, (agcOverride & ~0x20000000u) | dac << 19);
    return 1;
}

static int boot_ar9565_phy_run_agc(const BootAr9565Io *io, unsigned control)
{
    io->write(io->context, AR9565_PHY_AGC, control | AR9565_PHY_AGC_START);
    return boot_ar9565_phy_wait(io, AR9565_PHY_AGC, AR9565_PHY_AGC_START, 0);
}

/* Awake, owned AR9565 with stopped MAC/DMA and the board's verified EEPROM.
   This stage never enables traffic. An active baseband is left with MAC RX,
   automatic ACK, and automatic CTS blocked. Polling is bounded on every
   hardware handshake. Channel policy and physical RF switch are the caller's
   responsibility. */
static int boot_ar9565_phy_start(const BootAr9565Io *io, const unsigned char *boardImage,
    unsigned boardLength, unsigned channel, unsigned permittedChannels, int *noiseDbm)
{
    if (noiseDbm)
        *noiseDbm = 0;
    if (!boot_ar9565_phy_io_valid(io) ||
        channel == 0 || channel > AR9565_CHANNEL_MAX || !(permittedChannels & (1u << (channel - 1))) ||
        !boot_ar9565_supports_cal_board(boardImage, boardLength) ||
        (boardImage[AR9565_CAL_GAIN] & 15u) > 1 || (boardImage[AR9565_CAL_GAIN] >> 4) > 3 ||
        boot_ar9565_cal_revision(io) < 0 || !boot_ar9565_phy_idle(io) || !boot_ar9565_phy_block(io))
        return 0;

    io->write(io->context, AR9565_PHY_ACTIVE, 0);
    if (boot_ar9565_phy_pll(io) &&
        boot_ar9565_apply_2g20_ini(io, boardImage, boardLength) &&
        boot_ar9565_phy_block(io) && boot_ar9565_phy_single_chain(io) &&
        boot_ar9565_phy_timings(io, channel) && boot_ar9565_phy_spur(io, boardImage, channel) &&
        boot_ar9565_apply_board_calibration(io, boardImage, boardLength) &&
        boot_ar9565_phy_mask(io, AR9565_PHY_CL_CAL, AR9565_PHY_CL_ENABLE, 0) &&
        boot_ar9565_phy_mask(io, AR9565_PHY_TXIQ, AR9565_PHY_TXIQ_ENABLE, 0) &&
        boot_ar9565_phy_tune(io, channel, permittedChannels))
    {
        unsigned agc = io->read(io->context, AR9565_PHY_AGC);
        int measuredDbm;
        if (!(agc & AR9565_PHY_AGC_BUSY) &&
            boot_ar9565_phy_run_agc(io, (agc & ~(unsigned)AR9565_PHY_AGC_TX_FILTER) | AR9565_PHY_AGC_OFFSET) &&
            boot_ar9565_phy_peak_detector(io) &&
            boot_ar9565_measure_noise_floor(io, &measuredDbm) == BootAr9565NoiseFloorReady)
        {
            if (noiseDbm)
                *noiseDbm = measuredDbm;
            if (boot_ar9565_load_noise_floor(io, measuredDbm) == BootAr9565NoiseFloorReady)
                return 1;
        }
    }
    io->write(io->context, AR9565_PHY_ACTIVE, 0);
    boot_ar9565_phy_block(io);
    return 0;
}

/* AR9565's selected INI has TXIQ disabled but requires carrier leak and TX
   filter calibration. Run only on an authorized channel after applying the
   calibrated power limits, with RF-kill checked and RX/TX still blocked.
   Failure leaves the radio unavailable for TX and deactivates the baseband. */
static int boot_ar9565_phy_calibrate_tx(const BootAr9565Io *io)
{
    if (!boot_ar9565_phy_io_valid(io) || !boot_ar9565_phy_idle(io) ||
        io->read(io->context, AR9565_PHY_ACTIVE) != 1)
        return 0;
    unsigned mask = AR9565_PHY_RX_BLOCK | AR9565_PHY_ACK_CTS_BLOCK;
    unsigned diag = io->read(io->context, AR9565_PHY_DIAG);
    unsigned rxDelay = io->read(io->context, AR9565_PHY_RX_DELAY);
    unsigned carrier = io->read(io->context, AR9565_PHY_CL_CAL);
    unsigned txiq = io->read(io->context, AR9565_PHY_TXIQ);
    unsigned agc = io->read(io->context, AR9565_PHY_AGC);
    if (diag == ~0u || (diag & mask) != mask || rxDelay == ~0u || carrier == ~0u ||
        (txiq & AR9565_PHY_TXIQ_ENABLE) || (agc & AR9565_PHY_AGC_BUSY))
        return 0;

    io->write(io->context, AR9565_PHY_CL_CAL, carrier | AR9565_PHY_CL_ENABLE);
    io->write(io->context, AR9565_PHY_ACTIVE, 0);
    io->delayMicroseconds(io->context, 5);
    io->write(io->context, AR9565_PHY_RX_DELAY, AR9565_PHY_RX_DELAY_MASK);
    io->write(io->context, AR9565_PHY_ACTIVE, 1);
    int completed = boot_ar9565_phy_run_agc(io, (agc & ~(unsigned)AR9565_PHY_AGC_CL_SUCCESS) |
        AR9565_PHY_AGC_OFFSET | AR9565_PHY_AGC_TX_FILTER);
    io->write(io->context, AR9565_PHY_RX_DELAY, rxDelay);
    io->delayMicroseconds(io->context, 5);
    unsigned status = io->read(io->context, AR9565_PHY_AGC);
    if (completed && status != ~0u && (status & AR9565_PHY_AGC_CL_SUCCESS))
        return 1;
    io->write(io->context, AR9565_PHY_CL_CAL, carrier);
    io->write(io->context, AR9565_PHY_ACTIVE, 0);
    return 0;
}
