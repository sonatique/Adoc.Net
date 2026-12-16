using System.Collections.Generic;

namespace AdocNet.Layout;

/// <summary>
/// Underlined inline content (the <c>underline</c> role).
/// </summary>
public sealed class UnderlineRun : InlineLayout
{
    /// <summary>The underlined content.</summary>
    public IReadOnlyList<InlineLayout> Children { get; }

    public UnderlineRun(IReadOnlyList<InlineLayout> children)
    {
        Children = children;
    }
}
