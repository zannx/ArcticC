/*
 * BearSSL 0.6 client sources, used unchanged in the freestanding kernel.
 * The flat kernel build uses a single translation unit: scope the upstream
 * files' colliding private names and contain their preprocessor macros.
 */
#include <stddef.h>
#include <stdint.h>

#if !defined(__GNUC__) || !defined(__i386__)
#error The ArcticC BearSSL adapter expects a freestanding i386 GCC build.
#endif

/* Entropy is supplied by the kernel transport; disable hosted backends. */
#define BR_USE_URANDOM 0
#define BR_USE_WIN32_RAND 0
#define BR_USE_UNIX_TIME 0
#define BR_USE_WIN32_TIME 0
#define BR_RDRAND 0
#define BR_SSE2 0
#define BR_AES_X86NI 0
#define BR_POWER8 0
#define BR_INT128 0
#define BR_UMUL128 0

/* Carry the upstream notice in every generated kernel using these sources. */
__asm__(".incbin \"BearSSL-LICENSE.txt\"");

static void *bearssl_memcpy(void *destination, const void *source, size_t count)
{
    unsigned char *out = destination;
    const unsigned char *in = source;
    for (size_t index = 0; index < count; ++index)
        out[index] = in[index];
    return destination;
}

static void *bearssl_memmove(void *destination, const void *source, size_t count)
{
    if ((uintptr_t)destination <= (uintptr_t)source)
        return bearssl_memcpy(destination, source, count);
    unsigned char *out = destination;
    const unsigned char *in = source;
    while (count != 0)
    {
        --count;
        out[count] = in[count];
    }
    return destination;
}

static void *bearssl_memset(void *destination, int value, size_t count)
{
    unsigned char *out = destination;
    for (size_t index = 0; index < count; ++index)
        out[index] = (unsigned char)value;
    return destination;
}

static int bearssl_memcmp(const void *left, const void *right, size_t count)
{
    const unsigned char *a = left;
    const unsigned char *b = right;
    for (size_t index = 0; index < count; ++index)
    {
        if (a[index] != b[index])
            return (int)a[index] - (int)b[index];
    }
    return 0;
}

static size_t bearssl_strlen(const char *text)
{
    const char *end = text;
    while (*end)
        ++end;
    return (size_t)(end - text);
}

#define memcpy bearssl_memcpy
#define memmove bearssl_memmove
#define memset bearssl_memset
#define memcmp bearssl_memcmp
#define strlen bearssl_strlen

#include "inner.h"

#include "ccopy.c"

#include "dec32be.c"

#include "dec64be.c"

#include "enc32be.c"

#include "enc64be.c"

#include "ec_prime_i31.c"
#undef ENDCODE
#undef I31_LEN
#undef MADD
#undef MINV
#undef MMUL
#undef MSET
#undef MSUB
#undef MTZ
#undef P1x
#undef P1y
#undef P1z
#undef P2x
#undef P2y
#undef P2z
#undef Px
#undef Py
#undef Pz
#undef t1
#undef t10
#undef t2
#undef t3
#undef t4
#undef t5
#undef t6
#undef t7
#undef t8
#undef t9

#include "ec_secp256r1.c"

#include "ec_secp384r1.c"

#include "ec_secp521r1.c"

#include "ecdsa_atr.c"

#include "ecdsa_i31_bits.c"

#include "ecdsa_i31_vrfy_asn1.c"
#undef FIELD_LEN

#include "ecdsa_i31_vrfy_raw.c"
#undef I31_LEN
#undef POINT_LEN

#include "ghash_ctmul32.c"
#undef RMS

#include "multihash.c"

#define K bearssl_sha2big_K
#include "sha2big.c"
#undef BSG5_0
#undef BSG5_1
#undef CH
#undef K
#undef MAJ
#undef ROTR
#undef SHA2BIG_STEP
#undef SSG5_0
#undef SSG5_1

#define K bearssl_sha2small_K
#include "sha2small.c"
#undef BSG2_0
#undef BSG2_1
#undef CH
#undef K
#undef MAJ
#undef ROTR
#undef SHA2_MEXP1
#undef SHA2_MEXP2
#undef SHA2_STEP
#undef SHA2_STEP1
#undef SHA2_STEP2
#undef SHA2_STEPn
#undef SSG2_0
#undef SSG2_1

#include "i31_add.c"

#include "i31_bitlen.c"

#include "i31_decmod.c"

#include "i31_decode.c"

#include "i31_encode.c"

#include "i31_fmont.c"

#include "i31_iszero.c"

#include "i31_modpow.c"

#include "i31_modpow2.c"

#include "i31_montmul.c"

#include "i31_muladd.c"

#include "i31_ninv31.c"

#include "i31_rshift.c"

#include "i31_sub.c"

#include "i31_tmont.c"

#include "i32_div32.c"

#include "hmac.c"

#include "hmac_drbg.c"

#include "sysrng.c"
#undef BR_ENABLE_INTRINSICS

#include "rsa_i31_pkcs1_vrfy.c"

#include "rsa_i31_pub.c"
#undef TLEN

#include "rsa_pkcs1_sig_unpad.c"

#include "prf.c"

#include "prf_sha256.c"

#include "ssl_client.c"

#include "ssl_engine.c"
#undef BR_USE_URANDOM
#undef BR_USE_WIN32_RAND
#undef MAX_IN_OVERHEAD
#undef MAX_OUT_OVERHEAD

