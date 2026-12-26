using System.Collections.Generic;

namespace AdocNet.Layout;

/// <summary>
/// A description/definition list containing term-description pairs.
/// </summary>
public sealed class DescriptionListLayout : BlockLayout
{
    /// <summary>
    /// The term-description items.
    /// </summary>
    public IReadOnlyList<DescriptionItemLayout> Items { get; }

    /// <summary>
    /// The list's style: "horizontal" (each term beside its description), "qanda", or null.
    /// </summary>
    public string? Style { get; init; }

    /// <summary>The block title, if any.</summary>
    public string? Title { get; init; }

    /// <summary>
    /// Creates a new description list layout.
    /// </summary>
    public DescriptionListLayout(IReadOnlyList<DescriptionItemLayout> items)
    {
        Items = items;
    }
}
