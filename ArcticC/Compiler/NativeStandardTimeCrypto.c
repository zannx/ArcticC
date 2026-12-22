/* SPDX-License-Identifier: MIT
 * Copyright (c) 2020 Žan Luka Artič
 * See LICENSES/MIT.txt for the license text. */

#define AC_STDTIME_DAY_MS INT64_C(86400000)
#define AC_STDTIME_MINUTE_MS INT64_C(60000)
#define AC_STDTIME_FIRST_MS (-INT64_C(62135596800000))
#define AC_STDTIME_LAST_MS INT64_C(253402300799999)
#define AC_STDTIME_1601_MS (-INT64_C(11644473600000))
#define AC_STDTIME_EPOCH_DAY INT64_C(719162)

static void ac_stdtc_require_count(const char *operation, AcArray *args, size_t count, AcSpan span)
{
    if (args->count != count)
        ac_fail(span, "'%s' expects %zu argument(s), got %zu.", operation, count, args->count);
}

static int64_t ac_stdtc_integer(AcValue value, const char *operation, size_t index,
    int64_t min, int64_t max, AcSpan span)
{
    if (value.kind == AC_VALUE_NUMBER) {
        long double number = ac_number_value(&value);
        if (isfinite(number) && number >= (long double)min && number <= (long double)max &&
            truncl(number) == number)
            return (int64_t)number;
    }

    ac_fail(span, "Argument %zu of '%s' must be an integer from %lld to %lld.",
        index, operation, (long long)min, (long long)max);
}

static int ac_stdtime_is_leap(int year)
{
    return year % 4 == 0 && (year % 100 != 0 || year % 400 == 0);
}

static int ac_stdtime_month_days(int year, int month)
{
    static const int days[] = {31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31};
    return days[month - 1] + (month == 2 && ac_stdtime_is_leap(year));
}

static int64_t ac_stdtime_days_before_year(int year)
{
    int64_t previous = year - 1;
    return previous * 365 + previous / 4 - previous / 100 + previous / 400;
}

static int64_t ac_stdtime_from_parts(int year, int month, int day, int hour,
    int minute, int second, int fraction)
{
    int64_t days = ac_stdtime_days_before_year(year) - AC_STDTIME_EPOCH_DAY + day - 1;
    for (int previous_month = 1; previous_month < month; previous_month++)
        days += ac_stdtime_month_days(year, previous_month);
    return days * AC_STDTIME_DAY_MS + ((hour * 60 + minute) * 60 + second) * 1000 + fraction;
}

static int ac_stdtime_digits(const char *text, size_t count)
{
    int value = 0;
    for (size_t digit = 0; digit < count; digit++) {
        if (text[digit] < '0' || text[digit] > '9')
            return -1;
        value = value * 10 + (text[digit] - '0');
    }
    return value;
}

static int ac_stdtime_parse(AcText text, int64_t *result)
{
    if (text.length < 20 || text.length > 29)
        return 0;
    const char *bytes = text.bytes;
    if (bytes[4] != '-' || bytes[7] != '-' || bytes[10] != 'T' ||
        bytes[13] != ':' || bytes[16] != ':')
        return 0;

    int year = ac_stdtime_digits(bytes, 4);
    int month = ac_stdtime_digits(bytes + 5, 2);
    int day = ac_stdtime_digits(bytes + 8, 2);
    int hour = ac_stdtime_digits(bytes + 11, 2);
    int minute = ac_stdtime_digits(bytes + 14, 2);
    int second = ac_stdtime_digits(bytes + 17, 2);
    if (year < 1 || month < 1 || month > 12 || day < 1 || day > ac_stdtime_month_days(year, month) ||
        hour < 0 || hour > 23 || minute < 0 || minute > 59 || second < 0 || second > 59)
        return 0;

    size_t index = 19;
    int fraction = 0;
    if (bytes[index] == '.') {
        size_t start = ++index;
        while (index < text.length && bytes[index] >= '0' && bytes[index] <= '9')
            index++;
        size_t digits = index - start;
        if (digits < 1 || digits > 3)
            return 0;
        fraction = ac_stdtime_digits(bytes + start, digits);
        for (; digits < 3; digits++)
            fraction *= 10;
    }

    int offset = 0;
    if (index + 1 == text.length && bytes[index] == 'Z') {
        offset = 0;
    } else {
        if (index + 6 != text.length || (bytes[index] != '+' && bytes[index] != '-') ||
            bytes[index + 3] != ':')
            return 0;
        int hours = ac_stdtime_digits(bytes + index + 1, 2);
        int minutes = ac_stdtime_digits(bytes + index + 4, 2);
        if (hours < 0 || hours > 14 || minutes < 0 || minutes > 59 || (hours == 14 && minutes != 0))
            return 0;
        offset = (hours * 60 + minutes) * (bytes[index] == '-' ? -1 : 1);
    }

    *result = ac_stdtime_from_parts(year, month, day, hour, minute, second, fraction) -
        offset * AC_STDTIME_MINUTE_MS;
    return *result >= AC_STDTIME_FIRST_MS && *result <= AC_STDTIME_LAST_MS;
}

