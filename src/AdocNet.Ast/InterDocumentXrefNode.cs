namespace AdocNet.Ast;

/// <summary>
/// An inter-document cross-reference: <c>xref:path#id[label]</c> or <c>&lt;&lt;path#id,label&gt;&gt;</c>.
/// Rendered as a link to another document.
/// </summary>
public sealed class InterDocumentXrefNode : InlineNode
{
    public required string Path { get; init; }
    public string? Id { get; init; }
    public string? Label { get; init; }

    /// <summary>The role of the link, from <c>role=</c>.</summary>
    public string? Role { get; init; }

    /// <summary>The target window of the link, from <c>window=</c>.</summary>
    public string? Window { get; init; }

    /// <summary>
    /// True when the path is that of an AsciiDoc file, so the link goes to what is made of it. The extension
    /// <c>.adoc</c> says so; in <c>&lt;&lt;path#id&gt;&gt;</c> the other extensions of AsciiDoc files do too.
    /// </summary>
    internal bool IsSource { get => _isSource || Path.EndsWith(".adoc", StringComparison.Ordinal); init => _isSource = value; }
    private readonly bool _isSource;

    /// <summary>The path the link goes to in output whose files end in <paramref name="suffix"/>.</summary>
    internal string OutputPath(string suffix) => IsSource ? Path[..Path.LastIndexOf('.')] + suffix : Path;

    public override AstNodeKind Kind => AstNodeKind.InterDocumentXref;

    public override IEnumerable<KeyValuePair<string, string>> GetProperties()
    {
        yield return new("Path", Path);
        if (Id is not null)
            yield return new("Id", Id);
        if (Label is not null)
            yield return new("Label", Label);
        if (Role is not null)
            yield return new("Role", Role);
        if (Window is not null)
            yield return new("Window", Window);
    }
}
