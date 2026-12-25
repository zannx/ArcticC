using System.Globalization;
using ArcticC.Projects;
using ArcticC.Runtime;
using ArcticC.Syntax;
using ArcticC.Tooling;

namespace ArcticC.Compiler;

internal static class FreestandingModules
{
    internal static IReadOnlyList<Statement> Link(IReadOnlyList<Statement> program, string? sourcePath,
        Func<string, IReadOnlyList<Statement>>? readSourceModule = null, CancellationToken cancellationToken = default,
        Func<string, ProjectManifest>? readManifest = null, Func<string, bool>? manifestExists = null)
    {
        IReadOnlyList<Statement> expanded = Expand(program, sourcePath, readSourceModule: readSourceModule,
            cancellationToken: cancellationToken, readManifest: readManifest, manifestExists: manifestExists);
        cancellationToken.ThrowIfCancellationRequested();
        SemanticCheck.ValidateTypes(expanded, freestanding: true, cancellationToken);
        return expanded.Any(statement => statement is ModuleStatement) ? new Linker().Link(expanded) : expanded;
    }

    internal static void ObserveImports(string sourcePath, Action<string> observeFile)
    {
        string text = File.ReadAllText(sourcePath);
        IReadOnlyList<Statement> program = Parser.Parse(Lexer.Tokenize(text, sourcePath));
        _ = Expand(program, sourcePath, observeFile);
    }

    internal static IReadOnlyList<Statement> Expand(IReadOnlyList<Statement> program, string? sourcePath,
        Action<string>? observeFile = null, Func<string, IReadOnlyList<Statement>>? readSourceModule = null,
        CancellationToken cancellationToken = default, Func<string, ProjectManifest>? readManifest = null,
        Func<string, bool>? manifestExists = null)
    {
        try
        {
            return ModuleLoader.Expand(program, sourcePath, KeepTargetImport, observeFile, readSourceModule, cancellationToken,
                readManifest, manifestExists);
        }
        catch (LanguageException exception)
        {
            throw Error(exception.Span, exception.Message);
        }
    }

    private static bool KeepTargetImport(ImportStatement import)
    {
        if (FreestandingEmitter.IsTargetLibrary(import.Path))
            return true;
        if (import.Path.StartsWith("std:", StringComparison.Ordinal))
            throw new LanguageException(import.Span, $"standard module '{import.Path}' is unavailable.");
        return false;
    }

    private static LanguageException Error(SourceSpan span, string message) => new(span, $"Freestanding target: {message}");