static AcValue ac_stdtime_format(int64_t utc, int offset, int universal, AcSpan span)
{
    int64_t local = utc + offset * AC_STDTIME_MINUTE_MS;
    if (local < AC_STDTIME_FIRST_MS || local > AC_STDTIME_LAST_MS || offset < -840 || offset > 840)
        ac_fail(span, "The local timestamp is outside years 0001 to 9999 or its offset is out of range.");

    int64_t days = local / AC_STDTIME_DAY_MS;
    int64_t within_day = local % AC_STDTIME_DAY_MS;
    if (within_day < 0) {
        days--;
        within_day += AC_STDTIME_DAY_MS;
    }
    days += AC_STDTIME_EPOCH_DAY;

    int year = 1 + (int)(days / 365);
    while (ac_stdtime_days_before_year(year) > days)
        year--;
    int day = (int)(days - ac_stdtime_days_before_year(year)) + 1;
    int month = 1;
    while (day > ac_stdtime_month_days(year, month)) {
        day -= ac_stdtime_month_days(year, month);
        month++;
    }

    int hour = (int)(within_day / INT64_C(3600000));
    int minute = (int)(within_day / AC_STDTIME_MINUTE_MS % 60);
    int second = (int)(within_day / 1000 % 60);
    int fraction = (int)(within_day % 1000);
    char zone[7] = "Z";
    if (!universal) {
        int magnitude = abs(offset);
        (void)snprintf(zone, sizeof(zone), "%c%02d:%02d",
            offset < 0 ? '-' : '+', magnitude / 60, magnitude % 60);
    }

    char *result = (char *)ac_heap_allocate(30, AC_HEAP_TEXT, span);
    int length = snprintf(result, 30, "%04d-%02d-%02dT%02d:%02d:%02d.%03d%s",
        year, month, day, hour, minute, second, fraction, zone);
    if (length < 0 || length >= 30)
        ac_fail(span, "Could not format the timestamp.");
    return ac_owned_text(result, (size_t)length);
}

static int64_t ac_stdtime_now(AcSpan span)
{
#ifdef _WIN32
    FILETIME now;
    GetSystemTimeAsFileTime(&now);
    (void)span;
    uint64_t ticks = ((uint64_t)now.dwHighDateTime << 32) | now.dwLowDateTime;
    return (int64_t)(ticks / UINT64_C(10000)) + AC_STDTIME_1601_MS;
#else
    struct timespec now;
    if (clock_gettime(CLOCK_REALTIME, &now) != 0)
        ac_fail(span, "Could not read the wall clock.");
    return (int64_t)now.tv_sec * 1000 + now.tv_nsec / 1000000;
#endif
}

