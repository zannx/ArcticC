using ArcticC.Syntax;
using EditorToken = ArcticC.Syntax.Lexer.EditorToken;

namespace ArcticC.Tooling;

internal sealed record ModuleCompletionResult(
    int ReplacementStart,
    int ReplacementLength,
    IReadOnlyList<ModuleApiDeclaration> Members,
    string? Signature);

internal static class ModuleCompletion
{
    private static readonly ModuleCompletionResult Empty = new(0, 0, [], null);

    internal static ModuleCompletionResult Query(string source, int caret, string? sourcePath, bool includeMembers,
        Func<ImportStatement, IReadOnlyList<ModuleApiDeclaration>>? readImport = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (caret < 0 || caret > source.Length)
            return Empty;

        IReadOnlyList<EditorToken> scanned = Lexer.TokenizeForEditor(source, sourcePath);
        if (scanned.Any(token => ContainsProtectedCaret(token, caret)))
            return Empty;

        EditorToken[] tokens = scanned.Where(token => !token.IsComment).ToArray();
        MemberPrefix? prefix = includeMembers ? FindMemberPrefix(source, tokens, caret) : null;
        MemberCall[] calls = FindOpenCalls(tokens, caret).ToArray();
        if (prefix is null && calls.Length == 0)
            return Empty;

        Dictionary<string, ImportStatement> imports = FindImports(tokens);
        var declarationsByPath = new Dictionary<string, IReadOnlyList<ModuleApiDeclaration>>(StringComparer.Ordinal);

        IReadOnlyList<ModuleApiDeclaration> ReadAlias(string alias)
        {
            if (!imports.TryGetValue(alias, out ImportStatement? import))
                return [];
            if (!declarationsByPath.TryGetValue(import.Path, out IReadOnlyList<ModuleApiDeclaration>? declarations))
            {
                try
                {
                    declarations = readImport?.Invoke(import) ?? ModuleApi.ReadImport(import, sourcePath);
                }
                catch (Exception exception) when (exception is LanguageException or IOException or UnauthorizedAccessException)
                {
                    declarations = [];
                }

                declarationsByPath.Add(import.Path, declarations);
            }

            return declarations;
        }

        IReadOnlyList<ModuleApiDeclaration> members = [];
        int replacementStart = 0;
        int replacementLength = 0;
        if (prefix is { } memberPrefix)
        {
            members = ReadAlias(memberPrefix.Alias)
                .Where(declaration => declaration.Name.StartsWith(memberPrefix.Prefix, StringComparison.Ordinal))
                .ToArray();
            if (members.Count > 0)
            {
                replacementStart = memberPrefix.Start;
                replacementLength = memberPrefix.Length;
            }
        }

        string? signature = null;
        foreach (MemberCall call in calls)
        {
            ModuleApiDeclaration? declaration = ReadAlias(call.Alias)
                .FirstOrDefault(candidate => candidate.Name == call.Name);
            if (declaration is null)
                continue;

            signature = $"{call.Alias}.{declaration.CallSignature}";
            break;
        }

        return new ModuleCompletionResult(replacementStart, replacementLength, members, signature);
    }

    internal static bool ContainsProtectedCaret(EditorToken token, int caret) =>
        (token.IsComment || token.Kind is TokenKind.String or TokenKind.Character or
            TokenKind.InterpolatedString or TokenKind.InterpolationStart or
            TokenKind.InterpolationMiddle or TokenKind.InterpolationEnd) &&
        caret > token.Start &&
        (caret < token.End || (token.Unterminated && caret == token.End));

    private static MemberPrefix? FindMemberPrefix(string source, EditorToken[] tokens, int caret)
    {
        int next = 0;
        while (next < tokens.Length && tokens[next].Start < caret)
            next++;

        int previous = next - 1;
        if (next < tokens.Length && tokens[next].Start == caret && IsWord(tokens[next]) &&
            FindAlias(tokens, previous) is { } atStartAlias)
            return new MemberPrefix(atStartAlias, string.Empty, caret, tokens[next].End - caret);

        if (previous >= 0 && IsWord(tokens[previous]) && caret <= tokens[previous].End &&
            FindAlias(tokens, previous - 1) is { } prefixAlias)
        {
            EditorToken word = tokens[previous];
            return new MemberPrefix(prefixAlias, source[word.Start..caret], word.Start, word.End - word.Start);
        }

        return FindAlias(tokens, previous) is { } emptyPrefixAlias
            ? new MemberPrefix(emptyPrefixAlias, string.Empty, caret, 0)
            : null;
    }

