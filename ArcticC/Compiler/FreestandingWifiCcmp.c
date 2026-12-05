/*
 * AES forward rounds adapted from BearSSL src/symcipher/aes_ct_enc.c,
 * revision 7bea48e5e850ab4cafbe68d3765cdaba13a86d6f.
 *
 * Copyright (c) 2016 Thomas Pornin <pornin@bolet.org>
 *
 * Permission is hereby granted, free of charge, to any person obtaining
 * a copy of this software and associated documentation files (the
 * "Software"), to deal in the Software without restriction, including
 * without limitation the rights to use, copy, modify, merge, publish,
 * distribute, sublicense, and/or sell copies of the Software, and to
 * permit persons to whom the Software is furnished to do so, subject to
 * the following conditions:
 *
 * The above copyright notice and this permission notice shall be
 * included in all copies or substantial portions of the Software.
 *
 * THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
 * EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
 * MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
 * NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS
 * BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN
 * ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
 * CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
 * SOFTWARE.
 */

/* Include after FreestandingWifiWpa2KeyData.c for the AES key schedule.
   CCM formatting follows RFC 3610. AR9565 CCMP framing follows IEEE
   802.11 as implemented by Linux mac80211 (net/mac80211/wpa.c). */
enum
{
    BootCcmpMacBytes = 6,
    BootCcmpPnBytes = 6,
    BootCcmpNonceBytes = 13,
    BootCcmpMacHeader = 24,
    BootCcmpHeader = 8,
    BootCcmpTag = 8,
    BootCcmpAadBytes = 22,
    BootCcmpMaxPayload = 2304,
    BootCcmpToDs = 1,
    BootCcmpFromDs = 2,
    BootCcmpProtected = 0x40,
};

typedef struct BootCcmpKey
{
    unsigned schedule[BootWpa2Aes128ScheduleWords];
    unsigned char station[BootCcmpMacBytes];
    unsigned char bssid[BootCcmpMacBytes];
    unsigned char txPn[BootCcmpPnBytes];
    unsigned char rxPn[BootCcmpPnBytes];
    unsigned keyId;
    int group;
    int installed;
} BootCcmpKey;

static void boot_ccmp_aes_shift_rows(unsigned *slice)
{
    for (unsigned index = 0; index < 8; ++index)
    {
        unsigned word = slice[index];
        slice[index] = (word & 0x000000ff) |
            ((word & 0x0000fc00) >> 2) | ((word & 0x00000300) << 6) |
            ((word & 0x00f00000) >> 4) | ((word & 0x000f0000) << 4) |
            ((word & 0xc0000000) >> 6) | ((word & 0x3f000000) << 2);
    }
}

static void boot_ccmp_aes_mix_columns(unsigned *q)
{
    unsigned q0 = q[0], q1 = q[1], q2 = q[2], q3 = q[3];
    unsigned q4 = q[4], q5 = q[5], q6 = q[6], q7 = q[7];
    unsigned r0 = (q0 >> 8) | (q0 << 24);
    unsigned r1 = (q1 >> 8) | (q1 << 24);
    unsigned r2 = (q2 >> 8) | (q2 << 24);
    unsigned r3 = (q3 >> 8) | (q3 << 24);
    unsigned r4 = (q4 >> 8) | (q4 << 24);
    unsigned r5 = (q5 >> 8) | (q5 << 24);
    unsigned r6 = (q6 >> 8) | (q6 << 24);
    unsigned r7 = (q7 >> 8) | (q7 << 24);

    q[0] = q7 ^ r7 ^ r0 ^ boot_wpa2_aes_rotate16(q0 ^ r0);
    q[1] = q0 ^ r0 ^ q7 ^ r7 ^ r1 ^ boot_wpa2_aes_rotate16(q1 ^ r1);
    q[2] = q1 ^ r1 ^ r2 ^ boot_wpa2_aes_rotate16(q2 ^ r2);
    q[3] = q2 ^ r2 ^ q7 ^ r7 ^ r3 ^ boot_wpa2_aes_rotate16(q3 ^ r3);
    q[4] = q3 ^ r3 ^ q7 ^ r7 ^ r4 ^ boot_wpa2_aes_rotate16(q4 ^ r4);
    q[5] = q4 ^ r4 ^ r5 ^ boot_wpa2_aes_rotate16(q5 ^ r5);
    q[6] = q5 ^ r5 ^ r6 ^ boot_wpa2_aes_rotate16(q6 ^ r6);
    q[7] = q6 ^ r6 ^ r7 ^ boot_wpa2_aes_rotate16(q7 ^ r7);
}

