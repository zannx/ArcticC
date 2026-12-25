using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ArcticC.Syntax
{
    public static partial class Parser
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

        internal static IReadOnlyList<Statement> ParseNavigationPrefix(IReadOnlyList<Token> tokens) =>
            new ParserState(tokens).ParseProgram(stopAtIncompleteStatement: true);

        private sealed partial class ParserState
        {
            private const int MaximumNestingDepth = 256;

            private readonly IReadOnlyList<Token> _tokens;
            private int _index;
            private int _nestingDepth;
            private int _loopDepth;
            private int _switchDepth;

            public ParserState(IReadOnlyList<Token> tokens)
            {
                _tokens = tokens;
            }

            public IReadOnlyList<Statement> ParseProgram(bool stopAtIncompleteStatement = false)
            {
                var statements = new List<Statement>();
                _slovenian = Match(TokenKind.LanguageDirective);

                while (!Check(TokenKind.EndOfFile))
                {
                    if (Match(TokenKind.Semicolon))
                    {
                        continue;
                    }

                    try
                    {
                        if (IsDeclaration("enum", "naštevanje"))
                        {
                            ParseEnum();
                            continue;
                        }

                        if (Match(TokenKind.Import))
                        {
                            statements.Add(ParseImport(Previous));
                            continue;
                        }

                        if (Match(TokenKind.Export))
                        {
                            var exportToken = Previous;
                            if (Match(TokenKind.Func))
                            {
                                statements.Add(ParseFunction(exportToken, isExported: true));
                            }
                            else
                            {
                                Expect(TokenKind.Type, "Expected 'func' or 'type' after 'export'.");
                                statements.Add(ParseType(exportToken, isExported: true));
                            }
                            continue;
                        }

                        statements.Add(ParseStatement());
                    }
                    catch (LanguageException) when (stopAtIncompleteStatement)
                    {
                        break;
                    }
                }

                return statements.AsReadOnly();
            }

            private Statement ParseStatement()
            {
                if (Match(TokenKind.Import))
                {
                    throw new LanguageException(
                        Previous.Span,
                        "Import statements are only valid at the top level.");
                }

                if (Match(TokenKind.Export))
                {
                    string declaration = Check(TokenKind.Type) ? "types" : "functions";
                    throw new LanguageException(
                        Previous.Span,
                        $"Exported {declaration} are only valid at the top level.");
                }

                if (Match(TokenKind.If))
                {
                    return ParseIf(Previous);
                }

                if (Match(TokenKind.While))
                {
                    return ParseWhile(Previous);
                }

                if (Match(TokenKind.For))
                {
                    return ParseFor(Previous);
                }

                if (Match(TokenKind.Switch))
                {
                    return ParseSwitch(Previous);
                }

                if (Match(TokenKind.Break))
                {
                    return ParseBreak(Previous);
                }

                if (Match(TokenKind.Continue))
                {
                    return ParseContinue(Previous);
                }

                if (Match(TokenKind.Fallthrough))
                {
                    return ParseFallthrough(Previous);
                }

                if (Match(TokenKind.Type))
                {
                    return ParseType(Previous);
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

                return ParseAssignmentOrExpression(requireSemicolon: true);
            }

            private ImportStatement ParseImport(Token importToken)
            {
                Token pathToken = Current;
                string path;
                List<SourceSpan>? namespaceSpans = null;
                Token? alias = null;
                if (Match(TokenKind.Identifier))
                {
                    // A dotted namespace maps deterministically to an adjacent source
                    // tree. No working-directory search or implicit library lookup.
                    var parts = new List<string> { pathToken.Lexeme };
                    namespaceSpans = [pathToken.Span];
                    alias = pathToken;
                    while (Match(TokenKind.Dot))
                    {
                        alias = Expect(TokenKind.Identifier, "Expected a namespace name after '.'.");
                        parts.Add(alias.Lexeme);
                        namespaceSpans.Add(alias.Span);
                    }
                    path = "./" + string.Join('/', parts) + ".arcticc";
                }
                else
                {
                    Expect(TokenKind.String, "Expected a string literal or a namespace after 'import'.");
                    path = DecodeQuotedLiteral(pathToken);
                    if (string.IsNullOrWhiteSpace(path))
                        throw new LanguageException(pathToken.Span, "Import path cannot be empty or whitespace.");
                }

                if (Match(TokenKind.As))
                {
                    alias = Expect(
                        TokenKind.Identifier,
                        "Expected an alias name after 'as'.");
                }

                Expect(TokenKind.Semicolon, "Expected ';' after import statement.");
                return new ImportStatement(path, importToken.Span)
                {
                    Alias = alias?.Lexeme,
                    PathSpan = pathToken.Span,
                    NamespaceSpans = namespaceSpans,
                    AliasSpan = alias?.Span,
                };
            }

            private Statement ParseAssignmentOrExpression(bool requireSemicolon, bool allowLocal = true)
            {
                if (IsDeclaration("local", "lokalno"))
                {
                    if (!allowLocal)
                        throw Error(Current, "A local declaration is not allowed in the for increment.");
                    return ParseLocal(requireSemicolon);
                }

                var target = ParseExpression();
                if (Match(TokenKind.Equal))
                {
                    var equalsToken = Previous;
                    var value = ParseExpression();
                    Statement assignment = target switch
                    {
                        NameExpression name => new AssignmentStatement(
                            name.Name,
                            value,
                            name.Span),
                        IndexExpression index => new IndexAssignmentStatement(
                            index.Target,
                            index.Index,
                            value,
                            index.Span),
                        MemberExpression member => new MemberAssignmentStatement(
                            member.Target,
                            member.Name,
                            value,
                            member.Span),
                        _ => throw new LanguageException(
                            equalsToken.Span,
                            "The left side of an assignment must be a name, index, or member.")
                    };

                    if (requireSemicolon)
                    {
                        Expect(TokenKind.Semicolon, "Expected ';' after assignment.");
                    }

                    return assignment;
                }

                if (requireSemicolon)
                {
                    Expect(TokenKind.Semicolon, "Expected ';' after expression.");
                }

                return new ExpressionStatement(target, target.Span);
            }

            private TypeStatement ParseType(Token declarationToken, bool isExported = false)
            {
                var name = Expect(TokenKind.Identifier, "Expected a type name after 'type'.");
                Expect(TokenKind.LeftBrace, "Expected '{' after the type name.");
                EnterNesting(declarationToken.Span);
                try
                {
                    var fields = new List<string>();
                    var fieldTypes = new List<TypeAnnotation?>();
                    var fieldNames = new HashSet<string>(StringComparer.Ordinal);
                    while (!Check(TokenKind.RightBrace) && !Check(TokenKind.EndOfFile))
                    {
                        var field = Expect(TokenKind.Identifier, "Expected a field name.");
                        if (!fieldNames.Add(field.Lexeme))
                        {
                            throw new LanguageException(
                                field.Span,
                                $"Duplicate field name '{field.Lexeme}'.");
                        }

                        fields.Add(field.Lexeme);
                        fieldTypes.Add(ParseAnnotation());
                        Expect(TokenKind.Semicolon, "Expected ';' after the field name.");
                    }

                    Expect(TokenKind.RightBrace, "Expected '}' to close the type declaration.");
                    return new TypeStatement(
                        name.Lexeme,
                        fields.AsReadOnly(),
                        declarationToken.Span)
                    {
                        IsExported = isExported,
                        FieldTypes = fieldTypes.Any(type => type is not null) ? fieldTypes.AsReadOnly() : [],
                        NameSpan = name.Span,
                    };
                }
                finally
                {
                    ExitNesting();
                }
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
                Statement? elseBranch = null;

                if (Match(TokenKind.Else))
                {
                    if (Match(TokenKind.If))
                    {
                        var nestedIfToken = Previous;
                        EnterNesting(nestedIfToken.Span);
                        try
                        {
                            elseBranch = ParseIf(nestedIfToken);
                        }
                        finally
                        {
                            ExitNesting();
                        }
                    }
                    else
                    {
                        elseBranch = ParseRequiredBlock("Expected '{' or 'if' after 'else'.");
                    }
                }

                return new IfStatement(condition, thenBranch, elseBranch, ifToken.Span);
            }

            private WhileStatement ParseWhile(Token whileToken)
            {
                Expect(TokenKind.LeftParenthesis, "Expected '(' after 'while'.");
                EnterNesting(whileToken.Span);
                Expression condition;
                try
                {
                    condition = ParseExpression();
                    Expect(TokenKind.RightParenthesis, "Expected ')' after the while condition.");
                }
                finally
                {
                    ExitNesting();
                }

                BlockStatement body;
                _loopDepth++;
                try
                {
                    body = ParseRequiredBlock("Expected '{' after the while condition.");
                }
                finally
                {
                    _loopDepth--;
                }

                return new WhileStatement(condition, body, whileToken.Span);
            }

            private Statement ParseFor(Token forToken)
            {
                Expect(TokenKind.LeftParenthesis, "Expected '(' after 'for'.");
                EnterNesting(forToken.Span);
                using var scope = EnterScope();
                try
                {
                    if (Check(TokenKind.Identifier) && Peek(1).Kind == TokenKind.Colon)
                        return ParseElementLoop(forToken);

                    Statement? initializer = null;
                    if (!Check(TokenKind.Semicolon))
                    {
                        initializer = ParseAssignmentOrExpression(requireSemicolon: false);
                    }

                    Expect(TokenKind.Semicolon, "Expected ';' after the for initializer.");

                    Expression? condition = null;
                    if (!Check(TokenKind.Semicolon))
                    {
                        condition = ParseExpression();
                    }

                    Expect(TokenKind.Semicolon, "Expected ';' after the for condition.");

                    Statement? increment = null;
                    if (!Check(TokenKind.RightParenthesis))
                    {
                        increment = ParseAssignmentOrExpression(requireSemicolon: false, allowLocal: false);
                    }

                    Expect(TokenKind.RightParenthesis, "Expected ')' after the for clauses.");

                    BlockStatement body;
                    _loopDepth++;
                    try
                    {
                        body = ParseRequiredBlock("Expected '{' after the for clauses.");
                    }
                    finally
                    {
                        _loopDepth--;
                    }

                    return new ForStatement(
                        initializer,
                        condition,
                        increment,
                        body,
                        forToken.Span);
                }
                finally
                {
                    ExitNesting();
                }
            }

            private SwitchStatement ParseSwitch(Token switchToken)
            {
                Expect(TokenKind.LeftParenthesis, "Expected '(' after 'switch'.");
                EnterNesting(switchToken.Span);
                try
                {
                    var value = ParseExpression();
                    Expect(TokenKind.RightParenthesis, "Expected ')' after the switch expression.");
                    Expect(TokenKind.LeftBrace, "Expected '{' after the switch expression.");

                    var arms = new List<SwitchArm>();
                    var hasDefault = false;
                    _switchDepth++;
                    try
                    {
                        while (!Check(TokenKind.RightBrace) && !Check(TokenKind.EndOfFile))
                        {
                            if (Match(TokenKind.Case))
                            {
                                var caseToken = Previous;
                                var label = ParseExpression();
                                Expect(TokenKind.Colon, "Expected ':' after the case label.");
                                arms.Add(new SwitchArm(
                                    label,
                                    ParseSwitchArmBody(caseToken),
                                    caseToken.Span));
                                continue;
                            }

                            if (Match(TokenKind.Default))
                            {
                                var defaultToken = Previous;
                                if (hasDefault)
                                {
                                    throw new LanguageException(
                                        defaultToken.Span,
                                        "A switch statement can contain only one default arm.");
                                }

                                hasDefault = true;
                                Expect(TokenKind.Colon, "Expected ':' after 'default'.");
                                arms.Add(new SwitchArm(
                                    null,
                                    ParseSwitchArmBody(defaultToken),
                                    defaultToken.Span));
                                continue;
                            }

                            throw Error(Current, "Expected 'case', 'default', or '}' in switch statement.");
                        }
                    }
                    finally
                    {
                        _switchDepth--;
                    }

                    Expect(TokenKind.RightBrace, "Expected '}' to close the switch statement.");

                    if (arms.Count == 0)
                    {
                        throw new LanguageException(
                            switchToken.Span,
                            "A switch statement must contain at least one case or default arm.");
                    }

                    CheckEnumCases(value, arms, hasDefault, switchToken.Span);
                    return new SwitchStatement(value, arms.AsReadOnly(), switchToken.Span);
                }
                finally
                {
                    ExitNesting();
                }
            }

            private BlockStatement ParseSwitchArmBody(Token armToken)
            {
                using var scope = EnterScope();
                var statements = new List<Statement>();
                while (!Check(TokenKind.Case)
                    && !Check(TokenKind.Default)
                    && !Check(TokenKind.RightBrace)
                    && !Check(TokenKind.EndOfFile))
                {
                    if (Match(TokenKind.Semicolon))
                    {
                        continue;
                    }

                    statements.Add(ParseStatement());
                }

                return new BlockStatement(statements.AsReadOnly(), armToken.Span);
            }

            private BreakStatement ParseBreak(Token breakToken)
            {
                if (_loopDepth == 0 && _switchDepth == 0)
                {
                    throw new LanguageException(
                        breakToken.Span,
                        "'break' is only valid inside a loop or switch statement.");
                }

                Expect(TokenKind.Semicolon, "Expected ';' after 'break'.");
                return new BreakStatement(breakToken.Span);
            }

            private ContinueStatement ParseContinue(Token continueToken)
            {
                if (_loopDepth == 0)
                {
                    throw new LanguageException(
                        continueToken.Span,
                        "'continue' is only valid inside a loop.");
                }

                Expect(TokenKind.Semicolon, "Expected ';' after 'continue'.");
                return new ContinueStatement(continueToken.Span);
            }

            private FallthroughStatement ParseFallthrough(Token fallthroughToken)
            {
                if (_switchDepth == 0)
                {
                    throw new LanguageException(
                        fallthroughToken.Span,
                        "'fallthrough' is only valid inside a switch arm.");
                }

                Expect(TokenKind.Semicolon, "Expected ';' after 'fallthrough'.");
                return new FallthroughStatement(fallthroughToken.Span);
            }

            private FunctionStatement ParseFunction(Token declarationToken, bool isExported = false)
            {
                var name = Expect(TokenKind.Identifier, "Expected a function name after 'func'.");
                Expect(TokenKind.LeftParenthesis, "Expected '(' after the function name.");

                var parameters = new List<string>();
                var parameterTypes = new List<TypeAnnotation?>();
                var defaults = new List<LiteralExpression?>();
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
                        parameterTypes.Add(ParseAnnotation());
                        if (Match(TokenKind.Equal))
                            defaults.Add(ParseDefault());
                        else if (defaults.Count != 0 && defaults[^1] != null)
                            throw Error(parameter, "A required parameter cannot follow a default parameter.");
                        else
                            defaults.Add(null);
                    }
                    while (Match(TokenKind.Comma));
                }

                Expect(TokenKind.RightParenthesis, "Expected ')' after function parameters.");
                TypeAnnotation? returnType = ParseAnnotation();

                var enclosingLoopDepth = _loopDepth;
                var enclosingSwitchDepth = _switchDepth;
                _loopDepth = 0;
                _switchDepth = 0;
                using var scope = EnterScope();
                foreach (string parameter in parameters)
                    _bindings.Peek()[parameter] = parameter;
                BlockStatement body;
                try
                {
                    body = ParseRequiredBlock("Expected '{' before the function body.");
                }
                finally
                {
                    _loopDepth = enclosingLoopDepth;
                    _switchDepth = enclosingSwitchDepth;
                }

                return new FunctionStatement(
                    name.Lexeme,
                    parameters.AsReadOnly(),
                    body,
                    declarationToken.Span)
                {
                    IsExported = isExported,
                    Defaults = defaults.Count == 0 || defaults[^1] is null ? [] : defaults.AsReadOnly(),
                    ParameterTypes = parameterTypes.Any(type => type is not null) ? parameterTypes.AsReadOnly() : [],
                    ReturnType = returnType,
                    NameSpan = name.Span,
                };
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
                using var scope = EnterScope();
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

            private Expression ParseExpression()
            {
                return ParseLogicalOr();
            }

            private Expression ParseLogicalOr()
            {
                var expression = ParseLogicalXor();

                while (Match(TokenKind.OrOr))
                {
                    var operatorToken = Previous;
                    var right = ParseLogicalXor();
                    expression = new BinaryExpression(
                        expression,
                        OperatorName(operatorToken),
                        right,
                        operatorToken.Span);
                }

                return expression;
            }

            private Expression ParseLogicalXor()
            {
                var expression = ParseLogicalAnd();

                while (Match(TokenKind.Xor))
                {
                    var operatorToken = Previous;
                    var right = ParseLogicalAnd();
                    expression = new BinaryExpression(
                        expression,
                        operatorToken.Lexeme,
                        right,
                        operatorToken.Span);
                }

                return expression;
            }

            private Expression ParseLogicalAnd()
            {
                var expression = ParseEquality();

                while (Match(TokenKind.AndAnd))
                {
                    var operatorToken = Previous;
                    var right = ParseEquality();
                    expression = new BinaryExpression(
                        expression,
                        OperatorName(operatorToken),
                        right,
                        operatorToken.Span);
                }

                return expression;
            }

            private Expression ParseEquality()
            {
                var expression = ParseOrdered();

                while (Match(TokenKind.EqualEqual, TokenKind.BangEqual))
                {
                    var operatorToken = Previous;
                    var right = ParseOrdered();
                    expression = new BinaryExpression(
                        expression,
                        operatorToken.Lexeme,
                        right,
                        operatorToken.Span);
                }

                return expression;
            }

            private Expression ParseOrdered()
            {
                var expression = ParseAddition();

                while (Match(
                    TokenKind.Less,
                    TokenKind.LessEqual,
                    TokenKind.Greater,
                    TokenKind.GreaterEqual))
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

                while (Match(TokenKind.Star, TokenKind.Slash, TokenKind.Percent))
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
                if (!Match(TokenKind.Plus, TokenKind.Minus, TokenKind.Bang))
                {
                    return ParsePostfix();
                }

                var operatorToken = Previous;
                EnterNesting(operatorToken.Span);
                try
                {
                    return new UnaryExpression(
                        OperatorName(operatorToken),
                        ParseUnary(),
                        operatorToken.Span);
                }
                finally
                {
                    ExitNesting();
                }
            }

            private static string OperatorName(Token token) => token.Kind switch
            {
                TokenKind.OrOr when token.Lexeme != "||" => "or",
                TokenKind.AndAnd when token.Lexeme != "&&" => "and",
                TokenKind.Bang when token.Lexeme != "!" => "not",
                _ => token.Lexeme
            };

            private Expression ParsePostfix()
            {
                var expression = ParsePrimary();

                while (true)
                {
                    if (Match(TokenKind.LeftBracket))
                    {
                        var openingBracket = Previous;
                        EnterNesting(openingBracket.Span);
                        try
                        {
                            var index = ParseExpression();
                            Expect(TokenKind.RightBracket, "Expected ']' after the index expression.");
                            expression = new IndexExpression(
                                expression,
                                index,
                                openingBracket.Span);
                        }
                        finally
                        {
                            ExitNesting();
                        }

                        continue;
                    }

                    if (Match(TokenKind.Dot))
                    {
                        var member = Expect(
                            TokenKind.Identifier,
                            "Expected a member name after '.'.");
                        if (Match(TokenKind.LeftParenthesis))
                        {
                            expression = new MemberCallExpression(
                                expression,
                                member.Lexeme,
                                ParseArguments(Previous.Span, out var names),
                                member.Span) { ArgumentNames = names };
                        }
                        else if (expression is NameExpression owner && _enums.TryGetValue(owner.Name, out var members))
                        {
                            if (!members.TryGetValue(member.Lexeme, out decimal ordinal))
                                throw Error(member, $"Unknown member '{owner.Name}.{member.Lexeme}'.");
                            expression = new LiteralExpression(ordinal, member.Span) { EnumName = owner.Name };
                        }
                        else
                        {
                            expression = new MemberExpression(
                                expression,
                                member.Lexeme,
                                member.Span);
                        }

                        continue;
                    }

                    return expression;
                }
            }

            private Expression ParsePrimary()
            {
                if (Match(TokenKind.InterpolationStart, TokenKind.InterpolatedString))
                    return ParseInterpolation(Previous);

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

                if (Match(TokenKind.Null))
                {
                    return new LiteralExpression(null, Previous.Span);
                }

                if (Match(TokenKind.Identifier))
                {
                    var name = Previous;
                    if (!Match(TokenKind.LeftParenthesis))
                    {
                        return new NameExpression(ResolveVariable(name.Lexeme), name.Span);
                    }

                    return new CallExpression(
                        name.Lexeme,
                        ParseArguments(Previous.Span, out var names),
                        name.Span) { ArgumentNames = names };
                }

                if (Match(TokenKind.LeftBracket))
                {
                    var openingBracket = Previous;
                    EnterNesting(openingBracket.Span);
                    try
                    {
                        var elements = new List<Expression>();
                        if (!Check(TokenKind.RightBracket))
                        {
                            do
                            {
                                elements.Add(ParseExpression());
                            }
                            while (Match(TokenKind.Comma));
                        }

                        Expect(TokenKind.RightBracket, "Expected ']' after array elements.");
                        return new ArrayExpression(elements.AsReadOnly(), openingBracket.Span);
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

            private IReadOnlyList<Expression> ParseArguments(SourceSpan openingSpan, out IReadOnlyList<string?> names)
            {
                EnterNesting(openingSpan);
                try
                {
                    var arguments = new List<Expression>();
                    List<string?>? labels = null;
                    if (!Check(TokenKind.RightParenthesis))
                    {
                        do
                        {
                            if (Check(TokenKind.Identifier) && Peek(1).Kind == TokenKind.Colon)
                            {
                                Token label = Current;
                                _index += 2;
                                labels ??= new List<string?>(new string?[arguments.Count]);
                                if (labels.Contains(label.Lexeme))
                                    throw Error(label, $"Duplicate argument '{label.Lexeme}'.");
                                labels.Add(label.Lexeme);
                            }
                            else if (labels is not null)
                                throw Error(Current, "A positional argument cannot follow a named argument.");
                            arguments.Add(ParseExpression());
                        }
                        while (Match(TokenKind.Comma));
                    }

                    Expect(TokenKind.RightParenthesis, "Expected ')' after function arguments.");
                    names = labels is null ? [] : labels.AsReadOnly();
                    return arguments.AsReadOnly();
                }
                finally
                {
                    ExitNesting();
                }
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
