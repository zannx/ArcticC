/*
 * AR9565 2.4 GHz legacy TX power from Linux v6.18 ath9k
 * ar9003_eeprom.c, ar9003_eeprom.h, ar9003_phy.h, eeprom.h, and reg.h.
 * https://github.com/torvalds/linux/tree/v6.18/drivers/net/wireless/ath/ath9k
 *
 * Copyright (c) 2010-2011 Atheros Communications Inc.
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
    /* Byte offsets in struct ar9300_eeprom. */
    AR9565_TX_RF_SILENT = 35,
    AR9565_TX_TEMP_SLOPE = 73,
    AR9565_TX_CAL_FREQ = 138,
    AR9565_TX_CAL_DATA = 141,
    AR9565_TX_CCK_FREQ = 195,
    AR9565_TX_OFDM_FREQ = 197,
    AR9565_TX_CCK_POWER = 206,
    AR9565_TX_OFDM_POWER = 214,
    AR9565_TX_CTL_INDEX = 310,
    AR9565_TX_CTL_FREQ = 322,
    AR9565_TX_CTL_POWER = 370,
    AR9565_TX_CTL_ROWS = 12,
    AR9565_TX_CTL_EDGES = 4,
    /* ath9k FREQ2FBIN encodes 2.4 GHz bins as MHz minus 2300. */
    AR9565_TX_FBIN_CHANNEL_1 = 2412 - 2300,
    AR9565_TX_FBIN_CHANNEL_14 = 2484 - 2300,
    AR9565_TX_GPIO_INPUT = 0x404c,
    AR9565_TX_GPIO_DRIVE = 0x4050,
    AR9565_TX_GPIO_COUNT = 14,
    AR9565_TX_SELF_POWER = 0x80e8,
    AR9565_TX_RATE_POWER = 0xa3c0,
    AR9565_TX_POWER_CONTROL = 0xa3f0,
    AR9565_TX_ERROR_MODE = 0xa40c,
    AR9565_TX_GAIN_DELTA = 0xa420,
    AR9565_TX_THERM_VALUE = 0xa43c,
    AR9565_TX_THERM_SLOPE = 0xa440,
    AR9565_TX_FORCE_GAIN = 0xa458,
    BootAr9565TxLegacyRates = 12,
};

typedef enum BootAr9565RfKillStatus
{
    BootAr9565RfKillUnavailable,
    BootAr9565RfKillNotWired,
    BootAr9565RfKillClear,
    BootAr9565RfKillBlocked,
} BootAr9565RfKillStatus;

typedef struct BootAr9565RfKillSample
{
    unsigned config;
    unsigned gpio;
    unsigned polarity;
    unsigned level;
} BootAr9565RfKillSample;

/* Linux ath9k requests the EEPROM-selected RF-kill GPIO as an input after
 * the gain tables configure the GPIO registers. Only release the drive for
 * that pin here, then honor the sampled switch polarity. The caller must own
 * the awake card and serialize configuration with reset and channel setup.
 */
static BootAr9565RfKillStatus boot_ar9565_rfkill_probe(const BootAr9565Io *io,
    const unsigned char *board, unsigned boardLength, int configureInput, BootAr9565RfKillSample *sample)
{
    if (sample)
        *sample = (BootAr9565RfKillSample){~0u, ~0u, ~0u, ~0u};
    if (!io || !io->read || !boot_ar9565_supports_cal_board(board, boardLength))
        return BootAr9565RfKillUnavailable;
    unsigned config = board[AR9565_TX_RF_SILENT];
    if (sample)
        sample->config = config;
    if (!(config & 1u))
        return BootAr9565RfKillNotWired;

    unsigned pin = config >> 2;
    unsigned polarity = (config >> 1) & 1u;
    if (sample)
    {
        sample->gpio = pin;
        sample->polarity = polarity;
    }
    if (pin >= AR9565_TX_GPIO_COUNT)
        return BootAr9565RfKillUnavailable;

    unsigned driveMask = 3u << (pin * 2);
    unsigned drive = io->read(io->context, AR9565_TX_GPIO_DRIVE);
    if (drive == ~0u)
        return BootAr9565RfKillUnavailable;
    if (drive & driveMask)
    {
        if (!configureInput || !io->write)
            return BootAr9565RfKillUnavailable;
        io->write(io->context, AR9565_TX_GPIO_DRIVE, drive & ~driveMask);
        drive = io->read(io->context, AR9565_TX_GPIO_DRIVE);
        if (drive & driveMask)
            return BootAr9565RfKillUnavailable;
    }

    unsigned state = io->read(io->context, AR9565_TX_GPIO_INPUT);
    if (state == ~0u)
        return BootAr9565RfKillUnavailable;
    unsigned level = (state >> pin) & 1u;
    if (sample)
        sample->level = level;
    return level == polarity ? BootAr9565RfKillBlocked : BootAr9565RfKillClear;
}

static int boot_ar9565_tx_rf_enabled(const BootAr9565Io *io, const unsigned char *board, unsigned boardLength)
{
    BootAr9565RfKillStatus status = boot_ar9565_rfkill_probe(io, board, boardLength, 0, 0);
    return status == BootAr9565RfKillNotWired || status == BootAr9565RfKillClear;
}

