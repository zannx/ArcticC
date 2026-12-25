using System.Globalization;
using System.Security;
using System.Text;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Runtime;

public sealed partial class Interpreter
{
    private const int MaxCallDepth = 256;
    private const int MaxExecutionDepth = 768;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly TextWriter output;
    private readonly TextReader input;
    private readonly TextWriter error;
    private readonly string[] programArguments;
    private readonly CancellationToken executionCancellation;

    public Interpreter(TextWriter output)
        : this(output, Console.In, [])
    {
    }

    public Interpreter(TextWriter output, TextReader input)
        : this(output, input, [])
    {
    }

    public Interpreter(
        TextWriter output,
        TextReader input,
        IReadOnlyList<string> programArguments)
        : this(output, input, Console.Error, programArguments)
    {
    }

    internal Interpreter(
        TextWriter output,
        TextReader input,
        TextWriter error,
        IReadOnlyList<string> programArguments,
        CancellationToken executionCancellation = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(programArguments);
        this.output = TextWriter.Synchronized(output);
        this.input = input;
        this.error = ReferenceEquals(error, output) ? this.output : TextWriter.Synchronized(error);
        this.programArguments = programArguments.ToArray();
        this.executionCancellation = executionCancellation;
    }

    public void Execute(IReadOnlyList<Statement> program) => Execute(program, entryPath: null);

    public void Execute(IReadOnlyList<Statement> program, string? entryPath) =>
        ExecuteExpanded(Prepare(program, entryPath, executionCancellation));

    private static IReadOnlyList<Statement> Prepare(
        IReadOnlyList<Statement> program, string? entryPath, CancellationToken cancellationToken)
    {
        var expanded = ModuleLoader.Expand(program, entryPath, cancellationToken: cancellationToken);
        SemanticCheck.ValidateTypes(expanded, freestanding: false, cancellationToken);
        return expanded;
    }

    internal void ExecuteExpanded(IReadOnlyList<Statement> expanded) => ExecuteExpanded(expanded, null, null);

    private void ExecuteExpanded(IReadOnlyList<Statement> expanded, IInterpreterDebugger? debugger, DebugSites? sites)
    {
        var state = new ExecutionState();
        var global = new Scope(state);
        state.Entry = global;
        if (debugger is not null)
            state.Trace = new DebugTrace(debugger, sites!, global);
        using var workers = new WorkerGroup(global, this);
        state.Workers = workers;
        ControlFlow result = ExecuteStatements(expanded, global, callDepth: 0, depth: 0);
        CheckUnconsumedJump(result);
        workers.Drain();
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
        scope.State.Trace?.Before(statement);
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
                if (IsPrintAlias(function.Name) || !scope.DefineFunction(function))
                    throw new LanguageException(function.Span, $"Function or type '{function.Name}' is already defined.");
                break;
            case TypeStatement type:
                if (IsPrintAlias(type.Name) || !scope.DefineType(type))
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
            module = new ModuleValue(moduleScope, statement.HasExplicitExports);
            modules.Add(statement.Key, module);

            importingScope.State.Trace?.Enter(statement.Alias, statement.Span, moduleScope);
            ControlFlow result = ExecuteStatements(statement.Statements, moduleScope, callDepth, depth);
            importingScope.State.Trace?.Leave();
            CheckUnconsumedJump(result);
        }

