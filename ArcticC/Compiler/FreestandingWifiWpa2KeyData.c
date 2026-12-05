/*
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

/* AES bitslice routines are adapted from BearSSL src/symcipher/aes_ct.c
   and aes_ct_dec.c, revision 7bea48e5e850ab4cafbe68d3765cdaba13a86d6f.
   This module follows FreestandingWifiWpa2.c for the secure wipe helper. */

static void
boot_wpa2_aes_sbox(unsigned *q)
{
    /*
     * This S-box implementation is a straightforward translation of
     * the circuit described by Boyar and Peralta in "A new
     * combinational logic minimization technique with applications
     * to cryptology" (https://eprint.iacr.org/2009/191.pdf).
     *
     * Note that variables x* (input) and s* (output) are numbered
     * in "reverse" order (x0 is the high bit, x7 is the low bit).
     */

    unsigned x0, x1, x2, x3, x4, x5, x6, x7;
    unsigned y1, y2, y3, y4, y5, y6, y7, y8, y9;
    unsigned y10, y11, y12, y13, y14, y15, y16, y17, y18, y19;
    unsigned y20, y21;
    unsigned z0, z1, z2, z3, z4, z5, z6, z7, z8, z9;
    unsigned z10, z11, z12, z13, z14, z15, z16, z17;
    unsigned t0, t1, t2, t3, t4, t5, t6, t7, t8, t9;
    unsigned t10, t11, t12, t13, t14, t15, t16, t17, t18, t19;
    unsigned t20, t21, t22, t23, t24, t25, t26, t27, t28, t29;
    unsigned t30, t31, t32, t33, t34, t35, t36, t37, t38, t39;
    unsigned t40, t41, t42, t43, t44, t45, t46, t47, t48, t49;
    unsigned t50, t51, t52, t53, t54, t55, t56, t57, t58, t59;
    unsigned t60, t61, t62, t63, t64, t65, t66, t67;
    unsigned s0, s1, s2, s3, s4, s5, s6, s7;

    x0 = q[7];
    x1 = q[6];
    x2 = q[5];
    x3 = q[4];
    x4 = q[3];
    x5 = q[2];
    x6 = q[1];
    x7 = q[0];

    /*
     * Top linear transformation.
     */
    y14 = x3 ^ x5;
    y13 = x0 ^ x6;
    y9 = x0 ^ x3;
    y8 = x0 ^ x5;
    t0 = x1 ^ x2;
    y1 = t0 ^ x7;
    y4 = y1 ^ x3;
    y12 = y13 ^ y14;
    y2 = y1 ^ x0;
    y5 = y1 ^ x6;
    y3 = y5 ^ y8;
    t1 = x4 ^ y12;
    y15 = t1 ^ x5;
    y20 = t1 ^ x1;
    y6 = y15 ^ x7;
    y10 = y15 ^ t0;
    y11 = y20 ^ y9;
    y7 = x7 ^ y11;
    y17 = y10 ^ y11;
    y19 = y10 ^ y8;
    y16 = t0 ^ y11;
    y21 = y13 ^ y16;
    y18 = x0 ^ y16;

    /*
     * Non-linear section.
     */
    t2 = y12 & y15;
    t3 = y3 & y6;
    t4 = t3 ^ t2;
    t5 = y4 & x7;
    t6 = t5 ^ t2;
    t7 = y13 & y16;
    t8 = y5 & y1;
    t9 = t8 ^ t7;
    t10 = y2 & y7;
    t11 = t10 ^ t7;
    t12 = y9 & y11;
    t13 = y14 & y17;
    t14 = t13 ^ t12;
    t15 = y8 & y10;
    t16 = t15 ^ t12;
    t17 = t4 ^ t14;
    t18 = t6 ^ t16;
    t19 = t9 ^ t14;
    t20 = t11 ^ t16;
    t21 = t17 ^ y20;
    t22 = t18 ^ y19;
    t23 = t19 ^ y21;
    t24 = t20 ^ y18;

    t25 = t21 ^ t22;
    t26 = t21 & t23;
    t27 = t24 ^ t26;
    t28 = t25 & t27;
    t29 = t28 ^ t22;
    t30 = t23 ^ t24;
    t31 = t22 ^ t26;
    t32 = t31 & t30;
    t33 = t32 ^ t24;
    t34 = t23 ^ t33;
    t35 = t27 ^ t33;
    t36 = t24 & t35;
    t37 = t36 ^ t34;
    t38 = t27 ^ t36;
    t39 = t29 & t38;
    t40 = t25 ^ t39;

    t41 = t40 ^ t37;
    t42 = t29 ^ t33;
    t43 = t29 ^ t40;
    t44 = t33 ^ t37;
    t45 = t42 ^ t41;
    z0 = t44 & y15;
    z1 = t37 & y6;
    z2 = t33 & x7;
    z3 = t43 & y16;
    z4 = t40 & y1;
    z5 = t29 & y7;
    z6 = t42 & y11;
    z7 = t45 & y17;
    z8 = t41 & y10;
    z9 = t44 & y12;
    z10 = t37 & y3;
    z11 = t33 & y4;
    z12 = t43 & y13;
    z13 = t40 & y5;
    z14 = t29 & y2;
    z15 = t42 & y9;
    z16 = t45 & y14;
    z17 = t41 & y8;

    /*
     * Bottom linear transformation.
     */
    t46 = z15 ^ z16;
    t47 = z10 ^ z11;
    t48 = z5 ^ z13;
    t49 = z9 ^ z10;
    t50 = z2 ^ z12;
    t51 = z2 ^ z5;
    t52 = z7 ^ z8;
    t53 = z0 ^ z3;
    t54 = z6 ^ z7;
    t55 = z16 ^ z17;
    t56 = z12 ^ t48;
    t57 = t50 ^ t53;
    t58 = z4 ^ t46;
    t59 = z3 ^ t54;
    t60 = t46 ^ t57;
    t61 = z14 ^ t57;
    t62 = t52 ^ t58;
    t63 = t49 ^ t58;
    t64 = z4 ^ t59;
    t65 = t61 ^ t62;
    t66 = z1 ^ t63;
    s0 = t59 ^ t63;
    s6 = t56 ^ ~t62;
    s7 = t48 ^ ~t60;
    t67 = t64 ^ t65;
    s3 = t53 ^ t66;
    s4 = t51 ^ t66;
    s5 = t47 ^ t65;
    s1 = t64 ^ ~s3;
    s2 = t55 ^ ~t67;

    q[7] = s0;
    q[6] = s1;
    q[5] = s2;
    q[4] = s3;
    q[3] = s4;
    q[2] = s5;
    q[1] = s6;
    q[0] = s7;
}

