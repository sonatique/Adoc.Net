using AdocNet.Ast;

namespace AdocNet.Converters.Pdf;

// Table rows. All rows are measured before the first is drawn, so that a cell over several rows
// can use the height of them all, and go on at the top of the next page when they do.
public sealed partial class PdfRenderer
{
    /// <summary>A line of a cell: its baseline below the cell's top when it is the first drawn, or below the line before; and the cell's height below it when it is the last.</summary>
    private readonly record struct CellLine(float First, float Step, float Below);

    /// <summary>A placed cell's text, wrapped to its width, and how much of it is drawn.</summary>
    private sealed class CellLayout(PlacedCell cell, int row, float x, float width)
    {
        public PlacedCell Cell { get; } = cell;
        public float X { get; } = x;
        public float Width { get; } = width;
        public int LastRow { get; } = row + cell.RowSpan - 1;
        public TableAlignment? Align { get; init; }

        /// <summary>Text of one font without links; null when the cell has <see cref="Segments"/>.</summary>
        public List<string>? Plain { get; init; }
        public List<List<TextSegment>> Segments { get; init; } = [];
        public required IReadOnlyList<CellLine> Lines { get; init; }

        /// <summary>The first line not drawn yet, and the row to draw it from (the first of a new page).</summary>
        public int NextLine { get; set; }
        public int NextRow { get; set; } = row;
        public PdfWriter.StructElem? Tag { get; set; }

        /// <summary>The height of the lines not drawn yet, up to <paramref name="end"/>.</summary>
        public float Height(int end)
        {
            if (end <= NextLine) return 0;
            float height = Lines[NextLine].First;
            for (int i = NextLine + 1; i < end; i++) height += Lines[i].Step;
            return height + Lines[end - 1].Below;
        }
    }

    private sealed class RowLayout(List<PlacedCell> placed, List<CellLayout> cells)
    {
        public List<PlacedCell> Placed { get; } = placed;
        public List<CellLayout> Cells { get; } = cells;
        public float Height { get; set; }
    }

    /// <summary>White on a background that has no text colour of its own; null for the body's.</summary>
    private PdfColor? HeaderTextColor =>
        _tableHeaderFontColor ?? (_tableHeaderBackground is not null ? new PdfColor(1, 1, 1) : null);

    private List<RowLayout> LayOutRows(PdfWriter w, List<List<PlacedCell>> grid, float[] colWidths, float cellPadding,
        float fontSize, FootnoteState footnotes)
    {
        var rows = grid.Select((placed, r) => new RowLayout(placed,
            placed.Select(p => LayOutCell(w, p, r, colWidths, cellPadding, fontSize, footnotes)).ToList())).ToList();
        float emptyRow = LineOf(w, [], _fontRegular, fontSize) is var line ? line.First + line.Below : 0;
        foreach (var row in rows)
            row.Height = row.Cells.Where(c => c.Cell.RowSpan == 1).Select(c => c.Height(c.Lines.Count)).DefaultIfEmpty(emptyRow).Max();
        for (int r = 0; r < rows.Count; r++)
            foreach (var cell in rows[r].Cells)
                MakeRoom(rows, cell, r);
        return rows;
    }

    /// <summary>Makes the last row of a cell higher when its rows from <paramref name="from"/> on are too low for its text.</summary>
    private static void MakeRoom(List<RowLayout> rows, CellLayout cell, int from)
    {
        float missing = cell.Height(cell.Lines.Count);
        for (int r = from; r <= cell.LastRow; r++) missing -= rows[r].Height;
        if (missing > 0.01f) rows[cell.LastRow].Height += missing;
    }

