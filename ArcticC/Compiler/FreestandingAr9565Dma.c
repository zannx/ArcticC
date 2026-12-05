/*
 * AR9565 EDMA descriptors and FIFO interfaces adapted from Linux ath9k
 * ar9003_mac.c, ar9003_mac.h, hw.c, mac.h, reg.h, recv.c and xmit.c.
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
    BootAr9565DmaAlign = 128,
    BootAr9565DmaRxSlots = 4,
    BootAr9565DmaRxHigh = 0,
    BootAr9565DmaRxLow = BootAr9565DmaRxSlots,
    BootAr9565DmaTxDescriptor = 2 * BootAr9565DmaRxSlots,
    BootAr9565DmaTxFrame,
    BootAr9565DmaTxStatus,
    BootAr9565DmaRegionCount,
    BootAr9565DmaFrameBytes = 2048,
    BootAr9565DmaRxBytes = AR9565_RX_STATUS_BYTES + BootAr9565DmaFrameBytes,
    BootAr9565DmaTxDescriptorBytes = 128,
    BootAr9565DmaTxStatusBytes = 36,
    BootAr9565DmaTxStatusSlots = 512,
    BootAr9565DmaTxRingBytes = BootAr9565DmaTxStatusSlots * BootAr9565DmaTxStatusBytes,

    BootAr9565DmaIdle = 0,
    BootAr9565DmaPrepared,
    BootAr9565DmaRunning,
    BootAr9565DmaFaulted,
    BootAr9565DmaStopping,

    BootAr9565DmaPending = 0,
    BootAr9565DmaComplete = 1,
    BootAr9565DmaDropped = -1,
    BootAr9565DmaError = -2,

    AR9565_DMA_CR = 0x0008,
    AR9565_DMA_RX_ENABLED = 0x0c,
    AR9565_DMA_RX_DISABLE = 0x20,
    AR9565_DMA_RX_BACKPRESSURE = 0x0018,
    AR9565_DMA_RX_BACKPRESSURE_MASK = 0x3f0f,
    AR9565_DMA_RX_BACKPRESSURE_MINIMUM = 0x0101,
    AR9565_DMA_TX_CONFIG = 0x0030,
    AR9565_DMA_RX_CONFIG = 0x0034,
    AR9565_DMA_BURST_MASK = 7,
    AR9565_DMA_BURST_128_BYTES = 5,
    AR9565_DMA_MIB_CONTROL = 0x0040,
    AR9565_DMA_RX_SIZE = 0x0060,
    AR9565_DMA_HP_RXDP = 0x0074,
    AR9565_DMA_LP_RXDP = 0x0078,
    AR9565_DMA_Q0_TXDP = 0x0800,
    AR9565_DMA_TX_STATUS_START = 0x0830,
    AR9565_DMA_TX_STATUS_END = 0x0834,
    AR9565_DMA_TX_ENABLE = 0x0840,
    AR9565_DMA_TX_ENABLE_MASK = 0x3ff,
    AR9565_DMA_TX_DISABLE = 0x0880,
    AR9565_DMA_DIAG = 0x8048,
    AR9565_DMA_DIAG_RX_BLOCK = 0x02000020,
    AR9565_DMA_FCS_FAILURES = 0x8094,
    AR9565_DMA_BEACONS = 0x8098,
    AR9565_DMA_RX_FIFO_CONFIG = 0x8114,
    AR9565_DMA_RX_FIFO_THRESHOLD = 0x200,
    AR9565_DMA_PCU_TX_BUFFER_CONTROL = 0x8340,
    AR9565_DMA_PCU_TX_BUFFER_USABLE = 0x700,

    AR9565_TX_CONTROL_INFO = 0,
    AR9565_TX_CONTROL_BUFFER0 = 2,
    AR9565_TX_CONTROL_LENGTH0 = 3,
    AR9565_TX_CONTROL_CHECKSUM = 10,
    AR9565_TX_CONTROL_FRAME = 11,
    AR9565_TX_CONTROL_FLAGS = 12,
    AR9565_TX_CONTROL_TRIES = 13,
    AR9565_TX_CONTROL_RATE = 14,
    AR9565_TX_CONTROL_DURATION = 15,
    AR9565_TX_CONTROL_CHAIN = 18,
    AR9565_TX_CONTROL_SOUNDING = 19,
    AR9565_TX_STATUS_RESULT = 3,
    AR9565_TX_STATUS_COMPLETION = 8,
    AR9565_TX_STATUS_ACKED = 1,
    AR9565_TX_STATUS_ERROR_MASK = 0x000f000e,
    AR9565_TX_STATUS_OP_EXCEEDED = 0x00020000,
};

typedef struct BootAr9565DmaRegion
{
    unsigned char *cpu;
    unsigned bus;
    unsigned capacity;
} BootAr9565DmaRegion;

typedef struct BootAr9565DmaSync
{
    void *context;
    void (*publish)(void *context);
    void (*observe)(void *context);
} BootAr9565DmaSync;

typedef struct BootAr9565DmaRate
{
    unsigned code;
    unsigned power;     /* Calibrated half-dBm setting for this legacy rate. */
    unsigned duration;  /* Legacy PHY duration in microseconds. */
    unsigned tries;
} BootAr9565DmaRate;