/* Find bracketing EEPROM fbin values. First and last valid values clamp
 * interpolation outside the calibration range, as ath9k does. */
static int boot_ar9565_tx_intervals(const unsigned char *bins, unsigned count, unsigned fbin,
    unsigned *low, unsigned *high)
{
    unsigned size = 0;
    while (size < count && bins[size] != 0 && bins[size] != 0xff)
    {
        if (bins[size] < AR9565_TX_FBIN_CHANNEL_1 || bins[size] > AR9565_TX_FBIN_CHANNEL_14 ||
            (size != 0 && bins[size] <= bins[size - 1]))
            return 0;
        ++size;
    }
    if (size == 0)
        return 0;
    for (unsigned index = size; index < count; ++index)
        if (bins[index] != 0 && bins[index] != 0xff)
            return 0;
    unsigned index = 0;
    while (index + 1 < size && bins[index] < fbin)
        ++index;
    *high = index;
    *low = index != 0 && fbin < bins[index] ? index - 1 : index;
    return 1;
}

static unsigned boot_ar9565_tx_ctl_limit(const unsigned char *board, unsigned fbin, unsigned ctl)
{
    unsigned row = 0;
    while (row < AR9565_TX_CTL_ROWS && board[AR9565_TX_CTL_INDEX + row] != ctl)
    {
        if (board[AR9565_TX_CTL_INDEX + row] == 0)
            return 0;
        ++row;
    }
    if (row == AR9565_TX_CTL_ROWS)
        return 0;
    for (unsigned other = row + 1; other < AR9565_TX_CTL_ROWS; ++other)
        if (board[AR9565_TX_CTL_INDEX + other] == ctl)
            return 0;

    const unsigned char *bins = board + AR9565_TX_CTL_FREQ + row * AR9565_TX_CTL_EDGES;
    const unsigned char *edge = board + AR9565_TX_CTL_POWER + row * AR9565_TX_CTL_EDGES;
    unsigned low, high;
    if (!boot_ar9565_tx_intervals(bins, AR9565_TX_CTL_EDGES, fbin, &low, &high))
        return 0;
    /* A measured edge is explicit. Between edges require the lower edge's
     * in-band flag. Uncovered channels do not fall back to maximum power. */
    if (bins[high] == fbin)
        return edge[high] & 63u;
    return low != high && (edge[low] & 0xc0u) ? edge[low] & 63u : 0;
}

static int boot_ar9565_tx_targets(const unsigned char *bins, const unsigned char *rows, unsigned count,
    unsigned fbin, unsigned limit, unsigned targets[4])
{
    unsigned low, high;
    if (!boot_ar9565_tx_intervals(bins, count, fbin, &low, &high))
        return 0;
    for (unsigned rate = 0; rate < 4; ++rate)
    {
        unsigned start = rows[4 * low + rate];
        unsigned end = rows[4 * high + rate];
        if (start == 0 || start > 63 || end == 0 || end > 63)
            return 0;
        unsigned target = start;
        if (high != low)
        {
            unsigned width = (unsigned)bins[high] - bins[low];
            unsigned distance = fbin - bins[low];
            target = (start * (width - distance) + end * distance) / width;
        }
        targets[rate] = target < limit ? target : limit;
    }
    return 1;
}

static int boot_ar9565_tx_interp(const unsigned char *bins, unsigned fbin, unsigned low, unsigned high,
    int start, int end)
{
    if (low == high)
        return start;
    int half = 2 * (end - start) * (int)(fbin - bins[low]) / (bins[high] - bins[low]);
    return start + half / 2 + half % 2;
}

static unsigned boot_ar9565_tx_pack(unsigned a, unsigned b, unsigned c, unsigned d)
{
    return a | (b << 8) | (c << 16) | (d << 24);
}

/* The platform selects its local CTL group and the channel's conducted power
 * limit (including antenna and EIRP limits), verifies GPIO setup, and keeps
 * queues and automatic replies disabled until success. Only 20 MHz legacy
 * operation on one transmit chain is supported. Preserve the radio's other
 * wireless policy checks, including the platform's RF-kill state. */
