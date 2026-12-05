/*
 * AR9565 reset and wake sequence adapted from Linux ath9k hw.c and reg.h:
 * https://github.com/torvalds/linux/tree/master/drivers/net/wireless/ath/ath9k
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
    AR9565_RC = 0x4000,
    AR9565_RC_HOSTIF = 0x100,
    AR9565_WA = 0x4004,
    AR9565_WA_D3_L1_DISABLE = 1u << 14,
    AR9565_WA_ASPM_TIMER_DISABLE = 1u << 17,
    AR9565_WA_BIT22 = 1u << 22,
    AR9565_SREV = 0x4020,
    AR9565_SREV_EXTENDED_ID = 0xff,
    AR9565_SREV_TYPE_SHIFT = 12,
    AR9565_SREV_REVISION_SHIFT = 8,
    AR9565_SREV_REVISION_MASK = 0xf,
    AR9565_SREV_MAC_VERSION = 0x2c0,
    AR9565_SREV_REVISION_11 = 2,
    AR9565_INTR_SYNC_CAUSE = 0x4028,
    AR9565_INTR_SYNC_ENABLE = 0x402c,
    AR9565_INTR_SYNC_HOST_TIMEOUT = (1u << 12) | (1u << 13),
    AR9565_RTC_RC = 0x7000,
    AR9565_RTC_RC_MAC_WARM = 1,
    AR9565_RTC_RC_MAC_COLD = 2,
    AR9565_RTC_RC_MASK = 3,
    AR9565_RTC_RESET = 0x7040,
    AR9565_RTC_RESET_ENABLE = 1,
    AR9565_RTC_STATUS = 0x7044,
    AR9565_RTC_STATUS_MASK = 15,
    AR9565_RTC_STATUS_ON = 2,
    AR9565_RTC_FORCE_WAKE = 0x704c,
    AR9565_RTC_FORCE_WAKE_ENABLE = 1,
    AR9565_RTC_FORCE_WAKE_ON_INTR = 2,
    AR9565_STA_ID1 = 0x8004,
    AR9565_STA_ID1_POWER_SAVE = 1u << 18,
    AR9565_PHY_CHIP_ID = 0x9818,
    AR9565_RESET_POLL_US = 10,
    AR9565_RESET_LIMIT_US = 100000,
    AR9565_WAKE_POLL_US = 50,
    AR9565_WAKE_LIMIT_US = 10000,
};

typedef enum BootAr9565PowerResult
{
    BootAr9565PowerInvalid,
    BootAr9565PowerAwake,
    BootAr9565PowerWrongSilicon,
    BootAr9565PowerReadFailed,
    BootAr9565PowerRtcTimeout,
    BootAr9565PowerMacTimeout,
    BootAr9565PowerWakeTimeout,
} BootAr9565PowerResult;

typedef struct BootAr9565Silicon
{
    unsigned revision;
    unsigned phyRevision;
} BootAr9565Silicon;

static int boot_ar9565_reset_ready(const BootAr9565Io *io, unsigned reg, unsigned mask, unsigned expected)
{
    for (unsigned elapsed = 0; elapsed < AR9565_RESET_LIMIT_US; elapsed += AR9565_RESET_POLL_US)
    {
        unsigned value = io->read(io->context, reg);
        if (value == ~0u)
            return -1;
        if ((value & mask) == expected)
            return 1;
        io->delayMicroseconds(io->context, AR9565_RESET_POLL_US);
    }
    return 0;
}

/* Requires exclusive ownership, mapped BAR0, and PCI bus mastering off. */
static BootAr9565PowerResult ar9565_reset_wake(const BootAr9565Io *io, BootAr9565Silicon *out, unsigned macReset)
{
    if (io == 0 || out == 0 || io->read == 0 || io->write == 0 || io->delayMicroseconds == 0)
        return BootAr9565PowerInvalid;

    void *context = io->context;
    unsigned srev = io->read(context, AR9565_SREV);
    if (srev == ~0u)
        return BootAr9565PowerReadFailed;
    unsigned version = (srev & 0xFFFC0000u) >> AR9565_SREV_TYPE_SHIFT;
    unsigned revision = (srev >> AR9565_SREV_REVISION_SHIFT) & AR9565_SREV_REVISION_MASK;
    if ((srev & 0xffu) != AR9565_SREV_EXTENDED_ID ||
        version != AR9565_SREV_MAC_VERSION || revision > AR9565_SREV_REVISION_11)
        return BootAr9565PowerWrongSilicon;

    unsigned workaround = io->read(context, AR9565_WA);
    if (workaround == ~0u)
        return BootAr9565PowerReadFailed;
    workaround |= AR9565_WA_D3_L1_DISABLE | AR9565_WA_ASPM_TIMER_DISABLE;

    unsigned wake = AR9565_RTC_FORCE_WAKE_ENABLE | AR9565_RTC_FORCE_WAKE_ON_INTR;
    io->write(context, AR9565_WA, workaround);
    io->delayMicroseconds(context, 10);
    io->write(context, AR9565_RTC_FORCE_WAKE, wake);
    io->write(context, AR9565_RTC_RESET, 0);
    io->delayMicroseconds(context, 2);
    io->write(context, AR9565_RTC_RESET, AR9565_RTC_RESET_ENABLE);
    int ready = boot_ar9565_reset_ready(io, AR9565_RTC_STATUS, AR9565_RTC_STATUS_MASK, AR9565_RTC_STATUS_ON);
    if (ready <= 0)
        return ready == 0 ? BootAr9565PowerRtcTimeout : BootAr9565PowerReadFailed;

    io->write(context, AR9565_WA, workaround);
    io->delayMicroseconds(context, 10);
    io->write(context, AR9565_RTC_FORCE_WAKE, wake);
    unsigned syncCause = io->read(context, AR9565_INTR_SYNC_CAUSE);
    if (syncCause == ~0u)
        return BootAr9565PowerReadFailed;
    if (syncCause & AR9565_INTR_SYNC_HOST_TIMEOUT)
    {
        io->write(context, AR9565_INTR_SYNC_ENABLE, 0);
        io->write(context, AR9565_RC, AR9565_RC_HOSTIF);
    }

    io->write(context, AR9565_RTC_RC, macReset);
    io->delayMicroseconds(context, 50);
    io->write(context, AR9565_RTC_RC, 0);
    ready = boot_ar9565_reset_ready(io, AR9565_RTC_RC, AR9565_RTC_RC_MASK, 0);
    if (ready <= 0)
        return ready == 0 ? BootAr9565PowerMacTimeout : BootAr9565PowerReadFailed;
    io->write(context, AR9565_RC, 0);

    io->write(context, AR9565_WA, workaround | AR9565_WA_BIT22);
    io->delayMicroseconds(context, 10);
    io->write(context, AR9565_RTC_FORCE_WAKE, wake);
    for (unsigned elapsed = 0; elapsed < AR9565_WAKE_LIMIT_US; elapsed += AR9565_WAKE_POLL_US)
    {
        io->delayMicroseconds(context, AR9565_WAKE_POLL_US);
        unsigned status = io->read(context, AR9565_RTC_STATUS);
        if (status == ~0u)
            return BootAr9565PowerReadFailed;
        if ((status & AR9565_RTC_STATUS_MASK) == AR9565_RTC_STATUS_ON)
        {
            unsigned station = io->read(context, AR9565_STA_ID1);
            unsigned phy = io->read(context, AR9565_PHY_CHIP_ID);
            if (station == ~0u || phy == ~0u)
                return BootAr9565PowerReadFailed;
            io->write(context, AR9565_STA_ID1, station & ~(unsigned)AR9565_STA_ID1_POWER_SAVE);
            *out = (BootAr9565Silicon){.revision = revision, .phyRevision = phy};
            return BootAr9565PowerAwake;
        }
        io->write(context, AR9565_RTC_FORCE_WAKE, wake);
    }
    return BootAr9565PowerWakeTimeout;
}

/* Warm reset is reserved for an already-owned, idle radio. */
static BootAr9565PowerResult boot_ar9565_reset_wake(const BootAr9565Io *io, BootAr9565Silicon *out)
{
    return ar9565_reset_wake(io, out, AR9565_RTC_RC_MAC_WARM);
}

/* A cold MAC reset discards pre-boot queue state. ath9k uses both reset
   bits for a cold reset of a radio that may still have active queues. */
static BootAr9565PowerResult boot_ar9565_reset_takeover(const BootAr9565Io *io, BootAr9565Silicon *out)
{
    return ar9565_reset_wake(io, out, AR9565_RTC_RC_MAC_WARM | AR9565_RTC_RC_MAC_COLD);
}
