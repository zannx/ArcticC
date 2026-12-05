/*
 * AR9565 board data reads and block format adapted from Linux ath9k
 * pci.c, ar9003_eeprom.c and ar9003_eeprom.h.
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
    AR9565_EEPROM_READ = 0x2000,
    AR9565_EEPROM_STATUS_DATA = 0x4084,
    AR9565_EEPROM_BUSY_OR_PROTECTED = 0x00050000,
    AR9565_OTP_READ = 0x14000,
    AR9565_OTP_STATUS = 0x15f18,
    AR9565_OTP_STATUS_MASK = 7,
    AR9565_OTP_VALID = 4,
    AR9565_OTP_READ_DATA = 0x15f1c,
    AR9565_EEPROM_LAST_BYTE = 0xfff,
    AR9565_OTP_LAST_BYTE = 0x3ff,
    AR9565_BOARD_POLL_US = 10,
    AR9565_EEPROM_LIMIT_US = 100000,
    AR9565_OTP_LIMIT_US = 1000,
    AR9565_BOARD_HEADER_BYTES = 4,
    AR9565_BOARD_CHECKSUM_BYTES = 2,
    AR9565_BOARD_MAX_PAYLOAD = 1023,
    BootAr9565BoardImageBytes = 1088,
    AR9565_BOARD_ENCODING_RAW = 0,
    AR9565_BOARD_ENCODING_PATCH = 3,
};

typedef enum BootAr9565BoardSource
{
    BootAr9565BoardEeprom,
    BootAr9565BoardOtp,
} BootAr9565BoardSource;

typedef enum BootAr9565BoardResult
{
    BootAr9565BoardInvalid,
    BootAr9565BoardVerified,
    BootAr9565BoardEmpty,
    BootAr9565BoardIoFailed,
    BootAr9565BoardMalformed,
    BootAr9565BoardBadChecksum,
    BootAr9565BoardTooSmall,
} BootAr9565BoardResult;

typedef struct BootAr9565BoardBlock
{
    unsigned encoding;
    unsigned referenceTemplate;
    unsigned major;
    unsigned minor;
    unsigned length;
    unsigned bytesConsumed;
} BootAr9565BoardBlock;

typedef struct BootAr9565BoardReader
{
    const BootAr9565Io *io;
    BootAr9565BoardSource source;
    unsigned nextByte;
    unsigned wordIndex;
    unsigned word;
} BootAr9565BoardReader;

static int boot_ar9565_board_read_word(
    const BootAr9565Io *io, BootAr9565BoardSource source, unsigned index, unsigned *out)
{
    int otp = source == BootAr9565BoardOtp;
    unsigned trigger = otp ? AR9565_OTP_READ : AR9565_EEPROM_READ;
    unsigned statusRegister = otp ? AR9565_OTP_STATUS : AR9565_EEPROM_STATUS_DATA;
    unsigned statusMask = otp ? AR9565_OTP_STATUS_MASK : AR9565_EEPROM_BUSY_OR_PROTECTED;
    unsigned statusExpected = otp ? AR9565_OTP_VALID : 0;
    unsigned limit = otp ? AR9565_OTP_LIMIT_US : AR9565_EEPROM_LIMIT_US;

    /* A read of the mapped word address starts the read transaction. */
    (void)io->read(io->context, trigger + index * 4);
    for (unsigned elapsed = 0; elapsed < limit; elapsed += AR9565_BOARD_POLL_US)
    {
        unsigned status = io->read(io->context, statusRegister);
        if (status == ~0u)
            return 0;
        if ((status & statusMask) == statusExpected)
        {
            *out = otp ? io->read(io->context, AR9565_OTP_READ_DATA) : status & 0xffffu;
            return 1;
        }
        io->delayMicroseconds(io->context, AR9565_BOARD_POLL_US);
    }
    return 0;
}

static int boot_ar9565_board_read_byte(BootAr9565BoardReader *reader, unsigned char *out)
{
    unsigned wordBytes = reader->source == BootAr9565BoardOtp ? 4 : 2;
    unsigned address = --reader->nextByte;
    unsigned index = address / wordBytes;
    if (reader->wordIndex != index)
    {
        if (!boot_ar9565_board_read_word(reader->io, reader->source, index, &reader->word))
            return 0;
        reader->wordIndex = index;
    }
    *out = (unsigned char)(reader->word >> (8 * (address % wordBytes)));
    return 1;
}

/* The block starts at a high byte address and is stored in descending
   addresses. For AR9565, upstream probes EEPROM 0x3ff, 0xfff and 0x1ff,
   followed by OTP 0x3ff and 0x1ff. The device must already be awake.
   The outputs are updated only after the checksum passes. */
