/*
 * AR9565 board-value programming adapted from Linux v6.18 ath9k
 * ar9003_eeprom.c, ar9003_eeprom.h, ar9003_phy.h, and reg_mci.h.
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
#include "FreestandingAr9565IniData.h"

/* Offsets into the packed little-endian AR9300 EEPROM format. */
enum
{
    AR9565_CAL_VERSION = 0,
    AR9565_CAL_CHAINS = 32,
    AR9565_CAL_OP_FLAGS = 33,
    AR9565_CAL_EEPROM_FLAGS = 34,
    AR9565_CAL_TRIM = 40,
    AR9565_CAL_FEATURES = 42,
    AR9565_CAL_MISC = 43,
    AR9565_CAL_GAIN = 48,
    AR9565_CAL_SWREG = 49,
    AR9565_CAL_2G_COMMON = 53,
    AR9565_CAL_2G_COMMON2 = 57,
    AR9565_CAL_2G_CHAIN0 = 61,
    AR9565_CAL_2G_ATTEN = 67,
    AR9565_CAL_2G_MARGIN = 70,
    AR9565_CAL_2G_CCA_LEVEL = 80,
    AR9565_CAL_2G_XPA_BIAS = 95,
    AR9565_CAL_2G_END_TO_XPA_OFF = 102,
    AR9565_CAL_2G_SPDT = 114,
    AR9565_CAL_MISC_ENABLE = 127,
};

enum
{
    AR9565_CAL_SREV = 0x4020,
    AR9565_CAL_EXT_ATTEN = 0x9e18,
    AR9565_CAL_CCA = 0x9e20,
    AR9565_CAL_MC_GAIN = 0x9e28,
    AR9565_CAL_CCK_DETECT = 0x9fc0,
    AR9565_CAL_XPA_TIMING = 0xa264,
    AR9565_CAL_SWITCH_CHAIN0 = 0xa284,
    AR9565_CAL_SWITCH_COMMON = 0xa288,
    AR9565_CAL_SWITCH_COMMON2 = 0xa28c,
    AR9565_CAL_BIAS1 = 0x160c0,
    AR9565_CAL_BIAS2 = 0x160c4,
    AR9565_CAL_BIAS4 = 0x160cc,
    AR9565_CAL_RXTX4 = 0x1610c,
    AR9565_CAL_CH0_TOP = 0x1628c,
    AR9565_CAL_XTAL = 0x16298,
    AR9565_CAL_PMU1 = 0x16340,
    AR9565_CAL_GLB_CONTROL = 0x20044,
    AR9565_CAL_WLAN_LNADIV = 0x1a64,
};

typedef struct BootAr9565CalibrationWrite
{
    unsigned reg;
    unsigned mask;
    unsigned value;
    int enabled;
} BootAr9565CalibrationWrite;

static unsigned boot_ar9565_cal_le16(const unsigned char *image)
{
    return image[0] | (unsigned)image[1] << 8;
}

static unsigned boot_ar9565_cal_le32(const unsigned char *image)
{
    return boot_ar9565_cal_le16(image) | boot_ar9565_cal_le16(image + 2) << 16;
}

static int boot_ar9565_supports_cal_board(const unsigned char *image, unsigned length)
{
    return image != 0 && length == BootAr9565BoardImageBytes && image[AR9565_CAL_VERSION] == 2 &&
        (image[AR9565_CAL_CHAINS] & 0x11u) == 0x11u &&
        (image[AR9565_CAL_OP_FLAGS] & 2u) && !(image[AR9565_CAL_EEPROM_FLAGS] & 1u);
}

static int boot_ar9565_cal_revision(const BootAr9565Io *io)
{
    unsigned silicon = io->read(io->context, AR9565_CAL_SREV);
    unsigned revision = (silicon >> 8) & 0xfu;
    if ((silicon & 0xffu) != 0xffu || (silicon & 0xfffc0000u) >> 12 != 0x2c0u || revision > 2)
        return -1;
    return (int)revision;
}

typedef struct BootAr9565IniTable
{
    const unsigned (*rows)[2];
    unsigned count;
} BootAr9565IniTable;

