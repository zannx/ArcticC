using System;
using System.Collections.Generic;

namespace ArcticC.Syntax
{
    public readonly record struct SourceSpan(int Line, int Column);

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

    public sealed record AssignmentStatement(
        string Name,
        Expression Value,
        SourceSpan Span) : Statement(Span);

    public sealed record BlockStatement(
        IReadOnlyList<Statement> Statements,
        SourceSpan Span) : Statement(Span);

    public sealed record IfStatement(
        Expression Condition,
        BlockStatement Then,
        BlockStatement? Else,
        SourceSpan Span) : Statement(Span);

    public sealed record FunctionStatement(
        string Name,
        IReadOnlyList<string> Parameters,
        BlockStatement Body,
        SourceSpan Span) : Statement(Span);

    public sealed record ReturnStatement(
        Expression? Value,
        SourceSpan Span) : Statement(Span);

    public sealed record ExpressionStatement(
        Expression Expression,
        SourceSpan Span) : Statement(Span);

    public sealed record LiteralExpression(
        object? Value,
        SourceSpan Span) : Expression(Span);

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
        SourceSpan Span) : Expression(Span);

    public sealed record CallExpression(
        string Name,
        IReadOnlyList<Expression> Arguments,
        SourceSpan Span) : Expression(Span);
}