typedef struct BootAr9565Dma
{
    BootAr9565Io io;
    BootAr9565DmaSync sync;
    BootAr9565DmaRegion regions[BootAr9565DmaRegionCount];
    unsigned rxNext[2];
    unsigned rxFirst;
    unsigned rxCompleted;
    unsigned rxDropped;
    unsigned txNext;
    unsigned txQueue;
    unsigned txPowerLimit;
    unsigned txLastResult;
    unsigned txLastCompletion;
    unsigned state;
    int txPermitted;
    int txPending;
    int txExpectAck;
    int txStatusValid;
} BootAr9565Dma;

static void boot_ar9565_dma_zero(unsigned char *buffer, unsigned length)
{
    for (unsigned index = 0; index < length; ++index)
        buffer[index] = 0;
}

static void boot_ar9565_dma_copy(unsigned char *out, const unsigned char *in, unsigned length)
{
    for (unsigned index = 0; index < length; ++index)
        out[index] = in[index];
}

static void boot_ar9565_dma_write_word(unsigned char *buffer, unsigned index, unsigned value)
{
    for (unsigned byte = 0; byte < 4; ++byte)
        buffer[4 * index + byte] = (unsigned char)(value >> (8 * byte));
}

static int boot_ar9565_dma_done(const volatile unsigned char *buffer, unsigned word)
{
    return (buffer[4 * word] & 1u) != 0;
}

static unsigned boot_ar9565_dma_region_bytes(unsigned index)
{
    if (index < BootAr9565DmaTxDescriptor)
        return BootAr9565DmaRxBytes;
    if (index == BootAr9565DmaTxDescriptor)
        return BootAr9565DmaTxDescriptorBytes;
    if (index == BootAr9565DmaTxFrame)
        return BootAr9565DmaFrameBytes;
    return BootAr9565DmaTxRingBytes;
}

static int boot_ar9565_dma_regions_valid(const BootAr9565DmaRegion *regions)
{
    for (unsigned index = 0; index < BootAr9565DmaRegionCount; ++index)
    {
        __UINTPTR_TYPE__ cpu = (__UINTPTR_TYPE__)regions[index].cpu;
        unsigned bus = regions[index].bus;
        unsigned bytes = boot_ar9565_dma_region_bytes(index);
        if (cpu == 0 || bus == 0 || ((cpu | bus) & (BootAr9565DmaAlign - 1)) != 0 ||
            regions[index].capacity < bytes || cpu > ~(__UINTPTR_TYPE__)0 - bytes || bus > ~0u - bytes)
            return 0;
        for (unsigned other = 0; other < index; ++other)
        {
            unsigned otherBytes = boot_ar9565_dma_region_bytes(other);
            __UINTPTR_TYPE__ otherCpu = (__UINTPTR_TYPE__)regions[other].cpu;
            unsigned otherBus = regions[other].bus;
            if ((cpu < otherCpu + otherBytes && otherCpu < cpu + bytes) ||
                (bus < otherBus + otherBytes && otherBus < bus + bytes))
                return 0;
        }
    }
    return 1;
}

