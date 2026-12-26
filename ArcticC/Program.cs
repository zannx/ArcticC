using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using ArcticC.Compiler;
using ArcticC.Projects;
using ArcticC.Syntax;
using ArcticC.Tooling;
using RuntimeInterpreter = ArcticC.Runtime.Interpreter;
using SyntaxLexer = ArcticC.Syntax.Lexer;
using SyntaxParser = ArcticC.Syntax.Parser;

namespace ArcticC
{
    public static class Program
    {
        private const int Success = 0;
        private const int LanguageError = 1;
        private const int UsageOrIoError = 2;
        private const int MaxAstDisplayDepth = 64;

        public static int Main(string[] args)
        {
            if (args.Length != 0 && args[0] == "--safe-worker") return SafeRun.Worker(args[1..]);
            if (args.Length > 0 && (EqualsCommand(args[0], "desktop") ||
                ((EqualsCommand(args[0], "run") || EqualsCommand(args[0], "check"))
                    && args.TakeWhile(arg => arg != "--").Contains("--safe"))))
            {
                if (Console.IsInputRedirected) Console.InputEncoding = new UTF8Encoding(false);
                if (Console.IsOutputRedirected) Console.OutputEncoding = new UTF8Encoding(false);
            }
            // Like LSP and DAP, the native compiler owns the byte streams.
            // Parse its command line before the managed help and tracing options.
            if (args.Length > 0 && EqualsCommand(args[0], "selfhost"))
                return SelfHostCommand.Run(args.AsSpan(1), Console.Error);
            // Older direct compiler invocations also accepted raw streams and
            // low-level options after this prefix. Keep those byte streams intact.
            if (args.Length >= 3 && EqualsCommand(args[0], "compile")
                && args[1] == "--backend" && EqualsCommand(args[2], "self")
                && (args.Length == 3 || args.Skip(3).Any(arg => arg is "--check" or "--emit-ir"
                    or "--sources" or "--no-opt" or "--help" or "--version")))
                return SelfHostCommand.Run(args.AsSpan(3), Console.Error);

            // LSP and DAP frames count UTF-8 bytes. Bypass console text encodings and
            // newline translation even when the editor launches us on Windows.
            if (args.Length == 1 && EqualsCommand(args[0], "lsp"))
                return LanguageServer.Run(Console.OpenStandardInput(), Console.OpenStandardOutput(), Console.Error);
            if (args.Length == 1 && EqualsCommand(args[0], "dap"))
                return DebugAdapter.Run(Console.OpenStandardInput(), Console.OpenStandardOutput(), Console.Error);
            // The publish confirmation must show the exact spelling even in legacy Windows consoles.
            if (args.Length > 0 && EqualsCommand(args[0], "github"))
            {
                if (Console.IsOutputRedirected)
                {
                    using var preview = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
                    return Run(args, Console.In, preview, Console.Error);
                }
                Encoding original = Console.OutputEncoding;
                try
                {
                    Console.OutputEncoding = new UTF8Encoding(false);
                    return Run(args, Console.In, Console.Out, Console.Error);
                }
                finally { Console.OutputEncoding = original; }
            }
            return Run(
                args,
                Console.In,
                Console.Out,
                Console.Error,
                interactive: !Console.IsInputRedirected);
        }

        public static int Run(
            string[] args,
            TextReader input,
            TextWriter output,
            TextWriter error,
            bool interactive = false)
        {
            if (args.Length == 0)
            {
                return RunRepl(input, output, error, interactive);
            }

            int separatorIndex = Array.IndexOf(args, "--");
            bool hasProgramArgumentSeparator = separatorIndex >= 0;
            string[] commandArguments = hasProgramArgumentSeparator
                ? args[..separatorIndex]
                : args;
            string[] programArguments = hasProgramArgumentSeparator
                ? args[(separatorIndex + 1)..]
                : [];

            if (commandArguments.Length == 0)
                return UsageError(error, "Missing command.");

            if (EqualsCommand(commandArguments[0], "pkg") || EqualsCommand(commandArguments[0], "install") ||
                EqualsCommand(commandArguments[0], "new") || EqualsCommand(commandArguments[0], "github"))
            {
                if (hasProgramArgumentSeparator)
                    return UsageError(error, "Program arguments are only valid with the run command.");
                return commandArguments[0].ToLowerInvariant() switch
                {
                    "github" => GitHubCommand.Run(commandArguments[1..], input, output, error),
                    "new" => NewCommand.Run(commandArguments.AsSpan(1), output, error),
                    "install" => PackageCommand.Run(["install", .. commandArguments[1..]], output, error),
                    _ => PackageCommand.Run(commandArguments[1..], output, error)
                };
            }

            if (commandArguments.Any(IsHelpOption))
            {
                WriteHelp(output);
                return Success;
            }

            if (commandArguments.Length == 1 && IsVersionOption(commandArguments[0]))
            {
                output.WriteLine($"ArcticC {GetVersion()}");
                return Success;
            }

            string toolCommand = commandArguments[0].ToLowerInvariant();
            if ((toolCommand is "run" or "check") && commandArguments.Contains("--safe"))
                return SafeRun.Launch(commandArguments, programArguments, input, output, error);
            if (toolCommand is "graph" or "export" or "compile" or "image" or "new-system" or "disk" or "app" or "test" or "fmt" or "serve" or "desktop")
            {
                if (hasProgramArgumentSeparator)
                    return UsageError(error, "Program arguments are only valid with the run command.");

                ReadOnlySpan<string> options = commandArguments.AsSpan(1);
                return toolCommand switch
                {
                    "graph" => GraphCommand.Run(options, output, error),
                    "export" => ExportCommand.Run(options, output, error),
                    "test" => TestCommand.Run(options, output, error),
                    "fmt" => FormatCommand.Run(options, output, error),
                    "serve" => RunServe(options, output, error),
                    "desktop" => DesktopCommand.Run(options, input, output, error),
                    "image" => RunImage(options, output, error),
                    "new-system" => RunNewSystem(options, output, error),
                    "disk" => RunDisk(options, output, error),
                    "app" => RunApp(options, output, error),
                    _ => RunCompile(options, output, error)
                };
            }

            var arguments = commandArguments.ToList();
            var trace = arguments.RemoveAll(argument =>
                string.Equals(argument, "--trace", StringComparison.OrdinalIgnoreCase)) > 0;

            if (arguments.Count == 0)
            {
                return UsageError(error, "Missing command.");
            }

            var command = arguments[0].ToLowerInvariant();
            if (command == "repl")
            {
                if (trace || arguments.Count != 1 || hasProgramArgumentSeparator)
                {
                    return UsageError(error, "Usage: arcticc repl");
                }

                return RunRepl(input, output, error, interactive);
            }

            if (command is not ("run" or "tokens" or "ast" or "api" or "check"))
            {
                return UsageError(error, $"Unknown command '{arguments[0]}'.");
            }

            if (trace && command != "run")
            {
                return UsageError(error, "The --trace option is only valid with the run command.");
            }

            if (hasProgramArgumentSeparator && command != "run")
                return UsageError(error, "Program arguments are only valid with the run command.");

            bool strict = command == "check" && arguments.Remove("--strict");
            if (arguments.Count != 2 || (strict && arguments[1] == "--strict"))
            {
                var options = command switch { "run" => " [--trace]", "check" => " [--strict]", _ => string.Empty };
                var argumentUsage = command == "run" ? " [-- <arg>...]" : string.Empty;
                return UsageError(
                    error,
                    $"Usage: arcticc {command}{options} <file|->{argumentUsage}");
            }

            return ExecuteCommand(
                command,
                arguments[1],
                trace,
                strict,
                input,
                output,
                error,
                programArguments);
        }