    private CellLayout LayOutCell(PdfWriter w, PlacedCell p, int row, float[] colWidths, float cellPadding,
        float fontSize, FootnoteState footnotes)
    {
        string font = p.IsHeader ? _fontBold : _fontRegular;
        float x = w.MarginLeftValue;
        for (int c = 0; c < p.Col && c < colWidths.Length; c++) x += colWidths[c];
        float width = 0;
        for (int c = 0; c < p.ColSpan && p.Col + c < colWidths.Length; c++) width += colWidths[p.Col + c];
        float wrapWidth = width - 2 * cellPadding + CellWrapTolerance;
        var align = p.Cell.Alignment ?? p.Column?.Alignment;

        var segments = new List<TextSegment>();
        foreach (var paragraph in p.Cell.ContentStyle == TableCellStyle.AsciiDoc ? [p.Cell.Inlines] : p.Cell.Paragraphs())
        {
            // An empty line between paragraphs.
            if (segments.Count > 0) segments.Add(new TextSegment(new string(PdfWriter.HardBreak, 2), font, fontSize));
            segments.AddRange(BuildInlineSegments(paragraph, p.Text, font, fontSize, footnotes));
        }
        if (!_prawnMetrics)
        {
            if (!segments.Any(sg => sg.LinkUri is not null))
            {
                var plain = WrapCellText(w, p.Text, font, fontSize, wrapWidth);
                return new CellLayout(p, row, x, width) { Align = align, Plain = plain, Lines = plain.Select(_ => LineOf(w, [], font, fontSize)).ToList() };
            }
            // One font, as the column widths are measured for and as cells without a link have.
            segments = segments.Select(sg => sg with { Font = font, FontSize = sg.Rise == 0 ? fontSize : sg.FontSize, Color = null, Background = null }).ToList();
        }

        // Every run without a colour of its own has the header's, also links: theirs may not show on its background.
        if (p.IsHeader && HeaderTextColor is { } color)
            segments = segments.Select(sg => sg.Color is null ? sg with { Color = color } : sg).ToList();
        // The lines of a literal cell and an AsciiDoc cell's block lines ("\n"-separated) each start a new line.
        var parts = p.Cell.ContentStyle is TableCellStyle.AsciiDoc or TableCellStyle.Literal && p.Text.IndexOf('\n') >= 0
            ? p.Text.Split('\n').Select(part => new List<TextSegment> { segments[0] with { Text = part } })
            : PdfWriter.SplitAtHardBreaks(segments);
        var lines = parts.SelectMany(part => Wrap(part) is { Count: > 0 } l ? l : [[]]).ToList();
        if (lines.Count == 0) lines.Add([]);
        return new CellLayout(p, row, x, width) { Align = align, Segments = lines, Lines = lines.Select(l => LineOf(w, l, font, fontSize)).ToList() };

        List<List<TextSegment>> Wrap(List<TextSegment> text) => w.WrapSegments(w.ExpandSegmentsForFallback(text), wrapWidth);
    }

    /// <summary>
    /// Where a line of a cell goes. Themed output is laid out like prawn-table (measured with Noto Serif,
    /// line gap 0, Calibri, gap 0.221 em, and Courier New lines inside Calibri cells): the first baseline is
    /// the cell font's line gap and the line's largest ascender below the padding; each following line adds
    /// its height (the largest ascender + descender + gap of its fonts) plus leading; the content ends at the
    /// last line's descender + gap.
    /// </summary>
    private CellLine LineOf(PdfWriter w, List<TextSegment> line, string font, float fontSize)
    {
        if (!_prawnMetrics) return new CellLine(_bodyLeading - 2, _bodyLeading, 2);

        // Whitespace-only fragments left at a wrap point don't size the line.
        var sizing = line.Where(sg => !string.IsNullOrWhiteSpace(sg.Text)).ToList();
        if (sizing.Count == 0) sizing.Add(new TextSegment("", font, fontSize));
        float asc = 0, below = 0, height = 0;
        foreach (var seg in sizing)
        {
            var (a, d, g) = FontMetrics(w, seg.Font);
            asc = Math.Max(asc, a * seg.FontSize);
            below = Math.Max(below, (d + g) * seg.FontSize);
            height = Math.Max(height, (a + d + g) * seg.FontSize);
        }
        return new CellLine(_tableCellPadding[0] + FontMetrics(w, font).Gap * fontSize + asc,
            height + (_tableLineHeight - 1f) * fontSize, below + _tableCellPadding[2]);
    }

    /// <summary>Distance from a row's top rule down to the writer's cursor.</summary>
    private float RowTopOffset => _prawnMetrics ? _bodyFirstOffset : _bodyLeading - 2;

    /// <summary>
    /// Whether a row goes on the next page: in themed output when it does not fit, else (as the plain
    /// layout always did) when its first line does not.
    /// </summary>
    private bool RowBreaks(PdfWriter w, float top, float height) =>
        top - (_prawnMetrics ? height : RowTopOffset) < w.MarginBottomValue;