static void boot_ar9565_dma_post_receive(BootAr9565Dma *dma, unsigned queue, unsigned slot)
{
    BootAr9565DmaRegion *region = &dma->regions[queue * BootAr9565DmaRxSlots + slot];
    boot_ar9565_dma_zero(region->cpu, AR9565_RX_STATUS_BYTES);
    dma->sync.publish(dma->sync.context);
    dma->io.write(dma->io.context, queue == 0 ? AR9565_DMA_HP_RXDP : AR9565_DMA_LP_RXDP, region->bus);
}

/* Prepare once after reset and MAC, PCU and QCU configuration, with PCI
 * bus mastering disabled, the RX PCU stopped and no in-flight transactions.
 * The owner enables bus mastering only after prepare succeeds, then starts
 * the RX DMA queues and RX PCU. This transport owns a single TX QCU and the
 * global TX status ring. Both RX FIFOs have four buffers.
 * The regions must be live, coherent bus mappings until PCI DMA is quiescent.
 * The owner serializes calls and supplies release/acquire DMA fences. API
 * inputs and outputs must be outside the DMA regions. Set
 * txPermitted only when the channel permits radiation and its TX power/PHY
 * calibration and RF-kill checks have completed.
 */
static int boot_ar9565_dma_prepare(BootAr9565Dma *dma, const BootAr9565Io *io, const BootAr9565DmaSync *sync,
    const BootAr9565DmaRegion *regions, unsigned txQueue, int txPermitted, unsigned maxTxPower)
{
    if (dma == 0 || dma->state != BootAr9565DmaIdle || io == 0 || !io->read || !io->write ||
        sync == 0 || !sync->publish || !sync->observe || regions == 0 || txQueue >= 10 ||
        maxTxPower > 63 || !boot_ar9565_dma_regions_valid(regions))
        return 0;
    unsigned diag = io->read(io->context, AR9565_DMA_DIAG);
    unsigned control = io->read(io->context, AR9565_DMA_CR);
    unsigned txEnable = io->read(io->context, AR9565_DMA_TX_ENABLE);
    unsigned txConfig = io->read(io->context, AR9565_DMA_TX_CONFIG);
    unsigned rxConfig = io->read(io->context, AR9565_DMA_RX_CONFIG);
    unsigned rxPressure = io->read(io->context, AR9565_DMA_RX_BACKPRESSURE);
    if (diag == ~0u || (diag & AR9565_DMA_DIAG_RX_BLOCK) != AR9565_DMA_DIAG_RX_BLOCK ||
        (control & AR9565_DMA_RX_ENABLED) != 0 || (txEnable & AR9565_DMA_TX_ENABLE_MASK) != 0 ||
        txConfig == ~0u || rxConfig == ~0u || rxPressure == ~0u)
        return 0;
    if (txPermitted)
    {
        /* Complete the QCU stop sequence while all queues are idle. */
        io->write(io->context, AR9565_DMA_TX_DISABLE, 0);
        if (io->read(io->context, AR9565_DMA_TX_DISABLE) & (1u << txQueue))
            return 0;
    }
    dma->io = *io;
    dma->sync = *sync;
    dma->rxFirst = 0;
    dma->rxNext[0] = 0;
    dma->rxNext[1] = 0;
    dma->rxCompleted = 0;
    dma->rxDropped = 0;
    dma->txNext = 0;
    dma->txQueue = txQueue;
    dma->txPermitted = txPermitted != 0;
    dma->txPowerLimit = maxTxPower;
    dma->txPending = 0;
    dma->txExpectAck = 0;
    dma->txStatusValid = 0;
    for (unsigned index = 0; index < BootAr9565DmaRegionCount; ++index)
        dma->regions[index] = regions[index];

    io->write(io->context, AR9565_DMA_TX_CONFIG, (txConfig & ~(unsigned)AR9565_DMA_BURST_MASK) | AR9565_DMA_BURST_128_BYTES);
    io->write(io->context, AR9565_DMA_RX_CONFIG, (rxConfig & ~(unsigned)AR9565_DMA_BURST_MASK) | AR9565_DMA_BURST_128_BYTES);
    io->write(io->context, AR9565_DMA_RX_FIFO_CONFIG, AR9565_DMA_RX_FIFO_THRESHOLD);
    io->write(io->context, AR9565_DMA_RX_BACKPRESSURE,
        (rxPressure & ~(unsigned)AR9565_DMA_RX_BACKPRESSURE_MASK) | AR9565_DMA_RX_BACKPRESSURE_MINIMUM);
    io->write(io->context, AR9565_DMA_PCU_TX_BUFFER_CONTROL, AR9565_DMA_PCU_TX_BUFFER_USABLE);

    BootAr9565DmaRegion *status = &dma->regions[BootAr9565DmaTxStatus];
    boot_ar9565_dma_zero(status->cpu, BootAr9565DmaTxRingBytes);
    dma->sync.publish(dma->sync.context);
    io->write(io->context, AR9565_DMA_TX_STATUS_START, status->bus);
    io->write(io->context, AR9565_DMA_TX_STATUS_END, status->bus + BootAr9565DmaTxRingBytes);
    io->write(io->context, AR9565_DMA_RX_SIZE, BootAr9565DmaFrameBytes);

    /* A device read flushes configuration writes before bus mastering. */
    diag = io->read(io->context, AR9565_DMA_DIAG);
    if (diag == ~0u || (diag & AR9565_DMA_DIAG_RX_BLOCK) != AR9565_DMA_DIAG_RX_BLOCK)
    {
        dma->state = BootAr9565DmaFaulted;
        return 0;
    }
    dma->state = BootAr9565DmaPrepared;
    return 1;
}