    private static bool IsWord(EditorToken token) =>
        token.Token is { Lexeme.Length: > 0 } word &&
        (word.Lexeme[0] == '_' || char.IsLetter(word.Lexeme[0]));

    private static string? FindAlias(EditorToken[] tokens, int dot) =>
        dot > 0 && tokens[dot].Kind == TokenKind.Dot &&
        tokens[dot - 1].Token is { Kind: TokenKind.Identifier } alias &&
        (dot == 1 || tokens[dot - 2].Kind != TokenKind.Dot)
            ? alias.Lexeme
            : null;

    private static Dictionary<string, ImportStatement> FindImports(EditorToken[] tokens)
    {
        var imports = new Dictionary<string, ImportStatement>(StringComparer.Ordinal);
        var groups = new List<OpenGroup>();
        for (int index = 0; index < tokens.Length; index++)
        {
            if (groups.Count == 0 && (index == 0 || tokens[index - 1].Kind is
                TokenKind.LanguageDirective or TokenKind.Semicolon or TokenKind.RightBrace) &&
                ReadImport(tokens, index) is { Alias: { } alias } import)
            {
                imports.TryAdd(alias, import);
            }

            UpdateGroups(groups, tokens, index);
        }

        return imports;
    }

    private static ImportStatement? ReadImport(EditorToken[] tokens, int index)
    {
        if (tokens[index].Token is not { Kind: TokenKind.Import } start)
            return null;

        // Parse just this import even when the expression at the caret is incomplete.
        var declaration = new List<Token> { start };
        for (int i = index + 1; i < tokens.Length; i++)
        {
            if (tokens[i] is not { Token: { } token, Unterminated: false } ||
                token.Kind is not (TokenKind.Identifier or TokenKind.Dot or TokenKind.String or TokenKind.As or TokenKind.Semicolon))
                return null;
            declaration.Add(token);
            if (token.Kind != TokenKind.Semicolon)
                continue;
            declaration.Add(new Token(TokenKind.EndOfFile, string.Empty, token.Span));
            try { return (ImportStatement)Parser.Parse(declaration)[0]; }
            catch (LanguageException) { return null; }
        }
        return null;
    }

    private static IEnumerable<MemberCall> FindOpenCalls(EditorToken[] tokens, int caret)
    {
        var groups = new List<OpenGroup>();
        for (int index = 0; index < tokens.Length && tokens[index].End <= caret; index++)
            UpdateGroups(groups, tokens, index);

        for (int index = groups.Count - 1; index >= 0; index--)
        {
            if (groups[index].Call is { } call)
                yield return call;
        }
    }

    private static void UpdateGroups(List<OpenGroup> groups, EditorToken[] tokens, int index)
    {
        switch (tokens[index].Kind)
        {
            case TokenKind.LeftParenthesis:
                MemberCall? call = index >= 3 && FindAlias(tokens, index - 2) is { } alias &&
                    tokens[index - 1].Token is { Kind: TokenKind.Identifier } name
                    ? new MemberCall(alias, name.Lexeme)
                    : null;
                groups.Add(new OpenGroup(TokenKind.RightParenthesis, call));
                break;
            case TokenKind.LeftBracket:
                groups.Add(new OpenGroup(TokenKind.RightBracket, null));
                break;
            case TokenKind.LeftBrace:
                groups.Add(new OpenGroup(TokenKind.RightBrace, null));
                break;
            case TokenKind.RightParenthesis or TokenKind.RightBracket or TokenKind.RightBrace:
                int match = groups.FindLastIndex(group => group.ClosingToken == tokens[index].Kind);
                if (match >= 0)
                    groups.RemoveRange(match, groups.Count - match);
                break;
        }
    }

    private readonly record struct MemberPrefix(string Alias, string Prefix, int Start, int Length);
    private readonly record struct MemberCall(string Alias, string Name);
    private readonly record struct OpenGroup(TokenKind ClosingToken, MemberCall? Call);
}