static int boot_ar9565_program_tx_power(const BootAr9565Io *io, const unsigned char *board, unsigned boardLength,
    unsigned channel, unsigned ctlDomain, unsigned regulatoryHalfDbm,
    unsigned char powers[BootAr9565TxLegacyRates], unsigned *authorizedRates)
{
    if (!authorizedRates)
        return 0;
    *authorizedRates = 0;
    if (!io || !io->read || !io->write || !powers || channel < 1 || channel > 13 ||
        (ctlDomain != 0x10 && ctlDomain != 0x30 && ctlDomain != 0x40) ||
        regulatoryHalfDbm == 0 || regulatoryHalfDbm > 63 ||
        !boot_ar9565_supports_cal_board(board, boardLength) ||
        (board[AR9565_CAL_CHAINS] & 0xf0u) != 0x10u ||
        boot_ar9565_cal_revision(io) < 0 ||
        !boot_ar9565_tx_rf_enabled(io, board, boardLength))
        return 0;

    unsigned fbin = AR9565_TX_FBIN_CHANNEL_1 + (channel - 1) * 5;
    unsigned cckLimit = boot_ar9565_tx_ctl_limit(board, fbin, ctlDomain | 1);
    unsigned ofdmLimit = boot_ar9565_tx_ctl_limit(board, fbin, ctlDomain | 2);
    if (!cckLimit || !ofdmLimit)
        return 0;
    if (cckLimit > regulatoryHalfDbm)
        cckLimit = regulatoryHalfDbm;
    if (ofdmLimit > regulatoryHalfDbm)
        ofdmLimit = regulatoryHalfDbm;

    unsigned cck[4], ofdm[4];
    const unsigned char *calBins = board + AR9565_TX_CAL_FREQ;
    unsigned low, high;
    if (!boot_ar9565_tx_targets(board + AR9565_TX_CCK_FREQ, board + AR9565_TX_CCK_POWER, 2, fbin, cckLimit, cck) ||
        !boot_ar9565_tx_targets(board + AR9565_TX_OFDM_FREQ, board + AR9565_TX_OFDM_POWER, 3, fbin, ofdmLimit, ofdm) ||
        !boot_ar9565_tx_intervals(calBins, 3, fbin, &low, &high))
        return 0;

    const unsigned char *calLow = board + AR9565_TX_CAL_DATA + 6 * low;
    const unsigned char *calHigh = board + AR9565_TX_CAL_DATA + 6 * high;
    if (!calLow[2] || calLow[2] == 0xff || !calHigh[2] || calHigh[2] == 0xff)
        return 0;
    int correction = boot_ar9565_tx_interp(calBins, fbin, low, high,
        (signed char)calLow[0], (signed char)calHigh[0]);
    unsigned therm = (unsigned)boot_ar9565_tx_interp(calBins, fbin, low, high, calLow[2], calHigh[2]);

    unsigned gain = io->read(io->context, AR9565_TX_GAIN_DELTA);
    unsigned mode = io->read(io->context, AR9565_TX_ERROR_MODE);
    unsigned slope = io->read(io->context, AR9565_TX_THERM_SLOPE);
    unsigned value = io->read(io->context, AR9565_TX_THERM_VALUE);
    if (gain == ~0u || mode == ~0u || slope == ~0u || value == ~0u)
        return 0;

    unsigned replyPower = cck[0] < ofdm[0] ? cck[0] : ofdm[0];
    const unsigned table[] =
    {
        boot_ar9565_tx_pack(ofdm[0], ofdm[0], ofdm[0], ofdm[0]),
        boot_ar9565_tx_pack(ofdm[0], ofdm[1], ofdm[2], ofdm[3]),
        boot_ar9565_tx_pack(cck[0], 0, cck[0], cck[0]),
        boot_ar9565_tx_pack(cck[0], cck[1], cck[2], cck[3]),
        0, 0, 0, 0, 0, 0, 0, 0,
    };
    io->write(io->context, AR9565_TX_FORCE_GAIN, 0);
    for (unsigned index = 0; index < sizeof(table) / sizeof(table[0]); ++index)
        io->write(io->context, AR9565_TX_RATE_POWER + 4 * index, table[index]);
    io->write(io->context, AR9565_TX_GAIN_DELTA, (gain & ~0x00ff0000u) | ((unsigned)correction & 255u) << 16);
    io->write(io->context, AR9565_TX_ERROR_MODE, (mode & ~0x03000000u) | 0x03000000u);
    io->write(io->context, AR9565_TX_THERM_SLOPE, (slope & ~255u) | board[AR9565_TX_TEMP_SLOPE]);
    io->write(io->context, AR9565_TX_THERM_VALUE, (value & ~255u) | therm);
    io->write(io->context, AR9565_TX_SELF_POWER, boot_ar9565_tx_pack(replyPower, replyPower, replyPower, replyPower));
    io->write(io->context, AR9565_TX_POWER_CONTROL, 0x40u);
    if (io->read(io->context, AR9565_TX_RATE_POWER) != table[0] ||
        io->read(io->context, AR9565_TX_RATE_POWER + 8) != table[2] ||
        io->read(io->context, AR9565_TX_POWER_CONTROL) != 0x40u ||
        !boot_ar9565_tx_rf_enabled(io, board, boardLength))
        return 0;

    /* stationRates order: 1, 2, 5.5, 11, 6, 9, 12, 18, 24, 36, 48, 54 Mbit/s. */
    powers[0] = powers[1] = powers[2] = (unsigned char)cck[0];
    powers[3] = (unsigned char)cck[2];
    for (unsigned index = 4; index <= 8; ++index)
        powers[index] = (unsigned char)ofdm[0];
    powers[9] = (unsigned char)ofdm[1];
    powers[10] = (unsigned char)ofdm[2];
    powers[11] = (unsigned char)ofdm[3];
    *authorizedRates = (1u << BootAr9565TxLegacyRates) - 1;
    return 1;
}
