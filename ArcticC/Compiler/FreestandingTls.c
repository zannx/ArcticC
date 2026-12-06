/* TLS 1.2 over the polling TCP client, using BearSSL's engine API.
   Named peers use public CA validation, or an explicitly configured leaf pin. */
#include <bearssl.h>
#ifdef ARCTICC_HTTPS_TEST_TRUST
#include "ArcticTestTrustAnchors.h"
#else
#include "ArcticPublicTrustAnchors.h"
#endif

/* Preserve the CA data license and source location in the distributed image. */
__asm__(".asciz \"Public CA trust anchor data: MPL 2.0 (https://mozilla.org/MPL/2.0/); Mozilla PEM source: https://curl.se/docs/caextract.html; generated source: ArcticPublicTrustAnchors.h and scripts/Build-FreestandingTrustAnchors.py\"");

enum
{
    BootTlsPinBytes = 32,
    BootTlsMaxCertificateBytes = 16384,
    BootTlsMaxIncomingBytes = 131072,
    BootTlsMaxExtendedIncomingBytes = 22 * 1024 * 1024,
    BootTlsIoChunkBytes = 1024,
    BootTlsHandshakeTicks = 20 * NetTicksPerSecond,
    BootTlsIoTicks = 6 * NetTicksPerSecond,
};

typedef enum BootTlsResult
{
    BootTlsReady,
    BootTlsTrustFailed,
    BootTlsChainFailed,
    BootTlsEntropyUnavailable,
    BootTlsHandshakeFailed,
} BootTlsResult;

typedef struct BootTlsTrust
{
    const br_x509_class *vtable;
    br_x509_decoder_context decoder;
    br_sha256_context hash;
    const br_x509_pkey *key;
    unsigned char pin[BootTlsPinBytes];
    unsigned certificates;
    unsigned error;
} BootTlsTrust;

typedef struct BootTlsConnection
{
    br_ssl_client_context client;
    BootTlsTrust trust;
    br_x509_minimal_context publicTrust;
    unsigned incomingLeft;
    int active;
    int ioFailed;
    unsigned char buffer[BR_SSL_BUFSIZE_BIDI];
} BootTlsConnection;

static BootTlsConnection bootTls;

static void tls_erase(void *data, size_t length)
{
    volatile unsigned char *bytes = data;
    while (length--)
        *bytes++ = 0;
}

static void tls_trust_start_chain(const br_x509_class **ctx, const char *serverName)
{
    BootTlsTrust *trust = (BootTlsTrust *)ctx;
    (void)serverName;
    trust->key = 0;
    trust->certificates = 0;
    trust->error = 0;
}

static void tls_trust_start_cert(const br_x509_class **ctx, uint32_t length)
{
    BootTlsTrust *trust = (BootTlsTrust *)ctx;
    if (++trust->certificates != 1)
        return;
    if (!length || length > BootTlsMaxCertificateBytes)
    {
        trust->error = BR_ERR_X509_LIMIT_EXCEEDED;
        return;
    }
    br_sha256_init(&trust->hash);
    br_x509_decoder_init(&trust->decoder, 0, 0);
}

static void tls_trust_append(const br_x509_class **ctx, const unsigned char *bytes, size_t length)
{
    BootTlsTrust *trust = (BootTlsTrust *)ctx;
    if (trust->certificates == 1 && !trust->error)
    {
        br_sha256_update(&trust->hash, bytes, length);
        br_x509_decoder_push(&trust->decoder, bytes, length);
    }
}

static void tls_trust_end_cert(const br_x509_class **ctx)
{
    BootTlsTrust *trust = (BootTlsTrust *)ctx;
    if (trust->certificates != 1 || trust->error)
        return;

    unsigned char digest[BootTlsPinBytes];
    unsigned difference = 0;
    br_sha256_out(&trust->hash, digest);
    for (unsigned index = 0; index < sizeof(digest); ++index)
        difference |= digest[index] ^ trust->pin[index];
    if (difference)
    {
        trust->error = BR_ERR_X509_NOT_TRUSTED;
        return;
    }
    trust->error = br_x509_decoder_last_error(&trust->decoder);
    if (trust->error)
        return;

    trust->key = br_x509_decoder_get_pkey(&trust->decoder);
    if (!trust->key)
        trust->error = BR_ERR_X509_INVALID_VALUE;
    else if (trust->key->key_type == BR_KEYTYPE_RSA && trust->key->key.rsa.nlen < 256)
        trust->error = BR_ERR_X509_WEAK_PUBLIC_KEY;
}

