using ArcticC.Compiler;
using ArcticC.Runtime;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

// This checks names and statically identifiable calls, not definite assignment or runtime values.
internal sealed partial class SemanticCheck(bool freestanding, CancellationToken cancellationToken)
{
    private readonly Dictionary<string, Scope> modules = new(StringComparer.Ordinal);
    private readonly List<(Statement Statement, Scope Scope)> checks = [];
    private readonly HashSet<Statement> pendingShadows = new(ReferenceEqualityComparer.Instance);

    internal static void Validate(IReadOnlyList<Statement> program, bool freestanding, CancellationToken cancellationToken)
    {
        var analysis = new SemanticCheck(freestanding, cancellationToken);
        analysis.Collect(program, new Scope());
        foreach (var (statement, scope) in analysis.checks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (statement is FunctionStatement or TypeStatement)
            {
                analysis.pendingShadows.Remove(statement);
                continue;
            }
            if (statement is MemberAssignmentStatement write)
                analysis.CheckField(scope, write.Target, write.Name, write.Span);
            if (freestanding && statement is BlockStatement { IsElementLoop: true })
                throw new LanguageException(statement.Span, "Freestanding target: element iteration requires a hosted array or list.");
            foreach (Expression expression in SourceNavigation.WalkExpressions(statement, cancellationToken))
                analysis.CheckExpression(scope, expression);
        }
    }

    private void Collect(IReadOnlyList<Statement> statements, Scope scope)
    {
        // Blocks share their enclosing scope. Collect every possible binding before visiting
        // closures, including globals assigned below a function declaration.
        var direct = new HashSet<Statement>(statements, ReferenceEqualityComparer.Instance);
        Statement[] body = SourceNavigation.WalkScope(statements, cancellationToken).ToArray();
        foreach (Statement statement in body)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (statement)
            {
                case AssignmentStatement assignment:
                    // A nested write may change a captured value. Only a single,
                    // unambiguous binding can tell us the type of a later field access.
                    Scope owner = scope.VariableOwner(assignment.Name) ?? scope;
                    owner.Bind(assignment.Name, assignment);
                    if (assignment.DeclaredType is { } annotation)
                        owner.DeclaredTypes[assignment.Name] = annotation;
                    break;
                case FunctionStatement function:
                    Declare(function.Name, function);
                    break;
                case TypeStatement type:
                    Declare(type.Name, type);
                    break;
                case ModuleStatement module:
                    scope.Bind(module.Alias, module);
                    break;
                case ImportStatement intrinsic:
                    scope.Bind(FreestandingEmitter.TargetLibraryAlias(intrinsic), intrinsic);
                    break;
            }
        }

