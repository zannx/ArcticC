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
        var state = new ExecutionState();
        ControlFlow result = ExecuteStatements(expanded, new Scope(state), callDepth: 0, depth: 0);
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
            case ModuleStatement module:
                ExecuteModule(module, scope, callDepth, depth);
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
            case FallthroughStatement:
                return new ControlFlow(FlowKind.Fallthrough, statement.Span);
            case FunctionStatement function:
                if (function.Name == "izpisi" || !scope.DefineFunction(function))
                    throw new LanguageException(function.Span, $"Function or type '{function.Name}' is already defined.");
                break;
            case TypeStatement type:
                if (type.Name == "izpisi" || !scope.DefineType(type))
                    throw new LanguageException(type.Span, $"Function or type '{type.Name}' is already defined.");
                break;
            case IndexAssignmentStatement assignment:
                AssignIndex(assignment, scope, callDepth, depth);
                break;
            case MemberAssignmentStatement assignment:
                AssignMember(assignment, scope, callDepth, depth);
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

    private void ExecuteModule(ModuleStatement statement, Scope importingScope, int callDepth, int depth)
    {
        Dictionary<string, ModuleValue> modules = importingScope.State.Modules;
        if (importingScope.TryGetLocalValue(statement.Alias, out object? existing))
        {
            if (modules.TryGetValue(statement.Key, out ModuleValue? existingModule) &&
                ReferenceEquals(existing, existingModule))
            {
                return;
            }

            throw new LanguageException(
                statement.Span,
                $"Module alias '{statement.Alias}' is already bound.");
        }

        if (!modules.TryGetValue(statement.Key, out ModuleValue? module))
        {
            var moduleScope = new Scope(importingScope.State);
            module = new ModuleValue(moduleScope);
            modules.Add(statement.Key, module);

            ControlFlow result = ExecuteStatements(statement.Statements, moduleScope, callDepth, depth);
            CheckUnconsumedJump(result);
        }

        importingScope.BindModuleAlias(statement.Alias, module, statement.Span);
    }

    private void AssignIndex(
        IndexAssignmentStatement assignment, Scope scope, int callDepth, int depth)
    {
        object? target = Evaluate(assignment.Target, scope, callDepth, depth);
        object? indexValue = Evaluate(assignment.Index, scope, callDepth, depth);
        ArrayValue array = RequireArray(target, assignment.Target.Span);
        int index = RequireArrayIndex(indexValue, array.Count, assignment.Index.Span);
        object? value = Evaluate(assignment.Value, scope, callDepth, depth);
        array[index] = value;
    }

    private void AssignMember(
        MemberAssignmentStatement assignment, Scope scope, int callDepth, int depth)
    {
        object? target = Evaluate(assignment.Target, scope, callDepth, depth);
        if (target is ModuleValue)
        {
            throw new LanguageException(
                assignment.Span,
                $"Module namespace member '{assignment.Name}' cannot be assigned.");
        }

        if (target is not InstanceValue instance)
            throw new LanguageException(assignment.Target.Span, "Member assignment requires a type instance.");
        if (!instance.HasField(assignment.Name))
        {
            throw new LanguageException(
                assignment.Span,
                $"Type '{instance.Type.Name}' has no field '{assignment.Name}'.");
        }

        object? value = Evaluate(assignment.Value, scope, callDepth, depth);
        instance.SetField(assignment.Name, value);
    }

    private ControlFlow ExecuteWhile(WhileStatement loop, Scope scope, int callDepth, int depth)
    {
        while (EvaluateCondition(loop.Condition, "while", scope, callDepth, depth))
        {
            ControlFlow result = ExecuteStatements(loop.Body.Statements, scope, callDepth, depth);
            if (result.Kind == FlowKind.Break)
                return default;
            if (result.Kind is FlowKind.Return or FlowKind.Fallthrough)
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
            if (result.Kind is FlowKind.Return or FlowKind.Fallthrough)
                return result;

            if (loop.Increment is not null)
                ExecuteStatement(loop.Increment, scope, callDepth, depth);
        }

        return default;
    }

    private ControlFlow ExecuteSwitch(SwitchStatement selection, Scope scope, int callDepth, int depth)
    {
        object? value = Evaluate(selection.Value, scope, callDepth, depth);
        int selected = -1;
        int fallback = -1;

        for (int i = 0; i < selection.Arms.Count; i++)
        {
            SwitchArm arm = selection.Arms[i];
            if (arm.Label is null)
                fallback = i;
            else if (Equals(value, Evaluate(arm.Label, scope, callDepth, depth)))
            {
                selected = i;
                break;
            }
        }

        if (selected < 0)
            selected = fallback;
        if (selected < 0)
            return default;

        for (int i = selected; i < selection.Arms.Count; i++)
        {
            ControlFlow result = ExecuteStatements(
                selection.Arms[i].Body.Statements,
                scope,
                callDepth,
                depth);
            if (result.Kind == FlowKind.Fallthrough)
                continue;
            return result.Kind == FlowKind.Break ? default : result;
        }

        return default;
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
        if (result.Kind == FlowKind.Fallthrough)
            throw new LanguageException(result.Span, "'fallthrough' is only valid inside a switch.");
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
            case ArrayExpression array:
                {
                    var values = new object?[array.Elements.Count];
                    for (int i = 0; i < values.Length; i++)
                        values[i] = Evaluate(array.Elements[i], scope, callDepth, nextDepth);
                    return new ArrayValue(values);
                }
            case IndexExpression index:
                {
                    object? target = Evaluate(index.Target, scope, callDepth, nextDepth);
                    object? indexValue = Evaluate(index.Index, scope, callDepth, nextDepth);
                    ArrayValue array = RequireArray(target, index.Target.Span);
                    return array[RequireArrayIndex(indexValue, array.Count, index.Index.Span)];
                }
            case MemberExpression member:
                return ReadMember(
                    Evaluate(member.Target, scope, callDepth, nextDepth),
                    member.Name,
                    member.Span);
            case MemberCallExpression call:
                return CallMember(call, scope, callDepth, nextDepth);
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
        if (expression.Operator == "+" && (left is string || right is string))
            return Format(left) + Format(right);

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
        return ParseNumber(
            value,
            span,
            $"Operator '{operation}' requires numbers.");
    }

    private static decimal ParseNumber(object? value, SourceSpan span, string invalidMessage)
    {
        if (value is decimal number)
            return number;

        if (value is string text && IsAsciiDecimal(text))
        {
            if (decimal.TryParse(
                text,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out decimal parsed))
            {
                return parsed;
            }

            throw new LanguageException(span, "Number is out of range.");
        }

        throw new LanguageException(span, invalidMessage);
    }

    private static bool IsAsciiDecimal(string text)
    {
        if (text.Length == 0)
            return false;

        int index = text[0] is '+' or '-' ? 1 : 0;
        bool hasDigit = false;
        bool hasPoint = false;
        for (; index < text.Length; index++)
        {
            char character = text[index];
            if (character is >= '0' and <= '9')
            {
                hasDigit = true;
                continue;
            }

            if (character == '.' && !hasPoint)
            {
                hasPoint = true;
                continue;
            }

            return false;
        }

        return hasDigit;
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
            CheckArity(call.Name, call.Arguments, call.Span, 1);
            object? value = Evaluate(call.Arguments[0], scope, callDepth, depth);
            output.Write(Format(value));
            return null;
        }

        Callable? callable = scope.FindCallable(call.Name);
        if (callable is null)
            return CallBuiltin(call, scope, callDepth, depth);

        return CallCallable(
            call.Name,
            call.Arguments,
            call.Span,
            callable,
            scope,
            callDepth,
            depth);
    }

    private object? CallMember(
        MemberCallExpression call, Scope scope, int callDepth, int depth)
    {
        object? target = Evaluate(call.Target, scope, callDepth, depth);
        if (target is not ModuleValue module)
            throw new LanguageException(call.Target.Span, "Member calls require a module namespace.");

        Callable? callable = module.Scope.FindCallable(call.Name);
        if (callable is null)
        {
            throw new LanguageException(
                call.Span,
                $"Module has no function or type '{call.Name}'.");
        }

        return CallCallable(
            call.Name,
            call.Arguments,
            call.Span,
            callable,
            scope,
            callDepth,
            depth);
    }

    private object? CallCallable(
        string name,
        IReadOnlyList<Expression> arguments,
        SourceSpan span,
        Callable callable,
        Scope callerScope,
        int callDepth,
        int depth)
    {
        if (callable is UserType type)
        {
            IReadOnlyList<string> fields = type.Declaration.Fields;
            CheckArity(name, arguments, span, fields.Count);
            var values = new object?[fields.Count];
            for (int i = 0; i < fields.Count; i++)
                values[i] = Evaluate(arguments[i], callerScope, callDepth, depth);
            return new InstanceValue(type, values);
        }

        var function = (Function)callable;
        IReadOnlyList<string> parameters = function.Declaration.Parameters;
        CheckArity(name, arguments, span, parameters.Count);
        if (callDepth >= MaxCallDepth)
            throw new LanguageException(span, "Maximum function call depth exceeded.");

        var local = new Scope(function.Closure);
        for (int i = 0; i < parameters.Count; i++)
        {
            object? argument = Evaluate(arguments[i], callerScope, callDepth, depth);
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
            "len" => 1,
            _ => throw new LanguageException(call.Span, $"Unknown function '{call.Name}'."),
        };
        CheckArity(call.Name, call.Arguments, call.Span, arity);

        if (call.Name == "len")
        {
            object? value = Evaluate(call.Arguments[0], scope, callDepth, depth);
            if (value is ArrayValue array)
                return (decimal)array.Count;
            throw new LanguageException(call.Arguments[0].Span, "Argument 1 of 'len' must be an array.");
        }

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
        object? value = Evaluate(argument, scope, callDepth, depth);
        return ParseNumber(
            value,
            argument.Span,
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

    private static void CheckArity(
        string name, IReadOnlyList<Expression> arguments, SourceSpan span, int expected)
    {
        if (arguments.Count != expected)
        {
            throw new LanguageException(span,
                $"Function '{name}' expects {expected} argument(s), got {arguments.Count}.");
        }
    }

    private static object? ReadMember(object? target, string name, SourceSpan span)
    {
        if (target is InstanceValue instance)
        {
            if (instance.TryGetField(name, out object? value))
                return value;
            throw new LanguageException(span, $"Type '{instance.Type.Name}' has no field '{name}'.");
        }

        if (target is ModuleValue module)
            return module.Scope.ReadExport(name, span);

        throw new LanguageException(span, "Member access requires a type instance or module namespace.");
    }

    private static ArrayValue RequireArray(object? value, SourceSpan span)
    {
        if (value is ArrayValue array)
            return array;
        throw new LanguageException(span, "Indexing requires an array.");
    }

    private static int RequireArrayIndex(object? value, int length, SourceSpan span)
    {
        if (value is not decimal number || number != decimal.Truncate(number))
            throw new LanguageException(span, "Array index must be a whole number.");
        if (number < 0 || number >= length)
        {
            throw new LanguageException(
                span,
                $"Array index {number.ToString(CultureInfo.InvariantCulture)} is out of bounds for length {length}.");
        }

        return decimal.ToInt32(number);
    }

    private static string Format(object? value) => value switch
    {
        null => "",
        bool boolean => boolean ? "true" : "false",
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        ArrayValue => "<array>",
        InstanceValue instance => $"<{instance.Type.Name}>",
        ModuleValue => "<module>",
        _ => value.ToString() ?? "",
    };

    private enum FlowKind { Next, Break, Continue, Fallthrough, Return }

    private readonly record struct ControlFlow(FlowKind Kind, SourceSpan Span, object? Value = null);

    private abstract record Callable;

    private sealed record Function(FunctionStatement Declaration, Scope Closure) : Callable;

    private sealed record UserType(TypeStatement Declaration) : Callable
    {
        public string Name => Declaration.Name;
    }

    private sealed class ArrayValue(object?[] values)
    {
        public int Count => values.Length;

        public object? this[int index]
        {
            get => values[index];
            set => values[index] = value;
        }
    }

    private sealed class InstanceValue
    {
        private readonly Dictionary<string, object?> _fields;

        public InstanceValue(UserType type, IReadOnlyList<object?> values)
        {
            Type = type;
            _fields = new Dictionary<string, object?>(type.Declaration.Fields.Count, StringComparer.Ordinal);
            for (int i = 0; i < type.Declaration.Fields.Count; i++)
                _fields.Add(type.Declaration.Fields[i], values[i]);
        }

        public UserType Type { get; }

        public bool HasField(string name) => _fields.ContainsKey(name);

        public bool TryGetField(string name, out object? value) => _fields.TryGetValue(name, out value);

        public void SetField(string name, object? value) => _fields[name] = value;
    }

    private sealed class ModuleValue(Scope scope)
    {
        public Scope Scope { get; } = scope;
    }

    private sealed class ExecutionState
    {
        public Dictionary<string, ModuleValue> Modules { get; } = new(StringComparer.Ordinal);
    }

    private sealed class Scope
    {
        private readonly Dictionary<string, object?> _variables = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Callable> _callables = new(StringComparer.Ordinal);

        public Scope(ExecutionState state)
        {
            State = state;
        }

        public Scope(Scope parent)
        {
            Parent = parent;
            State = parent.State;
        }

        public ExecutionState State { get; }

        public void BindParameter(string name, object? value) => _variables.Add(name, value);

        public void BindModuleAlias(string name, ModuleValue module, SourceSpan span)
        {
            if (_variables.TryGetValue(name, out object? existing))
            {
                if (ReferenceEquals(existing, module))
                    return;
                throw new LanguageException(span, $"Module alias '{name}' is already bound.");
            }

            _variables.Add(name, module);
        }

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

        public object? ReadExport(string name, SourceSpan span)
        {
            if (_variables.TryGetValue(name, out object? value))
                return value;
            throw new LanguageException(span, $"Module has no exported value '{name}'.");
        }

        public bool TryGetLocalValue(string name, out object? value) =>
            _variables.TryGetValue(name, out value);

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
            _callables.TryAdd(declaration.Name, new Function(declaration, this));

        public bool DefineType(TypeStatement declaration) =>
            _callables.TryAdd(declaration.Name, new UserType(declaration));

        public Callable? FindCallable(string name)
        {
            for (Scope? scope = this; scope is not null; scope = scope.Parent)
            {
                if (scope._callables.TryGetValue(name, out Callable? callable))
                    return callable;
            }

            return null;
        }

        private Scope? Parent { get; }
    }
}
