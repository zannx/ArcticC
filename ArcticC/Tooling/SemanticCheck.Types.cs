using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal sealed partial class SemanticCheck
{
    // An unknown value may cross a typed boundary. User types are identified by their
    // declaration, so two modules can both export Point without making them interchangeable.
    private readonly record struct StaticType(string? Name, TypeStatement? Declaration = null, bool Annotated = false);
    private readonly Dictionary<TypeAnnotation, StaticType> resolvedTypes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, StaticType> values = new(ReferenceEqualityComparer.Instance);

    internal static void ValidateTypes(IReadOnlyList<Statement> program, bool freestanding, CancellationToken cancellationToken)
    {
        if (!SourceNavigation.HasAnnotations(program, cancellationToken))
            return;

        var analysis = new SemanticCheck(freestanding, cancellationToken);
        analysis.Collect(program, new Scope());

        // Resolve declarations in the defining scope, including forward references.
        foreach (var (statement, scope) in analysis.checks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (TypeAnnotation annotation in SourceNavigation.Annotations(statement))
            {
                if (annotation.Builtin == "void" &&
                    !(statement is FunctionStatement function && ReferenceEquals(function.ReturnType, annotation)))
                    throw new LanguageException(annotation.Span, "'void' is only valid as a function return type.");
                analysis.resolvedTypes[annotation] = analysis.ResolveType(scope, annotation);
            }
        }

        foreach (var (statement, scope) in analysis.checks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            analysis.pendingShadows.Remove(statement);
            analysis.CheckStatementTypes(statement, scope);
        }
    }

    private StaticType ResolveType(Scope scope, TypeAnnotation annotation)
    {
        if (annotation.Builtin is { } builtin)
            return builtin == "any" ? default : new(builtin, Annotated: true);

        ModuleStatement? module = null;
        if (annotation.Module is { } alias)
        {
            module = scope.VariableOwner(alias)?.Variables[alias] as ModuleStatement;
            if (module is null)
                throw new LanguageException(annotation.Span, $"Unknown module '{alias}' in type '{annotation.DisplayName}'.");
            scope = modules[module.Key];
        }
        if (!scope.TryCallable(annotation.Name, out Statement? symbol) || symbol is not TypeStatement type)
            throw new LanguageException(annotation.Span, $"Unknown type '{annotation.DisplayName}'.");
        if (module is { HasExplicitExports: true } && !type.IsExported)
            throw new LanguageException(annotation.Span, $"Type '{annotation.DisplayName}' is private.");
        return new(type.Name, type, Annotated: true);
    }

    private StaticType Declared(TypeAnnotation? annotation) =>
        annotation is null ? default : resolvedTypes[annotation];

    private StaticType Variable(Scope scope, string name)
    {
        if (scope.VariableOwner(name) is not { } owner)
            return default;
        return owner.DeclaredTypes.TryGetValue(name, out TypeAnnotation? type)
            ? Declared(type) : owner.InferredTypes.GetValueOrDefault(name);
    }

    private void CheckStatementTypes(Statement statement, Scope scope)
    {
        if (statement is FunctionStatement function)
        {
            if (function.ParameterTypes.Count != 0 && function.Defaults.Count != 0)
                for (int i = 0; i < function.Parameters.Count; i++)
                    if (function.Defaults[i] is { } literal)
                        Require(Declared(function.ParameterTypes[i]), Literal(literal), literal.Span,
                            $"Default for '{function.Parameters[i]}' in '{function.Name}'");

            if (Declared(function.ReturnType).Name is string result && result != "void" &&
                (Exits(function.Body) & Exit.Next) != 0)
                throw new LanguageException(function.NameSpan, $"Function '{function.Name}' may finish without returning '{result}'.");
            return;
        }

        StaticType expected = statement switch
        {
            AssignmentStatement assign => Variable(scope, assign.Name),
            ReturnStatement => Declared(scope.Function?.ReturnType),
            _ => default
        };
        // Reverse the iterative walk so each operand is known before its parent.
        // A chain of thousands of operators must not recurse on the CLR stack.
        values.Clear();
        foreach (Expression expression in SourceNavigation.WalkExpressions(statement, cancellationToken).Reverse())
        {
            cancellationToken.ThrowIfCancellationRequested();
            values[expression] = Infer(expression, scope, expected.Annotated);
        }

        switch (statement)
        {
            case AssignmentStatement assignment:
                StaticType actual = values[assignment.Value];
                if (expected.Annotated)
                {
                    string name = assignment.Name.Split('$')[0];
                    Require(expected, actual, assignment.Value.Span, $"Variable '{name}'");
                }
                else if (scope.VariableOwner(assignment.Name) is { } owner &&
                    !owner.DeclaredTypes.ContainsKey(assignment.Name) &&
                    ReferenceEquals(owner.Variables[assignment.Name], assignment))
                    owner.InferredTypes[assignment.Name] = actual;
                break;
            case ReturnStatement result when expected.Annotated:
                if (result.Value is null)
                {
                    if (expected.Name != "void")
                        throw new LanguageException(result.Span, $"Function '{scope.Function!.Name}' must return '{expected.Name}'.");
                }
                else if (expected.Name == "void")
                    throw new LanguageException(result.Value.Span, $"Function '{scope.Function!.Name}' returns 'void' and cannot return a value.");
                else
                    Require(expected, values[result.Value], result.Value.Span, $"Return from '{scope.Function!.Name}'");
                break;
            case MemberAssignmentStatement write:
                StaticType field = Field(values[write.Target], write.Name, write.Span);
                Require(field, values[write.Value], write.Value.Span, $"Field '{write.Name}'");
                break;
            case IndexAssignmentStatement write:
                CheckIndex(write.Target, write.Index);
                break;
            case IfStatement conditional:
                CheckCondition(conditional.Condition);
                break;
            case WhileStatement loop:
                CheckCondition(loop.Condition);
                break;
            case ForStatement { Condition: { } condition }:
                CheckCondition(condition);
                break;
        }
    }

    private void CheckCondition(Expression condition)
    {
        if (values[condition].Annotated)
            Require(new("bool"), values[condition], condition.Span, "Condition");
    }

    private static void Require(StaticType expected, StaticType actual, SourceSpan span, string context)
    {
        if (expected.Name is null || actual.Name is null)
            return;
        if (expected.Name != actual.Name)
            throw new LanguageException(span, $"{context} expects '{expected.Name}', got '{actual.Name}'.");
        if (!ReferenceEquals(expected.Declaration, actual.Declaration))
            throw new LanguageException(span, $"{context} expects a different declaration of '{expected.Name}'.");
    }

    private static StaticType Literal(LiteralExpression literal) => literal.Value switch
    {
        decimal => new("number"),
        string => new("string"),
        bool => new("bool"),
        char => new("char"),
        null => new("null"),
        _ => default
    };

    private StaticType Infer(Expression expression, Scope scope, bool typedContext)
    {
        switch (expression)
        {
            case LiteralExpression literal:
                return Literal(literal);
            case ArrayExpression:
                return new("array");
            case NameExpression name:
                return Variable(scope, name.Name);
            case UnaryExpression unary:
                StaticType operand = values[unary.Operand];
                bool logical = unary.Operator is "!" or "not";
                if (typedContext || operand.Annotated)
                    CheckOperand(unary.Operator, logical, operand, unary.Operand.Span);
                return new(logical ? "bool" : "number", Annotated: operand.Annotated);
            case BinaryExpression binary:
                return Binary(binary, typedContext);
            case IndexExpression index:
                CheckIndex(index.Target, index.Index);
                return default;
            case MemberExpression read:
                return Field(values[read.Target], read.Name, read.Span);
            case CallExpression call:
                if (scope.TryCallable(call.Name, out Statement? declaration))
                    return CallResult(declaration, call.Arguments, call.ArgumentNames, call.Span);
                return freestanding ? default : BuiltinResult(call.Name);
            case MemberCallExpression member when ModuleFor(scope, member.Target) is { } module:
                modules[module.Key].TryCallable(member.Name, out Statement? target);
                if (module.HasExplicitExports && target is FunctionStatement { IsExported: false } or TypeStatement { IsExported: false })
                    return default;
                return CallResult(target, member.Arguments, member.ArgumentNames, member.Span);
            default:
                return default;
        }
    }

    private static StaticType BuiltinResult(string name) => name switch
    {
        "len" or "$count" or "push" or "abs" or "floor" or "sin" or "cos" or "sqrt" or "pow" => new("number"),
        "list" => new("list"),
        "dict" => new("dict"),
        "keys" or "args" => new("array"),
        "has" or "remove" => new("bool"),
        "print" or "assert" or "sleep" => new("null"),
        _ when Interpreter.IsPrintAlias(name) => new("null"),
        _ => default
    };

    private StaticType Binary(BinaryExpression binary, bool typedContext)
    {
        StaticType left = values[binary.Left];
        StaticType right = values[binary.Right];
        bool annotated = left.Annotated || right.Annotated;
        if (binary.Operator is "==" or "!=")
            return new("bool", Annotated: annotated);
        if (binary.Operator == "+")
        {
            if (left.Name == "string" || right.Name == "string")
                return new("string", Annotated: annotated);
            if (left.Name is null || right.Name is null)
                return default; // The unknown operand could turn + into concatenation.
        }
        bool logical = binary.Operator is "and" or "or" or "&&" or "||" or "xor";
        if (typedContext || annotated)
        {
            CheckOperand(binary.Operator, logical, left, binary.Left.Span);
            CheckOperand(binary.Operator, logical, right, binary.Right.Span);
        }
        return new(logical || binary.Operator is "<" or "<=" or ">" or ">=" ? "bool" : "number", Annotated: annotated);
    }

    // Forced self builds have always diagnosed incompatible literal operands
    // before emitting an image. Do not infer a single type for dynamic calls.
    internal static void CheckLiteralOperators(IReadOnlyList<Statement> program, CancellationToken token)
    {
        foreach (Statement statement in SourceNavigation.WalkAll(program, token))
        foreach (Expression expression in SourceNavigation.WalkExpressions(statement, token))
        {
            if (expression is not BinaryExpression { Left: LiteralExpression left, Right: LiteralExpression right } binary
                || binary.Operator is "==" or "!=" or "and" or "or" or "&&" or "||"
                || (binary.Operator == "+" && (left.Value is string || right.Value is string)))
                continue;
            bool logical = binary.Operator == "xor";
            CheckOperand(binary.Operator, logical, Literal(left), statement.Span);
            CheckOperand(binary.Operator, logical, Literal(right), statement.Span);
        }
    }

    private static void CheckOperand(string operation, bool logical, StaticType operand, SourceSpan span)
    {
        // Numeric operators accept decimal text. Its contents are checked by the runtime.
        if (!logical && operand.Name == "string")
            return;
        Require(new(logical ? "bool" : "number"), operand, span, $"Operator '{operation}'");
    }

    private void CheckIndex(Expression target, Expression index)
    {
        StaticType collection = values[target];
        if (!collection.Annotated)
            return;
        string key = collection.Name switch
        {
            "array" or "list" => "number",
            "dict" => "string",
            _ => throw new LanguageException(target.Span, $"Cannot index a value of type '{collection.Name}'.")
        };
        Require(new(key), values[index], index.Span, $"Index of '{collection.Name}'");
    }

    private StaticType Field(StaticType target, string name, SourceSpan span)
    {
        if (target.Declaration is { } type)
        {
            for (int i = 0; i < type.Fields.Count; i++)
                if (type.Fields[i] == name)
                    return type.FieldTypes.Count == 0 ? default : Declared(type.FieldTypes[i]);
        }
        if (target.Annotated)
            throw new LanguageException(span, $"Type '{target.Name}' has no field '{name}'.");
        return default;
    }

    private StaticType CallResult(Statement? declaration, IReadOnlyList<Expression> arguments,
        IReadOnlyList<string?> names, SourceSpan span)
    {
        if (declaration is null || pendingShadows.Contains(declaration))
            return default;
        switch (declaration)
        {
            case FunctionStatement function:
                if (function.ParameterTypes.Count != 0 || function.ReturnType is not null)
                    CheckArguments(function.Name, function.Parameters, function.ParameterTypes,
                        ArgumentBinding.Bind(function, arguments.Count, names, span));
                return Declared(function.ReturnType);
            case TypeStatement type:
                if (type.FieldTypes.Count != 0)
                    CheckArguments(type.Name, type.Fields, type.FieldTypes,
                        ArgumentBinding.Bind(type, arguments.Count, names, span));
                return new(type.Name, type, Annotated: type.FieldTypes.Count != 0);
            default:
                return default;
        }

        void CheckArguments(string name, IReadOnlyList<string> parameters, IReadOnlyList<TypeAnnotation?> types, int[] order)
        {
            for (int i = 0; i < types.Count; i++)
            {
                if (order[i] < 0 || types[i] is null)
                    continue;
                Expression argument = arguments[order[i]];
                Require(Declared(types[i]), values[argument], argument.Span, $"Argument '{parameters[i]}' of '{name}'");
            }
        }
    }

    // Only track exits that could bypass a return. A return itself has no successor.
    [Flags]
    private enum Exit { Next = 1, Break = 2, Continue = 4, Fallthrough = 8 }

    private static Exit Exits(Statement statement)
    {
        switch (statement)
        {
            case ReturnStatement:
                return 0;
            case BreakStatement:
                return Exit.Break;
            case ContinueStatement:
                return Exit.Continue;
            case FallthroughStatement:
                return Exit.Fallthrough;
            case BlockStatement block:
                Exit exits = Exit.Next;
                foreach (Statement child in block.Statements)
                {
                    if ((exits & Exit.Next) == 0)
                        break;
                    exits = (exits & ~Exit.Next) | Exits(child);
                }
                return exits;
            case IfStatement conditional:
                return Exits(conditional.Then) | (conditional.Else is null ? Exit.Next : Exits(conditional.Else));
            case SwitchStatement selection:
                Exit paths = selection.Arms.Any(arm => arm.Label is null) ? 0 : Exit.Next;
                Exit next = Exit.Next;
                foreach (SwitchArm arm in selection.Arms.Reverse())
                {
                    Exit current = Exits(arm.Body);
                    if ((current & Exit.Fallthrough) != 0)
                        current = (current & ~Exit.Fallthrough) | next;
                    next = current;
                    paths |= current;
                }
                return (paths & Exit.Break) == 0 ? paths : (paths & ~Exit.Break) | Exit.Next;
            case WhileStatement loop:
                return LoopExits(loop.Condition, loop.Body);
            case ForStatement loop:
                return LoopExits(loop.Condition, loop.Body);
            default:
                return Exit.Next;
        }
    }

    private static Exit LoopExits(Expression? condition, BlockStatement body)
    {
        Exit exits = Exits(body);
        bool forever = condition is null or LiteralExpression { Value: true };
        return (exits & Exit.Fallthrough) | (forever && (exits & Exit.Break) == 0 ? 0 : Exit.Next);
    }
}
