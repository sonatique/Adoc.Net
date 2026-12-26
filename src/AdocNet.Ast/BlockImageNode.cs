namespace AdocNet.Ast;

/// <summary>
/// A block-level <c>image::target[alt]</c> macro.
/// </summary>
public sealed class BlockImageNode : BlockNode
{
    public required string Target { get; init; }

    /// <summary>
    /// The alt text from the bracket content. Empty string if brackets were empty.
    /// </summary>
    public required string Alt { get; init; }

    /// <summary>
    /// Optional block title set via <c>.Title</c> line preceding the macro.
    /// </summary>
    public string? Title { get; init; }

    /// <summary>Optional image width from positional or <c>width=</c> attribute.</summary>
    public string? Width { get; init; }

    /// <summary>Optional image height from positional or <c>height=</c> attribute.</summary>
    public string? Height { get; init; }

    /// <summary>Optional link URL from <c>link=</c> attribute. Wraps image in a hyperlink.</summary>
    public string? Link { get; init; }

    /// <summary>Where the link opens, from <c>window=</c>.</summary>
    public string? Window { get; init; }

    /// <summary>
    /// Where the image stands across the page, as its roles say (<c>align=center</c> gives it <c>text-center</c>,
    /// <c>float=right</c> gives it <c>right</c>): <c>center</c>, <c>right</c>, or <see langword="null"/> for the left.
    /// </summary>
    public string? Alignment =>
        Roles.Contains("text-center") ? "center" : Roles.Contains("text-right") || Roles.Contains("right") ? "right" : null;

    public override AstNodeKind Kind => AstNodeKind.BlockImage;

    public override IEnumerable<KeyValuePair<string, string>> GetProperties()
    {
        yield return new("Target", Target);
        yield return new("Alt", Alt);
        if (Title is not null)
            yield return new("Title", Title);
        if (Width is not null)
            yield return new("Width", Width);
        if (Height is not null)
            yield return new("Height", Height);
        if (Link is not null)
            yield return new("Link", Link);
        if (Window is not null)
            yield return new("Window", Window);
    }
}
