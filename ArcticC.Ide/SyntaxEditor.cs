using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using ArcticC.Syntax;

namespace ArcticC.Ide;

internal sealed class SyntaxEditor : RichTextBox
{
    private const int WmPaint = 0x000F;
    private const int EmGetOleInterface = 0x043C;
    private const int EmGetModify = 0x00B8;
    private const int EmSetModify = 0x00B9;
    private const int EmReplaceSelection = 0x00C2;
    private const int EmGetLineCount = 0x00BA;
    private const int EmGetFirstVisibleLine = 0x00CE;
    private const int EmPosFromChar = 0x00D6;
    private const int EmSetEventMask = 0x0445;
    private const int TomSuspend = -9999995;
    private const int TomResume = -9999994;
    private const int TomNoUnderline = 0;
    private const int TomWaveUnderline = 8;

    // The RichEdit TOM interfaces derive from IDispatch, which has seven slots.
    // These indexes are the methods in the Windows SDK's tom.h vtables.
    private const int DocumentFreeze = 18;
    private const int DocumentUnfreeze = 19;
    private const int DocumentUndo = 22;
    private const int DocumentRange = 24;
    private const int RangeGetFont = 18;
    private const int FontSetForeColor = 25;
    private const int FontSetUnderline = 59;

    private static readonly Guid TextDocumentId = new("8CC497C0-A1DF-11CE-8098-00AA0047BE5D");
    private readonly Font _codeFont = new("Consolas", 12f);
    private bool markupMode;
    private (int Start, int Length) _diagnosticRange;

    internal SyntaxEditor()
    {
        BackColor = Color.FromArgb(0x10, 0x17, 0x22);
        ForeColor = Color.FromArgb(0xDC, 0xE7, 0xF5);
        Font = _codeFont;
        BorderStyle = BorderStyle.None;
        DetectUrls = false;
        WordWrap = false;
        AcceptsTab = true;
        ScrollBars = RichTextBoxScrollBars.Both;
    }

    internal event EventHandler? ViewportPainted;

    internal int LineCount => Math.Max(1, (int)SendMessage(Handle, EmGetLineCount, 0, 0));

    internal int FirstVisibleLine => (int)SendMessage(Handle, EmGetFirstVisibleLine, 0, 0);

    internal int? GetLineTop(int line)
    {
        int index = GetFirstCharIndexFromLine(line);
        if (index < 0)
            return null;

        // The managed position lookup reads the entire editor text before sending this message.
        Point position = new(0, int.MinValue);
        SendMessage(Handle, EmPosFromChar, ref position, index);
        return position.Y == int.MinValue ? null : position.Y;
    }

    internal void SetDiagnosticRange(int start, int length)
    {
        var next = length == 0 ? (Start: 0, Length: 0) : (Start: start, Length: length);
        if (_diagnosticRange == next)
            return;

        _diagnosticRange = next;
        ApplyHighlighting();
    }

    internal void SetMarkupMode(bool value)
    {
        if (markupMode == value)
            return;
        markupMode = value;
        _diagnosticRange = default;
        ApplyHighlighting();
    }

    internal void ApplySourceEdit(string updatedSource)
    {
        string previous = Text;
        if (string.Equals(previous, updatedSource, StringComparison.Ordinal))
            return;

        int start = 0;
        while (start < previous.Length && start < updatedSource.Length && previous[start] == updatedSource[start])
            start++;
        if (SplitsSurrogatePair(previous, start) || SplitsSurrogatePair(updatedSource, start))
            start--;

        int beforeEnd = previous.Length;
        int afterEnd = updatedSource.Length;
        while (beforeEnd > start && afterEnd > start && previous[beforeEnd - 1] == updatedSource[afterEnd - 1])
        {
            beforeEnd--;
            afterEnd--;
        }
        if (SplitsSurrogatePair(previous, beforeEnd) || SplitsSurrogatePair(updatedSource, afterEnd))
        {
            beforeEnd++;
            afterEnd++;
        }

        Select(start, beforeEnd - start);
        // Rich Edit can undo the designer edit without resetting the rest of the text buffer.
        nint replacement = Marshal.StringToHGlobalUni(updatedSource[start..afterEnd]);
        try { SendMessage(Handle, EmReplaceSelection, 1, replacement); }
        finally { Marshal.FreeHGlobal(replacement); }
    }

    private static bool SplitsSurrogatePair(string text, int offset) => offset > 0 && offset < text.Length &&
        char.IsSurrogatePair(text[offset - 1], text[offset]);

