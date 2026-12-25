using System.Text;
using ArcticC.Syntax;

namespace ArcticC.Tooling;

internal static class SourceFormatter
{
    internal static string Format(string source, string sourcePath)
    {
        ArgumentNullException.ThrowIfNull(source);

        IReadOnlyList<Token> originalTokens = Lexer.Tokenize(source, sourcePath);
        _ = Parser.Parse(originalTokens);

        List<FormatItem> items = ReadItems(source, originalTokens);
        string formatted = new Writer(items, DetectNewLine(source)).Format();

        IReadOnlyList<Token> formattedTokens = Lexer.Tokenize(formatted, sourcePath);
        _ = Parser.Parse(formattedTokens);
        EnsureEquivalent(originalTokens, formattedTokens);
        return formatted;
    }

    private static List<FormatItem> ReadItems(
        string source,
        IReadOnlyList<Token> tokens)
    {
        var items = new List<FormatItem>();
        int position = 0;

        foreach (Token token in tokens)
        {
            if (token.Kind == TokenKind.EndOfFile)
                break;

            ReadTrivia(source, ref position, items);
            if (!source.AsSpan(position).StartsWith(token.Lexeme, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "The formatter could not align the lexer token stream with the source text.");
            }

            items.Add(FormatItem.ForToken(token));
            position += token.Lexeme.Length;
        }

        ReadTrivia(source, ref position, items);
        if (position != source.Length)
        {
            throw new InvalidOperationException(
                "The formatter found unrecognized source text after the final token.");
        }

        return items;
    }

    private static void ReadTrivia(
        string source,
        ref int position,
        List<FormatItem> items)
    {
        while (position < source.Length)
        {
            if (char.IsWhiteSpace(source[position]))
            {
                position++;
                continue;
            }

            if (source[position] != '°')
                return;

            int start = position++;
            while (position < source.Length && source[position] != '°')
                position++;

            if (position >= source.Length)
            {
                throw new InvalidOperationException(
                    "The formatter encountered an unterminated comment after lexing succeeded.");
            }

            position++;
            items.Add(FormatItem.ForComment(source[start..position]));
        }
    }

    private static string DetectNewLine(string source)
    {
        for (int index = 0; index < source.Length; index++)
        {
            if (source[index] == '\r')
            {
                return index + 1 < source.Length && source[index + 1] == '\n'
                    ? "\r\n"
                    : "\r";
            }

            if (source[index] == '\n')
                return "\n";
        }

        return "\n";
    }

