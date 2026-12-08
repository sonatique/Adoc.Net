using AdocNet.Internal.Compatibility;

namespace AdocNet.Parser;

public static partial class AdocParser
{
    /// <summary>True when <paramref name="caretLineStart"/> falls inside a verbatim delimited block. See <see cref="AsciiDocBlocks.IsInsideVerbatim"/>.</summary>
    public static bool IsInsideVerbatim(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);

    /// <summary>Alias for <see cref="IsInsideVerbatim"/>.</summary>
    public static bool IsInsideVerbatimBlock(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);

    /// <summary>Alias for <see cref="IsInsideVerbatim"/>.</summary>
    public static bool IsVerbatimBlock(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);

    /// <summary>True when <paramref name="trimmed"/> is a verbatim fence. See <see cref="AsciiDocBlocks.IsVerbatimFence(string)"/>.</summary>
    public static bool IsVerbatimFence(string trimmed) => AsciiDocBlocks.IsVerbatimFence(trimmed);

#if !NETSTANDARD2_0
    /// <summary>Span overload of <see cref="IsVerbatimFence(string)"/>.</summary>
    public static bool IsVerbatimFence(ReadOnlySpan<char> trimmed) => AsciiDocBlocks.IsVerbatimFence(trimmed);
#endif
}