static int boot_ar9565_dma_start(BootAr9565Dma *dma)
{
    if (dma == 0 || dma->state != BootAr9565DmaPrepared)
        return 0;
    BootAr9565Io *io = &dma->io;
    unsigned diag = io->read(io->context, AR9565_DMA_DIAG);
    if (diag == ~0u || (diag & AR9565_DMA_DIAG_RX_BLOCK) != AR9565_DMA_DIAG_RX_BLOCK)
        goto failed;

    /* The owner has enabled PCI DMA on quiescent queues. Fill them while
       the PCU is still blocked, in the same order as ath9k EDMA startup. */
    io->write(io->context, AR9565_DMA_CR, 0);
    for (unsigned queue = 0; queue < 2; ++queue)
        for (unsigned slot = 0; slot < BootAr9565DmaRxSlots; ++slot)
            boot_ar9565_dma_post_receive(dma, queue, slot);
    diag = io->read(io->context, AR9565_DMA_DIAG);
    if (diag == ~0u || (diag & AR9565_DMA_DIAG_RX_BLOCK) != AR9565_DMA_DIAG_RX_BLOCK)
        goto failed;

    io->write(io->context, AR9565_DMA_MIB_CONTROL, 0);
    io->read(io->context, AR9565_DMA_FCS_FAILURES);
    io->read(io->context, AR9565_DMA_BEACONS);
    io->write(io->context, AR9565_DMA_DIAG, diag & ~(unsigned)AR9565_DMA_DIAG_RX_BLOCK);
    if (io->read(io->context, AR9565_DMA_DIAG) & AR9565_DMA_DIAG_RX_BLOCK)
        goto failed;
    dma->state = BootAr9565DmaRunning;
    return 1;

failed:
    dma->state = BootAr9565DmaFaulted;
    return 0;
}

/* This transport serves management and data MPDUs. The chip expects an
 * aligned payload in its DMA buffer. The over-the-air MPDU has no padding. */
static unsigned boot_ar9565_dma_header(const unsigned char *frame, unsigned length)
{
    if (length < 24 || (frame[0] & 3u) != 0)
        return 0;
    unsigned type = frame[0] & 12u;
    unsigned header = 24;
    if (type == 8)
    {
        if ((frame[1] & 3u) == 3)
            header += 6;
        if ((frame[0] & 0x80) != 0)
            header += (frame[1] & 0x80) != 0 ? 6 : 2;
    }
    else if (type == 0)
        header += (frame[1] & 0x80) != 0 ? 4 : 0;
    else
        return 0;
    return length < header ? 0 : header;
}

