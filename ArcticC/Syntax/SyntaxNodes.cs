using System;
using System.Collections.Generic;

namespace ArcticC.Syntax
{
    public readonly record struct SourceSpan(int Line, int Column)
    {
        public string? FilePath { get; init; }
    }

    public sealed class LanguageException : Exception
    {
        public SourceSpan Span { get; }

        public LanguageException(SourceSpan span, string message)
            : base(message)
        {
            Span = span;
        }
    }

    public abstract record Statement(SourceSpan Span);

    public abstract record Expression(SourceSpan Span);

    public sealed record TypeAnnotation(string Name, SourceSpan Span)
    {
        public string? Module { get; init; }
        public string DisplayName => Module is null ? Name : $"{Module}.{Name}";
        internal string? Builtin { get; init; }
    }

    public sealed record AssignmentStatement(
        string Name,
        Expression Value,
        SourceSpan Span) : Statement(Span)
    {
        public TypeAnnotation? DeclaredType { get; init; }
    }

    public sealed record ImportStatement(
        string Path,
        SourceSpan Span) : Statement(Span)
    {
        public string? Alias { get; init; }
        internal SourceSpan PathSpan { get; init; }
        internal IReadOnlyList<SourceSpan>? NamespaceSpans { get; init; }
        internal SourceSpan? AliasSpan { get; init; }
    }

    public sealed record ModuleStatement(
        string Key,
        string Alias,
        IReadOnlyList<Statement> Statements,
        SourceSpan Span) : Statement(Span)
    {
        public bool HasExplicitExports { get; init; }
    }

    public sealed record BlockStatement(
        IReadOnlyList<Statement> Statements,
        SourceSpan Span) : Statement(Span)
    {
        internal bool IsElementLoop { get; init; }
    }

    public sealed record IfStatement(
        Expression Condition,
        BlockStatement Then,
        Statement? Else,
        SourceSpan Span) : Statement(Span);

    public sealed record WhileStatement(
        Expression Condition,
        BlockStatement Body,
        SourceSpan Span) : Statement(Span);

    public sealed record ForStatement(
        Statement? Initializer,
        Expression? Condition,
        Statement? Increment,
        BlockStatement Body,
        SourceSpan Span) : Statement(Span);

    public sealed record BreakStatement(
        SourceSpan Span) : Statement(Span);

    public sealed record ContinueStatement(
        SourceSpan Span) : Statement(Span);

    public sealed record FallthroughStatement(
        SourceSpan Span) : Statement(Span);

    public sealed record SwitchStatement(
        Expression Value,
        IReadOnlyList<SwitchArm> Arms,
        SourceSpan Span) : Statement(Span);

    public sealed record SwitchArm(
        Expression? Label,
        BlockStatement Body,
        SourceSpan Span);

    public sealed record FunctionStatement(
        string Name,
        IReadOnlyList<string> Parameters,
        BlockStatement Body,
        SourceSpan Span) : Statement(Span)
    {
        public bool IsExported { get; init; }
        // Empty for required-only functions. A literal containing null is a real default.
        public IReadOnlyList<LiteralExpression?> Defaults { get; init; } = [];
        // Empty when no parameters are annotated, otherwise indexed like Parameters.
        public IReadOnlyList<TypeAnnotation?> ParameterTypes { get; init; } = [];
        public TypeAnnotation? ReturnType { get; init; }
        internal SourceSpan NameSpan { get; init; }
    }

    public sealed record TypeStatement(
        string Name,
        IReadOnlyList<string> Fields,
        SourceSpan Span) : Statement(Span)
    {
        public bool IsExported { get; init; }
        public IReadOnlyList<TypeAnnotation?> FieldTypes { get; init; } = [];
        internal SourceSpan NameSpan { get; init; }
    }

    public sealed record IndexAssignmentStatement(
        Expression Target,
        Expression Index,
        Expression Value,
        SourceSpan Span) : Statement(Span);

    public sealed record MemberAssignmentStatement(
        Expression Target,
        string Name,
        Expression Value,
        SourceSpan Span) : Statement(Span);

    public sealed record ReturnStatement(
        Expression? Value,
        SourceSpan Span) : Statement(Span);

    public sealed record ExpressionStatement(
        Expression Expression,
        SourceSpan Span) : Statement(Span);

    public sealed record LiteralExpression(
        object? Value,
        SourceSpan Span) : Expression(Span)
    {
        internal string? EnumName { get; init; }
    }

    public sealed record NameExpression(
        string Name,
        SourceSpan Span) : Expression(Span);

    public sealed record UnaryExpression(
        string Operator,
        Expression Operand,
        SourceSpan Span) : Expression(Span);

    public sealed record BinaryExpression(
        Expression Left,
        string Operator,
        Expression Right,
        SourceSpan Span) : Expression(Span)
    {
        internal bool IsInterpolation { get; init; }
    }

    public sealed record CallExpression(
        string Name,
        IReadOnlyList<Expression> Arguments,
        SourceSpan Span) : Expression(Span)
    {
        public IReadOnlyList<string?> ArgumentNames { get; init; } = [];
    }

    public sealed record ArrayExpression(
        IReadOnlyList<Expression> Elements,
        SourceSpan Span) : Expression(Span);

    public sealed record IndexExpression(
        Expression Target,
        Expression Index,
        SourceSpan Span) : Expression(Span);

    public sealed record MemberExpression(
        Expression Target,
        string Name,
        SourceSpan Span) : Expression(Span);

    public sealed record MemberCallExpression(
        Expression Target,
        string Name,
        IReadOnlyList<Expression> Arguments,
        SourceSpan Span) : Expression(Span)
    {
        public IReadOnlyList<string?> ArgumentNames { get; init; } = [];
    }
}