    private static void EnsureEquivalent(
        IReadOnlyList<Token> original,
        IReadOnlyList<Token> formatted)
    {
        if (original.Count != formatted.Count)
            throw new InvalidOperationException("Formatting changed the source token stream.");

        for (int index = 0; index < original.Count; index++)
        {
            if (original[index].Kind != formatted[index].Kind ||
                !string.Equals(
                    original[index].Lexeme,
                    formatted[index].Lexeme,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Formatting changed the source token stream.");
            }
        }
    }

    private readonly record struct FormatItem(Token? Token, string? Comment)
    {
        internal static FormatItem ForToken(Token token) => new(token, null);

        internal static FormatItem ForComment(string comment) => new(null, comment);
    }

    private sealed class Writer
    {
        private readonly IReadOnlyList<FormatItem> _items;
        private readonly string _newLine;
        private readonly StringBuilder _output = new();
        private readonly Stack<BlockContext> _blocks = new();
        private readonly Stack<int> _forParenthesisDepths = new();
        private int _indent;
        private int _parenthesisDepth;
        private bool _lineStart = true;
        private bool _pendingSwitchBrace;
        private bool _pendingSwitchArm;
        private Token? _beforePreviousToken;
        private Token? _previousToken;

        internal Writer(IReadOnlyList<FormatItem> items, string newLine)
        {
            _items = items;
            _newLine = newLine;
        }

        internal string Format()
        {
            for (int index = 0; index < _items.Count; index++)
            {
                FormatItem item = _items[index];
                if (item.Comment is not null)
                {
                    WriteComment(item.Comment);
                    continue;
                }

                Token token = item.Token!;
                WriteToken(token, NextToken(index + 1));
                _beforePreviousToken = _previousToken;
                _previousToken = token;
            }

            TrimHorizontalSpace();
            if (_output.Length > 0 && !_lineStart)
                NewLine();

            return _output.ToString();
        }

        private void WriteToken(Token token, Token? next)
        {
            switch (token.Kind)
            {
                case TokenKind.LanguageDirective:
                    Write(token.Lexeme);
                    NewLine();
                    return;
                case TokenKind.LeftBrace:
                    WriteLeftBrace(next);
                    return;
                case TokenKind.RightBrace:
                    WriteRightBrace(next);
                    return;
                case TokenKind.LeftParenthesis:
                    WriteLeftParenthesis();
                    return;
                case TokenKind.RightParenthesis:
                    WriteRightParenthesis();
                    return;
                case TokenKind.LeftBracket:
                    WriteLeftBracket();
                    return;
                case TokenKind.RightBracket:
                    TrimHorizontalSpace();
                    Write(token.Lexeme);
                    return;
                case TokenKind.Comma:
                    TrimHorizontalSpace();
                    Write(token.Lexeme);
                    if (next is not null &&
                        next.Kind is not TokenKind.RightParenthesis and not TokenKind.RightBracket)
                    {
                        Space();
                    }
                    return;
                case TokenKind.Semicolon:
                    WriteSemicolon(next);
                    return;
                case TokenKind.Colon:
                    TrimHorizontalSpace();
                    if (_forParenthesisDepths.TryPeek(out int forDepth) && forDepth == _parenthesisDepth &&
                        _beforePreviousToken?.Kind == TokenKind.LeftParenthesis)
                        Space();
                    Write(token.Lexeme);
                    if (_pendingSwitchArm && _parenthesisDepth == 0)
                    {
                        _pendingSwitchArm = false;
                        BeginSwitchArm();
                    }
                    else
                        Space();
                    return;
                case TokenKind.Dot:
                    TrimHorizontalSpace();
                    Write(token.Lexeme);
                    return;
                case TokenKind.Equal:
                case TokenKind.EqualEqual:
                case TokenKind.BangEqual:
                case TokenKind.Less:
                case TokenKind.LessEqual:
                case TokenKind.Greater:
                case TokenKind.GreaterEqual:
                case TokenKind.AndAnd:
                case TokenKind.Xor:
                case TokenKind.OrOr:
                case TokenKind.Star:
                case TokenKind.Slash:
                case TokenKind.Percent:
                    WriteBinaryOperator(token);
                    return;
                case TokenKind.Plus:
                case TokenKind.Minus:
                    if (IsUnaryPosition(_previousToken))
                        WriteUnaryOperator(token);
                    else
                        WriteBinaryOperator(token);
                    return;
                case TokenKind.Bang:
                    WriteUnaryOperator(token);
                    return;
                case TokenKind.Case:
                case TokenKind.Default:
                    _pendingSwitchArm = true;
                    StartSwitchArm();
                    WriteWord(token);
                    return;
                case TokenKind.Switch:
                    WriteWord(token);
                    _pendingSwitchBrace = true;
                    return;
                default:
                    WriteWord(token);
                    return;
            }
        }

        private void WriteLeftBrace(Token? next)
        {
            if (!_lineStart)
                Space();

            Write("{");
            var context = new BlockContext(_pendingSwitchBrace);
            _pendingSwitchBrace = false;
            _blocks.Push(context);
            _indent++;

            if (next?.Kind != TokenKind.RightBrace)
                NewLine();
        }

        private void WriteRightBrace(Token? next)
        {
            BlockContext? context = _blocks.Count == 0 ? null : _blocks.Pop();
            if (context?.InCase == true)
                _indent--;

            _indent = Math.Max(0, _indent - 1);
            if (_previousToken?.Kind != TokenKind.LeftBrace)
                NewLine();

            TrimHorizontalSpace();
            Write("}");
            if (next?.Kind == TokenKind.Else)
                Space();
            else
                NewLine();
        }

        private void WriteLeftParenthesis()
        {
            if (_previousToken?.Kind is TokenKind.If or TokenKind.While or
                TokenKind.For or TokenKind.Switch)
            {
                Space();
            }

            Write("(");
            _parenthesisDepth++;
            if (_previousToken?.Kind == TokenKind.For)
                _forParenthesisDepths.Push(_parenthesisDepth);
        }

        private void WriteRightParenthesis()
        {
            TrimHorizontalSpace();
            Write(")");
            if (_forParenthesisDepths.Count > 0 &&
                _forParenthesisDepths.Peek() == _parenthesisDepth)
            {
                _forParenthesisDepths.Pop();
            }

            _parenthesisDepth = Math.Max(0, _parenthesisDepth - 1);
        }

        private void WriteLeftBracket()
        {
            if (_previousToken is not null &&
                _previousToken.Kind is TokenKind.Return or TokenKind.Case)
            {
                Space();
            }

            Write("[");
        }

        private void WriteSemicolon(Token? next)
        {
            TrimHorizontalSpace();
            Write(";");
            bool inForHeader = _forParenthesisDepths.Count > 0 &&
                _forParenthesisDepths.Peek() == _parenthesisDepth;
            if (!inForHeader)
            {
                NewLine();
                return;
            }

            if (next is not null &&
                next.Kind is not TokenKind.Semicolon and not TokenKind.RightParenthesis)
            {
                Space();
            }
        }

        private void WriteBinaryOperator(Token token)
        {
            Space();
            Write(token.Lexeme);
            Space();
        }

        private void WriteUnaryOperator(Token token)
        {
            if (_previousToken is not null &&
                _previousToken.Kind is TokenKind.Return or TokenKind.Case)
            {
                Space();
            }

            Write(token.Lexeme);
            if (token.Kind == TokenKind.Bang && token.Lexeme != "!")
                Space();
        }

        private void WriteWord(Token token)
        {
            if (NeedsWordSeparator(_previousToken, token))
                Space();

            Write(token.Lexeme);
        }

        private void StartSwitchArm()
        {
            BlockContext? switchBlock = FindInnermostSwitchBlock();
            if (switchBlock?.InCase == true)
            {
                _indent--;
                switchBlock.InCase = false;
            }

            NewLine();
        }

        private void BeginSwitchArm()
        {
            BlockContext? switchBlock = FindInnermostSwitchBlock();
            if (switchBlock is null)
                return;

            NewLine();
            _indent++;
            switchBlock.InCase = true;
        }

        private BlockContext? FindInnermostSwitchBlock()
        {
            foreach (BlockContext block in _blocks)
            {
                if (block.IsSwitch)
                    return block;
            }

            return null;
        }

        private void WriteComment(string comment)
        {
            if (!_lineStart)
                Space();

            Write(comment);
            if (!_lineStart)
                NewLine();
        }

        private void Write(string text)
        {
            if (text.Length == 0)
                return;

            if (_lineStart)
            {
                _output.Append(' ', Math.Max(0, _indent) * 4);
                _lineStart = false;
            }

            _output.Append(text);
            _lineStart = EndsWithNewLine(text);
        }

        private void Space()
        {
            if (_lineStart || _output.Length == 0)
                return;

            char last = _output[^1];
            if (last is not ' ' and not '\t' and not '\r' and not '\n')
                _output.Append(' ');
        }

        private void NewLine()
        {
            TrimHorizontalSpace();
            if (_lineStart)
                return;

            _output.Append(_newLine);
            _lineStart = true;
        }

        private void TrimHorizontalSpace()
        {
            while (_output.Length > 0 && _output[^1] is ' ' or '\t')
                _output.Length--;
        }

        private Token? NextToken(int start)
        {
            for (int index = start; index < _items.Count; index++)
            {
                if (_items[index].Token is not null)
                    return _items[index].Token;
            }

            return null;
        }

        private static bool NeedsWordSeparator(Token? previous, Token current)
        {
            if (previous is null)
                return false;

            if (previous.Kind == TokenKind.Else && current.Kind == TokenKind.If)
                return true;

            return (IsWordLike(previous) || previous.Kind == TokenKind.InterpolationEnd) &&
                (IsWordLike(current) || current.Kind == TokenKind.InterpolationStart);
        }

        private static bool IsWordLike(Token token)
        {
            return token.Kind is TokenKind.Identifier or TokenKind.Number or
                TokenKind.String or TokenKind.Character or TokenKind.InterpolatedString or TokenKind.True or
                TokenKind.False or TokenKind.Null or TokenKind.If or
                TokenKind.Else or TokenKind.While or TokenKind.For or
                TokenKind.Switch or TokenKind.Case or TokenKind.Default or
                TokenKind.Break or TokenKind.Continue or TokenKind.Fallthrough or
                TokenKind.Import or TokenKind.As or TokenKind.Type or
                TokenKind.Export or TokenKind.Func or TokenKind.Return;
        }

        private static bool IsUnaryPosition(Token? previous)
        {
            if (previous is null)
                return true;

            return previous.Kind is TokenKind.InterpolationStart or TokenKind.InterpolationMiddle or
                TokenKind.LeftParenthesis or
                TokenKind.LeftBracket or TokenKind.Comma or TokenKind.Colon or
                TokenKind.Equal or TokenKind.EqualEqual or TokenKind.BangEqual or
                TokenKind.Less or TokenKind.LessEqual or TokenKind.Greater or
                TokenKind.GreaterEqual or TokenKind.AndAnd or TokenKind.Xor or
                TokenKind.OrOr or TokenKind.Plus or TokenKind.Minus or
                TokenKind.Star or TokenKind.Slash or TokenKind.Percent or
                TokenKind.Bang or TokenKind.Return or TokenKind.Case;
        }

        private static bool EndsWithNewLine(string text)
        {
            char last = text[^1];
            return last is '\r' or '\n';
        }

        private sealed class BlockContext(bool isSwitch)
        {
            internal bool IsSwitch { get; } = isSwitch;

            internal bool InCase { get; set; }
        }
    }
}
