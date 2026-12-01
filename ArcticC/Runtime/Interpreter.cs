using System.Globalization;
using ArcticC.Syntax;

namespace ArcticC.Runtime;

public sealed class Interpreter(TextWriter output)
{
    private const int MaxCallDepth = 256;
    private const int MaxExecutionDepth = 768;

    public void Execute(IReadOnlyList<Statement> program)
    {
        ExecuteStatements(program, new Scope(), callDepth: 0, depth: 0);
    }

    private ReturnValue? ExecuteStatements(
        IReadOnlyList<Statement> statements, Scope scope, int callDepth, int depth)
    {
        foreach (Statement statement in statements)
        {
            CheckDepth(statement.Span, depth);
            ReturnValue? result = ExecuteStatement(statement, scope, callDepth, depth + 1);
            if (result is not null)
                return result;
        }

        return null;
    }

    private ReturnValue? ExecuteStatement(Statement statement, Scope scope, int callDepth, int depth)
    {
        switch (statement)
        {
            case AssignmentStatement assignment:
                scope.Assign(assignment.Name, Evaluate(assignment.Value, scope, callDepth, depth));
                break;
            case BlockStatement block:
                return ExecuteStatements(block.Statements, scope, callDepth, depth);
            case IfStatement conditional:
                if (Evaluate(conditional.Condition, scope, callDepth, depth) is not bool condition)
                    throw new LanguageException(conditional.Condition.Span, "The if condition must be a boolean.");

                BlockStatement? branch = condition ? conditional.Then : conditional.Else;
                return branch is null ? null : ExecuteStatements(branch.Statements, scope, callDepth, depth);
            case FunctionStatement function:
                if (function.Name == "izpisi" || !scope.DefineFunction(function))
                    throw new LanguageException(function.Span, $"Function '{function.Name}' is already defined.");
                break;
            case ReturnStatement returnStatement:
                if (callDepth == 0)
                    throw new LanguageException(statement.Span, "'return' is only valid inside a function.");

                return new ReturnValue(returnStatement.Value is null
                    ? null
                    : Evaluate(returnStatement.Value, scope, callDepth, depth));
            case ExpressionStatement expression:
                Evaluate(expression.Expression, scope, callDepth, depth);
                break;
            default:
                throw new InvalidOperationException($"Unexpected statement {statement.GetType().Name}.");
        }

        return null;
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

    private static decimal EvaluateUnary(UnaryExpression expression, object? operand)
    {
        decimal value = RequireNumber(operand, expression.Span, expression.Operator);
        return expression.Operator switch
        {
            "+" => value,
            "-" => -value,
            _ => throw new InvalidOperationException($"Unexpected unary operator '{expression.Operator}'."),
        };
    }

    private static object EvaluateBinary(BinaryExpression expression, object? left, object? right)
    {
        if (expression.Operator == "==")
            return Equals(left, right);

        decimal a = RequireNumber(left, expression.Span, expression.Operator);
        decimal b = RequireNumber(right, expression.Span, expression.Operator);
        if (expression.Operator == "/" && b == 0)
            throw new LanguageException(expression.Span, "Cannot divide by zero.");

        try
        {
            return expression.Operator switch
            {
                "+" => a + b,
                "-" => a - b,
                "*" => a * b,
                "/" => a / b,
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

    private object? Call(CallExpression call, Scope scope, int callDepth, int depth)
    {
        if (call.Name == "izpisi")
        {
            CheckArity(call, 1);
            object? value = Evaluate(call.Arguments[0], scope, callDepth, depth);
            output.Write(Format(value));
            return null;
        }

        Function function = scope.FindFunction(call);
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

        return ExecuteStatements(function.Declaration.Body.Statements, local, callDepth + 1, depth)?.Value;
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

    private sealed record ReturnValue(object? Value);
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

        public Function FindFunction(CallExpression call)
        {
            for (Scope? scope = this; scope is not null; scope = scope.Parent)
            {
                if (scope._functions.TryGetValue(call.Name, out Function? function))
                    return function;
            }

            throw new LanguageException(call.Span, $"Unknown function '{call.Name}'.");
        }

        private Scope? Parent { get; } = parent;
    }
}