    private void RenderTableRows(PdfWriter w, List<RowLayout> rows, bool hasHeader, float[] colWidths, float cellPadding,
        float fontSize, TableGrid gridOpts)
    {
        var held = new List<CellLayout>(); // cells of rows above that go on in the current one
        PdfWriter.StructElem? section = null;
        for (int r = 0; r < rows.Count; r++)
        {
            foreach (var cell in held)
                if (cell.NextRow == r) MakeRoom(rows, cell, r);

            bool breaks = w.NeedsNewPage() || _prawnMetrics && w.PageHasContent && RowBreaks(w, w.CursorY + RowTopOffset, rows[r].Height);
            if (breaks)
            {
                if (r > 0 && gridOpts.RowsInternal) DrawRowRules(w, w.CursorY + RowTopOffset, []);
                w.FinishPage();
                w.StartPage();
                // prawn-table repeats the header by default. Repeated it is pagination, not content.
                if (r > 0 && hasHeader && (_prawnMetrics || _repeatTableHeader))
                {
                    foreach (var cell in rows[0].Cells) (cell.NextLine, cell.NextRow) = (0, 0);
                    w.Artifact(() => DrawRow(0, [], false));
                }
            }
            if (r == 0 || r == 1 && hasHeader)
            {
                if (section is not null) w.EndTag(section);
                section = w.BeginTag(r == 0 && hasHeader ? "THead" : "TBody");
            }
            DrawRow(r, held, breaks);

            held.AddRange(rows[r].Cells);
            held.RemoveAll(c => c.LastRow <= r);
            held.Sort((a, b) => a.Cell.Col.CompareTo(b.Cell.Col));
        }
        if (section is not null) w.EndTag(section);
        if (hasHeader && rows.Count == 1) w.EndTag(w.BeginTag("TBody"));

        void DrawRow(int r, List<CellLayout> above, bool newPage)
        {
            bool isHeaderRow = hasHeader && r == 0;
            float top = w.CursorY + RowTopOffset, height = rows[r].Height, bottom = top - height;

            if (isHeaderRow && _tableHeaderBackground is { } headerColor)
            {
                w.SetFillColor(headerColor.R, headerColor.G, headerColor.B);
                w.DrawRect(w.MarginLeftValue, _prawnMetrics ? bottom : w.CursorY - height + fontSize * 0.75f, w.ContentWidth, height, fill: true);
            }
            // The part of each cell on this page: its rows that fit, and its lines that fit in them.
            var parts = new List<(CellLayout Cell, int First, int End)>();
            foreach (var cell in above.Where(c => newPage || c.NextRow == r).Concat(rows[r].Cells))
            {
                int last = r;
                float partBottom = bottom;
                while (last < cell.LastRow && !RowBreaks(w, partBottom, rows[last + 1].Height)) partBottom -= rows[++last].Height;
                int end = cell.Lines.Count;
                if (last < cell.LastRow)
                    while (end > cell.NextLine && cell.Height(end) > top - partBottom + 0.01f) end--;
                if (cell.Cell.IsHeader && !isHeaderRow && _tableHeaderBackground is { } bg)
                {
                    w.SetFillColor(bg.R, bg.G, bg.B);
                    w.DrawRect(cell.X, partBottom, cell.Width, top - partBottom, fill: true);
                }
                parts.Add((cell, cell.NextLine, end));
                (cell.NextLine, cell.NextRow) = (end, last + 1);
            }
            RestoreBodyFill(w);

            int continued = parts.Count - rows[r].Cells.Count;
            foreach (var (cell, first, end) in parts.Take(continued))
                w.InElement(cell.Tag!, () => DrawCellLines(w, cell, first, end, top, cellPadding, fontSize));
            var rowTag = w.BeginTag("TR");
            foreach (var (cell, first, end) in parts.Skip(continued))
            {
                cell.Tag = w.BeginTag(cell.Cell.IsHeader ? "TH" : "TD", attributes: CellAttributes(cell.Cell, isHeaderRow));
                try { DrawCellLines(w, cell, first, end, top, cellPadding, fontSize); }
                finally { w.EndTag(cell.Tag); }
            }
            TagMissingCells(w, rows[r].Placed, isHeaderRow);
            w.EndTag(rowTag);

            w.SetCursor(bottom - RowTopOffset);
            DrawRowBorders(w, rows[r].Cells, above, top, bottom, gridOpts, isFirstRow: r == 0, isLastRow: r == rows.Count - 1, isHeaderRow, newPage);
        }
    }

