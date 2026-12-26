using System.Text;
using AdocNet.Ast;

namespace AdocNet.Parser;

internal static partial class BlockParser
{
    /// <summary>
    /// Upper bound on the number of table columns. Guards against an adversarial
    /// <c>[cols="N*"]</c> repeat multiplier or <c>N+|</c> span driving unbounded allocation (OOM).
    /// </summary>
    private const int MaxTableColumns = 1000;

    /// <summary>The copies <c>N*|</c> may add to one table; beyond that a cell is there once.</summary>
    private const int MaxRepeatedCells = 100_000;

    // What Asciidoctor strips around a cell. Not char.IsWhiteSpace: a no-break space is content.
    private static readonly char[] CellSpace = [' ', '\t', '\n', '\v', '\f', '\r', '\0'];

    private static readonly Dictionary<char, TableCellStyle> CellStyleLetters = new()
    {
        ['a'] = TableCellStyle.AsciiDoc,
        ['e'] = TableCellStyle.Emphasis,
        ['h'] = TableCellStyle.Header,
        ['l'] = TableCellStyle.Literal,
        ['m'] = TableCellStyle.Monospace,
        ['s'] = TableCellStyle.Strong,
    };

    /// <summary>What stands right before a cell's separator: a span or a repeat count, an alignment, a style; each optional.</summary>
    private readonly record struct CellSpec(int ColSpan, int RowSpan, int Repeat, TableAlignment? Alignment, TableVerticalAlignment? VerticalAlignment, TableCellStyle Style)
    {
        public static readonly CellSpec None = new(1, 1, 1, null, null, TableCellStyle.Default);

        /// <summary>The row span's own text (<c>.N+</c>), for an editor to change.</summary>
        public SourceRange RowSpanSource { get; init; }
    }

    /// <summary>
    /// A cell as read: its text with the spaces around it, the place where that text starts, the place of its last
    /// character that is not a space, and the line its separator is on. All places count from the start of the lines.
    /// </summary>
    private readonly record struct TableCell(string Text, CellSpec Spec, SourcePosition Start, SourcePosition End);

    /// <summary>The attributes of a table that say how to read it.</summary>
    private readonly record struct TableFormat(string Name, string Separator, IReadOnlyList<TableColumnSpec>? Columns, bool Header, bool NoHeader);

    /// <summary>
    /// Reads the lines of a table into rows, as Asciidoctor's <c>Parser.parse_table</c> and <c>Table::ParserContext</c>
    /// do for every format. A cell runs from its separator to the next one, over as many lines as it takes; a row is
    /// full when its cells and the row spans from above cover all columns. Without <c>cols</c> the first line that
    /// holds cells has as many columns as the table.
    /// </summary>
    private sealed class TableReader(string[] lines, int first, int end, TableFormat format, List<Diagnostic> diagnostics)
    {
        private readonly StringBuilder _text = new(); // of the open cell
        private SourcePosition _start;
        private bool _open;
        private readonly Queue<CellSpec> _specs = new(); // a spec stands before its cell, so it is read with the cell before
        private readonly bool _bars = format.Name == "psv", _quotes = format.Name == "csv";

        private int _columns = format.Columns?.Count ?? -1; // -1: not known before the first row ends
        private int _lineWithCells = -1;
        private List<TableCell> _row = [];
        private int _covered;  // columns the cells of the row cover
        private int _held;     // columns that row spans from above cover
        private int _heldNext; // columns of row spans that start in this row
        private int _rowNumber;
        private readonly Dictionary<int, int> _released = []; // by the last row of a row span: the columns it frees
        private int _repeated;

        // Quotes of a CSV cell so far: at its start, whether more follows them, and at its end.
        private int _openingQuotes, _closingQuotes;
        private bool _pastOpening, _lastIsQuote;

        public List<List<TableCell>> Rows { get; } = [];
        public bool HasHeader { get; private set; }

