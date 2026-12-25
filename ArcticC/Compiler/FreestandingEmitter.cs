using System.Globalization;
using System.Text;
using ArcticC.Runtime;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Compiler;

internal static class FreestandingEmitter
{
    internal const string DisplayLibraryName = "std:display";
    internal const string SystemLibraryName = "std:system";
    internal const string FileSystemLibraryName = "std:fs";
    internal const int UserProgramBase = 0x40000000;
    private const string ProcessLibraryName = "std:process";
    private const string UserUiLibraryName = "std:ui";
    private const int UserStackBase = 0x403FE000;
    private const int UserStackBytes = 4096;
    private const int UserStackReserveBytes = 256;
    private const int MinimumUserFrameBytes = 256;
    private const string MemoryLibraryName = "std:memory";
    private const string LogLibraryName = "std:log";
    private const string LogPanicTarget = "boot_log_panic_message";
    private const string VariadicPrintLabel = ".Lboot_print_arguments";
    private const int BytesPerDirective = 16;
    private const int MaximumAstDepth = 512;
    private const int UndefinedTag = -1;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly record struct RuntimeFunction(string Label, int Arity, bool ReservedAlias = false,
        bool AvailableToProcesses = false, bool Variadic = false);

    private static readonly Dictionary<string, RuntimeFunction> RuntimeFunctions = new(StringComparer.Ordinal)
    {
        ["print"] = new("boot_print", 1, AvailableToProcesses: true, Variadic: true),
        ["izpiši"] = new("boot_print", 1, ReservedAlias: true, AvailableToProcesses: true, Variadic: true),
        ["izpisi"] = new("boot_print", 1, ReservedAlias: true, AvailableToProcesses: true, Variadic: true),
        ["readChar"] = new("boot_read_char", 0),
        ["preberiZnak"] = new("boot_read_char", 0, ReservedAlias: true),
        ["printMemoryMap"] = new("boot_print_memory_map", 0),
        ["izpisiPomnilnik"] = new("boot_print_memory_map", 0, ReservedAlias: true),
        ["allocateMemory"] = new("boot_allocate", 1),
        ["dodeliPomnilnik"] = new("boot_allocate", 1, ReservedAlias: true),
        ["ticks"] = new("boot_get_ticks", 0),
        ["utripi"] = new("boot_get_ticks", 0, ReservedAlias: true),
    };
    private static readonly Dictionary<string, (string Label, int Arity)> DisplayFunctions = new(StringComparer.Ordinal)
    {
        ["width"] = ("boot_display_width", 0),
        ["height"] = ("boot_display_height", 0),
        ["available"] = ("boot_display_available", 0),
        ["isAutomatic"] = ("boot_display_is_automatic", 0),
        ["setAutomatic"] = ("boot_display_set_automatic", 1),
        ["setMode"] = ("boot_display_set_mode", 2),
        ["setLimits"] = ("boot_display_set_limits", 2),
    };
    private static readonly Dictionary<string, (string Label, int Arity)> SystemFunctions = new(StringComparer.Ordinal)
    {
        ["uptimeTicks"] = ("boot_get_ticks", 0),
        ["memoryAvailable"] = ("boot_memory_available", 0),
        ["localDate"] = ("boot_system_local_date", 0),
        ["localTime"] = ("boot_system_local_time", 0),
        ["launchApp"] = ("boot_system_launch_app", 1),
        ["installedAppCount"] = ("boot_system_installed_app_count", 0),
        ["installedAppName"] = ("boot_system_installed_app_name", 1),
        ["installedAppVersion"] = ("boot_system_installed_app_version", 1),
        ["installedAppPath"] = ("boot_system_installed_app_path", 1),
        ["installedAppIcon"] = ("boot_system_installed_app_icon", 1),
        ["uninstallApp"] = ("boot_system_uninstall_app", 1),
        ["canvasColor"] = ("boot_pixel_tools_color", 1),
        ["canvasClear"] = ("boot_pixel_tools_clear", 0),
        ["canvasSave"] = ("boot_pixel_tools_save", 1),
        ["canvasLoad"] = ("boot_pixel_tools_load", 1),
        ["imageView"] = ("boot_pixel_tools_view", 1),
        ["backgroundTasks"] = ("boot_system_background_tasks", 0),
        ["taskInfo"] = ("boot_system_task_info", 1),
        ["stopTask"] = ("boot_system_stop_task", 1),
        ["diskInfo"] = ("boot_system_disk_info", 0),
        ["diskLabel"] = ("boot_system_disk_label", 0),
        ["diskCheck"] = ("boot_system_disk_check", 0),
    };
    private static readonly Dictionary<string, (string Label, int Arity)> MemoryFunctions = new(StringComparer.Ordinal)
    {
        ["allocate"] = ("boot_buffer_allocate", 1),
        ["available"] = ("boot_buffer_available", 0),
        ["length"] = ("boot_buffer_length", 1),
        ["readByte"] = ("boot_buffer_read_byte", 2),
        ["writeByte"] = ("boot_buffer_write_byte", 3),
        ["copy"] = ("boot_buffer_copy", 5),
        ["release"] = ("boot_buffer_release", 1),
    };
    private static readonly Dictionary<string, (string Label, int Arity)> FileSystemFunctions = new(StringComparer.Ordinal)
    {
        ["available"] = ("boot_fs_available", 0),
        ["exists"] = ("boot_fs_exists", 1),
        ["isFile"] = ("boot_fs_is_file", 1),
        ["isDirectory"] = ("boot_fs_is_directory", 1),
        ["makeDirectory"] = ("boot_fs_create_directory", 1),
        ["childPath"] = ("boot_fs_child_path", 2),
        ["readText"] = ("boot_fs_read_text", 1),
        ["writeText"] = ("boot_fs_write_text", 2),
        ["move"] = ("boot_fs_move", 2),
        ["entry"] = ("boot_fs_entry", 2),
        ["remove"] = ("boot_fs_delete", 1),
        ["findFile"] = ("boot_fs_find_file", 2),
        ["findFileCount"] = ("boot_fs_find_file_count", 1),
        ["trashFile"] = ("boot_fs_trash_file", 1),
        ["restoreFile"] = ("boot_fs_restore_file", 1),
        ["trashEntry"] = ("boot_fs_trash_entry", 1),
        ["trashCount"] = ("boot_fs_trash_count", 0),
    };
    private static readonly Dictionary<string, (string Label, int Arity)> LogFunctions = new(StringComparer.Ordinal)
    {
        ["info"] = ("boot_log_info", 2),
        ["warn"] = ("boot_log_warn", 2),
        ["error"] = ("boot_log_error", 2),
        ["panic"] = (LogPanicTarget, 2),
    };
    private static readonly Dictionary<string, (string Label, int Arity)> ProcessFunctions = new(StringComparer.Ordinal)
    {
        ["pid"] = ("boot_process_get_pid", 0),
        ["ticks"] = ("boot_process_get_ticks", 0),
        ["exit"] = ("boot_process_exit_value", 1),
    };
    private static readonly Dictionary<string, (string Label, int Arity)> UserUiFunctions = new(StringComparer.Ordinal)
    {
        ["open"] = ("boot_user_window_open", 0),
        ["nextEvent"] = ("boot_user_window_next_event", 0),
        ["setText"] = ("boot_user_window_set_text", 1),
    };

    internal static string Emit(IReadOnlyList<Statement> program, FreestandingVisualLayout? layout = null,
        FreestandingVisualLayout? bootLayout = null, FreestandingVisualLayout? desktop = null,
        IReadOnlyList<string>? debugFiles = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        return new Emitter(program, layout, bootLayout, desktop, debugFiles: debugFiles).Emit();
    }