        private static int RunServe(ReadOnlySpan<string> args, TextWriter output, TextWriter error)
        {
            const string usage = "Usage: arcticc serve <project> [--pixels] [--host <IPv4 address>] [--port <port>]";
            string? projectPath = null;
            string? address = null;
            int? port = null;
            bool pixels = false;
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--pixels":
                        if (pixels)
                            return UsageError(error, usage);
                        pixels = true;
                        break;
                    case "--host":
                        if (address is not null || !TryReadCompileArgument(args, ref i, out address))
                            return UsageError(error, usage);
                        break;
                    case "--port":
                        if (port is not null || !TryReadCompileArgument(args, ref i, out string? value) ||
                            !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number is < 1 or > 65535)
                            return UsageError(error, usage);
                        port = number;
                        break;
                    default:
                        if (projectPath is not null || args[i].StartsWith('-') || string.IsNullOrWhiteSpace(args[i]))
                            return UsageError(error, usage);
                        projectPath = args[i];
                        break;
                }
            }

            if (projectPath is null)
                return UsageError(error, usage);
            using var cancellation = new CancellationTokenSource();
            ConsoleCancelEventHandler stop = (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellation.Cancel();
            };
            Console.CancelKeyPress += stop;
            try
            {
                var project = ProjectWorkspace.Open(projectPath);
                string host = address ?? "127.0.0.1";
                Task serve = pixels
                    ? FreestandingBootPreview.RunBrowserAsync(project.RootPath, host, port ?? 8080, output, cancellation.Token)
                    : VisualProjectHost.RunAsync(project.RootPath, host, port ?? 8080, output, cancellation.Token);
                serve.GetAwaiter().GetResult();
                return Success;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                return Success;
            }
            catch (LanguageException exception)
            {
                SourceSpan span = exception.Span;
                error.WriteLine($"{span.FilePath ?? projectPath}:{span.Line}:{span.Column}: {exception.Message}");
                return LanguageError;
            }
            catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException or
                System.Net.Sockets.SocketException or ProjectManifestException or VisualMarkupException or
                NativeCompilationException or System.ComponentModel.Win32Exception)
            {
                return UsageError(error, exception.Message);
            }
            finally
            {
                Console.CancelKeyPress -= stop;
            }
        }

        private static int RunCompile(ReadOnlySpan<string> args, TextWriter output, TextWriter error)
        {
            const string usage = "Usage: arcticc compile <file> [--backend auto|self|gcc|aot|bytecode] [--verbose] [--debug] [--incremental] [--target native|freestanding] [--layout <file.arcticui>] [--boot-layout <file.arcticui>] [--desktop-layout <file.arcticui>] [--keyboard us|sl] [--arch anycpu|x86|x64|arm64|riscv64] [-o <output>] [--gcc <path>]";
            string? backend = null;
            bool verbose = false;
            string? source = null;
            string? destination = null;
            string? gcc = null;
            string? targetName = null;
            string? architectureName = null;
            string? layoutPath = null;
            string? bootLayoutPath = null;
            string? desktopLayoutPath = null;
            string? keyboard = null;
            bool debug = false;
            bool incremental = false;

            for (int i = 0; i < args.Length; i++)
            {
                string argument = args[i];
                switch (argument)
                {
                    case "-o":
                    case "--output":
                        if (destination is not null || !TryReadCompileArgument(args, ref i, out destination))
                            return UsageError(error, "Specify one output path with -o or --output.");
                        break;

                    case "--gcc":
                        if (gcc is not null || !TryReadCompileArgument(args, ref i, out gcc))
                            return UsageError(error, "Specify one GCC executable path with --gcc.");
                        break;

                    case "--backend":
                        if (backend is not null || !TryReadCompileArgument(args, ref i, out backend)
                            || backend is not ("auto" or "self" or "gcc" or "aot" or "bytecode"))
                            return UsageError(error, "Specify --backend once with auto, self, gcc, aot or bytecode.");
                        break;

                    case "--verbose":
                        if (verbose)
                            return UsageError(error, "Specify --verbose only once.");
                        verbose = true;
                        break;

                    case "--target":
                        if (targetName is not null || !TryReadCompileArgument(args, ref i, out targetName) ||
                            targetName is not ("native" or "freestanding"))
                            return UsageError(error, "Specify one compilation target: native or freestanding.");
                        break;

                    case "--arch":
                        if (architectureName is not null || !TryReadCompileArgument(args, ref i, out architectureName) ||
                            architectureName is not ("anycpu" or "x86" or "x64" or "arm64" or "riscv64"))
                            return UsageError(error, "Specify one native architecture: anycpu, x86, x64, arm64 or riscv64.");
                        break;

                    case "--layout":
                        if (layoutPath is not null || !TryReadCompileArgument(args, ref i, out layoutPath))
                            return UsageError(error, "Specify one visual layout with --layout.");
                        break;

                    case "--boot-layout":
                        if (bootLayoutPath is not null || !TryReadCompileArgument(args, ref i, out bootLayoutPath))
                            return UsageError(error, "Specify one boot screen layout with --boot-layout.");
                        break;

                    case "--desktop-layout":
                        if (desktopLayoutPath is not null || !TryReadCompileArgument(args, ref i, out desktopLayoutPath))
                            return UsageError(error, "Specify one desktop layout with --desktop-layout.");
                        break;

                    case "--keyboard":
                        if (keyboard is not null || !TryReadCompileArgument(args, ref i, out keyboard) ||
                            keyboard is not ("us" or "sl"))
                            return UsageError(error, "Specify one keyboard layout: us or sl.");
                        break;

                    case "--incremental":
                        if (incremental)
                            return UsageError(error, "Specify --incremental only once.");
                        incremental = true;
                        break;

                    case "--debug":
                        if (debug)
                            return UsageError(error, "Specify --debug only once.");
                        debug = true;
                        break;

                    default:
                        if (source is not null || argument.StartsWith('-') || string.IsNullOrWhiteSpace(argument))
                            return UsageError(error, usage);
                        source = argument;
                        break;
                }
            }

            if (source is null)
                return UsageError(error, usage);
            if (targetName == "freestanding" && architectureName is not null)
                return UsageError(error, "--arch is only supported for the native target.");
            if (targetName == "freestanding" && incremental)
                return UsageError(error, "--incremental is only supported for the native target.");
            if (targetName != "freestanding" && layoutPath is not null)
                return UsageError(error, "--layout is only supported for the freestanding target.");
            if (layoutPath is null && (bootLayoutPath is not null || desktopLayoutPath is not null || keyboard is not null))
                return UsageError(error, "Specify --layout for freestanding boot, desktop, or keyboard options.");

            try
            {
                var target = targetName == "freestanding" ? CompilationTarget.Freestanding : CompilationTarget.Native;
                var architecture = architectureName switch
                {
                    "x86" => NativeArchitecture.X86,
                    "x64" => NativeArchitecture.X64,
                    "arm64" => NativeArchitecture.Arm64,
                    "riscv64" => NativeArchitecture.RiscV64,
                    _ => NativeArchitecture.AnyCpu,
                };
                source = ProjectWorkspace.ResolveEntry(source);
                string binary = NativeCompiler.Compile(source, destination, gcc, target, debug,
                    architecture: architecture, layoutPath: layoutPath, bootLayoutPath: bootLayoutPath,
                    slovenianKeyboard: keyboard == "sl", desktopLayoutPath: desktopLayoutPath,
                    incremental: incremental, reportBuild: incremental || verbose ? output.WriteLine : null,
                    backend: backend switch
                    {
                        "self" => CompilerBackend.Self,
                        "aot" => CompilerBackend.Aot,
                        "bytecode" => CompilerBackend.Bytecode,
                        "gcc" => CompilerBackend.Gcc,
                        _ => CompilerBackend.Auto,
                    }, reportBackend: verbose ? output.WriteLine : null);
                if (backend != "self" || verbose)
                    output.WriteLine($"Compiled: {binary}");
                return Success;
            }
            catch (LanguageException exception)
            {
                WriteLanguageDiagnostic(error, source, exception);
                return LanguageError;
            }
            catch (Exception exception) when (exception is NativeCompilationException or VisualMarkupException
                or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or Win32Exception)
            {
                WriteDiagnostic(error, source, 1, 1, exception.Message);
                return UsageOrIoError;
            }
        }

        private static int RunNewSystem(ReadOnlySpan<string> args, TextWriter output, TextWriter error)
        {
            const string usage = "Usage: arcticc new-system <destination>";
            if (args.Length != 1 || string.IsNullOrWhiteSpace(args[0]) || args[0].StartsWith('-'))
                return UsageError(error, usage);

            string destination = args[0];
            try
            {
                string directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
                string? parent = Path.GetDirectoryName(directory);
                if (parent is null)
                    return UsageError(error, "Specify a new project directory inside an existing directory.");

                ProjectWorkspace project = ProjectWorkspace.Create(parent, Path.GetFileName(directory),
                    ProjectTemplate.FreestandingSystem);
                output.WriteLine($"Created system: {project.ManifestPath}");
                return Success;
            }
            catch (Exception exception) when (exception is ProjectManifestException or IOException or
                UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                WriteDiagnostic(error, destination, 1, 1, exception.Message);
                return UsageOrIoError;
            }
        }

        private static int RunDisk(ReadOnlySpan<string> args, TextWriter output, TextWriter error)
        {
            if (args.Length != 2 || args[0] != "init" || string.IsNullOrWhiteSpace(args[1]) || args[1].StartsWith('-'))
                return UsageError(error, "Usage: arcticc disk init <image>");

            string path = args[1];
            try
            {
                string image = FreestandingDiskImage.Initialize(path);
                output.WriteLine($"Created storage image: {image}");
                return Success;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                ArgumentException or NotSupportedException)
            {
                WriteDiagnostic(error, path, 1, 1, exception.Message);
                return UsageOrIoError;
            }
        }

        private static int RunApp(ReadOnlySpan<string> args, TextWriter output, TextWriter error)
        {
            const string usage = "Usage: arcticc app build <source> [-o <package.acapp>] [--gcc <path>] [--force] " +
                "[--name <name> --version <version> [--icon app|counter|tool|document]]\n" +
                "       arcticc app script <package.acapp> <C:\\guest\\path.acapp>";
            if (args.Length == 3 && args[0] == "script")
            {
                try
                {
                    ProcessPackage.WriteTransferScript(output, args[1], args[2]);
                    return Success;
                }
                catch (Exception exception) when (exception is NativeCompilationException or IOException or
                    UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    WriteDiagnostic(error, args[1], 1, 1, exception.Message);
                    return UsageOrIoError;
                }
            }
            if (args.Length < 2 || args[0] != "build" || args[1].StartsWith('-') || string.IsNullOrWhiteSpace(args[1]))
                return UsageError(error, usage);

            string source = args[1];
            string? destination = null;
            string? gcc = null;
            string? name = null;
            string? version = null;
            string? icon = null;
            bool replace = false;
            for (int i = 2; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-o":
                    case "--output":
                        if (destination is not null || !TryReadCompileArgument(args, ref i, out destination))
                            return UsageError(error, usage);
                        break;
                    case "--gcc":
                        if (gcc is not null || !TryReadCompileArgument(args, ref i, out gcc))
                            return UsageError(error, usage);
                        break;
                    case "--name":
                        if (name is not null || !TryReadCompileArgument(args, ref i, out name))
                            return UsageError(error, usage);
                        break;
                    case "--version":
                        if (version is not null || !TryReadCompileArgument(args, ref i, out version))
                            return UsageError(error, usage);
                        break;
                    case "--icon":
                        if (icon is not null || !TryReadCompileArgument(args, ref i, out icon))
                            return UsageError(error, usage);
                        break;
                    case "--force" when !replace:
                        replace = true;
                        break;
                    default:
                        return UsageError(error, usage);
                }
            }

            if ((name is null) != (version is null) || (name is null && icon is not null))
                return UsageError(error, usage);

            using var cancellation = new CancellationTokenSource();
            ConsoleCancelEventHandler stop = (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellation.Cancel();
            };
            Console.CancelKeyPress += stop;
            try
            {
                ProcessPackageMetadata? metadata = name is null ? null : new(name, version!, ProcessPackageMetadata.ParseIcon(icon ?? "app"));
                string path = NativeCompiler.CompileProcessPackage(source, destination, gcc, cancellation.Token, replace, metadata);
                output.WriteLine($"Built application package: {path}");
                return Success;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                return UsageError(error, "Application build canceled.");
            }
            catch (LanguageException exception)
            {
                WriteLanguageDiagnostic(error, source, exception);
                return LanguageError;
            }
            catch (Exception exception) when (exception is NativeCompilationException or IOException or
                UnauthorizedAccessException or ArgumentException or NotSupportedException or Win32Exception)
            {
                WriteDiagnostic(error, source, 1, 1, exception.Message);
                return UsageOrIoError;
            }
            finally
            {
                Console.CancelKeyPress -= stop;
            }
        }

        private static int RunImage(ReadOnlySpan<string> args, TextWriter output, TextWriter error)
        {
            const string usage = "Usage: arcticc image <project> [--format bin|elf] [--hardware-preview] [-o <output>] [--gcc <path>] [--keyboard us|sl]";
            string? projectPath = null;
            string? destination = null;
            string? gcc = null;
            string? keyboard = null;
            string? format = null;
            bool hardwarePreview = false;
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-o":
                    case "--output":
                        if (destination is not null || !TryReadCompileArgument(args, ref i, out destination))
                            return UsageError(error, usage);
                        break;
                    case "--gcc":
                        if (gcc is not null || !TryReadCompileArgument(args, ref i, out gcc))
                            return UsageError(error, usage);
                        break;
                    case "--keyboard":
                        if (keyboard is not null || !TryReadCompileArgument(args, ref i, out keyboard) ||
                            keyboard is not ("us" or "sl"))
                            return UsageError(error, usage);
                        break;
                    case "--format":
                        if (format is not null || !TryReadCompileArgument(args, ref i, out format) ||
                            format is not ("bin" or "elf"))
                            return UsageError(error, usage);
                        break;
                    case "--hardware-preview":
                        if (hardwarePreview)
                            return UsageError(error, usage);
                        hardwarePreview = true;
                        break;
                    default:
                        if (projectPath is not null || args[i].StartsWith('-') || string.IsNullOrWhiteSpace(args[i]))
                            return UsageError(error, usage);
                        projectPath = args[i];
                        break;
                }
            }

            if (projectPath is null)
                return UsageError(error, usage);
            if (hardwarePreview && format == "elf")
                return UsageError(error, "--hardware-preview requires the bin image format.");
            using var cancellation = new CancellationTokenSource();
            ConsoleCancelEventHandler stop = (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellation.Cancel();
            };
            Console.CancelKeyPress += stop;
            try
            {
                string image = FreestandingProjectImage.Build(projectPath, destination, gcc, cancellation.Token,
                    slovenianKeyboard: keyboard is null ? null : keyboard == "sl",
                    format: format == "elf" ? BootImageFormat.Elf : BootImageFormat.Multiboot, hardwarePreview: hardwarePreview);
                output.WriteLine($"Built image: {image}");
                return Success;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                return UsageError(error, "Image build canceled.");
            }
            catch (LanguageException exception)
            {
                WriteLanguageDiagnostic(error, projectPath, exception);
                return LanguageError;
            }
            catch (Exception exception) when (exception is ProjectManifestException or NativeCompilationException or
                VisualMarkupException or IOException or UnauthorizedAccessException or ArgumentException or
                NotSupportedException or Win32Exception)
            {
                WriteDiagnostic(error, projectPath, 1, 1, exception.Message);
                return UsageOrIoError;
            }
            finally
            {
                Console.CancelKeyPress -= stop;
            }
        }

        private static bool TryReadCompileArgument(ReadOnlySpan<string> args, ref int index, out string? value)
        {
            value = null;
            if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]) || args[index + 1].StartsWith('-'))
                return false;

            value = args[++index];
            return true;
        }

        private static int ExecuteCommand(
            string command,
            string sourceArgument,
            bool trace,
            bool strict,
            TextReader input,
            TextWriter output,
            TextWriter error,
            IReadOnlyList<string> programArguments)
        {
            string source;
            string? sourcePath = sourceArgument == "-" ? null : sourceArgument;
            string sourceName = sourcePath ?? "<stdin>";

            try
            {
                if (sourcePath != null && command is "run" or "check" or "api")
                    sourceName = sourcePath = ProjectWorkspace.ResolveEntry(sourcePath);
                source = sourcePath is null
                    ? input.ReadToEnd()
                    : File.ReadAllText(sourcePath);
            }
            catch (Exception exception) when (exception is IOException ||
                                              exception is UnauthorizedAccessException ||
                                              exception is ArgumentException ||
                                              exception is NotSupportedException)
            {
                WriteDiagnostic(error, sourceName, 1, 1, exception.Message);
                return UsageOrIoError;
            }

            return command switch
            {
                "run" => RunSource(
                    source,
                    sourceName,
                    trace,
                    output,
                    error,
                    sourcePath is null ? TextReader.Null : input,
                    programArguments,
                    sourcePath),
                "tokens" => WriteTokens(source, sourceName, output, error),
                "ast" => WriteAst(source, sourceName, output, error),
                "api" => InspectSource(source, sourceName, output, error, WriteModuleApi),
                "check" => CheckSource(source, sourcePath, sourceName, strict, output, error),
                _ => UsageError(error, $"Unknown command '{command}'."),
            };
        }

        private static int CheckSource(
            string source,
            string? sourcePath,
            string sourceName,
            bool strict,
            TextWriter output,
            TextWriter error)
        {
            if (SourceCheck.FindError(source, sourcePath, strict: strict) is { } diagnostic)
            {
                WriteLanguageDiagnostic(error, sourceName, diagnostic.Span, diagnostic.Message);
                return LanguageError;
            }

            output.WriteLine(strict ? "Syntax, imports and semantic checks OK." : "Syntax and imports OK.");
            return Success;
        }

        private static int RunSource(
            string source,
            string sourceName,
            bool trace,
            TextWriter output,
            TextWriter error,
            TextReader runtimeInput,
            IReadOnlyList<string> programArguments,
            string? sourcePath = null)
        {
            var stopwatch = Stopwatch.StartNew();

            try
            {
                IReadOnlyList<Token> tokens = SyntaxLexer.Tokenize(source);
                if (trace)
                {
                    error.WriteLine("trace: tokens");
                    WriteTokenList(tokens, error);
                }

                IReadOnlyList<Statement> statements = SyntaxParser.Parse(tokens);
                if (trace)
                {
                    error.WriteLine("trace: ast");
                    WriteStatementList(statements, error);
                }

                // A fresh interpreter keeps repeated REPL executions independent.
                var interpreter = new RuntimeInterpreter(output, runtimeInput, error, programArguments);
                interpreter.Execute(statements, sourcePath);

                stopwatch.Stop();
                if (trace)
                {
                    var elapsed = stopwatch.Elapsed.TotalMilliseconds
                        .ToString("0.###", CultureInfo.InvariantCulture);
                    error.WriteLine($"trace: completed in {elapsed} ms");
                }

                return Success;
            }
            catch (LanguageException exception)
            {
                WriteLanguageDiagnostic(error, sourceName, exception);
                return LanguageError;
            }
            catch (Exception exception)
            {
                WriteDiagnostic(error, sourceName, 1, 1, exception.Message);
                return LanguageError;
            }
        }

        private static int WriteTokens(
            string source,
            string sourceName,
            TextWriter output,
            TextWriter error)
        {
            try
            {
                WriteTokenList(SyntaxLexer.Tokenize(source), output);
                return Success;
            }
            catch (LanguageException exception)
            {
                WriteLanguageDiagnostic(error, sourceName, exception);
                return LanguageError;
            }
            catch (Exception exception)
            {
                WriteDiagnostic(error, sourceName, 1, 1, exception.Message);
                return LanguageError;
            }
        }

        private static int WriteAst(
            string source,
            string sourceName,
            TextWriter output,
            TextWriter error) =>
            InspectSource(source, sourceName, output, error, WriteStatementList);

        private static int InspectSource(
            string source,
            string sourceName,
            TextWriter output,
            TextWriter error,
            Action<IReadOnlyList<Statement>, TextWriter> write)
        {
            try
            {
                IReadOnlyList<Token> tokens = SyntaxLexer.Tokenize(source);
                write(SyntaxParser.Parse(tokens), output);
                return Success;
            }
            catch (LanguageException exception)
            {
                WriteLanguageDiagnostic(error, sourceName, exception);
                return LanguageError;
            }
            catch (Exception exception)
            {
                WriteDiagnostic(error, sourceName, 1, 1, exception.Message);
                return LanguageError;
            }
        }

        private static void WriteModuleApi(IReadOnlyList<Statement> statements, TextWriter output)
        {
            foreach (ModuleApiDeclaration declaration in ModuleApi.GetDeclarations(statements))
                output.WriteLine(declaration.DeclarationText);
        }

        private static void WriteTokenList(IReadOnlyList<Token> tokens, TextWriter output)
        {
            foreach (Token token in tokens)
            {
                int line = Math.Max(1, token.Span.Line);
                int column = Math.Max(1, token.Span.Column);
                output.WriteLine($"{line}:{column} {token.Kind} \"{Escape(token.Lexeme)}\"");
            }
        }

        private static void WriteStatementList(
            IReadOnlyList<Statement> statements,
            TextWriter output)
        {
            if (statements.Count == 0)
            {
                output.WriteLine("<empty>");
                return;
            }

            foreach (Statement statement in statements)
            {
                WriteStatement(statement, output, indent: 0, depth: 0);
            }
        }

        private static void WriteStatement(
            Statement statement,
            TextWriter output,
            int indent,
            int depth)
        {
            if (depth >= MaxAstDisplayDepth)
            {
                WriteIndented(output, indent, "<maximum display depth reached>");
                return;
            }

            switch (statement)
            {
                case ImportStatement import:
                    string alias = import.Alias is null ? string.Empty : $" as {import.Alias}";
                    WriteNode(output, indent, $"Import \"{Escape(import.Path)}\"{alias}", import.Span);
                    break;

                case AssignmentStatement assignment:
                    string annotation = assignment.DeclaredType is { } declared ? $": {declared.DisplayName}" : "";
                    WriteNode(output, indent, $"Assignment {DisplayBinding(assignment.Name)}{annotation}", assignment.Span);
                    WriteExpression(assignment.Value, output, indent + 1, depth + 1);
                    break;

                case IndexAssignmentStatement assignment:
                    WriteNode(output, indent, "Index assignment", assignment.Span);
                    WriteExpression(assignment.Target, output, indent + 1, depth + 1);
                    WriteExpression(assignment.Index, output, indent + 1, depth + 1);
                    WriteExpression(assignment.Value, output, indent + 1, depth + 1);
                    break;

                case MemberAssignmentStatement assignment:
                    WriteNode(output, indent, $"Member assignment {assignment.Name}", assignment.Span);
                    WriteExpression(assignment.Target, output, indent + 1, depth + 1);
                    WriteExpression(assignment.Value, output, indent + 1, depth + 1);
                    break;

                case BlockStatement block:
                    WriteNode(output, indent, $"Block ({block.Statements.Count} statement(s))", block.Span);
                    foreach (Statement child in block.Statements)
                    {
                        WriteStatement(child, output, indent + 1, depth + 1);
                    }
                    break;

                case IfStatement conditional:
                    WriteNode(output, indent, "If", conditional.Span);
                    WriteIndented(output, indent + 1, "Condition");
                    WriteExpression(conditional.Condition, output, indent + 2, depth + 1);
                    WriteIndented(output, indent + 1, "Then");
                    WriteStatement(conditional.Then, output, indent + 2, depth + 1);
                    if (conditional.Else is not null)
                    {
                        WriteIndented(output, indent + 1, "Else");
                        WriteStatement(conditional.Else, output, indent + 2, depth + 1);
                    }
                    break;

                case WhileStatement loop:
                    WriteNode(output, indent, "While", loop.Span);
                    WriteIndented(output, indent + 1, "Condition");
                    WriteExpression(loop.Condition, output, indent + 2, depth + 1);
                    WriteIndented(output, indent + 1, "Body");
                    WriteStatement(loop.Body, output, indent + 2, depth + 1);
                    break;

                case ForStatement loop:
                    WriteNode(output, indent, "For", loop.Span);
                    WriteIndented(output, indent + 1, "Initializer");
                    if (loop.Initializer is null)
                    {
                        WriteIndented(output, indent + 2, "<empty>");
                    }
                    else
                    {
                        WriteStatement(loop.Initializer, output, indent + 2, depth + 1);
                    }

                    WriteIndented(output, indent + 1, "Condition");
                    if (loop.Condition is null)
                    {
                        WriteIndented(output, indent + 2, "<empty>");
                    }
                    else
                    {
                        WriteExpression(loop.Condition, output, indent + 2, depth + 1);
                    }

                    WriteIndented(output, indent + 1, "Increment");
                    if (loop.Increment is null)
                    {
                        WriteIndented(output, indent + 2, "<empty>");
                    }
                    else
                    {
                        WriteStatement(loop.Increment, output, indent + 2, depth + 1);
                    }

                    WriteIndented(output, indent + 1, "Body");
                    WriteStatement(loop.Body, output, indent + 2, depth + 1);
                    break;

                case BreakStatement breakStatement:
                    WriteNode(output, indent, "Break", breakStatement.Span);
                    break;

                case ContinueStatement continueStatement:
                    WriteNode(output, indent, "Continue", continueStatement.Span);
                    break;

                case FallthroughStatement fallthrough:
                    WriteNode(output, indent, "Fallthrough", fallthrough.Span);
                    break;

                case SwitchStatement selection:
                    WriteNode(output, indent, "Switch", selection.Span);
                    WriteIndented(output, indent + 1, "Value");
                    WriteExpression(selection.Value, output, indent + 2, depth + 1);
                    foreach (SwitchArm arm in selection.Arms)
                    {
                        WriteSwitchArm(arm, output, indent + 1, depth + 1);
                    }
                    break;

                case FunctionStatement function:
                    string declaration = function.IsExported ? "Exported function" : "Function";
                    WriteNode(
                        output,
                        indent,
                        $"{declaration} {ModuleApi.FormatSignature(function.Name, function.Parameters, function.Defaults, function.ParameterTypes, function.ReturnType)}",
                        function.Span);
                    WriteStatement(function.Body, output, indent + 1, depth + 1);
                    break;

                case TypeStatement type:
                    string typeDeclaration = type.IsExported ? "Exported type" : "Type";
                    var fields = ModuleApi.FormatParameters(type.Fields, [], type.FieldTypes);
                    WriteNode(output, indent, $"{typeDeclaration} {type.Name} ({string.Join(", ", fields)})", type.Span);
                    break;

                case ReturnStatement returnStatement:
                    WriteNode(output, indent, "Return", returnStatement.Span);
                    if (returnStatement.Value is not null)
                    {
                        WriteExpression(returnStatement.Value, output, indent + 1, depth + 1);
                    }
                    break;

                case ExpressionStatement expressionStatement:
                    WriteNode(output, indent, "ExpressionStatement", expressionStatement.Span);
                    WriteExpression(expressionStatement.Expression, output, indent + 1, depth + 1);
                    break;

                default:
                    WriteNode(output, indent, statement.GetType().Name, statement.Span);
                    break;
            }
        }

        private static void WriteSwitchArm(
            SwitchArm arm,
            TextWriter output,
            int indent,
            int depth)
        {
            if (depth >= MaxAstDisplayDepth)
            {
                WriteIndented(output, indent, "<maximum display depth reached>");
                return;
            }

            if (arm.Label is null)
            {
                WriteNode(output, indent, "Default", arm.Span);
            }
            else
            {
                WriteNode(output, indent, "Case", arm.Span);
                WriteIndented(output, indent + 1, "Label");
                WriteExpression(arm.Label, output, indent + 2, depth + 1);
            }

            WriteIndented(output, indent + 1, "Body");
            WriteStatement(arm.Body, output, indent + 2, depth + 1);
        }

        private static void WriteExpression(
            Expression expression,
            TextWriter output,
            int indent,
            int depth)
        {
            if (depth >= MaxAstDisplayDepth)
            {
                WriteIndented(output, indent, "<maximum display depth reached>");
                return;
            }

            switch (expression)
            {
                case LiteralExpression literal:
                    WriteNode(output, indent, $"Literal {FormatLiteral(literal.Value)}", literal.Span);
                    break;

                case NameExpression name:
                    WriteNode(output, indent, $"Name {DisplayBinding(name.Name)}", name.Span);
                    break;

                case ArrayExpression array:
                    WriteNode(output, indent, $"Array ({array.Elements.Count} elements)", array.Span);
                    foreach (Expression element in array.Elements)
                        WriteExpression(element, output, indent + 1, depth + 1);
                    break;

                case IndexExpression index:
                    WriteNode(output, indent, "Index", index.Span);
                    WriteExpression(index.Target, output, indent + 1, depth + 1);
                    WriteExpression(index.Index, output, indent + 1, depth + 1);
                    break;

                case MemberExpression member:
                    WriteNode(output, indent, $"Member {member.Name}", member.Span);
                    WriteExpression(member.Target, output, indent + 1, depth + 1);
                    break;

                case UnaryExpression unary:
                    WriteNode(output, indent, $"Unary {unary.Operator}", unary.Span);
                    WriteExpression(unary.Operand, output, indent + 1, depth + 1);
                    break;

                case BinaryExpression binary:
                    WriteNode(output, indent, $"Binary {binary.Operator}", binary.Span);
                    WriteIndented(output, indent + 1, "Left");
                    WriteExpression(binary.Left, output, indent + 2, depth + 1);
                    WriteIndented(output, indent + 1, "Right");
                    WriteExpression(binary.Right, output, indent + 2, depth + 1);
                    break;

                case CallExpression call:
                    WriteNode(output, indent, $"Call {call.Name}", call.Span);
                    WriteCallArguments(call.Arguments, call.ArgumentNames, output, indent, depth);
                    break;

                case MemberCallExpression call:
                    WriteNode(output, indent, $"Member call {call.Name}", call.Span);
                    WriteExpression(call.Target, output, indent + 1, depth + 1);
                    WriteCallArguments(call.Arguments, call.ArgumentNames, output, indent, depth);
                    break;

                default:
                    WriteNode(output, indent, expression.GetType().Name, expression.Span);
                    break;
            }
        }

        private static string DisplayBinding(string name)
        {
            int suffix = name.IndexOf('$', 1);
            return suffix > 0 ? name[..suffix] : name;
        }

        private static void WriteCallArguments(
            IReadOnlyList<Expression> arguments, IReadOnlyList<string?> names, TextWriter output, int indent, int depth)
        {
            for (int index = 0; index < arguments.Count; index++)
            {
                string label = names.Count > 0 && names[index] is { } name ? $" ({name})" : "";
                WriteIndented(output, indent + 1, $"Argument {index + 1}{label}");
                WriteExpression(arguments[index], output, indent + 2, depth + 1);
            }
        }

        private static int RunRepl(
            TextReader input,
            TextWriter output,
            TextWriter error,
            bool interactive)
        {
            var source = new StringBuilder();

            if (interactive)
            {
                output.WriteLine($"ArcticC {GetVersion()} REPL");
                output.WriteLine("Enter source, then type 'run'. Type 'help' for REPL commands.");
            }

            while (true)
            {
                if (interactive)
                {
                    output.Write(source.Length == 0 ? "arcticc> " : "...> ");
                    output.Flush();
                }

                string? line = input.ReadLine();
                if (line is null)
                {
                    return Success;
                }

                string command = line.Trim();
                if (EqualsCommand(command, "exit") || EqualsCommand(command, "quit"))
                {
                    return Success;
                }

                if (EqualsCommand(command, "help"))
                {
                    WriteReplHelp(output);
                    continue;
                }

                if (EqualsCommand(command, "clear") || EqualsCommand(command, "reset"))
                {
                    source.Clear();
                    continue;
                }

                if (EqualsCommand(command, "run"))
                {
                    if (EnsureReplSource(source, error))
                    {
                        RunSource(
                            source.ToString(),
                            "<repl>",
                            trace: false,
                            output,
                            error,
                            input,
                            []);
                    }

                    continue;
                }

                if (EqualsCommand(command, "lexer") || EqualsCommand(command, "tokens"))
                {
                    if (EnsureReplSource(source, error))
                    {
                        WriteTokens(source.ToString(), "<repl>", output, error);
                    }

                    continue;
                }

                if (EqualsCommand(command, "ast"))
                {
                    if (EnsureReplSource(source, error))
                    {
                        WriteAst(source.ToString(), "<repl>", output, error);
                    }

                    continue;
                }

                source.AppendLine(line);
            }
        }

        private static bool EnsureReplSource(StringBuilder source, TextWriter error)
        {
            if (source.Length != 0)
            {
                return true;
            }

            WriteDiagnostic(error, "<repl>", 1, 1, "The source buffer is empty.");
            return false;
        }

        internal static void WriteLanguageDiagnostic(
            TextWriter error,
            string sourceName,
            LanguageException exception) =>
            WriteLanguageDiagnostic(error, sourceName, exception.Span, exception.Message);

        private static void WriteLanguageDiagnostic(TextWriter error, string sourceName, SourceSpan span, string message)
        {
            WriteDiagnostic(
                error,
                span.FilePath ?? sourceName,
                Math.Max(1, span.Line),
                Math.Max(1, span.Column),
                message);
        }

        private static void WriteDiagnostic(
            TextWriter error,
            string sourceName,
            int line,
            int column,
            string message)
        {
            error.WriteLine($"{sourceName}:{line}:{column}: error: {message}");
        }

        private static int UsageError(TextWriter error, string message)
        {
            error.WriteLine($"arcticc: error: {message}");
            error.WriteLine("Try 'arcticc --help' for usage.");
            return UsageOrIoError;
        }

        private static void WriteHelp(TextWriter output)
        {
            output.WriteLine("ArcticC - a general-purpose programming language");
            output.WriteLine();
            output.WriteLine("Usage:");
            output.WriteLine("  arcticc run [--trace] <file|-> [-- <arg>...]   Run source ('-' reads stdin)");
            output.WriteLine("  arcticc run|check --safe <file|directory> [--allow-write] [--allow-network]");
            output.WriteLine("    [--memory-mb 256] [--cpu-seconds 10] [--timeout 30]   Project read access only by default");
            output.WriteLine("  arcticc selfhost --help   Show the self-hosted Windows/Linux x64 compiler options");
            output.WriteLine("  arcticc compile --backend self <file> -o <new-file>   Require the self-hosted x64 compiler");
            output.WriteLine("  --backend auto|self|gcc|aot|bytecode   x64 builds support --incremental and --debug without GCC. Use gcc for GDB symbols.");
            output.WriteLine("  --verbose   Report the compiler backend and the reason for using GCC");
            output.WriteLine("  arcticc compile <file> [--debug] [--incremental] [--target native|freestanding] [--layout <file.arcticui>] [--boot-layout <file.arcticui>] [--desktop-layout <file.arcticui>] [--keyboard us|sl] [--arch anycpu|x86|x64|arm64|riscv64] [-o <output>] [--gcc <path>]");
            output.WriteLine("  arcticc new <template> <directory> [--github]  Create a project (see arcticc new --list)");
            output.WriteLine("  arcticc graph [directory|file] [--json|--dot|--svg]  Show module dependencies without running code");
            output.WriteLine("  run, check, api and compile also accept a directory with main.arcticc or src/main.arcticc.");
            output.WriteLine("  arcticc github --help  Publish a reviewed file or starter to a new GitHub repository");
            output.WriteLine("  arcticc new-system <destination>  Create a freestanding system project");
            output.WriteLine("  arcticc image <project> [--format bin|elf] [--hardware-preview] [-o <output>] [--gcc <path>] [--keyboard us|sl]");
            output.WriteLine("                                   Build a Multiboot image. Hardware preview uses bin and disables guest ATA.");
            output.WriteLine("  arcticc disk init <image>        Create an ArcticC storage image");
            output.WriteLine("  arcticc app build <source> [-o <package.acapp>] [--gcc <path>] [--force]");
            output.WriteLine("                    [--name <name> --version <version> [--icon app|counter|tool|document]]");
            output.WriteLine("                                   Build an isolated ArcticC application package");
            output.WriteLine("  arcticc app script <package.acapp> <C:\\guest\\path.acapp>");
            output.WriteLine("                                   Print guest package transfer commands");
            output.WriteLine("  arcticc serve <project> [--pixels] [--host <IPv4 address>] [--port <port>]");
            output.WriteLine("  arcticc desktop <file|project> [--headless]    Windows GUI or JSON line replay (trusted code only)");
            output.WriteLine("  arcticc install [name[@version]]  Add a package or restore the project");
            output.WriteLine("  arcticc export wasm <source> -o <module.wasm>     Compile numeric functions to WebAssembly");
            output.WriteLine("  arcticc export browser <source> -o <app.zip> [--runtime <browser-kit.zip>]");
            output.WriteLine("  arcticc export html <source> -o <page.html>       Run a trusted page generator");
            output.WriteLine("  arcticc pkg outdated             Check installed package versions");
            output.WriteLine("  arcticc pkg upgrade --dry-run    Preview dependency updates");
            output.WriteLine("  arcticc pkg search --community   Browse reviewed packages from the public registry");
            output.WriteLine("  arcticc pkg submit --help        Prepare a library for community review");
            output.WriteLine("  arcticc pkg --help               Publish, install and lock library packages");
            output.WriteLine("  arcticc lsp                      Start the language server on standard I/O");
            output.WriteLine("  arcticc dap                      Start the debug adapter on standard I/O");
            output.WriteLine("  arcticc test [<file|directory>]  Run ArcticC test files");
            output.WriteLine("  arcticc fmt [--check] <file|directory>  Format ArcticC source");
            output.WriteLine("  arcticc tokens <file|->          Print lexer tokens");
            output.WriteLine("  arcticc ast <file|->             Print the parsed syntax tree");
            output.WriteLine("  arcticc api <file|->             Print public functions and types declared in the source");
            output.WriteLine("  arcticc check [--strict] <file|-> Check syntax and imports. --strict also checks names, calls and fields");
            output.WriteLine("  arcticc repl                     Start the interactive REPL");
            output.WriteLine("  arcticc --help                   Show this help");
            output.WriteLine("  arcticc --version                Show the version");
            output.WriteLine();
            output.WriteLine("For run, --trace may appear before or after the source file.");
            output.WriteLine("Arguments after -- are passed to the program unchanged.");
            output.WriteLine("Running arcticc without arguments also starts the REPL.");
        }

        private static void WriteReplHelp(TextWriter output)
        {
            output.WriteLine("REPL commands:");
            output.WriteLine("  run             Execute the buffered source with a fresh runtime");
            output.WriteLine("  lexer, tokens   Print tokens for the buffered source");
            output.WriteLine("  ast             Print the parsed syntax tree");
            output.WriteLine("  clear, reset    Clear the source buffer");
            output.WriteLine("  exit, quit      Leave the REPL");
            output.WriteLine("All other input is appended to the source buffer.");
        }

        private static void WriteNode(
            TextWriter output,
            int indent,
            string text,
            SourceSpan span)
        {
            int line = Math.Max(1, span.Line);
            int column = Math.Max(1, span.Column);
            WriteIndented(output, indent, $"{text} @{line}:{column}");
        }

        private static void WriteIndented(TextWriter output, int indent, string text)
        {
            output.Write(new string(' ', indent * 2));
            output.WriteLine(text);
        }

        internal static string FormatLiteral(object? value)
        {
            return value switch
            {
                null => "null",
                string text => $"\"{Escape(text)}\"",
                char character => $"'{EscapeCharacter(character)}'",
                bool boolean => boolean ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString() ?? "null",
            };
        }

        private static string GetVersion()
        {
            Assembly assembly = typeof(Program).Assembly;
            string? version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (string.IsNullOrWhiteSpace(version))
            {
                return assembly.GetName().Version?.ToString(3) ?? "unknown";
            }

            int metadataSeparator = version.IndexOf('+');
            return metadataSeparator >= 0 ? version.Substring(0, metadataSeparator) : version;
        }

        private static string Escape(string value)
        {
            return value
                .Replace("\\", "\\\\")
                .Replace("\0", "\\0")
                .Replace("\u001b", "\\e")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n")
                .Replace("\t", "\\t")
                .Replace("\"", "\\\"");
        }

        private static string EscapeCharacter(char value)
        {
            return value switch
            {
                '\0' => "\\0",
                '\u001b' => "\\e",
                '\r' => "\\r",
                '\n' => "\\n",
                '\t' => "\\t",
                '\\' => "\\\\",
                '\'' => "\\'",
                '"' => "\\\"",
                _ => value.ToString(),
            };
        }

        private static bool EqualsCommand(string input, string command)
        {
            return string.Equals(input, command, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsHelpOption(string argument)
        {
            return argument == "--help" || argument == "-h";
        }

        private static bool IsVersionOption(string argument)
        {
            return argument == "--version" || argument == "-V";
        }
    }
}
