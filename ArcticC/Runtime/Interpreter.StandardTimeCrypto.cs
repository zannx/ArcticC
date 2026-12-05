using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ArcticC.Syntax;

namespace ArcticC.Runtime;

public sealed partial class Interpreter
{
    private const long FirstUnixMillisecond = -62_135_596_800_000;
    private const long LastUnixMillisecond = 253_402_300_799_999;
    private const long FirstLocalUnixMillisecond = -11_644_473_600_000;
    private const int StandardCryptoKeySize = 32;
    private const int StandardCryptoNonceSize = 12;
    private const int StandardCryptoTagSize = 16;
    private const int StandardCryptoTextLimit = 1024 * 1024;
    private const int StandardCryptoRandomLimit = 65_536;
    private static readonly UTF8Encoding StandardCryptoUtf8 = new(false, true);
    private static readonly string[] StandardTimeInputFormats =
    [
        "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.fK",
        "yyyy-MM-dd'T'HH:mm:ss.ffK", "yyyy-MM-dd'T'HH:mm:ss.fffK",
    ];

    private static object? CallStandardTimeCrypto(string operation, object?[] args, SourceSpan span)
    {
        int arity = operation switch
        {
            "time.now" => 0,
            "time.formatIso" or "time.parseIso" or "time.formatLocal" or "crypto.sha256" or "crypto.randomHex" => 1,
            "time.formatOffset" or "crypto.encrypt" or "crypto.decrypt" => 2,
            _ => throw new LanguageException(span, $"Unknown standard library operation '{operation}'."),
        };
        if (args.Length != arity)
            throw new LanguageException(span, $"'{operation}' expects {arity} argument(s), got {args.Length}.");

