namespace AdocNet.Parser;

internal static partial class BlockParser
{
    /// <summary>
    /// The lines one container holds (document, delimited block or list item), read in order. Each keeps the
    /// number it has in the document, so nested blocks get absolute source ranges.
    /// </summary>
    private sealed class LineReader
    {
        private static readonly char[] TrailingBlanks = [' ', '\t', '\r', '\f', '\v'];

        private readonly int[]? _numbers;

        /// <param name="lines">The lines, without trailing blanks.</param>
        /// <param name="numbers">The line number of each, or null when they are the document's own.</param>
        /// <param name="start">Index of the first line to read.</param>
        /// <param name="end">Index past the last one.</param>
        /// <param name="column">The column the lines start at in the document.</param>
        public LineReader(string[] lines, int[]? numbers, int start, int end, int column = 1)
        {
            Lines = lines;
            _numbers = numbers;
            Position = start;
            End = end;
            Column = column;
        }

        public static LineReader ForDocument(string[] lines, int start)
        {
            var trimmed = new string[lines.Length];
            for (int i = 0; i < lines.Length; i++)
                trimmed[i] = lines[i] == "* " ? lines[i] : lines[i].TrimEnd(TrailingBlanks);
            return new LineReader(trimmed, null, start, lines.Length);
        }

        public string[] Lines { get; }

        /// <summary>Index of the next line.</summary>
        public int Position { get; set; }

        public int End { get; }

        public int Column { get; }

        public bool HasMore => Position < End;

        public string Line => Lines[Position];

        public int Number(int index) => _numbers is null ? index + 1 : _numbers[index];

        public LineReader Slice(int start, int end) => new(Lines, _numbers, start, end, Column);

        /// <summary>Moves to the next line with text; false when there is none.</summary>
        public bool SkipBlankLines()
        {
            while (HasMore && Line.Length == 0) Position++;
            return HasMore;
        }

        public SourceRange Range(int first, int last) => new(
            new SourcePosition(Number(first), Column),
            new SourcePosition(Number(last), Math.Max(1, Column - 1 + Lines[last].Length)));
    }

    // ── What a line starts ─────────────────────────────────────────────────────

    private enum ListType { None, Unordered, Ordered, Description, Callout }

    /// <summary>
    /// A line that starts a list item. <c>Marker</c> tells its siblings from the items of other lists;
    /// <c>Text</c> is null for a term without a description on its line.
    /// </summary>
    private readonly record struct ListMarker(ListType Type, string Marker, string? Text, string Term = "");

    private static ListMarker MatchListMarker(string line)
    {
        if (MatchCallout(line) is { Type: not ListType.None } callout) return callout;
        if (MatchBullet(line) is { Type: not ListType.None } bullet) return bullet;
        return MatchDescription(line, sibling: null);
    }

    /// <summary><c>&lt;1&gt; text</c> or <c>&lt;.&gt; text</c>.</summary>
    private static ListMarker MatchCallout(string line)
    {
        if (line.Length < 5 || line[0] != '<') return default;
        int close = 1;
        while (close < line.Length && line[close] is >= '0' and <= '9') close++;
        if (close == 1 && line[1] == '.') close = 2;
        if (close == 1 || close + 1 >= line.Length || line[close] != '>' || !IsBlank(line[close + 1])) return default;
        return new ListMarker(ListType.Callout, "<1>", line[(close + 2)..].TrimStart(), line[1..close]);
    }

