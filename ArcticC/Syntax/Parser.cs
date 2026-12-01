using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ArcticC.Syntax
{
    public static class Parser
    {
        public static IReadOnlyList<Statement> Parse(IReadOnlyList<Token> tokens)
        {
            if (tokens is null)
            {
                throw new ArgumentNullException(nameof(tokens));
            }

            if (tokens.Count == 0)
            {
                throw new LanguageException(
                    new SourceSpan(1, 1),
                    "The token stream is empty; an end-of-file token is required.");
            }

            if (tokens[tokens.Count - 1].Kind != TokenKind.EndOfFile)
            {
                throw new LanguageException(
                    tokens[tokens.Count - 1].Span,
                    "The token stream must end with an end-of-file token.");
            }

            return new ParserState(tokens).ParseProgram();
        }

        private sealed class ParserState
        {
            private const int MaximumNestingDepth = 256;

            private readonly IReadOnlyList<Token> _tokens;
            private int _index;
            private int _nestingDepth;

            public ParserState(IReadOnlyList<Token> tokens)
            {
                _tokens = tokens;
            }

            public IReadOnlyList<Statement> ParseProgram()
            {
                var statements = new List<Statement>();

                while (!Check(TokenKind.EndOfFile))
                {
                    if (Match(TokenKind.Semicolon))
                    {
                        continue;
                    }

                    statements.Add(ParseStatement());
                }

                return statements.AsReadOnly();
            }

            private Statement ParseStatement()
            {
                if (Match(TokenKind.If))
                {
                    return ParseIf(Previous);
                }

                if (Match(TokenKind.Func))
                {
                    return ParseFunction(Previous);
                }

                if (Match(TokenKind.Return))
                {
                    return ParseReturn(Previous);
                }

                if (Check(TokenKind.LeftBrace))
                {
                    return ParseBlock();
                }

                if (Check(TokenKind.Identifier) && Peek(1).Kind == TokenKind.Equal)
                {
                    return ParseAssignment();
                }

                return ParseExpressionStatement();
            }

            private Statement ParseAssignment()
            {
                var name = Expect(TokenKind.Identifier, "Expected a variable name.");
                Expect(TokenKind.Equal, "Expected '=' after the variable name.");
                var value = ParseExpression();
                Expect(TokenKind.Semicolon, "Expected ';' after assignment.");
                return new AssignmentStatement(name.Lexeme, value, name.Span);
            }

            private IfStatement ParseIf(Token ifToken)
            {
                Expect(TokenKind.LeftParenthesis, "Expected '(' after 'if'.");
                EnterNesting(ifToken.Span);
                Expression condition;
                try
                {
                    condition = ParseExpression();
                    Expect(TokenKind.RightParenthesis, "Expected ')' after the if condition.");
                }
                finally
                {
                    ExitNesting();
                }

                var thenBranch = ParseRequiredBlock("Expected '{' after the if condition.");
                BlockStatement? elseBranch = null;

                if (Match(TokenKind.Else))
                {
                    elseBranch = ParseRequiredBlock("Expected '{' after 'else'.");
                }

                return new IfStatement(condition, thenBranch, elseBranch, ifToken.Span);
            }

            private FunctionStatement ParseFunction(Token funcToken)
            {
                var name = Expect(TokenKind.Identifier, "Expected a function name after 'func'.");
                Expect(TokenKind.LeftParenthesis, "Expected '(' after the function name.");

                var parameters = new List<string>();
                var parameterNames = new HashSet<string>(StringComparer.Ordinal);
                if (!Check(TokenKind.RightParenthesis))
                {
                    do
                    {
                        var parameter = Expect(
                            TokenKind.Identifier,
                            "Expected a parameter name.");
                        if (!parameterNames.Add(parameter.Lexeme))
                        {
                            throw new LanguageException(
                                parameter.Span,
                                $"Duplicate parameter name '{parameter.Lexeme}'.");
                        }

                        parameters.Add(parameter.Lexeme);
                    }
                    while (Match(TokenKind.Comma));
                }

                Expect(TokenKind.RightParenthesis, "Expected ')' after function parameters.");
                var body = ParseRequiredBlock("Expected '{' before the function body.");
                return new FunctionStatement(
                    name.Lexeme,
                    parameters.AsReadOnly(),
                    body,
                    funcToken.Span);
            }

            private ReturnStatement ParseReturn(Token returnToken)
            {
                Expression? value = null;
                if (!Check(TokenKind.Semicolon))
                {
                    value = ParseExpression();
                }

                Expect(TokenKind.Semicolon, "Expected ';' after return statement.");
                return new ReturnStatement(value, returnToken.Span);
            }

            private BlockStatement ParseRequiredBlock(string message)
            {
                if (!Check(TokenKind.LeftBrace))
                {
                    throw Error(Current, message);
                }

                return ParseBlock();
            }

            private BlockStatement ParseBlock()
            {
                var openingBrace = Expect(TokenKind.LeftBrace, "Expected '{'.");
                EnterNesting(openingBrace.Span);
                try
                {
                    var statements = new List<Statement>();
                    while (!Check(TokenKind.RightBrace) && !Check(TokenKind.EndOfFile))
                    {
                        if (Match(TokenKind.Semicolon))
                        {
                            continue;
                        }

                        statements.Add(ParseStatement());
                    }

                    Expect(TokenKind.RightBrace, "Expected '}' to close the block.");
                    return new BlockStatement(statements.AsReadOnly(), openingBrace.Span);
                }
                finally
                {
                    ExitNesting();
                }
            }

            private ExpressionStatement ParseExpressionStatement()
            {
                var expression = ParseExpression();
                Expect(TokenKind.Semicolon, "Expected ';' after expression.");
                return new ExpressionStatement(expression, expression.Span);
            }

            private Expression ParseExpression()
            {
                return ParseEquality();
            }

            private Expression ParseEquality()
            {
                var expression = ParseAddition();

                while (Match(TokenKind.EqualEqual))
                {
                    var operatorToken = Previous;
                    var right = ParseAddition();
                    expression = new BinaryExpression(
                        expression,
                        operatorToken.Lexeme,
                        right,
                        operatorToken.Span);
                }

                return expression;
            }

            private Expression ParseAddition()
            {
                var expression = ParseMultiplication();

                while (Match(TokenKind.Plus, TokenKind.Minus))
                {
                    var operatorToken = Previous;
                    var right = ParseMultiplication();
                    expression = new BinaryExpression(
                        expression,
                        operatorToken.Lexeme,
                        right,
                        operatorToken.Span);
                }

                return expression;
            }

            private Expression ParseMultiplication()
            {
                var expression = ParseUnary();

                while (Match(TokenKind.Star, TokenKind.Slash))
                {
                    var operatorToken = Previous;
                    var right = ParseUnary();
                    expression = new BinaryExpression(
                        expression,
                        operatorToken.Lexeme,
                        right,
                        operatorToken.Span);
                }

                return expression;
            }

            private Expression ParseUnary()
            {
                if (!Match(TokenKind.Plus, TokenKind.Minus))
                {
                    return ParsePrimary();
                }

                var operatorToken = Previous;
                EnterNesting(operatorToken.Span);
                try
                {
                    return new UnaryExpression(
                        operatorToken.Lexeme,
                        ParseUnary(),
                        operatorToken.Span);
                }
                finally
                {
                    ExitNesting();
                }
            }

            private Expression ParsePrimary()
            {
                if (Match(TokenKind.Number))
                {
                    var token = Previous;
                    if (!decimal.TryParse(
                        token.Lexeme,
                        NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture,
                        out var value))
                    {
                        throw new LanguageException(
                            token.Span,
                            $"Number '{token.Lexeme}' is outside the supported decimal range.");
                    }

                    return new LiteralExpression(value, token.Span);
                }

                if (Match(TokenKind.String))
                {
                    var token = Previous;
                    return new LiteralExpression(DecodeQuotedLiteral(token), token.Span);
                }

                if (Match(TokenKind.Character))
                {
                    var token = Previous;
                    var decoded = DecodeQuotedLiteral(token);
                    return new LiteralExpression(decoded[0], token.Span);
                }

                if (Match(TokenKind.True))
                {
                    return new LiteralExpression(true, Previous.Span);
                }

                if (Match(TokenKind.False))
                {
                    return new LiteralExpression(false, Previous.Span);
                }

                if (Match(TokenKind.Identifier))
                {
                    var name = Previous;
                    if (!Match(TokenKind.LeftParenthesis))
                    {
                        return new NameExpression(name.Lexeme, name.Span);
                    }

                    EnterNesting(name.Span);
                    try
                    {
                        var arguments = new List<Expression>();
                        if (!Check(TokenKind.RightParenthesis))
                        {
                            do
                            {
                                arguments.Add(ParseExpression());
                            }
                            while (Match(TokenKind.Comma));
                        }

                        Expect(TokenKind.RightParenthesis, "Expected ')' after function arguments.");
                        return new CallExpression(name.Lexeme, arguments.AsReadOnly(), name.Span);
                    }
                    finally
                    {
                        ExitNesting();
                    }
                }

                if (Match(TokenKind.LeftParenthesis))
                {
                    var openingParenthesis = Previous;
                    EnterNesting(openingParenthesis.Span);
                    try
                    {
                        var expression = ParseExpression();
                        Expect(TokenKind.RightParenthesis, "Expected ')' after expression.");
                        return expression;
                    }
                    finally
                    {
                        ExitNesting();
                    }
                }

                if (Check(TokenKind.EndOfFile))
                {
                    throw Error(Current, "Expected an expression before end of file.");
                }

                throw Error(Current, $"Expected an expression, but found {Describe(Current)}.");
            }

            private Token Current => Peek(0);

            private Token Previous => _tokens[_index - 1];

            private Token Peek(int offset)
            {
                var position = _index + offset;
                return position < _tokens.Count
                    ? _tokens[position]
                    : _tokens[_tokens.Count - 1];
            }

            private bool Check(TokenKind kind)
            {
                return Current.Kind == kind;
            }

            private bool Match(params TokenKind[] kinds)
            {
                foreach (var kind in kinds)
                {
                    if (!Check(kind))
                    {
                        continue;
                    }

                    _index++;
                    return true;
                }

                return false;
            }

            private Token Expect(TokenKind kind, string message)
            {
                if (!Check(kind))
                {
                    throw Error(Current, message);
                }

                return _tokens[_index++];
            }

            private void EnterNesting(SourceSpan span)
            {
                _nestingDepth++;
                if (_nestingDepth > MaximumNestingDepth)
                {
                    throw new LanguageException(
                        span,
                        $"Syntax nesting exceeds the limit of {MaximumNestingDepth} levels.");
                }
            }

            private void ExitNesting()
            {
                _nestingDepth--;
            }

            private static LanguageException Error(Token token, string message)
            {
                return new LanguageException(token.Span, message);
            }

            private static string Describe(Token token)
            {
                return token.Kind == TokenKind.EndOfFile
                    ? "end of file"
                    : $"'{token.Lexeme}'";
            }

            private static string DecodeQuotedLiteral(Token token)
            {
                var value = new StringBuilder(token.Lexeme.Length - 2);
                for (var index = 1; index < token.Lexeme.Length - 1; index++)
                {
                    var current = token.Lexeme[index];
                    if (current != '\\')
                    {
                        value.Append(current);
                        continue;
                    }

                    index++;
                    value.Append(Lexer.DecodeEscape(token.Lexeme[index], token.Span));
                }

                return value.ToString();
            }
        }
    }
}
