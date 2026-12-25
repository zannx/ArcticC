namespace ArcticC.Syntax;

public static partial class Parser
{
    private sealed partial class ParserState
    {
        private bool _slovenian;
        private readonly Dictionary<string, Dictionary<string, decimal>> _enums = new(StringComparer.Ordinal);
        private readonly Stack<Dictionary<string, string>> _bindings = new([new(StringComparer.Ordinal)]);

        private bool IsDeclaration(string keyword, string translation) =>
            Check(TokenKind.Identifier) && Peek(1).Kind == TokenKind.Identifier &&
            (Current.Lexeme == keyword || (_slovenian && Current.Lexeme == translation));

        // Only explicit locals create lexical bindings. Ordinary assignments keep
        // their nearest-owner behavior, including writes through closures.
        private readonly struct LexicalScope(Stack<Dictionary<string, string>> scopes) : IDisposable
        {
            public void Dispose() => scopes.Pop();
        }

        private LexicalScope EnterScope()
        {
            _bindings.Push(new(StringComparer.Ordinal));
            return new(_bindings);
        }

        private string ResolveVariable(string name)
        {
            foreach (var scope in _bindings)
                if (scope.TryGetValue(name, out string? binding))
                    return binding;
            return name;
        }

        // '$' is not a source identifier character. Include the module so that
        // unaliased imports can declare a local at the same line and column.
        private static string PrivateName(string name, SourceSpan span) =>
            $"{name}${span.Line}_{span.Column}@{span.FilePath}";

        private string BindLocal(Token token)
        {
            string binding = PrivateName(token.Lexeme, token.Span);
            if (!_bindings.Peek().TryAdd(token.Lexeme, binding))
                throw Error(token, $"Duplicate local '{token.Lexeme}'.");
            return binding;
        }

        private AssignmentStatement ParseLocal(bool requireSemicolon)
        {
            _index++; // contextual 'local'
            Token name = Expect(TokenKind.Identifier, "Expected a local variable name.");
            TypeAnnotation? type = ParseAnnotation();
            Expect(TokenKind.Equal, "A local declaration requires an initializer.");
            Expression value = ParseExpression();
            if (requireSemicolon)
                Expect(TokenKind.Semicolon, "Expected ';' after a local declaration.");
            return new AssignmentStatement(BindLocal(name), value, name.Span) { DeclaredType = type };
        }

        private TypeAnnotation? ParseAnnotation()
        {
            if (!Match(TokenKind.Colon))
                return null;
            Token name = Expect(TokenKind.Identifier, "Expected a type name after ':'.");
            if (Match(TokenKind.Dot))
            {
                Token member = Expect(TokenKind.Identifier, "Expected a type name after '.'.");
                return new TypeAnnotation(member.Lexeme, member.Span) { Module = name.Lexeme };
            }

            // These names remain ordinary identifiers outside a type annotation.
            string? builtin = name.Lexeme switch
            {
                "number" or "string" or "bool" or "char" or "array" or "list" or "dict" or "any" or "void" => name.Lexeme,
                "boolean" => "bool",
                "character" => "char",
                "dictionary" => "dict",
                "število" when _slovenian => "number",
                "niz" when _slovenian => "string",
                "logično" when _slovenian => "bool",
                "znak" when _slovenian => "char",
                "polje" when _slovenian => "array",
                "seznam" when _slovenian => "list",
                "slovar" when _slovenian => "dict",
                "karkoli" when _slovenian => "any",
                "brez" when _slovenian => "void",
                _ => null
            };
            return new TypeAnnotation(name.Lexeme, name.Span) { Builtin = builtin };
        }

        private Statement ParseElementLoop(Token keyword)
        {
            Token item = Current;
            _index += 2; // name and colon
            Expression source = ParseExpression();
            Expect(TokenKind.RightParenthesis, "Expected ')' after the collection.");
            string element = BindLocal(item);
            BlockStatement body;
            _loopDepth++;
            try
            {
                body = ParseRequiredBlock("Expected '{' after the collection.");
            }
            finally
            {
                _loopDepth--;
            }

            SourceSpan span = keyword.Span;
            var sequence = new NameExpression(PrivateName("$sequence", span), span);
            var index = new NameExpression(PrivateName("$index", span), span);
            var length = new CallExpression("$count", [sequence], source.Span);
            var read = new IndexExpression(sequence, index, item.Span);
            var loop = new ForStatement(
                new AssignmentStatement(index.Name, new LiteralExpression(0m, span), span),
                new BinaryExpression(index, "<", length, span),
                new AssignmentStatement(index.Name,
                    new BinaryExpression(index, "+", new LiteralExpression(1m, span), span), span),
                new BlockStatement([new AssignmentStatement(element, read, item.Span), .. body.Statements], body.Span),
                span);
            return new BlockStatement([new AssignmentStatement(sequence.Name, source, span), loop], span)
                { IsElementLoop = true };
        }

