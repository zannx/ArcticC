using System;
using System.Collections.Generic;

namespace ArcticC.Syntax
{
    public static class Lexer
    {
        public static IReadOnlyList<Token> Tokenize(string source)
        {
            return Tokenize(source, filePath: null);
        }

        public static IReadOnlyList<Token> Tokenize(string source, string? filePath)
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            return new Scanner(source, filePath).Tokenize();
        }

        internal static char DecodeEscape(char escape, SourceSpan span)
        {
            return escape switch
            {
                'n' => '\n',
                'r' => '\r',
                't' => '\t',
                'e' => '\u001b',
                '0' => '\0',
                '\\' => '\\',
                '"' => '"',
                '\'' => '\'',
                _ => throw new LanguageException(span, $"Unsupported escape sequence '\\{escape}'.")
            };
        }

        private sealed class Scanner
        {
            private static readonly IReadOnlyDictionary<string, TokenKind> Keywords =
                new Dictionary<string, TokenKind>(StringComparer.Ordinal)
                {
                    ["if"] = TokenKind.If,
                    ["else"] = TokenKind.Else,
                    ["while"] = TokenKind.While,
                    ["for"] = TokenKind.For,
                    ["switch"] = TokenKind.Switch,
                    ["case"] = TokenKind.Case,
                    ["default"] = TokenKind.Default,
                    ["break"] = TokenKind.Break,
                    ["continue"] = TokenKind.Continue,
                    ["fallthrough"] = TokenKind.Fallthrough,
                    ["import"] = TokenKind.Import,
                    ["as"] = TokenKind.As,
                    ["type"] = TokenKind.Type,
                    ["func"] = TokenKind.Func,
                    ["return"] = TokenKind.Return,
                    ["true"] = TokenKind.True,
                    ["false"] = TokenKind.False,
                    ["null"] = TokenKind.Null,
                    ["and"] = TokenKind.AndAnd,
                    ["or"] = TokenKind.OrOr,
                    ["not"] = TokenKind.Bang,
                    ["xor"] = TokenKind.Xor
                };

            private readonly string _source;
            private readonly string? _filePath;
            private readonly List<Token> _tokens = new List<Token>();
            private int _index;
            private int _line = 1;
            private int _column = 1;

            public Scanner(string source, string? filePath)
            {
                _source = source;
                _filePath = filePath;
            }

            public IReadOnlyList<Token> Tokenize()
            {
                while (!IsAtEnd)
                {
                    if (char.IsWhiteSpace(Current))
                    {
                        Advance();
                        continue;
                    }

                    if (Current == '°')
                    {
                        SkipLegacyComment();
                        continue;
                    }

                    var span = CurrentSpan;
                    var start = _index;
                    var current = Current;

                    if (IsIdentifierStart(current))
                    {
                        ReadIdentifier(start, span);
                        continue;
                    }

                    if (IsAsciiDigit(current))
                    {
                        ReadNumber(start, span);
                        continue;
                    }

                    switch (current)
                    {
                        case '"':
                            ReadQuotedLiteral(start, span, '"', TokenKind.String);
                            break;
                        case '\'':
                            ReadQuotedLiteral(start, span, '\'', TokenKind.Character);
                            break;
                        case '(':
                            AddSingleCharacterToken(TokenKind.LeftParenthesis, span);
                            break;
                        case ')':
                            AddSingleCharacterToken(TokenKind.RightParenthesis, span);
                            break;
                        case '{':
                            AddSingleCharacterToken(TokenKind.LeftBrace, span);
                            break;
                        case '}':
                            AddSingleCharacterToken(TokenKind.RightBrace, span);
                            break;
                        case '[':
                            AddSingleCharacterToken(TokenKind.LeftBracket, span);
                            break;
                        case ']':
                            AddSingleCharacterToken(TokenKind.RightBracket, span);
                            break;
                        case ',':
                            AddSingleCharacterToken(TokenKind.Comma, span);
                            break;
                        case ':':
                            AddSingleCharacterToken(TokenKind.Colon, span);
                            break;
                        case '.':
                            AddSingleCharacterToken(TokenKind.Dot, span);
                            break;
                        case ';':
                            AddSingleCharacterToken(TokenKind.Semicolon, span);
                            break;
                        case '+':
                            AddSingleCharacterToken(TokenKind.Plus, span);
                            break;
                        case '-':
                            AddSingleCharacterToken(TokenKind.Minus, span);
                            break;
                        case '*':
                            AddSingleCharacterToken(TokenKind.Star, span);
                            break;
                        case '/':
                            AddSingleCharacterToken(TokenKind.Slash, span);
                            break;
                        case '%':
                            AddSingleCharacterToken(TokenKind.Percent, span);
                            break;
                        case '=':
                            Advance();
                            if (!IsAtEnd && Current == '=')
                            {
                                Advance();
                                _tokens.Add(new Token(TokenKind.EqualEqual, "==", span));
                            }
                            else
                            {
                                _tokens.Add(new Token(TokenKind.Equal, "=", span));
                            }
                            break;
                        case '!':
                            AddOptionalSecondCharacterToken(
                                TokenKind.Bang,
                                TokenKind.BangEqual,
                                '=',
                                span);
                            break;
                        case '<':
                            AddOptionalSecondCharacterToken(
                                TokenKind.Less,
                                TokenKind.LessEqual,
                                '=',
                                span);
                            break;
                        case '>':
                            AddOptionalSecondCharacterToken(
                                TokenKind.Greater,
                                TokenKind.GreaterEqual,
                                '=',
                                span);
                            break;
                        case '&':
                            AddRequiredRepeatedCharacterToken(TokenKind.AndAnd, '&', span);
                            break;
                        case '|':
                            AddRequiredRepeatedCharacterToken(TokenKind.OrOr, '|', span);
                            break;
                        default:
                            throw new LanguageException(
                                span,
                                $"Unsupported character '{Printable(current)}'.");
                    }
                }

                _tokens.Add(new Token(TokenKind.EndOfFile, string.Empty, CurrentSpan));
                return _tokens.AsReadOnly();
            }

