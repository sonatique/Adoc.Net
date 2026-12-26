namespace AdocNet.Ast;

/// <summary>
/// A single cell in a table row. Holds raw text and inline-parsed content.
/// </summary>
public sealed class TableCellNode : AstNode
{
    public override AstNodeKind Kind => AstNodeKind.TableCell;

    public required string Text { get; init; }

    public IReadOnlyList<InlineNode> Inlines { get; init; } = [];

    /// <summary>Number of columns this cell spans (default 1).</summary>
    public int ColSpan { get; init; } = 1;

    /// <summary>Number of rows this cell spans (default 1).</summary>
    public int RowSpan { get; init; } = 1;

    /// <summary>Per-cell alignment override, or null to inherit from column spec.</summary>
    public TableAlignment? Alignment { get; init; }

    /// <summary>Per-cell vertical alignment override, or null to inherit from column spec.</summary>
    public TableVerticalAlignment? VerticalAlignment { get; init; }

    /// <summary>Cell content style (e.g. emphasis, header, monospace). Default means no special style.</summary>
    public TableCellStyle ContentStyle { get; init; } = TableCellStyle.Default;

    /// <summary>
    /// The inline content, one list for each paragraph: a blank line in the text of a cell starts a new one, except in a literal cell.
    /// In a cell with a style, a paragraph is one node of that style.
    /// </summary>
    internal IReadOnlyList<IReadOnlyList<InlineNode>> Paragraphs() => ContentStyle switch
    {
        TableCellStyle.Emphasis => SplitParagraphs().Select(p => (IReadOnlyList<InlineNode>)[new EmphasisInlineNode { Children = p }]).ToList(),
        TableCellStyle.Monospace => SplitParagraphs().Select(p => (IReadOnlyList<InlineNode>)[new MonospaceInlineNode { Children = p }]).ToList(),
        TableCellStyle.Strong => SplitParagraphs().Select(p => (IReadOnlyList<InlineNode>)[new StrongInlineNode { Children = p }]).ToList(),
        _ => SplitParagraphs(),
    };

    private IReadOnlyList<IReadOnlyList<InlineNode>> SplitParagraphs()
    {
        if (Inlines.Count == 0)
        {
            // A parsed AsciiDoc cell has blocks, or else nothing to show: a comment, a title without a block.
            bool nothing = Text.Length == 0 || ContentStyle == TableCellStyle.AsciiDoc && !Source.Equals(default(SourceRange));
            return nothing ? [] : [[new TextInlineNode { Value = Text }]];
        }
        if (ContentStyle == TableCellStyle.Literal) return [Inlines];
        var paragraphs = new List<IReadOnlyList<InlineNode>>();
        var current = new List<InlineNode>();
        foreach (var inline in Inlines)
        {
            var value = (inline as TextInlineNode)?.Value ?? "";
            // A hard line break has the line end before the text in it.
            if (value.StartsWith("\n", StringComparison.Ordinal) && current.Count > 0 && current[^1] is HardBreakInlineNode) value = "\n" + value;
            if (!value.Contains("\n\n"))
            {
                current.Add(inline);
                continue;
            }
            for (int from = 0, blank; ; from = blank)
            {
                blank = value.IndexOf("\n\n", from, StringComparison.Ordinal);
                string part = value.Substring(from, (blank < 0 ? value.Length : blank) - from);
                if (part.Length > 0) current.Add(new TextInlineNode { Value = part });
                if (blank < 0) break;
                if (current.Count > 0) paragraphs.Add(current);
                current = [];
                while (blank < value.Length && value[blank] == '\n') blank++;
            }
        }
        if (current.Count > 0) paragraphs.Add(current);
        return paragraphs;
    }

    public override IEnumerable<KeyValuePair<string, string>> GetProperties()
    {
        yield return new("Text", Text);
        if (ColSpan > 1)
            yield return new("ColSpan", ColSpan.ToString());
        if (RowSpan > 1)
            yield return new("RowSpan", RowSpan.ToString());
        if (Alignment is not null)
            yield return new("Alignment", Alignment.Value.ToString());
        if (VerticalAlignment is not null)
            yield return new("VerticalAlignment", VerticalAlignment.Value.ToString());
        if (ContentStyle != TableCellStyle.Default)
            yield return new("ContentStyle", ContentStyle.ToString());
    }

    /// <inheritdoc />
    protected override IEnumerable<AstNode> GetStructuralInlines() => Inlines;
}