static void
boot_wpa2_aes_ortho(unsigned *q)
{
#define BOOT_WPA2_AES_SWAPN(cl, ch, s, x, y)   do { \
        unsigned a, b; \
        a = (x); \
        b = (y); \
        (x) = (a & (unsigned)cl) | ((b & (unsigned)cl) << (s)); \
        (y) = ((a & (unsigned)ch) >> (s)) | (b & (unsigned)ch); \
    } while (0)

#define BOOT_WPA2_AES_SWAP2(x, y)   BOOT_WPA2_AES_SWAPN(0x55555555, 0xAAAAAAAA, 1, x, y)
#define BOOT_WPA2_AES_SWAP4(x, y)   BOOT_WPA2_AES_SWAPN(0x33333333, 0xCCCCCCCC, 2, x, y)
#define BOOT_WPA2_AES_SWAP8(x, y)   BOOT_WPA2_AES_SWAPN(0x0F0F0F0F, 0xF0F0F0F0, 4, x, y)

    BOOT_WPA2_AES_SWAP2(q[0], q[1]);
    BOOT_WPA2_AES_SWAP2(q[2], q[3]);
    BOOT_WPA2_AES_SWAP2(q[4], q[5]);
    BOOT_WPA2_AES_SWAP2(q[6], q[7]);

    BOOT_WPA2_AES_SWAP4(q[0], q[2]);
    BOOT_WPA2_AES_SWAP4(q[1], q[3]);
    BOOT_WPA2_AES_SWAP4(q[4], q[6]);
    BOOT_WPA2_AES_SWAP4(q[5], q[7]);

    BOOT_WPA2_AES_SWAP8(q[0], q[4]);
    BOOT_WPA2_AES_SWAP8(q[1], q[5]);
    BOOT_WPA2_AES_SWAP8(q[2], q[6]);
    BOOT_WPA2_AES_SWAP8(q[3], q[7]);

