/* The SHA-1 compression routine is adapted from BearSSL's src/hash/sha1.c,
   revision 7bea48e5e850ab4cafbe68d3765cdaba13a86d6f.

   Copyright (c) 2016 Thomas Pornin <pornin@bolet.org>

   Permission is hereby granted, free of charge, to any person obtaining
   a copy of this software and associated documentation files (the
   "Software"), to deal in the Software without restriction, including
   without limitation the rights to use, copy, modify, merge, publish,
   distribute, sublicense, and/or sell copies of the Software, and to
   permit persons to whom the Software is furnished to do so, subject to
   the following conditions:

   The above copyright notice and this permission notice shall be
   included in all copies or substantial portions of the Software.

   THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
   EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
   MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
   NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS
   BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN
   ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
   CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
   SOFTWARE.
*/

enum
{
    BootWpa2PmkBytes = 32,
    BootWpa2Sha1Bytes = 20,
    BootWpa2Sha1BlockBytes = 64,
    BootWpa2MaxSsidBytes = 32,
    BootWpa2Iterations = 4096,
};

_Static_assert(sizeof(unsigned) == 4, "WPA2 SHA-1 requires a 32-bit unsigned word");

typedef struct BootWpa2Hmac
{
    unsigned inner[5];
    unsigned outer[5];
} BootWpa2Hmac;

static void boot_wpa2_clear(void *buffer, unsigned length)
{
    volatile unsigned char *bytes = buffer;
    for (unsigned index = 0; index < length; ++index)
        bytes[index] = 0;
}

static unsigned boot_wpa2_read_be32(const unsigned char *bytes)
{
    return (unsigned)bytes[0] << 24 | (unsigned)bytes[1] << 16 |
        (unsigned)bytes[2] << 8 | bytes[3];
}

static void boot_wpa2_write_be32(unsigned char *bytes, unsigned value)
{
    bytes[0] = (unsigned char)(value >> 24);
    bytes[1] = (unsigned char)(value >> 16);
    bytes[2] = (unsigned char)(value >> 8);
    bytes[3] = (unsigned char)value;
}

static unsigned boot_wpa2_rotate_left(unsigned value, unsigned bits)
{
    return (value << bits) | (value >> (32 - bits));
}

static const unsigned bootWpa2Sha1Initial[5] =
{
    0x67452301u, 0xefcdab89u, 0x98badcfeu, 0x10325476u, 0xc3d2e1f0u,
};

static void boot_wpa2_sha1_compress(const unsigned char *block, unsigned *state)
{
    static const unsigned constants[] = { 0x5a827999u, 0x6ed9eba1u, 0x8f1bbcdcu, 0xca62c1d6u };
    unsigned words[80];
    for (unsigned index = 0; index < 16; ++index)
        words[index] = boot_wpa2_read_be32(block + 4 * index);
    for (unsigned index = 16; index < 80; ++index)
        words[index] = boot_wpa2_rotate_left(
            words[index - 3] ^ words[index - 8] ^ words[index - 14] ^ words[index - 16], 1);

    unsigned a = state[0];
    unsigned b = state[1];
    unsigned c = state[2];
    unsigned d = state[3];
    unsigned e = state[4];
    for (unsigned round = 0; round < 80; ++round)
    {
        unsigned function;
        if (round < 20)
            function = ((c ^ d) & b) ^ d;
        else if (round >= 40 && round < 60)
            function = (d & c) | ((d | c) & b);
        else
            function = b ^ c ^ d;
        unsigned next = boot_wpa2_rotate_left(a, 5) + function + e + constants[round / 20] + words[round];
        e = d;
        d = c;
        c = boot_wpa2_rotate_left(b, 30);
        b = a;
        a = next;
    }

    state[0] += a;
    state[1] += b;
    state[2] += c;
    state[3] += d;
    state[4] += e;
    boot_wpa2_clear(words, sizeof(words));
}

static void boot_wpa2_hmac_prepare(BootWpa2Hmac *hmac, const unsigned char *key, unsigned length)
{
    unsigned char block[BootWpa2Sha1BlockBytes];
    for (unsigned index = 0; index < 5; ++index)
    {
        hmac->inner[index] = bootWpa2Sha1Initial[index];
        hmac->outer[index] = bootWpa2Sha1Initial[index];
    }
    for (unsigned index = 0; index < sizeof(block); ++index)
        block[index] = (index < length ? key[index] : 0) ^ 0x36;
    boot_wpa2_sha1_compress(block, hmac->inner);
    for (unsigned index = 0; index < sizeof(block); ++index)
        block[index] ^= 0x36 ^ 0x5c;
    boot_wpa2_sha1_compress(block, hmac->outer);
    boot_wpa2_clear(block, sizeof(block));
}

/* Finish SHA-1 after the HMAC key block. The callers bound the input length
   well below the limit of the 32-bit bit count. */
