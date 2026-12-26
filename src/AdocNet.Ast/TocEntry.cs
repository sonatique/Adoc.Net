namespace AdocNet.Ast;

public sealed class TocEntry
{
    public required int Level { get; init; }
    public required string Id { get; init; }
    public required string Title { get; init; }
    /// <summary>The title with its formatting; empty when built without a parser.</summary>
    public IReadOnlyList<InlineNode> TitleInlines { get; init; } = [];
    public IReadOnlyList<TocEntry> Children { get; init; } = [];

    /// <summary>The section; null when built without a parser.</summary>
    internal SectionNode? Section { get; init; }
}