#undef BOOT_WPA2_AES_SWAP8
#undef BOOT_WPA2_AES_SWAP4
#undef BOOT_WPA2_AES_SWAP2
#undef BOOT_WPA2_AES_SWAPN
}

static void
boot_wpa2_aes_inverse_sbox(unsigned *q)
{
    /*
     * AES S-box is:
     *   S(x) = A(I(x)) ^ 0x63
     * where I() is inversion in GF(256), and A() is a linear
     * transform (0 is formally defined to be its own inverse).
     * Since inversion is an involution, the inverse S-box can be
     * computed from the S-box as:
     *   iS(x) = B(S(B(x ^ 0x63)) ^ 0x63)
     * where B() is the inverse of A(). Indeed, for any y in GF(256):
     *   iS(S(y)) = B(A(I(B(A(I(y)) ^ 0x63 ^ 0x63))) ^ 0x63 ^ 0x63) = y
     *
     * Note: we reuse the implementation of the forward S-box,
     * instead of duplicating it here, so that total code size is
     * lower. By merging the B() transforms into the S-box circuit
     * we could make faster CBC decryption, but CBC decryption is
     * already quite faster than CBC encryption because we can
     * process two blocks in parallel.
     */
    unsigned q0, q1, q2, q3, q4, q5, q6, q7;

    q0 = ~q[0];
    q1 = ~q[1];
    q2 = q[2];
    q3 = q[3];
    q4 = q[4];
    q5 = ~q[5];
    q6 = ~q[6];
    q7 = q[7];
    q[7] = q1 ^ q4 ^ q6;
    q[6] = q0 ^ q3 ^ q5;
    q[5] = q7 ^ q2 ^ q4;
    q[4] = q6 ^ q1 ^ q3;
    q[3] = q5 ^ q0 ^ q2;
    q[2] = q4 ^ q7 ^ q1;
    q[1] = q3 ^ q6 ^ q0;
    q[0] = q2 ^ q5 ^ q7;

    boot_wpa2_aes_sbox(q);

    q0 = ~q[0];
    q1 = ~q[1];
    q2 = q[2];
    q3 = q[3];
    q4 = q[4];
    q5 = ~q[5];
    q6 = ~q[6];
    q7 = q[7];
    q[7] = q1 ^ q4 ^ q6;
    q[6] = q0 ^ q3 ^ q5;
    q[5] = q7 ^ q2 ^ q4;
    q[4] = q6 ^ q1 ^ q3;
    q[3] = q5 ^ q0 ^ q2;
    q[2] = q4 ^ q7 ^ q1;
    q[1] = q3 ^ q6 ^ q0;
    q[0] = q2 ^ q5 ^ q7;
}

static void
boot_wpa2_aes_add_round_key(unsigned *q, const unsigned *sk)
{
    int i;

    for (i = 0; i < 8; i ++) {
        q[i] ^= sk[i];
    }
}

