using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Text;
using ArcticC.Projects;
using ArcticC.Runtime;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Compiler;

internal sealed class NativeCompilationException(string message) : Exception(message);

internal enum CompilationTarget
{
    Native,
    Freestanding,
}

internal enum NativeArchitecture
{
    AnyCpu,
    X86,
    X64,
    Arm64,
    RiscV64,
}

internal static partial class NativeCompiler
{
    private const string RuntimeResource = "ArcticC.Compiler.NativeRuntime.c";
    private const string CollectionsResource = "ArcticC.Compiler.NativeCollections.c";
    private const string FileSystemResource = "ArcticC.Compiler.NativeFileSystem.c";
    private const string MemoryResource = "ArcticC.Compiler.NativeMemory.c";
    private const string StandardResource = "ArcticC.Compiler.NativeStandard.c";
    private const string StandardDiffResource = "ArcticC.Compiler.NativeStandardDiff.c";
    private const string StandardPathResource = "ArcticC.Compiler.NativeStandardPath.c";
    private const string StandardGlobResource = "ArcticC.Compiler.NativeStandardGlob.c";
    private const string StandardDataResource = "ArcticC.Compiler.NativeStandardData.c";
    private const string StandardNetworkResource = "ArcticC.Compiler.NativeStandardNetwork.c";
    private const string StandardTimeCryptoResource = "ArcticC.Compiler.NativeStandardTimeCrypto.c";
    private const string FreestandingRuntimeResource = "ArcticC.Compiler.FreestandingRuntime.s";
    private const string FreestandingDiagnosticsResource = "ArcticC.Compiler.FreestandingDiagnostics.s";
    private const string FreestandingValuesResource = "ArcticC.Compiler.FreestandingValues.s";
    private const string FreestandingUserRuntimeResource = "ArcticC.Compiler.FreestandingUserRuntime.s";
    private const string FreestandingMemoryResource = "ArcticC.Compiler.FreestandingMemory.s";
    private const string FreestandingTimerResource = "ArcticC.Compiler.FreestandingTimer.s";
    private const string FreestandingDriverRegistryResource = "ArcticC.Compiler.FreestandingDriverRegistry.s";
    private const string FreestandingProcessResource = "ArcticC.Compiler.FreestandingProcess.s";
    private const string FreestandingProcessAbiResource = "ArcticC.Compiler.FreestandingProcessAbi.s";
    private const string FreestandingProcessCallsResource = "ArcticC.Compiler.FreestandingProcessCalls.s";
    private const string FreestandingProcessWindowsResource = "ArcticC.Compiler.FreestandingProcessWindows.s";
    private const string FreestandingProcessWindowViewResource = "ArcticC.Compiler.FreestandingProcessWindowView.s";
    private const string FreestandingProcessPackagesResource = "ArcticC.Compiler.FreestandingProcessPackages.s";
    private const string FreestandingPackageSerialResource = "ArcticC.Compiler.FreestandingPackageSerial.s";
    private const string FreestandingPackageInstallResource = "ArcticC.Compiler.FreestandingPackageInstall.s";
    private const string FreestandingInstalledAppsResource = "ArcticC.Compiler.FreestandingInstalledApps.s";
    private const string FreestandingInstalledAppsViewResource = "ArcticC.Compiler.FreestandingInstalledAppsView.s";
    private const string FreestandingCommandProcessesResource = "ArcticC.Compiler.FreestandingCommandProcesses.s";
    private const string FreestandingClockResource = "ArcticC.Compiler.FreestandingClock.s";
    private const string FreestandingGraphicsResource = "ArcticC.Compiler.FreestandingGraphics.s";
    private const string FreestandingFontResource = "ArcticC.Compiler.FreestandingFont.s";
    private const string FreestandingTextInputResource = "ArcticC.Compiler.FreestandingTextInput.s";
    private const string FreestandingTerminalResource = "ArcticC.Compiler.FreestandingTerminal.s";
    private const string FreestandingCommandShellResource = "ArcticC.Compiler.FreestandingCommandShell.s";
    private const string FreestandingCommandPipelineResource = "ArcticC.Compiler.FreestandingCommandPipeline.s";
    private const string FreestandingBatchResource = "ArcticC.Compiler.FreestandingBatch.s";
    private const string FreestandingBatchControlResource = "ArcticC.Compiler.FreestandingBatchControl.s";
    private const string FreestandingCommandEnvironmentResource = "ArcticC.Compiler.FreestandingCommandEnvironment.s";
    private const string FreestandingCommandFilesResource = "ArcticC.Compiler.FreestandingCommandFiles.s";
    private const string FreestandingCommandSessionResource = "ArcticC.Compiler.FreestandingCommandSession.s";
    private const string FreestandingCommandStorageResource = "ArcticC.Compiler.FreestandingCommandStorage.s";
    private const string FreestandingCommandSystemResource = "ArcticC.Compiler.FreestandingCommandSystem.s";
    private const string FreestandingCommandPresentationResource = "ArcticC.Compiler.FreestandingCommandPresentation.s";
    private const string FreestandingCommandInvocationResource = "ArcticC.Compiler.FreestandingCommandInvocation.s";
    private const string FreestandingCommandAssociationsResource = "ArcticC.Compiler.FreestandingCommandAssociations.s";
    private const string FreestandingCommandAttributesResource = "ArcticC.Compiler.FreestandingCommandAttributes.s";
    private const string FreestandingCommandDevicesResource = "ArcticC.Compiler.FreestandingCommandDevices.s";
    private const string FreestandingCommandVolumesResource = "ArcticC.Compiler.FreestandingCommandVolumes.s";
    private const string FreestandingCommandBootPolicyResource = "ArcticC.Compiler.FreestandingCommandBootPolicy.s";
    private const string FreestandingCommandJobsResource = "ArcticC.Compiler.FreestandingCommandJobs.s";
    private const string FreestandingCommandManagementResource = "ArcticC.Compiler.FreestandingCommandManagement.s";
    private const string FreestandingCommandOpenFilesResource = "ArcticC.Compiler.FreestandingCommandOpenFiles.s";
    private const string FreestandingCommandAclResource = "ArcticC.Compiler.FreestandingCommandAcl.s";
    private const string FreestandingCommandCompactResource = "ArcticC.Compiler.FreestandingCommandCompact.s";
    private const string FreestandingCommandLinksResource = "ArcticC.Compiler.FreestandingCommandLinks.s";
    private const string FreestandingCommandServicesResource = "ArcticC.Compiler.FreestandingCommandServices.s";
    private const string FreestandingCommandPolicyResource = "ArcticC.Compiler.FreestandingCommandPolicy.s";
    private const string FreestandingTerminalExtrasResource = "ArcticC.Compiler.FreestandingTerminalExtras.s";
    private const string FreestandingAtaResource = "ArcticC.Compiler.FreestandingAta.s";
    private const string FreestandingFileSystemResource = "ArcticC.Compiler.FreestandingFileSystem.s";
    private const string FreestandingBinaryFilesResource = "ArcticC.Compiler.FreestandingBinaryFiles.s";
    private const string FreestandingDesktopFileToolsResource = "ArcticC.Compiler.FreestandingDesktopFileTools.s";
    private const string FreestandingDesktopSystemToolsResource = "ArcticC.Compiler.FreestandingDesktopSystemTools.s";
    private const string FreestandingPixelToolsResource = "ArcticC.Compiler.FreestandingPixelTools.s";
    private const string FreestandingDesktopFilesResource = "ArcticC.Compiler.FreestandingDesktopFiles.s";
    private const string FreestandingFilePickerResource = "ArcticC.Compiler.FreestandingFilePicker.s";
    private const string FreestandingFileExplorerResource = "ArcticC.Compiler.FreestandingFileExplorer.s";
    private const string BootObject = "kernel.o";
    private const int ProcessLoadAddress = 0x40000000;
    private static readonly TimeSpan CompilerTimeout = TimeSpan.FromSeconds(60);