static int boot_ar9565_dma_receive(BootAr9565Dma *dma, unsigned char *mpdu, unsigned capacity, unsigned *length)
{
    if (dma == 0 || dma->state != BootAr9565DmaRunning || mpdu == 0 || length == 0)
        return BootAr9565DmaError;

    for (unsigned index = 0; index < 2; ++index)
    {
        unsigned queue = (dma->rxFirst + index) & 1u;
        unsigned slot = dma->rxNext[queue];
        const unsigned char *buffer = dma->regions[queue * BootAr9565DmaRxSlots + slot].cpu;
        if (!boot_ar9565_dma_done(buffer, AR9565_RX_WORD_RESULT))
            continue;
        dma->sync.observe(dma->sync.context);
        ++dma->rxCompleted;
        unsigned info = boot_ar9565_rx_word(buffer, AR9565_RX_WORD_INFO);
        if (info >> 16 != AR9565_RX_DESC_VENDOR || (info & AR9565_RX_DESC_CLASS) != 0)
        {
            ++dma->rxDropped;
            dma->state = BootAr9565DmaFaulted;
            return BootAr9565DmaError;
        }

        BootAr9565RxFrame frame;
        int decoded = boot_ar9565_rx_frame(buffer, BootAr9565DmaRxBytes, &frame);
        unsigned header = decoded == BootAr9565RxReady ? boot_ar9565_dma_header(frame.mpdu, frame.length) : 0;
        unsigned pad = header & 3u;
        int copied = header != 0 && frame.length >= header + pad && frame.length - pad <= capacity;
        if (copied)
        {
            boot_ar9565_dma_copy(mpdu, frame.mpdu, header);
            boot_ar9565_dma_copy(mpdu + header, frame.mpdu + header + pad, frame.length - header - pad);
            *length = frame.length - pad;
        }
        else
            ++dma->rxDropped;
        boot_ar9565_dma_post_receive(dma, queue, slot);
        dma->rxNext[queue] = (slot + 1) % BootAr9565DmaRxSlots;
        dma->rxFirst = queue ^ 1u;
        return copied ? BootAr9565DmaComplete : BootAr9565DmaDropped;
    }
    return BootAr9565DmaPending;
}

/* A complete submit means the descriptor was posted. Poll for air status. */
static int boot_ar9565_dma_transmit(BootAr9565Dma *dma, const unsigned char *mpdu, unsigned length,
    const BootAr9565DmaRate *rate)
{
    if (dma == 0 || dma->state != BootAr9565DmaRunning || !dma->txPermitted || mpdu == 0 || rate == 0 ||
        rate->duration == 0 || rate->duration > 0x7fff || rate->tries == 0 || rate->tries > 15 ||
        rate->power > dma->txPowerLimit ||
        !((rate->code >= 0x08 && rate->code <= 0x0f) || (rate->code >= 0x18 && rate->code <= 0x1b)))
        return BootAr9565DmaError;
    if (dma->txPending)
        return BootAr9565DmaPending;
    unsigned header = boot_ar9565_dma_header(mpdu, length);
    unsigned pad = header & 3u;
    if (header == 0 || length > BootAr9565DmaFrameBytes - pad)
        return BootAr9565DmaError;

    BootAr9565DmaRegion *descriptor = &dma->regions[BootAr9565DmaTxDescriptor];
    BootAr9565DmaRegion *payload = &dma->regions[BootAr9565DmaTxFrame];
    boot_ar9565_dma_copy(payload->cpu, mpdu, header);
    boot_ar9565_dma_zero(payload->cpu + header, pad);
    boot_ar9565_dma_copy(payload->cpu + header + pad, mpdu + header, length - header);
    boot_ar9565_dma_zero(descriptor->cpu, BootAr9565DmaTxDescriptorBytes);

    unsigned info = 0x168cc018u | dma->txQueue << 8;
    unsigned bufferLength = (length + pad) << 16;
    unsigned checksum = info + payload->bus + bufferLength;
    checksum = ((checksum & 0xffff) + (checksum >> 16)) & 0xffff;
    dma->txExpectAck = (mpdu[4] & 1u) == 0;
    boot_ar9565_dma_write_word(descriptor->cpu, AR9565_TX_CONTROL_INFO, info);
    boot_ar9565_dma_write_word(descriptor->cpu, AR9565_TX_CONTROL_BUFFER0, payload->bus);
    boot_ar9565_dma_write_word(descriptor->cpu, AR9565_TX_CONTROL_LENGTH0, bufferLength);
    boot_ar9565_dma_write_word(descriptor->cpu, AR9565_TX_CONTROL_CHECKSUM, checksum);
    boot_ar9565_dma_write_word(descriptor->cpu, AR9565_TX_CONTROL_FRAME,
        (length + AR9565_RX_FCS_BYTES) | rate->power << 16 | 0x01000000u);
    boot_ar9565_dma_write_word(descriptor->cpu, AR9565_TX_CONTROL_FLAGS, dma->txExpectAck ? 0 : 0x01000000u);
    boot_ar9565_dma_write_word(descriptor->cpu, AR9565_TX_CONTROL_TRIES, rate->tries << 16 | 0x8000u);
    boot_ar9565_dma_write_word(descriptor->cpu, AR9565_TX_CONTROL_RATE, rate->code);
    boot_ar9565_dma_write_word(descriptor->cpu, AR9565_TX_CONTROL_DURATION, rate->duration);
    boot_ar9565_dma_write_word(descriptor->cpu, AR9565_TX_CONTROL_CHAIN, 1u << 2); /* Transmit chain zero. */
    boot_ar9565_dma_write_word(descriptor->cpu, AR9565_TX_CONTROL_SOUNDING, 0x20000000u); /* No sounding. */
    dma->txPending = 1;
    dma->sync.publish(dma->sync.context);
    dma->io.write(dma->io.context, AR9565_DMA_Q0_TXDP + 4 * dma->txQueue, descriptor->bus);
    return BootAr9565DmaComplete;
}