static void
boot_wpa2_aes_inverse_shift_rows(unsigned *q)
{
    int i;

    for (i = 0; i < 8; i ++) {
        unsigned x;

        x = q[i];
        q[i] = (x & 0x000000FF)
            | ((x & 0x00003F00) << 2) | ((x & 0x0000C000) >> 6)
            | ((x & 0x000F0000) << 4) | ((x & 0x00F00000) >> 4)
            | ((x & 0x03000000) << 6) | ((x & 0xFC000000) >> 2);
    }
}

static inline unsigned
boot_wpa2_aes_rotate16(unsigned x)
{
    return (x << 16) | (x >> 16);
}

static void
boot_wpa2_aes_inverse_mix_columns(unsigned *q)
{
    unsigned q0, q1, q2, q3, q4, q5, q6, q7;
    unsigned r0, r1, r2, r3, r4, r5, r6, r7;

    q0 = q[0];
    q1 = q[1];
    q2 = q[2];
    q3 = q[3];
    q4 = q[4];
    q5 = q[5];
    q6 = q[6];
    q7 = q[7];
    r0 = (q0 >> 8) | (q0 << 24);
    r1 = (q1 >> 8) | (q1 << 24);
    r2 = (q2 >> 8) | (q2 << 24);
    r3 = (q3 >> 8) | (q3 << 24);
    r4 = (q4 >> 8) | (q4 << 24);
    r5 = (q5 >> 8) | (q5 << 24);
    r6 = (q6 >> 8) | (q6 << 24);
    r7 = (q7 >> 8) | (q7 << 24);

    q[0] = q5 ^ q6 ^ q7 ^ r0 ^ r5 ^ r7 ^ boot_wpa2_aes_rotate16(q0 ^ q5 ^ q6 ^ r0 ^ r5);
    q[1] = q0 ^ q5 ^ r0 ^ r1 ^ r5 ^ r6 ^ r7 ^ boot_wpa2_aes_rotate16(q1 ^ q5 ^ q7 ^ r1 ^ r5 ^ r6);
    q[2] = q0 ^ q1 ^ q6 ^ r1 ^ r2 ^ r6 ^ r7 ^ boot_wpa2_aes_rotate16(q0 ^ q2 ^ q6 ^ r2 ^ r6 ^ r7);
    q[3] = q0 ^ q1 ^ q2 ^ q5 ^ q6 ^ r0 ^ r2 ^ r3 ^ r5 ^ boot_wpa2_aes_rotate16(q0 ^ q1 ^ q3 ^ q5 ^ q6 ^ q7 ^ r0 ^ r3 ^ r5 ^ r7);
    q[4] = q1 ^ q2 ^ q3 ^ q5 ^ r1 ^ r3 ^ r4 ^ r5 ^ r6 ^ r7 ^ boot_wpa2_aes_rotate16(q1 ^ q2 ^ q4 ^ q5 ^ q7 ^ r1 ^ r4 ^ r5 ^ r6);
    q[5] = q2 ^ q3 ^ q4 ^ q6 ^ r2 ^ r4 ^ r5 ^ r6 ^ r7 ^ boot_wpa2_aes_rotate16(q2 ^ q3 ^ q5 ^ q6 ^ r2 ^ r5 ^ r6 ^ r7);
    q[6] = q3 ^ q4 ^ q5 ^ q7 ^ r3 ^ r5 ^ r6 ^ r7 ^ boot_wpa2_aes_rotate16(q3 ^ q4 ^ q6 ^ q7 ^ r3 ^ r6 ^ r7);
    q[7] = q4 ^ q5 ^ q6 ^ r4 ^ r6 ^ r7 ^ boot_wpa2_aes_rotate16(q4 ^ q5 ^ q7 ^ r4 ^ r7);
}