        public void Read()
        {
            int at = PastComments(first), top = at;
            while (at < end && lines[at].Length == 0) at = PastComments(at + 1);
            // The first line is a header when a blank line follows it and none stands before it.
            bool implicitHeader = at == top && !format.Header && !format.NoHeader;
            int gapEnd = -1; // the line after the blank lines below the first line, while no cell has started there

            for (int index = 0; at < end; index++)
            {
                int number = at;
                at = PastComments(at + 1);
                string line = lines[number];
                int from = 0;
                if (index > 0 && line.Length == 0)
                {
                    if (gapEnd > 0) gapEnd++;
                }
                else if (_bars)
                {
                    if (TryReadLeadingSpec(line, format.Separator, number, out var spec, out from))
                    {
                        _specs.Enqueue(spec);
                        if (_open) CloseCell(number, 0, endOfLine: true);
                        _lineWithCells++;
                        gapEnd = -1;
                    }
                    else if (gapEnd == index)
                    {
                        implicitHeader = false; // the first cell goes on after the blank line
                        gapEnd = -1;
                    }
                }

                if (index == 0 && implicitHeader)
                {
                    if (at < end && lines[at].Length == 0) gapEnd = 1;
                    else implicitHeader = false;
                }

                if (ReadCells(line, from, number) && index == 0 && gapEnd > 0)
                    implicitHeader = false; // quotes that are open at the end of the first line

                if (_open)
                {
                    if (at >= end) CloseCell(end, 0, endOfLine: true);
                }
                else
                {
                    while (at < end && lines[at].Length == 0) at = PastComments(at + 1);
                }
            }

            HasHeader = Rows.Count > 0 && (format.Header || implicitHeader);
            Report();
        }

        /// <summary>
        /// The next line that is no comment. A comment is not in the table, whatever the cell holds.
        /// ponytail: a block below it in the same AsciiDoc cell has a source line one too early.
        /// </summary>
        private int PastComments(int line)
        {
            while (line < end && IsLineComment(lines[line])) line++;
            return line;
        }

        /// <summary>Reads the cells of a line from <paramref name="from"/> on. True when quotes are open at its end.</summary>
        private bool ReadCells(string line, int from, int number)
        {
            while (true)
            {
                int separator = line.IndexOf(format.Separator, from, StringComparison.Ordinal);
                if (separator < 0)
                {
                    Append(line, from, line.Length, number);
                    AppendLineEnd(line, number);
                    bool unclosed = _quotes && HasOpenQuotes;
                    if (_bars || unclosed) _open = true;
                    else CloseCell(number, line.Length, endOfLine: true);
                    return unclosed;
                }

                int next = separator + format.Separator.Length;
                if (!_quotes && separator > from && line[separator - 1] == '\\')
                {
                    Append(line, from, separator - 1, number);
                    Append(line, separator, next, number);
                    from = next;
                    if (next < line.Length) continue;
                    AppendLineEnd(line, number);
                    _open = true;
                    return false;
                }

                int textEnd = separator;
                if (_bars)
                {
                    if (TryFindCellSpec(line, from, separator, atLineStart: false, out var spec, out int specStart))
                    {
                        spec = Locate(spec, line, specStart, separator, number);
                        textEnd = specStart;
                    }
                    _specs.Enqueue(spec);
                }
                Append(line, from, textEnd, number);
                from = next;
                if (_quotes && HasOpenQuotes)
                {
                    Append(line, separator, next, number);
                    if (next < line.Length) continue;
                    return false;
                }
                CloseCell(number, textEnd, endOfLine: false);
            }
        }

        private void Append(string source, int from, int to, int number)
        {
            if (_text.Length == 0) _start = new SourcePosition(number + 1, from + 1);
            _text.Append(source, from, to - from);
            if (!_quotes) return;
            for (int i = from; i < to; i++)
            {
                char c = source[i];
                if (c == '"')
                {
                    if (_pastOpening || _openingQuotes > 0 && !_lastIsQuote) _pastOpening = true;
                    else _openingQuotes++;
                    _closingQuotes = _lastIsQuote ? _closingQuotes + 1 : 1;
                    _lastIsQuote = true;
                    continue;
                }
                _lastIsQuote = false;
                if (char.IsWhiteSpace(c)) continue;
                _pastOpening = true;
                _closingQuotes = 0;
            }
        }

        private void AppendLineEnd(string line, int number)
        {
            if (_text.Length == 0) _start = new SourcePosition(number + 1, line.Length + 1); // the place of an empty cell
            _text.Append('\n');
            _lastIsQuote = false;
        }