static void boot_ccmp_aes128_encrypt(const unsigned *schedule, unsigned char *block)
{
    unsigned slice[8] = {0};
    for (unsigned index = 0; index < 4; ++index)
        slice[2 * index] = boot_wpa2_aes_read_le32(block + 4 * index);
    boot_wpa2_aes_ortho(slice);
    boot_wpa2_aes_add_round_key(slice, schedule);
    for (unsigned round = 1; round <= BootWpa2Aes128Rounds; ++round)
    {
        boot_wpa2_aes_sbox(slice);
        boot_ccmp_aes_shift_rows(slice);
        if (round != BootWpa2Aes128Rounds)
            boot_ccmp_aes_mix_columns(slice);
        boot_wpa2_aes_add_round_key(slice, schedule + 8 * round);
    }
    boot_wpa2_aes_ortho(slice);
    for (unsigned index = 0; index < 4; ++index)
        for (unsigned byte = 0; byte < 4; ++byte)
            block[4 * index + byte] = (unsigned char)(slice[2 * index] >> (8 * byte));
    boot_wpa2_clear(slice, sizeof(slice));
}

static void boot_ccmp_copy(unsigned char *dst, const unsigned char *src, unsigned length)
{
    for (unsigned index = 0; index < length; ++index)
        dst[index] = src[index];
}

static int boot_ccmp_equal(const unsigned char *left, const unsigned char *right, unsigned length)
{
    unsigned difference = 0;
    for (unsigned index = 0; index < length; ++index)
        difference |= left[index] ^ right[index];
    return difference == 0;
}

static void boot_ccmp_auth_block(const unsigned *schedule, unsigned char *mac,
    const unsigned char *block, unsigned length)
{
    for (unsigned index = 0; index < length; ++index)
        mac[index] ^= block[index];
    boot_ccmp_aes128_encrypt(schedule, mac);
}

static void boot_ccmp_counter_block(const unsigned *schedule, const unsigned char *nonce,
    unsigned counter, unsigned char *out)
{
    out[0] = 1;
    boot_ccmp_copy(out + 1, nonce, BootCcmpNonceBytes);
    out[14] = (unsigned char)(counter >> 8);
    out[15] = (unsigned char)counter;
    boot_ccmp_aes128_encrypt(schedule, out);
}

/* Fixed CCM profile with 13-byte nonce, 8-byte tag, and AAD below 0xff00.
   On RX, output is private scratch and the caller authenticates the tag. */
static void boot_ccmp_ccm(const unsigned *schedule, const unsigned char *nonce,
    const unsigned char *aad, unsigned aadLength, const unsigned char *input,
    unsigned length, int encrypt, unsigned char *output, unsigned char *tag)
{
    unsigned char mac[16];
    unsigned char stream[16];
    unsigned char block[16];
    mac[0] = (aadLength == 0 ? 0x19 : 0x59);
    boot_ccmp_copy(mac + 1, nonce, BootCcmpNonceBytes);
    mac[14] = (unsigned char)(length >> 8);
    mac[15] = (unsigned char)length;
    boot_ccmp_aes128_encrypt(schedule, mac);
    if (aadLength != 0)
    {
        unsigned initial = aadLength < 14 ? aadLength : 14;
        block[0] = (unsigned char)(aadLength >> 8);
        block[1] = (unsigned char)aadLength;
        boot_ccmp_copy(block + 2, aad, initial);
        boot_ccmp_auth_block(schedule, mac, block, initial + 2);
        for (unsigned offset = initial; offset < aadLength;)
        {
            unsigned count = aadLength - offset;
            if (count > sizeof(block))
                count = sizeof(block);
            boot_ccmp_auth_block(schedule, mac, aad + offset, count);
            offset += count;
        }
    }

    unsigned counter = 1;
    for (unsigned offset = 0; offset < length;)
    {
        unsigned count = length - offset;
        if (count > sizeof(block))
            count = sizeof(block);
        boot_ccmp_counter_block(schedule, nonce, counter++, stream);
        for (unsigned index = 0; index < count; ++index)
        {
            unsigned char inputByte = input[offset + index];
            unsigned char outputByte = inputByte ^ stream[index];
            block[index] = encrypt ? inputByte : outputByte;
            output[offset + index] = outputByte;
        }
        boot_ccmp_auth_block(schedule, mac, block, count);
        offset += count;
    }

    boot_ccmp_counter_block(schedule, nonce, 0, stream);
    for (unsigned index = 0; index < BootCcmpTag; ++index)
        tag[index] = mac[index] ^ stream[index];
    boot_wpa2_clear(mac, sizeof(mac));
    boot_wpa2_clear(stream, sizeof(stream));
    boot_wpa2_clear(block, sizeof(block));
}