        foreach (Statement statement in body)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (statement)
            {
                case FunctionStatement function:
                    checks.Add((function, scope));
                    var local = new Scope(scope, function);
                    for (int i = 0; i < function.Parameters.Count; i++)
                    {
                        local.Bind(function.Parameters[i], null);
                        if (function.ParameterTypes.Count != 0 && function.ParameterTypes[i] is { } annotation)
                            local.DeclaredTypes[function.Parameters[i]] = annotation;
                    }
                    Collect(function.Body.Statements, local);
                    break;
                case ModuleStatement module:
                    // Aliased imports are isolated and can share the same module graph.
                    var imported = new Scope();
                    if (modules.TryAdd(module.Key, imported))
                        Collect(module.Statements, imported);
                    break;
                default:
                    checks.Add((statement, scope));
                    break;
            }
        }

        void Declare(string name, Statement declaration)
        {
            // Until a hosted declaration executes, an outer function or builtin
            // can still handle a call with a different signature.
            if (!freestanding && (Interpreter.IsBuiltin(name) || scope.TryCallable(name, out _)))
                pendingShadows.Add(declaration);
            scope.Declare(name, direct.Contains(declaration) ? declaration : null);
        }
    }

    private void CheckExpression(Scope scope, Expression expression)
    {
        switch (expression)
        {
            case BinaryExpression { IsInterpolation: true } when freestanding:
                throw new LanguageException(expression.Span, "Freestanding target: string interpolation requires a hosted runtime.");
            case NameExpression name when scope.VariableOwner(name.Name) is null:
                throw new LanguageException(name.Span, $"Unknown variable '{name.Name}'.");
            case CallExpression call:
                if (scope.TryCallable(call.Name, out Statement? declaration))
                    CheckCall(declaration, call.Arguments.Count, call.ArgumentNames, call.Span);
                else if (!freestanding && Interpreter.IsBuiltin(call.Name))
                    Interpreter.CheckBuiltinArity(call);
                // Standalone system sources such as freestanding-console.arcticc
                // have no manifest to identify their target.
                else if (FreestandingEmitter.IsRuntimeFunction(call.Name))
                    FreestandingEmitter.CheckRuntimeCall(call);
                else
                    throw new LanguageException(call.Span, $"Unknown function '{call.Name}'.");
                break;
            case MemberCallExpression { Target: NameExpression target } call
                when scope.VariableOwner(target.Name)?.Variables[target.Name] is ImportStatement intrinsic:
                FreestandingEmitter.CheckTargetCall(intrinsic.Path, call);
                break;
            case MemberCallExpression call when ModuleFor(scope, call.Target) is { } module:
                if (!modules[module.Key].TryCallable(call.Name, out Statement? member))
                    throw new LanguageException(call.Span, $"Module '{module.Alias}' has no function or type '{call.Name}'.");
                if (module.HasExplicitExports && member is FunctionStatement { IsExported: false } or TypeStatement { IsExported: false })
                    throw new LanguageException(call.Span, $"Module callable '{call.Name}' is private.");
                CheckCall(member, call.Arguments.Count, call.ArgumentNames, call.Span);
                break;
            case MemberExpression read:
                CheckField(scope, read.Target, read.Name, read.Span);
                break;
        }
    }

    private void CheckCall(Statement? declaration, int count, IReadOnlyList<string?> names, SourceSpan span)
    {
        if (declaration is null || pendingShadows.Contains(declaration))
            return;
        switch (declaration)
        {
            case FunctionStatement function:
                ArgumentBinding.Bind(function, count, names, span);
                break;
            case TypeStatement type:
                ArgumentBinding.Bind(type, count, names, span);
                break;
        }
    }

    private static ModuleStatement? ModuleFor(Scope scope, Expression target) =>
        target is NameExpression name
            ? scope.VariableOwner(name.Name)?.Variables[name.Name] as ModuleStatement : null;

    private void CheckField(Scope scope, Expression target, string field, SourceSpan span)
    {
        if (target is NameExpression name && scope.VariableOwner(name.Name) is { } owner &&
            owner.Variables[name.Name] is AssignmentStatement assignment)
        {
            scope = owner;
            target = assignment.Value;
        }

        Statement? constructor = null;
        if (target is CallExpression call)
            scope.TryCallable(call.Name, out constructor);
        else if (target is MemberCallExpression member && ModuleFor(scope, member.Target) is { } module)
            modules[module.Key].TryCallable(member.Name, out constructor);
        if (constructor is TypeStatement type && !pendingShadows.Contains(type) &&
            !type.Fields.Contains(field, StringComparer.Ordinal))
            throw new LanguageException(span, $"Type '{type.Name}' has no field '{field}'.");
    }

    private sealed class Scope(Scope? parent = null, FunctionStatement? function = null)
    {
        private readonly Dictionary<string, Statement?> callables = new(StringComparer.Ordinal);
        internal Dictionary<string, Statement?> Variables { get; } = new(StringComparer.Ordinal);
        internal FunctionStatement? Function { get; } = function;
        internal Dictionary<string, TypeAnnotation> DeclaredTypes { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, StaticType> InferredTypes { get; } = new(StringComparer.Ordinal);

        internal void Bind(string name, Statement? declaration)
        {
            // Repeating the same aliased import returns the same module instance.
            if (declaration is ModuleStatement next && Variables.GetValueOrDefault(name) is ModuleStatement current &&
                current.Key == next.Key)
                return;
            if (!Variables.TryAdd(name, declaration))
                Variables[name] = null;
        }

        internal void Declare(string name, Statement? declaration)
        {
            if (!callables.TryAdd(name, declaration))
                callables[name] = null;
        }

        internal Scope? VariableOwner(string name) =>
            Variables.ContainsKey(name) ? this : parent?.VariableOwner(name);

        internal bool TryCallable(string name, out Statement? declaration) =>
            callables.TryGetValue(name, out declaration) || (parent?.TryCallable(name, out declaration) ?? false);
    }
}