        importingScope.BindModuleAlias(statement.Alias, module, statement.Span);
    }

    private void AssignIndex(
        IndexAssignmentStatement assignment, Scope scope, int callDepth, int depth)
    {
        object? target = Evaluate(assignment.Target, scope, callDepth, depth);
        object? indexValue = Evaluate(assignment.Index, scope, callDepth, depth);
        switch (target)
        {
            case ArrayValue array:
                {
                    int index = RequireSequenceIndex(
                        indexValue,
                        array.Count,
                        assignment.Index.Span,
                        "Array");
                    object? value = Evaluate(assignment.Value, scope, callDepth, depth);
                    array[index] = value;
                    return;
                }
            case ListValue list:
                {
                    int index = RequireSequenceIndex(
                        indexValue,
                        list.Count,
                        assignment.Index.Span,
                        "List");
                    object? value = Evaluate(assignment.Value, scope, callDepth, depth);
                    index = RequireSequenceIndex(
                        indexValue,
                        list.Count,
                        assignment.Index.Span,
                        "List");
                    list[index] = value;
                    return;
                }
            case DictionaryValue dictionary:
                {
                    string key = RequireDictionaryKey(indexValue, assignment.Index.Span);
                    object? value = Evaluate(assignment.Value, scope, callDepth, depth);
                    dictionary[key] = value;
                    return;
                }
            default:
                throw new LanguageException(
                    assignment.Target.Span,
                    "Index assignment requires an array, list, or dictionary.");
        }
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
            scope.State.Trace?.Before(loop);
        }

        return default;
    }

    private ControlFlow ExecuteFor(ForStatement loop, Scope scope, int callDepth, int depth)
    {
        if (loop.Initializer is not null)
            ExecuteStatement(loop.Initializer, scope, callDepth, depth);

        while (loop.Condition is null || EvaluateCondition(loop.Condition, "for", scope, callDepth, depth))
        {
            executionCancellation.ThrowIfCancellationRequested();
            ControlFlow result = ExecuteStatements(loop.Body.Statements, scope, callDepth, depth);
            if (result.Kind == FlowKind.Break)
                return default;
            if (result.Kind is FlowKind.Return or FlowKind.Fallthrough)
                return result;

            if (loop.Increment is not null)
                ExecuteStatement(loop.Increment, scope, callDepth, depth);
            scope.State.Trace?.Before(loop, repeat: true);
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
                    return ReadIndex(target, indexValue, index.Target.Span, index.Index.Span);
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

    private void CheckDepth(SourceSpan span, int depth)
    {
        executionCancellation.ThrowIfCancellationRequested();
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
        Callable? callable = IsPrintAlias(call.Name) ? null : scope.FindCallable(call.Name);
        if (callable is null)
            return CallBuiltin(call, scope, callDepth, depth);

        return CallCallable(
            call.Name,
            call.Arguments,
            call.ArgumentNames,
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

        return CallCallable(
            call.Name,
            call.Arguments,
            call.ArgumentNames,
            call.Span,
            module.GetCallable(call.Name, call.Span),
            scope,
            callDepth,
            depth);
    }

    private object? CallCallable(
        string name,
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<string?> names,
        SourceSpan span,
        Callable callable,
        Scope callerScope,
        int callDepth,
        int depth)
    {
        if (callable is UserType type)
        {
            IReadOnlyList<string> fields = type.Declaration.Fields;
            int[]? order = names.Count == 0 ? null : ArgumentBinding.Bind(type.Declaration, arguments.Count, names, span);
            if (order is null)
                CheckArity(name, arguments, span, fields.Count);
            var values = new object?[fields.Count];
            for (int i = 0; i < fields.Count; i++)
                values[i] = Evaluate(arguments[i], callerScope, callDepth, depth);
            return new InstanceValue(type, order is null ? values : order.Select(i => values[i]).ToArray());
        }

        var function = (Function)callable;
        IReadOnlyList<string> parameters = function.Declaration.Parameters;
        int[]? sources = null;
        if (names.Count != 0 || function.Declaration.Defaults.Count != 0 && arguments.Count != parameters.Count)
            sources = ArgumentBinding.Bind(function.Declaration, arguments.Count, names, span);
        else
            CheckArity(name, arguments, span, parameters.Count);
        if (callDepth >= MaxCallDepth)
            throw new LanguageException(span, "Maximum function call depth exceeded.");

        var local = new Scope(function.Closure);
        object?[]? evaluated = null;
        if (sources is not null)
        {
            evaluated = new object?[arguments.Count];
            for (int i = 0; i < arguments.Count; i++)
                evaluated[i] = Evaluate(arguments[i], callerScope, callDepth, depth);
        }
        for (int i = 0; i < parameters.Count; i++)
        {
            object? argument = sources is null ? Evaluate(arguments[i], callerScope, callDepth, depth)
                : sources[i] >= 0 ? evaluated![sources[i]] : function.Declaration.Defaults[i]!.Value;
            local.BindParameter(parameters[i], argument);
        }

        callerScope.State.Trace?.Enter(name, span, local);
        ControlFlow result;
        try { result = ExecuteStatements(function.Declaration.Body.Statements, local, callDepth + 1, depth); }
        finally { callerScope.State.Trace?.Leave(); }
        CheckUnconsumedJump(result);
        return result.Value;
    }

    private static int? FixedBuiltinArity(string name) => name switch
    {
        "abs" or "floor" or "sin" or "cos" or "sqrt" or "sleep" => 1,
        "pow" => 2,
        "len" or "$count" or "pop" or "keys" or "assert" => 1,
        "push" or "has" or "remove" => 2,
        "args" or "readLine" or "preberi" or "list" or "dict" => 0,
        "__string_trim" or "__string_parseNumber" or "__fs_readText" => 1,
        "__string_split" or "__fs_writeText" or "__stdlib" => 2,
        _ => null,
    };

    // Both Slovenian spellings are reserved. User functions may still shadow English print.
    internal static bool IsPrintAlias(string name) => name is "izpiši" or "izpisi";

    internal static bool IsBuiltin(string name) => name == "print" || IsPrintAlias(name) || FixedBuiltinArity(name) is not null;

    internal static void CheckBuiltinArity(CallExpression call)
    {
        if (call.ArgumentNames.Count != 0)
            throw new LanguageException(call.Span, $"Built-in '{call.Name}' does not accept named arguments.");
        if (call.Name == "print" || IsPrintAlias(call.Name))
        {
            if (call.Arguments.Count == 0)
                CheckArity(call.Name, call.Arguments, call.Span, 1);
            return;
        }

        int arity = FixedBuiltinArity(call.Name)
            ?? throw new LanguageException(call.Span, $"Unknown function '{call.Name}'.");
        CheckArity(call.Name, call.Arguments, call.Span, arity);
    }

    private object? CallBuiltin(CallExpression call, Scope scope, int callDepth, int depth)
    {
        CheckBuiltinArity(call);
        if (OperatingSystem.IsBrowser() && call.Name is ("sleep" or "__fs_readText" or "__fs_writeText"))
            throw new LanguageException(call.Span, $"'{call.Name}' is unavailable in the browser playground.");
        if (call.Name == "print" || IsPrintAlias(call.Name))
        {
            string firstValue = Format(Evaluate(call.Arguments[0], scope, callDepth, depth));
            if (call.Arguments.Count == 1)
            {
                output.Write(firstValue);
                return null;
            }

            var text = new StringBuilder(firstValue);
            for (int i = 1; i < call.Arguments.Count; i++)
            {
                text.Append(',');
                text.Append(Format(Evaluate(call.Arguments[i], scope, callDepth, depth)));
            }
            output.Write(text.ToString());
            return null;
        }

        if (call.Name == "__stdlib")
        {
            string operation = EvaluateStringArgument(call, 0, scope, callDepth, depth);
            if (OperatingSystem.IsBrowser() && operation.Split('.', 2)[0] is not
                ("io" or "test" or "string" or "json" or "csv" or "diff"))
                throw new LanguageException(call.Span, $"'{operation}' is unavailable in the browser playground.");
            SafeExecutionPolicy.DemandOperation(operation, call.Span);
            if (Evaluate(call.Arguments[1], scope, callDepth, depth) is not ArrayValue arguments)
                throw new LanguageException(call.Span, "Standard library arguments must be an array.");
            if (operation is "async.spawn" or "async.isDone" or "async.join")
            {
                var workers = scope.State.Workers ??
                    throw new LanguageException(call.Span, "Workers require the main hosted program.");
                return workers.Invoke(operation, arguments.Values, call.Span);
            }
            if (operation == "http.serve")
                return ServeWeb(arguments.Values, scope.State, call.Span);
            return CallStandardLibrary(operation, arguments.Values, call.Span);
        }

        if (call.Name == "args")
            return CreateProgramArguments();

        if (call.Name is "readLine" or "preberi")
            return ReadInput(call.Span);

        if (call.Name == "list")
            return new ListValue();

        if (call.Name == "dict")
            return new DictionaryValue();

        if (call.Name == "assert")
        {
            Expression argument = call.Arguments[0];
            object? value = Evaluate(argument, scope, callDepth, depth);
            if (value is not bool condition)
            {
                throw new LanguageException(
                    argument.Span,
                    "Argument 1 of 'assert' must be a boolean.");
            }

            if (!condition)
                throw new LanguageException(call.Span, "Assertion failed.");
            return null;
        }

        if (call.Name == "push")
        {
            ListValue list = EvaluateListArgument(call, 0, scope, callDepth, depth);
            object? value = Evaluate(call.Arguments[1], scope, callDepth, depth);
            list.Add(value);
            return (decimal)list.Count;
        }

        if (call.Name == "pop")
        {
            ListValue list = EvaluateListArgument(call, 0, scope, callDepth, depth);
            return list.Pop();
        }

        if (call.Name == "has")
        {
            DictionaryValue dictionary = EvaluateDictionaryArgument(
                call, 0, scope, callDepth, depth);
            string key = EvaluateStringArgument(call, 1, scope, callDepth, depth);
            return dictionary.ContainsKey(key);
        }

        if (call.Name == "remove")
        {
            DictionaryValue dictionary = EvaluateDictionaryArgument(
                call, 0, scope, callDepth, depth);
            string key = EvaluateStringArgument(call, 1, scope, callDepth, depth);
            return dictionary.Remove(key);
        }

        if (call.Name == "keys")
        {
            DictionaryValue dictionary = EvaluateDictionaryArgument(
                call, 0, scope, callDepth, depth);
            return dictionary.CreateKeysArray();
        }

        if (call.Name == "__string_trim")
        {
            string text = EvaluateStringArgument(call, 0, scope, callDepth, depth);
            return TrimAsciiWhitespace(text);
        }

        if (call.Name == "__string_split")
        {
            string text = EvaluateStringArgument(call, 0, scope, callDepth, depth);
            string delimiter = EvaluateStringArgument(call, 1, scope, callDepth, depth);
            if (delimiter.Length == 0)
            {
                throw new LanguageException(
                    call.Arguments[1].Span,
                    "Argument 2 of '__string_split' must not be empty.");
            }

            return SplitString(text, delimiter);
        }

        if (call.Name == "__string_parseNumber")
        {
            string text = EvaluateStringArgument(call, 0, scope, callDepth, depth);
            return TryParseNumber(text);
        }

        if (call.Name == "__fs_readText")
        {
            string path = EvaluateStringArgument(call, 0, scope, callDepth, depth);
            return ReadTextFile(path, call.Span);
        }

        if (call.Name == "__fs_writeText")
        {
            string path = EvaluateStringArgument(call, 0, scope, callDepth, depth);
            string text = EvaluateStringArgument(call, 1, scope, callDepth, depth);
            return WriteTextFile(path, text, call.Span);
        }

        if (call.Name is "len" or "$count")
        {
            object? value = Evaluate(call.Arguments[0], scope, callDepth, depth);
            return value switch
            {
                ArrayValue array => (decimal)array.Count,
                ListValue list => (decimal)list.Count,
                _ when call.Name == "$count" => throw new LanguageException(call.Span, "Element iteration requires an array or list."),
                DictionaryValue dictionary => (decimal)dictionary.Count,
                _ => throw new LanguageException(
                    call.Arguments[0].Span,
                    "Argument 1 of 'len' must be an array, list, or dictionary."),
            };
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

    private string EvaluateStringArgument(
        CallExpression call, int index, Scope scope, int callDepth, int depth)
    {
        Expression argument = call.Arguments[index];
        if (Evaluate(argument, scope, callDepth, depth) is string text)
            return text;

        throw new LanguageException(
            argument.Span,
            $"Argument {index + 1} of '{call.Name}' must be a string.");
    }

    private ListValue EvaluateListArgument(
        CallExpression call, int index, Scope scope, int callDepth, int depth)
    {
        Expression argument = call.Arguments[index];
        if (Evaluate(argument, scope, callDepth, depth) is ListValue list)
            return list;

        throw new LanguageException(
            argument.Span,
            $"Argument {index + 1} of '{call.Name}' must be a list.");
    }

    private DictionaryValue EvaluateDictionaryArgument(
        CallExpression call, int index, Scope scope, int callDepth, int depth)
    {
        Expression argument = call.Arguments[index];
        if (Evaluate(argument, scope, callDepth, depth) is DictionaryValue dictionary)
            return dictionary;

        throw new LanguageException(
            argument.Span,
            $"Argument {index + 1} of '{call.Name}' must be a dictionary.");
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
        if (milliseconds != 0 && executionCancellation.CanBeCanceled)
        {
            executionCancellation.WaitHandle.WaitOne((int)milliseconds);
            executionCancellation.ThrowIfCancellationRequested();
        }
        else if (milliseconds != 0)
            Thread.Sleep((int)milliseconds);
        return null;
    }

    private string? ReadInput(SourceSpan span)
    {
        try
        {
            output.Flush();
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            throw new LanguageException(
                span,
                $"Could not flush output before reading input: {exception.Message}");
        }

        try
        {
            return input.ReadLine();
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            throw new LanguageException(span, $"Could not read input: {exception.Message}");
        }
    }

    private ArrayValue CreateProgramArguments()
    {
        var values = new object?[programArguments.Length];
        for (int index = 0; index < programArguments.Length; index++)
            values[index] = programArguments[index];
        return new ArrayValue(values);
    }

    private static string TrimAsciiWhitespace(string text)
    {
        int start = 0;
        while (start < text.Length && IsAsciiWhitespace(text[start]))
            start++;

        int end = text.Length;
        while (end > start && IsAsciiWhitespace(text[end - 1]))
            end--;

        return start == 0 && end == text.Length ? text : text[start..end];
    }

    private static bool IsAsciiWhitespace(char character) =>
        character is ' ' or '\t' or '\n' or '\r' or '\v' or '\f';

    private static ArrayValue SplitString(string text, string delimiter)
    {
        var parts = new List<object?>();
        int start = 0;
        while (true)
        {
            int delimiterIndex = text.IndexOf(delimiter, start, StringComparison.Ordinal);
            if (delimiterIndex < 0)
            {
                parts.Add(text[start..]);
                return new ArrayValue(parts.ToArray());
            }

            parts.Add(text[start..delimiterIndex]);
            start = delimiterIndex + delimiter.Length;
        }
    }

    private static object? TryParseNumber(string text)
    {
        if (!IsAsciiDecimal(text))
            return null;

        return decimal.TryParse(
            text,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out decimal number)
            ? number
            : null;
    }

    private static ArrayValue ReadTextFile(string path, SourceSpan span)
    {
        try
        {
            byte[] bytes = SafeExecutionPolicy.ReadBytes(path, span);
            int offset = bytes.Length >= 3 &&
                bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf
                ? 3
                : 0;
            string text = StrictUtf8.GetString(bytes, offset, bytes.Length - offset);
            return FileReadResult(0, text);
        }
        catch (FileNotFoundException exception)
        {
            return FileReadResult(1, exception.Message);
        }
        catch (DirectoryNotFoundException exception)
        {
            return FileReadResult(1, exception.Message);
        }
        catch (Exception exception) when (IsRecoverableFileError(exception))
        {
            return FileReadResult(2, exception.Message);
        }
    }

    private static ArrayValue FileReadResult(decimal status, string text) =>
        new([status, text]);

    private static object? WriteTextFile(string path, string text, SourceSpan span)
    {
        path = SafeExecutionPolicy.ResolvePath(path, span, write: true);
        string? temporaryPath = null;
        try
        {
            if (SafeExecutionPolicy.ProjectRoot is not null)
                SafeExecutionPolicy.ReserveWrite(StrictUtf8.GetByteCount(text), span);
            byte[] bytes = StrictUtf8.GetBytes(text);
            if (SafeExecutionPolicy.Linux is { } project)
            {
                project.Write(path, bytes);
                return null;
            }
            string destinationPath = Path.GetFullPath(path);
            string? directory = Path.GetDirectoryName(destinationPath);
            if (string.IsNullOrEmpty(directory))
                return "The destination path must name a file with a parent directory.";

            string candidate = Path.Combine(
                directory,
                $".arcticc-{Guid.NewGuid():N}.tmp");
            using (var stream = new FileStream(
                candidate,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.SequentialScan))
            {
                temporaryPath = candidate;
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(candidate, destinationPath, overwrite: true);
            temporaryPath = null;
            return null;
        }
        catch (Exception exception) when (IsRecoverableFileError(exception))
        {
            return exception.Message;
        }
        finally
        {
            if (temporaryPath is not null)
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception exception) when (IsRecoverableFileError(exception))
                {
                    // Best-effort cleanup is limited to the uniquely named file created above.
                }
            }
        }
    }

    private static bool IsRecoverableFileError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or SecurityException or DecoderFallbackException or
            EncoderFallbackException;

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
            return module.ReadValue(name, span);

        throw new LanguageException(span, "Member access requires a type instance or module namespace.");
    }

    private static object? ReadIndex(
        object? target, object? indexValue, SourceSpan targetSpan, SourceSpan indexSpan)
    {
        return target switch
        {
            ArrayValue array => array[RequireSequenceIndex(
                indexValue, array.Count, indexSpan, "Array")],
            ListValue list => list[RequireSequenceIndex(
                indexValue, list.Count, indexSpan, "List")],
            DictionaryValue dictionary => dictionary.GetValueOrNull(
                RequireDictionaryKey(indexValue, indexSpan)),
            _ => throw new LanguageException(
                targetSpan,
                "Indexing requires an array, list, or dictionary."),
        };
    }

    private static int RequireSequenceIndex(
        object? value, int length, SourceSpan span, string collectionName)
    {
        if (value is not decimal number || number != decimal.Truncate(number))
            throw new LanguageException(span, $"{collectionName} index must be a whole number.");
        if (number < 0 || number >= length)
        {
            throw new LanguageException(
                span,
                $"{collectionName} index {number.ToString(CultureInfo.InvariantCulture)} " +
                $"is out of bounds for length {length}.");
        }

        return decimal.ToInt32(number);
    }

    private static string RequireDictionaryKey(object? value, SourceSpan span)
    {
        if (value is string key)
            return key;
        throw new LanguageException(span, "Dictionary keys must be strings.");
    }

    private static string Format(object? value) => value switch
    {
        null => "",
        bool boolean => boolean ? "true" : "false",
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        ArrayValue => "<array>",
        ListValue => "<list>",
        DictionaryValue => "<dict>",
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
        public object?[] Values => values;

        public object? this[int index]
        {
            get => values[index];
            set => values[index] = value;
        }
    }

    private sealed class ListValue
    {
        private readonly List<object?> _values = [];

        public int Count => _values.Count;
        public IReadOnlyList<object?> Items => _values;

        public object? this[int index]
        {
            get => _values[index];
            set => _values[index] = value;
        }

        public void Add(object? value) => _values.Add(value);

        public object? Pop()
        {
            if (_values.Count == 0)
                return null;

            int index = _values.Count - 1;
            object? value = _values[index];
            _values.RemoveAt(index);
            return value;
        }
    }

    private sealed class DictionaryValue
    {
        private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);

        public int Count => _values.Count;
        public IEnumerable<KeyValuePair<string, object?>> Entries => _values;

        public object? this[string key]
        {
            set => _values[key] = value;
        }

        public bool ContainsKey(string key) => _values.ContainsKey(key);

        public object? GetValueOrNull(string key) =>
            _values.TryGetValue(key, out object? value) ? value : null;

        public bool Remove(string key) => _values.Remove(key);

        public ArrayValue CreateKeysArray()
        {
            var keys = new object?[_values.Count];
            int index = 0;
            foreach (string key in _values.Keys)
                keys[index++] = key;
            return new ArrayValue(keys);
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
        public IEnumerable<KeyValuePair<string, object?>> Fields => _fields;

        public bool HasField(string name) => _fields.ContainsKey(name);

        public bool TryGetField(string name, out object? value) => _fields.TryGetValue(name, out value);

        public void SetField(string name, object? value) => _fields[name] = value;
    }

    private sealed class ModuleValue(Scope scope, bool hasExplicitExports)
    {
        public Scope Members => scope;

        public Callable GetCallable(string name, SourceSpan span)
        {
            Callable callable = scope.FindCallable(name)
                ?? throw new LanguageException(span, $"Module has no function or type '{name}'.");
            if (hasExplicitExports && callable is not (Function { Declaration.IsExported: true }
                or UserType { Declaration.IsExported: true }))
                throw new LanguageException(span, $"Module callable '{name}' is private.");

            return callable;
        }

        public object? ReadValue(string name, SourceSpan span)
        {
            if (!scope.TryGetLocalValue(name, out object? value))
                throw new LanguageException(span, $"Module has no exported value '{name}'.");
            if (hasExplicitExports)
                throw new LanguageException(span, $"Module value '{name}' is private.");

            return value;
        }
    }

    private sealed class ExecutionState
    {
        public Scope? Entry { get; set; }
        public WorkerGroup? Workers { get; set; }
        public DebugTrace? Trace { get; set; }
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

        public Scope CopyDeclarations()
        {
            var copy = new Scope(new ExecutionState());
            foreach (Callable item in _callables.Values)
            {
                if (item is Function function)
                    copy.DefineFunction(function.Declaration);
                else if (item is UserType type)
                    copy.DefineType(type.Declaration);
            }
            return copy;
        }

        public Callable? FindCallable(string name)
        {
            for (Scope? scope = this; scope is not null; scope = scope.Parent)
            {
                if (scope._callables.TryGetValue(name, out Callable? callable))
                    return callable;
            }

            return null;
        }

        public Scope? Parent { get; }
        public IEnumerable<KeyValuePair<string, object?>> Variables => _variables;
    }
}
