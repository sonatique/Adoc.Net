namespace AdocNet.Importers.Editing;

/// <summary>A structural edit of a Markdown pipe table.</summary>
public enum MarkdownTableOp
{
    /// <summary>Insert an empty row above the caret's (not above the header).</summary>
    RowAbove,
    /// <summary>Insert an empty row below the caret's.</summary>
    RowBelow,
    ColumnLeft,
    ColumnRight,
    DeleteRow,
    DeleteColumn,
    MoveRowUp,
    MoveRowDown,
    MoveColumnLeft,
    MoveColumnRight,
    SortAscending,
    SortDescending,
}

/// <summary>Replace <see cref="Length"/> characters at <see cref="Start"/> with
/// <see cref="Text"/>, then put the caret at <see cref="Caret"/> (in the new text).</summary>
public readonly record struct MarkdownTableEdit(int Start, int Length, string Text, int Caret);

/// <summary>
/// Row and column edits of the pipe table around a caret in Markdown source. Markdown
/// tables have no merged cells, so only whole rows and columns are edited; the table
/// is written back aligned, and the caret ends up in the cell the edit made or kept.
/// </summary>
public static class MarkdownTableEditing
{
    /// <summary>How sorted cells follow each other: numbers by value and before text, text as the
    /// reader's language sorts it, case aside.</summary>
    public static readonly IComparer<string> SortOrder = Comparer<string>.Create((a, b) =>
    {
        static bool Number(string s, out double value) =>
            double.TryParse(s.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out value)
            || double.TryParse(s.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value);
        var (isA, isB) = (Number(a, out var x), Number(b, out var y));
        return isA && isB ? x.CompareTo(y) : isA ? -1 : isB ? 1
            : string.Compare(a.Trim(), b.Trim(), System.Globalization.CultureInfo.CurrentCulture, System.Globalization.CompareOptions.IgnoreCase);
    });

    /// <summary>The caret is on a row of a pipe table.</summary>
    public static bool IsInTable(string text, int caret)
    {
        var lines = new Lines(text);
        return Table(lines, lines.IndexOf(caret)) is not null;
    }

    /// <summary>The edit, or null when the caret isn't on a table row or the edit isn't
    /// possible (e.g. deleting the only column, or the header row).</summary>
    public static MarkdownTableEdit? Apply(MarkdownTableOp op, string text, int caret)
    {
        var lines = new Lines(text);
        var line = lines.IndexOf(caret);
        var column = caret - lines.Start(line);
        return Apply(op, lines, line, column);
    }

    /// <summary>The run of pipe lines around the caret, when its second line is a delimiter row.</summary>
    private static (int First, int Last)? Table(Lines lines, int line)
    {
        static bool Row(string l) => l.Trim().Length > 0 && l.Contains('|');
        if (!Row(lines[line])) return null;
        var (first, last) = (line, line);
        while (first > 0 && Row(lines[first - 1])) first--;
        while (last + 1 < lines.Count && Row(lines[last + 1])) last++;
        if (last == first || !MarkdownBlocks.IsTableDelimiterRow(lines[first + 1]) || line == first + 1) return null;
        return (first, last);
    }

