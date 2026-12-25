using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Runtime;

public sealed partial class Interpreter
{
    internal static string? InvokeVisualHandler(IReadOnlyList<Statement> program, string entryPath,
        FunctionStatement handler, string value, CancellationToken token) =>
        new VisualSession(program, entryPath, token).InvokeText(handler, value, token, requireText: false);

    // The preview host serializes these calls so event handlers share one global scope.
    internal sealed class VisualSession
    {
        private readonly Scope _scope = new(new ExecutionState());

        internal VisualSession(IReadOnlyList<Statement> program, string entryPath, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var interpreter = CreateInterpreter(token);
            IReadOnlyList<Statement> expanded = ModuleLoader.Expand(program, entryPath);
            SemanticCheck.ValidateTypes(expanded, freestanding: false, token);
            ControlFlow initialized = interpreter.ExecuteStatements(expanded, _scope, callDepth: 0, depth: 0);
            CheckUnconsumedJump(initialized);
        }

        internal string? InvokeText(FunctionStatement handler, string value, CancellationToken token,
            bool requireText = true)
        {
            object? response = InvokeFunction(handler, value, token);
            return response switch
            {
                string message => message,
                null when !requireText => null,
                _ => throw new LanguageException(handler.Span, requireText
                    ? $"Visual handler '{handler.Name}' must return a string."
                    : $"Visual handler '{handler.Name}' must return a string or omit the return value."),
            };
        }

        internal int InvokeCounter(FunctionStatement handler, int value, CancellationToken token)
        {
            object? response = InvokeFunction(handler, (decimal)value, token);
            if (response is decimal number && number is >= int.MinValue and <= int.MaxValue && number == decimal.Truncate(number))
                return decimal.ToInt32(number);
            throw new LanguageException(handler.Span, $"Visual handler '{handler.Name}' must return a 32-bit integer.");
        }

        private object? InvokeFunction(FunctionStatement handler, object value, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (_scope.FindCallable(handler.Name) is not Function function)
                throw new LanguageException(handler.Span, $"Visual handler '{handler.Name}' is not a function.");

            var interpreter = CreateInterpreter(token);
            return interpreter.CallCallable(handler.Name, [new LiteralExpression(value, handler.Span)], [],
                handler.Span, function, _scope, callDepth: 0, depth: 0);
        }

        private static Interpreter CreateInterpreter(CancellationToken token) =>
            new(TextWriter.Null, TextReader.Null, TextWriter.Null, [], token);
    }
}
