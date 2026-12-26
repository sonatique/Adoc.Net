namespace AdocNet.Ast;

public sealed class CalloutEntry
{
    public required int Number { get; init; }
    public required string Text { get; init; }
    public IReadOnlyList<InlineNode> Inlines { get; init; } = [];

    /// <summary>Zero-based line number in the source block where this callout marker appeared. -1 if unknown.</summary>
    public int LineNumber { get; init; } = -1;

    /// <summary>
    /// The marker as it is written in the source, with the space before it: <c> &lt;1&gt;</c>, <c>&lt;!--1--&gt;</c>.
    /// Null for an entry made in code.
    /// </summary>
    public string? Marker { get; init; }

    /// <summary>The place among all markers of the block, which are sorted by their numbers.</summary>
    internal int Order { get; init; }

    /// <summary>The space between the marker and what stands before it.</summary>
    internal string Space => Marker is null ? " " : Marker[..Marker.IndexOf('<')];

    /// <summary>The marker is a comment of XML, <c>&lt;!--1--&gt;</c>.</summary>
    internal bool IsXml => Marker?.Contains("<!--") == true;

    /// <summary>
    /// The line of this marker and the space after it, for output that shows the number as a graphic: there the
    /// comment sign that hides the marker from a compiler is left out.
    /// </summary>
    internal (string Line, string Space) WithoutCommentSign(string line)
    {
        if (Space is "" or " " && !IsXml)
        {
            if (line.EndsWith("//", StringComparison.Ordinal) || line.EndsWith("--", StringComparison.Ordinal) || line.EndsWith(";;", StringComparison.Ordinal))
                return (line[..^2], "");
            if (line.EndsWith("#", StringComparison.Ordinal))
                return (line[..^1], "");
        }
        return (line, Space);
    }
}
