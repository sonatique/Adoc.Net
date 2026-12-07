using System.Collections.Generic;

namespace AdocNet.Layout;

/// <summary>
/// A callout of a code block: its number, the line it marks, and its explanation.
/// </summary>
public sealed class CalloutLayout
{
    /// <summary>The callout's number.</summary>
    public int Number { get; }

    /// <summary>Zero-based line of the code that the number marks; -1 when it marks none.</summary>
    public int Line { get; }

    /// <summary>The explanation from the callout list after the block; empty when there is none.</summary>
    public IReadOnlyList<InlineLayout> Inlines { get; }

    public CalloutLayout(int number, int line, IReadOnlyList<InlineLayout> inlines)
    {
        Number = number;
        Line = line;
        Inlines = inlines;
    }
}
