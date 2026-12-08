using System.Text.RegularExpressions;

namespace AdocNet.Importers.Editing;

/// <summary>What a span of Markdown source is, for colouring an editor.</summary>
public enum MarkdownSyntaxKind
{
    /// <summary>A heading line (<c># Title</c>).</summary>
    Heading,
    /// <summary>A fence, thematic break, setext underline, front matter fence or table's delimiter row.</summary>
    Delimiter,
    /// <summary>An HTML comment.</summary>
    Comment,
    /// <summary>A list marker, a quote marker or a task box.</summary>
    ListMarker,
    /// <summary>A GitHub alert label (<c>[!NOTE]</c>).</summary>
    Admonition,
    /// <summary>A link, image or bare URL.</summary>
    Macro,
    /// <summary>An inline code span.</summary>
    Monospace,
}

/// <summary>
/// Line-by-line Markdown colouring for a source editor: deliberately shallow, one
/// line at a time and with no block state, so a miss only costs a colour, never
/// the text. A fence's content is coloured as if it were prose.
/// </summary>
public static class MarkdownSyntax
{
    /// <summary>A coloured run of one line.</summary>
    public readonly record struct Span(int Start, int Length, MarkdownSyntaxKind Kind);

    /// <summary>The spans of <paramref name="line"/> to colour, in order.</summary>
    public static IReadOnlyList<Span> Classify(string line)
    {
        var spans = new List<Span>();
        if (line.Length == 0)
            return spans;

        // Whole-line constructs first; they take the line.
        if (Comment.IsMatch(line))
            return new[] { new Span(0, line.Length, MarkdownSyntaxKind.Comment) };
        if (Heading.IsMatch(line))
            return new[] { new Span(0, line.Length, MarkdownSyntaxKind.Heading) };
        if (Delimiter.IsMatch(line))
            return new[] { new Span(0, line.Length, MarkdownSyntaxKind.Delimiter) };
        if (LinkDefinition.IsMatch(line))
            return new[] { new Span(0, line.Length, MarkdownSyntaxKind.Macro) };

        var restStart = 0;
        if (Marker.Match(line) is { Success: true } marker)
        {
            spans.Add(new Span(marker.Groups[1].Index, marker.Groups[1].Length, MarkdownSyntaxKind.ListMarker));
            restStart = marker.Length;
            if (Alert.Match(line, restStart) is { Success: true } alert)
            {
                spans.Add(new Span(alert.Index, alert.Length, MarkdownSyntaxKind.Admonition));
                restStart = alert.Index + alert.Length;
            }
        }

        var rest = line.Substring(restStart);
        foreach (Match m in Code.Matches(rest))
            spans.Add(new Span(restStart + m.Index, m.Length, MarkdownSyntaxKind.Monospace));
        foreach (Match m in Link.Matches(rest))
            if (!spans.Any(s => Overlaps(s, restStart + m.Index, m.Length)))
                spans.Add(new Span(restStart + m.Index, m.Length, MarkdownSyntaxKind.Macro));

        spans.Sort((a, b) => a.Start.CompareTo(b.Start));
        return spans;
    }

    private static bool Overlaps(Span s, int start, int length)
        => start < s.Start + s.Length && s.Start < start + length;

    private static readonly Regex Comment = new(@"^\s*<!--", RegexOptions.Compiled);

    private static readonly Regex Heading = new(@"^ {0,3}#{1,6}(\s|$)", RegexOptions.Compiled);

    // Code fences, thematic breaks and setext underlines, front matter fences,
    // and a table's delimiter row.
    private static readonly Regex Delimiter = new(
        @"^ {0,3}(`{3,}|~{3,})|^ {0,3}([-*_=])(\s*\2){2,}\s*$|^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)+\|?\s*$|^\s*\|\s*:?-+:?\s*\|\s*$",
        RegexOptions.Compiled);

    // [label]: url
    private static readonly Regex LinkDefinition = new(@"^ {0,3}\[[^\]]+\]:\s*\S", RegexOptions.Compiled);

    // Quote markers (">"), then a bullet or number with its task box.
    private static readonly Regex Marker = new(
        @"^\s*((?:>\s?)+(?:(?:[-*+]|\d{1,9}[.)])(?:\s+\[[ xX]\])?)?|(?:[-*+]|\d{1,9}[.)])(?:\s+\[[ xX]\])?)(\s+|$)",
        RegexOptions.Compiled);

    // GitHub alerts: > [!NOTE]
    private static readonly Regex Alert = new(@"\G\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]", RegexOptions.Compiled);

    private static readonly Regex Code = new(@"(`+)[^`].*?(?<!`)\1(?!`)", RegexOptions.Compiled);

    // [text](url), ![alt](src), [text][ref], <https://…> and bare URLs.
    private static readonly Regex Link = new(
        "!?\\[[^\\]]*\\](?:\\([^)]*\\)|\\[[^\\]]*\\])|<https?://[^>\\s]+>|\\bhttps?://[^\\s<>()\\[\\]]*[^\\s<>()\\[\\].,;:!?'\"]",
        RegexOptions.Compiled);
}
