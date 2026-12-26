namespace AdocNet.Ast;

/// <summary>
/// A block-level <c>video::target[attrs]</c> macro.
/// </summary>
public sealed class VideoNode : BlockNode
{
    public required string Target { get; init; }
    /// <summary>
    /// Video hosting provider: <c>"youtube"</c>, <c>"vimeo"</c>, or <c>null</c> for local file.
    /// When set, the renderer emits an <c>&lt;iframe&gt;</c> instead of a <c>&lt;video&gt;</c> element.
    /// </summary>
    public string? Provider { get; init; }
    public string? Width { get; init; }
    public string? Height { get; init; }
    public string? Poster { get; init; }
    public bool Autoplay { get; init; }
    public bool Loop { get; init; }
    public bool Controls { get; init; }

    /// <summary>The title of the player, from <c>.Title</c> or its brackets.</summary>
    public string? Title { get; init; }

    /// <summary>All options of the macro, such as <c>autoplay</c> and <c>muted</c>.</summary>
    public IReadOnlyList<string> Options { get; init; } = [];

    /// <summary>
    /// What the player is told: <c>start</c> and <c>end</c> in seconds, and for a video also <c>preload</c>, and at its
    /// provider <c>theme</c>, <c>lang</c>, <c>list</c>, <c>playlist</c> and <c>hash</c>.
    /// </summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    public override AstNodeKind Kind => AstNodeKind.Video;

    public override IEnumerable<KeyValuePair<string, string>> GetProperties()
    {
        yield return new("Target", Target);
        if (Provider is not null) yield return new("Provider", Provider);
        if (Width is not null) yield return new("Width", Width);
        if (Height is not null) yield return new("Height", Height);
        if (Poster is not null) yield return new("Poster", Poster);
        if (Autoplay) yield return new("Autoplay", "true");
        if (Loop) yield return new("Loop", "true");
        if (Controls) yield return new("Controls", "true");
        if (Title is not null) yield return new("Title", Title);
        if (Options.Count > 0) yield return new("Options", string.Join(",", Options));
        foreach (var setting in Settings) yield return setting;
    }
}