    internal static string EmitUserProgram(IReadOnlyList<Statement> program, string? windowClickHandler = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        SemanticCheck.ValidateTypes(program, freestanding: true, default);
        return new Emitter(program, layout: null, bootLayout: null, desktop: null, isUserProgram: true,
            windowClickHandler: windowClickHandler).Emit();
    }

    internal static bool IsRuntimeFunction(string name) => RuntimeFunctions.ContainsKey(name);

    internal static void CheckRuntimeCall(CallExpression call)
    {
        RuntimeFunction function = RuntimeFunctions[call.Name];
        CheckIntrinsic(call.Name, call.Arguments.Count, call.ArgumentNames, call.Span, function.Arity, function.Variadic);
    }

    internal static void CheckTargetCall(string library, MemberCallExpression call)
    {
        var function = LookupTargetFunction(library, call);
        CheckIntrinsic(call.Name, call.Arguments.Count, call.ArgumentNames, call.Span, function.Arity, false);
    }

    private static void CheckIntrinsic(string name, int count, IReadOnlyList<string?> names, SourceSpan span,
        int arity, bool variadic)
    {
        if (names.Count != 0)
            throw Unsupported(span, $"function '{name}' does not accept named arguments.");
        if (count < arity || (!variadic && count > arity))
            throw Unsupported(span, $"function '{name}' expects {arity} argument(s), got {count}.");
    }

    private static (string Label, int Arity) LookupTargetFunction(string library, MemberCallExpression call)
    {
        var functions = library switch
        {
            DisplayLibraryName => DisplayFunctions,
            SystemLibraryName => SystemFunctions,
            MemoryLibraryName => MemoryFunctions,
            FileSystemLibraryName => FileSystemFunctions,
            LogLibraryName => LogFunctions,
            ProcessLibraryName => ProcessFunctions,
            UserUiLibraryName => UserUiFunctions,
            _ => throw new InvalidOperationException($"Unexpected freestanding library '{library}'."),
        };
        if (!functions.TryGetValue(call.Name, out var function))
            throw Unsupported(call.Span, $"'{library}' has no function named '{call.Name}'.");
        return function;
    }

    internal static bool IsReservedRuntimeAlias(string name) =>
        RuntimeFunctions.TryGetValue(name, out RuntimeFunction function) && function.ReservedAlias;

    internal static bool IsTargetLibrary(string name) =>
        name is DisplayLibraryName or SystemLibraryName or MemoryLibraryName or FileSystemLibraryName or LogLibraryName;

    internal static string TargetLibraryAlias(ImportStatement import) =>
        import.Alias ?? import.Path["std:".Length..];

    internal static void CollectGlobalAssignments(IReadOnlyList<Statement> statements, Action<string> collect)
    {
        foreach (Statement statement in statements)
        {
            if (statement is not FunctionStatement)
                Emitter.CollectAssignments(statement, collect, depth: 0);
        }
    }

    // Plain positional calls already have the stack layout required by the callee.
    internal static int[]? BindArguments(FunctionStatement function, int count, IReadOnlyList<string?> names, SourceSpan span)
    {
        if (names.Count == 0)
        {
            if (count == function.Parameters.Count)
                return null;
            if (function.Defaults.Count == 0)
                throw Unsupported(span, $"function '{function.Name}' expects {function.Parameters.Count} argument(s), got {count}.");
        }
        try
        {
            return ArgumentBinding.Bind(function, count, names, span);
        }
        catch (LanguageException exception)
        {
            throw Unsupported(exception.Span, exception.Message);
        }
    }

    private sealed class Emitter
    {
        private readonly IReadOnlyList<Statement> program;
        private readonly FreestandingVisualLayout? layout;
        private readonly FreestandingVisualLayout? bootLayout;
        private readonly FreestandingVisualLayout? desktop;
        private readonly bool isUserProgram;
        private readonly string? windowClickHandler;
        private readonly IReadOnlyList<string>? debugFiles;
        private readonly Dictionary<string, int>? debugFileNumbers;
        private readonly StringBuilder output = new();
        private readonly Dictionary<string, FunctionInfo> functions = new(StringComparer.Ordinal);
        private readonly List<FunctionInfo> functionOrder = [];
        private readonly Dictionary<string, GlobalSlot> globals = new(StringComparer.Ordinal);
        private readonly List<GlobalSlot> globalOrder = [];
        private readonly Dictionary<string, string> targetNamespaces = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TextLiteral> textLiterals = new(StringComparer.Ordinal);
        private readonly List<TextLiteral> textLiteralOrder = [];
        private readonly Dictionary<CallExpression, BoundArgument[]> boundCalls = new(ReferenceEqualityComparer.Instance);
        private JumpTargets jumpTargets;
        private FunctionInfo? currentFunction;
        private int nextControlLabel;
        private bool usesVariadicPrint;

        internal Emitter(IReadOnlyList<Statement> program, FreestandingVisualLayout? layout, FreestandingVisualLayout? bootLayout,
            FreestandingVisualLayout? desktop, bool isUserProgram = false, string? windowClickHandler = null,
            IReadOnlyList<string>? debugFiles = null)
        {
            this.program = program;
            this.layout = layout;
            this.bootLayout = bootLayout;
            this.desktop = desktop;
            this.isUserProgram = isUserProgram;
            this.windowClickHandler = windowClickHandler;
            this.debugFiles = debugFiles;
            if (debugFiles is not null)
                debugFileNumbers = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        }

        internal string Emit()
        {
            Analyze();

            if (isUserProgram)
                EmitUserEntry();
            else
                Line(".code32");
            if (debugFiles is not null && debugFileNumbers is not null)
            {
                Line(".cfi_sections .debug_frame");
                foreach (string file in debugFiles)
                {
                    debugFileNumbers.Add(file, debugFileNumbers.Count + 1);
                    Line(FormattableString.Invariant($".file {debugFileNumbers[file]} {QuoteAssemblerPath(file)}"));
                }
            }
            Line(".globl boot_program");
            Line(".p2align 2");
            EmitDebugFunctionType("boot_program");
            Line("boot_program:");
            BeginDebugFunction();
            if (debugFiles is { Count: > 0 })
            {
                string source = debugFiles[0];
                Statement? first = program.FirstOrDefault(statement => statement is not (FunctionStatement or ImportStatement) &&
                    statement.Span.FilePath == source);
                EmitDebugLocation(first?.Span ?? new SourceSpan(1, 1) { FilePath = source });
            }
            EmitPrologue(frameBytes: 0);
            if (targetNamespaces.ContainsValue(SystemLibraryName))
                Line("    call boot_get_ticks");
            foreach (Statement statement in program)
            {
                if (statement is not FunctionStatement)
                    EmitStatement(statement, depth: 0);
            }
            EmitNull();
            EmitFunctionReturn();
            EndDebugFunction("boot_program");

            foreach (FunctionInfo function in functionOrder)
                EmitFunction(function);

            if (usesVariadicPrint)
                EmitVariadicPrint();
            EmitStaticData();
            if (layout is not null)
                output.AppendLine(layout.Emit(ResolveVisualHandler, ResolveVisualAction, desktop));
            if (bootLayout is not null)
                output.AppendLine(bootLayout.EmitBootScreen(ResolveVisualAction));
            if (!isUserProgram)
            {
                Line(".balign 16");
                Line(".globl boot_image_end");
                Line("boot_image_end:");
            }
            return output.ToString();
        }

