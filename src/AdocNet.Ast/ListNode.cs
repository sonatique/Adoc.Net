namespace AdocNet.Ast;

/// <summary>
/// An unordered or ordered list block.
/// Direct children are <see cref="ListItemNode"/> instances.
/// </summary>
public sealed class ListNode : BlockNode
{
    public override AstNodeKind Kind => AstNodeKind.List;

    public required ListKind ListKind { get; init; }

    public int? Start { get; init; }

    /// <summary>Whether the numbers of an ordered list count down (<c>[%reversed]</c>).</summary>
    public bool IsReversed { get; init; }

    /// <summary>
    /// The style of the list, such as <c>square</c> or <c>loweralpha</c>. The entries of a <c>bibliography</c>
    /// begin with an <see cref="InlineAnchorNode"/> and the text of their label.
    /// </summary>
    public string? ListStyle { get; init; }

    /// <summary>The block title (<c>.Title</c>), or null.</summary>
    public string? Title { get; init; }

    public override IEnumerable<KeyValuePair<string, string>> GetProperties()
    {
        yield return new("ListKind", ListKind.ToString());
        if (Start is not null)
            yield return new("Start", Start.Value.ToString());
        if (IsReversed)
            yield return new("IsReversed", "true");
        if (ListStyle is not null)
            yield return new("ListStyle", ListStyle);
        if (Title is not null)
            yield return new("Title", Title);
    }
}