static BootAr9565BoardResult boot_ar9565_read_board_block(const BootAr9565Io *io,
    BootAr9565BoardSource source, unsigned address, unsigned char *payload, unsigned capacity,
    BootAr9565BoardBlock *out)
{
    if (io == 0 || io->read == 0 || io->delayMicroseconds == 0 || payload == 0 || out == 0 ||
        (source != BootAr9565BoardEeprom && source != BootAr9565BoardOtp))
        return BootAr9565BoardInvalid;
    unsigned limit = source == BootAr9565BoardOtp ? AR9565_OTP_LAST_BYTE : AR9565_EEPROM_LAST_BYTE;
    if (address > limit || address < AR9565_BOARD_HEADER_BYTES + AR9565_BOARD_CHECKSUM_BYTES - 1)
        return BootAr9565BoardInvalid;

    BootAr9565BoardReader reader = {.io = io, .source = source, .nextByte = address + 1, .wordIndex = ~0u};
    unsigned char header[AR9565_BOARD_HEADER_BYTES];
    unsigned headerBits = 0;
    for (unsigned index = 0; index < sizeof(header); ++index)
    {
        if (!boot_ar9565_board_read_byte(&reader, &header[index]))
            return BootAr9565BoardIoFailed;
        headerBits = headerBits << 8 | header[index];
    }
    if (headerBits == 0 || headerBits == ~0u)
        return BootAr9565BoardEmpty;

    unsigned length = ((header[1] & 0x7fu) << 4) | (header[2] >> 4);
    if (length > AR9565_BOARD_MAX_PAYLOAD || reader.nextByte < length + AR9565_BOARD_CHECKSUM_BYTES)
        return BootAr9565BoardMalformed;
    if (length > capacity)
        return BootAr9565BoardTooSmall;

    unsigned char data[AR9565_BOARD_MAX_PAYLOAD];
    unsigned checksum = 0;
    for (unsigned index = 0; index < length; ++index)
    {
        if (!boot_ar9565_board_read_byte(&reader, &data[index]))
            return BootAr9565BoardIoFailed;
        checksum += data[index];
    }
    unsigned char checksumLow;
    unsigned char checksumHigh;
    if (!boot_ar9565_board_read_byte(&reader, &checksumLow) || !boot_ar9565_board_read_byte(&reader, &checksumHigh))
        return BootAr9565BoardIoFailed;
    if ((checksum & 0xffffu) != ((unsigned)checksumHigh << 8 | checksumLow))
        return BootAr9565BoardBadChecksum;

    for (unsigned index = 0; index < length; ++index)
        payload[index] = data[index];
    *out = (BootAr9565BoardBlock)
    {
        .encoding = header[0] >> 5,
        .referenceTemplate = (header[0] & 0x1fu) | (header[1] >> 2 & 0x20u),
        .major = header[2] & 0x0fu,
        .minor = header[3],
        .length = length,
        .bytesConsumed = address + 1 - reader.nextByte,
    };
    return BootAr9565BoardVerified;
}

static int boot_ar9565_apply_board_patches(const unsigned char *patches, unsigned length,
    unsigned char *image, unsigned imageLength)
{
    unsigned position = 0;
    for (unsigned offset = 0; offset < length;)
    {
        if (length - offset < 2)
            return 0;
        unsigned skip = patches[offset++];
        unsigned count = patches[offset++];
        if (skip > imageLength - position || count > imageLength - position - skip || count > length - offset)
            return 0;
        position += skip;
        if (image != 0)
        {
            for (unsigned index = 0; index < count; ++index)
                image[position + index] = patches[offset + index];
        }
        position += count;
        offset += count;
    }
    return 1;
}

/* A raw block replaces an entire board image. A sparse block references an
   exact, trusted template by its templateVersion byte, or the previous valid
   image when its reference is zero. Whenever needed, base has imageLength
   bytes, and may be the same buffer as image. Payload is a separate buffer. */
static int boot_ar9565_restore_board_image(const BootAr9565BoardBlock *block,
    const unsigned char *payload, unsigned payloadLength, const unsigned char *base,
    unsigned char *image, unsigned imageLength)
{
    if (block == 0 || payload == 0 || image == 0 || block->length != payloadLength ||
        payloadLength > AR9565_BOARD_MAX_PAYLOAD || imageLength < 2 || imageLength > BootAr9565BoardImageBytes)
        return 0;
    if (block->encoding == AR9565_BOARD_ENCODING_RAW)
    {
        if (payloadLength != imageLength)
            return 0;
        for (unsigned index = 0; index < imageLength; ++index)
            image[index] = payload[index];
        return 1;
    }
    if (block->encoding != AR9565_BOARD_ENCODING_PATCH || base == 0 ||
        (block->referenceTemplate != 0 && block->referenceTemplate != base[1]) ||
        !boot_ar9565_apply_board_patches(payload, payloadLength, 0, imageLength))
        return 0;

    if (base != image)
    {
        for (unsigned index = 0; index < imageLength; ++index)
            image[index] = base[index];
    }
    return boot_ar9565_apply_board_patches(payload, payloadLength, image, imageLength);
}
