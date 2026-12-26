namespace AdocNet.Ast;

public enum ListKind
{
    Unordered,
    Ordered,

    /// <summary>
    /// The entries of a callout list (<c>&lt;1&gt; text</c>) that stands apart from its listing or holds blocks.
    /// One right below a listing is in <see cref="DelimitedBlockNode.Callouts"/> instead.
    /// </summary>
    Callout,
}
