using System.Collections.Generic;

namespace AdocNet.Layout;

/// <summary>
/// A sidebar block (<c>****</c>): its content blocks, drawn on a shaded panel.
/// </summary>
public sealed class SidebarLayout : BlockLayout
{
    /// <summary>The content blocks.</summary>
    public IReadOnlyList<BlockLayout> Blocks { get; }

    /// <summary>The title, shown at the top of the panel, or null.</summary>
    public string? Title { get; init; }

    public SidebarLayout(IReadOnlyList<BlockLayout> blocks)
    {
        Blocks = blocks;
    }
}
