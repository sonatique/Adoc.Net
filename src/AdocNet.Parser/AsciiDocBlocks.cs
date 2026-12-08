using AdocNet.Internal.Compatibility;

namespace AdocNet.Parser;

/// <summary>
/// Line-level AsciiDoc block facts an editor needs without a full parse: whether a
/// position falls inside a verbatim delimited block (listing, literal or
/// passthrough). AsciiDoc's block grammar is line-based, so a fence line
/// answers the question on its own; the content between two matching fences is
/// reproduced as-is.
/// </summary>
public static class AsciiDocBlocks
{
    /// <summary>
    /// True when the line starting at <paramref name="caretLineStart"/> falls
    /// inside a verbatim delimited block — listing (<c>----</c>), literal
    /// (<c>....</c>) or passthrough (<c>++++</c>) — or inside a fenced code block
    /// opened by <c>```</c>. Tables, examples, sidebars and quotes are NOT
    /// verbatim and are intentionally excluded.
    /// </summary>
    /// <param name="text">The whole document text.</param>
    /// <param name="caretLineStart">The index of the first character of the caret's line.</param>
    public static bool IsInsideVerbatim(string text, int caretLineStart)
    {
        text ??= string.Empty;
        if (caretLineStart < 0) caretLineStart = 0;
        if (caretLineStart > text.Length) caretLineStart = text.Length;

        string? open = null;
        var i = 0;
        while (i < caretLineStart)
        {
            var end = text.IndexOf('\n', i);
            if (end < 0) end = text.Length;
            var raw = end > i ? text.Substring(i, end - i) : string.Empty;
            var line = raw.Trim();

            if (open is null)
            {
                if (IsVerbatimFence(line)) open = line;
                else if (line.StartsWith("```", StringComparison.Ordinal)) open = "```"; // ```lang, closed by any ``` line
            }
            else if (open == "```" ? line.StartsWith("```", StringComparison.Ordinal) : line == open)
            {
                open = null;
            }

            i = end + 1;
        }
        return open is not null;
    }

    /// <summary>Alias for <see cref="IsInsideVerbatim"/>.</summary>
    public static bool IsInsideVerbatimBlock(string text, int caretLineStart)
        => IsInsideVerbatim(text, caretLineStart);

    /// <summary>Alias for <see cref="IsInsideVerbatim"/>.</summary>
    public static bool IsVerbatimBlock(string text, int caretLineStart)
        => IsInsideVerbatim(text, caretLineStart);

    /// <summary>
    /// True when <paramref name="trimmed"/> is a verbatim fence: four or more of
    /// <c>-</c>, <c>.</c> or <c>+</c> with no other character.
    /// </summary>
    public static bool IsVerbatimFence(string trimmed)
    {
        if (trimmed.Length < 4) return false;
        var c = trimmed[0];
        if (c != '-' && c != '.' && c != '+') return false;
        for (var k = 1; k < trimmed.Length; k++)
            if (trimmed[k] != c) return false;
        return true;
    }

#if !NETSTANDARD2_0
    /// <summary>Span overload of <see cref="IsVerbatimFence(string)"/>.</summary>
    public static bool IsVerbatimFence(ReadOnlySpan<char> trimmed)
        => IsVerbatimFence(trimmed.ToString());
#endif
}

/// <summary>Alias for <see cref="AsciiDocBlocks"/> (verbatim-block detection).</summary>
public static class AsciiDocVerbatim
{
    public static bool IsInsideVerbatim(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);
    public static bool IsInsideVerbatimBlock(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);
    public static bool IsVerbatimBlock(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);
    public static bool IsVerbatimFence(string trimmed) => AsciiDocBlocks.IsVerbatimFence(trimmed);
#if !NETSTANDARD2_0
    public static bool IsVerbatimFence(ReadOnlySpan<char> trimmed) => AsciiDocBlocks.IsVerbatimFence(trimmed);
#endif
}

/// <summary>Alias for <see cref="AsciiDocBlocks"/> (verbatim-block detection).</summary>
public static class AsciiDocContext
{
    public static bool IsInsideVerbatim(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);
    public static bool IsInsideVerbatimBlock(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);
    public static bool IsVerbatimBlock(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);
    public static bool IsVerbatimFence(string trimmed) => AsciiDocBlocks.IsVerbatimFence(trimmed);
#if !NETSTANDARD2_0
    public static bool IsVerbatimFence(ReadOnlySpan<char> trimmed) => AsciiDocBlocks.IsVerbatimFence(trimmed);
#endif
}

/// <summary>Alias for <see cref="AsciiDocBlocks"/> (verbatim-block detection).</summary>
public static class VerbatimBlocks
{
    public static bool IsInsideVerbatim(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);
    public static bool IsInsideVerbatimBlock(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);
    public static bool IsVerbatimBlock(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);
    public static bool IsVerbatimFence(string trimmed) => AsciiDocBlocks.IsVerbatimFence(trimmed);
#if !NETSTANDARD2_0
    public static bool IsVerbatimFence(ReadOnlySpan<char> trimmed) => AsciiDocBlocks.IsVerbatimFence(trimmed);
#endif
}

/// <summary>Alias for <see cref="AsciiDocBlocks"/> (verbatim-block detection), mirroring the editor's analyzer name.</summary>
public static class AsciiDocContextAnalyzer
{
    public static bool IsInsideVerbatim(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);
    public static bool IsInsideVerbatimBlock(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);
    public static bool IsVerbatimBlock(string text, int caretLineStart) => AsciiDocBlocks.IsInsideVerbatim(text, caretLineStart);
    public static bool IsVerbatimFence(string trimmed) => AsciiDocBlocks.IsVerbatimFence(trimmed);
#if !NETSTANDARD2_0
    public static bool IsVerbatimFence(ReadOnlySpan<char> trimmed) => AsciiDocBlocks.IsVerbatimFence(trimmed);
#endif
}