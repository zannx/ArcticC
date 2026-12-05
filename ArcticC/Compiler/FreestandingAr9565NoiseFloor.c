#include "FreestandingAr9565Io.h"

typedef enum BootAr9565NoiseFloorResult
{
    BootAr9565NoiseFloorUnavailable,
    BootAr9565NoiseFloorReady,
    BootAr9565NoiseFloorBusy,
    BootAr9565NoiseFloorTimedOut,
    BootAr9565NoiseFloorOutOfRange,
} BootAr9565NoiseFloorResult;

enum
{
    AR9565_NF_AGC_CONTROL = 0xa2c4,
    AR9565_NF_CHAIN0_CCA = 0x9e1c,
    AR9565_NF_AGC_CAL = 1u << 0,
    AR9565_NF_START = 1u << 1,
    AR9565_NF_ENABLE = 1u << 15,
    AR9565_NF_NO_UPDATE = 1u << 17,
    AR9565_NF_READ_SHIFT = 20,
    AR9565_NF_READ_FIELD = 0x1ff,
    AR9565_NF_LOAD_FIELD = 0x1ff,
    AR9565_NF_POLL_US = 10,
    AR9565_NF_TIMEOUT_US = 100000,
    AR9565_NF_LOAD_TIMEOUT_US = 22200,
    AR9565_NF_MIN_DBM = -127,
    AR9565_NF_MAX_DBM = -60,
    AR9565_NF_CALIBRATION_CAP_DBM = -50,
};

static void boot_ar9565_restore_noise_floor_control(const BootAr9565Io *io,
    unsigned original, unsigned current)
{
    unsigned owned = AR9565_NF_ENABLE | AR9565_NF_NO_UPDATE | AR9565_NF_START;
    unsigned restored = (current & ~owned) | (original & owned);
    if (restored != current)
        io->write(io->context, AR9565_NF_AGC_CONTROL, restored);
}

/*
 * Measure the idle 2.4 GHz receiver on chain 0 after loading board data,
 * tuning the channel and activating the baseband. Serialize with reset,
 * channel selection and the other PHY calibrations. NO_UPDATE preserves
 * the existing CCA threshold while the measured result is read separately.
 *
 * Register sequence and range follow ath9k ath9k_hw_start_nfcal and
 * ar9003_hw_do_getnf. A timeout clears the trigger before returning.
 */
static BootAr9565NoiseFloorResult boot_ar9565_measure_noise_floor(const BootAr9565Io *io, int *outDbm)
{
    if (io == 0 || io->read == 0 || io->write == 0 || io->delayMicroseconds == 0 || outDbm == 0)
        return BootAr9565NoiseFloorUnavailable;

    unsigned original = io->read(io->context, AR9565_NF_AGC_CONTROL);
    if (original == ~0u)
        return BootAr9565NoiseFloorUnavailable;
    if (original & (AR9565_NF_AGC_CAL | AR9565_NF_START))
        return BootAr9565NoiseFloorBusy;

    unsigned control = original | AR9565_NF_ENABLE | AR9565_NF_NO_UPDATE;
    if (control != original)
        io->write(io->context, AR9565_NF_AGC_CONTROL, control);
    io->write(io->context, AR9565_NF_AGC_CONTROL, control | AR9565_NF_START);

    for (unsigned elapsed = 0; ; elapsed += AR9565_NF_POLL_US)
    {
        control = io->read(io->context, AR9565_NF_AGC_CONTROL);
        if (control == ~0u)
            return BootAr9565NoiseFloorUnavailable;
        if (!(control & AR9565_NF_START))
            break;
        if (elapsed == AR9565_NF_TIMEOUT_US)
        {
            boot_ar9565_restore_noise_floor_control(io, original, control);
            return BootAr9565NoiseFloorTimedOut;
        }
        io->delayMicroseconds(io->context, AR9565_NF_POLL_US);
    }

    unsigned cca = io->read(io->context, AR9565_NF_CHAIN0_CCA);
    boot_ar9565_restore_noise_floor_control(io, original, control);
    if (cca == ~0u)
        return BootAr9565NoiseFloorUnavailable;
    int dbm = (int)((cca >> AR9565_NF_READ_SHIFT) & AR9565_NF_READ_FIELD);
    if (dbm & 0x100)
        dbm -= 0x200;
    if (dbm < AR9565_NF_MIN_DBM || dbm > AR9565_NF_MAX_DBM)
        return BootAr9565NoiseFloorOutOfRange;

    *outDbm = dbm;
    return BootAr9565NoiseFloorReady;
}

/* Load the noise floor into baseband minCCApwr, following ath9k
   ath9k_hw_loadnf for 20 MHz on primary chain 0. The caller keeps the
   baseband active and RX/TX blocked throughout this operation. */
static BootAr9565NoiseFloorResult boot_ar9565_load_noise_floor(const BootAr9565Io *io, int dbm)
{
    if (io == 0 || io->read == 0 || io->write == 0 || io->delayMicroseconds == 0)
        return BootAr9565NoiseFloorUnavailable;
    if (dbm < AR9565_NF_MIN_DBM || dbm > AR9565_NF_MAX_DBM)
        return BootAr9565NoiseFloorOutOfRange;

    unsigned control = io->read(io->context, AR9565_NF_AGC_CONTROL);
    if (control == ~0u)
        return BootAr9565NoiseFloorUnavailable;
    if (control & (AR9565_NF_AGC_CAL | AR9565_NF_START))
        return BootAr9565NoiseFloorBusy;
    unsigned cca = io->read(io->context, AR9565_NF_CHAIN0_CCA);
    if (cca == ~0u)
        return BootAr9565NoiseFloorUnavailable;

    unsigned threshold = ((unsigned)dbm * 2u) & AR9565_NF_LOAD_FIELD;
    io->write(io->context, AR9565_NF_CHAIN0_CCA, (cca & ~(unsigned)AR9565_NF_LOAD_FIELD) | threshold);
    unsigned loadControl = control & ~(unsigned)(AR9565_NF_ENABLE | AR9565_NF_NO_UPDATE);
    if (loadControl != control)
        io->write(io->context, AR9565_NF_AGC_CONTROL, loadControl);
    io->write(io->context, AR9565_NF_AGC_CONTROL, loadControl | AR9565_NF_START);

    for (unsigned elapsed = 0; ; elapsed += AR9565_NF_POLL_US)
    {
        control = io->read(io->context, AR9565_NF_AGC_CONTROL);
        if (control == ~0u)
            return BootAr9565NoiseFloorUnavailable;
        if (!(control & AR9565_NF_START))
            break;
        if (elapsed == AR9565_NF_LOAD_TIMEOUT_US)
            return BootAr9565NoiseFloorTimedOut;
        io->delayMicroseconds(io->context, AR9565_NF_POLL_US);
    }

    /* Restore the cap for future calibration only after the load completes. */
    cca = io->read(io->context, AR9565_NF_CHAIN0_CCA);
    if (cca == ~0u)
        return BootAr9565NoiseFloorUnavailable;
    unsigned cap = ((unsigned)AR9565_NF_CALIBRATION_CAP_DBM * 2u) & AR9565_NF_LOAD_FIELD;
    io->write(io->context, AR9565_NF_CHAIN0_CCA, (cca & ~(unsigned)AR9565_NF_LOAD_FIELD) | cap);
    return BootAr9565NoiseFloorReady;
}