        private LiteralExpression ParseDefault()
        {
            Expression value = ParseExpression();
            return value switch
            {
                LiteralExpression literal => literal,
                UnaryExpression { Operator: "-" or "+", Operand: LiteralExpression { Value: decimal number } } sign =>
                    new LiteralExpression(sign.Operator == "-" ? -number : number, value.Span),
                _ => throw new LanguageException(value.Span, "Parameter defaults must be literals or enum members.")
            };
        }

        private void ParseEnum()
        {
            _index++;
            Token name = Expect(TokenKind.Identifier, "Expected an enum name.");
            var members = new Dictionary<string, decimal>(StringComparer.Ordinal);
            var values = new HashSet<decimal>();
            Expect(TokenKind.LeftBrace, "Expected '{' after the enum name.");
            decimal next = 0;
            do
            {
                Token member = Expect(TokenKind.Identifier, "Expected an enum member.");
                if (Match(TokenKind.Equal))
                {
                    if (ParseDefault().Value is not decimal number || decimal.Truncate(number) != number)
                        throw Error(member, "An enum value must be an integer.");
                    next = number;
                }
                if (next < int.MinValue || next > int.MaxValue)
                    throw Error(member, "An enum value must fit in a signed 32-bit integer.");
                if (!members.TryAdd(member.Lexeme, next))
                    throw Error(member, $"Duplicate enum member '{member.Lexeme}'.");
                if (!values.Add(next))
                    throw Error(member, $"Duplicate enum value '{next}'.");
                next++;
            }
            while ((Match(TokenKind.Comma) || Match(TokenKind.Semicolon)) && !Check(TokenKind.RightBrace));
            Expect(TokenKind.RightBrace, "Expected '}' after the enum members.");
            if (!_enums.TryAdd(name.Lexeme, members))
                throw Error(name, $"Duplicate enum '{name.Lexeme}'.");
        }

        private void CheckEnumCases(Expression value, List<SwitchArm> arms, bool hasDefault, SourceSpan span)
        {
            string? name = (value as LiteralExpression)?.EnumName;
            foreach (var arm in arms)
            {
                if (arm.Label is not LiteralExpression { EnumName: string label })
                    continue;
                name ??= label;
                if (name != label)
                    throw new LanguageException(arm.Span, $"Cannot mix enum '{label}' with '{name}' in a switch.");
            }
            if (name is null)
                return;
            var covered = new HashSet<decimal>();
            foreach (var arm in arms)
                if (arm.Label is LiteralExpression { Value: decimal ordinal } && !covered.Add(ordinal))
                    throw new LanguageException(arm.Span, $"Duplicate case for enum '{name}'.");
            if (hasDefault)
                return;
            var missing = _enums[name].Where(pair => !covered.Contains(pair.Value))
                .Select(pair => $"{name}.{pair.Key}").ToArray();
            if (missing.Length != 0)
                throw new LanguageException(span, $"Missing enum cases {string.Join(", ", missing)}. Add the cases or a default arm.");
        }

        private Expression ParseInterpolation(Token part)
        {
            static string Text(Token token)
            {
                // Both quotes and braces delimit the text segments.
                if (token.Kind is TokenKind.InterpolatedString or TokenKind.InterpolationStart)
                    token = token with { Lexeme = token.Lexeme[1..] };
                return DecodeQuotedLiteral(token).Replace("{{", "{").Replace("}}", "}");
            }

            Expression result = new LiteralExpression(Text(part), part.Span);
            if (part.Kind == TokenKind.InterpolatedString)
                return result;
            EnterNesting(part.Span);
            try
            {
                do
                {
                    Expression embedded = ParseExpression();
                    result = new BinaryExpression(result, "+", embedded, embedded.Span) { IsInterpolation = true };
                    if (!Match(TokenKind.InterpolationMiddle, TokenKind.InterpolationEnd))
                        throw Error(Current, "Expected '}' after the interpolation expression.");
                    part = Previous;
                    string suffix = Text(part);
                    if (suffix.Length != 0)
                        result = new BinaryExpression(result, "+", new LiteralExpression(suffix, part.Span), part.Span);
                }
                while (part.Kind == TokenKind.InterpolationMiddle);
                return result;
            }
            finally
            {
                ExitNesting();
            }
        }
    }
}