static int ac_stdtime_local_offset(int64_t millis, AcSpan span)
{
    if (millis < AC_STDTIME_1601_MS)
        ac_fail(span, "'time.formatLocal' supports timestamps from 1601 onward.");

#ifdef _WIN32
    uint64_t ticks = (uint64_t)(millis - AC_STDTIME_1601_MS) * UINT64_C(10000);
    FILETIME file_time = {(DWORD)ticks, (DWORD)(ticks >> 32)};
    SYSTEMTIME utc;
    SYSTEMTIME local;
    if (!FileTimeToSystemTime(&file_time, &utc) ||
        !SystemTimeToTzSpecificLocalTimeEx(NULL, &utc, &local))
        ac_fail(span, "Could not convert the timestamp using the local time zone.");
    int64_t wall = ac_stdtime_from_parts(local.wYear, local.wMonth, local.wDay,
        local.wHour, local.wMinute, local.wSecond, local.wMilliseconds);
#else
    int64_t seconds = millis / 1000;
    int fraction = (int)(millis % 1000);
    if (fraction < 0) {
        seconds--;
        fraction += 1000;
    }
    time_t timestamp = (time_t)seconds;
    struct tm local;
    if ((int64_t)timestamp != seconds || localtime_r(&timestamp, &local) == NULL)
        ac_fail(span, "Could not convert the timestamp using the local time zone.");
    int64_t wall = ac_stdtime_from_parts(local.tm_year + 1900, local.tm_mon + 1, local.tm_mday,
        local.tm_hour, local.tm_min, local.tm_sec, fraction);
#endif
    return (int)((wall - millis) / AC_STDTIME_MINUTE_MS);
}

#ifdef ARCTICC_ENABLE_CRYPTO
#ifdef _WIN32
#include <bcrypt.h>
#else
#include <openssl/crypto.h>
#include <openssl/evp.h>
#include <openssl/rand.h>
#endif

#define AC_STDCRYPTO_KEY_BYTES 32
#define AC_STDCRYPTO_NONCE_BYTES 12
#define AC_STDCRYPTO_TAG_BYTES 16
#define AC_STDCRYPTO_DIGEST_BYTES 32
#define AC_STDCRYPTO_RANDOM_LIMIT 65536
#define AC_STDCRYPTO_TEXT_LIMIT 1048576u
#define AC_STDCRYPTO_MESSAGE_OVERHEAD (AC_STDCRYPTO_NONCE_BYTES + AC_STDCRYPTO_TAG_BYTES)

static int ac_stdcrypto_hex_digit(unsigned char digit)
{
    if (digit >= '0' && digit <= '9')
        return digit - '0';
    if (digit >= 'a' && digit <= 'f')
        return digit - 'a' + 10;
    if (digit >= 'A' && digit <= 'F')
        return digit - 'A' + 10;
    return -1;
}

static int ac_stdcrypto_decode(AcText text, unsigned char *result, size_t length)
{
    if (text.length != length * 2)
        return 0;
    for (size_t index = 0; index < length; index++) {
        int high = ac_stdcrypto_hex_digit((unsigned char)text.bytes[index * 2]);
        int low = ac_stdcrypto_hex_digit((unsigned char)text.bytes[index * 2 + 1]);
        if (high < 0 || low < 0)
            return 0;
        result[index] = (unsigned char)((high << 4) + low);
    }
    return 1;
}

static AcValue ac_stdcrypto_hex(const unsigned char *bytes, size_t length, AcSpan span)
{
    static const char digits[] = "0123456789abcdef";
    char *result = (char *)ac_heap_allocate(length * 2 + 1, AC_HEAP_TEXT, span);
    for (size_t index = 0; index < length; index++) {
        result[index * 2] = digits[bytes[index] >> 4];
        result[index * 2 + 1] = digits[bytes[index] & 15];
    }
    result[length * 2] = '\0';
    return ac_owned_text(result, length * 2);
}

static void ac_stdcrypto_clear(void *bytes, size_t size)
{
#ifdef _WIN32
    SecureZeroMemory(bytes, size);
#else
    OPENSSL_cleanse(bytes, size);
#endif
}

