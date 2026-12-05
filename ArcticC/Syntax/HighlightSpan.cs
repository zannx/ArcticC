namespace ArcticC.Syntax;

public enum HighlightKind
{
    Keyword,
    Directive,
    String,
    Number,
    Comment,
    Operator,
    Punctuation,
    Invalid
}

public readonly record struct HighlightSpan(int Start, int Length, HighlightKind Kind);
