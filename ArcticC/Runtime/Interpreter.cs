using System.Globalization;
using ArcticC.Syntax;

namespace ArcticC.Runtime;

public sealed class Interpreter(TextWriter output)
{
    private const int MaxCallDepth = 256;
    private const int MaxExecutionDepth = 768;

    public void Execute(IReadOnlyList<Statement> program) => Execute(program, entryPath: null);

    public void Execute(IReadOnlyList<Statement> program, string? entryPath)
    {
        IReadOnlyList<Statement> expanded = ModuleLoader.Expand(program, entryPath);
        ControlFlow result = ExecuteStatements(expanded, new Scope(), callDepth: 0, depth: 0);
        CheckUnconsumedJump(result);
    }

    private ControlFlow ExecuteStatements(
        IReadOnlyList<Statement> statements, Scope scope, int callDepth, int depth)
    {
        foreach (Statement statement in statements)
        {
            CheckDepth(statement.Span, depth);
            ControlFlow result = ExecuteStatement(statement, scope, callDepth, depth + 1);
            if (result.Kind != FlowKind.Next)
                return result;
        }

        return default;
    }

    private ControlFlow ExecuteStatement(Statement statement, Scope scope, int callDepth, int depth)
    {
        switch (statement)
        {
            case AssignmentStatement assignment:
                scope.Assign(assignment.Name, Evaluate(assignment.Value, scope, callDepth, depth));
                break;
            case BlockStatement block:
                return ExecuteStatements(block.Statements, scope, callDepth, depth);
            case IfStatement conditional:
                bool condition = EvaluateCondition(conditional.Condition, "if", scope, callDepth, depth);
                Statement? branch = condition ? conditional.Then : conditional.Else;
                if (branch is BlockStatement branchBlock)
                    return ExecuteStatements(branchBlock.Statements, scope, callDepth, depth);
                return branch is null ? default : ExecuteStatement(branch, scope, callDepth, depth + 1);
            case WhileStatement loop:
                return ExecuteWhile(loop, scope, callDepth, depth);
            case ForStatement loop:
                return ExecuteFor(loop, scope, callDepth, depth);
            case SwitchStatement selection:
                return ExecuteSwitch(selection, scope, callDepth, depth);
            case BreakStatement:
                return new ControlFlow(FlowKind.Break, statement.Span);
            case ContinueStatement:
                return new ControlFlow(FlowKind.Continue, statement.Span);
            case FunctionStatement function:
                if (function.Name == "izpisi" || !scope.DefineFunction(function))
                    throw new LanguageException(function.Span, $"Function '{function.Name}' is already defined.");
                break;
            case ReturnStatement returnStatement:
                if (callDepth == 0)
                    throw new LanguageException(statement.Span, "'return' is only valid inside a function.");

                return new ControlFlow(FlowKind.Return, statement.Span, returnStatement.Value is null
                    ? null
                    : Evaluate(returnStatement.Value, scope, callDepth, depth));
            case ExpressionStatement expression:
                Evaluate(expression.Expression, scope, callDepth, depth);
                break;
            default:
                throw new InvalidOperationException($"Unexpected statement {statement.GetType().Name}.");
        }

        return default;
    }

    private ControlFlow ExecuteWhile(WhileStatement loop, Scope scope, int callDepth, int depth)
    {
        while (EvaluateCondition(loop.Condition, "while", scope, callDepth, depth))
        {
            ControlFlow result = ExecuteStatements(loop.Body.Statements, scope, callDepth, depth);
            if (result.Kind == FlowKind.Break)
                return default;
            if (result.Kind == FlowKind.Return)
                return result;
        }

        return default;
    }

    private ControlFlow ExecuteFor(ForStatement loop, Scope scope, int callDepth, int depth)
    {
        if (loop.Initializer is not null)
            ExecuteStatement(loop.Initializer, scope, callDepth, depth);

        while (loop.Condition is null || EvaluateCondition(loop.Condition, "for", scope, callDepth, depth))
        {
            ControlFlow result = ExecuteStatements(loop.Body.Statements, scope, callDepth, depth);
            if (result.Kind == FlowKind.Break)
                return default;
            if (result.Kind == FlowKind.Return)
                return result;

            if (loop.Increment is not null)
                ExecuteStatement(loop.Increment, scope, callDepth, depth);
        }

        return default;
    }

    private ControlFlow ExecuteSwitch(SwitchStatement selection, Scope scope, int callDepth, int depth)
    {
        object? value = Evaluate(selection.Value, scope, callDepth, depth);
        SwitchArm? selected = null;
        SwitchArm? fallback = null;

        foreach (SwitchArm arm in selection.Arms)
        {
            if (arm.Label is null)
                fallback = arm;
            else if (Equals(value, Evaluate(arm.Label, scope, callDepth, depth)))
            {
                selected = arm;
                break;
            }
        }

        selected ??= fallback;
        if (selected is null)
            return default;

        ControlFlow result = ExecuteStatements(selected.Body.Statements, scope, callDepth, depth);
        return result.Kind == FlowKind.Break ? default : result;
    }