static void boot_ccmp_clear(BootCcmpKey *key)
{
    boot_wpa2_clear(key, sizeof(*key));
}

/* The caller zeroes a slot before first use and serializes access. Active
   keys cannot be reinstalled. Clear the slot on teardown. Key 0 is used
   for pairwise protection without Extended Key ID. GTK slots are RX only.
   The initial Rx PN is the six low bytes of the authenticated GTK RSC. */
static int boot_ccmp_install(BootCcmpKey *key, const unsigned char *tk, unsigned keyId,
    int group, const unsigned char *station, const unsigned char *bssid, const unsigned char *initialRxPn)
{
    static const unsigned char emptyMac[BootCcmpMacBytes];
    if (!key || key->installed || !tk || !station || !bssid || keyId > 3 || (!group && keyId != 0) ||
        (station[0] & 1) || (bssid[0] & 1) ||
        boot_ccmp_equal(station, emptyMac, BootCcmpMacBytes) ||
        boot_ccmp_equal(bssid, emptyMac, BootCcmpMacBytes) ||
        boot_ccmp_equal(station, bssid, BootCcmpMacBytes))
        return 0;

    boot_wpa2_aes128_expand(tk, key->schedule);
    boot_ccmp_copy(key->station, station, sizeof(key->station));
    boot_ccmp_copy(key->bssid, bssid, sizeof(key->bssid));
    boot_wpa2_clear(key->txPn, sizeof(key->txPn));
    boot_wpa2_clear(key->rxPn, sizeof(key->rxPn));
    if (initialRxPn)
        boot_ccmp_copy(key->rxPn, initialRxPn, sizeof(key->rxPn));
    key->keyId = keyId;
    key->group = group != 0;
    key->installed = 1;
    return 1;
}

/* Non-QoS data with a 24-byte header. Reject fragments and Order so the
   caller can require exactly this header and a single replay domain. */
static int boot_ccmp_is_data(const unsigned char *frame, unsigned direction, int protectedFrame)
{
    return frame[0] == 0x08 &&
        (frame[1] & (0x87 | BootCcmpProtected)) == (direction | (protectedFrame ? BootCcmpProtected : 0)) &&
        (frame[22] & 15) == 0;
}

static void boot_ccmp_frame_fields(const unsigned char *header, const unsigned char *pn,
    unsigned char *nonce, unsigned char *aad)
{
    nonce[0] = 0; /* Non-QoS data priority */
    boot_ccmp_copy(nonce + 1, header + 10, BootCcmpMacBytes);
    for (unsigned index = 0; index < BootCcmpPnBytes; ++index)
        nonce[7 + index] = pn[BootCcmpPnBytes - 1 - index];

    aad[0] = header[0] & 0x8f;
    aad[1] = header[1] & 0xc7;
    boot_ccmp_copy(aad + 2, header + 4, 3 * BootCcmpMacBytes);
    aad[20] = header[22] & 15;
    aad[21] = 0;
}

