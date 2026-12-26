namespace AdocNet.Ast;

/// <summary>
/// A block-level <c>audio::target[attrs]</c> macro.
/// </summary>
public sealed class AudioNode : BlockNode
{
    public required string Target { get; init; }
    public bool Autoplay { get; init; }
    public bool Loop { get; init; }
    public bool Controls { get; init; }

    /// <summary>Optional width for the audio element.</summary>
    public string? Width { get; init; }

    /// <summary>The title of the player, from <c>.Title</c> or its brackets.</summary>
    public string? Title { get; init; }

    /// <summary>All options of the macro, such as <c>autoplay</c> and <c>muted</c>.</summary>
    public IReadOnlyList<string> Options { get; init; } = [];

    /// <summary>
    /// What the player is told: <c>start</c> and <c>end</c> in seconds.
    /// </summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    public override AstNodeKind Kind => AstNodeKind.Audio;

    public override IEnumerable<KeyValuePair<string, string>> GetProperties()
    {
        yield return new("Target", Target);
        if (Width is not null) yield return new("Width", Width);
        if (Autoplay) yield return new("Autoplay", "true");
        if (Loop) yield return new("Loop", "true");
        if (Controls) yield return new("Controls", "true");
        if (Title is not null) yield return new("Title", Title);
        if (Options.Count > 0) yield return new("Options", string.Join(",", Options));
        foreach (var setting in Settings) yield return setting;
    }
}
