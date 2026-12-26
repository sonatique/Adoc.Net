namespace AdocNet.Ast;

/// <summary>
/// An explicit <c>link:URL[label]</c> inline macro.
/// Distinguished from <see cref="LinkInlineNode"/> which represents bare auto-detected URLs.
/// </summary>
public sealed class InlineLinkMacroNode : InlineNode
{
    public required string Url { get; init; }

    /// <summary>
    /// The text of the link from between its brackets, or its address where there is none (<see cref="IsBare"/>).
    /// </summary>
    public required string Label { get; init; }

    /// <summary>True for a link without a text of its own (<c>link:URL[]</c>).</summary>
    public bool IsBare { get; init; }

    /// <summary>Target window for the link, from <c>window=</c> or a caret at the end of the text.</summary>
    public string? Window { get; init; }

    /// <summary>The role of the link, from <c>role=</c>.</summary>
    public string? Role { get; init; }

    /// <summary>The id of the link, from <c>id=</c>.</summary>
    public string? Id { get; init; }

    /// <summary>The title of the link, from <c>title=</c>.</summary>
    public string? Title { get; init; }

    /// <summary>The options of the link, from <c>opts=</c>: <c>nofollow</c>, <c>noopener</c>.</summary>
    public IReadOnlyList<string>? Options { get; init; }

    public override AstNodeKind Kind => AstNodeKind.InlineLinkMacro;

    // link:a[] and link:a[a] have the same properties
    protected override int MixAdditionalState(int hash) => FnvMix(hash, IsBare ? 1 : 0);

    public override IEnumerable<KeyValuePair<string, string>> GetProperties()
    {
        yield return new("Url", Url);
        yield return new("Label", Label);
        if (Window is not null) yield return new("Window", Window);
        if (Role is not null) yield return new("Role", Role);
        if (Id is not null) yield return new("Id", Id);
        if (Title is not null) yield return new("Title", Title);
        if (Options is { Count: > 0 }) yield return new("Options", string.Join(",", Options));
    }
}