#define AR9565_INI_TABLE(values) { values, sizeof(values) / sizeof(values[0]) }

static unsigned boot_ar9565_write_ini(const BootAr9565Io *io, const BootAr9565IniTable *table,
    unsigned writes)
{
    for (unsigned index = 0; index < table->count; ++index)
    {
        io->write(io->context, table->rows[index][0], table->rows[index][1]);
        if (++writes % 64 == 0)
            io->delayMicroseconds(io->context, 1);
    }
    return writes;
}

/* Program the 20 MHz 2.4 GHz MAC, BB, radio, and gain tables. The caller
   provides the verified board data and has already reset and woken the
   quiesced radio. Perform channel-register setup, board values, calibration
   and regulatory TX-power setup separately before any RX or TX is started. */
static int boot_ar9565_apply_2g20_ini(const BootAr9565Io *io,
    const unsigned char *image, unsigned length)
{
    if (io == 0 || io->read == 0 || io->write == 0 || io->delayMicroseconds == 0 ||
        !boot_ar9565_supports_cal_board(image, length))
        return 0;
    static const BootAr9565IniTable coreTables[] =
    {
        AR9565_INI_TABLE(ar9565SocPre),
        AR9565_INI_TABLE(ar9565MacCore),
        AR9565_INI_TABLE(ar9565BasebandCore),
        AR9565_INI_TABLE(ar9565RadioCore),
        AR9565_INI_TABLE(ar9565SocPost),
        AR9565_INI_TABLE(ar9565MacPost),
        AR9565_INI_TABLE(ar9565BasebandPost),
    };
    static const BootAr9565IniTable radioPost[] =
    {
        AR9565_INI_TABLE(ar9565RadioPost),
        AR9565_INI_TABLE(ar9565RadioPost11),
    };
    static const BootAr9565IniTable rxTables[] =
    {
        AR9565_INI_TABLE(ar9565RxGainWithLna),
        AR9565_INI_TABLE(ar9565RxGainWithoutLna),
    };
    static const BootAr9565IniTable txTables[] =
    {
        AR9565_INI_TABLE(ar9565TxGainLowOb),
        AR9565_INI_TABLE(ar9565TxGainHighOb),
        AR9565_INI_TABLE(ar9565TxGainLowOb),
        AR9565_INI_TABLE(ar9565TxGainHighPower),
    };
    unsigned rxGain = image[AR9565_CAL_GAIN] & 0xfu;
    unsigned txGain = image[AR9565_CAL_GAIN] >> 4;
    if (rxGain >= sizeof(rxTables) / sizeof(rxTables[0]) || txGain >= sizeof(txTables) / sizeof(txTables[0]))
        return 0;
    int revision = boot_ar9565_cal_revision(io);
    if (revision < 0)
        return 0;

    for (unsigned index = 0; index < sizeof(coreTables) / sizeof(coreTables[0]); ++index)
        boot_ar9565_write_ini(io, &coreTables[index], 0);
    boot_ar9565_write_ini(io, &radioPost[revision == 2], 0);
    unsigned gainWrites = boot_ar9565_write_ini(io, &rxTables[rxGain], 0);
    boot_ar9565_write_ini(io, &txTables[txGain], gainWrites);
    return 1;
}

#undef AR9565_INI_TABLE

/* Apply board-specific 2.4 GHz values after the revision/gain INI setup.
   The caller provides a verified image for this card, an awake and quiesced
   PHY with exclusive BAR0 access through 0x20047, and serializes the whole
   sequence. This profile uses chain 0 with Bluetooth diversity disabled.
   AGC/IQ calibration and regulatory TX-power setup are separate stages. */