        private void EmitUserEntry()
        {
            Line(".section .text");
            Line(".code32");
            Line(FormattableString.Invariant($".set BOOT_LOAD_ADDRESS, 0x{UserProgramBase:X8}"));
            Line(".set BOOT_NULL, 0");
            Line(".set BOOT_INT, 1");
            Line(".set BOOT_BOOL, 2");
            Line(".set BOOT_TEXT, 3");
            Line(".set BOOT_CHAR, 4");
            Line(".set BOOT_BUFFER, 5");
            if (windowClickHandler is not null || targetNamespaces.ContainsValue(UserUiLibraryName))
                Line(".set ARCTICC_USER_UI, 1");
            Line(".globl multiboot_header");
            Line(".globl entry");
            Line("multiboot_header:");
            Line("entry:");
            Line("    cld");
            if (globalOrder.Count != 0)
            {
                Line(FormattableString.Invariant($"    movl $0x{UserStackBase:X8}, %edi"));
                Line(FormattableString.Invariant($"    movl ${globalOrder.Count}, %ecx"));
                Line(".Lboot_user_initialize_globals:");
                Line("    movl $0, (%edi)");
                Line(FormattableString.Invariant($"    movl ${UndefinedTag}, 4(%edi)"));
                Line("    addl $8, %edi");
                Line("    decl %ecx");
                Line("    jnz .Lboot_user_initialize_globals");
            }
            Line("    call boot_program");
            if (windowClickHandler is null)
            {
                Line("    jmp boot_process_exit_zero");
                return;
            }

            string clickHandler = ResolveVisualAction(windowClickHandler);
            Line("    call boot_user_window_open");
            Line("    testl %eax, %eax");
            Line("    jz boot_user_window_unavailable");
            Line(".Lboot_user_window_events:");
            Line("    call boot_user_window_next_event");
            Line("    cmpl $1, %eax");
            Line("    jne .Lboot_user_window_events");
            Line($"    call {clickHandler}");
            Line("    jmp .Lboot_user_window_events");
        }

        private (string Label, int Arity) ResolveVisualHandler(string name, bool documentTabs)
        {
            if (!functions.TryGetValue(name, out FunctionInfo? function))
                throw new NativeCompilationException($"Declare the freestanding Click handler '{name}' in the ArcticC source.");
            int arity = function.Declaration.Parameters.Count;
            if (arity != 1 && !(documentTabs && arity == 3))
                throw Unsupported(function.Declaration.Span, documentTabs
                    ? $"the Click handler '{name}' takes one argument (input) or three (input, path, tab)."
                    : $"the Click handler '{name}' takes one argument.");
            return (function.Label, arity);
        }

        private string ResolveVisualAction(string name)
        {
            if (!functions.TryGetValue(name, out FunctionInfo? function))
                throw new NativeCompilationException($"Declare the freestanding UI event function '{name}' in the ArcticC source.");
            if (function.Declaration.Parameters.Count != 0)
                throw Unsupported(function.Declaration.Span, $"the UI event function '{name}' takes no arguments.");
            return function.Label;
        }

        private void Analyze()
        {
            CollectFunctions();

            CollectGlobalAssignments(program, AddGlobal);
            if (isUserProgram && UserStackBytes - UserStackUsedByGlobals < MinimumUserFrameBytes)
                throw Unsupported(program[0].Span, "the process has too many global variables for its user stack page.");
            CollectTargetImports();

            foreach (FunctionInfo function in functionOrder)
                BuildFunctionLocals(function);

            foreach (Statement statement in program)
            {
                if (statement is FunctionStatement declaration)
                {
                    FunctionInfo function = functions[declaration.Name];
                    ValidateStatements(function.Declaration.Body.Statements, new ControlScope(InsideFunction: true), depth: 0);
                }
                else
                {
                    ValidateStatement(statement, default, depth: 0);
                }
            }
        }

        private void CollectTargetImports()
        {
            foreach (ImportStatement import in program.OfType<ImportStatement>())
            {
                if (!IsAvailableTargetLibrary(import.Path))
                {
                    if (isUserProgram)
                        throw Unsupported(import.Span, $"import '{import.Path}' is unavailable to processes. Use 'std:process' or 'std:ui'.");
                    continue;
                }
                if (import.Path == DisplayLibraryName && layout is null)
                    throw Unsupported(import.Span, "importing 'std:display' requires a visual layout (--layout).");

                string alias = TargetLibraryAlias(import);
                if (functions.ContainsKey(alias) || globals.ContainsKey(alias) || IsReservedRuntimeAlias(alias) ||
                    !targetNamespaces.TryAdd(alias, import.Path))
                    throw Unsupported(import.Span, $"the library namespace '{alias}' is already in use.");
            }
        }

        private bool IsAvailableTargetLibrary(string name) =>
            isUserProgram ? name is ProcessLibraryName or UserUiLibraryName : IsTargetLibrary(name);

        private void CollectFunctions()
        {
            foreach (Statement statement in program)
            {
                if (statement is not FunctionStatement declaration)
                    continue;

                if (Interpreter.IsPrintAlias(declaration.Name))
                {
                    throw Unsupported(
                        declaration.Span,
                        $"the function name '{declaration.Name}' is reserved.");
                }

                if (functions.ContainsKey(declaration.Name))
                {
                    throw Unsupported(
                        declaration.Span,
                        $"function '{declaration.Name}' is declared more than once.");
                }

                var parameterNames = new HashSet<string>(StringComparer.Ordinal);
                foreach (LiteralExpression? value in declaration.Defaults)
                {
                    if (value is not null)
                        ValidateLiteral(value);
                }
                foreach (string parameter in declaration.Parameters)
                {
                    if (!parameterNames.Add(parameter))
                    {
                        throw Unsupported(
                            declaration.Span,
                            $"function '{declaration.Name}' has duplicate parameter '{parameter}'.");
                    }
                }

                int index = functionOrder.Count;
                string label = debugFiles is null
                    ? FormattableString.Invariant($"boot_function_{index}")
                    : FormattableString.Invariant($"arcticc_{index}_{DebugIdentifier(declaration.Name)}");
                var function = new FunctionInfo(declaration, label);
                functions.Add(declaration.Name, function);
                functionOrder.Add(function);
            }
        }

        private void AddGlobal(string name)
        {
            if (globals.ContainsKey(name))
                return;

            var slot = new GlobalSlot(
                name,
                $"boot_global_{globalOrder.Count.ToString(CultureInfo.InvariantCulture)}",
                globalOrder.Count * 8);
            globals.Add(name, slot);
            globalOrder.Add(slot);
        }

