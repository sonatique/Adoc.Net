namespace AdocNet.Ast;

/// <summary>
/// A delimited block: literal (....),  listing/source (----), example (====),
/// quote (____), or sidebar (****).
/// For verbatim blocks (Literal, Listing, Source) the raw text is in <see cref="Content"/>.
/// For structural blocks (Example, Quote, Sidebar), <see cref="Content"/> is null and
/// parsed child nodes are in <see cref="AstNode.Children"/>.
/// </summary>
public sealed class DelimitedBlockNode : BlockNode
{
    public override AstNodeKind Kind => AstNodeKind.DelimitedBlock;

    public required DelimitedBlockKind BlockKind { get; init; }

    /// <summary>Raw text content for Literal, Listing, and Source blocks. Null for Example blocks.</summary>
    public string? Content { get; init; }

    /// <summary>
    /// Parsed inline nodes of <see cref="Content"/> for a verse, and for a quote written as a paragraph
    /// (<c>[quote, Author]</c> over text without <c>____</c>). Empty for all other blocks.
    /// </summary>
    public IReadOnlyList<InlineNode> Inlines { get; init; } = [];

    /// <summary>Optional block title from a preceding <c>.Title</c> line.</summary>
    public string? Title { get; init; }

    /// <summary>Source language for Source blocks (e.g. "csharp"). Null for all other kinds.</summary>
    public string? Language { get; init; }

    /// <summary>Attribution for Quote blocks (e.g. "Werner Vogels"). Null for all other kinds.</summary>
    public string? Attribution { get; init; }

    /// <summary>Citation source for Quote blocks. Null when not specified.</summary>
    public string? CitationSource { get; init; }

    /// <summary>
    /// Optional block style such as <c>"abstract"</c>, set via <c>[abstract]</c>.
    /// </summary>
    public string? Style { get; init; }

    /// <summary>
    /// Whether this block was marked with <c>[%collapsible]</c>.
    /// When true, the HTML renderer wraps the block in &lt;details&gt;/&lt;summary&gt;.
    /// </summary>
    public bool IsCollapsible { get; init; }

    /// <summary>A collapsible block that is shown open, from <c>[%collapsible%open]</c>.</summary>
    public bool IsOpen { get; init; }

    /// <summary>Callout explanations associated with source/listing blocks. Null when no callouts present.</summary>
    public IReadOnlyList<CalloutEntry>? Callouts { get; init; }

    /// <summary>
    /// Line highlight specification from <c>[highlight="1,3,5-7"]</c> on source blocks.
    /// Raw string — parsed into line numbers by the renderer.
    /// </summary>
    public string? Highlight { get; init; }

    /// <summary>
    /// The content that output shows: as in Asciidoctor, without the blank lines at its start and its end. The node keeps
    /// them, since its lines are those of the source.
    /// </summary>
    internal string ShownContent => WithoutOuterBlankLines(Content ?? "", Callouts, out _);

    /// <summary>The callouts of each line of <see cref="ShownContent"/>, in their order.</summary>
    internal ILookup<int, CalloutEntry> CalloutsByLine()
    {
        WithoutOuterBlankLines(Content ?? "", Callouts, out int skipped);
        return (Callouts ?? []).Where(c => c.LineNumber >= 0).OrderBy(c => c.Order).ToLookup(c => c.LineNumber - skipped);
    }

    /// <summary>The text without its first and last lines that are blank and have no callout. A single line stays.</summary>
    internal static string WithoutOuterBlankLines(string text, IReadOnlyList<CalloutEntry>? callouts, out int skipped)
    {
        skipped = 0;
        if (text.IndexOf('\n') < 0) return text;
        int firstMarked = int.MaxValue, lastMarked = -1;
        foreach (var callout in callouts ?? [])
        {
            if (callout.LineNumber >= 0) firstMarked = Math.Min(firstMarked, callout.LineNumber);
            lastMarked = Math.Max(lastMarked, callout.LineNumber);
        }
        int start = 0, end = text.Length;
        for (int close; start < end; start = close + 1, skipped++)
        {
            close = text.IndexOf('\n', start);
            if (close < 0) close = end;
            if (!IsBlank(start, close) || skipped == firstMarked) break;
        }
        if (start >= end) return "";
        int last = lastMarked >= 0 ? text.Count(c => c == '\n') : 0;
        for (int open; ; end = open, last--)
        {
            open = text.LastIndexOf('\n', end - 1);
            if (open < start || !IsBlank(open + 1, end) || last == lastMarked) break;
        }
        return start == 0 && end == text.Length ? text : text[start..end];

        bool IsBlank(int from, int to)
        {
            while (from < to && char.IsWhiteSpace(text[from])) from++;
            return from == to;
        }
    }

    public override IEnumerable<KeyValuePair<string, string>> GetProperties()
    {
        yield return new("BlockKind", BlockKind.ToString());
        if (IsCollapsible)              yield return new("IsCollapsible", "true");
        if (IsOpen)                     yield return new("IsOpen", "true");
        if (Style is not null)          yield return new("Style", Style);
        if (Title is not null)          yield return new("Title", Title);
        if (Language is not null)       yield return new("Language", Language);
        if (Attribution is not null)    yield return new("Attribution", Attribution);
        if (CitationSource is not null) yield return new("CitationSource", CitationSource);
        if (Content is not null)        yield return new("Content", Content);
        if (Highlight is not null)      yield return new("Highlight", Highlight);
        if (Callouts is not null)
        {
            foreach (var c in Callouts)
                yield return new($"Callout[{c.Number}]", c.Text);
        }
    }
}