static int boot_ar9565_apply_board_calibration(const BootAr9565Io *io,
    const unsigned char *image, unsigned length)
{
    if (io == 0 || io->read == 0 || io->write == 0 ||
        !boot_ar9565_supports_cal_board(image, length) || boot_ar9565_cal_revision(io) < 0)
        return 0;

    unsigned features = image[AR9565_CAL_FEATURES];
    unsigned misc = image[AR9565_CAL_MISC];
    unsigned trim = image[AR9565_CAL_TRIM] & 0x7fu;
    unsigned drive = misc & 1u;
    unsigned useInternalRegulator = features & 0x10u;
    unsigned useTrim = features & 0x40u;
    unsigned setMinCca = image[AR9565_CAL_MISC_ENABLE] & 4u;
    unsigned cca = image[AR9565_CAL_2G_CCA_LEVEL];
    unsigned thermometer = (misc >> 1) & 3u;
    unsigned xpaOff = image[AR9565_CAL_2G_END_TO_XPA_OFF];
    unsigned swreg = boot_ar9565_cal_le32(image + AR9565_CAL_SWREG);
    if (useInternalRegulator && swreg == ~0u)
        return 0;

    const BootAr9565CalibrationWrite plan[] =
    {
        {AR9565_CAL_CH0_TOP, 0x00000300u, (unsigned)image[AR9565_CAL_2G_XPA_BIAS] << 8, 1},
        {AR9565_CAL_SWITCH_COMMON, 0x00ffffffu, boot_ar9565_cal_le32(image + AR9565_CAL_2G_COMMON), 1},
        {AR9565_CAL_GLB_CONTROL, 0x0000fff1u, boot_ar9565_cal_le16(image + AR9565_CAL_2G_SPDT) << 4 | 1u, 1},
        {AR9565_CAL_SWITCH_COMMON2, 0x00ffffffu, boot_ar9565_cal_le32(image + AR9565_CAL_2G_COMMON2), 1},
        {AR9565_CAL_SWITCH_CHAIN0, 0x00000fffu, boot_ar9565_cal_le16(image + AR9565_CAL_2G_CHAIN0), 1},
        /* AR9565 defaults to alternate LNA2 and main LNA1 with both gain tables 0. */
        {AR9565_CAL_WLAN_LNADIV, 0x00008000u, 0, 1},
        {AR9565_CAL_MC_GAIN, 0x7f800000u, (1u << 25) | (2u << 27), 1},
        {AR9565_CAL_CCK_DETECT, 0x00002000u, 0x00002000u, 1},
        {AR9565_CAL_BIAS1, 0x00ffffc0u, 0x00b6db40u, drive},
        {AR9565_CAL_BIAS2, 0xffffffe0u, 0xb6db6da0u, drive},
        {AR9565_CAL_BIAS4, 0xff800000u, 0xb6800000u, drive},
        {AR9565_CAL_EXT_ATTEN, 0x0001f03fu, ((unsigned)image[AR9565_CAL_2G_MARGIN] & 31u) << 12 |
            ((unsigned)image[AR9565_CAL_2G_ATTEN] & 63u), 1},
        {AR9565_CAL_PMU1, useInternalRegulator ? ~0u : 1u, useInternalRegulator ? swreg : 1u, 1},
        {AR9565_CAL_XTAL, 0x7ffe0000u, (trim << 24) | (trim << 17), useTrim},
        {AR9565_CAL_CCA, 0x000001ffu, cca | (cca & 0x80u) << 1, setMinCca},
        {AR9565_CAL_XPA_TIMING, 0xffff0000u, (xpaOff << 24) | (xpaOff << 16), 1},
        {AR9565_CAL_RXTX4, 0x30000000u, (thermometer != 0 ? 1u << 29 : 0u) |
            (thermometer == 1 ? 1u << 28 : 0u), 1},
    };
    unsigned values[sizeof(plan) / sizeof(plan[0])];
    for (unsigned index = 0; index < sizeof(plan) / sizeof(plan[0]); ++index)
    {
        const BootAr9565CalibrationWrite *step = &plan[index];
        if (!step->enabled)
            continue;
        unsigned value = io->read(io->context, step->reg);
        if (value == ~0u)
            return 0;
        values[index] = (value & ~step->mask) | (step->value & step->mask);
    }
    for (unsigned index = 0; index < sizeof(plan) / sizeof(plan[0]); ++index)
        if (plan[index].enabled)
            io->write(io->context, plan[index].reg, values[index]);
    return 1;
}