static void boot_wpa2_sha1_finish(const unsigned initial[5], const unsigned char *message,
    unsigned length, unsigned char digest[BootWpa2Sha1Bytes])
{
    unsigned char block[BootWpa2Sha1BlockBytes];
    unsigned state[5];
    for (unsigned index = 0; index < 5; ++index)
        state[index] = initial[index];
    unsigned bitLength = (BootWpa2Sha1BlockBytes + length) * 8;
    while (length >= sizeof(block))
    {
        boot_wpa2_sha1_compress(message, state);
        message += sizeof(block);
        length -= sizeof(block);
    }

    for (unsigned index = 0; index < sizeof(block); ++index)
        block[index] = 0;
    for (unsigned index = 0; index < length; ++index)
        block[index] = message[index];
    block[length] = 0x80;
    if (length >= sizeof(block) - 8)
    {
        boot_wpa2_sha1_compress(block, state);
        boot_wpa2_clear(block, sizeof(block));
    }
    boot_wpa2_write_be32(block + 60, bitLength);
    boot_wpa2_sha1_compress(block, state);
    for (unsigned index = 0; index < 5; ++index)
        boot_wpa2_write_be32(digest + 4 * index, state[index]);
    boot_wpa2_clear(block, sizeof(block));
    boot_wpa2_clear(state, sizeof(state));
}

static void boot_wpa2_hmac(const BootWpa2Hmac *hmac, const unsigned char *message,
    unsigned length, unsigned char digest[BootWpa2Sha1Bytes])
{
    unsigned char inner[BootWpa2Sha1Bytes];
    boot_wpa2_sha1_finish(hmac->inner, message, length, inner);
    boot_wpa2_sha1_finish(hmac->outer, inner, sizeof(inner), digest);
    boot_wpa2_clear(inner, sizeof(inner));
}

static unsigned boot_wpa2_hex_nibble(unsigned char byte)
{
    unsigned digit = (unsigned)(byte - '0');
    if (digit <= 9)
        return digit;
    digit = (unsigned)((byte | 32) - 'a');
    return digit <= 5 ? digit + 10 : 16;
}

static int boot_wpa2_decode_psk(const unsigned char *hex, unsigned char pmk[BootWpa2PmkBytes])
{
    unsigned char decoded[BootWpa2PmkBytes];
    unsigned invalid = 0;
    for (unsigned index = 0; index < sizeof(decoded); ++index)
    {
        unsigned high = boot_wpa2_hex_nibble(hex[2 * index]);
        unsigned low = boot_wpa2_hex_nibble(hex[2 * index + 1]);
        invalid |= (high | low) >> 4;
        decoded[index] = (unsigned char)((high << 4) | low);
    }
    if (!invalid)
    {
        for (unsigned index = 0; index < sizeof(decoded); ++index)
            pmk[index] = decoded[index];
    }
    boot_wpa2_clear(decoded, sizeof(decoded));
    return !invalid;
}

/* A PSK is 64 hex digits or a passphrase of 8 to 63 printable ASCII bytes.
   The salt is the original SSID bytes, including any embedded zero. The
   caller owns the credential and must clear the returned PMK after use. */
static int boot_wpa2_derive_pmk(const unsigned char *credential, unsigned credentialLength,
    const unsigned char *ssid, unsigned ssidLength, unsigned char pmk[BootWpa2PmkBytes])
{
    if (credential == 0 || ssid == 0 || pmk == 0 ||
        ssidLength == 0 || ssidLength > BootWpa2MaxSsidBytes ||
        credentialLength < 8 || credentialLength > 64)
        return 0;
    if (credentialLength == 64)
        return boot_wpa2_decode_psk(credential, pmk);
    for (unsigned index = 0; index < credentialLength; ++index)
    {
        if (credential[index] < 32 || credential[index] > 126)
            return 0;
    }

    BootWpa2Hmac hmac;
    boot_wpa2_hmac_prepare(&hmac, credential, credentialLength);
    unsigned char salt[BootWpa2MaxSsidBytes + 4];
    for (unsigned index = 0; index < ssidLength; ++index)
        salt[index] = ssid[index];

    for (unsigned offset = 0; offset < BootWpa2PmkBytes; offset += BootWpa2Sha1Bytes)
    {
        unsigned char digest[BootWpa2Sha1Bytes];
        unsigned char block[BootWpa2Sha1Bytes];
        boot_wpa2_write_be32(salt + ssidLength, offset / BootWpa2Sha1Bytes + 1);
        boot_wpa2_hmac(&hmac, salt, ssidLength + 4, digest);
        for (unsigned index = 0; index < sizeof(block); ++index)
            block[index] = digest[index];
        for (unsigned iteration = 1; iteration < BootWpa2Iterations; ++iteration)
        {
            boot_wpa2_hmac(&hmac, digest, sizeof(digest), digest);
            for (unsigned index = 0; index < sizeof(block); ++index)
                block[index] ^= digest[index];
        }
        for (unsigned index = 0; index < sizeof(block) && offset + index < BootWpa2PmkBytes; ++index)
            pmk[offset + index] = block[index];
        boot_wpa2_clear(digest, sizeof(digest));
        boot_wpa2_clear(block, sizeof(block));
    }
    boot_wpa2_clear(&hmac, sizeof(hmac));
    return 1;
}