        // A pair of quotes is one that is escaped: a cell is open while an odd one starts it and none ends it.
        private bool HasOpenQuotes => _openingQuotes % 2 == 1 && (_pastOpening ? _closingQuotes % 2 == 0 : _openingQuotes == 1);

        /// <summary>Ends the open cell before the given place, and the row when it is full.</summary>
        private void CloseCell(int line, int column, bool endOfLine)
        {
            string text = _text.ToString();
            _text.Clear();
            _open = false;
            _openingQuotes = _closingQuotes = 0;
            _pastOpening = _lastIsQuote = false;

            var spec = _specs.Count > 0 ? _specs.Dequeue() : CellSpec.None;
            var start = _start;
            var last = text.Trim(CellSpace).Length == 0 ? start : LastCharacter(ref line, ref column);
            if (!_bars)
            {
                text = Strip(text, ref start);
                if (text.Length == 0) start = _start;
                if (_quotes && text.IndexOf('"') >= 0)
                {
                    if (text[0] == '"' && text[^1] == '"')
                    {
                        // One quote alone is an empty cell.
                        text = text.Length == 1 ? "" : text[1..^1];
                        start = new SourcePosition(start.Line, start.Column + 1);
                        column--;
                        text = Strip(text, ref start);
                        last = text.Length == 0 ? start : LastCharacter(ref line, ref column);
                    }
                    text = Squeeze(text);
                }
            }

            int repeat = spec.Repeat;
            if (repeat > MaxRepeatedCells - _repeated) repeat = 1;
            else if (repeat > 1) _repeated += repeat;
            for (int i = 1; i <= repeat; i++)
            {
                _row.Add(new TableCell(text, spec, start, last));
                _covered += spec.ColSpan;
                if (spec.RowSpan > 1)
                {
                    _heldNext += spec.ColSpan;
                    int lastRow = _rowNumber + spec.RowSpan - 1;
                    _released[lastRow] = _released.GetValueOrDefault(lastRow) + spec.ColSpan;
                }
                if (_columns >= 0 ? _covered + _held >= _columns : _lineWithCells > 0 || endOfLine && i == repeat)
                    CloseRow();
            }
        }

        private void CloseRow()
        {
            if (_columns < 0) _columns = _covered;
            if (_covered + _held > _columns)
                Warn(_row[0].Start.Line, $"A row covers {_covered + _held} columns, but the table has {_columns}; dropping the row");
            else
                Rows.Add(_row);
            _held += _heldNext;
            if (_released.TryGetValue(_rowNumber, out int freed)) _held -= freed;
            _rowNumber++;
            _row = [];
            _covered = _heldNext = 0;
        }

        private void Report()
        {
            if (_covered > 0)
            {
                // Dropped as Asciidoctor does, but the author is told that the table is malformed (#58).
                Warn(_row[0].Start.Line,
                    $"Table ended with an incomplete row: expected {_columns - _held} cell(s) but found {_covered}; dropping the incomplete row");
            }

            // A row span that still owes rows when the table ends: the rows it counts on do not exist, so the cells
            // after it were placed in the wrong columns.
            for (int r = 0; r < Rows.Count; r++)
            {
                foreach (var (_, spec, _, _) in Rows[r])
                {
                    int over = r + spec.RowSpan - Rows.Count;
                    if (over <= 0 || spec.RowSpanSource.IsNone || spec.RowSpan == 1) continue;
                    diagnostics.Add(new Diagnostic(
                        DiagnosticSeverity.Warning,
                        $"A cell spans {spec.RowSpan} rows, but the table has only {spec.RowSpan - over} row(s) from it: the span runs {over} row(s) past the end",
                        spec.RowSpanSource));
                }
            }
        }