    internal void ApplyHighlighting()
    {
        if (!IsHandleCreated || IsDisposed)
            return;

        string source = Text;
        if (source.Length == 0)
            return;

        IEnumerable<HighlightSpan> spans = markupMode ? HighlightMarkup(source) : Lexer.Highlight(source);
        nint window = Handle;
        nint document = GetTextDocument(window);
        if (document == 0)
            return;

        try
        {
            // Formatting a range leaves the selection, caret and scroll position alone.
            ChangeUndo undo = GetMethod<ChangeUndo>(document, DocumentUndo);
            if (undo(document, TomSuspend, 0) < 0)
                return;

            nint modified = SendMessage(window, EmGetModify, 0, 0);
            nint eventMask = SendMessage(window, EmSetEventMask, 0, 0);
            bool frozen = false;
            try
            {
                frozen = GetMethod<ChangeFreezeCount>(document, DocumentFreeze)(document, out _) >= 0;
                CreateRange range = GetMethod<CreateRange>(document, DocumentRange);
                SetRangeStyle(document, range, 0, source.Length, ForeColor, TomNoUnderline);
                foreach (HighlightSpan span in spans)
                    SetRangeStyle(document, range, span.Start, span.Start + span.Length, ColorFor(span.Kind));

                (int start, int length) = _diagnosticRange;
                if (start >= 0 && length > 0 && start <= source.Length - length)
                    SetRangeStyle(document, range, start, start + length, ColorFor(HighlightKind.Invalid), TomWaveUnderline);
            }
            finally
            {
                SendMessage(window, EmSetModify, modified, 0);
                SendMessage(window, EmSetEventMask, 0, eventMask);
                undo(document, TomResume, 0);
                if (frozen)
                    GetMethod<ChangeFreezeCount>(document, DocumentUnfreeze)(document, out _);
            }
        }
        finally
        {
            Marshal.Release(document);
        }
    }

    private static readonly Regex MarkupTokens = new("""(?<comment><!--[\s\S]*?(?:-->|$))|(?<value>"[^"]*"|'[^']*')|(?<tag></?[A-Za-z][\w.-]*)|(?<attribute>[A-Za-z][\w.-]*\s*=)|/?>""",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static IEnumerable<HighlightSpan> HighlightMarkup(string source)
    {
        foreach (Match token in MarkupTokens.Matches(source))
        {
            HighlightKind kind = token.Groups["comment"].Success ? HighlightKind.Comment :
                token.Groups["value"].Success ? HighlightKind.String :
                token.Groups["tag"].Success ? HighlightKind.Keyword :
                token.Groups["attribute"].Success ? HighlightKind.Directive : HighlightKind.Punctuation;
            yield return new HighlightSpan(token.Index, token.Length, kind);
        }
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.V) || keyData == (Keys.Shift | Keys.Insert))
        {
            DataFormats.Format format = DataFormats.GetFormat(DataFormats.UnicodeText);
            if (!ReadOnly && CanPaste(format))
                Paste(format);
            return true;
        }

        return base.ProcessCmdKey(ref message, keyData);
    }

    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if (message.Msg == WmPaint)
            ViewportPainted?.Invoke(this, EventArgs.Empty);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            _codeFont.Dispose();
    }

    private static nint GetTextDocument(nint window)
    {
        nint richEdit = 0;
        SendMessage(window, EmGetOleInterface, 0, ref richEdit);
        if (richEdit == 0)
            return 0;

        try
        {
            Guid id = TextDocumentId;
            return Marshal.QueryInterface(richEdit, in id, out nint document) >= 0 ? document : 0;
        }
        finally
        {
            Marshal.Release(richEdit);
        }
    }

    private static void SetRangeStyle(nint document, CreateRange createRange, int start, int end, Color color, int? underline = null)
    {
        if (createRange(document, start, end, out nint range) < 0 || range == 0)
            return;

        try
        {
            if (GetMethod<GetRangeFont>(range, RangeGetFont)(range, out nint font) < 0 || font == 0)
                return;

            try
            {
                GetMethod<SetFontProperty>(font, FontSetForeColor)(font, ColorTranslator.ToWin32(color));
                if (underline is int style)
                    GetMethod<SetFontProperty>(font, FontSetUnderline)(font, style);
            }
            finally
            {
                Marshal.Release(font);
            }
        }
        finally
        {
            Marshal.Release(range);
        }
    }

    private Color ColorFor(HighlightKind kind) => kind switch
    {
        HighlightKind.Keyword => Color.FromArgb(0x8C, 0xBB, 0xFF),
        HighlightKind.Directive => Color.FromArgb(0xF2, 0xD5, 0x8A),
        HighlightKind.String => Color.FromArgb(0x85, 0xDB, 0xC1),
        HighlightKind.Number => Color.FromArgb(0xF0, 0xBD, 0x7B),
        HighlightKind.Comment => Color.FromArgb(0x84, 0x99, 0xB2),
        HighlightKind.Operator => Color.FromArgb(0xD1, 0xA8, 0xF0),
        HighlightKind.Punctuation => Color.FromArgb(0x9C, 0xB3, 0xCF),
        HighlightKind.Invalid => Color.FromArgb(0xFF, 0x9B, 0xA0),
        _ => ForeColor,
    };

    private static T GetMethod<T>(nint instance, int slot) where T : Delegate
    {
        nint vtable = Marshal.ReadIntPtr(instance);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vtable, slot * IntPtr.Size));
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, ref nint lParam);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, ref Point wParam, nint lParam);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ChangeUndo(nint self, int count, nint actualCount);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ChangeFreezeCount(nint self, out int count);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateRange(nint self, int start, int end, out nint range);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetRangeFont(nint self, out nint font);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetFontProperty(nint self, int value);
}