static unsigned tls_trust_end_chain(const br_x509_class **ctx)
{
    BootTlsTrust *trust = (BootTlsTrust *)ctx;
    if (!trust->certificates)
        trust->error = BR_ERR_X509_EMPTY_CHAIN;
    return trust->error;
}

static const br_x509_pkey *tls_trust_get_key(const br_x509_class *const *ctx, unsigned *usages)
{
    const BootTlsTrust *trust = (const BootTlsTrust *)ctx;
    if (trust->error || !trust->certificates)
        return 0;
    if (usages)
        *usages = BR_KEYTYPE_SIGN;
    return trust->key;
}

static const br_x509_class bootTlsTrustVtable = {
    .context_size = sizeof(BootTlsTrust),
    .start_chain = tls_trust_start_chain,
    .start_cert = tls_trust_start_cert,
    .append = tls_trust_append,
    .end_cert = tls_trust_end_cert,
    .end_chain = tls_trust_end_chain,
    .get_pkey = tls_trust_get_key,
};

static int tls_certificate_time(uint32_t *days, uint32_t *seconds)
{
    unsigned clock, date;
    /* The existing RTC routine returns binary HHMMSS and CCYYMMDD
       in EAX and EDX, or all ones for an unstable or invalid sample. */
    for (unsigned attempt = 0; attempt < 16; ++attempt)
    {
        __asm__ volatile ("call boot_rtc_read_datetime" : "=a"(clock), "=d"(date) : : "ecx", "memory", "cc");
        if (clock == ~0u || date == ~0u)
            continue;

        unsigned year = (date >> 24) * 100 + ((date >> 16) & 255);
        unsigned month = (date >> 8) & 255;
        unsigned startYear = year - (month < 3);
        unsigned marchMonth = month < 3 ? month + 9 : month - 3;
        /* Gregorian days before this March, plus days within the year.
           60 converts the March-based epoch to BearSSL's January 1, year 0. */
        *days = 365 * startYear + startYear / 4 - startYear / 100 + startYear / 400 +
            (153 * marchMonth + 2) / 5 + (date & 255) - 1 + 60;
        *seconds = (clock >> 16) * 3600 + ((clock >> 8) & 255) * 60 + (clock & 255);
        return 1;
    }
    return 0;
}

static int tls_set_public_trust(br_ssl_engine_context *engine)
{
    uint32_t days, seconds;
    if (!tls_certificate_time(&days, &seconds))
        return 0;

#ifdef ARCTICC_HTTPS_TEST_TRUST
    /* The fixture build uses a different, test-only trust store. */
    const br_x509_trust_anchor *anchors = bootTlsTestAnchors;
    size_t count = sizeof(bootTlsTestAnchors) / sizeof(bootTlsTestAnchors[0]);
#else
    const br_x509_trust_anchor *anchors = bootTlsPublicAnchors;
    size_t count = sizeof(bootTlsPublicAnchors) / sizeof(bootTlsPublicAnchors[0]);
#endif
    br_x509_minimal_context *trust = &bootTls.publicTrust;
    br_x509_minimal_init(trust, &br_sha256_vtable, anchors, count);
    br_x509_minimal_set_hash(trust, br_sha256_ID, &br_sha256_vtable);
    br_x509_minimal_set_hash(trust, br_sha384_ID, &br_sha384_vtable);
    br_x509_minimal_set_hash(trust, br_sha512_ID, &br_sha512_vtable);
    br_x509_minimal_set_rsa(trust, &br_rsa_i31_pkcs1_vrfy);
    br_x509_minimal_set_ecdsa(trust, &br_ec_prime_i31, &br_ecdsa_i31_vrfy_asn1);
    br_x509_minimal_set_minrsa(trust, 256);
    br_x509_minimal_set_time(trust, days, seconds);
    br_ssl_engine_set_x509(engine, &trust->vtable);
    return 1;
}