/* Returns the protected MPDU length. Buffers can overlap and omit FCS. */
static unsigned boot_ccmp_protect(BootCcmpKey *key, const unsigned char *input,
    unsigned inputLength, unsigned char *output, unsigned capacity)
{
    if (!key || !key->installed || key->group || !input || !output || inputLength <= BootCcmpMacHeader ||
        inputLength > BootCcmpMacHeader + BootCcmpMaxPayload ||
        capacity < inputLength + BootCcmpHeader + BootCcmpTag ||
        !boot_ccmp_is_data(input, BootCcmpToDs, 0) ||
        !boot_ccmp_equal(input + 4, key->bssid, BootCcmpMacBytes) ||
        !boot_ccmp_equal(input + 10, key->station, BootCcmpMacBytes))
        return 0;

    unsigned char pn[BootCcmpPnBytes];
    boot_ccmp_copy(pn, key->txPn, sizeof(pn));
    unsigned index = 0;
    while (index < sizeof(pn) && ++pn[index] == 0)
        ++index;
    if (index == sizeof(pn))
        return 0;

    unsigned char header[BootCcmpMacHeader];
    unsigned char nonce[BootCcmpNonceBytes];
    unsigned char aad[BootCcmpAadBytes];
    unsigned char payload[BootCcmpMaxPayload];
    unsigned char tag[BootCcmpTag];
    unsigned length = inputLength - BootCcmpMacHeader;
    boot_ccmp_copy(header, input, sizeof(header));
    header[1] |= BootCcmpProtected;
    boot_ccmp_frame_fields(header, pn, nonce, aad);
    boot_ccmp_ccm(key->schedule, nonce, aad, sizeof(aad), input + sizeof(header), length, 1, payload, tag);
    boot_ccmp_copy(output, header, sizeof(header));
    unsigned char *iv = output + sizeof(header);
    iv[0] = pn[0];
    iv[1] = pn[1];
    iv[2] = 0;
    iv[3] = (unsigned char)(0x20 | (key->keyId << 6));
    boot_ccmp_copy(iv + 4, pn + 2, 4);
    boot_ccmp_copy(iv + BootCcmpHeader, payload, length);
    boot_ccmp_copy(iv + BootCcmpHeader + length, tag, sizeof(tag));
    boot_ccmp_copy(key->txPn, pn, sizeof(pn));
    return inputLength + BootCcmpHeader + BootCcmpTag;
}

static int boot_ccmp_after_pn(const unsigned char *pn, const unsigned char *previous)
{
    for (unsigned index = BootCcmpPnBytes; index != 0;)
    {
        --index;
        if (pn[index] != previous[index])
            return pn[index] > previous[index];
    }
    return 0;
}

/* Returns a plaintext MPDU length. Output and replay state are preserved
   on validation, replay, or authentication failure. Buffers can overlap. */
static unsigned boot_ccmp_unprotect(BootCcmpKey *key, const unsigned char *input,
    unsigned inputLength, unsigned char *output, unsigned capacity)
{
    enum { Overhead = BootCcmpHeader + BootCcmpTag };
    if (!key || !key->installed || !input || !output || inputLength <= BootCcmpMacHeader + Overhead ||
        inputLength > BootCcmpMacHeader + Overhead + BootCcmpMaxPayload || capacity < inputLength - Overhead ||
        !boot_ccmp_is_data(input, BootCcmpFromDs, 1) ||
        !boot_ccmp_equal(input + 10, key->bssid, BootCcmpMacBytes) ||
        (key->group ? !(input[4] & 1) : !boot_ccmp_equal(input + 4, key->station, BootCcmpMacBytes)))
        return 0;

    const unsigned char *iv = input + BootCcmpMacHeader;
    if (iv[2] != 0 || iv[3] != (0x20 | (key->keyId << 6)))
        return 0;
    unsigned char pn[BootCcmpPnBytes] = {iv[0], iv[1], iv[4], iv[5], iv[6], iv[7]};
    if (!boot_ccmp_after_pn(pn, key->rxPn))
        return 0;

    unsigned char header[BootCcmpMacHeader];
    unsigned char nonce[BootCcmpNonceBytes];
    unsigned char aad[BootCcmpAadBytes];
    unsigned char payload[BootCcmpMaxPayload];
    unsigned char tag[BootCcmpTag];
    unsigned length = inputLength - BootCcmpMacHeader - Overhead;
    const unsigned char *ciphertext = iv + BootCcmpHeader;
    boot_ccmp_copy(header, input, sizeof(header));
    boot_ccmp_frame_fields(header, pn, nonce, aad);
    boot_ccmp_ccm(key->schedule, nonce, aad, sizeof(aad), ciphertext, length, 0, payload, tag);
    int verified = boot_ccmp_equal(tag, ciphertext + length, sizeof(tag));
    if (verified)
    {
        header[1] &= (unsigned char)~BootCcmpProtected;
        boot_ccmp_copy(output, header, sizeof(header));
        boot_ccmp_copy(output + sizeof(header), payload, length);
        boot_ccmp_copy(key->rxPn, pn, sizeof(pn));
    }
    boot_wpa2_clear(payload, length);
    return verified ? inputLength - Overhead : 0;
}
