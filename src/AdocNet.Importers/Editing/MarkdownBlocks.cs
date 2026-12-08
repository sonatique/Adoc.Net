using System.Text.RegularExpressions;

namespace AdocNet.Importers.Editing;

/// <summary>The fence a line opens: its backtick or tilde run, and the language token after it.</summary>
public readonly record struct MarkdownFence(string Marker, string Language, int LanguageStart);

/// <summary>
/// The line-level shape of Markdown blocks that an editor needs to act on without a
/// full parse: fences, headings, pipe table rows and reference link definitions.
/// Markdown's block grammar is line-based, so a line answers these questions on
/// its own.
/// </summary>
public static class MarkdownBlocks
{
    /// <summary>
    /// The fence a line opens: up to three spaces, three or more backticks or tildes, then the
    /// language token (letters, digits, <c>_</c>) that follows it.
    /// </summary>
    public static MarkdownFence? Fence(string line)
    {
        var i = 0;
        while (i < line.Length && i < 3 && line[i] == ' ') i++;
        if (i >= line.Length || line[i] is not ('`' or '~')) return null;
        var marker = line[i];
        var start = i;
        while (i < line.Length && line[i] == marker) i++;
        if (i - start < 3) return null;
        var languageStart = i;
        while (i < line.Length && (char.IsLetterOrDigit(line[i]) || line[i] == '_')) i++;
        return new MarkdownFence(line.Substring(start, languageStart - start), line.Substring(languageStart, i - languageStart), languageStart);
    }

    /// <summary>A line that opens or closes a backtick or tilde fence, up to the column a fence may start at.</summary>
    public static bool IsFence(string line) => Fence(line) is not null;

    /// <summary>
    /// True when the line starting at <paramref name="lineStart"/> is inside a fenced code block, or is
    /// the fence that closes one: an odd number of fence lines above it.
    /// </summary>
    public static bool IsInsideFence(string text, int lineStart)
    {
        lineStart = Math.Max(0, Math.Min(lineStart, text.Length));
        var inside = false;
        var i = 0;
        while (i < lineStart)
        {
            var end = text.IndexOf('\n', i);
            if (end < 0 || end > lineStart) end = lineStart;
            if (IsFenceAt(text, i, end)) inside = !inside;
            i = end + 1;
        }
        return inside;
    }

    /// <summary>The fence test without a line string, for scanning a whole document.</summary>
    private static bool IsFenceAt(string text, int start, int end)
    {
        var i = start;
        while (i < end && i - start < 3 && text[i] == ' ') i++;
        if (i >= end || text[i] is not ('`' or '~')) return false;
        var marker = text[i];
        var run = 0;
        while (i < end && text[i] == marker) { i++; run++; }
        return run >= 3;
    }

    /// <summary>
    /// The fence that closes the one <paramref name="line"/> opens (its backtick or tilde run), or null
    /// when the line isn't an opening fence or its block is already closed by another fence line above
    /// the line's end in <paramref name="text"/>.
    /// </summary>
    public static string? ClosingFence(string line, string text)
    {
        if (Fence(line) is not { } fence) return null;
        var fences = 0;
        foreach (var l in text.Split('\n'))
            if (IsFence(l)) fences++;
        return fences % 2 == 1 ? fence.Marker : null;
    }

    /// <summary>A line holding a heading: up to three spaces, one to six <c>#</c>, then a space or the line's end.</summary>
    public static bool IsHeading(string line) => Heading.IsMatch(line);

    /// <summary>
    /// True when a pipe table's first row is an underline: every cell is dashes, with at most a colon at
    /// either end for the alignment. <c>| --- | :---: |</c>, <c>---|---</c>.
    /// </summary>
    public static bool IsTableDelimiterRow(string line)
        => Cells(line) is { Count: > 0 } cells
            && cells.All(c => c.Length > 0 && c.Trim(':').Length > 0 && c.Trim(':').All(ch => ch == '-'));

    /// <summary>
    /// A Markdown row's cells, trimmed and without its outer pipes; a <c>\|</c> stays in its cell.
    /// </summary>
    public static List<string> Cells(string line)
    {
        var t = line.Trim();
        var pipes = Pipes(t);
        var from = pipes.Count > 0 && pipes[0] == 0 ? 1 : 0;
        var to = pipes.Count > 0 && pipes[pipes.Count - 1] == t.Length - 1 && t.Length > 1 ? t.Length - 1 : t.Length;
        var inner = t.Substring(from, Math.Max(from, to) - from);
        var cells = new List<string>();
        var start = 0;
        foreach (var p in Pipes(inner))
        {
            cells.Add(inner.Substring(start, p - start).Trim());
            start = p + 1;
        }
        cells.Add(inner.Substring(start).Trim());
        return cells;
    }

    /// <summary>The positions of a line's unescaped <c>|</c> characters.</summary>
    public static List<int> Pipes(string line)
    {
        var pipes = new List<int>();
        for (var i = 0; i < line.Length; i++)
            if (line[i] == '|' && (i == 0 || line[i - 1] != '\\')) pipes.Add(i);
        return pipes;
    }

    /// <summary>
    /// The labels of the reference link definitions in <paramref name="text"/>
    /// (<c>[label]: url</c>), each once, ignoring case. A label holding a <c>$</c> is skipped:
    /// <c>$1</c> reads as a snippet field.
    /// </summary>
    public static IEnumerable<string> LinkLabels(string text)
        => LinkDefinition.Matches(text).Cast<Match>().Select(m => m.Groups[1].Value)
            .Where(l => !l.Contains('$'))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    private static readonly Regex Heading = new(@"^ {0,3}#{1,6}(\s|$)", RegexOptions.Compiled);

    private static readonly Regex LinkDefinition = new(@"^ {0,3}\[([^\]]+)\]:", RegexOptions.Multiline | RegexOptions.Compiled);
}