static int tls_random(unsigned char seed[32])
{
    unsigned eax, ebx, ecx, edx;
    if (!__get_cpuid(1, &eax, &ebx, &ecx, &edx) || !(ecx & bit_RDRND))
        return 0;
    unsigned previous = 0;
    for (unsigned offset = 0; offset < 32; offset += 4)
    {
        unsigned word;
        unsigned char valid = 0;
        for (unsigned attempt = 0; attempt < 10 && !valid; ++attempt)
        {
            __asm__ volatile ("rdrand %0\n\tsetc %1" : "=r"(word), "=qm"(valid) : : "cc");
            if (word == 0 || word == ~0u || word == previous)
                valid = 0;
        }
        if (!valid)
            return 0;
        for (unsigned byte = 0; byte < 4; ++byte)
            seed[offset + byte] = (unsigned char)(word >> (8 * byte));
        previous = word;
    }
    return 1;
}

static int tls_send_record(br_ssl_engine_context *engine)
{
    size_t length;
    const unsigned char *record = br_ssl_engine_sendrec_buf(engine, &length);
    if (!record || !length)
        return 0;
    if (length > BootTlsIoChunkBytes)
        length = BootTlsIoChunkBytes;
    if (!net_tcp_send(record, (unsigned)length))
        return 0;
    br_ssl_engine_sendrec_ack(engine, length);
    return 1;
}

static int tls_receive_record(br_ssl_engine_context *engine)
{
    size_t capacity;
    unsigned char *record = br_ssl_engine_recvrec_buf(engine, &capacity);
    if (!record || !capacity || !bootTls.incomingLeft)
        return 0;
    if (capacity > bootTls.incomingLeft)
        capacity = bootTls.incomingLeft;
    int received = net_tcp_receive(record, (unsigned)capacity);
    if (received <= 0)
        return 0; /* The TLS engine must receive close_notify for clean EOF. */
    bootTls.incomingLeft -= (unsigned)received;
    br_ssl_engine_recvrec_ack(engine, (size_t)received);
    return 1;
}

static unsigned tls_wait(unsigned desired, unsigned started, unsigned ticks)
{
    br_ssl_engine_context *engine = &bootTls.client.eng;
    unsigned state;
    while (net_elapsed(started) < ticks)
    {
        state = br_ssl_engine_current_state(engine);
        if (state & BR_SSL_SENDREC)
        {
            if (!tls_send_record(engine))
                break;
        }
        else if (state & (desired | BR_SSL_CLOSED))
            return state;
        else if (!(state & BR_SSL_RECVREC) || !tls_receive_record(engine))
            break;
    }
    bootTls.ioFailed = 1;
    return 0;
}

static int tls_flush_records(unsigned started)
{
    br_ssl_engine_context *engine = &bootTls.client.eng;
    while (br_ssl_engine_current_state(engine) & BR_SSL_SENDREC)
    {
        if (net_elapsed(started) >= BootTlsIoTicks || !tls_send_record(engine))
        {
            bootTls.ioFailed = 1;
            return 0;
        }
    }
    return br_ssl_engine_last_error(engine) == 0;
}

