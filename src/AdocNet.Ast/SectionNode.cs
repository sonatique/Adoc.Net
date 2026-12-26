namespace AdocNet.Ast;

/// <summary>
/// A section with a heading level (1 = ==, 2 = ===, etc.) and title text.
/// <see cref="Title"/> holds the raw title string for backward-compatible access.
/// <see cref="TitleInlines"/> holds the parsed inline nodes of the title.
/// </summary>
public sealed class SectionNode : BlockNode
{
    public required int Level { get; init; }
    public required string Title { get; init; }

    /// <summary>
    /// When true, the heading is discrete: rendered visually but excluded from
    /// section hierarchy, TOC, and numbering.
    /// </summary>
    public bool IsDiscrete { get; init; }

    /// <summary>
    /// Whether the section has a number: the state of <c>:sectnums:</c> at its title, and in a
    /// special section such as a glossary only with <c>:sectnums: all</c>. When <c>null</c>, the
    /// renderer falls back to the document-level setting.
    /// </summary>
    public bool? SectnumsEnabled { get; init; }

    /// <summary>Parsed inline nodes of the section title. Empty when set directly in tests.</summary>
    public IReadOnlyList<InlineNode> TitleInlines { get; init; } = [];

    /// <summary>
    /// Source position of the first character of the title, past the heading marker.
    /// <see cref="SourcePosition.None"/> when it follows from the AsciiDoc marker
    /// (<see cref="Level"/> + 1 equals signs and a space).
    /// </summary>
    public SourcePosition TitleStart { get; set; } = SourcePosition.None;

    /// <summary>
    /// Optional section style for book doctype. Values: "appendix", "glossary",
    /// "colophon", "dedication", "preface", "bibliography", or null for normal sections.
    /// </summary>
    public string? Style { get; init; }

    public override AstNodeKind Kind => AstNodeKind.Section;

    public override IEnumerable<KeyValuePair<string, string>> GetProperties()
    {
        yield return new("Level", Level.ToString());
        yield return new("Title", Title);
        if (Style is not null) yield return new("Style", Style);
    }

    /// <summary>
    /// How many blocks before the first chapter of a book part form its introduction, which has a wrapper
    /// of its own; none when the document has written it, as a <c>[partintro]</c> block.
    /// </summary>
    internal int PartIntroLength
        => Level > 0 || Children.Count > 0 && Children[0] is DelimitedBlockNode { Style: "partintro" } ? 0
            : Children.TakeWhile(child => child is not SectionNode { IsDiscrete: false }).Count();

    /// <inheritdoc />
    protected override IEnumerable<AstNode> GetStructuralInlines() => TitleInlines;

    /// <inheritdoc />
    protected override int MixAdditionalState(int hash)
    {
        hash = base.MixAdditionalState(hash);
        if (Style is not null)
            hash = unchecked(hash * 16777619 ^ Style.GetHashCode());
        return hash;
    }
}
