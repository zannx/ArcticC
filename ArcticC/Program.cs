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
        private const string FallbackVersion = "0.1.0-alpha";

        public static int Main(string[] args)
        {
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
            if (toolCommand is "compile" or "test" or "fmt")
            {
                if (hasProgramArgumentSeparator)
                    return UsageError(error, "Program arguments are only valid with the run command.");

                ReadOnlySpan<string> options = commandArguments.AsSpan(1);
                return toolCommand switch
                {
                    "test" => TestCommand.Run(options, output, error),
                    "fmt" => FormatCommand.Run(options, output, error),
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

            if (command != "run" && command != "tokens" && command != "ast")
            {
                return UsageError(error, $"Unknown command '{arguments[0]}'.");
            }

            if (trace && command != "run")
            {
                return UsageError(error, "The --trace option is only valid with the run command.");
            }

            if (hasProgramArgumentSeparator && command != "run")
                return UsageError(error, "Program arguments are only valid with the run command.");

            if (arguments.Count != 2)
            {
                var traceUsage = command == "run" ? " [--trace]" : string.Empty;
                var argumentUsage = command == "run" ? " [-- <arg>...]" : string.Empty;
                return UsageError(
                    error,
                    $"Usage: arcticc {command}{traceUsage} <file|->{argumentUsage}");
            }

            return ExecuteCommand(
                command,
                arguments[1],
                trace,
                input,
                output,
                error,
                programArguments);
        }

        private static int RunCompile(ReadOnlySpan<string> args, TextWriter output, TextWriter error)
        {
            const string usage = "Usage: arcticc compile <file> [--target native|freestanding] [-o <output>] [--gcc <path>]";
            string? source = null;
            string? destination = null;
            string? gcc = null;
            string? targetName = null;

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

                    case "--target":
                        if (targetName is not null || !TryReadCompileArgument(args, ref i, out targetName) ||
                            targetName is not ("native" or "freestanding"))
                            return UsageError(error, "Specify one compilation target: native or freestanding.");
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

            try
            {
                var target = targetName == "freestanding" ? CompilationTarget.Freestanding : CompilationTarget.Native;
                string binary = NativeCompiler.Compile(source, destination, gcc, target);
                output.WriteLine($"Compiled: {binary}");
                return Success;
            }
            catch (LanguageException exception)
            {
                WriteLanguageDiagnostic(error, source, exception);
                return LanguageError;
            }
            catch (Exception exception) when (exception is NativeCompilationException
                or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or Win32Exception)
            {
                WriteDiagnostic(error, source, 1, 1, exception.Message);
                return UsageOrIoError;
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
                _ => UsageError(error, $"Unknown command '{command}'."),
            };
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
                var interpreter = new RuntimeInterpreter(output, runtimeInput, programArguments);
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
            TextWriter error)
        {
            try
            {
                IReadOnlyList<Token> tokens = SyntaxLexer.Tokenize(source);
                WriteStatementList(SyntaxParser.Parse(tokens), output);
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
                    WriteNode(output, indent, $"Assignment {assignment.Name}", assignment.Span);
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
                    WriteNode(
                        output,
                        indent,
                        $"Function {function.Name}({string.Join(", ", function.Parameters)})",
                        function.Span);
                    WriteStatement(function.Body, output, indent + 1, depth + 1);
                    break;

                case TypeStatement type:
                    WriteNode(output, indent, $"Type {type.Name} ({string.Join(", ", type.Fields)})", type.Span);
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
                    WriteNode(output, indent, $"Name {name.Name}", name.Span);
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
                    WriteCallArguments(call.Arguments, output, indent, depth);
                    break;

                case MemberCallExpression call:
                    WriteNode(output, indent, $"Member call {call.Name}", call.Span);
                    WriteExpression(call.Target, output, indent + 1, depth + 1);
                    WriteCallArguments(call.Arguments, output, indent, depth);
                    break;

                default:
                    WriteNode(output, indent, expression.GetType().Name, expression.Span);
                    break;
            }
        }

        private static void WriteCallArguments(
            IReadOnlyList<Expression> arguments, TextWriter output, int indent, int depth)
        {
            for (int index = 0; index < arguments.Count; index++)
            {
                WriteIndented(output, indent + 1, $"Argument {index + 1}");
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
            LanguageException exception)
        {
            WriteDiagnostic(
                error,
                exception.Span.FilePath ?? sourceName,
                Math.Max(1, exception.Span.Line),
                Math.Max(1, exception.Span.Column),
                exception.Message);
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
            output.WriteLine("ArcticC - a general-purpose programming language in alpha");
            output.WriteLine();
            output.WriteLine("Usage:");
            output.WriteLine("  arcticc run [--trace] <file|-> [-- <arg>...]   Run source ('-' reads stdin)");
            output.WriteLine("  arcticc compile <file> [--target native|freestanding] [-o <output>] [--gcc <path>]");
            output.WriteLine("  arcticc test [<file|directory>]  Run ArcticC test files");
            output.WriteLine("  arcticc fmt [--check] <file|directory>  Format ArcticC source");
            output.WriteLine("  arcticc tokens <file|->          Print lexer tokens");
            output.WriteLine("  arcticc ast <file|->             Print the parsed syntax tree");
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

        private static string FormatLiteral(object? value)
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
            var attribute = typeof(Program).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            string? version = attribute?.InformationalVersion;
            if (string.IsNullOrWhiteSpace(version))
            {
                return FallbackVersion;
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