        private void Warn(int line, string message)
        {
            var place = new SourcePosition(line, 1);
            diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, message, new SourceRange(place, place)));
        }

        /// <summary>The last character before the given place that is not a space; the place moves right behind it.</summary>
        private SourcePosition LastCharacter(ref int line, ref int column)
        {
            while (true)
            {
                while (column > 0 && Array.IndexOf(CellSpace, lines[line][column - 1]) >= 0) column--;
                if (column > 0 || line == 0) return new SourcePosition(line + 1, Math.Max(1, column));
                do line--;
                while (line > 0 && IsLineComment(lines[line]));
                column = lines[line].Length;
            }
        }
    }

    // The text without the spaces around it; start moves to its first character.
    private static string Strip(string text, ref SourcePosition start)
    {
        start = Advance(start, text, text.Length - text.TrimStart(CellSpace).Length);
        return text.Trim(CellSpace);
    }

    // The place count characters into the text that starts at start.
    private static SourcePosition Advance(SourcePosition start, string text, int count)
    {
        var (line, column) = (start.Line, start.Column);
        for (int i = 0; i < count; i++)
            (line, column) = text[i] == '\n' ? (line + 1, 1) : (line, column + 1);
        return new SourcePosition(line, column);
    }

    // Quotes that follow each other are one.
    private static string Squeeze(string text)
    {
        var result = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '"' || i == 0 || text[i - 1] != '"')
                result.Append(text[i]);
        }
        return result.ToString();
    }

    /// <summary>Reads the lines between the delimiters of a table. The places in it count from the start of the lines.</summary>
    private static TableNode ParseTable(string[] lines, int first, int end, BlockAttributes meta, TableFormat format,
        IReadOnlyDictionary<string, string> attributes, List<Diagnostic> diagnostics)
    {
        var reader = new TableReader(lines, first, end, format, diagnostics);
        reader.Read();

        var table = new TableNode
        {
            HasHeader = reader.HasHeader,
            HasFooter = meta.HasOption("footer"),
            IsAutoWidth = meta.HasOption("autowidth"),
            Columns = format.Columns,
            Stripes = Setting("stripes"),
            Grid = Setting("grid"),
            Frame = Setting("frame"),
            Width = ParseWidth(meta.Named.GetValueOrDefault("width")),
        };
        for (int r = 0; r < reader.Rows.Count; r++)
        {
            var cells = reader.Rows[r];
            var row = new TableRowNode();
            var last = SourcePosition.None;
            for (int c = 0; c < cells.Count; c++)
            {
                var cell = cells[c];
                if (last < cell.End) last = cell.End;
                // The style of a cell, then of its column. As in Asciidoctor, the cells of a row count, not the columns
                // they cover, and a header has no style.
                var style = r == 0 && reader.HasHeader ? TableCellStyle.Default
                    : cell.Spec.Style != TableCellStyle.Default ? cell.Spec.Style
                    : format.Columns is { } columns && c < columns.Count ? columns[c].Style ?? TableCellStyle.Default
                    : TableCellStyle.Default;
                row.AddChild(CreateTableCell(cell, style, attributes));
            }
            row.Source = new SourceRange(new SourcePosition(cells[0].Start.Line, 1),
                new SourcePosition(last.Line, Math.Max(1, lines[last.Line - 1].Length)));
            table.AddChild(row);
        }
        return table;

        string? Setting(string name) => meta.Named.GetValueOrDefault(name) ?? attributes.GetValueOrDefault("table-" + name);
    }

    // The number the text starts with, in percent. What is no width of a table is the whole width.
    private static int? ParseWidth(string? text)
    {
        if (text is null) return null;
        int pos = 0;
        int width = ReadNumber(text.TrimStart(), ref pos, text.TrimStart().Length);
        return width is >= 1 and <= 100 || text is "0" or "0%" ? width : 100;
    }

    private static TableCellNode CreateTableCell(TableCell cell, TableCellStyle style, IReadOnlyDictionary<string, string> attributes)
    {
        var start = cell.Start;
        string text;
        if (style is TableCellStyle.AsciiDoc or TableCellStyle.Literal)
        {
            // The indentation of the first line counts, but that of AsciiDoc only below the separator.
            int blank = 0;
            while (blank < cell.Text.Length && cell.Text[blank] == '\n') blank++;
            if (blank == 0 && style == TableCellStyle.AsciiDoc)
                text = Strip(cell.Text, ref start);
            else
            {
                text = cell.Text.Substring(blank).TrimEnd(CellSpace);
                start = Advance(start, cell.Text, blank);
            }
        }
        else
        {
            text = Strip(cell.Text, ref start);
        }
        if (text.Length == 0) start = cell.Start;

        var node = new TableCellNode
        {
            Text = text,
            Inlines = style == TableCellStyle.AsciiDoc || text.Length == 0 ? []
                : style == TableCellStyle.Literal ? [new TextInlineNode { Value = text }]
                : InlineParser.Parse(text, EffectiveNormalSubs(attributes), attributes),
            ColSpan = cell.Spec.ColSpan,
            RowSpan = cell.Spec.RowSpan,
            Alignment = cell.Spec.Alignment,
            VerticalAlignment = cell.Spec.VerticalAlignment,
            ContentStyle = style,
            Source = new SourceRange(start, text.Length == 0 ? start : cell.End),
        };
        if (style == TableCellStyle.AsciiDoc)
        {
            // The nested parse numbers its blocks from the cell text's own (1,1): they move to where the text
            // starts, so the blocks of an a| cell have a place in the document too (issue #45).
            foreach (var child in Parse(text, attributes).Document.Children)
            {
                ShiftNodeSourceToAbsolute(child, start);
                node.AddChild(child);
            }
        }
        return node;
    }

    // ── Specs of columns and cells ─────────────────────────────────────────────

    /// <summary>
    /// Parses a <c>cols</c> value: entries of <c>[N*][alignment][width][style]</c> with a comma or semicolon between
    /// them, or one number for that many equal columns. An entry that is something else is no column. Null without columns.
    /// </summary>
    private static List<TableColumnSpec>? ParseColumnSpecs(string? value)
    {
        if (value is null) return null;
        value = value.Replace(" ", "");
        var columns = new List<TableColumnSpec>();
        int digits = 0;
        int number = ReadNumber(value, ref digits, value.Length);
        if (number >= 0 && digits == value.Length)
        {
            Add(number, new TableColumnSpec { Width = 1 });
        }
        else
        {
            foreach (var entry in value.Split(value.Contains(',') ? ',' : ';'))
            {
                int pos = 0;
                int repeat = ReadNumber(entry, ref pos, entry.Length);
                if (repeat < 0 || pos == entry.Length || entry[pos] != '*') (repeat, pos) = (1, 0);
                else pos++;
                if (TryParseColumnSpec(entry, pos) is { } column) Add(repeat, column);
            }
        }
        return columns.Count > 0 ? columns : null;

        void Add(int count, TableColumnSpec column)
        {
            for (int i = 0; i < count && columns.Count < MaxTableColumns; i++)
                columns.Add(column);
        }
    }

    private static TableColumnSpec? TryParseColumnSpec(string entry, int pos)
    {
        ReadAlignment(entry, ref pos, entry.Length, out var align, out var valign);
        int width = ReadNumber(entry, ref pos, entry.Length);
        bool auto = width < 0 && pos < entry.Length && entry[pos] == '~';
        if (auto || width >= 0 && pos < entry.Length && entry[pos] == '%') pos++;
        TableCellStyle? style = null;
        if (pos < entry.Length && entry[pos] is >= 'a' and <= 'z')
        {
            if (CellStyleLetters.TryGetValue(entry[pos], out var named)) style = named;
            pos++;
        }
        return pos < entry.Length ? null : new TableColumnSpec
        {
            Width = width < 0 ? 1 : width,
            IsAutoWidth = auto,
            Alignment = align ?? TableAlignment.Left,
            VerticalAlignment = valign ?? TableVerticalAlignment.Top,
            Style = style,
        };
    }

    // The spec at the start of a line that a separator follows; next is the place after the separator.
    private static bool TryReadLeadingSpec(string line, string separator, int number, out CellSpec spec, out int next)
    {
        next = 0;
        spec = CellSpec.None;
        int at = line.IndexOf(separator, StringComparison.Ordinal);
        if (at < 0) return false;
        int start = at;
        if (string.IsNullOrWhiteSpace(line.Substring(0, at)) || TryFindCellSpec(line, 0, at, atLineStart: true, out spec, out start))
        {
            spec = Locate(spec, line, start, at, number);
            next = at + separator.Length;
            return true;
        }
        return false;
    }

    // Adds the place of the row span, whose text comes first in the spec.
    private static CellSpec Locate(CellSpec spec, string line, int start, int end, int number)
        => spec.RowSpan > 1 && line.IndexOf('.', start, end - start) is >= 0 and var dot
            ? spec with
            {
                RowSpanSource = new SourceRange(new SourcePosition(number + 1, dot + 1),
                    new SourcePosition(number + 1, line.IndexOf('+', dot) + 1)),
            }
            : spec;

    /// <summary>
    /// Finds the spec of the cell whose separator is at <paramref name="separator"/>, in the text from
    /// <paramref name="from"/>. As in Asciidoctor, a spec touches its separator and follows whitespace:
    /// in <c>| e | f</c>, <c>|e|f</c> and <c>| 2+ | f</c> the text before the second separator is
    /// content. At the start of a line the spec is all there is before the separator.
    /// </summary>
    private static bool TryFindCellSpec(string line, int from, int separator, bool atLineStart, out CellSpec spec, out int start)
    {
        start = separator;
        while (start > from && line[start - 1] is not (' ' or '\t'))
            start--;
        if (start < separator
            && (atLineStart ? string.IsNullOrWhiteSpace(line.Substring(from, start - from)) : start > from)
            && TryParseCellSpec(line, start, separator, out spec))
            return true;
        spec = CellSpec.None;
        start = separator;
        return false;
    }

    /// <summary>
    /// Parses <c>[colspan][.rowspan]+</c> or <c>repeat*</c>, then <c>[&lt;^&gt;][.&lt;^&gt;]</c>, then a style letter.
    /// False when the text is something else. A letter that names no style is read and ignored.
    /// </summary>
    private static bool TryParseCellSpec(string s, int start, int end, out CellSpec spec)
    {
        int colSpan = 1, rowSpan = 1, repeat = 1;
        var style = TableCellStyle.Default;
        int pos = start;

        // Span: digits, a dot and digits, or both, then '+' or '*'. Not a span without the sign or without a number.
        int p = pos;
        int cols = ReadNumber(s, ref p, end);
        int rows = -1;
        if (p < end && s[p] == '.')
        {
            p++;
            rows = ReadNumber(s, ref p, end);
        }
        if (p < end && s[p] is '+' or '*' && (cols >= 0 || rows >= 0))
        {
            if (s[p] == '*')
            {
                if (cols >= 0) repeat = cols;
            }
            else
            {
                if (cols > 0) colSpan = Math.Min(cols, MaxTableColumns); // converters write each column
                if (rows > 0) rowSpan = rows;
            }
            pos = p + 1;
        }

        ReadAlignment(s, ref pos, end, out var align, out var valign);
        if (pos < end && s[pos] is >= 'a' and <= 'z')
        {
            CellStyleLetters.TryGetValue(s[pos], out style);
            pos++;
        }

        spec = new CellSpec(colSpan, rowSpan, repeat, align, valign, style);
        return pos == end && end > start;
    }

    // A horizontal mark, a dot and a vertical mark, or one of them.
    private static void ReadAlignment(string s, ref int pos, int end, out TableAlignment? align, out TableVerticalAlignment? valign)
    {
        align = null;
        valign = null;
        if (pos < end && HorizontalMark(s[pos]) is { } h)
        {
            align = h;
            pos++;
            if (pos == end || s[pos] != '.') return;
            pos++;
            if (pos == end || VerticalMark(s[pos]) is not { } below) return;
            valign = below;
            pos++;
        }
        else if (pos + 1 < end && s[pos] == '.' && VerticalMark(s[pos + 1]) is { } v)
        {
            valign = v;
            pos += 2;
        }
    }

    // The digits at pos as a number, -1 when there are none. A number too long to hold stops growing.
    private static int ReadNumber(string s, ref int pos, int end)
    {
        if (pos >= end || s[pos] is < '0' or > '9') return -1;
        int value = 0;
        for (; pos < end && s[pos] is >= '0' and <= '9'; pos++)
            value = value > 100_000_000 ? value : value * 10 + (s[pos] - '0');
        return value;
    }

    private static TableAlignment? HorizontalMark(char c) => c switch
    {
        '<' => TableAlignment.Left,
        '^' => TableAlignment.Center,
        '>' => TableAlignment.Right,
        _ => null,
    };

    private static TableVerticalAlignment? VerticalMark(char c) => c switch
    {
        '<' => TableVerticalAlignment.Top,
        '^' => TableVerticalAlignment.Middle,
        '>' => TableVerticalAlignment.Bottom,
        _ => null,
    };
}
