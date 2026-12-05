using ArcticC.Projects;
using ArcticC.Syntax;

namespace ArcticC.Runtime;

public sealed partial class Interpreter
{
    private ArrayValue CallStandardDiff(string operation, object?[] args, SourceSpan span)
    {
        if (operation != "diff.lines")
            throw new LanguageException(span, $"Unknown standard library operation '{operation}'.");

        StandardArity(operation, args, 2, span);
        string before = StandardString(args[0], operation, span);
        string after = StandardString(args[1], operation, span);
        try
        {
            IReadOnlyList<LineDiffRow> rows = LineDiff.Compare(before, after, executionCancellation);
            var values = new object?[rows.Count];
            for (int index = 0; index < rows.Count; index++)
            {
                executionCancellation.ThrowIfCancellationRequested();
                LineDiffRow row = rows[index];
                values[index] = new ArrayValue([row.Kind, (decimal?)row.OldLine, (decimal?)row.NewLine, row.Text]);
            }
            return new ArrayValue(values);
        }
        catch (ArgumentException exception)
        {
            throw new LanguageException(span, exception.Message);
        }
    }
}