        return operation switch
        {
            "time.now" => (decimal)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            "time.formatIso" => ReadUnixTime(args[0], operation, span)
                .ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            "time.parseIso" => (decimal)ParseStandardIso(ReadTimeCryptoText(args[0], operation, 1, span), span),
            "time.formatLocal" => FormatStandardLocal(ReadUnixTime(args[0], operation, span), span),
            "time.formatOffset" => FormatStandardOffset(ReadUnixTime(args[0], operation, span),
                (int)ReadTimeCryptoInteger(args[1], operation, 2, -840, 840, span), span),
            "crypto.sha256" => Convert.ToHexStringLower(SHA256.HashData(ReadStandardCryptoPlaintext(args[0],
                operation, 1, span))),
            "crypto.randomHex" => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(
                (int)ReadTimeCryptoInteger(args[0], operation, 1, 0, StandardCryptoRandomLimit, span))),
            "crypto.encrypt" => EncryptStandardText(ReadTimeCryptoText(args[0], operation, 1, span), args[1], span),
            "crypto.decrypt" => DecryptStandardText(ReadTimeCryptoText(args[0], operation, 1, span),
                ReadTimeCryptoText(args[1], operation, 2, span), span),
            _ => throw new UnreachableException(),
        };
    }

    private static long ReadTimeCryptoInteger(object? value, string operation, int index, long min, long max,
        SourceSpan span)
    {
        if (value is not decimal number || number < min || number > max || decimal.Truncate(number) != number)
            throw new LanguageException(span,
                $"Argument {index} of '{operation}' must be an integer from {min} to {max}.");
        return (long)number;
    }

    private static string ReadTimeCryptoText(object? value, string operation, int index, SourceSpan span) =>
        value as string ?? throw new LanguageException(span, $"Argument {index} of '{operation}' must be a string.");

    private static DateTimeOffset ReadUnixTime(object? value, string operation, SourceSpan span) =>
        DateTimeOffset.FromUnixTimeMilliseconds(
            ReadTimeCryptoInteger(value, operation, 1, FirstUnixMillisecond, LastUnixMillisecond, span));

    private static long ParseStandardIso(string text, SourceSpan span)
    {
        bool hasOffset = text.Length is >= 25 and <= 29 && text[^6] is '+' or '-' && text[^3] == ':';
        bool hasUtc = text.Length is >= 20 and <= 24 && text.EndsWith('Z');
        if ((!hasOffset && !hasUtc) || text[10] != 'T' ||
            !DateTimeOffset.TryParseExact(text, StandardTimeInputFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTimeOffset parsed))
            throw new LanguageException(span, "'time.parseIso' expects an ISO timestamp with seconds and a UTC offset.");
        return parsed.ToUnixTimeMilliseconds();
    }

    private static string FormatStandardOffset(DateTimeOffset utc, int minutes, SourceSpan span)
    {
        try
        {
            return utc.ToOffset(TimeSpan.FromMinutes(minutes))
                .ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
        }
        catch (ArgumentException)
        {
            throw new LanguageException(span, "The local timestamp is outside years 0001 to 9999.");
        }
    }

    private static string FormatStandardLocal(DateTimeOffset utc, SourceSpan span)
    {
        if (utc.ToUnixTimeMilliseconds() < FirstLocalUnixMillisecond)
            throw new LanguageException(span, "'time.formatLocal' supports timestamps from 1601 onward.");

        TimeSpan offset = TimeZoneInfo.Local.GetUtcOffset(utc);
        return FormatStandardOffset(utc, (int)offset.TotalMinutes, span);
    }

    private static byte[] ReadStandardCryptoPlaintext(object? value, string operation, int index, SourceSpan span)
    {
        string text = ReadTimeCryptoText(value, operation, index, span);
        try
        {
            if (StandardCryptoUtf8.GetByteCount(text) > StandardCryptoTextLimit)
                throw new LanguageException(span, "Crypto text may contain at most 1048576 UTF-8 bytes.");
            return StandardCryptoUtf8.GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            throw new LanguageException(span, "Crypto input must be valid UTF-8 text.");
        }
    }

    private static byte[] ReadStandardCryptoKey(string keyHex, SourceSpan span)
    {
        if (keyHex.Length != StandardCryptoKeySize * 2)
            throw new LanguageException(span, "An AES-256 key must contain exactly 64 hexadecimal digits.");

        try { return Convert.FromHexString(keyHex); }
        catch (FormatException)
        {
            throw new LanguageException(span, "An AES-256 key must contain exactly 64 hexadecimal digits.");
        }
    }

    private static string EncryptStandardText(string keyHex, object? message, SourceSpan span)
    {
        byte[] plaintext = ReadStandardCryptoPlaintext(message, "crypto.encrypt", 2, span);
        byte[] key = ReadStandardCryptoKey(keyHex, span);
        try
        {
            byte[] result = new byte[StandardCryptoNonceSize + plaintext.Length + StandardCryptoTagSize];
            Span<byte> nonce = result.AsSpan(0, StandardCryptoNonceSize);
            RandomNumberGenerator.Fill(nonce);
            using var aes = new AesGcm(key, StandardCryptoTagSize);
            aes.Encrypt(nonce, plaintext, result.AsSpan(StandardCryptoNonceSize, plaintext.Length),
                result.AsSpan(result.Length - StandardCryptoTagSize));
            return Convert.ToHexStringLower(result);
        }
        catch (CryptographicException)
        {
            throw new LanguageException(span, "AES-256-GCM encryption failed.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static string DecryptStandardText(string keyHex, string envelopeHex, SourceSpan span)
    {
        const int overhead = StandardCryptoNonceSize + StandardCryptoTagSize;
        if (envelopeHex.Length < overhead * 2 || envelopeHex.Length > (StandardCryptoTextLimit + overhead) * 2 ||
            envelopeHex.Length % 2 != 0)
            throw new LanguageException(span, "Invalid hexadecimal AES-256-GCM message.");

        byte[] envelope;
        try { envelope = Convert.FromHexString(envelopeHex); }
        catch (FormatException)
        {
            throw new LanguageException(span, "Invalid hexadecimal AES-256-GCM message.");
        }

        byte[] key = ReadStandardCryptoKey(keyHex, span);
        byte[] plaintext = new byte[envelope.Length - overhead];
        try
        {
            using var aes = new AesGcm(key, StandardCryptoTagSize);
            aes.Decrypt(envelope.AsSpan(0, StandardCryptoNonceSize),
                envelope.AsSpan(StandardCryptoNonceSize, plaintext.Length),
                envelope.AsSpan(envelope.Length - StandardCryptoTagSize), plaintext);
            return StandardCryptoUtf8.GetString(plaintext);
        }
        catch (CryptographicException)
        {
            throw new LanguageException(span, "AES-256-GCM authentication failed.");
        }
        catch (DecoderFallbackException)
        {
            throw new LanguageException(span, "Decrypted content is not valid UTF-8 text.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}