static BootTlsResult boot_tls_open(const unsigned char *sha256Pin, const char *serverName)
{
    static const uint16_t suites[] = {
        BR_TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256,
        BR_TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256,
    };
    if (!sha256Pin && (!serverName || !*serverName))
        return BootTlsTrustFailed;

    unsigned char seed[32];
    if (!tls_random(seed))
    {
        tls_erase(seed, sizeof(seed));
        return BootTlsEntropyUnavailable;
    }
    tls_erase(&bootTls, sizeof(bootTls));
    bootTls.incomingLeft = BootTlsMaxIncomingBytes;
    br_ssl_client_zero(&bootTls.client);

    br_ssl_engine_context *engine = &bootTls.client.eng;
    br_ssl_engine_set_versions(engine, BR_TLS12, BR_TLS12);
    br_ssl_engine_set_all_flags(engine, BR_OPT_NO_RENEGOTIATION);
    br_ssl_engine_set_suites(engine, suites, sizeof(suites) / sizeof(suites[0]));
    br_ssl_engine_set_hash(engine, br_sha256_ID, &br_sha256_vtable);
    br_ssl_engine_set_hash(engine, br_sha384_ID, &br_sha384_vtable);
    br_ssl_engine_set_hash(engine, br_sha512_ID, &br_sha512_vtable);
    br_ssl_engine_set_prf_sha256(engine, &br_tls12_sha256_prf);
    br_ssl_engine_set_ec(engine, &br_ec_prime_i31);
    br_ssl_engine_set_rsavrfy(engine, &br_rsa_i31_pkcs1_vrfy);
    br_ssl_engine_set_ecdsa(engine, &br_ecdsa_i31_vrfy_asn1);
    br_ssl_engine_set_aes_ctr(engine, &br_aes_ct_ctr_vtable);
    br_ssl_engine_set_ghash(engine, &br_ghash_ctmul32);
    br_ssl_engine_set_gcm(engine, &br_sslrec_in_gcm_vtable, &br_sslrec_out_gcm_vtable);
    if (sha256Pin)
    {
        bootTls.trust.vtable = &bootTlsTrustVtable;
        net_copy(bootTls.trust.pin, sha256Pin, BootTlsPinBytes);
        br_ssl_engine_set_x509(engine, &bootTls.trust.vtable);
    }
    else if (!tls_set_public_trust(engine))
    {
        tls_erase(seed, sizeof(seed));
        tls_erase(&bootTls, sizeof(bootTls));
        return BootTlsChainFailed;
    }
    br_ssl_engine_set_buffer(engine, bootTls.buffer, sizeof(bootTls.buffer), 1);
    br_ssl_engine_inject_entropy(engine, seed, sizeof(seed));
    tls_erase(seed, sizeof(seed));

    /* Named peers use the same host for SNI and certificate validation. */
    if (br_ssl_client_reset(&bootTls.client, serverName, 0) &&
        (tls_wait(BR_SSL_SENDAPP, boot_get_ticks(), BootTlsHandshakeTicks) & BR_SSL_SENDAPP))
    {
        bootTls.active = 1;
        return BootTlsReady;
    }
    unsigned tlsError = br_ssl_engine_last_error(engine);
    BootTlsResult failure = BootTlsHandshakeFailed;
    if (sha256Pin && bootTls.trust.error)
        failure = BootTlsTrustFailed;
    else if (!sha256Pin && tlsError >= BR_ERR_X509_INVALID_VALUE && tlsError <= BR_ERR_X509_NOT_TRUSTED)
        failure = BootTlsChainFailed;
    tls_erase(&bootTls, sizeof(bootTls));
    return failure;
}

/* Allow a larger response only after the normal bounded handshake authenticates the peer. */
static int boot_tls_extend_incoming(unsigned incomingLimit)
{
    if (!bootTls.active || bootTls.ioFailed || incomingLimit < bootTls.incomingLeft ||
        incomingLimit > BootTlsMaxExtendedIncomingBytes)
        return 0;
    bootTls.incomingLeft = incomingLimit;
    return 1;
}

static int boot_tls_send(const unsigned char *data, unsigned length)
{
    if (!bootTls.active || bootTls.ioFailed)
        return 0;
    br_ssl_engine_context *engine = &bootTls.client.eng;
    unsigned started = boot_get_ticks();
    while (length)
    {
        if (!(tls_wait(BR_SSL_SENDAPP, started, BootTlsIoTicks) & BR_SSL_SENDAPP))
            return 0;
        size_t capacity;
        unsigned char *output = br_ssl_engine_sendapp_buf(engine, &capacity);
        if (!output || !capacity)
            return 0;
        unsigned take = capacity < length ? (unsigned)capacity : length;
        net_copy(output, data, take);
        br_ssl_engine_sendapp_ack(engine, take);
        length -= take;
        data += take;
    }
    br_ssl_engine_flush(engine, 0);
    return tls_flush_records(started);
}

static int boot_tls_receive(unsigned char *data, unsigned capacity)
{
    if (!bootTls.active || bootTls.ioFailed || !data || !capacity)
        return -1;
    br_ssl_engine_context *engine = &bootTls.client.eng;
    unsigned state = tls_wait(BR_SSL_RECVAPP, boot_get_ticks(), BootTlsIoTicks);
    if (state & BR_SSL_RECVAPP)
    {
        size_t length;
        const unsigned char *input = br_ssl_engine_recvapp_buf(engine, &length);
        if (!input || !length)
            return -1;
        unsigned take = length < capacity ? (unsigned)length : capacity;
        net_copy(data, input, take);
        br_ssl_engine_recvapp_ack(engine, take);
        return (int)take;
    }
    return (state & BR_SSL_CLOSED) && !br_ssl_engine_last_error(engine) ? 0 : -1;
}

static void boot_tls_close(void)
{
    if (bootTls.active && !bootTls.ioFailed)
    {
        br_ssl_engine_close(&bootTls.client.eng);
        (void)tls_flush_records(boot_get_ticks());
    }
    tls_erase(&bootTls, sizeof(bootTls));
}
