using System.Collections.Generic;

namespace AdocNet.Layout;

/// <summary>
/// An example block (<c>====</c>): its content blocks, drawn in a frame.
/// </summary>
public sealed class ExampleLayout : BlockLayout
{
    /// <summary>The content blocks.</summary>
    public IReadOnlyList<BlockLayout> Blocks { get; }

    /// <summary>The title with its caption and number ("Example 1. Results"), or null when the block has no title.</summary>
    public string? Title { get; init; }

    public ExampleLayout(IReadOnlyList<BlockLayout> blocks)
    {
        Blocks = blocks;
    }
}