    [Flags]
    private enum StandardFeatures { None = 0, Data = 1, Network = 2, Http = 4, Time = 8, Crypto = 16, Workers = 32, Sqlite = 64 }

    internal static string Compile(
        string sourcePath,
        string? outputPath,
        string? gccPath,
        CompilationTarget target,
        bool debug = false,
        CancellationToken cancellationToken = default,
        bool overwriteExistingFile = false,
        NativeArchitecture architecture = NativeArchitecture.AnyCpu,
        string? layoutPath = null,
        bool acknowledgePreviewInput = false,
        string? bootLayoutPath = null,
        bool slovenianKeyboard = false,
        string? desktopLayoutPath = null,
        bool elfBootImage = false,
        IReadOnlyDictionary<string, string>? processApplications = null,
        bool enablePackageInstall = false,
        bool hardwarePreview = false,
        FreestandingDebugBuild? debugBuild = null,
        bool incremental = false,
        Action<string>? reportBuild = null,
        CompilerBackend backend = CompilerBackend.Auto,
        Action<string>? reportBackend = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            throw new NativeCompilationException("Native compilation is supported on Windows and Linux.");

        string source = Path.GetFullPath(sourcePath);
        bool freestanding = target == CompilationTarget.Freestanding;
        if (freestanding && incremental)
            throw new NativeCompilationException("--incremental is only supported for the native target.");
        if (freestanding && debug)
            throw new NativeCompilationException("--debug is only supported for the native target.");
        if (debugBuild is not null && (!freestanding || elfBootImage || hardwarePreview || overwriteExistingFile))
            throw new NativeCompilationException("Kernel debug symbols require a new freestanding Multiboot image.");
        if (freestanding && architecture != NativeArchitecture.AnyCpu)
            throw new NativeCompilationException("--arch is only supported for the native target.");
        if (elfBootImage && !freestanding)
            throw new NativeCompilationException("The ELF boot image format requires the freestanding target.");
        if (hardwarePreview && (!freestanding || elfBootImage))
            throw new NativeCompilationException("Hardware preview requires the freestanding bin image format.");
        if (!freestanding && layoutPath is not null)
            throw new NativeCompilationException("--layout is only supported for the freestanding target.");
        if (bootLayoutPath is not null && layoutPath is null)
            throw new NativeCompilationException("--boot-layout requires a freestanding visual layout.");
        if (desktopLayoutPath is not null && layoutPath is null)
            throw new NativeCompilationException("--desktop-layout requires a freestanding visual layout.");
        if (slovenianKeyboard && layoutPath is null)
            throw new NativeCompilationException("--keyboard requires a freestanding visual layout.");
        string? machineOption = architecture switch
        {
            NativeArchitecture.AnyCpu or NativeArchitecture.Arm64 or NativeArchitecture.RiscV64 => null,
            NativeArchitecture.X86 => "-m32",
            NativeArchitecture.X64 => "-m64",
            _ => throw new ArgumentOutOfRangeException(nameof(architecture)),
        };

        bool windowsTarget = OperatingSystem.IsWindows() && !IsLinuxTarget(architecture);
        string? extension = freestanding ? (elfBootImage ? ".elf" : ".bin") : (windowsTarget ? ".exe" : null);
        // The direct self compiler historically accepts any explicit output
        // filename, including extensionless images built for another host.
        string output = ResolveOutput(source, outputPath,
            backend == CompilerBackend.Self && outputPath != null ? null : extension);
        if (OutputBlocksPublication(output, overwriteExistingFile))
            throw ExistingOutput(output);
        if (debugBuild is not null && OutputBlocksPublication(debugBuild.SymbolPath, overwriteExistingFile: false))
            throw ExistingOutput(debugBuild.SymbolPath);
        if (overwriteExistingFile && string.Equals(source, output,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new NativeCompilationException("The output must be different from the source file.");

        string outputDirectory = Path.GetDirectoryName(output)!;
        if (!Directory.Exists(outputDirectory))
            throw new NativeCompilationException($"The output directory does not exist: '{outputDirectory}'.");

        bool requireBundled = backend is CompilerBackend.Self or CompilerBackend.Aot or CompilerBackend.Bytecode;
        string? gccReason = backend == CompilerBackend.Gcc ? "explicit selection"
            : gccPath is not null ? "explicit GCC executable"
            : freestanding ? "freestanding target"
            : architecture is not (NativeArchitecture.AnyCpu or NativeArchitecture.X64) ? "requested architecture"
            : SelfHostCommand.UnavailableReason();
        if (requireBundled && gccReason is not null)
            throw new NativeCompilationException($"Cannot use --backend {backend.ToString().ToLowerInvariant()}: {gccReason}.");

        IReadOnlyList<Statement> program = debugBuild?.ReadSource(source) ??
            Parser.Parse(Lexer.Tokenize(File.ReadAllText(source), source));
        program = freestanding
            ? FreestandingModules.Link(program, source,
                readSourceModule: debugBuild is null ? null : debugBuild.ReadSource, cancellationToken)
            : ModuleLoader.Expand(program, source, cancellationToken: cancellationToken);
        if (!freestanding)
            SemanticCheck.ValidateTypes(program, freestanding: false, cancellationToken);
        if (requireBundled)
            SemanticCheck.CheckLiteralOperators(program, cancellationToken);
        StandardFeatures features = freestanding ? StandardFeatures.None : GetStandardFeatures(program);
        if (gccReason is null)
        {
            string? reason = backend is CompilerBackend.Aot or CompilerBackend.Bytecode ? "requested runtime"
                : debug ? "source debugger" : incremental ? "incremental build"
                : CompatibilityReason(program, cancellationToken);
            if (reason is null)
            {
                reason = CompileSelfHosted(source, output, outputDirectory, overwriteExistingFile, cancellationToken);
                if (reason is null)
                {
                    reportBackend?.Invoke("Backend: self");
                    return output;
                }
            }

            // The compact compiler rejects many valid dynamic programs. Keep
            // the full numeric model and libraries even under --backend self.
            if (SelfHostCommand.HasHostedCompiler)
            {
                bool native = CompileHosted(program, source, output, outputDirectory, overwriteExistingFile, features, cancellationToken,
                    incremental, debug, reportBuild, backend);
                reportBackend?.Invoke(debug ? "Backend: self (hosted debug)" : "Backend: self (hosted)");
                reportBackend?.Invoke(native ? "Code: x64 AOT" : backend == CompilerBackend.Bytecode
                    ? "Code: bytecode (requested)" : "Code: bytecode (AOT section unavailable or too small)");
                return output;
            }
            if (requireBundled)
            {
                int separator = reason.IndexOf(" - ", StringComparison.Ordinal);
                if (separator > 5 && int.TryParse(reason.AsSpan(5, separator - 5), out int line) && line > 0)
                    throw new LanguageException(new SourceSpan(line, 1), reason[(separator + 3)..]);
                throw new NativeCompilationException($"Missing hosted compiler for {reason}. Install the full ArcticC package.");
            }
            gccReason = reason;
        }
        if (features.HasFlag(StandardFeatures.Sqlite))
            throw new NativeCompilationException("std:sqlite requires the bundled hosted compiler or 'arcticc run'.");
        if (!freestanding)
            reportBackend?.Invoke($"Backend: gcc ({gccReason})");
        FreestandingVisualLayout? layout = layoutPath is null ? null : FreestandingVisualLayout.Load(Path.GetFullPath(layoutPath));
        FreestandingVisualLayout? bootLayout = bootLayoutPath is null ? null : FreestandingVisualLayout.LoadBootScreen(bootLayoutPath);
        FreestandingVisualLayout? desktop = desktopLayoutPath is null ? null : FreestandingVisualLayout.LoadDesktop(desktopLayoutPath, layoutPath);
        if (processApplications is { Count: > 0 } && (!freestanding || layout is not { HasTerminal: true }))
            throw new NativeCompilationException("Project applications require a freestanding layout with a terminal.");
        bool usesDisplayLibrary = freestanding && program.OfType<ImportStatement>()
            .Any(import => import.Path == FreestandingEmitter.DisplayLibraryName);
        bool usesSystemLibrary = freestanding && program.OfType<ImportStatement>()
            .Any(import => import.Path == FreestandingEmitter.SystemLibraryName);
        bool usesFileSystemLibrary = freestanding && program.OfType<ImportStatement>()
            .Any(import => import.Path == FreestandingEmitter.FileSystemLibraryName);
        bool hasFileDialogs = desktop is { HasApplicationFileDialogs: true };
        bool hasDesktopFiles = desktop is { HasDesktopFiles: true };
        string loweredCode = freestanding
            ? FreestandingEmitter.Emit(program, layout, bootLayout, desktop,
                debugBuild?.Sources.Select(input => input.Path).ToArray())
            : incremental ? string.Empty : CEmitter.Emit(program, source, debug);
        string workspace = Directory.CreateTempSubdirectory("arcticc-native-").FullName;
        string inputName = freestanding ? "kernel.s" : "program.c";
        string inputPath = Path.Combine(workspace, inputName);
        string binaryName = freestanding ? "kernel.bin" : (windowsTarget ? "program.exe" : "program");
        string binaryPath = Path.Combine(workspace, binaryName);
        string? elfPath = elfBootImage ? Path.Combine(workspace, "multiboot.elf") : null;
        const string linkedName = "kernel.elf";
        const string windowsLinkedName = "kernel.pe";
        const string symbolsName = "kernel.symbols.elf";
        string? symbolPath = debugBuild is null ? null : Path.Combine(workspace, symbolsName);
        (string Name, byte[] Pixels)? artwork = bootLayout?.Media is { } media
            ? (BootMedia.PayloadFile, media.Pixels)
            : bootLayout?.Artwork is { } polar ? (BootArtwork.PayloadFile, polar.Pixels) : null;
        string? artworkPath = artwork is { } asset ? Path.Combine(workspace, asset.Name) : null;
        FreestandingVisualLayout.DesktopWallpaper? wallpaper = desktop?.WallpaperImage;
        string? wallpaperPath = wallpaper is null ? null : Path.Combine(workspace, FreestandingVisualLayout.DesktopWallpaper.PayloadFile);
        var applicationIntermediates = new List<string>();
        try
        {
            FreestandingTools? tools = null;
            if (freestanding)
            {
                tools = ResolveFreestandingTools(gccPath, workspace, cancellationToken,
                    symbols: debugBuild is not null, forceGcc: backend == CompilerBackend.Gcc);
                reportBackend?.Invoke(tools.UseGcc ? $"Backend: gcc ({gccReason})" : "Backend: binutils (freestanding target)");
            }
            IReadOnlyList<(string Name, string Binary)> applications = processApplications is { Count: > 0 }
                ? BuildProcessApplications(tools!, workspace, processApplications, applicationIntermediates, cancellationToken)
                : [];

            WriteCompilerInput(inputPath, loweredCode, freestanding, features, layout, acknowledgePreviewInput,
                bootLayout is not null, slovenianKeyboard, usesDisplayLibrary, usesSystemLibrary, usesFileSystemLibrary,
                layout is { UsesTextInput: true } || desktop is { HasApplicationTextBox: true }, hasFileDialogs, hasDesktopFiles,
                desktop is not null, desktop?.HasDesktopShortcutStorage == true, wallpaper is not null,
                desktop?.HasPixelCanvas == true, desktop?.HasFileExplorer == true,
                enablePackageInstall && !hardwarePreview, hardwarePreview, applications);
            if (artworkPath is not null && artwork is { } payload)
                File.WriteAllBytes(artworkPath, payload.Pixels);
            if (wallpaperPath is not null && wallpaper is not null)
                File.WriteAllBytes(wallpaperPath, wallpaper.Pixels);

            if (freestanding)
            {
                BuildFlatImage(tools!, workspace, inputName, BootObject, linkedName, binaryName, 0x100000,
                    cancellationToken, debugBuild is null ? null : symbolsName, windowsLinkedName);
                (uint loadAddress, uint entryAddress) = VerifyBootImage(binaryPath, hardwarePreview);
                if (elfPath is not null)
                    ElfBootImage.Write(binaryPath, elfPath, loadAddress, entryAddress);
                if (debugBuild is not null)
                    debugBuild.VerifyArtifacts(binaryPath, symbolPath!, loadAddress, entryAddress);
            }
            else
            {
                string gcc = architecture == NativeArchitecture.AnyCpu
                    ? ResolveDefaultGcc(gccPath, workspace, freestanding: false, cancellationToken)
                    : ResolveArchitectureGcc(gccPath, workspace, architecture, machineOption, cancellationToken);
                bool windows = windowsTarget;
                bool useHttp = features.HasFlag(StandardFeatures.Http);
                bool useCrypto = features.HasFlag(StandardFeatures.Crypto);
                List<string> arguments = ["-std=c11"];
                if (!windows && features.HasFlag(StandardFeatures.Workers))
                    arguments.Add("-pthread");
                if (machineOption is not null)
                    arguments.Add(machineOption);
                if (windows || (!useHttp && !useCrypto))
                    arguments.Add("-static");
                if (debug)
                {
                    // Even -Og can optimize away the scope pointer in a function
                    // body that does not read its arguments.
                    arguments.AddRange(["-g", "-O0", "-DARCTICC_NATIVE_DEBUG"]);
                }
                else
                    arguments.Add("-O2");
                if (windows)
                    arguments.Add("-municode");
                List<string> link = ["-o", binaryName, "-lm"];
                if (windows && features.HasFlag(StandardFeatures.Network))
                    link.Add("-lws2_32");
                if (useHttp)
                    link.Add(windows ? "-lwinhttp" : "-lcurl");
                if (useCrypto)
                    link.Add(windows ? "-lbcrypt" : "-lcrypto");
                if (incremental)
                    BuildIncremental(gcc, workspace, inputName, source, program, debug, arguments, link,
                        cancellationToken, reportBuild);
                else
                    RunTool(gcc, workspace, "GCC", cancellationToken, [.. arguments, inputName, .. link]);
                VerifyExecutable(binaryPath, architecture);
            }

            Publish(elfPath ?? binaryPath, output, outputDirectory, executable: !freestanding, overwriteExistingFile, cancellationToken);
            if (debugBuild is not null)
                Publish(symbolPath!, debugBuild.SymbolPath, Path.GetDirectoryName(debugBuild.SymbolPath)!, executable: false,
                    overwriteExistingFile: false, cancellationToken);
            return output;
        }
        finally
        {
            foreach (string file in applicationIntermediates)
                DeleteTemporaryFile(Path.Combine(workspace, file));
            DeleteTemporaryFile(inputPath);
            DeleteTemporaryFile(binaryPath);
            if (elfPath is not null)
                DeleteTemporaryFile(elfPath);
            if (artworkPath is not null)
                DeleteTemporaryFile(artworkPath);
            if (wallpaperPath is not null)
                DeleteTemporaryFile(wallpaperPath);
            if (freestanding)
            {
                DeleteTemporaryFile(Path.Combine(workspace, BootObject));
                if (OperatingSystem.IsLinux())
                    DeleteTemporaryFile(Path.Combine(workspace, linkedName));
                if (symbolPath is not null)
                {
                    DeleteTemporaryFile(symbolPath);
                    if (OperatingSystem.IsWindows())
                        DeleteTemporaryFile(Path.Combine(workspace, windowsLinkedName));
                }
            }
            // GCC may have left other files after a failure. Never delete those recursively.
            try { Directory.Delete(workspace); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static StandardFeatures GetStandardFeatures(IReadOnlyList<Statement> statements)
    {
        StandardFeatures features = StandardFeatures.None;
        foreach (ModuleStatement module in statements.OfType<ModuleStatement>())
        {
            features |= module.Key switch
            {
                "library:std:json" or "library:std:csv" or "library:std:xml" or "library:std:yaml" => StandardFeatures.Data,
                "library:std:net" => StandardFeatures.Network,
                "library:std:http" => StandardFeatures.Network | StandardFeatures.Http,
                "library:std:sqlite" => StandardFeatures.Sqlite,
                "library:std:time" => StandardFeatures.Time,
                "library:std:async" => StandardFeatures.Workers,
                "library:std:crypto" => StandardFeatures.Time | StandardFeatures.Crypto,
                _ => StandardFeatures.None,
            };
            features |= GetStandardFeatures(module.Statements);
        }
        return features;
    }

    private static void WriteCompilerInput(string path, string code, bool freestanding, StandardFeatures features,
        FreestandingVisualLayout? layout, bool acknowledgePreviewInput, bool hasBootLayout, bool slovenianKeyboard,
        bool usesDisplayLibrary, bool usesSystemLibrary, bool usesFileSystemLibrary, bool hasTextInput, bool hasFileDialogs,
        bool hasDesktopFiles, bool hasDesktop, bool hasDesktopShortcutStorage, bool hasDesktopWallpaper, bool hasPixelCanvas,
        bool hasFileExplorer, bool enablePackageInstall, bool hardwarePreview,
        IReadOnlyList<(string Name, string Binary)> applications)
    {
        using var output = new StreamWriter(new FileStream(path, FileMode.CreateNew), new UTF8Encoding(false));
        if (freestanding)
        {
            bool hasTerminal = layout?.HasTerminal == true;
            bool hasStorage = usesFileSystemLibrary || hasFileDialogs || hasDesktopFiles || hasDesktopShortcutStorage ||
                hasTerminal || hasPixelCanvas || hasFileExplorer;
            bool hasClock = layout is not null || usesSystemLibrary;
            output.WriteLine(".set ARCTICC_BOOT_DRIVER_REGISTRY, 1");
            if (hardwarePreview)
                output.WriteLine(".set ARCTICC_BOOT_HARDWARE_PREVIEW, 1");
            if (hasStorage)
                output.WriteLine(".set ARCTICC_BOOT_DRIVER_STORAGE, 1");
            if (hasClock)
                output.WriteLine(".set ARCTICC_BOOT_DRIVER_CLOCK, 1");
            if (hasTerminal)
            {
                output.WriteLine(".set ARCTICC_BOOT_PROCESSES, 1");
                if (enablePackageInstall)
                    output.WriteLine(".set ARCTICC_BOOT_PACKAGE_INSTALL, 1");
                if (hasDesktop)
                {
                    output.WriteLine(".set ARCTICC_BOOT_PROCESS_WINDOW_VIEW, 1");
                    if (layout!.HasForm)
                        output.WriteLine(".set ARCTICC_BOOT_SHARED_WINDOWS, 1");
                }
                WriteProcessApplicationTable(output, applications);
                WriteBundledSource(output, FreestandingProcessAbiResource, "freestanding process ABI");
                output.WriteLine(".set ARCTICC_BOOT_COMMAND_SYSTEM, 1");
                output.WriteLine(".set ARCTICC_BOOT_VOLUMES, 1");
                output.WriteLine(".set ARCTICC_BOOT_BOOT_POLICY, 1");
                output.WriteLine(".set ARCTICC_BOOT_ACL, 1");
                output.WriteLine(".set ARCTICC_BOOT_COMPACT, 1");
                output.WriteLine(".set ARCTICC_BOOT_LINKS, 1");
            }
            if (layout is not null)
            {
                output.WriteLine(".set ARCTICC_BOOT_GRAPHICS, 1");
                if (hasDesktopWallpaper)
                    output.WriteLine(".set ARCTICC_BOOT_DESKTOP_WALLPAPER, 1");
                if (usesDisplayLibrary)
                    output.WriteLine(".set ARCTICC_BOOT_DISPLAY_LIBRARY, 1");
                if (acknowledgePreviewInput)
                    output.WriteLine(".set ARCTICC_BOOT_INPUT_ACK, 1");
                else
                {
                    output.WriteLine(".set ARCTICC_BOOT_LIVE_DISPLAY, 1");
                    if (enablePackageInstall)
                        output.WriteLine(".set ARCTICC_BOOT_COM3_DISPLAY, 1");
                }
                if (hasBootLayout)
                    output.WriteLine(".set ARCTICC_BOOT_SPLASH, 1");
                if (slovenianKeyboard)
                    output.WriteLine(".set ARCTICC_BOOT_KEYBOARD_SL, 1");
                output.WriteLine(FormattableString.Invariant($".set GUI_WIDTH, {FreestandingVisualLayout.ScreenWidth}"));
                output.WriteLine(FormattableString.Invariant($".set GUI_HEIGHT, {FreestandingVisualLayout.ScreenHeight}"));
            }
            WriteBundledSource(output, FreestandingRuntimeResource, "freestanding runtime");
            WriteBundledSource(output, FreestandingDiagnosticsResource, "freestanding diagnostics");
            WriteBundledSource(output, FreestandingValuesResource, "freestanding value operations");
            WriteBundledSource(output, FreestandingMemoryResource, "freestanding memory runtime");
            WriteBundledSource(output, FreestandingTimerResource, "freestanding timer runtime");
            WriteBundledSource(output, FreestandingDriverRegistryResource, "freestanding driver registry");
            if (hasStorage)
            {
                output.WriteLine(".set ARCTICC_BOOT_FS_COMPACT_CODEC, 1");
                WriteBundledSource(output, FreestandingAtaResource, "freestanding ATA storage runtime");
                WriteBundledSource(output, FreestandingFileSystemResource, "freestanding file system runtime");
                WriteBundledSource(output, FreestandingDesktopFileToolsResource, "freestanding file search and trash");
                WriteBundledSource(output, FreestandingBinaryFilesResource, "freestanding binary storage");
                WriteBundledSource(output, FreestandingCommandCompactResource, "freestanding record compression");
                if (hasDesktopFiles)
                    WriteBundledSource(output, FreestandingDesktopFilesResource, "freestanding desktop file index");
                if (hasFileDialogs)
                    WriteBundledSource(output, FreestandingFilePickerResource, "freestanding file picker");
                if (hasFileExplorer)
                    WriteBundledSource(output, FreestandingFileExplorerResource, "freestanding file explorer");
            }
            if (hasClock)
                WriteBundledSource(output, FreestandingClockResource, "freestanding clock runtime");
            if (layout is not null)
            {
                WriteBundledSource(output, FreestandingGraphicsResource, "freestanding graphics runtime");
                WriteBundledSource(output, FreestandingFontResource, "freestanding font coverage");
                if (hasPixelCanvas)
                    WriteBundledSource(output, FreestandingPixelToolsResource, "freestanding drawing tools");
            }
            if (hasTextInput)
                WriteBundledSource(output, FreestandingTextInputResource, "freestanding text input runtime");
            if (hasTerminal)
            {
                output.WriteLine(".set ARCTICC_BOOT_CMD_EXTRAS, 1");
                output.WriteLine(".set ARCTICC_BOOT_BATCH, 1");
                output.WriteLine(".set ARCTICC_BOOT_BATCH_CONTROL, 1");
                output.WriteLine(".set ARCTICC_BOOT_ENVIRONMENT, 1");
                output.WriteLine(".set ARCTICC_BOOT_COMMAND_FILES, 1");
                output.WriteLine(".set ARCTICC_BOOT_SESSION, 1");
                output.WriteLine(".set ARCTICC_BOOT_COMMAND_STORAGE, 1");
                output.WriteLine(".set ARCTICC_BOOT_PRESENTATION, 1");
                output.WriteLine(".set ARCTICC_BOOT_INVOCATION, 1");
                output.WriteLine(".set ARCTICC_BOOT_ASSOCIATIONS, 1");
                output.WriteLine(".set ARCTICC_BOOT_ATTRIBUTES, 1");
                output.WriteLine(".set ARCTICC_BOOT_DEVICES, 1");
                output.WriteLine(".set ARCTICC_BOOT_JOBS, 1");
                output.WriteLine(".set ARCTICC_BOOT_MANAGEMENT, 1");
                output.WriteLine(".set ARCTICC_BOOT_OPENFILES, 1");
                output.WriteLine(".set ARCTICC_BOOT_SERVICES, 1");
                output.WriteLine(".set ARCTICC_BOOT_GUEST_POLICY, 1");
                WriteBundledSource(output, FreestandingTerminalResource, "freestanding terminal runtime");
                WriteBundledSource(output, FreestandingCommandShellResource, "freestanding command shell");
                WriteBundledSource(output, FreestandingCommandPipelineResource, "freestanding terminal pipelines");
                WriteBundledSource(output, FreestandingBatchResource, "freestanding batch scripts");
                WriteBundledSource(output, FreestandingBatchControlResource, "freestanding command control flow");
                WriteBundledSource(output, FreestandingCommandEnvironmentResource, "freestanding command environment");
                WriteBundledSource(output, FreestandingCommandFilesResource, "freestanding file commands");
                WriteBundledSource(output, FreestandingCommandSessionResource, "freestanding session commands");
                WriteBundledSource(output, FreestandingCommandStorageResource, "freestanding storage commands");
                WriteBundledSource(output, FreestandingCommandSystemResource, "freestanding system commands");
                WriteBundledSource(output, FreestandingCommandPresentationResource, "freestanding terminal presentation commands");
                WriteBundledSource(output, FreestandingCommandInvocationResource, "freestanding command invocation");
                WriteBundledSource(output, FreestandingCommandAssociationsResource, "freestanding file associations");
                WriteBundledSource(output, FreestandingCommandAttributesResource, "freestanding attributes and file system queries");
                WriteBundledSource(output, FreestandingCommandDevicesResource, "freestanding device and print commands");
                WriteBundledSource(output, FreestandingProcessResource, "freestanding process isolation");
                WriteBundledSource(output, FreestandingProcessWindowsResource, "freestanding user window state");
                WriteBundledSource(output, FreestandingProcessWindowViewResource, "freestanding user window compositor");
                WriteBundledSource(output, FreestandingProcessCallsResource, "freestanding system calls");
                WriteBundledSource(output, FreestandingProcessPackagesResource, "freestanding disk applications");
                WriteBundledSource(output, FreestandingPackageSerialResource, "freestanding application transfer");
                WriteBundledSource(output, FreestandingInstalledAppsResource, "freestanding application catalog");
                if (hasDesktop)
                    WriteBundledSource(output, FreestandingInstalledAppsViewResource, "freestanding application catalog view");
                if (enablePackageInstall)
                    WriteBundledSource(output, FreestandingPackageInstallResource, "freestanding IDE application installation");
                WriteBundledSource(output, FreestandingCommandProcessesResource, "freestanding process commands");
                WriteBundledSource(output, FreestandingDesktopSystemToolsResource, "freestanding desktop system utilities");
                WriteBundledSource(output, FreestandingCommandVolumesResource, "freestanding virtual drives and volume commands");
                WriteBundledSource(output, FreestandingCommandBootPolicyResource, "freestanding boot profile and startup storage policy");
                WriteBundledSource(output, FreestandingCommandJobsResource, "freestanding cooperative script jobs");
                WriteBundledSource(output, FreestandingCommandManagementResource, "freestanding management queries");
                WriteBundledSource(output, FreestandingCommandOpenFilesResource, "freestanding open document queries");
                WriteBundledSource(output, FreestandingCommandAclResource, "freestanding file access control commands");
                WriteBundledSource(output, FreestandingCommandLinksResource, "freestanding symbolic link commands");
                WriteBundledSource(output, FreestandingCommandServicesResource, "freestanding guest service control");
                WriteBundledSource(output, FreestandingCommandPolicyResource, "freestanding volume migration and local policy reports");
                WriteBundledSource(output, FreestandingTerminalExtrasResource, "freestanding terminal commands");
                WriteProcessApplicationPayloads(output, applications);
            }
        }
        else
        {
            if (features.HasFlag(StandardFeatures.Data))
                output.WriteLine("#define ARCTICC_ENABLE_FORMATS 1");
            if (features.HasFlag(StandardFeatures.Network))
                output.WriteLine("#define ARCTICC_ENABLE_NETWORK 1");
            if (features.HasFlag(StandardFeatures.Http))
                output.WriteLine("#define ARCTICC_ENABLE_HTTP 1");
            if (features.HasFlag(StandardFeatures.Time))
                output.WriteLine("#define ARCTICC_ENABLE_TIME 1");
            if (features.HasFlag(StandardFeatures.Crypto))
                output.WriteLine("#define ARCTICC_ENABLE_CRYPTO 1");
            if (features.HasFlag(StandardFeatures.Workers))
                output.WriteLine("#define ARCTICC_ENABLE_WORKERS 1");
            WriteBundledSource(output, RuntimeResource, "native runtime");
            WriteBundledSource(output, CollectionsResource, "native collections runtime");
            WriteBundledSource(output, FileSystemResource, "native filesystem runtime");
            WriteBundledSource(output, MemoryResource, "native memory runtime");
            WriteBundledSource(output, StandardResource, "native standard library");
            if (features.HasFlag(StandardFeatures.Workers))
                WriteBundledSource(output, "ArcticC.Compiler.NativeWorkers.c", "native worker threads");
            WriteBundledSource(output, StandardDiffResource, "native line comparison");
            WriteBundledSource(output, StandardPathResource, "native path operations");
            WriteBundledSource(output, StandardGlobResource, "native file globbing");
            if (features.HasFlag(StandardFeatures.Data))
                WriteBundledSource(output, StandardDataResource, "native data formats");
            if (features.HasFlag(StandardFeatures.Network))
                WriteBundledSource(output, StandardNetworkResource, "native networking");
            if (features.HasFlag(StandardFeatures.Time))
                WriteBundledSource(output, StandardTimeCryptoResource, "native time and cryptography");
        }

        output.Write(code);
    }

    private static void WriteBundledSource(StreamWriter output, string resourceName, string description)
    {
        using Stream resource = typeof(NativeCompiler).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new NativeCompilationException($"The bundled {description} is missing.");
        using var source = new StreamReader(resource, Encoding.UTF8);
        output.WriteLine(source.ReadToEnd());
    }

    private sealed record FreestandingTools(string Driver, string Objcopy, string? Linker, bool UseGcc);

    // Both the kernel and user applications are already assembly. A matching
    // GNU binutils installation can produce their images without a C compiler.
    private static FreestandingTools ResolveFreestandingTools(string? gccPath, string workspace,
        CancellationToken cancellationToken, bool symbols = false, bool forceGcc = false)
    {
        bool windows = OperatingSystem.IsWindows();
        if (gccPath is null && !forceGcc)
        {
            string extension = windows ? ".exe" : "";
            string name = "as" + extension;
            var assemblers = FindAllOnPath(name);
            if (windows)
            {
                string drive = Path.GetPathRoot(Environment.SystemDirectory)!;
                string[] toolchains = ["ucrt64", "mingw64", "mingw32"];
                assemblers = assemblers.Concat(toolchains.Select(toolchain =>
                    Path.Combine(drive, "msys64", toolchain, "bin", name)).Where(File.Exists));
            }
            foreach (string assembler in assemblers.Distinct(windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string directory = Path.GetDirectoryName(assembler)!;
                string objcopy = Path.Combine(directory, "objcopy" + extension);
                string linker = Path.Combine(directory, "ld" + extension);
                if (!File.Exists(objcopy) || ((!windows || symbols) && !File.Exists(linker)))
                    continue;

                try
                {
                    string version = RunTool(assembler, workspace, "GNU as", cancellationToken, "--version");
                    if (version.Contains("GNU", StringComparison.Ordinal) && IsPlatformGcc(version) &&
                        (version.Contains("x86_64-", StringComparison.Ordinal) ||
                         version.Contains("i386-", StringComparison.Ordinal) ||
                         version.Contains("i486-", StringComparison.Ordinal) ||
                         version.Contains("i586-", StringComparison.Ordinal) ||
                         version.Contains("i686-", StringComparison.Ordinal)))
                        return new FreestandingTools(assembler, objcopy, linker, UseGcc: false);
                }
                catch (Exception ex) when (ex is NativeCompilationException or Win32Exception)
                {
                    // This PATH entry did not identify a usable x86 assembler.
                }
            }
        }

        string gcc;
        try { gcc = ResolveDefaultGcc(gccPath, workspace, freestanding: true, cancellationToken); }
        catch (NativeCompilationException ex) when (gccPath is null && !forceGcc)
        {
            throw new NativeCompilationException("Install x86 GNU binutils (as, objcopy, ld) together on PATH " +
                $"or specify a compatible GCC with --gcc. {ex.Message}");
        }
        return new FreestandingTools(gcc, ResolveBinutil(gcc, workspace, "objcopy", cancellationToken),
            windows && symbols ? ResolveBinutil(gcc, workspace, "ld", cancellationToken) : null, UseGcc: true);
    }

    private static string ResolveBinutil(string gcc, string workspace, string tool, CancellationToken cancellationToken)
    {
        string reportedTool = RunTool(gcc, workspace, "GCC", cancellationToken,
            "-m32", $"-print-prog-name={tool}").Trim();
        string gccDirectory = Path.GetDirectoryName(gcc)!;
        string name = OperatingSystem.IsWindows() ? $"{tool}.exe" : tool;
        string alongside = Path.Combine(gccDirectory, name);
        string? reportedPath = string.IsNullOrEmpty(reportedTool) ? null : Path.GetFullPath(reportedTool, gccDirectory);
        string? binary = File.Exists(alongside) ? alongside
            : File.Exists(reportedPath) ? reportedPath
            : FindOnPath(name);
        return binary ?? throw new NativeCompilationException($"GNU {tool} was not found. Install the binutils that accompany the selected GCC.");
    }

    private static void BuildFlatImage(FreestandingTools tools, string workspace, string inputName, string objectName,
        string elfName, string outputName, int loadAddress, CancellationToken cancellationToken,
        string? symbolsName = null, string? windowsLinkedName = null)
    {
        if (tools.UseGcc)
            RunTool(tools.Driver, workspace, "GCC", cancellationToken, "-m32", "-x", "assembler", "-c", inputName, "-o", objectName);
        else
            RunTool(tools.Driver, workspace, "GNU as", cancellationToken, "--32", inputName, "-o", objectName);
        string linkedImage = objectName;
        if (OperatingSystem.IsLinux())
        {
            // ELF may leave calls to global labels as relocations, even in one assembly file.
            linkedImage = elfName;
            if (tools.UseGcc)
                RunTool(tools.Driver, workspace, "GCC", cancellationToken, "-m32", "-nostdlib", "-no-pie",
                    FormattableString.Invariant($"-Wl,--build-id=none,-Ttext=0x{loadAddress:x},-e,entry"), objectName, "-o", linkedImage);
            else
                RunTool(tools.Linker!, workspace, "GNU ld", cancellationToken, "-m", "elf_i386", "--build-id=none",
                    "-Ttext", FormattableString.Invariant($"0x{loadAddress:x}"), "-e", "entry", objectName, "-o", linkedImage);
        }
        else if (symbolsName is not null)
        {
            // MinGW COFF relocations in DWARF must be resolved at the kernel's loaded address.
            linkedImage = windowsLinkedName!;
            RunTool(tools.Linker!, workspace, "GNU ld", cancellationToken, "-mi386pe", "--image-base", "0", "-Ttext",
                FormattableString.Invariant($"0x{loadAddress:x}"), "-e", "entry", "--disable-reloc-section", objectName, "-o", linkedImage);
        }

        RunTool(tools.Objcopy, workspace, "objcopy", cancellationToken, "-j", ".text", "-O", "binary", linkedImage, outputName);
        if (symbolsName is not null)
            RunTool(tools.Objcopy, workspace, "objcopy", cancellationToken, "-j", ".text", "-j", ".debug_*",
                "-O", "elf32-i386", linkedImage, symbolsName);
    }

    private static IReadOnlyList<(string Name, string Binary)> BuildProcessApplications(FreestandingTools tools,
        string workspace, IReadOnlyDictionary<string, string> sourceFiles, List<string> intermediates,
        CancellationToken cancellationToken)
    {
        var compiled = new List<(string Name, string Binary)>(sourceFiles.Count);
        foreach ((string name, string source) in sourceFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ProjectManifest.IsProcessApplicationName(name))
                throw new NativeCompilationException($"Invalid process application name '{name}'.");
            string stem = "user-app-" + compiled.Count.ToString(CultureInfo.InvariantCulture);
            string binary = BuildProcessImage(tools, workspace, source, stem, intermediates, cancellationToken);
            compiled.Add((name, binary));
        }
        return compiled;
    }

    internal static string CompileProcessPackage(string sourcePath, string? outputPath = null, string? gccPath = null,
        CancellationToken cancellationToken = default, bool overwriteExistingFile = false, ProcessPackageMetadata? metadata = null)
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            throw new NativeCompilationException("Native compilation is supported on Windows and Linux.");
        string source = Path.GetFullPath(sourcePath);
        string output = ResolveOutput(source, outputPath, ProcessPackage.Extension);
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        bool IsOutput(string path) => string.Equals(path, output, comparison);
        if (IsOutput(source))
            throw new NativeCompilationException("The output must be different from the source file.");
        if (OutputBlocksPublication(output, overwriteExistingFile))
            throw ExistingOutput(output);
        string layout = ProcessWindowLayout.SidecarPath(source);
        if (overwriteExistingFile && File.Exists(layout) &&
            (IsOutput(layout) || FreestandingVisualLayout.GetWidgetImagePaths(layout).Any(IsOutput)))
            throw new NativeCompilationException("The package must be different from its layout and button artwork.");
        string outputDirectory = Path.GetDirectoryName(output)!;
        if (!Directory.Exists(outputDirectory))
            throw new NativeCompilationException($"The output directory does not exist: '{outputDirectory}'.");

        cancellationToken.ThrowIfCancellationRequested();
        string workspace = Directory.CreateTempSubdirectory("arcticc-app-").FullName;
        const string package = "app.acapp";
        var intermediates = new List<string> { package };
        try
        {
            FreestandingTools tools = ResolveFreestandingTools(gccPath, workspace, cancellationToken);
            string binary = BuildProcessImage(tools, workspace, source, "app", intermediates, cancellationToken);
            string path = Path.Combine(workspace, package);
            File.WriteAllBytes(path, ProcessPackage.Create(File.ReadAllBytes(Path.Combine(workspace, binary)), metadata));
            Publish(path, output, outputDirectory, executable: false, overwriteExistingFile, cancellationToken);
            return output;
        }
        finally
        {
            foreach (string file in intermediates)
                DeleteTemporaryFile(Path.Combine(workspace, file));
            try { Directory.Delete(workspace); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string BuildProcessImage(FreestandingTools tools, string workspace, string source, string stem,
        List<string> intermediates, CancellationToken cancellationToken)
    {
        string assembly = stem + ".s";
        string obj = stem + ".o";
        string elf = stem + ".elf";
        string binary = stem + ".bin";
        intermediates.AddRange([assembly, obj, elf, binary]);

        IReadOnlyList<Statement> program = Parser.Parse(Lexer.Tokenize(File.ReadAllText(source), source));
        ProcessWindowLayout? window = ProcessWindowLayout.LoadForSource(source);
        using (var output = new StreamWriter(Path.Combine(workspace, assembly), false, new UTF8Encoding(false)))
        {
            WriteBundledSource(output, FreestandingProcessAbiResource, "freestanding process ABI");
            output.WriteLine(FreestandingEmitter.EmitUserProgram(program, window?.ClickHandler));
            ProcessWindowLayout.Emit(output, window);
            WriteBundledSource(output, FreestandingUserRuntimeResource, "freestanding application runtime");
            WriteBundledSource(output, FreestandingValuesResource, "freestanding value operations");
        }
        BuildFlatImage(tools, workspace, assembly, obj, elf, binary, ProcessLoadAddress, cancellationToken);
        long length = new FileInfo(Path.Combine(workspace, binary)).Length;
        if (length is < 1 or > ProcessPackage.MaximumCodeBytes)
            throw new NativeCompilationException($"Application '{source}' produced {length} bytes. The process code page holds up to {ProcessPackage.MaximumCodeBytes} bytes.");
        return binary;
    }

    private static void WriteProcessApplicationTable(StreamWriter output, IReadOnlyList<(string Name, string Binary)> applications)
    {
        output.WriteLine(".macro proc_project_entries");
        for (int index = 0; index < applications.Count; index++)
        {
            string label = ".Lproject_process_" + index.ToString(CultureInfo.InvariantCulture);
            output.WriteLine($".long BOOT_LOAD_ADDRESS + ({label}_name - multiboot_header)");
            output.WriteLine($".long BOOT_LOAD_ADDRESS + ({label}_image - multiboot_header)");
            output.WriteLine($".long {label}_end - {label}_image");
            output.WriteLine(".long 0");
        }
        output.WriteLine(".endm");
    }

    private static void WriteProcessApplicationPayloads(StreamWriter output, IReadOnlyList<(string Name, string Binary)> applications)
    {
        for (int index = 0; index < applications.Count; index++)
        {
            (string name, string binary) = applications[index];
            string label = ".Lproject_process_" + index.ToString(CultureInfo.InvariantCulture);
            output.WriteLine($"{label}_name: .asciz \"{name}\"");
            output.WriteLine($"{label}_image: .incbin \"{binary}\"");
            output.WriteLine($"{label}_end:");
        }
    }

    private static NativeArchitecture GetGccArchitecture(string gccTarget) => gccTarget.Split('-', 2)[0].ToLowerInvariant() switch
    {
        "x86_64" => NativeArchitecture.X64,
        "aarch64" => NativeArchitecture.Arm64,
        "riscv64" => NativeArchitecture.RiscV64,
        "i386" or "i486" or "i586" or "i686" => NativeArchitecture.X86,
        _ => NativeArchitecture.AnyCpu,
    };

    private static bool IsLinuxTarget(NativeArchitecture architecture) =>
        architecture is NativeArchitecture.Arm64 or NativeArchitecture.RiscV64;

    private static bool IsPlatformGcc(string target) =>
        target.Contains(OperatingSystem.IsWindows() ? "mingw" : "linux", StringComparison.OrdinalIgnoreCase);

    private static string ResolveOutput(string source, string? outputPath, string? extension)
    {
        string output = outputPath is null
            ? Path.ChangeExtension(source, extension)
            : Path.GetFullPath(outputPath);

        if (OperatingSystem.IsWindows())
        {
            string filename = Path.GetFileName(output);
            if (output.StartsWith(@"\\.\", StringComparison.Ordinal) ||
                output.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                filename.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                IsWindowsDeviceName(filename))
                throw new NativeCompilationException("The output must name a regular Windows file.");
        }

        if (extension is not null && !Path.GetExtension(output).Equals(extension, StringComparison.OrdinalIgnoreCase))
            throw new NativeCompilationException($"The output filename must have a {extension} extension for this target.");

        return output;
    }

    private static bool IsWindowsDeviceName(string filename)
    {
        string name = filename.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" ||
            (name.Length == 4 &&
             (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal)) &&
             "123456789¹²³".Contains(name[3]));
    }

    private static string ResolveDefaultGcc(string? gccPath, string workspace, bool freestanding, CancellationToken cancellationToken)
    {
        string gcc = ResolveGccPath(gccPath);
        string target = RunTool(gcc, workspace, "GCC", cancellationToken, "-dumpmachine").Trim();
        if (!IsPlatformGcc(target))
            throw new NativeCompilationException($"GCC target '{target}' cannot produce an executable on this platform.");
        if (freestanding && GetGccArchitecture(target) is not (NativeArchitecture.X86 or NativeArchitecture.X64))
            throw new NativeCompilationException($"Freestanding compilation requires x86 GCC, but the selected target is '{target}'.");
        return gcc;
    }

    private static string ResolveArchitectureGcc(string? gccPath, string workspace, NativeArchitecture architecture,
        string? machineOption, CancellationToken cancellationToken)
    {
        IEnumerable<string> candidates = gccPath is not null ? [ResolveGccPath(gccPath)] : DiscoverArchitectureGcc(architecture);
        string? multilib = null;
        foreach (string gcc in candidates.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal))
        {
            try
            {
                string target = RunTool(gcc, workspace, "GCC", cancellationToken, "-dumpmachine").Trim();
                NativeArchitecture defaultArchitecture = GetGccArchitecture(target);
                // ARM64 and RV64 are Linux targets, even when using a Windows-hosted cross GCC.
                if (IsLinuxTarget(architecture))
                {
                    if (defaultArchitecture == architecture && target.Split('-').Contains("linux"))
                        return gcc;
                    continue;
                }
                if (!IsPlatformGcc(target) || defaultArchitecture is not (NativeArchitecture.X86 or NativeArchitecture.X64))
                    continue;
                if (defaultArchitecture == architecture)
                    return gcc;
                if (multilib is null && machineOption is not null)
                {
                    string modes = RunTool(gcc, workspace, "GCC", cancellationToken, "-print-multi-lib");
                    if (modes.Split('\n').Any(line => line.Trim().Split('@').Skip(1).Contains(machineOption[1..], StringComparer.Ordinal)))
                        multilib = gcc;
                }
            }
            catch (Exception exception) when (gccPath is null && exception is (NativeCompilationException or Win32Exception))
            {
                // A failed probe on PATH must not hide another installed toolchain.
            }
        }

        if (multilib is not null)
            return multilib;

        string name = architecture.ToString().ToLowerInvariant();
        if (IsLinuxTarget(architecture))
            throw new NativeCompilationException($"No {name} Linux GCC toolchain is available. Install {LinuxCompiler(architecture)} on PATH or specify its path with --gcc.");
        string toolchain = OperatingSystem.IsWindows() ? "MinGW-w64 GCC" : "GCC";
        string hint = gccPath is null ? $"Install {toolchain} with {name} libraries or specify it with --gcc."
            : $"The compiler specified with --gcc does not provide {name} support on this platform.";
        throw new NativeCompilationException($"No {name} GCC toolchain is available. {hint}");
    }

    private static string LinuxCompiler(NativeArchitecture architecture) =>
        architecture == NativeArchitecture.Arm64 ? "aarch64-linux-gnu-gcc" : "riscv64-linux-gnu-gcc";

    private static IEnumerable<string> DiscoverArchitectureGcc(NativeArchitecture architecture)
    {
        bool windows = OperatingSystem.IsWindows();
        if (IsLinuxTarget(architecture))
            return FindAllOnPath(LinuxCompiler(architecture) + (windows ? ".exe" : ""))
                .Concat(FindAllOnPath(windows ? "gcc.exe" : "gcc"));
        string prefix = architecture == NativeArchitecture.X86 ? "i686" : "x86_64";
        string gccName = windows ? "gcc.exe" : "gcc";
        string targetName = windows ? $"{prefix}-w64-mingw32-gcc.exe" : $"{prefix}-linux-gnu-gcc";
        IEnumerable<string> candidates = FindAllOnPath(targetName).Concat(FindAllOnPath(gccName));
        return windows ? candidates.Concat(FindMsysGcc()) : candidates;
    }

    private static string ResolveGccPath(string? gccPath)
    {
        if (gccPath is not null)
        {
            string compiler = Path.GetFullPath(gccPath);
            if (!File.Exists(compiler))
                throw new NativeCompilationException($"GCC was not found at '{compiler}'.");
            return compiler;
        }

        bool windows = OperatingSystem.IsWindows();
        string name = windows ? "gcc.exe" : "gcc";
        if (FindOnPath(name) is { } fromPath)
            return fromPath;

        if (windows && FindMsysGcc().FirstOrDefault() is { } fromMsys)
            return fromMsys;

        throw new NativeCompilationException("GCC was not found. Put a trusted GCC toolchain on PATH or specify its executable with --gcc.");
    }

    private static IEnumerable<string> FindMsysGcc()
    {
        string drive = Path.GetPathRoot(Environment.SystemDirectory)!;
        string[] toolchains = ["ucrt64", "mingw64", "mingw32"];
        return toolchains.Select(toolchain => Path.Combine(drive, "msys64", toolchain, "bin", "gcc.exe")).Where(File.Exists);
    }

    private static string? FindOnPath(string name) => FindAllOnPath(name).FirstOrDefault();

    private static IEnumerable<string> FindAllOnPath(string name)
    {
        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string directory = entry.Trim('"');
            if (!Path.IsPathFullyQualified(directory))
                continue;

            string candidate = Path.Combine(directory, name);
            if (File.Exists(candidate))
                yield return candidate;
        }
    }

    private static string RunTool(
        string executable, string workspace, string toolName, CancellationToken cancellationToken, params string[] args)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workspace,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string arg in args)
            start.ArgumentList.Add(arg);

        start.Environment["PATH"] = Path.GetDirectoryName(executable) + Path.PathSeparator + start.Environment["PATH"];
        start.Environment["TMP"] = workspace;
        start.Environment["TEMP"] = workspace;
        start.Environment["TMPDIR"] = workspace;
        foreach (string key in new[] { "GCC_EXEC_PREFIX", "COMPILER_PATH", "LIBRARY_PATH", "CPATH", "C_INCLUDE_PATH" })
            start.Environment.Remove(key);

        using Process process = Process.Start(start)
            ?? throw new NativeCompilationException($"Could not start {toolName}.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(CompilerTimeout);
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        Task<string> stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
            Task.WhenAll(stdout, stderr).WaitAsync(timeout.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
            }
            catch (InvalidOperationException) { }
            cancellationToken.ThrowIfCancellationRequested();
            throw new NativeCompilationException($"{toolName} timed out.");
        }

        if (process.ExitCode != 0)
        {
            string diagnostic = stderr.Result.Trim();
            if (diagnostic.Length == 0)
                diagnostic = stdout.Result.Trim();
            throw new NativeCompilationException($"{toolName} failed (exit code {process.ExitCode}).{Environment.NewLine}{diagnostic}".TrimEnd());
        }

        return stdout.Result;
    }

    private static void VerifyExecutable(string binary, NativeArchitecture architecture)
    {
        using var file = File.OpenRead(binary);
        byte[] expected = OperatingSystem.IsWindows() && !IsLinuxTarget(architecture)
            ? "MZ"u8.ToArray() : [0x7f, (byte)'E', (byte)'L', (byte)'F'];
        Span<byte> actual = stackalloc byte[expected.Length];
        if (file.ReadAtLeast(actual, actual.Length, throwOnEndOfStream: false) != expected.Length ||
            !actual.SequenceEqual(expected))
            throw new NativeCompilationException("The compiler did not produce the expected native executable.");

        if (architecture != NativeArchitecture.AnyCpu && !MatchesArchitecture(file, architecture))
            throw new NativeCompilationException($"The compiler did not produce the requested {architecture.ToString().ToLowerInvariant()} executable.");
    }

    private static bool MatchesArchitecture(Stream file, NativeArchitecture architecture)
    {
        file.Position = 0;
        bool x64 = architecture == NativeArchitecture.X64;
        if (OperatingSystem.IsWindows() && !IsLinuxTarget(architecture))
        {
            try
            {
                using var pe = new PEReader(file, PEStreamOptions.LeaveOpen);
                return pe.PEHeaders.CoffHeader.Machine == (x64 ? Machine.Amd64 : Machine.I386) &&
                    pe.PEHeaders.PEHeader?.Magic == (x64 ? PEMagic.PE32Plus : PEMagic.PE32);
            }
            catch (BadImageFormatException)
            {
                return false;
            }
        }

        int machine = architecture switch
        {
            NativeArchitecture.X86 => 3,
            NativeArchitecture.X64 => 62,
            NativeArchitecture.Arm64 => 183,
            NativeArchitecture.RiscV64 => 243,
            _ => throw new ArgumentOutOfRangeException(nameof(architecture))
        };
        Span<byte> header = stackalloc byte[20];
        return file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length &&
            header[4] == (architecture == NativeArchitecture.X86 ? 1 : 2) && header[5] == 1 &&
            BinaryPrimitives.ReadUInt16LittleEndian(header[18..]) == machine;
    }

    private static (uint LoadAddress, uint EntryAddress) VerifyBootImage(string image, bool hardwarePreview)
    {
        using FileStream file = File.OpenRead(image);
        Span<byte> header = stackalloc byte[hardwarePreview ? 48 : 32];
        if (file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) != header.Length)
            throw new NativeCompilationException("The freestanding boot image is missing its Multiboot header.");

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(header);
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        uint checksum = BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);
        uint headerAddress = BinaryPrimitives.ReadUInt32LittleEndian(header[12..]);
        uint loadAddress = BinaryPrimitives.ReadUInt32LittleEndian(header[16..]);
        uint entryAddress = BinaryPrimitives.ReadUInt32LittleEndian(header[28..]);
        uint expectedFlags = hardwarePreview ? 0x10007u : 0x10000u;
        if (magic != 0x1BADB002 || flags != expectedFlags || unchecked(magic + flags + checksum) != 0 ||
            headerAddress != 0x100000 || loadAddress != headerAddress ||
            entryAddress < loadAddress + header.Length || entryAddress - loadAddress >= file.Length)
            throw new NativeCompilationException("The freestanding boot image has an invalid Multiboot header.");
        if (hardwarePreview && (BinaryPrimitives.ReadUInt32LittleEndian(header[32..]) != 0 ||
            BinaryPrimitives.ReadUInt32LittleEndian(header[36..]) != FreestandingVisualLayout.ScreenWidth ||
            BinaryPrimitives.ReadUInt32LittleEndian(header[40..]) != FreestandingVisualLayout.ScreenHeight ||
            BinaryPrimitives.ReadUInt32LittleEndian(header[44..]) != 32))
            throw new NativeCompilationException("The hardware preview image has an invalid Multiboot framebuffer request.");
        return (loadAddress, entryAddress);
    }

    private static void Publish(
        string binary, string output, string directory, bool executable, bool overwriteExistingFile,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Stage beside the target so moving the finished file never crosses volumes.
        string staging = Path.Combine(directory, $".arcticc-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var copy = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                using FileStream original = File.OpenRead(binary);
                original.CopyTo(copy);
            }

            if (executable && !OperatingSystem.IsWindows())
                File.SetUnixFileMode(staging, File.GetUnixFileMode(binary));

            cancellationToken.ThrowIfCancellationRequested();
            try { File.Move(staging, output, overwrite: overwriteExistingFile); }
            catch (IOException) when (OutputBlocksPublication(output, overwriteExistingFile))
            {
                throw ExistingOutput(output);
            }
            created = false;
        }
        finally
        {
            if (created)
                DeleteTemporaryFile(staging);
        }
    }

    private static bool OutputBlocksPublication(string output, bool overwriteExistingFile) =>
        Directory.Exists(output) || (!overwriteExistingFile && File.Exists(output));

    private static NativeCompilationException ExistingOutput(string output) =>
        new($"The output already exists: '{output}'. Choose a new filename; existing files are never overwritten.");

    private static void DeleteTemporaryFile(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