static void
boot_wpa2_aes_decrypt_rounds(unsigned num_rounds,
    const unsigned *skey, unsigned *q)
{
    unsigned u;

    boot_wpa2_aes_add_round_key(q, skey + (num_rounds << 3));
    for (u = num_rounds - 1; u > 0; u --) {
        boot_wpa2_aes_inverse_shift_rows(q);
        boot_wpa2_aes_inverse_sbox(q);
        boot_wpa2_aes_add_round_key(q, skey + (u << 3));
        boot_wpa2_aes_inverse_mix_columns(q);
    }
    boot_wpa2_aes_inverse_shift_rows(q);
    boot_wpa2_aes_inverse_sbox(q);
    boot_wpa2_aes_add_round_key(q, skey);
}

enum
{
    BootWpa2KekBytes = 16,
    BootWpa2GtkBytes = 16,
    BootWpa2MaxWrappedKeyDataBytes = 2048,
    BootWpa2MaxKeyDataBytes = BootWpa2MaxWrappedKeyDataBytes - 8,
    BootWpa2Aes128Rounds = 10,
    BootWpa2Aes128ScheduleWords = 8 * (BootWpa2Aes128Rounds + 1),
};

typedef struct BootWpa2Gtk
{
    unsigned index;
    unsigned char key[BootWpa2GtkBytes];
} BootWpa2Gtk;

static unsigned boot_wpa2_aes_read_le32(const unsigned char *value)
{
    return (unsigned)value[0] | (unsigned)value[1] << 8 |
        (unsigned)value[2] << 16 | (unsigned)value[3] << 24;
}

static unsigned boot_wpa2_aes_sub_word(unsigned word)
{
    unsigned slice[8];
    for (unsigned index = 0; index < 8; ++index)
        slice[index] = word;
    boot_wpa2_aes_ortho(slice);
    boot_wpa2_aes_sbox(slice);
    boot_wpa2_aes_ortho(slice);
    unsigned substituted = slice[0];
    boot_wpa2_clear(slice, sizeof(slice));
    return substituted;
}

static void boot_wpa2_aes128_expand(const unsigned char *key, unsigned *schedule)
{
    static const unsigned char roundConstants[] =
        {0x01, 0x02, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80, 0x1b, 0x36};
    unsigned words[4];
    for (unsigned index = 0; index < 4; ++index)
        words[index] = boot_wpa2_aes_read_le32(key + 4 * index);
    for (unsigned round = 0; ; ++round)
    {
        unsigned *keySlice = schedule + 8 * round;
        for (unsigned index = 0; index < 4; ++index)
        {
            keySlice[2 * index] = words[index];
            keySlice[2 * index + 1] = words[index];
        }
        boot_wpa2_aes_ortho(keySlice);
        if (round == BootWpa2Aes128Rounds)
            break;
        unsigned rotated = (words[3] << 24) | (words[3] >> 8);
        words[0] ^= boot_wpa2_aes_sub_word(rotated) ^ roundConstants[round];
        for (unsigned index = 1; index < 4; ++index)
            words[index] ^= words[index - 1];
    }
    boot_wpa2_clear(words, sizeof(words));
}

static void boot_wpa2_aes128_decrypt(const unsigned *schedule, unsigned char *block)
{
    unsigned slice[8] = {0};
    for (unsigned index = 0; index < 4; ++index)
        slice[2 * index] = boot_wpa2_aes_read_le32(block + 4 * index);
    boot_wpa2_aes_ortho(slice);
    boot_wpa2_aes_decrypt_rounds(BootWpa2Aes128Rounds, schedule, slice);
    boot_wpa2_aes_ortho(slice);
    for (unsigned index = 0; index < 4; ++index)
        for (unsigned byte = 0; byte < 4; ++byte)
            block[4 * index + byte] = (unsigned char)(slice[2 * index] >> (8 * byte));
    boot_wpa2_clear(slice, sizeof(slice));
}

/* RFC 3394 section 2.2.2, with AES-128 and the default integrity value.
   Call after authenticating the EAPOL-Key MIC; plain is written only on success. */