            private bool IsAtEnd => _index >= _source.Length;

            private char Current => _source[_index];

            private SourceSpan CurrentSpan => new SourceSpan(_line, _column)
            {
                FilePath = _filePath
            };

            private char Peek(int offset)
            {
                var position = _index + offset;
                return position < _source.Length ? _source[position] : '\0';
            }

            private void AddSingleCharacterToken(TokenKind kind, SourceSpan span)
            {
                var lexeme = Current.ToString();
                Advance();
                _tokens.Add(new Token(kind, lexeme, span));
            }

            private void AddOptionalSecondCharacterToken(
                TokenKind singleKind,
                TokenKind doubleKind,
                char secondCharacter,
                SourceSpan span)
            {
                var firstCharacter = Current;
                Advance();
                if (!IsAtEnd && Current == secondCharacter)
                {
                    Advance();
                    _tokens.Add(new Token(
                        doubleKind,
                        string.Concat(firstCharacter, secondCharacter),
                        span));
                    return;
                }

                _tokens.Add(new Token(singleKind, firstCharacter.ToString(), span));
            }

            private void AddRequiredRepeatedCharacterToken(
                TokenKind kind,
                char expectedCharacter,
                SourceSpan span)
            {
                Advance();
                if (IsAtEnd || Current != expectedCharacter)
                {
                    throw new LanguageException(
                        span,
                        $"Unsupported character '{expectedCharacter}'. Use '{expectedCharacter}{expectedCharacter}' instead.");
                }

                Advance();
                _tokens.Add(new Token(
                    kind,
                    string.Concat(expectedCharacter, expectedCharacter),
                    span));
            }

            private void ReadIdentifier(int start, SourceSpan span)
            {
                Advance();
                while (!IsAtEnd && IsIdentifierPart(Current))
                {
                    Advance();
                }

                var lexeme = _source.Substring(start, _index - start);
                var kind = Keywords.TryGetValue(lexeme, out var keywordKind)
                    ? keywordKind
                    : TokenKind.Identifier;

                _tokens.Add(new Token(kind, lexeme, span));
            }

            private void ReadNumber(int start, SourceSpan span)
            {
                while (!IsAtEnd && IsAsciiDigit(Current))
                {
                    Advance();
                }

                if (!IsAtEnd && Current == '.' && IsAsciiDigit(Peek(1)))
                {
                    Advance();
                    while (!IsAtEnd && IsAsciiDigit(Current))
                    {
                        Advance();
                    }
                }

                _tokens.Add(new Token(
                    TokenKind.Number,
                    _source.Substring(start, _index - start),
                    span));
            }

            private void ReadQuotedLiteral(
                int start,
                SourceSpan span,
                char delimiter,
                TokenKind kind)
            {
                var decodedLength = 0;
                Advance();

                while (!IsAtEnd && Current != delimiter)
                {
                    if (Current == '\r' || Current == '\n')
                    {
                        throw new LanguageException(
                            span,
                            kind == TokenKind.String
                                ? "Unterminated string literal before end of line."
                                : "Unterminated character literal before end of line.");
                    }

                    if (Current == '\\')
                    {
                        var escapeSpan = CurrentSpan;
                        Advance();
                        if (IsAtEnd)
                        {
                            throw new LanguageException(
                                span,
                                kind == TokenKind.String
                                    ? "Unterminated string literal."
                                    : "Unterminated character literal.");
                        }

                        DecodeEscape(Current, escapeSpan);
                        decodedLength++;
                        Advance();
                        continue;
                    }

                    decodedLength++;
                    Advance();
                }

                if (IsAtEnd)
                {
                    throw new LanguageException(
                        span,
                        kind == TokenKind.String
                            ? "Unterminated string literal."
                            : "Unterminated character literal.");
                }

                Advance();

                if (kind == TokenKind.Character && decodedLength != 1)
                {
                    throw new LanguageException(
                        span,
                        "A character literal must contain exactly one character.");
                }

                _tokens.Add(new Token(
                    kind,
                    _source.Substring(start, _index - start),
                    span));
            }

            private void SkipLegacyComment()
            {
                var span = CurrentSpan;
                Advance();

                while (!IsAtEnd && Current != '°')
                {
                    Advance();
                }

                if (IsAtEnd)
                {
                    throw new LanguageException(span, "Unterminated comment.");
                }

                Advance();
            }

            private char Advance()
            {
                var current = _source[_index++];

                if (current == '\r')
                {
                    if (!IsAtEnd && Current == '\n')
                    {
                        _index++;
                    }

                    _line++;
                    _column = 1;
                }
                else if (current == '\n')
                {
                    _line++;
                    _column = 1;
                }
                else
                {
                    _column++;
                }

                return current;
            }

            private static bool IsIdentifierStart(char value)
            {
                return value == '_' || char.IsLetter(value);
            }

            private static bool IsIdentifierPart(char value)
            {
                return value == '_' || char.IsLetterOrDigit(value);
            }

            private static bool IsAsciiDigit(char value)
            {
                return value >= '0' && value <= '9';
            }

            private static string Printable(char value)
            {
                return char.IsControl(value) ? $"U+{(int)value:X4}" : value.ToString();
            }
        }
    }
}