    /// <summary>An item of an unordered or ordered list, however far it is indented.</summary>
    private static ListMarker MatchBullet(string line)
    {
        if (line == "* ") return new ListMarker(ListType.Unordered, line, ""); // an item without text
        int start = 0;
        while (start < line.Length && IsBlank(line[start])) start++;
        int end = start;
        var type = ListType.Unordered;
        if (end < line.Length)
        {
            char c = line[start];
            if (c is '*' or '.')
            {
                while (end < line.Length && line[end] == c) end++;
                if (c == '.') type = ListType.Ordered;
            }
            else if (c is '-' or '\u2022')
            {
                end++;
            }
            else if (c is >= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z')
            {
                type = ListType.Ordered;
                end = OrderedMarkerEnd(line, start);
            }
        }
        if (end == start || end + 1 >= line.Length || !IsBlank(line[end])) return default;
        return new ListMarker(type,
            type == ListType.Ordered ? OrderedMarkerKind(line, start, end) : line[start..end],
            line[end..].TrimStart(' ', '\t'));
    }

    /// <summary>Past <c>12.</c>, <c>a.</c> or <c>iv)</c>; <paramref name="start"/> when there is no such marker.</summary>
    private static int OrderedMarkerEnd(string line, int start)
    {
        int i = start;
        while (i < line.Length && line[i] is >= '0' and <= '9') i++;
        if (i == start && i + 1 < line.Length && line[i + 1] == '.') i++;
        if (i > start) return i < line.Length && line[i] == '.' ? i + 1 : start;
        while (i < line.Length && line[i] is 'i' or 'v' or 'x' or 'I' or 'V' or 'X') i++;
        return i > start && i < line.Length && line[i] == ')' ? i + 1 : start;
    }

    private static string OrderedMarkerKind(string line, int start, int end) => line[start] switch
    {
        '.' => line[start..end],
        >= '0' and <= '9' => "1.",
        >= 'a' and <= 'z' => line[end - 1] == ')' ? "i)" : "a.",
        _ => line[end - 1] == ')' ? "I)" : "A.",
    };

    /// <summary>
    /// <c>term:: text</c>, with <c>::</c>, <c>:::</c>, <c>::::</c> or <c>;;</c>. With a <paramref name="sibling"/>
    /// marker, only an item of that list.
    /// </summary>
    private static ListMarker MatchDescription(string line, string? sibling)
    {
        if (line.Length > 2 && line[0] == '/' && line[1] == '/' && line[2] != '/') return default;
        int start = 0;
        while (start < line.Length && IsBlank(line[start])) start++;
        for (int i = start + 1; i + 1 < line.Length; i++)
        {
            char c = line[i];
            if (c is not (':' or ';') || line[i + 1] != c) continue;
            int run = i + 2;
            while (c == ':' && run < line.Length && run < i + 4 && line[run] == ':') run++;
            for (int end = run; end >= i + 2; end--)
            {
                if (end < line.Length && !IsBlank(line[end])) continue;
                var marker = line[i..end];
                if (sibling is not null && (marker != sibling || c == ':' && line[i - 1] == ':')) continue;
                return new ListMarker(ListType.Description, marker,
                    end < line.Length ? line[end..].TrimStart(' ', '\t') : null, line[start..i]);
            }
        }
        return default;
    }

    private static bool IsBlank(char c) => c is ' ' or '\t';

    private static bool IsIndented(string line) => line.Length > 0 && IsBlank(line[0]);

    /// <summary>
    /// The block a delimiter line opens, by the name its style has, and the line that closes it.
    /// </summary>
    private static bool TryGetDelimiter(string line, out string context, out string terminator)
    {
        context = "";
        terminator = line;
        if (line.Length < 2) return false;
        char c = line[0];
        if (c == '`')
        {
            if (!line.StartsWith("```", StringComparison.Ordinal) || line.Length > 3 && line[3] == '`') return false;
            context = "fenced";
            terminator = "```";
            return true;
        }
        if (line.Length == 2)
        {
            context = "open";
            return line == "--";
        }
        if (line.Length < 4) return false;
        context = c switch
        {
            '-' => "listing",
            '.' => "literal",
            '=' => "example",
            '*' => "sidebar",
            '_' => "quote",
            '+' => "pass",
            '/' => "comment",
            '|' or ',' or ':' or '!' => "table",
            _ => "",
        };
        if (context.Length == 0) return false;
        char tail = context == "table" ? '=' : c;
        for (int i = 1; i < line.Length; i++)
            if (line[i] != tail) return false;
        return true;
    }

    /// <summary>A line of the form <c>[...]</c> that holds attributes of the next block, or its anchor.</summary>
    private static bool IsBlockAttributeLine(string line)
    {
        if (line.Length < 2 || line[0] != '[' || line[^1] != ']') return false;
        if (line.Length == 2) return true;
        if (line[1] == '[') return line[^2] == ']' && (line.Length == 4 || TryParseBlockAnchor(line, out _, out _));
        return IsWord(line[1]) || line[1] is '.' or '#' or '%' or '{' or ',' or '"' or '\'';
    }

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>
    /// The level of a one-line section title (<c>== Title</c>, <c>## Title</c>), or -1. Closing markers of the
    /// same length are not part of the title.
    /// </summary>
    private static int MatchSectionTitle(string line, out string title)
    {
        title = "";
        if (line.Length < 3 || line[0] is not ('=' or '#')) return -1;
        int count = 1;
        while (count < line.Length && line[count] == line[0]) count++;
        if (count > 6 || count == line.Length || !IsBlank(line[count])) return -1;
        title = line[count..].TrimStart(' ', '\t');
        int text = title.Length - count;
        if (text > 1 && IsBlank(title[text - 1]) && string.CompareOrdinal(title, text, line, 0, count) == 0)
            title = title[..text].TrimEnd(' ', '\t');
        return count - 1;
    }

    /// <summary>The level of a title underlined by the next line, or -1.</summary>
    private static int MatchUnderlinedTitle(string line, string underline)
    {
        if (underline.Length < 2 || Math.Abs(line.Length - underline.Length) > 1 || line[0] == '.') return -1;
        int level = "=-~^+".IndexOf(underline[0]);
        if (level < 0) return -1;
        for (int i = 1; i < underline.Length; i++)
            if (underline[i] != underline[0]) return -1;
        foreach (var c in line)
            if (char.IsLetterOrDigit(c)) return level;
        return -1;
    }

    /// <summary>
    /// Removes the indentation the lines share and gives them <paramref name="indent"/> spaces instead; a negative
    /// one keeps theirs. Tabs become spaces when <paramref name="tabSize"/> is positive.
    /// </summary>
    private static void AdjustIndentation(string[] lines, int indent = 0, int tabSize = 0)
    {
        for (int i = 0; tabSize > 0 && i < lines.Length; i++)
            lines[i] = ExpandTabs(lines[i], tabSize);
        if (indent < 0) return;

        int shared = int.MaxValue;
        foreach (var line in lines)
        {
            if (line.Length == 0) continue;
            int blanks = 0;
            while (blanks < line.Length && IsBlank(line[blanks])) blanks++;
            shared = Math.Min(shared, blanks);
        }
        if (shared == int.MaxValue) return;
        var margin = new string(' ', Math.Min(indent, 1000));
        for (int i = 0; i < lines.Length; i++)
            if (lines[i].Length > 0) lines[i] = margin + lines[i][shared..];
    }

    private static string ExpandTabs(string line, int tabSize)
    {
        if (line.IndexOf('\t') < 0) return line;
        var expanded = new System.Text.StringBuilder(line.Length + tabSize);
        foreach (var c in line)
        {
            if (c == '\t') expanded.Append(' ', tabSize - expanded.Length % tabSize);
            else expanded.Append(c);
        }
        return expanded.ToString();
    }
}