    private void DrawCellLines(PdfWriter w, CellLayout cell, int first, int end, float top, float cellPadding, float fontSize)
    {
        string font = cell.Cell.IsHeader ? _fontBold : _fontRegular;
        var color = cell.Cell.IsHeader ? HeaderTextColor : null;
        float baseline = top;
        for (int i = first; i < end; i++)
        {
            baseline -= i == first ? cell.Lines[i].First : cell.Lines[i].Step;
            // Each line: drawing a run of another colour leaves the body's.
            if (color is { } c) w.SetFillColor(c.R, c.G, c.B);
            if (cell.Plain is not null)
            {
                DrawPlainLine(cell.Plain[i], baseline, isLastLine: i == cell.Plain.Count - 1);
                continue;
            }
            var line = cell.Segments[i];
            if (line.Count > 0) w.WriteTextSegments(line, TextX(line.Sum(w.MeasureSegment)), baseline);
        }
        if (color is not null) RestoreBodyFill(w);

        float TextX(float textWidth) => cell.Align switch
        {
            TableAlignment.Right => cell.X + cell.Width - cellPadding - textWidth,
            TableAlignment.Center => cell.X + (cell.Width - textWidth) / 2,
            _ => cell.X + cellPadding,
        };

        void DrawPlainLine(string line, float y, bool isLastLine)
        {
            float textWidth = w.MeasureText(line, font, fontSize);
            // Justify non-last lines in left-aligned cells
            if (w.JustifyText && cell.Align is null or TableAlignment.Left && !isLastLine)
            {
                int spaces = line.Count(ch => ch == ' ');
                float extra = spaces == 0 ? 0 : (cell.Width - 2 * cellPadding + CellWrapTolerance - textWidth) / spaces;
                if (extra > 0 && extra <= w.MeasureText(" ", font, fontSize) * 2)
                {
                    w.WriteJustifiedText(line, font, fontSize, cell.X + cellPadding, y, extra);
                    return;
                }
            }
            w.WriteText(line, font, fontSize, TextX(textWidth), y);
        }
    }

    /// <summary>
    /// Draws one row's part of the table grid: its top rule (the frame's for the first row), not through
    /// the cells that go on from <paramref name="above"/> unless the row starts a page; the left edge of
    /// each cell in it; the frame's sides; and the bottom rule of the last row.
    /// </summary>
    private void DrawRowBorders(PdfWriter w, List<CellLayout> cells, List<CellLayout> above,
        float topY, float bottomY, TableGrid g, bool isFirstRow, bool isLastRow, bool isHeaderRow, bool newPage)
    {
        float left = w.MarginLeftValue;
        float right = w.MarginLeftValue + w.ContentWidth;
        float lw = _prawnMetrics ? _tableGridWidth : 0.5f;

        // Horizontal rules (themed output also draws the head border under a header row).
        if (isFirstRow ? g.FrameTop : g.RowsInternal)
            DrawRowRules(w, topY, newPage ? [] : above);
        SetGridColor(w);
        if (isLastRow && g.FrameBottom)
            w.DrawLine(left, bottomY, right, bottomY, lw);
        if (_prawnMetrics && isHeaderRow && !isLastRow && g.Any)
            w.DrawLine(left, bottomY, right, bottomY, _tableHeadBorderBottomWidth);

        if (g.FrameLeft) w.DrawLine(left, topY, left, bottomY, lw);
        if (g.FrameRight) w.DrawLine(right, topY, right, bottomY, lw);
        if (g.ColsInternal)
            foreach (var cell in cells.Concat(above))
                if (cell.Cell.Col > 0) // column 0's left edge is the frame
                    w.DrawLine(cell.X, topY, cell.X, bottomY, lw);
        w.SetStrokeColor(0, 0, 0);
    }

    /// <summary>A rule over the table's width, with gaps at <paramref name="gaps"/> (in column order).</summary>
    private void DrawRowRules(PdfWriter w, float y, List<CellLayout> gaps)
    {
        SetGridColor(w);
        float lw = _prawnMetrics ? _tableGridWidth : 0.5f;
        float x = w.MarginLeftValue, right = x + w.ContentWidth;
        foreach (var gap in gaps)
        {
            if (gap.X > x + 0.01f) w.DrawLine(x, y, gap.X, y, lw);
            x = gap.X + gap.Width;
        }
        if (right > x + 0.01f) w.DrawLine(x, y, right, y, lw);
        w.SetStrokeColor(0, 0, 0);
    }

    private void SetGridColor(PdfWriter w)
    {
        var c = _tableBorderColor ?? new PdfColor(0.8f, 0.8f, 0.8f);
        w.SetStrokeColor(c.R, c.G, c.B);
    }

    /// <summary>The table's title above it, numbered like the HTML's, on the page of the table's first rows.</summary>
    private void RenderTableTitle(PdfWriter w, TableNode table, float firstRowsHeight)
    {
        if (table.Title is null) return;
        string title = BlockCaption.For(table, _documentAttributes, "table-caption", "Table", ref _nextTable) + table.Title;
        int lines = w.WrapText(title, _fontItalic, _smallFontSize, w.ContentWidth).Count;
        float below = _smallFontSize * 0.3f + 4f; // the last line's descenders and a gap
        float height = (lines - 1) * _codeLeading + below + firstRowsHeight;
        if (w.CursorY - height < w.MarginBottomValue && w.PageHasContent)
        {
            w.FinishPage();
            w.StartPage();
        }
        w.Tag("Caption", () => w.WriteWrappedText(title, _fontItalic, _smallFontSize, _codeLeading));
        w.SetCursor(w.CursorY + _codeLeading - below - RowTopOffset);
    }
}