        private void BuildFunctionLocals(FunctionInfo function)
        {
            foreach (string parameter in function.Declaration.Parameters)
            {
                if (targetNamespaces.ContainsKey(parameter))
                    throw Unsupported(function.Declaration.Span, $"parameter '{parameter}' conflicts with a library namespace.");
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            var orderedNames = new List<string>();
            CollectAssignments(
                function.Declaration.Body,
                name =>
                {
                    if (function.Parameters.ContainsKey(name) || globals.ContainsKey(name))
                        return;
                    if (names.Add(name))
                        orderedNames.Add(name);
                },
                depth: 0);

            if (orderedNames.Count > (int.MaxValue - 4) / 8)
            {
                throw Unsupported(
                    function.Declaration.Span,
                    $"function '{function.Declaration.Name}' has too many local variables.");
            }

            for (int index = 0; index < orderedNames.Count; index++)
            {
                int payloadOffset = checked(-8 * (index + 1));
                function.Locals.Add(
                    orderedNames[index],
                    new FrameSlot(payloadOffset, payloadOffset + 4));
            }
            function.FrameBytes = orderedNames.Count * 8;
            long minimumFrameBytes = function.FrameBytes + function.Declaration.Parameters.Count * 8L + 16;
            if (isUserProgram && minimumFrameBytes > UserStackBytes - UserStackUsedByGlobals)
                throw Unsupported(function.Declaration.Span, $"the frame for '{function.Declaration.Name}' does not fit in the user stack page.");
        }

        internal static void CollectAssignments(
            Statement statement,
            Action<string> collect,
            int depth)
        {
            CheckDepth(statement.Span, depth);
            int nextDepth = depth + 1;
            switch (statement)
            {
                case AssignmentStatement assignment:
                    collect(assignment.Name);
                    break;

                case BlockStatement block:
                    foreach (Statement child in block.Statements)
                        CollectAssignments(child, collect, nextDepth);
                    break;

                case IfStatement conditional:
                    CollectAssignments(conditional.Then, collect, nextDepth);
                    if (conditional.Else is not null)
                        CollectAssignments(conditional.Else, collect, nextDepth);
                    break;

                case SwitchStatement selection:
                    foreach (SwitchArm arm in selection.Arms)
                        CollectAssignments(arm.Body, collect, nextDepth);
                    break;

                case WhileStatement loop:
                    CollectAssignments(loop.Body, collect, nextDepth);
                    break;

                case ForStatement loop:
                    if (loop.Initializer is not null)
                        CollectAssignments(loop.Initializer, collect, nextDepth);
                    if (loop.Increment is not null)
                        CollectAssignments(loop.Increment, collect, nextDepth);
                    CollectAssignments(loop.Body, collect, nextDepth);
                    break;

                case ExpressionStatement:
                case BreakStatement:
                case ContinueStatement:
                case ReturnStatement:
                case FunctionStatement:
                case ImportStatement:
                case ModuleStatement:
                case FallthroughStatement:
                case TypeStatement:
                case IndexAssignmentStatement:
                case MemberAssignmentStatement:
                    // Validation reports unsupported syntax after binding discovery.
                    break;
                default:
                    break;
            }
        }

        private void ValidateStatements(IReadOnlyList<Statement> statements, ControlScope scope, int depth)
        {
            foreach (Statement statement in statements)
                ValidateStatement(statement, scope, depth);
        }

        private void ValidateStatement(Statement statement, ControlScope scope, int depth)
        {
            CheckDepth(statement.Span, depth);
            int nextDepth = depth + 1;
            switch (statement)
            {
                case AssignmentStatement assignment:
                    if (targetNamespaces.ContainsKey(assignment.Name))
                        throw Unsupported(assignment.Span, $"'{assignment.Name}' is an imported library namespace.");
                    ValidateExpression(assignment.Value, nextDepth);
                    break;

                case BlockStatement { IsElementLoop: true }:
                    throw Unsupported(statement.Span, "element iteration requires a hosted array or list.");
                case BlockStatement block:
                    ValidateStatements(block.Statements, scope, nextDepth);
                    break;

                case IfStatement conditional:
                    ValidateExpression(conditional.Condition, nextDepth);
                    ValidateStatement(conditional.Then, scope, nextDepth);
                    if (conditional.Else is not null)
                        ValidateStatement(conditional.Else, scope, nextDepth);
                    break;

                case SwitchStatement selection:
                    ValidateExpression(selection.Value, nextDepth);
                    foreach (SwitchArm arm in selection.Arms)
                    {
                        if (arm.Label is not null)
                            ValidateExpression(arm.Label, nextDepth);
                        ValidateStatement(arm.Body, scope with { InsideSwitch = true }, nextDepth);
                    }
                    break;

                case WhileStatement loop:
                    ValidateExpression(loop.Condition, nextDepth);
                    ValidateStatement(loop.Body, scope with { InsideLoop = true }, nextDepth);
                    break;

                case ForStatement loop:
                    if (loop.Initializer is not null)
                        ValidateStatement(loop.Initializer, scope, nextDepth);
                    if (loop.Condition is not null)
                        ValidateExpression(loop.Condition, nextDepth);
                    if (loop.Increment is not null)
                        ValidateStatement(loop.Increment, scope, nextDepth);
                    ValidateStatement(loop.Body, scope with { InsideLoop = true }, nextDepth);
                    break;

                case BreakStatement jump:
                    if (!scope.InsideLoop && !scope.InsideSwitch)
                        throw Unsupported(jump.Span, "'break' requires a loop or switch.");
                    break;

                case ContinueStatement jump:
                    if (!scope.InsideLoop)
                        throw Unsupported(jump.Span, "'continue' requires a loop.");
                    break;

                case FallthroughStatement jump:
                    if (!scope.InsideSwitch)
                        throw Unsupported(jump.Span, "'fallthrough' requires a switch.");
                    break;

                case ReturnStatement returnStatement:
                    if (!scope.InsideFunction)
                    {
                        throw Unsupported(
                            returnStatement.Span,
                            "return statements are only valid inside functions.");
                    }
                    if (returnStatement.Value is not null)
                        ValidateExpression(returnStatement.Value, nextDepth);
                    break;

                case ExpressionStatement expression:
                    ValidateExpression(expression.Expression, nextDepth);
                    break;

                case FunctionStatement function:
                    throw Unsupported(
                        function.Span,
                        "nested function declarations are not supported.");
                case ImportStatement import when IsAvailableTargetLibrary(import.Path):
                    if (depth != 0)
                        throw Unsupported(import.Span, $"'{import.Path}' must be imported at the top level.");
                    break;
                case ImportStatement import:
                    throw Unsupported(import.Span, isUserProgram
                        ? $"import '{import.Path}' is unavailable to processes. Use 'std:process' or 'std:ui'."
                        : "imports are only supported at the top level.");
                case ModuleStatement module:
                    throw Unsupported(module.Span, "module namespaces are not supported.");
                case TypeStatement type:
                    throw Unsupported(type.Span, "type declarations are not supported.");
                case IndexAssignmentStatement assignment:
                    throw Unsupported(assignment.Span, "indexed assignment is not supported.");
                case MemberAssignmentStatement assignment:
                    throw Unsupported(assignment.Span, "member assignment is not supported.");
                default:
                    throw Unsupported(
                        statement.Span,
                        $"statement '{statement.GetType().Name}' is not supported.");
            }
        }

        private void ValidateExpression(Expression expression, int depth)
        {
            CheckDepth(expression.Span, depth);
            int nextDepth = depth + 1;
            switch (expression)
            {
                case LiteralExpression literal:
                    ValidateLiteral(literal);
                    break;

                case NameExpression name:
                    if (targetNamespaces.ContainsKey(name.Name))
                        throw Unsupported(name.Span, $"'{name.Name}' is an imported library namespace. Call one of its members.");
                    break;

                case UnaryExpression unary:
                    if (unary.Operator is not ("+" or "-" or "!" or "not"))
                    {
                        throw Unsupported(
                            unary.Span,
                            $"unary operator '{unary.Operator}' is not supported.");
                    }
                    if (unary.Operator == "-" && IsMinimumIntegerMagnitude(unary.Operand))
                        break;
                    ValidateExpression(unary.Operand, nextDepth);
                    break;

                case BinaryExpression { IsInterpolation: true }:
                    throw Unsupported(expression.Span, "string interpolation requires a hosted runtime.");
                case BinaryExpression binary:
                    if (binary.Operator is not (
                        "+" or "-" or "*" or "/" or "%" or
                        "==" or "!=" or "<" or "<=" or ">" or ">=" or
                        "&&" or "and" or "||" or "or" or "xor"))
                    {
                        throw Unsupported(
                            binary.Span,
                            $"binary operator '{binary.Operator}' is not supported.");
                    }
                    ValidateExpression(binary.Left, nextDepth);
                    ValidateExpression(binary.Right, nextDepth);
                    break;

                case CallExpression call:
                    ValidateCall(call, nextDepth);
                    break;

                case ArrayExpression array:
                    throw Unsupported(array.Span, "array literals are not supported.");
                case IndexExpression index:
                    throw Unsupported(index.Span, "index expressions are not supported.");
                case MemberExpression member:
                    throw Unsupported(member.Span, "member access is not supported.");
                case MemberCallExpression call:
                    var (_, arity) = ResolveTargetFunction(call);
                    ValidateIntrinsicArguments(call.Name, call.Arguments, call.ArgumentNames, arity, call.Span, nextDepth);
                    break;
                default:
                    throw Unsupported(
                        expression.Span,
                        $"expression '{expression.GetType().Name}' is not supported.");
            }
        }

        private void ValidateCall(CallExpression call, int depth)
        {
            if (functions.TryGetValue(call.Name, out FunctionInfo? function))
            {
                int[]? sources = BindArguments(function.Declaration, call.Arguments.Count, call.ArgumentNames, call.Span);
                if (sources is not null)
                {
                    // Store the destination slot for each expression in source order. Literal
                    // defaults occupy the remaining slots and have no evaluation side effects.
                    var arguments = new BoundArgument[sources.Length];
                    int nextDefault = call.Arguments.Count;
                    for (int slot = 0; slot < sources.Length; slot++)
                    {
                        int source = sources[slot];
                        if (source < 0)
                            arguments[nextDefault++] = new BoundArgument(function.Declaration.Defaults[slot]!, slot);
                        else
                            arguments[source] = new BoundArgument(call.Arguments[source], slot);
                    }
                    boundCalls[call] = arguments;
                }
                foreach (Expression argument in call.Arguments)
                    ValidateExpression(argument, depth);
                return;
            }

            if (!RuntimeFunctions.TryGetValue(call.Name, out RuntimeFunction runtimeFunction) ||
                (isUserProgram && !runtimeFunction.AvailableToProcesses))
                throw Unsupported(call.Span, $"function '{call.Name}' is not available.");

            ValidateIntrinsicArguments(call.Name, call.Arguments, call.ArgumentNames, runtimeFunction.Arity,
                call.Span, depth, runtimeFunction.Variadic);
        }

        private (string Label, int Arity) ResolveTargetFunction(MemberCallExpression call)
        {
            if (call.Target is not NameExpression target || !targetNamespaces.TryGetValue(target.Name, out string? library))
                throw Unsupported(call.Span, "member calls require an imported module namespace.");
            var function = LookupTargetFunction(library, call);
            if (library == SystemLibraryName && layout?.HasTerminal != true && call.Name is
                ("backgroundTasks" or "taskInfo" or "stopTask" or "diskInfo" or "diskLabel" or "diskCheck" or "launchApp" or
                 "installedAppCount" or "installedAppName" or "installedAppVersion" or "installedAppPath" or "installedAppIcon" or "uninstallApp"))
                throw Unsupported(call.Span, $"'{call.Name}' requires a freestanding terminal layout.");
            if (library == SystemLibraryName && desktop?.HasPixelCanvas != true && call.Name is
                ("canvasColor" or "canvasClear" or "canvasSave" or "canvasLoad" or "imageView"))
                throw Unsupported(call.Span, $"'{call.Name}' requires a desktop application with a PixelCanvas.");
            return function;
        }

        private void ValidateIntrinsicArguments(string name, IReadOnlyList<Expression> arguments,
            IReadOnlyList<string?> names, int expected, SourceSpan span, int depth, bool variadic = false)
        {
            CheckIntrinsic(name, arguments.Count, names, span, expected, variadic);
            foreach (Expression argument in arguments)
                ValidateExpression(argument, depth);
        }

        private void ValidateLiteral(LiteralExpression literal)
        {
            switch (literal.Value)
            {
                case null:
                case bool:
                case char:
                    return;

                case string text:
                    InternText(text, literal.Span);
                    return;

                case decimal number when number == decimal.Truncate(number) &&
                                         number >= int.MinValue && number <= int.MaxValue:
                    return;

                case decimal:
                    throw Unsupported(
                        literal.Span,
                        "numeric literals must be whole 32-bit signed integers.");

                default:
                    throw Unsupported(
                        literal.Span,
                        $"literal type '{literal.Value.GetType().Name}' is not supported.");
            }
        }

        private TextLiteral InternText(string text, SourceSpan span)
        {
            if (textLiterals.TryGetValue(text, out TextLiteral? existing))
                return existing;

            byte[] bytes;
            try
            {
                bytes = StrictUtf8.GetBytes(text);
            }
            catch (EncoderFallbackException exception)
            {
                throw Unsupported(
                    span,
                    $"text literal is not valid Unicode: {exception.Message}");
            }

            var literal = new TextLiteral(
                $"boot_text_{textLiteralOrder.Count.ToString(CultureInfo.InvariantCulture)}",
                bytes);
            textLiterals.Add(text, literal);
            textLiteralOrder.Add(literal);
            return literal;
        }

        private void EmitFunction(FunctionInfo function)
        {
            Line(".p2align 2");
            if (debugFiles is not null)
                Line($".globl {function.Label}");
            EmitDebugFunctionType(function.Label);
            Line(function.Label + ":");
            BeginDebugFunction();
            EmitDebugLocation(function.Declaration.Span);
            EmitPrologue(function.FrameBytes);
            foreach (FrameSlot slot in function.Locals.Values)
            {
                Line($"    movl $0, {Memory(slot.PayloadOffset, "%ebp")}");
                Line($"    movl ${UndefinedTag}, {Memory(slot.TagOffset, "%ebp")}");
            }

            FunctionInfo? previousFunction = currentFunction;
            currentFunction = function;
            function.EpilogueLabel = NewLabel("function_return");
            try
            {
                EmitStatements(function.Declaration.Body.Statements, depth: 0);
                EmitNull();
                Line(function.EpilogueLabel + ":");
                EmitFunctionReturn();
                EndDebugFunction(function.Label);
            }
            finally
            {
                currentFunction = previousFunction;
            }
        }

        private void EmitPrologue(int frameBytes)
        {
            EmitStackCheck(checked(frameBytes + 4));
            Line("    pushl %ebp");
            if (debugFiles is not null)
            {
                Line("    .cfi_def_cfa_offset 8");
                Line("    .cfi_offset 5, -8");
            }
            Line("    movl %esp, %ebp");
            if (debugFiles is not null)
                Line("    .cfi_def_cfa_register 5");
            if (frameBytes != 0)
                Line($"    subl ${frameBytes}, %esp");
        }

        private void EmitFunctionReturn()
        {
            Line("    leave");
            if (debugFiles is not null)
            {
                Line("    .cfi_def_cfa 4, 4");
                Line("    .cfi_restore 5");
            }
            Line("    ret");
        }

        private void EmitDebugFunctionType(string label)
        {
            if (debugFiles is not null)
                Line(OperatingSystem.IsWindows() ? $".def {label}; .scl 2; .type 32; .endef" : $".type {label}, @function");
        }

        private void BeginDebugFunction()
        {
            if (debugFiles is not null)
                Line("    .cfi_startproc");
        }

        private void EndDebugFunction(string label)
        {
            if (debugFiles is null)
                return;
            Line("    .cfi_endproc");
            if (!OperatingSystem.IsWindows())
                Line($".size {label}, . - {label}");
        }

        private void EmitDebugLocation(SourceSpan span)
        {
            if (span.FilePath is { } path && debugFileNumbers?.TryGetValue(path, out int file) == true)
                Line(FormattableString.Invariant($"    .loc {file} {span.Line} {span.Column}"));
        }

        private static string DebugIdentifier(string name) =>
            new(name.Select(value => char.IsAsciiLetterOrDigit(value) ? value : '_').ToArray());

        private static string QuoteAssemblerPath(string path)
        {
            // GAS strings take octal-escaped bytes. This keeps spaces, quotes, and UTF-8 filenames lossless.
            if (OperatingSystem.IsWindows())
                path = path.Replace('\\', '/');
            var escaped = new StringBuilder("\"");
            foreach (byte value in Encoding.UTF8.GetBytes(path))
            {
                if (value is >= 32 and <= 126 and not ((byte)'\\' or (byte)'"'))
                    escaped.Append((char)value);
                else
                    escaped.Append('\\').Append(Convert.ToString(value, 8).PadLeft(3, '0'));
            }
            return escaped.Append('"').ToString();
        }

        private void EmitStatements(IReadOnlyList<Statement> statements, int depth)
        {
            foreach (Statement statement in statements)
                EmitStatement(statement, depth);
        }

        private void EmitStatement(Statement statement, int depth)
        {
            CheckDepth(statement.Span, depth);
            if (statement is not (BlockStatement or ImportStatement))
                EmitDebugLocation(statement.Span);
            int nextDepth = depth + 1;
            switch (statement)
            {
                case AssignmentStatement assignment:
                    EmitExpression(assignment.Value, nextDepth);
                    EmitStore(ResolveAssignedVariable(assignment.Name));
                    break;

                case BlockStatement block:
                    EmitStatements(block.Statements, nextDepth);
                    break;

                case IfStatement conditional:
                    EmitIf(conditional, nextDepth);
                    break;

                case SwitchStatement selection:
                    EmitSwitch(selection, nextDepth);
                    break;

                case WhileStatement loop:
                    EmitWhile(loop, nextDepth);
                    break;

                case ForStatement loop:
                    EmitFor(loop, nextDepth);
                    break;

                case BreakStatement:
                    Line($"    jmp {jumpTargets.Break}");
                    break;

                case ContinueStatement:
                    Line($"    jmp {jumpTargets.Continue}");
                    break;

                case FallthroughStatement:
                    Line($"    jmp {jumpTargets.Fallthrough}");
                    break;

                case ReturnStatement returnStatement:
                    if (returnStatement.Value is null)
                        EmitNull();
                    else
                        EmitExpression(returnStatement.Value, nextDepth);
                    Line($"    jmp {currentFunction!.EpilogueLabel}");
                    break;

                case ExpressionStatement expression:
                    EmitExpression(expression.Expression, nextDepth);
                    break;

                case ImportStatement:
                    break;

                default:
                    throw new InvalidOperationException(
                        $"Unexpected validated freestanding statement {statement.GetType().Name}.");
            }
        }

        private void EmitIf(IfStatement conditional, int depth)
        {
            string elseLabel = NewLabel("if_else");
            string endLabel = NewLabel("if_end");
            EmitConditionJumpFalse(conditional.Condition, elseLabel, depth);
            EmitStatement(conditional.Then, depth);
            if (conditional.Else is null)
            {
                Line(elseLabel + ":");
                return;
            }

            Line($"    jmp {endLabel}");
            Line(elseLabel + ":");
            EmitStatement(conditional.Else, depth);
            Line(endLabel + ":");
        }

        private void EmitSwitch(SwitchStatement selection, int depth)
        {
            string endLabel = NewLabel("switch_end");
            string fallback = endLabel;
            string[] labels = selection.Arms.Select(_ => NewLabel("switch_arm")).ToArray();

            // Hold one tagged subject across all comparisons, including calls and recursion.
            EmitExpression(selection.Value, depth);
            EmitStackCheck(8);
            Line("    pushl %eax");
            Line("    pushl %edx");
            for (int i = 0; i < labels.Length; i++)
            {
                SwitchArm arm = selection.Arms[i];
                if (arm.Label is null)
                {
                    fallback = labels[i];
                    continue;
                }
                EmitDebugLocation(arm.Span);
                EmitExpression(arm.Label, depth);
                EmitEquality(negate: false, keepLeft: true);
                Line("    testl %eax, %eax");
                Line($"    jnz {labels[i]}_match");
            }
            Line("    addl $8, %esp");
            Line($"    jmp {fallback}");

            // Every arm starts with a balanced stack. Fallthrough skips both label evaluation
            // and the cleanup performed on a direct match.
            for (int i = 0; i < labels.Length; i++)
            {
                SwitchArm arm = selection.Arms[i];
                if (arm.Label is not null)
                {
                    Line(labels[i] + "_match:");
                    Line("    addl $8, %esp");
                }
                Line(labels[i] + ":");
                string next = i + 1 < labels.Length ? labels[i + 1] : endLabel;
                EmitBody(arm.Body, jumpTargets with { Break = endLabel, Fallthrough = next }, depth);
                Line($"    jmp {endLabel}");
            }
            Line(endLabel + ":");
        }

        private void EmitBody(BlockStatement body, JumpTargets targets, int depth)
        {
            JumpTargets outer = jumpTargets;
            jumpTargets = targets;
            try
            {
                EmitStatement(body, depth);
            }
            finally
            {
                jumpTargets = outer;
            }
        }

        private void EmitWhile(WhileStatement loop, int depth)
        {
            string conditionLabel = NewLabel("while_condition");
            string endLabel = NewLabel("while_end");
            Line(conditionLabel + ":");
            EmitConditionJumpFalse(loop.Condition, endLabel, depth);
            EmitBody(loop.Body, jumpTargets with { Break = endLabel, Continue = conditionLabel }, depth);
            Line($"    jmp {conditionLabel}");
            Line(endLabel + ":");
        }

        private void EmitFor(ForStatement loop, int depth)
        {
            string conditionLabel = NewLabel("for_condition");
            string incrementLabel = NewLabel("for_increment");
            string endLabel = NewLabel("for_end");
            if (loop.Initializer is not null)
                EmitStatement(loop.Initializer, depth);

            Line(conditionLabel + ":");
            if (loop.Condition is not null)
                EmitConditionJumpFalse(loop.Condition, endLabel, depth);

            EmitBody(loop.Body, jumpTargets with { Break = endLabel, Continue = incrementLabel }, depth);

            Line(incrementLabel + ":");
            if (loop.Increment is not null)
                EmitStatement(loop.Increment, depth);
            Line($"    jmp {conditionLabel}");
            Line(endLabel + ":");
        }

        private void EmitConditionJumpFalse(Expression condition, string target, int depth)
        {
            EmitExpression(condition, depth);
            EmitRequireTag("%edx", "BOOT_BOOL");
            Line("    testl %eax, %eax");
            Line($"    jz {target}");
        }

        private void EmitExpression(Expression expression, int depth)
        {
            CheckDepth(expression.Span, depth);
            int nextDepth = depth + 1;
            switch (expression)
            {
                case LiteralExpression literal:
                    EmitLiteral(literal);
                    break;
                case NameExpression name:
                    EmitLoad(ResolveVariable(name.Name));
                    break;
                case UnaryExpression unary:
                    EmitUnary(unary, nextDepth);
                    break;
                case BinaryExpression binary:
                    EmitBinary(binary, nextDepth);
                    break;
                case CallExpression call:
                    EmitCall(call, nextDepth);
                    break;
                case MemberCallExpression call:
                    string target = ResolveTargetFunction(call).Label;
                    EmitStackCall(target, call.Arguments, nextDepth);
                    if (target == LogPanicTarget)
                    {
                        EmitDebugLocation(call.Span);
                        Line("    ud2");
                    }
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Unexpected validated freestanding expression {expression.GetType().Name}.");
            }
        }

        private void EmitLiteral(LiteralExpression literal)
        {
            switch (literal.Value)
            {
                case null:
                    EmitNull();
                    break;
                case bool boolean:
                    Line($"    movl ${BoolInt(boolean)}, %eax");
                    Line("    movl $BOOT_BOOL, %edx");
                    break;
                case decimal number:
                    EmitInteger(decimal.ToInt32(number));
                    break;
                case char character:
                    Line($"    movl ${((int)character).ToString(CultureInfo.InvariantCulture)}, %eax");
                    Line("    movl $BOOT_CHAR, %edx");
                    break;
                case string text:
                    TextLiteral data = textLiterals[text];
                    Line($"    movl ${Absolute(data.Label)}, %eax");
                    Line("    movl $BOOT_TEXT, %edx");
                    break;
                default:
                    throw new InvalidOperationException("Unexpected validated literal.");
            }
        }

        private void EmitUnary(UnaryExpression unary, int depth)
        {
            if (unary.Operator == "-" && IsMinimumIntegerMagnitude(unary.Operand))
            {
                EmitInteger(int.MinValue);
                return;
            }

            EmitExpression(unary.Operand, depth);
            switch (unary.Operator)
            {
                case "+":
                    EmitRequireTag("%edx", "BOOT_INT");
                    break;
                case "-":
                    EmitRequireTag("%edx", "BOOT_INT");
                    Line("    negl %eax");
                    break;
                case "!":
                case "not":
                    EmitRequireTag("%edx", "BOOT_BOOL");
                    Line("    xorl $1, %eax");
                    break;
                default:
                    throw new InvalidOperationException("Unexpected validated unary operator.");
            }
        }

        private void EmitBinary(BinaryExpression binary, int depth)
        {
            if (binary.Operator is "&&" or "and" or "||" or "or")
            {
                EmitShortCircuit(binary, depth);
                return;
            }

            EmitExpression(binary.Left, depth);
            EmitStackCheck(8);
            Line("    pushl %eax");
            Line("    pushl %edx");
            EmitExpression(binary.Right, depth);

            if (binary.Operator is "==" or "!=")
            {
                EmitEquality(binary.Operator == "!=");
                return;
            }

            string requiredTag = binary.Operator == "xor" ? "BOOT_BOOL" : "BOOT_INT";
            EmitRequireTag("%edx", requiredTag);
            Line("    movl %eax, %ecx");
            Line("    popl %edx");
            EmitRequireTag("%edx", requiredTag);
            Line("    popl %eax");

            switch (binary.Operator)
            {
                case "+":
                    Line("    addl %ecx, %eax");
                    Line("    movl $BOOT_INT, %edx");
                    break;
                case "-":
                    Line("    subl %ecx, %eax");
                    Line("    movl $BOOT_INT, %edx");
                    break;
                case "*":
                    Line("    imull %ecx, %eax");
                    Line("    movl $BOOT_INT, %edx");
                    break;
                case "/":
                    EmitDivision(remainder: false);
                    break;
                case "%":
                    EmitDivision(remainder: true);
                    break;
                case "<":
                    EmitComparison("setl");
                    break;
                case "<=":
                    EmitComparison("setle");
                    break;
                case ">":
                    EmitComparison("setg");
                    break;
                case ">=":
                    EmitComparison("setge");
                    break;
                case "xor":
                    Line("    xorl %ecx, %eax");
                    Line("    movl $BOOT_BOOL, %edx");
                    break;
                default:
                    throw new InvalidOperationException("Unexpected validated binary operator.");
            }
        }

        private void EmitShortCircuit(BinaryExpression binary, int depth)
        {
            string endLabel = NewLabel("logical_end");
            EmitExpression(binary.Left, depth);
            EmitRequireTag("%edx", "BOOT_BOOL");
            Line("    testl %eax, %eax");
            Line(binary.Operator is "&&" or "and"
                ? $"    jz {endLabel}"
                : $"    jnz {endLabel}");
            EmitExpression(binary.Right, depth);
            EmitRequireTag("%edx", "BOOT_BOOL");
            Line(endLabel + ":");
        }

        private void EmitEquality(bool negate, bool keepLeft = false)
        {
            // The left value is below the right value on the expression stack.
            // Preserve EBX because the runtime ABI uses it for the right tag.
            EmitStackCheck(8);
            Line("    pushl %ebx");
            Line("    movl %eax, %ecx");
            Line("    movl %edx, %ebx");
            Line("    movl 4(%esp), %edx");
            Line("    movl 8(%esp), %eax");
            Line("    call boot_equal");
            Line("    popl %ebx");
            if (!keepLeft)
                Line("    addl $8, %esp");
            if (negate)
                Line("    xorl $1, %eax");
        }

        private void EmitDivision(bool remainder)
        {
            string divideLabel = NewLabel("divide");
            Line("    testl %ecx, %ecx");
            Line("    jz boot_division_error");
            Line("    cmpl $-2147483648, %eax");
            Line($"    jne {divideLabel}");
            Line("    cmpl $-1, %ecx");
            Line("    je boot_division_error");
            Line(divideLabel + ":");
            Line("    cltd");
            Line("    idivl %ecx");
            if (remainder)
                Line("    movl %edx, %eax");
            Line("    movl $BOOT_INT, %edx");
        }

        private void EmitComparison(string instruction)
        {
            Line("    cmpl %ecx, %eax");
            Line($"    {instruction} %al");
            Line("    movzbl %al, %eax");
            Line("    movl $BOOT_BOOL, %edx");
        }

        private void EmitCall(CallExpression call, int depth)
        {
            if (functions.TryGetValue(call.Name, out FunctionInfo? function))
            {
                EmitStackCall(function.Label, call.Arguments, depth, bound: boundCalls.GetValueOrDefault(call));
                return;
            }

            var runtimeFunction = RuntimeFunctions[call.Name];
            if (runtimeFunction.Variadic && call.Arguments.Count > runtimeFunction.Arity)
            {
                usesVariadicPrint = true;
                EmitStackCall(VariadicPrintLabel, call.Arguments, depth, passArgumentCount: true);
                return;
            }

            if (runtimeFunction.Arity == 1)
                EmitExpression(call.Arguments[0], depth);
            EmitStackCheck(4);
            Line($"    call {runtimeFunction.Label}");
        }

        private void EmitStackCall(string label, IReadOnlyList<Expression> arguments, int depth, bool passArgumentCount = false,
            BoundArgument[]? bound = null)
        {
            int count = bound?.Length ?? arguments.Count;
            int argumentBytes = checked(count * 8);
            EmitStackCheck(argumentBytes + 4);
            if (argumentBytes != 0)
                Line($"    subl ${argumentBytes}, %esp");

            for (int index = 0; index < count; index++)
            {
                BoundArgument argument = bound?[index] ?? new BoundArgument(arguments[index], index);
                EmitExpression(argument.Value, depth);
                int tagOffset = argument.Slot * 8;
                int payloadOffset = tagOffset + 4;
                Line($"    movl %edx, {Memory(tagOffset, "%esp")}");
                Line($"    movl %eax, {Memory(payloadOffset, "%esp")}");
            }

            if (passArgumentCount)
                Line(FormattableString.Invariant($"    movl ${arguments.Count}, %ecx"));
            Line($"    call {label}");
            if (argumentBytes != 0)
                Line($"    addl ${argumentBytes}, %esp");
        }

        private void EmitVariadicPrint()
        {
            // ECX holds the argument count. Stack arguments are tag/payload pairs.
            Line(VariadicPrintLabel + ":");
            output.AppendLine("""
                    pushl %esi
                    pushl %edi
                    leal 12(%esp), %esi
                    movl %ecx, %edi
                    jmp .Lboot_print_argument
                .Lboot_print_comma:
                    movb $44, %al
                    call boot_write_byte
                .Lboot_print_argument:
                    movl (%esi), %edx
                    movl 4(%esi), %eax
                    call boot_print
                    addl $8, %esi
                    decl %edi
                    jnz .Lboot_print_comma
                    popl %edi
                    popl %esi
                    ret
                """);
        }

        private VariableSlot? ResolveVariable(string name)
        {
            if (currentFunction is not null)
            {
                if (currentFunction.Parameters.TryGetValue(name, out FrameSlot parameter))
                    return VariableSlot.ForFrame(parameter);
                if (currentFunction.Locals.TryGetValue(name, out FrameSlot local))
                    return VariableSlot.ForFrame(local);
            }

            return globals.TryGetValue(name, out GlobalSlot? global)
                ? VariableSlot.ForGlobal(global)
                : null;
        }

        private VariableSlot ResolveAssignedVariable(string name) =>
            ResolveVariable(name)
            ?? throw new InvalidOperationException($"Assignment target '{name}' was not collected.");

        private void EmitLoad(VariableSlot? variable)
        {
            if (variable is null)
            {
                Line("    jmp boot_undefined_variable");
                return;
            }

            if (variable.Global is not null)
            {
                Line($"    movl ${GlobalAddress(variable.Global)}, %ecx");
                Line("    movl 4(%ecx), %edx");
                Line($"    cmpl ${UndefinedTag}, %edx");
                Line("    je boot_undefined_variable");
                Line("    movl 0(%ecx), %eax");
                return;
            }

            FrameSlot frame = variable.Frame!.Value;
            Line($"    movl {Memory(frame.TagOffset, "%ebp")}, %edx");
            Line($"    cmpl ${UndefinedTag}, %edx");
            Line("    je boot_undefined_variable");
            Line($"    movl {Memory(frame.PayloadOffset, "%ebp")}, %eax");
        }

        private void EmitStore(VariableSlot variable)
        {
            if (variable.Global is not null)
            {
                Line($"    movl ${GlobalAddress(variable.Global)}, %ecx");
                Line("    movl %eax, 0(%ecx)");
                Line("    movl %edx, 4(%ecx)");
                return;
            }

            FrameSlot frame = variable.Frame!.Value;
            Line($"    movl %eax, {Memory(frame.PayloadOffset, "%ebp")}");
            Line($"    movl %edx, {Memory(frame.TagOffset, "%ebp")}");
        }

        private void EmitStaticData()
        {
            if (!isUserProgram)
                EmitWritableData();

            foreach (TextLiteral literal in textLiteralOrder)
            {
                Line(".p2align 2");
                Line(literal.Label + ":");
                Line($"    .long {literal.Bytes.Length.ToString(CultureInfo.InvariantCulture)}");
                AppendBytes(output, literal.Bytes);
            }
        }

        private void EmitWritableData()
        {
            bool hasTextInput = layout is { UsesTextInput: true } || desktop is { HasApplicationTextBox: true } or { HasFileExplorer: true };
            if (hasTextInput)
            {
                Line(".p2align 2");
                Line("boot_gui_edit_globals:");
            }

            foreach (GlobalSlot global in globalOrder)
            {
                Line(".p2align 2");
                Line(global.Label + ":");
                Line("    .long 0");
                Line($"    .long {UndefinedTag}");
            }

            if (hasTextInput)
            {
                string slots = (globalOrder.Count + 2).ToString(CultureInfo.InvariantCulture);
                Line("boot_gui_edit_globals_end:");
                Line("boot_gui_edit_used:");
                Line($"    .zero {slots}");
                Line("boot_gui_edit_used_end:");
                Line(".p2align 2");
                Line("boot_gui_edit_snapshots:");
                Line($"    .zero {slots} * GUI_EDIT_SLOT_SIZE");
                Line("boot_gui_edit_snapshots_end:");
            }
        }

        private void EmitStackCheck(int bytes)
        {
            Line("    movl %esp, %ecx");
            Line($"    subl ${bytes.ToString(CultureInfo.InvariantCulture)}, %ecx");
            Line("    jc boot_stack_error");
            Line($"    cmpl ${StackFloor()}, %ecx");
            Line("    jb boot_stack_error");
        }

        private void EmitRequireTag(string register, string tag)
        {
            Line($"    cmpl ${tag}, {register}");
            Line("    jne boot_type_error");
        }

        private void EmitNull()
        {
            Line("    xorl %eax, %eax");
            Line("    movl $BOOT_NULL, %edx");
        }

        private void EmitInteger(int value)
        {
            Line($"    movl ${value.ToString(CultureInfo.InvariantCulture)}, %eax");
            Line("    movl $BOOT_INT, %edx");
        }

        private string NewLabel(string purpose) =>
            $".Lboot_{purpose}_{(nextControlLabel++).ToString(CultureInfo.InvariantCulture)}";

        private static string Absolute(string label) =>
            $"(BOOT_LOAD_ADDRESS + ({label} - multiboot_header))";

        private string GlobalAddress(GlobalSlot global) => isUserProgram
            ? FormattableString.Invariant($"0x{UserStackBase + global.Offset:X8}")
            : Absolute(global.Label);

        private int UserStackUsedByGlobals => globalOrder.Count * 8 + UserStackReserveBytes;

        private string StackFloor() => isUserProgram
            ? FormattableString.Invariant($"0x{UserStackBase + UserStackUsedByGlobals:X8}")
            : "(BOOT_LOAD_ADDRESS + (boot_stack_bottom - multiboot_header) + 256)";

        private static string Memory(int offset, string register) =>
            offset == 0 ? $"({register})" : $"{offset.ToString(CultureInfo.InvariantCulture)}({register})";

        private static int BoolInt(bool value) => value ? 1 : 0;

        private void Line(string line) => FreestandingEmitter.Line(output, line);
    }