    private static MarkdownTableEdit? Apply(MarkdownTableOp op, Lines lines, int line, int column)
    {
        if (Table(lines, line) is not var (first, last)) return null;
        var rows = Enumerable.Range(first, last - first + 1).Select(i => MarkdownBlocks.Cells(lines[i])).ToList();
        var align = rows[1];
        rows.RemoveAt(1);
        // Ragged rows are padded, never cut: a cell past the header's width is kept.
        var width = rows.Max(r => r.Count);
        foreach (var r in rows.Append(align))
            while (r.Count < width) r.Add(r == align ? "---" : string.Empty);

        var row = line == first ? 0 : line - first - 1;   // 0 is the header
        var leading = lines[line].TrimStart().StartsWith('|') ? 1 : 0;
        var cell = Clamp(MarkdownBlocks.Pipes(lines[line]).Count(p => p < column) - leading, 0, width - 1);

        int toRow = row, toCell = cell;
        switch (op)
        {
            case MarkdownTableOp.RowAbove when row > 0:
                rows.Insert(row, Blank(width));
                break;
            case MarkdownTableOp.RowBelow:
                rows.Insert(row + 1, Blank(width));
                toRow = row + 1;
                toCell = 0;
                break;
            case MarkdownTableOp.DeleteRow when row > 0:
                rows.RemoveAt(row);
                toRow = Math.Min(row, rows.Count - 1);
                break;
            case MarkdownTableOp.ColumnLeft or MarkdownTableOp.ColumnRight:
                var at = op == MarkdownTableOp.ColumnRight ? cell + 1 : cell;
                foreach (var r in rows) r.Insert(at, string.Empty);
                align.Insert(at, "---");
                toCell = at;
                break;
            case MarkdownTableOp.DeleteColumn when width > 1:
                foreach (var r in rows) r.RemoveAt(cell);
                align.RemoveAt(cell);
                toCell = Math.Max(0, cell - 1);
                break;
            // The header row (0) stays first: only body rows move or sort.
            case MarkdownTableOp.MoveRowUp or MarkdownTableOp.MoveRowDown when row > 0 && row + (op == MarkdownTableOp.MoveRowUp ? -1 : 1) is var other && other > 0 && other < rows.Count:
                (rows[row], rows[other]) = (rows[other], rows[row]);
                toRow = other;
                break;
            case MarkdownTableOp.MoveColumnLeft or MarkdownTableOp.MoveColumnRight when cell + (op == MarkdownTableOp.MoveColumnLeft ? -1 : 1) is var to && to >= 0 && to < width:
                foreach (var r in rows.Append(align)) (r[cell], r[to]) = (r[to], r[cell]);
                toCell = to;
                break;
            case MarkdownTableOp.SortAscending or MarkdownTableOp.SortDescending when rows.Count > 2:
                var sorted = op == MarkdownTableOp.SortDescending
                    ? rows.Skip(1).OrderByDescending(r => r[cell], SortOrder).ToList()
                    : rows.Skip(1).OrderBy(r => r[cell], SortOrder).ToList();
                rows.RemoveRange(1, sorted.Count);
                rows.AddRange(sorted);
                break;
            default:
                return null;
        }

        // Written back aligned: every column as wide as its widest cell, indented as the header was
        // (in a list item, say).
        var count = rows[0].Count;
        var widths = Enumerable.Range(0, count).Select(c => Math.Max(3, rows.Max(r => r[c].Length))).ToArray();
        var header = lines[first];
        var indent = header.Substring(0, header.Length - header.TrimStart().Length);
        string Write(IEnumerable<string> cells) => indent + "| " + string.Join(" | ", cells) + " |";
        var newLines = rows.Select(r => Write(r.Select((t, c) => t.PadRight(widths[c])))).ToList();
        newLines.Insert(1, Write(align.Take(count).Select((a, c) => Dashes(a, widths[c]))));

        var target = toRow == 0 ? 0 : toRow + 1;
        var offset = indent.Length + 2 + widths.Take(toCell).Sum(w => w + 3);
        return Replace(lines, first, last, newLines, target, offset);
    }

    private static List<string> Blank(int width) => Enumerable.Repeat(string.Empty, width).ToList();

    private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;

    /// <summary>A delimiter cell at <paramref name="width"/>, keeping its alignment colons.</summary>
    private static string Dashes(string spec, int width)
    {
        var (left, right) = (spec.StartsWith(':'), spec.EndsWith(':') && spec.Length > 1);
        var dashes = new string('-', Math.Max(1, width - (left ? 1 : 0) - (right ? 1 : 0)));
        return (left ? ":" : "") + dashes + (right ? ":" : "");
    }

    private static MarkdownTableEdit Replace(Lines lines, int first, int last, List<string> newLines, int caretLine, int caretColumn)
    {
        var start = lines.Start(first);
        var end = lines.End(last);
        var text = string.Join(lines.Newline, newLines);
        var caret = start + newLines.Take(caretLine).Sum(l => l.Length + lines.Newline.Length)
            + Math.Min(caretColumn, newLines[caretLine].Length);
        return new MarkdownTableEdit(start, end - start, text, caret);
    }

    /// <summary>The text's lines, without their line ends, and where each starts.</summary>
    private sealed class Lines
    {
        private readonly string _text;
        private readonly List<int> _starts = [0];

        public Lines(string text)
        {
            _text = text;
            for (var i = 0; i < text.Length; i++)
                if (text[i] == '\n') _starts.Add(i + 1);
            Newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        }

        public string Newline { get; }

        public int Count => _starts.Count;

        public int Start(int line) => _starts[line];

        /// <summary>Where the line's text ends, before its line end.</summary>
        public int End(int line)
        {
            var end = line + 1 < _starts.Count ? _starts[line + 1] - 1 : _text.Length;
            return end > _starts[line] && _text[end - 1] == '\r' && line + 1 < _starts.Count ? end - 1 : end;
        }

        public string this[int line] => _text.Substring(Start(line), End(line) - Start(line));

        public int IndexOf(int offset)
        {
            var i = _starts.BinarySearch(Clamp(offset, 0, _text.Length));
            return i >= 0 ? i : ~i - 1;
        }

        private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
    }
}