static unsigned boot_wpa2_unwrap_key_data(const unsigned char kek[BootWpa2KekBytes],
    const unsigned char *wrapped, unsigned wrappedLength, unsigned char *plain, unsigned capacity)
{
    enum { WordBytes = 8, Passes = 6 };
    if (!kek || !wrapped || !plain || wrappedLength < 3 * WordBytes ||
        wrappedLength > BootWpa2MaxWrappedKeyDataBytes || wrappedLength % WordBytes != 0 ||
        capacity < wrappedLength - WordBytes)
        return 0;

    unsigned plainLength = wrappedLength - WordBytes;
    unsigned wordCount = plainLength / WordBytes;
    unsigned schedule[BootWpa2Aes128ScheduleWords];
    unsigned char data[BootWpa2MaxKeyDataBytes];
    unsigned char block[2 * WordBytes];
    boot_wpa2_aes128_expand(kek, schedule);
    for (unsigned byte = 0; byte < WordBytes; ++byte)
        block[byte] = wrapped[byte];
    for (unsigned byte = 0; byte < plainLength; ++byte)
        data[byte] = wrapped[WordBytes + byte];

    for (unsigned pass = Passes; pass != 0; --pass)
    {
        for (unsigned word = wordCount; word != 0; --word)
        {
            unsigned counter = wordCount * (pass - 1) + word;
            unsigned offset = WordBytes * (word - 1);
            for (unsigned byte = 0; byte < sizeof(counter); ++byte)
                block[WordBytes - 1 - byte] ^= (unsigned char)(counter >> (8 * byte));
            for (unsigned byte = 0; byte < WordBytes; ++byte)
                block[WordBytes + byte] = data[offset + byte];
            boot_wpa2_aes128_decrypt(schedule, block);
            for (unsigned byte = 0; byte < WordBytes; ++byte)
                data[offset + byte] = block[WordBytes + byte];
        }
    }

    unsigned mismatch = 0;
    for (unsigned byte = 0; byte < WordBytes; ++byte)
        mismatch |= block[byte] ^ 0xa6;
    if (!mismatch)
        for (unsigned byte = 0; byte < plainLength; ++byte)
            plain[byte] = data[byte];
    boot_wpa2_clear(block, sizeof(block));
    boot_wpa2_clear(schedule, sizeof(schedule));
    boot_wpa2_clear(data, plainLength);
    return mismatch ? 0 : plainLength;
}

/* Parse a single CCMP group key from verified, unwrapped RSN key data.
   The key data may end with a 0xdd byte followed by zero padding. */
static int boot_wpa2_find_gtk(const unsigned char *plain, unsigned length, BootWpa2Gtk *gtk)
{
    if (!plain || !gtk || length > BootWpa2MaxKeyDataBytes)
        return 0;
    const unsigned char *groupKey = 0;
    unsigned index = 0;
    while (length != 0)
    {
        if (plain[0] == 0xdd && (length == 1 || plain[1] == 0))
        {
            for (unsigned byte = 1; byte < length; ++byte)
                if (plain[byte] != 0)
                    return 0;
            break;
        }
        if (length < 2 || plain[1] > length - 2)
            return 0;
        unsigned size = plain[1];
        const unsigned char *data = plain + 2;
        if (plain[0] == 0xdd && size >= 4 &&
            data[0] == 0x00 && data[1] == 0x0f && data[2] == 0xac && data[3] == 1)
        {
            if (groupKey || size != 6 + BootWpa2GtkBytes || (data[4] & 0xf8) != 0 || data[5] != 0)
                return 0;
            index = data[4] & 3;
            groupKey = data + 6;
        }
        plain += size + 2;
        length -= size + 2;
    }
    if (!groupKey)
        return 0;
    gtk->index = index;
    for (unsigned byte = 0; byte < BootWpa2GtkBytes; ++byte)
        gtk->key[byte] = groupKey[byte];
    return 1;
}