    private bool EvaluateCondition(Expression expression, string construct, Scope scope, int callDepth, int depth)
    {
        if (Evaluate(expression, scope, callDepth, depth) is bool condition)
            return condition;

        throw new LanguageException(expression.Span, $"The {construct} condition must be a boolean.");
    }

    private static void CheckUnconsumedJump(ControlFlow result)
    {
        if (result.Kind == FlowKind.Break)
            throw new LanguageException(result.Span, "'break' is only valid inside a loop or switch.");
        if (result.Kind == FlowKind.Continue)
            throw new LanguageException(result.Span, "'continue' is only valid inside a loop.");
    }

    private object? Evaluate(Expression expression, Scope scope, int callDepth, int depth)
    {
        CheckDepth(expression.Span, depth);
        int nextDepth = depth + 1;
        switch (expression)
        {
            case LiteralExpression literal:
                return literal.Value;
            case NameExpression name:
                return scope.Read(name);
            case UnaryExpression unary:
                object? operand = Evaluate(unary.Operand, scope, callDepth, nextDepth);
                return EvaluateUnary(unary, operand);
            case BinaryExpression binary:
                object? left = Evaluate(binary.Left, scope, callDepth, nextDepth);
                if (binary.Operator is "&&" or "and")
                    return RequireBoolean(left, binary.Span, binary.Operator) &&
                        RequireBoolean(Evaluate(binary.Right, scope, callDepth, nextDepth), binary.Span, binary.Operator);
                if (binary.Operator is "||" or "or")
                    return RequireBoolean(left, binary.Span, binary.Operator) ||
                        RequireBoolean(Evaluate(binary.Right, scope, callDepth, nextDepth), binary.Span, binary.Operator);
                if (binary.Operator == "xor")
                {
                    bool leftBoolean = RequireBoolean(left, binary.Span, "xor");
                    return leftBoolean ^ RequireBoolean(Evaluate(binary.Right, scope, callDepth, nextDepth), binary.Span, "xor");
                }

                object? right = Evaluate(binary.Right, scope, callDepth, nextDepth);
                return EvaluateBinary(binary, left, right);
            case CallExpression call:
                return Call(call, scope, callDepth, nextDepth);
            default:
                throw new InvalidOperationException($"Unexpected expression {expression.GetType().Name}.");
        }
    }

    private static void CheckDepth(SourceSpan span, int depth)
    {
        if (depth >= MaxExecutionDepth)
            throw new LanguageException(span, "Execution is too deeply nested.");
    }

    private static object EvaluateUnary(UnaryExpression expression, object? operand)
    {
        return expression.Operator switch
        {
            "+" => RequireNumber(operand, expression.Span, "+"),
            "-" => -RequireNumber(operand, expression.Span, "-"),
            "!" or "not" => !RequireBoolean(operand, expression.Span, expression.Operator),
            _ => throw new InvalidOperationException($"Unexpected unary operator '{expression.Operator}'."),
        };
    }

    private static object EvaluateBinary(BinaryExpression expression, object? left, object? right)
    {
        if (expression.Operator == "==")
            return Equals(left, right);
        if (expression.Operator == "!=")
            return !Equals(left, right);

        decimal a = RequireNumber(left, expression.Span, expression.Operator);
        decimal b = RequireNumber(right, expression.Span, expression.Operator);
        if (expression.Operator == "/" && b == 0)
            throw new LanguageException(expression.Span, "Cannot divide by zero.");
        if (expression.Operator == "%" && b == 0)
            throw new LanguageException(expression.Span, "Cannot take the remainder with a zero divisor.");

        try
        {
            return expression.Operator switch
            {
                "+" => a + b,
                "-" => a - b,
                "*" => a * b,
                "/" => a / b,
                "%" => a % b,
                "<" => a < b,
                "<=" => a <= b,
                ">" => a > b,
                ">=" => a >= b,
                _ => throw new InvalidOperationException($"Unexpected binary operator '{expression.Operator}'."),
            };
        }
        catch (OverflowException)
        {
            throw new LanguageException(expression.Span, "Number is out of range.");
        }
    }

    private static decimal RequireNumber(object? value, SourceSpan span, string operation)
    {
        if (value is decimal number)
            return number;

        throw new LanguageException(span, $"Operator '{operation}' requires numbers.");
    }

    private static bool RequireBoolean(object? value, SourceSpan span, string operation)
    {
        if (value is bool boolean)
            return boolean;

        throw new LanguageException(span, $"Operator '{operation}' requires boolean values.");
    }

    private object? Call(CallExpression call, Scope scope, int callDepth, int depth)
    {
        if (call.Name == "izpisi")
        {
            CheckArity(call, 1);
            object? value = Evaluate(call.Arguments[0], scope, callDepth, depth);
            output.Write(Format(value));
            return null;
        }

        Function? function = scope.FindFunction(call.Name);
        if (function is null)
            return CallBuiltin(call, scope, callDepth, depth);

        IReadOnlyList<string> parameters = function.Declaration.Parameters;
        CheckArity(call, parameters.Count);
        if (callDepth >= MaxCallDepth)
            throw new LanguageException(call.Span, "Maximum function call depth exceeded.");

