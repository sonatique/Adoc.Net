namespace AdocNet.Ast;

/// <summary>
/// The texts that references without a text of their own show, as Asciidoctor finds them: the reftext of a
/// block or an anchor, else the title of the block. As written, with their marks.
/// </summary>
internal sealed class ReferenceTexts
{
    private readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _ids = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _idsIgnoringCase = new(StringComparer.OrdinalIgnoreCase);

    public ReferenceTexts()
    {
    }

    public ReferenceTexts(AstNode root) => Collect(root);

    /// <summary>The text for the id, or null when its target has none or does not exist.</summary>
    public string? For(string id) => _texts.TryGetValue(id, out var text) ? text : null;

    /// <summary>
    /// The id a reference names, itself or by its text (<c>&lt;&lt;Section Title&gt;&gt;</c>). A text has a space
    /// or an upper case letter in it.
    /// </summary>
    public string Resolve(string target)
    {
        if (_texts.ContainsKey(target) || !target.Any(c => c == ' ' || char.IsUpper(c))) return target;
        return _ids.TryGetValue(target, out var id) || _idsIgnoringCase.TryGetValue(target, out id) ? id : target;
    }

    private void Collect(AstNode node)
    {
        if (node is BlockNode { Id: { } id } block)
            Add(id, block.Reftext ?? Title(block));

        switch (node)
        {
            case ParagraphNode or AdmonitionNode:
                AddAnchors(node);
                break;
            case ListItemNode item:
                AddFirst(item.Inlines);
                break;
            case TableCellNode cell:
                AddFirst(cell.Inlines);
                break;
            case DescriptionItemNode item:
                for (int i = 0; i < item.Terms.Count; i++)
                    AddTerm(item.Terms[i], i == 0 ? item.TermInlines : item.AllTermInlines?[i]);
                break;
        }

        foreach (var child in node.Children)
            Collect(child);
    }

    private void Add(string id, string? text)
    {
        if (string.IsNullOrEmpty(text) || _texts.ContainsKey(id)) return;
        _texts.Add(id, text!);
        if (!_ids.ContainsKey(text!)) _ids.Add(text!, id);
        if (!_idsIgnoringCase.ContainsKey(text!)) _idsIgnoringCase.Add(text!, id);
    }

    /// <summary>In a paragraph an anchor counts wherever it stands, also in formatted text.</summary>
    private void AddAnchors(AstNode node)
    {
        foreach (var inline in node.StructuralInlines)
        {
            if (inline is InlineAnchorNode anchor) Add(anchor.Id, anchor.Reftext);
            else AddAnchors(inline);
        }
    }

    /// <summary>In a list item or a table cell only an anchor at the start counts.</summary>
    private void AddFirst(IReadOnlyList<InlineNode> inlines)
    {
        if (inlines.Count > 0 && inlines[0] is InlineAnchorNode anchor) Add(anchor.Id, anchor.Reftext);
    }

    /// <summary>The anchor before a term without a text of its own stands for the term.</summary>
    private void AddTerm(string term, IReadOnlyList<InlineNode>? inlines)
    {
        if (inlines is { Count: > 0 } && inlines[0] is InlineAnchorNode anchor)
            Add(anchor.Id, anchor.Reftext ?? term.Substring(term.IndexOf("]", StringComparison.Ordinal) + 1).TrimStart(']', ' '));
    }

    private static string? Title(BlockNode block) => block switch
    {
        SectionNode section => section.Title,
        DelimitedBlockNode delimited => delimited.Title,
        ParagraphNode paragraph => paragraph.Title,
        TableNode table => table.Title,
        BlockImageNode image => image.Title,
        ListNode list => list.Title,
        DescriptionListNode list => list.Title,
        AdmonitionNode admonition => admonition.Title,
        StemBlockNode stem => stem.Title,
        _ => null,
    };
}
