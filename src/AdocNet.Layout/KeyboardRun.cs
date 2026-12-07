using System.Collections.Generic;

namespace AdocNet.Layout;

/// <summary>
/// A key or key combination (<c>kbd:[Ctrl+S]</c>): each key is shown as a key, joined by <c>+</c>.
/// </summary>
public sealed class KeyboardRun : InlineLayout
{
    /// <summary>The keys, in order.</summary>
    public IReadOnlyList<string> Keys { get; }

    public KeyboardRun(IReadOnlyList<string> keys)
    {
        Keys = keys;
    }
}
