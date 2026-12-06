using System.Globalization;

namespace ArcticC.Compiler;

internal static partial class NativeCompiler
{
    private const string ImageDecoderSource = "FreestandingImageDecoder.c";
    private const string FreestandingSupportSource = "kernel-support.c";
    private const string FreestandingSupportAssembly = "kernel-support.s";
    private const string ImageDecoderThirdPartyDirectory = "ThirdParty";
    private const string ImageDecoderHeadersDirectory = "ThirdParty/FreestandingHeaders";
    private const string BearSslResourcePrefix = "ArcticC.Compiler.BearSSL.";

    private static string BuildFreestandingSupport(string gcc, string workspace, List<string> intermediates,
        bool hasFileExplorer, bool hasNetworkTerminal, bool hardwarePreview, bool hasZoom, CancellationToken cancellationToken)
    {
        var includes = new List<string>();
        if (hardwarePreview)
            includes.Add("#define ARCTICC_NATIVE_MULTIBOOT2 1");
        if (hasNetworkTerminal || hardwarePreview)
            ExtractModule("FreestandingMultiboot2.c");
        if (hasZoom)
            ExtractModule("FreestandingZoom.c");
        if (hasFileExplorer)
        {
            Directory.CreateDirectory(Path.Combine(workspace, ImageDecoderHeadersDirectory));
            ExtractModule(ImageDecoderSource);
            Extract("ThirdParty/stb_image.h", "ArcticC.Compiler.ThirdParty.stb_image.h");
            foreach (string header in new[] { "stdlib.h", "string.h", "limits.h", "stdint.h" })
                Extract($"{ImageDecoderHeadersDirectory}/{header}", $"ArcticC.Compiler.ThirdParty.FreestandingHeaders.{header}");
        }
        if (hasNetworkTerminal)
        {
            string releaseVersion = Environment.GetEnvironmentVariable("ARCTICC_UPDATE_VERSION") ?? "0.0.0";
            string[] versionParts = releaseVersion.Split('.');
            if (versionParts.Length != 3 || versionParts.Any(part =>
                    part.Length is < 1 or > 5 || (part.Length > 1 && part[0] == '0') || !part.All(char.IsAsciiDigit) ||
                    !ushort.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
                throw new NativeCompilationException("ARCTICC_UPDATE_VERSION must contain three canonical decimal version components.");
            includes.Add($"#define ARCTICC_UPDATE_VERSION \"{releaseVersion}\"");
            AddHttpsLocalTrust(includes);
            if (Environment.GetEnvironmentVariable("ARCTICC_HTTPS_TEST_TRUST") is { Length: > 0 } testTrust)
            {
                const string testHeader = "ArcticTestTrustAnchors.h";
                File.Copy(testTrust, Path.Combine(workspace, testHeader));
                intermediates.Add(testHeader);
                includes.Add("#define ARCTICC_HTTPS_TEST_TRUST 1");
            }
            includes.Add("#define ARCTICC_NATIVE_AR9565 1");
            ExtractModule("FreestandingPci.c");
            ExtractModule("FreestandingAr9565Pci.c");
            ExtractModule("FreestandingUsbUhci.c");
            ExtractModule("FreestandingE1000.c");
            ExtractModule("FreestandingNetDrivers.c");
            ExtractModule("FreestandingNet.c");
            ExtractModule("FreestandingTcp.c");
            ExtractModule("FreestandingDns.c");
            ExtractModule("FreestandingWifiCatalog.c");
            ExtractModule("FreestandingWifiWpa2.c");
            ExtractModule("FreestandingWifi.c");
            ExtractModule("FreestandingWifiBeacon.c");
            ExtractModule("FreestandingAr9565Rx.c");
            Extract("FreestandingAr9565Io.h", "ArcticC.Compiler.FreestandingAr9565Io.h");
            ExtractModule("FreestandingAr9565Power.c");
            ExtractModule("FreestandingAr9565Board.c");
            Extract("FreestandingAr9565BoardTemplates.h", "ArcticC.Compiler.FreestandingAr9565BoardTemplates.h");
            ExtractModule("FreestandingAr9565BoardLoad.c");
            Extract("FreestandingAr9565IniData.h", "ArcticC.Compiler.FreestandingAr9565IniData.h");
            ExtractModule("FreestandingAr9565Calibration.c");
            ExtractModule("FreestandingAr9565Channel.c");
            ExtractModule("FreestandingAr9565NoiseFloor.c");
            ExtractModule("FreestandingAr9565Phy.c");
            ExtractModule("FreestandingAr9565TxPower.c");
            ExtractModule("FreestandingAr9565Mac.c");
            ExtractModule("FreestandingAr9565Dma.c");
            Extract("FreestandingAr9565AmdDma.c", "ArcticC.Compiler.FreestandingAr9565AmdDma.c");
            Extract("FreestandingAr9565DmarScope.c", "ArcticC.Compiler.FreestandingAr9565DmarScope.c");
            Extract("FreestandingAcpiMemory.c", "ArcticC.Compiler.FreestandingAcpiMemory.c");
            Extract("FreestandingAr9565HaswellMemory.c", "ArcticC.Compiler.FreestandingAr9565HaswellMemory.c");
            Extract("FreestandingAr9565Mtrr.c", "ArcticC.Compiler.FreestandingAr9565Mtrr.c");
            ExtractModule("FreestandingAr9565Platform.c");
            ExtractModule("FreestandingAhci.c");
            ExtractModule("FreestandingWifiWpa2KeyData.c");
            ExtractModule("FreestandingWifiWpa2Handshake.c");
            ExtractModule("FreestandingWifiCcmp.c");
            ExtractModule("FreestandingWifiStation.c");
            ExtractModule("FreestandingAr9565Station.c");
            ExtractModule("FreestandingAr9565Driver.c");
            foreach (string resource in typeof(NativeCompiler).Assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith(BearSslResourcePrefix, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal))
                Extract(resource[BearSslResourcePrefix.Length..], resource);
            foreach (string header in new[] { "string.h", "limits.h", "stdint.h" })
                Extract(header, $"ArcticC.Compiler.ThirdParty.FreestandingHeaders.{header}");
            includes.Add("#include \"BearSslUnity.c\"");
            ExtractModule("FreestandingTls.c");
            ExtractModule("FreestandingHttp.c");
            ExtractModule("FreestandingNetworkCommands.c");
            ExtractModule("FreestandingUpdate.c");
            Extract("FreestandingBrowserCss.c", "ArcticC.Compiler.FreestandingBrowserCss.c");
            Extract("FreestandingBrowserJs.c", "ArcticC.Compiler.FreestandingBrowserJs.c");
            ExtractModule("FreestandingBrowser.c");
        }
        intermediates.Add(FreestandingSupportSource);
        intermediates.Add(FreestandingSupportAssembly);
        File.WriteAllLines(Path.Combine(workspace, FreestandingSupportSource), includes);

        List<string> arguments =
        [
            "-m32", "-march=i386", "-mno-sse", "-mno-mmx",
            "-mpreferred-stack-boundary=2", "-mincoming-stack-boundary=2",
            "-std=c11", "-O2", "-ffreestanding", "-fno-builtin", "-fno-tree-loop-distribute-patterns",
            "-fno-pic", "-fno-pie", "-fno-common", "-fno-stack-protector", "-fno-ident",
            "-fno-unwind-tables", "-fno-asynchronous-unwind-tables",
        ];
        if (hasNetworkTerminal)
            arguments.AddRange(["-I", "."]);
        if (hasFileExplorer)
            arguments.AddRange(["-I", ImageDecoderHeadersDirectory]);
        if (OperatingSystem.IsWindows())
            arguments.Add("-mno-stack-arg-probe");
        arguments.AddRange(["-S", FreestandingSupportSource, "-o", FreestandingSupportAssembly]);
        RunTool(gcc, workspace, "GCC (freestanding support)", cancellationToken, arguments.ToArray());
        return Path.Combine(workspace, FreestandingSupportAssembly);

        void ExtractModule(string file)
        {
            Extract(file, $"ArcticC.Compiler.{file}");
            includes.Add($"#include \"{file}\"");
        }

        void Extract(string name, string resource)
        {
            cancellationToken.ThrowIfCancellationRequested();
            intermediates.Add(name);
            using Stream source = OpenBundledResource(resource, $"freestanding support resource '{name}'");
            using FileStream destination = new(Path.Combine(workspace, name), FileMode.CreateNew);
            source.CopyTo(destination);
        }
    }

    private static void AddHttpsLocalTrust(List<string> includes)
    {
        string? configured = Environment.GetEnvironmentVariable("ARCTICC_HTTPS_LOCAL_TRUST");
        if (configured is null)
            return;

        const string invalid = "ARCTICC_HTTPS_LOCAL_TRUST requires canonical IPv4:port=SHA-256 with 64 hexadecimal digits.";
        string[] fields = configured.Split('=', 2);
        string[] endpoint = fields[0].Split(':', 2);
        string[] addressParts = endpoint[0].Split('.');
        if (fields.Length != 2 || fields[1].Length != 64 || !fields[1].All(char.IsAsciiHexDigit) ||
            endpoint.Length != 2 || !ushort.TryParse(endpoint[1], NumberStyles.None, CultureInfo.InvariantCulture, out ushort port) ||
            port == 0 || addressParts.Length != 4)
            throw new NativeCompilationException(invalid);

        uint address = 0;
        foreach (string part in addressParts)
        {
            if (!byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out byte octet) ||
                part != octet.ToString(CultureInfo.InvariantCulture))
                throw new NativeCompilationException(invalid);
            address = (address << 8) | octet;
        }

        includes.Add(FormattableString.Invariant($"#define ARCTICC_HTTPS_TRUST_IPV4 0x{address:x8}u"));
        includes.Add(FormattableString.Invariant($"#define ARCTICC_HTTPS_TRUST_PORT {port}u"));
        includes.Add($"#define ARCTICC_HTTPS_TRUST_SHA256 \"{fields[1]}\"");
    }

    private static void WriteKernelWithSupport(StreamWriter output, string code, string supportAssembly)
    {
        const string imageEnd = ".globl boot_image_end";
        int insertion = code.LastIndexOf(imageEnd, StringComparison.Ordinal);
        if (insertion < 0)
            throw new NativeCompilationException("The freestanding kernel is missing its image end marker.");

        // The boot loader loads one flat section. Keep C code, constants, and zero-filled
        // storage in that section before the heap boundary used by the assembly runtime.
        output.Write(code.AsSpan(0, insertion));
        foreach (string line in File.ReadLines(supportAssembly))
        {
            string[] parts = line.TrimStart().Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries);
            string directive = parts.Length == 0 ? "" : parts[0];
            string operand = parts.Length == 2 ? parts[1] : "";
            switch (directive)
            {
                case ".file":
                    break;
                case ".text" or ".data" or ".bss" or ".rdata" or ".rodata":
                    output.WriteLine(".text");
                    break;
                case ".section":
                    string section = operand.Split([',', ' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries)
                        .FirstOrDefault() ?? "";
                    if (section == ".note.GNU-stack")
                        output.WriteLine(line);
                    else if (IsKernelSupportSection(section))
                        output.WriteLine(".text");
                    else
                        throw new NativeCompilationException($"GCC emitted unsupported freestanding support section '{section}'.");
                    break;
                case ".comm" or ".lcomm":
                    WriteKernelZeroStorage(output, operand);
                    break;
                case ".pushsection" or ".popsection" or ".previous":
                    throw new NativeCompilationException($"GCC emitted unsupported freestanding support directive '{directive}'.");
                default:
                    output.WriteLine(line);
                    break;
            }
        }
        output.WriteLine(".text");
        output.WriteLine(".balign 16");
        output.Write(code.AsSpan(insertion));
    }

    private static bool IsKernelSupportSection(string section)
    {
        if (section.Length == 0)
            return false;
        int suffix = section.IndexOfAny(['.', '$'], 1);
        string prefix = suffix < 0 ? section : section[..suffix];
        return prefix is ".text" or ".rodata" or ".rdata" or ".data" or ".bss";
    }

    private static void WriteKernelZeroStorage(StreamWriter output, string operand)
    {
        string[] fields = operand.Split(',', StringSplitOptions.TrimEntries);
        int alignment = 1;
        if (fields.Length is < 2 or > 3 || fields[0].Length == 0 ||
            !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int bytes) ||
            fields.Length == 3 && !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out alignment) ||
            alignment <= 0 || (alignment & (alignment - 1)) != 0)
            throw new NativeCompilationException($"GCC emitted unsupported freestanding support storage '{operand}'.");

        output.WriteLine(".text");
        output.WriteLine(FormattableString.Invariant($".balign {alignment}"));
        output.WriteLine($"{fields[0]}:");
        output.WriteLine(FormattableString.Invariant($"    .zero {bytes}"));
    }
}