static int ac_stdcrypto_random(unsigned char *buffer, size_t length)
{
    if (length == 0)
        return 1;
#ifdef _WIN32
    return BCryptGenRandom(NULL, buffer, (ULONG)length, BCRYPT_USE_SYSTEM_PREFERRED_RNG) >= 0;
#else
    return RAND_bytes(buffer, (int)length) == 1;
#endif
}

static int ac_stdcrypto_sha256(const unsigned char *data, size_t length,
    unsigned char result[AC_STDCRYPTO_DIGEST_BYTES])
{
#ifdef _WIN32
    BCRYPT_ALG_HANDLE algorithm = NULL;
    BCRYPT_HASH_HANDLE hash = NULL;
    int success = 0;
    if (BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM, NULL, 0) >= 0) {
        if (BCryptCreateHash(algorithm, &hash, NULL, 0, NULL, 0, 0) >= 0) {
            success = BCryptHashData(hash, (PUCHAR)data, (ULONG)length, 0) >= 0 &&
                BCryptFinishHash(hash, result, AC_STDCRYPTO_DIGEST_BYTES, 0) >= 0;
            BCryptDestroyHash(hash);
        }
        BCryptCloseAlgorithmProvider(algorithm, 0);
    }
    return success;
#else
    unsigned int written = 0;
    return EVP_Digest(data, length, result, &written, EVP_sha256(), NULL) == 1 &&
        written == AC_STDCRYPTO_DIGEST_BYTES;
#endif
}

static int ac_stdcrypto_aes(int encrypt, unsigned char *key_bytes, unsigned char *nonce,
    const unsigned char *input, size_t length, unsigned char *output, unsigned char *tag)
{
#ifdef _WIN32
    BCRYPT_ALG_HANDLE algorithm = NULL;
    BCRYPT_KEY_HANDLE key = NULL;
    int success = 0;
    if (BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_AES_ALGORITHM, NULL, 0) >= 0) {
        if (BCryptSetProperty(algorithm, BCRYPT_CHAINING_MODE, (PUCHAR)BCRYPT_CHAIN_MODE_GCM,
                sizeof(BCRYPT_CHAIN_MODE_GCM), 0) >= 0 &&
            BCryptGenerateSymmetricKey(algorithm, &key, NULL, 0, key_bytes, AC_STDCRYPTO_KEY_BYTES, 0) >= 0) {
            BCRYPT_AUTHENTICATED_CIPHER_MODE_INFO mode;
            BCRYPT_INIT_AUTH_MODE_INFO(mode);
            mode.pbNonce = nonce;
            mode.cbNonce = AC_STDCRYPTO_NONCE_BYTES;
            mode.pbTag = tag;
            mode.cbTag = AC_STDCRYPTO_TAG_BYTES;
            ULONG written = 0;
            NTSTATUS status = encrypt
                ? BCryptEncrypt(key, (PUCHAR)input, (ULONG)length, &mode, NULL, 0,
                    output, (ULONG)length, &written, 0)
                : BCryptDecrypt(key, (PUCHAR)input, (ULONG)length, &mode, NULL, 0,
                    output, (ULONG)length, &written, 0);
            success = status >= 0 && written == length;
            BCryptDestroyKey(key);
        }
        BCryptCloseAlgorithmProvider(algorithm, 0);
    }
    return success;
#else
    EVP_CIPHER_CTX *context = EVP_CIPHER_CTX_new();
    if (context == NULL)
        return 0;
    int written = 0;
    int final_length = 0;
    unsigned char final[AC_STDCRYPTO_TAG_BYTES];
    int success = EVP_CipherInit_ex(context, EVP_aes_256_gcm(), NULL, key_bytes, nonce, encrypt) == 1 &&
        EVP_CipherUpdate(context, output, &written, input, (int)length) == 1 &&
        (encrypt || EVP_CIPHER_CTX_ctrl(context, EVP_CTRL_AEAD_SET_TAG, AC_STDCRYPTO_TAG_BYTES, tag) == 1) &&
        EVP_CipherFinal_ex(context, final, &final_length) == 1 &&
        written == (int)length && final_length == 0 &&
        (!encrypt || EVP_CIPHER_CTX_ctrl(context, EVP_CTRL_AEAD_GET_TAG, AC_STDCRYPTO_TAG_BYTES, tag) == 1);
    EVP_CIPHER_CTX_free(context);
    return success;
