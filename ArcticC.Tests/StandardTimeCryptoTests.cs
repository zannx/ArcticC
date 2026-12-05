using System.Globalization;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tests;

public sealed class StandardTimeCryptoTests
{
    [Fact]
    public void IsoTimeConvertsOffsetsWithoutLosingMilliseconds()
    {
        const string program = """
            import "std:time" as time;
            assert(time.parseIso("1970-01-01T00:00:00Z") == 0);
            assert(time.parseIso("1969-12-31T23:59:59.999Z") == -1);
            assert(time.formatIso(time.parseIso("2000-02-29T04:05:06.25+02:30")) ==
                "2000-02-29T01:35:06.250Z");
            assert(time.formatOffset(-1, 60) == "1970-01-01T00:59:59.999+01:00");
            assert(time.formatIso(time.parseIso("0001-01-01T00:00:00Z")) == "0001-01-01T00:00:00.000Z");
            assert(time.formatIso(time.parseIso("9999-12-31T23:59:59.999Z")) == "9999-12-31T23:59:59.999Z");
            """;

        Run(program);
    }

    [Theory]
    [InlineData("1900-02-29T00:00:00Z")]
    [InlineData("2026-03-01T00:00:00")]
    [InlineData("2026-03-01T00:00:00+14:01")]
    [InlineData("2026-03-01T00:00:00.1234Z")]
    public void IsoTimeRejectsInvalidOrAmbiguousInput(string input)
    {
        LanguageException failure = Assert.Throws<LanguageException>(() =>
            Run($"""import "std:time" as time; time.parseIso("{input}");"""));
        Assert.Contains("ISO timestamp", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CryptoAuthenticatesUtf8AndMatchesKnownSha256()
    {
        const string program = """
            import "std:crypto" as crypto;
            key = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
            assert(crypto.sha256("abc") == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
            izpisi(crypto.randomHex(8));
            assert(crypto.decrypt(key, crypto.encrypt(key, "Živjo")) == "Živjo");
            assert(crypto.decrypt(key, crypto.encrypt(key, "")) == "");
            """;

        Assert.Matches("^[0-9a-f]{16}$", Run(program));
    }

    [Fact]
    public void CryptoRejectsAnInvalidAuthenticationTag()
    {
        const string setup = """
            import "std:crypto" as crypto;
            key = "0000000000000000000000000000000000000000000000000000000000000000";
            valid = "000000000000000000000000cea7403d4d606b6e074ec5d3baf39d18d0d1c8a799996bf0265b98b5d48ab919";
            invalid = "000000000000000000000000cea7403d4d606b6e074ec5d3baf39d18d0d1c8a799996bf0265b98b5d48ab910";
            """;

        Assert.Equal(new string('\0', 16), Run(setup + "\nizpisi(crypto.decrypt(key, valid));"));
        LanguageException failure = Assert.Throws<LanguageException>(() => Run(setup + "\ncrypto.decrypt(key, invalid);"));
        Assert.Contains("authentication failed", failure.Message, StringComparison.Ordinal);
    }

    private static string Run(string source)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        new Interpreter(output).Execute(Parser.Parse(Lexer.Tokenize(source)));
        return output.ToString();
    }
}