    private sealed class Linker
    {
        private readonly Dictionary<string, Scope> modules = new(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        private readonly HashSet<Scope> initializers = [];
        private readonly List<Statement> linked = [];
        private int nextScopeId;

        internal IReadOnlyList<Statement> Link(IReadOnlyList<Statement> program)
        {
            Include(CreateScope(program, prefix: string.Empty, hasExplicitExports: false));
            return linked;
        }

        private Scope CreateScope(IReadOnlyList<Statement> statements, string prefix, bool hasExplicitExports)
        {
            var scope = new Scope(statements, prefix, hasExplicitExports);
            FreestandingEmitter.CollectGlobalAssignments(statements, name => scope.Globals.Add(name));
            foreach (FunctionStatement function in statements.OfType<FunctionStatement>())
            {
                if (Interpreter.IsPrintAlias(function.Name))
                    throw Error(function.Span, $"the function name '{function.Name}' is reserved.");
                if (!scope.Functions.TryAdd(function.Name, function))
                    throw Error(function.Span, $"function '{function.Name}' is declared more than once.");
            }

            foreach (Statement statement in statements)
            {
                if (statement is ModuleStatement module)
                {
                    CheckAlias(scope, module.Alias, module.Span);
                    if (!modules.TryGetValue(module.Key, out Scope? imported))
                    {
                        string modulePrefix = "@" + nextScopeId.ToString(CultureInfo.InvariantCulture) + ":";
                        nextScopeId++;
                        imported = CreateScope(module.Statements, modulePrefix, module.HasExplicitExports);
                        modules.Add(module.Key, imported);
                    }
                    if (!scope.Modules.TryAdd(module.Alias, imported) && !ReferenceEquals(scope.Modules[module.Alias], imported))
                        throw Error(module.Span, $"module alias '{module.Alias}' is already bound.");
                }
                else if (statement is ImportStatement import)
                {
                    string alias = FreestandingEmitter.TargetLibraryAlias(import);
                    CheckAlias(scope, alias, import.Span);
                    if (scope.Modules.ContainsKey(alias) || !scope.TargetLibraries.Add(alias))
                        throw Error(import.Span, $"library namespace '{alias}' is already in use.");
                }
            }
            return scope;
        }

        private static void CheckAlias(Scope scope, string alias, SourceSpan span)
        {
            if (scope.Functions.ContainsKey(alias) || scope.Globals.Contains(alias) || scope.TargetLibraries.Contains(alias) ||
                FreestandingEmitter.IsReservedRuntimeAlias(alias))
                throw Error(span, $"module alias '{alias}' conflicts with a name in its scope.");
        }

        private void Include(Scope scope)
        {
            if (!initializers.Add(scope))
                return;

            foreach (Statement statement in scope.Statements)
            {
                switch (statement)
                {
                    case ModuleStatement module:
                        Include(scope.Modules[module.Alias]);
                        break;
                    case ImportStatement import:
                        linked.Add(import with { Alias = scope.Qualify(FreestandingEmitter.TargetLibraryAlias(import)) });
                        break;
                    case FunctionStatement function:
                        linked.Add(function with
                        {
                            Name = scope.Qualify(function.Name),
                            Parameters = function.Parameters.Select(name => scope.Variable(name, function.Span)).ToArray(),
                            Body = (BlockStatement)Rewrite(function.Body, scope, 0),
                        });
                        break;
                    default:
                        linked.Add(Rewrite(statement, scope, 0));
                        break;
                }
            }
        }

        private static Statement Rewrite(Statement statement, Scope scope, int depth)
        {
            FreestandingEmitter.CheckDepth(statement.Span, depth++);
            return statement switch
            {
                AssignmentStatement assign => assign with
                {
                    Name = scope.Variable(assign.Name, assign.Span),
                    Value = Rewrite(assign.Value, scope, depth),
                },
                BlockStatement { IsElementLoop: true } =>
                    throw Error(statement.Span, "element iteration requires a hosted array or list."),
                BlockStatement block => block with
                {
                    Statements = block.Statements.Select(child => Rewrite(child, scope, depth)).ToArray(),
                },
                IfStatement conditional => conditional with
                {
                    Condition = Rewrite(conditional.Condition, scope, depth),
                    Then = (BlockStatement)Rewrite(conditional.Then, scope, depth),
                    Else = conditional.Else is { } alternative ? Rewrite(alternative, scope, depth) : null,
                },
                SwitchStatement selection => selection with
                {
                    Value = Rewrite(selection.Value, scope, depth),
                    Arms = selection.Arms.Select(arm => arm with
                    {
                        Label = arm.Label is null ? null : Rewrite(arm.Label, scope, depth),
                        Body = (BlockStatement)Rewrite(arm.Body, scope, depth),
                    }).ToArray(),
                },
                WhileStatement loop => loop with
                {
                    Condition = Rewrite(loop.Condition, scope, depth),
                    Body = (BlockStatement)Rewrite(loop.Body, scope, depth),
                },
                ForStatement loop => loop with
                {
                    Initializer = loop.Initializer is { } initialization ? Rewrite(initialization, scope, depth) : null,
                    Condition = loop.Condition is { } condition ? Rewrite(condition, scope, depth) : null,
                    Increment = loop.Increment is { } increment ? Rewrite(increment, scope, depth) : null,
                    Body = (BlockStatement)Rewrite(loop.Body, scope, depth),
                },
                ReturnStatement { Value: { } value } result => result with { Value = Rewrite(value, scope, depth) },
                ExpressionStatement expression => expression with { Expression = Rewrite(expression.Expression, scope, depth) },
                _ => statement,
            };
        }

        private static Expression Rewrite(Expression expression, Scope scope, int depth)
        {
            FreestandingEmitter.CheckDepth(expression.Span, depth++);
            return expression switch
            {
                NameExpression name => name with { Name = scope.Variable(name.Name, name.Span) },
                UnaryExpression unary => unary with { Operand = Rewrite(unary.Operand, scope, depth) },
                BinaryExpression binary => binary with
                {
                    Left = Rewrite(binary.Left, scope, depth),
                    Right = Rewrite(binary.Right, scope, depth),
                },
                CallExpression call => call with
                {
                    Name = ResolveCall(call, scope),
                    ArgumentNames = scope.QualifyArguments(call.ArgumentNames),
                    Arguments = call.Arguments.Select(argument => Rewrite(argument, scope, depth)).ToArray(),
                },
                MemberCallExpression { Target: NameExpression target } call when scope.TargetLibraries.Contains(target.Name) => call with
                {
                    Target = target with { Name = scope.Qualify(target.Name) },
                    Arguments = call.Arguments.Select(argument => Rewrite(argument, scope, depth)).ToArray(),
                },
                MemberCallExpression { Target: NameExpression target } call when scope.Modules.TryGetValue(target.Name, out Scope? module) =>
                    new CallExpression(ResolveMemberCall(call, target.Name, module),
                        call.Arguments.Select(argument => Rewrite(argument, scope, depth)).ToArray(), call.Span)
                    {
                        ArgumentNames = module.QualifyArguments(call.ArgumentNames),
                    },
                MemberExpression { Target: NameExpression target } member when scope.Modules.TryGetValue(target.Name, out Scope? module) =>
                    new NameExpression(ResolveMemberValue(member, target.Name, module), member.Span),
                _ => expression,
            };
        }

        private static string ResolveCall(CallExpression call, Scope scope)
        {
            if (scope.Functions.TryGetValue(call.Name, out FunctionStatement? function))
            {
                FreestandingEmitter.BindArguments(function, call.Arguments.Count, call.ArgumentNames, call.Span);
                return scope.Qualify(call.Name);
            }
            if (FreestandingEmitter.IsRuntimeFunction(call.Name))
                return call.Name;
            if (scope.IsNamespace(call.Name))
                throw Error(call.Span, $"'{call.Name}' is a module namespace. Call one of its members.");
            throw Error(call.Span, $"function '{call.Name}' is not available in this scope.");
        }

        private static string ResolveMemberCall(MemberCallExpression call, string alias, Scope module)
        {
            if (!module.Functions.TryGetValue(call.Name, out FunctionStatement? function))
                throw Error(call.Span, $"module '{alias}' has no function named '{call.Name}'.");
            if (module.HasExplicitExports && !function.IsExported)
                throw Error(call.Span, $"module function '{alias}.{call.Name}' is private.");
            FreestandingEmitter.BindArguments(function with { Name = $"{alias}.{call.Name}" },
                call.Arguments.Count, call.ArgumentNames, call.Span);
            return module.Qualify(call.Name);
        }

        private static string ResolveMemberValue(MemberExpression member, string alias, Scope module)
        {
            if (!module.Globals.Contains(member.Name))
                throw Error(member.Span, $"module '{alias}' has no value named '{member.Name}'.");
            if (module.HasExplicitExports)
                throw Error(member.Span, $"module value '{alias}.{member.Name}' is private.");
            return module.Qualify(member.Name);
        }
    }

    private sealed class Scope(IReadOnlyList<Statement> statements, string prefix, bool hasExplicitExports)
    {
        internal IReadOnlyList<Statement> Statements { get; } = statements;
        internal bool HasExplicitExports { get; } = hasExplicitExports;
        internal Dictionary<string, FunctionStatement> Functions { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> Globals { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, Scope> Modules { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> TargetLibraries { get; } = new(StringComparer.Ordinal);

        internal bool IsNamespace(string name) => Modules.ContainsKey(name) || TargetLibraries.Contains(name);
        internal string Qualify(string name) => prefix + name;
        internal IReadOnlyList<string?> QualifyArguments(IReadOnlyList<string?> names) =>
            names.Count == 0 ? names : names.Select(name => name is null ? null : Qualify(name)).ToArray();

        internal string Variable(string name, SourceSpan span)
        {
            if (IsNamespace(name))
                throw Error(span, $"'{name}' is a module namespace. Access one of its members.");
            return Qualify(name);
        }
    }
}