#endif
}

static AcText ac_stdcrypto_plaintext(AcValue value, const char *operation, size_t index, AcSpan span)
{
    AcText text = ac_require_string(value, operation, index, span);
    if (text.length > AC_STDCRYPTO_TEXT_LIMIT)
        ac_fail(span, "Crypto text may contain at most 1048576 UTF-8 bytes.");
    if (!ac_fs_utf8_valid((const unsigned char *)text.bytes, text.length))
        ac_fail(span, "Crypto input must be valid UTF-8 text.");
    return text;
}

static void ac_stdcrypto_key(AcValue value, const char *operation, unsigned char *key, AcSpan span)
{
    AcText text = ac_require_string(value, operation, 1, span);
    if (!ac_stdcrypto_decode(text, key, AC_STDCRYPTO_KEY_BYTES)) {
        ac_stdcrypto_clear(key, AC_STDCRYPTO_KEY_BYTES);
        ac_fail(span, "An AES-256 key must contain exactly 64 hexadecimal digits.");
    }
}

static AcValue ac_stdcrypto_encrypt(AcArray *args, AcSpan span)
{
    AcText input = ac_stdcrypto_plaintext(args->values[1], "crypto.encrypt", 2, span);
    size_t size = input.length + AC_STDCRYPTO_MESSAGE_OVERHEAD;
    unsigned char *envelope = (unsigned char *)malloc(size);
    if (envelope == NULL)
        ac_fail(span, "Out of memory while encrypting a message.");
    unsigned char key[AC_STDCRYPTO_KEY_BYTES];
    ac_stdcrypto_key(args->values[0], "crypto.encrypt", key, span);
    int success = ac_stdcrypto_random(envelope, AC_STDCRYPTO_NONCE_BYTES) &&
        ac_stdcrypto_aes(1, key, envelope, (const unsigned char *)input.bytes, input.length,
            envelope + AC_STDCRYPTO_NONCE_BYTES, envelope + size - AC_STDCRYPTO_TAG_BYTES);
    ac_stdcrypto_clear(key, sizeof(key));
    if (!success) {
        free(envelope);
        ac_fail(span, "AES-256-GCM encryption failed.");
    }
    AcValue result = ac_stdcrypto_hex(envelope, size, span);
    free(envelope);
    return result;
}

static AcValue ac_stdcrypto_decrypt(AcArray *args, AcSpan span)
{
    AcText input = ac_require_string(args->values[1], "crypto.decrypt", 2, span);
    if (input.length % 2 != 0 || input.length < AC_STDCRYPTO_MESSAGE_OVERHEAD * 2u ||
        input.length > (AC_STDCRYPTO_TEXT_LIMIT + AC_STDCRYPTO_MESSAGE_OVERHEAD) * 2u)
        ac_fail(span, "Invalid hexadecimal AES-256-GCM message.");
    size_t size = input.length / 2;
    unsigned char *envelope = (unsigned char *)malloc(size);
    if (envelope == NULL)
        ac_fail(span, "Out of memory while decrypting a message.");
    if (!ac_stdcrypto_decode(input, envelope, size)) {
        free(envelope);
        ac_fail(span, "Invalid hexadecimal AES-256-GCM message.");
    }
    size_t length = size - AC_STDCRYPTO_MESSAGE_OVERHEAD;
    unsigned char *plaintext = (unsigned char *)ac_heap_allocate(length + 1, AC_HEAP_TEXT, span);
    unsigned char key[AC_STDCRYPTO_KEY_BYTES];
    ac_stdcrypto_key(args->values[0], "crypto.decrypt", key, span);
    int success = ac_stdcrypto_aes(0, key, envelope, envelope + AC_STDCRYPTO_NONCE_BYTES, length, plaintext,
        envelope + size - AC_STDCRYPTO_TAG_BYTES);
    ac_stdcrypto_clear(key, sizeof(key));
    free(envelope);
    if (!success) {
        ac_stdcrypto_clear(plaintext, length);
        ac_fail(span, "AES-256-GCM authentication failed.");
    }
    if (!ac_fs_utf8_valid(plaintext, length)) {
        ac_stdcrypto_clear(plaintext, length);
        ac_fail(span, "Decrypted content is not valid UTF-8 text.");
    }
    plaintext[length] = '\0';
    return ac_owned_text((char *)plaintext, length);
}
#endif