        var local = new Scope(function.Closure);
        for (int i = 0; i < parameters.Count; i++)
        {
            object? argument = Evaluate(call.Arguments[i], scope, callDepth, depth);
            local.BindParameter(parameters[i], argument);
        }

        ControlFlow result = ExecuteStatements(function.Declaration.Body.Statements, local, callDepth + 1, depth);
        CheckUnconsumedJump(result);
        return result.Value;
    }

    private object? CallBuiltin(CallExpression call, Scope scope, int callDepth, int depth)
    {
        int arity = call.Name switch
        {
            "abs" or "floor" or "sin" or "cos" or "sqrt" or "sleep" => 1,
            "pow" => 2,
            _ => throw new LanguageException(call.Span, $"Unknown function '{call.Name}'."),
        };
        CheckArity(call, arity);

        decimal first = EvaluateNumberArgument(call, 0, scope, callDepth, depth);
        return call.Name switch
        {
            "abs" => Math.Abs(first),
            "floor" => Math.Floor(first),
            "sin" => FromDouble(Math.Sin((double)first), call),
            "cos" => FromDouble(Math.Cos((double)first), call),
            "sqrt" => FromDouble(Math.Sqrt((double)first), call),
            "pow" => Power(first, EvaluateNumberArgument(call, 1, scope, callDepth, depth), call),
            "sleep" => Sleep(first, call.Span),
            _ => throw new InvalidOperationException($"Unexpected built-in function '{call.Name}'."),
        };
    }

    private decimal EvaluateNumberArgument(CallExpression call, int index, Scope scope, int callDepth, int depth)
    {
        Expression argument = call.Arguments[index];
        if (Evaluate(argument, scope, callDepth, depth) is decimal number)
            return number;

        throw new LanguageException(argument.Span,
            $"Argument {index + 1} of '{call.Name}' must be a number.");
    }

    private static decimal Power(decimal value, decimal exponent, CallExpression call)
    {
        if ((value == 0 && exponent < 0) || (value < 0 && exponent != decimal.Truncate(exponent)))
            throw Undefined(call);

        decimal magnitude = FromDouble(Math.Pow((double)Math.Abs(value), (double)exponent), call);
        return value < 0 && exponent % 2 != 0 ? -magnitude : magnitude;
    }

    private static decimal FromDouble(double result, CallExpression call)
    {
        if (double.IsNaN(result))
            throw Undefined(call);

        try
        {
            return (decimal)result;
        }
        catch (OverflowException)
        {
            throw new LanguageException(call.Span, $"Result of '{call.Name}' is outside the decimal range.");
        }
    }

    private static LanguageException Undefined(CallExpression call) =>
        new(call.Span, $"'{call.Name}' is undefined for the given argument(s).");

    private object? Sleep(decimal milliseconds, SourceSpan span)
    {
        if (milliseconds < 0 || milliseconds > 60_000 || milliseconds != decimal.Truncate(milliseconds))
            throw new LanguageException(span, "'sleep' requires a whole number of milliseconds from 0 to 60000.");

        output.Flush();
        if (milliseconds != 0)
            Thread.Sleep((int)milliseconds);
        return null;
    }

    private static void CheckArity(CallExpression call, int expected)
    {
        if (call.Arguments.Count != expected)
        {
            throw new LanguageException(call.Span,
                $"Function '{call.Name}' expects {expected} argument(s), got {call.Arguments.Count}.");
        }
    }

    private static string Format(object? value) => value switch
    {
        null => "",
        bool boolean => boolean ? "true" : "false",
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    private enum FlowKind { Next, Break, Continue, Return }

    private readonly record struct ControlFlow(FlowKind Kind, SourceSpan Span, object? Value = null);

    private sealed record Function(FunctionStatement Declaration, Scope Closure);

    private sealed class Scope(Scope? parent = null)
    {
        private readonly Dictionary<string, object?> _variables = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Function> _functions = new(StringComparer.Ordinal);

        public void BindParameter(string name, object? value) => _variables.Add(name, value);

        public void Assign(string name, object? value)
        {
            Scope owner = FindVariableScope(name) ?? this;
            owner._variables[name] = value;
        }

        public object? Read(NameExpression name)
        {
            Scope owner = FindVariableScope(name.Name)
                ?? throw new LanguageException(name.Span, $"Unknown variable '{name.Name}'.");
            return owner._variables[name.Name];
        }

        private Scope? FindVariableScope(string name)
        {
            for (Scope? scope = this; scope is not null; scope = scope.Parent)
            {
                if (scope._variables.ContainsKey(name))
                    return scope;
            }

            return null;
        }

        public bool DefineFunction(FunctionStatement declaration) =>
            _functions.TryAdd(declaration.Name, new Function(declaration, this));

        public Function? FindFunction(string name)
        {
            for (Scope? scope = this; scope is not null; scope = scope.Parent)
            {
                if (scope._functions.TryGetValue(name, out Function? function))
                    return function;
            }

            return null;
        }

        private Scope? Parent { get; } = parent;
    }
}