#define t0_caddr bearssl_ssl_hs_client_t0_caddr
#define t0_codeblock bearssl_ssl_hs_client_t0_codeblock
#define t0_context bearssl_ssl_hs_client_t0_context
#define t0_datablock bearssl_ssl_hs_client_t0_datablock
#define t0_enter bearssl_ssl_hs_client_t0_enter
#define t0_parse7E_signed bearssl_ssl_hs_client_t0_parse7E_signed
#define t0_parse7E_unsigned bearssl_ssl_hs_client_t0_parse7E_unsigned
#include "ssl_hs_client.c"
#undef CTX
#undef ENG
#undef T0_CO
#undef T0_DEFENTRY
#undef T0_ENTER
#undef T0_FBYTE
#undef T0_INT1
#undef T0_INT2
#undef T0_INT3
#undef T0_INT4
#undef T0_INT5
#undef T0_INTERPRETED
#undef T0_LOCAL
#undef T0_NEXT
#undef T0_NROT
#undef T0_PEEK
#undef T0_PEEKi
#undef T0_PICK
#undef T0_POP
#undef T0_POPi
#undef T0_PUSH
#undef T0_PUSHi
#undef T0_RET
#undef T0_ROLL
#undef T0_ROT
#undef T0_RPOP
#undef T0_RPOPi
#undef T0_RPUSH
#undef T0_RPUSHi
#undef T0_SBYTE
#undef T0_SWAP
#undef T0_VBYTE
#undef t0_caddr
#undef t0_codeblock
#undef t0_context
#undef t0_datablock
#undef t0_enter
#undef t0_parse7E_signed
#undef t0_parse7E_unsigned

#include "ssl_rec_gcm.c"

#include "aes_ct.c"
#undef SWAP2
#undef SWAP4
#undef SWAP8
#undef SWAPN

#include "aes_ct_ctr.c"

#include "aes_ct_enc.c"

#define t0_caddr bearssl_x509_decoder_t0_caddr
#define t0_codeblock bearssl_x509_decoder_t0_codeblock
#define t0_context bearssl_x509_decoder_t0_context
#define t0_datablock bearssl_x509_decoder_t0_datablock
#define t0_enter bearssl_x509_decoder_t0_enter
#define t0_parse7E_signed bearssl_x509_decoder_t0_parse7E_signed
#define t0_parse7E_unsigned bearssl_x509_decoder_t0_parse7E_unsigned
#define t0_ret bearssl_x509_decoder_t0_ret
#include "x509_decoder.c"
#undef CONTEXT_NAME
#undef CTX
#undef T0_CO
#undef T0_DEFENTRY
#undef T0_ENTER
#undef T0_FBYTE
#undef T0_INT1
#undef T0_INT2
#undef T0_INT3
#undef T0_INT4
#undef T0_INT5
#undef T0_INTERPRETED
#undef T0_LOCAL
#undef T0_NEXT
#undef T0_NROT
#undef T0_PEEK
#undef T0_PEEKi
#undef T0_PICK
#undef T0_POP
#undef T0_POPi
#undef T0_PUSH
#undef T0_PUSHi
#undef T0_RET
#undef T0_ROLL
#undef T0_ROT
#undef T0_RPOP
#undef T0_RPOPi
#undef T0_RPUSH
#undef T0_RPUSHi
#undef T0_SBYTE
#undef T0_SWAP
#undef T0_VBYTE
#undef t0_caddr
#undef t0_codeblock
#undef t0_context
#undef t0_datablock
#undef t0_enter
#undef t0_parse7E_signed
#undef t0_parse7E_unsigned
#undef t0_ret

#define t0_caddr bearssl_x509_minimal_t0_caddr
#define t0_codeblock bearssl_x509_minimal_t0_codeblock
#define t0_context bearssl_x509_minimal_t0_context
#define t0_datablock bearssl_x509_minimal_t0_datablock
#define t0_enter bearssl_x509_minimal_t0_enter
#define t0_parse7E_signed bearssl_x509_minimal_t0_parse7E_signed
#define t0_parse7E_unsigned bearssl_x509_minimal_t0_parse7E_unsigned
#include "x509_minimal.c"
#undef CONTEXT_NAME
#undef CTX
#undef DNHASH_LEN
#undef T0_CO
#undef T0_DEFENTRY
#undef T0_ENTER
#undef T0_FBYTE
#undef T0_INT1
#undef T0_INT2
#undef T0_INT3
#undef T0_INT4
#undef T0_INT5
#undef T0_INTERPRETED
#undef T0_LOCAL
#undef T0_NEXT
#undef T0_NROT
#undef T0_PEEK
#undef T0_PEEKi
#undef T0_PICK
#undef T0_POP
#undef T0_POPi
#undef T0_PUSH
#undef T0_PUSHi
#undef T0_RET
#undef T0_ROLL
#undef T0_ROT
#undef T0_RPOP
#undef T0_RPOPi
#undef T0_RPUSH
#undef T0_RPUSHi
#undef T0_SBYTE
#undef T0_SWAP
#undef T0_VBYTE
#undef t0_caddr
#undef t0_codeblock
#undef t0_context
#undef t0_datablock
#undef t0_enter
#undef t0_parse7E_signed
#undef t0_parse7E_unsigned

#undef memcpy
#undef memmove
#undef memset
#undef memcmp
#undef strlen