static int boot_ar9565_dma_poll_tx(BootAr9565Dma *dma)
{
    if (dma == 0 || dma->state != BootAr9565DmaRunning)
        return BootAr9565DmaError;
    if (!dma->txPending)
        return BootAr9565DmaPending;
    unsigned char *status = dma->regions[BootAr9565DmaTxStatus].cpu + dma->txNext * BootAr9565DmaTxStatusBytes;
    if (!boot_ar9565_dma_done(status, AR9565_TX_STATUS_COMPLETION))
        return BootAr9565DmaPending;
    dma->sync.observe(dma->sync.context);
    unsigned info = boot_ar9565_rx_word(status, 0);
    if ((info & 0xffff8f00u) != (0x168c8000u | dma->txQueue << 8))
    {
        dma->state = BootAr9565DmaFaulted;
        return BootAr9565DmaError;
    }

    unsigned result = boot_ar9565_rx_word(status, AR9565_TX_STATUS_RESULT);
    unsigned completion = boot_ar9565_rx_word(status, AR9565_TX_STATUS_COMPLETION);
    dma->txLastResult = result;
    dma->txLastCompletion = completion;
    dma->txStatusValid = 1;
    int sent = (result & AR9565_TX_STATUS_ERROR_MASK) == 0 && (completion & AR9565_TX_STATUS_OP_EXCEEDED) == 0 &&
        (!dma->txExpectAck || (result & AR9565_TX_STATUS_ACKED) != 0);
    boot_ar9565_dma_zero(status, BootAr9565DmaTxStatusBytes);
    dma->sync.publish(dma->sync.context);
    dma->txNext = (dma->txNext + 1) % BootAr9565DmaTxStatusSlots;
    dma->txPending = 0;
    return sent ? BootAr9565DmaComplete : BootAr9565DmaDropped;
}

/* Inhibit further submissions and request a MAC stop. This does not prove
 * DMA quiescence. Do not release buffers or reinitialize this state until
 * the caller has confirmed hardware reset and disabled bus mastering. */
static void boot_ar9565_dma_request_stop(BootAr9565Dma *dma)
{
    if (dma == 0 || (dma->state != BootAr9565DmaPrepared && dma->state != BootAr9565DmaRunning &&
        dma->state != BootAr9565DmaFaulted))
        return;
    dma->state = BootAr9565DmaStopping;
    unsigned diag = dma->io.read(dma->io.context, AR9565_DMA_DIAG);
    if (diag == ~0u)
        return;
    dma->io.write(dma->io.context, AR9565_DMA_DIAG, diag | AR9565_DMA_DIAG_RX_BLOCK);
    dma->io.write(dma->io.context, AR9565_DMA_CR, AR9565_DMA_RX_DISABLE);
    dma->io.write(dma->io.context, AR9565_DMA_TX_DISABLE, 1u << dma->txQueue);
}
