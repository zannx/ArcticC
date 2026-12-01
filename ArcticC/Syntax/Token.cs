namespace ArcticC.Syntax
{
    public enum TokenKind
    {
        EndOfFile,
        Identifier,
        Number,
        String,
        Character,
        True,
        False,
        If,
        Else,
        Func,
        Return,
        LeftParenthesis,
        RightParenthesis,
        LeftBrace,
        RightBrace,
        Comma,
        Semicolon,
        Equal,
        EqualEqual,
        Plus,
        Minus,
        Star,
        Slash
    }

    public sealed record Token(TokenKind Kind, string Lexeme, SourceSpan Span);
}
