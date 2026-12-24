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

        /// <summary>Finds colored regions in source that may be incomplete while editing.</summary>
        public static IReadOnlyList<HighlightSpan> Highlight(string source)
        {
            ArgumentNullException.ThrowIfNull(source);
            var highlights = new List<HighlightSpan>();
            new Scanner(source, filePath: null, highlights).Scan();
            return highlights.AsReadOnly();
        }

        internal static IReadOnlyList<EditorToken> TokenizeForEditor(string source, string? filePath)
        {
            ArgumentNullException.ThrowIfNull(source);
            var tokens = new List<EditorToken>();
            new Scanner(source, filePath, editorTokens: tokens).Scan();
            return tokens;
        }

        internal readonly record struct EditorToken(
            Token? Token, int Start, int End, bool IsComment = false, bool Unterminated = false)
        {
            internal TokenKind? Kind => Token?.Kind;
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
            private const string SlovenianDirective = "#jezik sl";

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

            private static readonly IReadOnlyDictionary<string, TokenKind> SlovenianKeywords =
                new Dictionary<string, TokenKind>(StringComparer.Ordinal)
                {
                    ["če"] = TokenKind.If,
                    ["sicer"] = TokenKind.Else,
                    ["dokler"] = TokenKind.While,
                    ["za"] = TokenKind.For,
                    ["izberi"] = TokenKind.Switch,
                    ["primer"] = TokenKind.Case,
                    ["privzeto"] = TokenKind.Default,
                    ["prekini"] = TokenKind.Break,
                    ["nadaljuj"] = TokenKind.Continue,
                    ["preidi"] = TokenKind.Fallthrough,
                    ["uvozi"] = TokenKind.Import,
                    ["kot"] = TokenKind.As,
                    ["tip"] = TokenKind.Type,
                    ["vrni"] = TokenKind.Return,
                    ["res"] = TokenKind.True,
                    ["neres"] = TokenKind.False,
                    ["nič"] = TokenKind.Null,
                    ["in"] = TokenKind.AndAnd,
                    ["ali"] = TokenKind.OrOr,
                    ["ne"] = TokenKind.Bang
                };

            private readonly string _source;
            private readonly string? _filePath;
            private readonly List<Token> _tokens = new List<Token>();
            private readonly List<HighlightSpan>? _highlights;
            private readonly List<EditorToken>? _editorTokens;
            private int _index;
            private int _line = 1;
            private int _column = 1;
            private bool _allowSlovenianKeywords;
            private bool _hasCode;
            private readonly Stack<SourceSpan> _interpolations = new();

            public Scanner(
                string source,
                string? filePath,
                List<HighlightSpan>? highlights = null,
                List<EditorToken>? editorTokens = null)
            {
                _source = source;
                _filePath = filePath;
                _highlights = highlights;
                _editorTokens = editorTokens;
            }

            public IReadOnlyList<Token> Tokenize()
            {
                Scan();
                _tokens.Add(new Token(TokenKind.EndOfFile, string.Empty, CurrentSpan));
                return _tokens.AsReadOnly();
            }

            public void Scan()
            {
                while (!IsAtEnd)
                {
                    if (char.IsWhiteSpace(Current))
                    {
                        Advance();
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
                        case '$' when Peek(1) == '"':
                            ReadInterpolation(start, span, first: true);
                            break;
                        case '}' when _interpolations.Count > 0:
                            _interpolations.Pop();
                            ReadInterpolation(start, span, first: false);
                            break;
                        case '°':
                            ReadLegacyComment(start, span);
                            break;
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
                            AddOptionalSecondCharacterToken(
                                TokenKind.Equal,
                                TokenKind.EqualEqual,
                                '=',
                                span);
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
                        case '#':
                            ReadLanguageDirective(start, span);
                            break;
                        default:
                            if (IsStrict)
                            {
                                throw new LanguageException(
                                    span,
                                    $"Unsupported character '{Printable(current)}'.");
                            }
                            Advance();
                            AddInvalidHighlight(start);
                            break;
                    }
                }
                if (IsStrict && _interpolations.Count > 0)
                    throw new LanguageException(_interpolations.Peek(), "Unterminated interpolation expression.");
            }

            private bool IsAtEnd => _index >= _source.Length;

            private bool IsStrict => _highlights is null && _editorTokens is null;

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
                var start = _index;
                Advance();
                AddToken(kind, start, span);
            }

            private void AddOptionalSecondCharacterToken(
                TokenKind singleKind,
                TokenKind doubleKind,
                char secondCharacter,
                SourceSpan span)
            {
                var start = _index;
                Advance();
                if (!IsAtEnd && Current == secondCharacter)
                {
                    Advance();
                    AddToken(doubleKind, start, span);
                    return;
                }

                AddToken(singleKind, start, span);
            }

            private void AddRequiredRepeatedCharacterToken(
                TokenKind kind,
                char expectedCharacter,
                SourceSpan span)
            {
                var start = _index;
                Advance();
                if (IsAtEnd || Current != expectedCharacter)
                {
                    if (IsStrict)
                    {
                        throw new LanguageException(
                            span,
                            $"Unsupported character '{expectedCharacter}'. Use '{expectedCharacter}{expectedCharacter}' instead.");
                    }
                    AddInvalidHighlight(start);
                    return;
                }

                Advance();
                AddToken(kind, start, span);
            }

            private void ReadIdentifier(int start, SourceSpan span)
            {
                Advance();
                while (!IsAtEnd && IsIdentifierPart(Current))
                {
                    Advance();
                }

                var lexeme = _source.Substring(start, _index - start);
                if (!Keywords.TryGetValue(lexeme, out var kind) &&
                    !(_allowSlovenianKeywords && SlovenianKeywords.TryGetValue(lexeme, out kind)))
                {
                    kind = TokenKind.Identifier;
                    if (lexeme == "export")
                    {
                        var word = NextWord();
                        if (word is "func" or "type" || (_allowSlovenianKeywords && word is "tip"))
                            kind = TokenKind.Export;
                    }
                    else if (_highlights != null &&
                        (lexeme is "local" or "enum" || (_allowSlovenianKeywords && lexeme is "lokalno" or "naštevanje")) &&
                        NextWord() is [var first, ..] && IsIdentifierStart(first))
                    {
                        _hasCode = true;
                        AddHighlight(start, HighlightKind.Keyword);
                        return;
                    }
                }

                AddToken(kind, start, span, lexeme: lexeme);
            }

            private ReadOnlySpan<char> NextWord()
            {
                int position = _index;
                while (position < _source.Length)
                {
                    if (char.IsWhiteSpace(_source[position]))
                    {
                        position++;
                        continue;
                    }

                    if (_source[position] != '°')
                        break;

                    int closingComment = _source.IndexOf('°', position + 1);
                    if (closingComment < 0)
                        return [];
                    position = closingComment + 1;
                }

                var remaining = _source.AsSpan(position);
                int length = 0;
                while (length < remaining.Length && IsIdentifierPart(remaining[length]))
                    length++;

                return remaining[..length];
            }

            private void ReadLanguageDirective(int start, SourceSpan span)
            {
                const string message = "Expected '#jezik sl' on its own line before code.";
                if (!_hasCode &&
                    _source.AsSpan(start).StartsWith(SlovenianDirective, StringComparison.Ordinal))
                {
                    for (int index = 0; index < SlovenianDirective.Length; index++)
                        Advance();

                    while (!IsAtEnd && Current is ' ' or '\t')
                        Advance();

                    if (IsAtEnd || Current is '\r' or '\n')
                    {
                        _allowSlovenianKeywords = true;
                        AddToken(TokenKind.LanguageDirective, start, span, lexeme: SlovenianDirective);
                        return;
                    }
                }

                if (IsStrict)
                    throw new LanguageException(span, message);

                while (!IsAtEnd && Current is not ('\r' or '\n'))
                    Advance();
                AddInvalidHighlight(start);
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

                AddToken(TokenKind.Number, start, span);
            }

            // Return to the regular scanner between braces, so expressions have
            // normal token positions, comments, nested strings and editor colors.
            private void ReadInterpolation(int start, SourceSpan span, bool first)
            {
                Advance(); // '$' or '}'
                if (first)
                    Advance();
                while (!IsAtEnd && Current is not ('\r' or '\n'))
                {
                    if (Current == '"')
                    {
                        Advance();
                        AddToken(first ? TokenKind.InterpolatedString : TokenKind.InterpolationEnd, start, span);
                        return;
                    }
                    if (Current is '{' or '}' && Current == Peek(1))
                    {
                        Advance();
                        Advance();
                        continue;
                    }
                    if (Current == '{')
                    {
                        _interpolations.Push(CurrentSpan);
                        Advance();
                        AddToken(first ? TokenKind.InterpolationStart : TokenKind.InterpolationMiddle, start, span);
                        return;
                    }
                    if (Current == '}' && IsStrict)
                        throw new LanguageException(CurrentSpan, "Escape a literal '}' as '}}'.");
                    if (Current == '\\')
                    {
                        var escape = CurrentSpan;
                        Advance();
                        if (IsAtEnd || Current is '\r' or '\n')
                            break;
                        if (IsStrict)
                            DecodeEscape(Current, escape);
                    }
                    Advance();
                }
                if (IsStrict)
                    throw new LanguageException(span, "Unterminated interpolated string.");
                AddToken(first ? TokenKind.InterpolatedString : TokenKind.InterpolationEnd, start, span, unterminated: true);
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
                    if (Current is '\r' or '\n')
                        break;

                    if (Current == '\\')
                    {
                        var escapeSpan = CurrentSpan;
                        Advance();
                        if (IsAtEnd || (!IsStrict && Current is ('\r' or '\n')))
                            break;

                        if (IsStrict)
                            DecodeEscape(Current, escapeSpan);
                    }

                    decodedLength++;
                    Advance();
                }

                bool terminated = !IsAtEnd && Current == delimiter;
                if (terminated)
                {
                    Advance();
                }
                else if (IsStrict)
                {
                    string literal = kind == TokenKind.String ? "string" : "character";
                    string ending = IsAtEnd ? "." : " before end of line.";
                    throw new LanguageException(span, $"Unterminated {literal} literal{ending}");
                }

                if (IsStrict && kind == TokenKind.Character && decodedLength != 1)
                {
                    throw new LanguageException(
                        span,
                        "A character literal must contain exactly one character.");
                }

                AddToken(kind, start, span, unterminated: !terminated);
            }

            private void ReadLegacyComment(int start, SourceSpan span)
            {
                Advance();

                while (!IsAtEnd && Current != '°')
                {
                    Advance();
                }

                bool terminated = !IsAtEnd;
                if (terminated)
                    Advance();
                else if (IsStrict)
                {
                    throw new LanguageException(span, "Unterminated comment.");
                }

                _editorTokens?.Add(new EditorToken(null, start, _index, IsComment: true, Unterminated: !terminated));
                AddHighlight(start, HighlightKind.Comment);
            }

            private void AddToken(
                TokenKind kind, int start, SourceSpan span, string? lexeme = null, bool unterminated = false)
            {
                _hasCode = true;
                if (_editorTokens is not null)
                {
                    var token = new Token(kind, lexeme ?? _source[start.._index], span);
                    _editorTokens.Add(new EditorToken(token, start, _index, Unterminated: unterminated));
                }
                else if (_highlights is null)
                {
                    _tokens.Add(new Token(kind, lexeme ?? _source[start.._index], span));
                }
                else if (GetHighlightKind(kind, start) is { } highlight)
                {
                    AddHighlight(start, highlight, lexeme?.Length);
                }
            }

            private HighlightKind? GetHighlightKind(TokenKind kind, int start) => kind switch
            {
                TokenKind.Identifier => null,
                TokenKind.LanguageDirective => HighlightKind.Directive,
                TokenKind.Number => HighlightKind.Number,
                TokenKind.String or TokenKind.Character or TokenKind.InterpolatedString or
                TokenKind.InterpolationStart or TokenKind.InterpolationMiddle or TokenKind.InterpolationEnd
                    => HighlightKind.String,
                TokenKind.LeftParenthesis or TokenKind.RightParenthesis or
                TokenKind.LeftBrace or TokenKind.RightBrace or
                TokenKind.LeftBracket or TokenKind.RightBracket or TokenKind.Comma or
                TokenKind.Colon or TokenKind.Dot or TokenKind.Semicolon => HighlightKind.Punctuation,
                _ when IsIdentifierStart(_source[start]) => HighlightKind.Keyword,
                _ => HighlightKind.Operator
            };

            private void AddInvalidHighlight(int start)
            {
                _hasCode = true;
                _editorTokens?.Add(new EditorToken(null, start, _index));
                AddHighlight(start, HighlightKind.Invalid);
            }

            private void AddHighlight(int start, HighlightKind kind, int? length = null) =>
                _highlights?.Add(new HighlightSpan(start, length ?? _index - start, kind));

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