    private sealed class FunctionInfo
    {
        internal FunctionInfo(FunctionStatement declaration, string label)
        {
            Declaration = declaration;
            Label = label;
            for (int index = 0; index < declaration.Parameters.Count; index++)
            {
                if (index > (int.MaxValue - 12) / 8)
                {
                    throw Unsupported(
                        declaration.Span,
                        $"function '{declaration.Name}' has too many parameters.");
                }

                int tagOffset = 8 + index * 8;
                Parameters.Add(
                    declaration.Parameters[index],
                    new FrameSlot(tagOffset + 4, tagOffset));
            }
        }

        internal FunctionStatement Declaration { get; }
        internal string Label { get; }
        internal Dictionary<string, FrameSlot> Parameters { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, FrameSlot> Locals { get; } = new(StringComparer.Ordinal);
        internal int FrameBytes { get; set; }
        internal string EpilogueLabel { get; set; } = string.Empty;
    }

    private sealed record GlobalSlot(string Name, string Label, int Offset);

    private sealed record TextLiteral(string Label, byte[] Bytes);

    private readonly record struct FrameSlot(int PayloadOffset, int TagOffset);
    private readonly record struct BoundArgument(Expression Value, int Slot);

    private sealed class VariableSlot
    {
        private VariableSlot(GlobalSlot? global, FrameSlot? frame)
        {
            Global = global;
            Frame = frame;
        }

