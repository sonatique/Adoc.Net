namespace AdocNet.Ast;

/// <summary>
/// An admonition block: NOTE, TIP, IMPORTANT, WARNING, or CAUTION.
/// Inline admonitions store text directly. Block admonitions have parsed children.
/// </summary>
public sealed class AdmonitionNode : BlockNode
{
    public required string AdmonitionType { get; init; }

    /// <summary>
    /// Optional block title (set by <c>.Title</c> line above the admonition).
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// Raw text for inline admonitions (e.g. "NOTE: text"). Null for block admonitions.
    /// </summary>
    public string? Text { get; init; }

    /// <summary>
    /// Parsed inline nodes for inline admonitions. Empty for block admonitions.
    /// </summary>
    public IReadOnlyList<InlineNode> Inlines { get; init; } = [];

    /// <summary>
    /// Source position of the first character of <see cref="Text"/>, past the "NOTE: " marker.
    /// <see cref="SourcePosition.None"/> when there is no marker on its line.
    /// </summary>
    public SourcePosition ContentStart { get; set; } = SourcePosition.None;

    public override AstNodeKind Kind => AstNodeKind.Admonition;

    /// <summary>
    /// The admonition's label: its own (<c>[caption="Take care"]</c>), else the document's <c>&lt;type&gt;-caption</c> attribute
    /// (<c>:note-caption: Hinweis</c>), else the type in title case ("Note"), as Asciidoctor does.
    /// </summary>
    /// <param name="documentAttributes">The attributes of the document holding the admonition.</param>
    public string Caption(IReadOnlyDictionary<string, string> documentAttributes)
    {
        if (OwnCaption is not null) return OwnCaption;
        var type = AdmonitionType.ToLowerInvariant();
        if (documentAttributes.TryGetValue(type + "-caption", out var caption))
            return caption;
        return type.Length == 0 ? type : char.ToUpperInvariant(type[0]) + type.Substring(1);
    }

    public override IEnumerable<KeyValuePair<string, string>> GetProperties()
    {
        yield return new("AdmonitionType", AdmonitionType);
        if (Text is not null)
            yield return new("Text", Text);
    }

    /// <inheritdoc />
    protected override IEnumerable<AstNode> GetStructuralInlines() => Inlines;
}