static AcValue ac_standard_time_crypto(const char *operation, AcArray *args, AcSpan span)
{
    if (strcmp(operation, "time.now") == 0) {
        ac_stdtc_require_count(operation, args, 0, span);
        return ac_num((long double)ac_stdtime_now(span));
    }
    if (strcmp(operation, "time.parseIso") == 0) {
        ac_stdtc_require_count(operation, args, 1, span);
        int64_t millis;
        if (!ac_stdtime_parse(ac_require_string(args->values[0], operation, 1, span), &millis))
            ac_fail(span, "'time.parseIso' expects an ISO timestamp with seconds and a UTC offset.");
        return ac_num((long double)millis);
    }
    int universal = strcmp(operation, "time.formatIso") == 0;
    int local = strcmp(operation, "time.formatLocal") == 0;
    if (universal || local || strcmp(operation, "time.formatOffset") == 0) {
        ac_stdtc_require_count(operation, args, universal || local ? 1 : 2, span);
        int64_t millis = ac_stdtc_integer(args->values[0], operation, 1,
            AC_STDTIME_FIRST_MS, AC_STDTIME_LAST_MS, span);
        int offset = universal ? 0 : local ? ac_stdtime_local_offset(millis, span) :
            (int)ac_stdtc_integer(args->values[1], operation, 2, -840, 840, span);
        return ac_stdtime_format(millis, offset, universal, span);
    }
#ifdef ARCTICC_ENABLE_CRYPTO
    if (strcmp(operation, "crypto.sha256") == 0) {
        ac_stdtc_require_count(operation, args, 1, span);
        AcText input = ac_stdcrypto_plaintext(args->values[0], operation, 1, span);
        unsigned char digest[AC_STDCRYPTO_DIGEST_BYTES];
        if (!ac_stdcrypto_sha256((const unsigned char *)input.bytes, input.length, digest))
            ac_fail(span, "SHA-256 failed.");
        return ac_stdcrypto_hex(digest, sizeof(digest), span);
    }
    if (strcmp(operation, "crypto.randomHex") == 0) {
        ac_stdtc_require_count(operation, args, 1, span);
        size_t length = (size_t)ac_stdtc_integer(args->values[0], operation, 1, 0, AC_STDCRYPTO_RANDOM_LIMIT, span);
        unsigned char *random = (unsigned char *)malloc(length == 0 ? 1 : length);
        if (random == NULL)
            ac_fail(span, "Out of memory while generating random bytes.");
        if (!ac_stdcrypto_random(random, length)) {
            free(random);
            ac_fail(span, "The operating system could not produce random bytes.");
        }
        AcValue result = ac_stdcrypto_hex(random, length, span);
        ac_stdcrypto_clear(random, length);
        free(random);
        return result;
    }
    if (strcmp(operation, "crypto.encrypt") == 0) {
        ac_stdtc_require_count(operation, args, 2, span);
        return ac_stdcrypto_encrypt(args, span);
    }
    if (strcmp(operation, "crypto.decrypt") == 0) {
        ac_stdtc_require_count(operation, args, 2, span);
        return ac_stdcrypto_decrypt(args, span);
    }
#endif
    ac_fail(span, "Unknown standard library operation '%s'.", operation);
}