        internal GlobalSlot? Global { get; }
        internal FrameSlot? Frame { get; }

        internal static VariableSlot ForGlobal(GlobalSlot global) => new(global, null);
        internal static VariableSlot ForFrame(FrameSlot frame) => new(null, frame);
    }

    private readonly record struct ControlScope(bool InsideFunction = false, bool InsideLoop = false, bool InsideSwitch = false);
    private readonly record struct JumpTargets(string? Break, string? Continue, string? Fallthrough);

    private static bool IsMinimumIntegerMagnitude(Expression expression) =>
        expression is LiteralExpression { Value: decimal value } && value == 2147483648m;

    internal static void CheckDepth(SourceSpan span, int depth)
    {
        if (depth >= MaximumAstDepth)
            throw Unsupported(span, "source nesting is too deep.");
    }

    private static LanguageException Unsupported(SourceSpan span, string message) =>
        new(span, $"Freestanding target: {message}");

    private static void AppendBytes(StringBuilder output, IReadOnlyList<byte> bytes)
    {
        for (int offset = 0; offset < bytes.Count; offset += BytesPerDirective)
        {
            int count = Math.Min(BytesPerDirective, bytes.Count - offset);
            output.Append("    .byte ");
            for (int index = 0; index < count; index++)
            {
                if (index != 0)
                    output.Append(", ");
                output.Append("0x");
                output.Append(bytes[offset + index].ToString("x2", CultureInfo.InvariantCulture));
            }
            output.Append('\n');
        }
    }

    private static void Line(StringBuilder output, string line)
    {
        output.Append(line);
        output.Append('\n');
    }
}
