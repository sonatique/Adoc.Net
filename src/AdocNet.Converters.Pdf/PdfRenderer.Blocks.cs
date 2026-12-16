using System.Globalization;
using AdocNet.Ast;
namespace AdocNet.Converters.Pdf;
public sealed partial class PdfRenderer
{
    /// <summary>
    /// Renders source content with syntax highlighting, wrapped as plain code is.
    /// </summary>
    private void RenderHighlightedVerbatim(PdfWriter w, string content, string language)
    {
        // The whole text at once: a comment or a string can go on over several lines.
        var tokens = Highlighting.SyntaxTokenizer.Tokenize(content, language);
        int token = 0, tokenEnd = tokens[0].Text.Length, lineStart = 0;
        foreach (var line in content.Split('\n'))
        {
            int start = lineStart;
            w.WriteWrappedVerbatimText(line, _fontMono, _codeFontSize, _codeLeading, (piece, at) => Draw(piece, start + at));
            lineStart += line.Length + 1;
        }

        void Draw(string piece, int start)
        {
            float x = w.MarginLeftValue;
            for (int done = 0; done < piece.Length;)
            {
                while (tokenEnd <= start + done) tokenEnd += tokens[++token].Text.Length;
                var part = piece.Substring(done, Math.Min(piece.Length - done, tokenEnd - start - done));
                if (_syntaxColors!.GetColor(tokens[token].Kind) is { } c) w.SetFillColor(c.R, c.G, c.B);
                else RestoreBodyFill(w);
                w.WriteText(part, _fontMono, _codeFontSize, x, w.CursorY);
                x += w.MeasureText(part, _fontMono, _codeFontSize);
                done += part.Length;
            }
            RestoreBodyFill(w);
        }
    }

    private void RenderTable(PdfWriter w, TableNode table, FootnoteState footnotes) =>
        w.Tag("Table", () => RenderTableCore(w, table, footnotes));

    /// <summary>
    /// Per table, for tagging: each cell's row span clipped to the rows left, and each row's count of
    /// columns no cell covers (an incomplete source row), filled with empty cells so every row of the
    /// structure has the same number of columns.
    /// </summary>
    private readonly Dictionary<List<PlacedCell>, int> _tagMissingCells = []; // List<T>: reference keys

    private void PrepareTableTags(List<List<PlacedCell>> grid, int colCount)
    {
        _tagMissingCells.Clear();
        var held = new int[colCount];
        for (int r = 0; r < grid.Count; r++)
        {
            int covered = held.Count(h => h > 0);
            foreach (var p in grid[r])
            {
                int rowSpan = Math.Max(1, Math.Min(p.Cell.RowSpan, grid.Count - r));
                p.TagRowSpan = rowSpan;
                covered += p.ColSpan;
                for (int s = 0; s < p.ColSpan && p.Col + s < colCount; s++)
                    if (rowSpan > 1) held[p.Col + s] = rowSpan;
            }
            _tagMissingCells[grid[r]] = Math.Max(0, colCount - covered);
            for (int c = 0; c < colCount; c++)
                if (held[c] > 0) held[c]--;
        }
    }

    /// <summary>Empty cells closing an incomplete row in the structure tree.</summary>
    private void TagMissingCells(PdfWriter w, List<PlacedCell> row, bool header)
    {
        if (!_tagMissingCells.TryGetValue(row, out int missing)) return;
        for (int i = 0; i < missing; i++) w.EndTag(w.BeginTag(header ? "TH" : "TD", attributes: header ? "/O /Table /Scope /Column" : null));
    }

    /// <summary>Table cell attributes: header scope and spans.</summary>
    private string? CellAttributes(PlacedCell cell, bool header)
    {
        var a = new System.Text.StringBuilder();
        if (header) a.Append(" /Scope /Column");
        if (cell.ColSpan > 1) a.Append(" /ColSpan ").Append(cell.ColSpan);
        int rowSpan = cell.TagRowSpan > 0 ? cell.TagRowSpan : cell.Cell.RowSpan;
        if (rowSpan > 1) a.Append(" /RowSpan ").Append(rowSpan);
        return a.Length == 0 ? null : "/O /Table" + a;
    }

    private void RenderTableCore(PdfWriter w, TableNode table, FootnoteState footnotes)
    {
        if (table.Children.Count == 0) return;

        w.EnsurePage();

        // True column count = the sum of the first row's colspans. Counting cell
        // NODES under-counts a header that uses colspans (e.g. a 13-column table
        // whose header row is "h| X 12+| Y" has only two cell nodes) — which
        // starved the trailing columns (#50).
        int colCount = ComputeColumnCount(table);
        if (colCount == 0) return;

        // Build column widths array (proportional)
        float[] colWidths = new float[colCount];
        float cellPadding = _prawnMetrics ? _tableCellPadding[3] : 4f;

        // Lay cells out on a grid, tracking rowspan occupancy so each cell knows
        // the column it truly starts in (rows beneath a rowspan shift right past
        // the occupied columns). Without this, content was attributed to the wrong
        // columns and rowspan-heavy tables over-shrank to micro-text (#50).
        var grid = BuildTableGrid(table, colCount, footnotes);
        if (w.Tagged) PrepareTableTags(grid, colCount);

        // Per-column natural / minimum widths from cells that occupy a single
        // column; a spanning cell's requirement is spread across the columns it
        // covers rather than pinning one column (#50).
        var (naturalWidths, minWidths) = ComputeSpanAwareColumnWidths(w, grid, table.HasHeader, colCount, cellPadding);

        // Check if column specs have varying weights (user explicitly set different sizes)
        bool hasVaryingWeights = false;
        if (table.Columns is { Count: > 0 })
        {
            int firstWeight = table.Columns[0].Width;
            foreach (var col in table.Columns)
            {
                if (col.Width != firstWeight)
                {
                    hasVaryingWeights = true;
                    break;
                }
            }
        }

        if (hasVaryingWeights && table.Columns is { Count: > 0 })
        {
            // User explicitly set different column widths — honour the weights, but
            // never starve a column below the width its content needs. Without this
            // floor a weight-1 column on a wide table is sized purely by its share
            // of the page and any wider word spills into the next column (#48/#50).
            int totalWeight = 0;
            foreach (var col in table.Columns)
                totalWeight += col.Width;
            if (totalWeight <= 0) totalWeight = 1;

            float[] desired = new float[colCount];
            for (int c = 0; c < colCount; c++)
            {
                int weight = c < table.Columns.Count ? table.Columns[c].Width : 1;
                desired[c] = w.ContentWidth * weight / totalWeight;
            }

            colWidths = FitWidthsToMinimums(desired, minWidths, w.ContentWidth);
        }
        else
        {
            // Auto-size columns by their natural content width (span-aware, from
            // ComputeSpanAwareColumnWidths above), with the per-column longest word
            // as a floor. Columns with prose ask for — and get — far more space than
            // columns with short identifiers (#17), and a spanning cell's width is
            // shared across its columns rather than starving one (#50).
            float totalNatural = naturalWidths.Sum();
            float totalMin = minWidths.Sum();

            if (totalNatural <= 0)
            {
                // Empty table — fall back to equal split.
                for (int c = 0; c < colCount; c++)
                    colWidths[c] = w.ContentWidth / colCount;
            }
            else if (totalMin >= w.ContentWidth)
            {
                // Even the longest words don't all fit. Scale the MINIMUM widths to
                // fill the page so columns stay proportional to what they actually
                // need; the font scale below then shrinks the text by the same
                // modest factor (~totalMin/ContentWidth). Scaling *natural* widths
                // here instead collapses columns far below their word widths and
                // makes the font scale crush the table to micro-text (#50).
                for (int c = 0; c < colCount; c++)
                    colWidths[c] = minWidths[c] * w.ContentWidth / totalMin;
            }
            else if (totalNatural <= w.ContentWidth)
            {
                // Whole table fits naturally. Scale natural widths up so the
                // table fills ContentWidth, preserving proportions.
                for (int c = 0; c < colCount; c++)
                    colWidths[c] = naturalWidths[c] * w.ContentWidth / totalNatural;
            }
            else
            {
                // Need to compress. Give each column its longest-word minimum,
                // then distribute the remainder proportional to "excess" content
                // (naturalWidth − minWidth). Columns with long prose ask for the
                // most excess and get the largest share of the slack.
                float remaining = w.ContentWidth - totalMin;
                float[] excess = new float[colCount];
                float totalExcess = 0;
                for (int c = 0; c < colCount; c++)
                {
                    excess[c] = naturalWidths[c] - minWidths[c];
                    if (excess[c] < 0) excess[c] = 0;
                    totalExcess += excess[c];
                }
                for (int c = 0; c < colCount; c++)
                {
                    colWidths[c] = minWidths[c];
                    if (totalExcess > 0)
                        colWidths[c] += remaining * excess[c] / totalExcess;
                    else
                        colWidths[c] += remaining / colCount;
                }
            }
        }

        // Final safety net against overlap: shrink the whole table's font just
        // enough that no word is wider than the column it sits in. 1.0 (no change)
        // whenever the column widths already accommodate their content — so normal
        // tables are unaffected and only genuinely over-wide tables scale down (#48).
        float fontScale = ComputeTableFontScale(w, grid, table.HasHeader, colWidths, colCount, cellPadding);
        float effFontSize = _bodyFontSize * fontScale;

        // Grid/frame lines to draw — AsciiDoc default is grid=all + frame=all, i.e.
        // full cell borders (horizontal AND vertical), honouring grid=/frame= (#59).
        var gridOpts = ParseTableGrid(table);

        int startRow = 0;
        // Header row
        if (table.HasHeader && grid.Count > 0)
        {
            w.Tag("THead", () => RenderTableHeader(w, grid[0], colWidths, cellPadding, effFontSize, table.Columns,
                gridOpts, isLastRow: grid.Count == 1));
            startRow = 1;
        }
        var tableBody = w.BeginTag("TBody");

        // Body rows — repeat header on continuation pages
        List<PlacedCell>? repeatHeader = _repeatTableHeader && table.HasHeader && startRow == 1 && grid.Count > 0
            ? grid[0] : null;

        for (int i = startRow; i < grid.Count; i++)
        {
            int pageBefore = w.CurrentPageNumber;
            w.EnsurePage();

            // If EnsurePage moved to a new page, repeat the header
            // A header repeated on a continuation page is pagination, not content.
            if (repeatHeader is not null && w.CurrentPageNumber != pageBefore)
                w.Artifact(() => RenderTableHeader(w, repeatHeader, colWidths, cellPadding, effFontSize, table.Columns,
                    gridOpts, isLastRow: false));

            // A body row is the table's first row only when there is no header.
            bool firstRow = startRow == 0 && i == 0;
            // Themed output repeats the header after a page break inside the row renderer
            // (prawn-table repeats header rows by default).
            _repeatHeaderAfterBreak = _prawnMetrics && table.HasHeader && grid.Count > 0
                ? () => w.Artifact(() => RenderTableHeader(w, grid[0], colWidths, cellPadding, effFontSize, table.Columns, gridOpts, isLastRow: false))
                : null;
            RenderTableRow(w, grid[i], colWidths, cellPadding, _fontRegular, effFontSize, table.Columns,
                gridOpts, isFirstRow: firstRow, isLastRow: i == grid.Count - 1);
            _repeatHeaderAfterBreak = null;
        }
        w.EndTag(tableBody);

        if (_prawnMetrics)
            SetNextBlockTop(w, NextBlockTop(w) - _paragraphSpacingAfter);
        else
            w.MoveCursor(_paragraphSpacingAfter);
    }

    /// <summary>
    /// A table cell placed on the column grid: its starting column, span, and the
    /// display text used for measuring/rendering. <see cref="Text"/> is resolved
    /// once when the grid is built (footnotes registered and replaced with their
    /// <c>[n]</c> marker, #57), so the repeated measure/render passes reuse it
    /// without re-registering.
    /// </summary>
    private sealed record PlacedCell(TableCellNode Cell, int Col, int ColSpan, string Text, IReadOnlyList<CellRun> Runs)
    {
        /// <summary>
        /// True when the cell contains a footnote marker, which is rendered as a
        /// superscript clickable link (the segment path) rather than plain text (#69).
        /// </summary>
        public bool HasFootnote => Runs.Any(r => r.IsMarker);

        /// <summary>Tagged output: the row span clipped to the table's remaining rows (0 = not computed).</summary>
        public int TagRowSpan { get; set; }
    }

    /// <summary>
    /// One styled run of a table cell's content. Plain text runs leave
    /// <see cref="LinkUri"/> null; a footnote marker run carries the internal link
    /// to its entry and (for the first reference) the back-link destination id, so
    /// in-cell footnote markers render like body ones — superscript and clickable (#69).
    /// </summary>
    private readonly record struct CellRun(string Text, string? LinkUri = null, string? DestId = null)
    {
        public bool IsMarker => LinkUri is not null;
    }

    /// <summary>
    /// The table's true column count: the sum of the colspans in the first row
    /// (the first row is never overlapped by a rowspan, so it always defines the
    /// full width), taking the larger of that and an explicit <c>[cols=]</c> spec.
    /// </summary>
    internal static int ComputeColumnCount(TableNode table)
    {
        int fromFirstRow = 0;
        foreach (var child in table.Children)
        {
            if (child is TableRowNode row)
            {
                foreach (var node in row.Children)
                    if (node is TableCellNode c)
                        fromFirstRow += c.ColSpan > 0 ? c.ColSpan : 1;
                break; // first row only
            }
        }
        int fromSpec = table.Columns?.Count ?? 0;
        return Math.Max(fromFirstRow, fromSpec);
    }

    /// <summary>
    /// Assigns every cell its true starting column, tracking rowspan occupancy so
    /// rows beneath a rowspan are shifted right past the columns it still holds.
    /// Returns one entry per AST row, each listing the cells placed in that row.
    /// </summary>
    private List<List<PlacedCell>> BuildTableGrid(TableNode table, int colCount, FootnoteState footnotes)
    {
        var grid = new List<List<PlacedCell>>();
        var rowsLeft = new int[colCount]; // remaining rows each column is held by a rowspan

        foreach (var child in table.Children)
        {
            if (child is not TableRowNode row) continue;

            var placed = new List<PlacedCell>();
            int col = 0;
            foreach (var node in row.Children)
            {
                if (node is not TableCellNode cell) continue;

                while (col < colCount && rowsLeft[col] > 0) col++; // skip held columns
                if (col >= colCount) break;

                int span = cell.ColSpan > 0 ? cell.ColSpan : 1;
                if (col + span > colCount) span = colCount - col;
                int rowSpan = cell.RowSpan > 0 ? cell.RowSpan : 1;

                // Resolve the cell's content once — registering any footnotes and
                // substituting their [n] marker (#57). Done here so the later
                // measure/render passes reuse it without re-registering. Runs preserve
                // footnote markers as styled spans so they can render superscript and
                // clickable like body markers (#69); Text is the plain concatenation
                // used by the (string-based) width/height measurement passes.
                // An AsciiDoc ("a") cell holds blocks: its text is their lines, one per "\n".
                var runs = cell.ContentStyle == TableCellStyle.AsciiDoc && cell.Children.Count > 0
                    ? [new CellRun(string.Join("\n", CellBlockLines(cell.Children, footnotes)))]
                    : BuildCellRuns(cell.Inlines, cell.Text ?? string.Empty, footnotes);
                string text = string.Concat(runs.Select(r => r.Text));
                placed.Add(new PlacedCell(cell, col, span, text, runs));

                if (rowSpan > 1)
                    for (int s = 0; s < span; s++)
                        rowsLeft[col + s] = rowSpan;

                col += span;
            }
            grid.Add(placed);

            // One grid row consumed: release a row of each active rowspan.
            for (int c = 0; c < colCount; c++)
                if (rowsLeft[c] > 0) rowsLeft[c]--;
        }
        return grid;
    }

    /// <summary>Wraps cell text; a "\n" (only in an AsciiDoc cell's block lines) always starts a new line.</summary>
    private static List<string> WrapCellText(PdfWriter w, string text, string font, float fontSize, float maxWidth) =>
        text.IndexOf('\n') < 0
            ? w.WrapText(text, font, fontSize, maxWidth)
            : text.Split('\n').SelectMany(part => part.Length == 0 ? [""] : w.WrapText(part, font, fontSize, maxWidth)).ToList();

    /// <summary>
    /// The blocks of an AsciiDoc ("a") table cell as plain lines: paragraphs, list items with a
    /// bullet, code lines, a nested table's rows with " | " between cells. The PDF lays a cell out
    /// as wrapped lines, not blocks, so this keeps the content readable instead of its source.
    /// </summary>
    private List<string> CellBlockLines(IEnumerable<AstNode> blocks, FootnoteState footnotes, string indent = "")
    {
        var lines = new List<string>();
        foreach (var block in blocks)
        {
            switch (block)
            {
                case ParagraphNode para:
                    lines.Add(indent + GetPlainText(para.Inlines, para.Text, footnotes).Replace('\n', ' '));
                    break;
                case SectionNode section:
                    lines.Add(indent + section.Title);
                    lines.AddRange(CellBlockLines(section.Children, footnotes, indent));
                    break;
                case ListNode list:
                    int number = 0;
                    foreach (var item in list.Children.OfType<ListItemNode>())
                    {
                        // Standard PDF fonts lack the bullet glyph (as in body lists).
                        string marker = list.ListKind != ListKind.Unordered ? $"{++number}. " : _hasTrueTypeBodyFont ? "\u2022 " : "- ";
                        lines.Add(indent + marker + GetPlainText(item.Inlines, item.Text, footnotes).Replace('\n', ' '));
                        lines.AddRange(CellBlockLines(item.Children, footnotes, indent + "  "));
                    }
                    break;
                case TableNode nested:
                    foreach (var row in nested.Children.OfType<TableRowNode>())
                        lines.Add(indent + string.Join(" | ", row.Children.OfType<TableCellNode>().Select(c =>
                            c.ContentStyle == TableCellStyle.AsciiDoc && c.Children.Count > 0
                                ? string.Join(" ", CellBlockLines(c.Children, footnotes))
                                : GetPlainText(c.Inlines, c.Text ?? string.Empty, footnotes).Replace('\n', ' '))));
                    break;
                case DelimitedBlockNode { Content: { } content } when block.Children.Count == 0:
                    lines.AddRange(content.Replace("\r", "").Split('\n').Select(l => indent + l));
                    break;
                case AdmonitionNode admonition:
                    var inner = CellBlockLines(admonition.Children, footnotes, indent);
                    if (inner.Count > 0) inner[0] = $"{AdmonitionLabelText(admonition)}: {inner[0].TrimStart()}";
                    lines.AddRange(inner);
                    break;
                default:
                    lines.AddRange(CellBlockLines(block.Children, footnotes, indent));
                    break;
            }
        }
        return lines;
    }

    /// <summary>
    /// Splits a cell's inline content into styled runs, mirroring
    /// <see cref="GetPlainText"/>'s flattening but emitting each footnote reference as
    /// its own marker run (registering the footnote once, like <see cref="GetPlainText"/>).
    /// Marker runs carry the internal link to the footnote entry and, for the first
    /// reference, the back-link destination, so they can render superscript and
    /// clickable like body markers (#69).
    /// </summary>
    private List<CellRun> BuildCellRuns(IReadOnlyList<InlineNode> inlines, string fallback, FootnoteState footnotes)
    {
        var runs = new List<CellRun>();
        var sb = new System.Text.StringBuilder();
        // Source line breaks inside a cell are whitespace, as in paragraphs — PDF text
        // operators can't render \n (it vanished or showed as a missing-glyph box).
        void Flush()
        {
            if (sb.Length > 0) { runs.Add(new CellRun(sb.Replace('\n', ' ').ToString())); sb.Clear(); }
        }

        if (inlines.Count == 0)
        {
            if (!string.IsNullOrEmpty(fallback)) runs.Add(new CellRun(fallback.Replace('\n', ' ')));
            return runs;
        }

        Append(inlines);
        Flush();
        return runs;

        void Append(IReadOnlyList<InlineNode> nodes)
        {
            foreach (var inline in nodes)
            {
                switch (inline)
                {
                    case TextInlineNode t: sb.Append(t.Value); break;
                    case StrongInlineNode s: Append(s.Children); break;
                    case EmphasisInlineNode e: Append(e.Children); break;
                    case MonospaceInlineNode m: Append(m.Children); break;
                    case HighlightInlineNode h: Append(h.Children); break;
                    case IndexTermNode term: sb.Append(string.Join(", ", term.Terms)); break;
                    case InterDocumentXrefNode other: sb.Append(InterDocumentText(other)); break;
                    case LinkInlineNode l: sb.Append(l.Url); break;
                    case InlineLinkMacroNode lm: sb.Append(lm.Label); break;
                    case InlineImageNode img: sb.Append(img.Alt); break;
                    case SuperscriptInlineNode sup: sb.Append(sup.Content); break;
                    case SubscriptInlineNode sub: sb.Append(sub.Content); break;
                    case PassthroughInlineNode pt: sb.Append(pt.Content); break;
                    // ponytail: formulas in table cells stay source text; the cell runs carry no graphics.
                    case StemInlineNode st: sb.Append(st.Content); break;
                    case CrossReferenceInlineNode xref: sb.Append(XrefText(xref)); break;
                    case FootnoteInlineNode fn:
                        Flush();
                        var (num, isFirst) = footnotes.Register(fn);
                        runs.Add(new CellRun($"[{num}]",
                            LinkUri: PdfLinkTarget.ForDestination(FootnoteDestId(num)),
                            DestId: isFirst ? FootnoteRefDestId(num) : null));
                        break;
                    case InlineMacroNode macro: sb.Append(macro.Content); break;
                }
            }
        }
    }

    /// <summary>
    /// Per-column natural (full unwrapped text) and minimum (longest unbreakable
    /// word) widths — including padding. Cells occupying a single column size that
    /// column directly; a spanning cell only raises the columns it covers when
    /// their combined width falls short of what it needs, with the shortfall spread
    /// evenly across them — so a wide spanned cell never starves a single column
    /// (#50). Header-row cells are measured with the (wider) bold font.
    /// </summary>
    private (float[] Natural, float[] Min) ComputeSpanAwareColumnWidths(
        PdfWriter w, List<List<PlacedCell>> grid, bool hasHeader, int colCount, float cellPadding)
    {
        var natural = new float[colCount];
        var min = new float[colCount];
        var spans = new List<(int Col, int Span, float Natural, float Min)>();

        for (int ri = 0; ri < grid.Count; ri++)
        {
            string font = (hasHeader && ri == 0) ? _fontBold : _fontRegular;
            foreach (var p in grid[ri])
            {
                string text = p.Text;
                float full = text.Split('\n').Max(part => w.MeasureText(part, font, _bodyFontSize)) + 2 * cellPadding;
                float word = 0;
                foreach (var wd in text.Split(' ', '\n'))
                {
                    if (wd.Length == 0) continue;
                    float ww = w.MeasureText(wd, font, _bodyFontSize) + 2 * cellPadding;
                    if (ww > word) word = ww;
                }

                if (p.ColSpan <= 1)
                {
                    if (full > natural[p.Col]) natural[p.Col] = full;
                    if (word > min[p.Col]) min[p.Col] = word;
                }
                else
                {
                    spans.Add((p.Col, p.ColSpan, full, word));
                }
            }
        }

        // Spread each spanning cell's requirement across the columns it covers.
        foreach (var (col, span, fullW, wordW) in spans)
        {
            float curNatural = 0, curMin = 0;
            for (int s = 0; s < span && col + s < colCount; s++) { curNatural += natural[col + s]; curMin += min[col + s]; }
            if (fullW > curNatural)
            {
                float add = (fullW - curNatural) / span;
                for (int s = 0; s < span && col + s < colCount; s++) natural[col + s] += add;
            }
            if (wordW > curMin)
            {
                float add = (wordW - curMin) / span;
                for (int s = 0; s < span && col + s < colCount; s++) min[col + s] += add;
            }
        }

        // Columns touched only by empty cells still need a sliver so the grid is intact.
        for (int c = 0; c < colCount; c++)
            if (natural[c] <= 0) natural[c] = 2 * cellPadding;

        return (natural, min);
    }

    /// <summary>
    /// Allocates final column widths from the user's <paramref name="desired"/>
    /// (weight-proportional) widths while guaranteeing every column is at least
    /// its <paramref name="minWidths"/>. Columns whose desired width already
    /// covers their content are left untouched (so ordinary tables are
    /// unchanged); columns that fall short borrow the shortfall from columns
    /// that have slack, proportional to that slack. When even shrinking every
    /// column to its minimum cannot fit the page, all columns are pinned to
    /// their minimum and scaled to fill the content width (the caller's font
    /// scale then shrinks the text so nothing overflows).
    /// </summary>
    internal static float[] FitWidthsToMinimums(float[] desired, float[] minWidths, float contentWidth)
    {
        int n = desired.Length;
        var widths = (float[])desired.Clone();

        float deficit = 0f; // extra width needed by columns narrower than their minimum
        float slack = 0f;   // reducible width in columns wider than their minimum
        for (int c = 0; c < n; c++)
        {
            if (desired[c] < minWidths[c])
            {
                deficit += minWidths[c] - desired[c];
                widths[c] = minWidths[c];
            }
            else
            {
                slack += desired[c] - minWidths[c];
            }
        }

        if (deficit <= 0f)
            return widths; // every column already accommodates its content

        if (deficit <= slack)
        {
            // Borrow the shortfall from columns that have room, proportional to
            // how much each can give, never dropping any below its own minimum.
            for (int c = 0; c < n; c++)
            {
                float colSlack = desired[c] - minWidths[c];
                if (colSlack > 0f)
                    widths[c] = desired[c] - deficit * (colSlack / slack);
            }
            return widths;
        }

        // The table's minimum width exceeds the page: pin to minimums and scale
        // to fill. Residual per-word overflow is absorbed by the font scale.
        float totalMin = 0f;
        for (int c = 0; c < n; c++) totalMin += minWidths[c];
        if (totalMin <= 0f) return widths;
        for (int c = 0; c < n; c++)
            widths[c] = minWidths[c] * contentWidth / totalMin;
        return widths;
    }

    /// <summary>
    /// Largest font scale (≤ 1) at which no cell's widest unbreakable word is
    /// wider than the column (or column span) it occupies, given the final
    /// <paramref name="colWidths"/>. Returns 1 when everything already fits.
    /// Header cells are measured bold. This is the last-resort guarantee that
    /// columns never visually overlap, complementing the width allocation.
    /// </summary>
    private float ComputeTableFontScale(PdfWriter w, List<List<PlacedCell>> grid, bool hasHeader, float[] colWidths, int colCount, float cellPadding)
    {
        float scale = 1f;
        for (int ri = 0; ri < grid.Count; ri++)
        {
            string font = (hasHeader && ri == 0) ? _fontBold : _fontRegular;
            foreach (var p in grid[ri])
            {
                float avail = 0f;
                for (int s = 0; s < p.ColSpan && p.Col + s < colCount; s++)
                    avail += colWidths[p.Col + s];
                avail -= 2 * cellPadding;
                if (avail <= 0f) continue;

                string text = p.Text;
                foreach (var word in text.Split(' ', '\n'))
                {
                    if (word.Length == 0) continue;
                    float ww = w.MeasureText(word, font, _bodyFontSize);
                    if (ww > avail)
                    {
                        float need = avail / ww;
                        if (need < scale) scale = need;
                    }
                }
            }
        }
        return scale;
    }

    private void RenderTableHeader(PdfWriter w, List<PlacedCell> headerRow, float[] colWidths,
        float cellPadding, float fontSize, IReadOnlyList<TableColumnSpec>? columns,
        TableGrid gridOpts, bool isLastRow)
    {
        // Measure header row height first (need it for background fill)
        var headerFont = _fontBold;
        var headerFontSize = fontSize;
        float rowHeight = MeasureRowHeight(w, headerRow, colWidths, cellPadding, headerFont, headerFontSize);

        // Draw header background if configured (themed output fills the row rect in RenderTableRow)
        if (_tableHeaderBackground is { } bg && !_prawnMetrics)
        {
            w.SetFillColor(bg.R, bg.G, bg.B);
            w.DrawRect(w.MarginLeftValue, w.CursorY - rowHeight + headerFontSize * 0.75f,
                w.ContentWidth, rowHeight, fill: true);
            w.SetFillColor(0, 0, 0);
        }

        // Set header text color (explicit, or white on dark background, or black)
        var headerFontColor = _tableHeaderFontColor
            ?? (_tableHeaderBackground is not null ? new PdfColor(1, 1, 1) : (PdfColor?)null);
        if (headerFontColor is { } fc) w.SetFillColor(fc.R, fc.G, fc.B);

        // The header is the table's first row; its grid/frame lines (including the
        // rule beneath it, drawn as the next row's top rule) are emitted by
        // RenderTableRow / DrawRowBorders, so no separate underline is needed (#59).
        RenderTableRow(w, headerRow, colWidths, cellPadding, headerFont, headerFontSize, columns,
            gridOpts, isFirstRow: true, isLastRow: isLastRow, isHeaderRow: true,
            headerBackground: _tableHeaderBackground, headerTextColor: headerFontColor);

        if (headerFontColor is not null) w.SetFillColor(0, 0, 0);
    }

    private float MeasureRowHeight(PdfWriter w, List<PlacedCell> placed, float[] colWidths,
        float cellPadding, string font, float fontSize)
    {
        int maxLines = 1;
        foreach (var p in placed)
        {
            float cellWidth = 0;
            for (int s = 0; s < p.ColSpan && p.Col + s < colWidths.Length; s++)
                cellWidth += colWidths[p.Col + s];
            var lines = WrapCellText(w, p.Text, font, fontSize, cellWidth - 2 * cellPadding + CellWrapTolerance);
            if (lines.Count > maxLines) maxLines = lines.Count;
        }
        return maxLines * _bodyLeading;
    }

    private void RenderTableRow(PdfWriter w, List<PlacedCell> placed, float[] colWidths,
        float cellPadding, string font, float fontSize, IReadOnlyList<TableColumnSpec>? columns,
        TableGrid gridOpts, bool isFirstRow, bool isLastRow, bool isHeaderRow = false,
        PdfColor? headerBackground = null, PdfColor? headerTextColor = null)
    {
        if (_prawnMetrics)
        {
            RenderPrawnTableRow(w, placed, colWidths, cellPadding, font, fontSize, columns, gridOpts,
                isFirstRow, isLastRow, isHeaderRow, headerBackground, headerTextColor);
            return;
        }

        // First pass: wrap text, and resolve each cell's absolute x from its column.
        var cellWrapped = new List<(PlacedCell Cell, List<string> Lines, float X, float CellWidth, TableAlignment? Align)>();

        foreach (var p in placed)
        {
            string text = p.Text;

            float cellX = w.MarginLeftValue;
            for (int c = 0; c < p.Col && c < colWidths.Length; c++)
                cellX += colWidths[c];

            float cellWidth = 0;
            for (int s = 0; s < p.ColSpan && p.Col + s < colWidths.Length; s++)
                cellWidth += colWidths[p.Col + s];

            var lines = WrapCellText(w, text, font, fontSize, cellWidth - 2 * cellPadding + CellWrapTolerance);

            var align = p.Cell.Alignment;
            if (align is null && columns is not null && p.Col < columns.Count)
                align = columns[p.Col].Alignment;

            cellWrapped.Add((p, lines, cellX, cellWidth, align));
        }

        // Row height = max number of lines * leading
        int maxLines = cellWrapped.Count > 0 ? cellWrapped.Max(c => c.Lines.Count) : 1;
        float rowHeight = maxLines * _bodyLeading;
        float lineStep = _bodyLeading;
        float baseY, topRuleY, bottomRuleY;

        if (_prawnMetrics)
        {
            // asciidoctor-pdf cell: padding, then lines with the table's line metrics.
            var m = MetricsFor(w, font, fontSize, _tableLineHeight);
            lineStep = m.Advance;
            rowHeight = _tableCellPadding[0] + m.FirstOffset + (maxLines - 1) * m.Advance + m.Bottom + _tableCellPadding[2];
            float rowTop = NextBlockTop(w);
            if (rowTop - rowHeight < w.MarginBottomValue && w.PageHasContent)
            {
                w.FinishPage();
                w.StartPage();
                rowTop = NextBlockTop(w);
            }
            topRuleY = rowTop;
            bottomRuleY = rowTop - rowHeight;
            baseY = rowTop - _tableCellPadding[0] - m.FirstOffset;
            if (headerBackground is { } hbg)
            {
                w.SetFillColor(hbg.R, hbg.G, hbg.B);
                w.DrawRect(w.MarginLeftValue, bottomRuleY, w.ContentWidth, rowHeight, fill: true);
                if (headerTextColor is { } htc) w.SetFillColor(htc.R, htc.G, htc.B); else RestoreBodyFill(w);
            }
        }
        else
        {
            // Check if we need a page break for this row
            if (w.CursorY - rowHeight < w.MarginBottomValue)
            {
                w.EnsurePage(); // Force new page
            }

            // Second pass: render each cell's lines at its own column x.
            baseY = w.CursorY;
            // Row border extents: the top rule sits where the previous row's bottom rule
            // sat (so rows share a boundary), the bottom rule one row-height below.
            topRuleY = baseY + _bodyLeading - 2;
            bottomRuleY = topRuleY - rowHeight;
        }

        var row = w.BeginTag("TR");
        foreach (var (cell, lines, x, cellWidth, align) in cellWrapped)
        {
            var cellTag = w.BeginTag(isHeaderRow ? "TH" : "TD", attributes: CellAttributes(cell, isHeaderRow));
            try { RenderLegacyCell(cell, lines, x, cellWidth, align); }
            finally { w.EndTag(cellTag); }
        }
        TagMissingCells(w, placed, isHeaderRow);
        w.EndTag(row);

        void RenderLegacyCell(PlacedCell cell, List<string> lines, float x, float cellWidth, TableAlignment? align)
        {
            // Cells containing a footnote render via the segment path so the marker
            // is a superscript clickable link, like body text (#69).
            if (cell.HasFootnote)
            {
                RenderCellSegments(w, cell, x, cellWidth, baseY, cellPadding, font, fontSize, align, lineStep);
                return;
            }

            float lineY = baseY;
            float availWidth = cellWidth - 2 * cellPadding + CellWrapTolerance;
            for (int li = 0; li < lines.Count; li++)
            {
                var line = lines[li];
                float textWidth = w.MeasureText(line, font, fontSize);
                bool isLastLine = li == lines.Count - 1;

                float textX = align switch
                {
                    TableAlignment.Right => x + cellWidth - cellPadding - textWidth,
                    TableAlignment.Center => x + (cellWidth - textWidth) / 2,
                    _ => x + cellPadding,
                };

                // Justify non-last lines in left-aligned cells
                if (w.JustifyText && align is null or TableAlignment.Left && !isLastLine && lines.Count > 1)
                {
                    int spaceCount = 0;
                    foreach (var ch in line)
                        if (ch == ' ') spaceCount++;
                    if (spaceCount > 0)
                    {
                        float extraSpacing = (availWidth - textWidth) / spaceCount;
                        float maxTableSpacing = w.MeasureText(" ", font, fontSize) * 2;
                        if (extraSpacing > 0 && extraSpacing <= maxTableSpacing)
                        {
                            w.WriteJustifiedText(line, font, fontSize, x + cellPadding, lineY, extraSpacing);
                            lineY -= lineStep;
                            continue;
                        }
                    }
                }

                w.WriteText(line, font, fontSize, textX, lineY);
                lineY -= lineStep;
            }
        }

        // Move cursor past the entire row
        if (_prawnMetrics)
            SetNextBlockTop(w, bottomRuleY);
        else
            w.MoveCursor(rowHeight);

        // Draw this row's grid/frame lines now (while on the correct page — a table
        // may span page breaks), span-aware: verticals fall on actual cell edges.
        DrawRowBorders(w, placed, colWidths, topRuleY, bottomRuleY, gridOpts, isFirstRow, isLastRow, isHeaderRow);
    }

    /// <summary>
    /// Renders a footnote-bearing cell as styled segments so the marker is a
    /// superscript clickable link to the footnote entry (with the entry back-linking
    /// to the first reference), matching body-text footnotes (#69). Plain runs use the
    /// cell's font; the marker uses the regular font at the reduced superscript size.
    /// Layout (row height, column widths) is still driven by the cell's plain text, so
    /// the smaller marker only ever leaves the cell with a little slack.
    /// </summary>
    private void RenderCellSegments(PdfWriter w, PlacedCell cell, float x, float cellWidth,
        float baseY, float cellPadding, string font, float fontSize, TableAlignment? align, float lineStep)
    {
        float availWidth = cellWidth - 2 * cellPadding + CellWrapTolerance;

        var segments = new List<TextSegment>(cell.Runs.Count);
        foreach (var run in cell.Runs)
        {
            if (run.IsMarker)
                segments.Add(new TextSegment(run.Text, _fontRegular, fontSize * PdfWriter.SuperscriptScale,
                    LinkUri: run.LinkUri, Superscript: true, DestId: run.DestId));
            else
                segments.Add(new TextSegment(run.Text, font, fontSize));
        }

        // Route symbols the cell font can't show (✓, ⇒, …) to the Unicode fallback
        // font, exactly as the body-text path does — a footnote in the cell must not
        // disable symbol fallback for its sibling runs (issues #52, #72).
        segments = w.ExpandSegmentsForFallback(segments);

        float lineY = baseY;
        foreach (var line in w.WrapSegments(segments, availWidth))
        {
            float lineWidth = 0;
            foreach (var seg in line)
                lineWidth += w.MeasureSegment(seg);

            float textX = align switch
            {
                TableAlignment.Right => x + cellWidth - cellPadding - lineWidth,
                TableAlignment.Center => x + (cellWidth - lineWidth) / 2,
                _ => x + cellPadding,
            };

            w.WriteTextSegments(line, textX, lineY);
            lineY -= lineStep;
        }
    }

    /// <summary>
    /// Which table grid (internal) and frame (outer) lines to draw, resolved from
    /// the table's <c>grid=</c>/<c>frame=</c> attributes (AsciiDoc default: both
    /// <c>all</c>). #59.
    /// </summary>
    private readonly record struct TableGrid(
        bool ColsInternal, bool RowsInternal,
        bool FrameTop, bool FrameBottom, bool FrameLeft, bool FrameRight)
    {
        public bool Any => ColsInternal || RowsInternal || FrameTop || FrameBottom || FrameLeft || FrameRight;
    }

    private static TableGrid ParseTableGrid(TableNode table)
    {
        string grid = (table.Grid ?? "all").Trim().ToLowerInvariant();
        string frame = (table.Frame ?? "all").Trim().ToLowerInvariant();

        bool cols = grid is "all" or "cols";
        bool rows = grid is "all" or "rows";
        bool fTopBottom = frame is "all" or "topbot" or "ends";
        bool fSides = frame is "all" or "sides";
        return new TableGrid(cols, rows, fTopBottom, fTopBottom, fSides, fSides);
    }

    /// <summary>
    /// Draws one row's contribution to the table grid: the internal column verticals
    /// (at the row's actual cell edges, so colspans aren't split), the left/right
    /// frame verticals, the row's top rule (frame for the first row, an internal
    /// row rule otherwise), and the bottom frame rule for the last row.
    /// </summary>
    private void DrawRowBorders(PdfWriter w, List<PlacedCell> placed, float[] colWidths,
        float topY, float bottomY, TableGrid g, bool isFirstRow, bool isLastRow, bool isHeaderRow = false)
    {
        if (!g.Any) return;

        float left = w.MarginLeftValue;
        float right = w.MarginLeftValue + w.ContentWidth;
        float lw = _prawnMetrics ? _tableGridWidth : 0.5f;
        if (_tableBorderColor is { } c) w.SetStrokeColor(c.R, c.G, c.B);
        else w.SetStrokeColor(0.8f, 0.8f, 0.8f);

        // Horizontal rules (themed output also draws the head border under a header row).
        if (isFirstRow ? g.FrameTop : g.RowsInternal)
            w.DrawLine(left, topY, right, topY, lw);
        if (isLastRow && g.FrameBottom)
            w.DrawLine(left, bottomY, right, bottomY, lw);
        if (_prawnMetrics && isHeaderRow && !isLastRow)
            w.DrawLine(left, bottomY, right, bottomY, _tableHeadBorderBottomWidth);

        // Vertical rules.
        if (g.FrameLeft) w.DrawLine(left, topY, left, bottomY, lw);
        if (g.FrameRight) w.DrawLine(right, topY, right, bottomY, lw);
        if (g.ColsInternal)
        {
            foreach (var p in placed)
            {
                if (p.Col <= 0) continue; // column 0's left edge is the frame
                float x = left;
                for (int col = 0; col < p.Col && col < colWidths.Length; col++)
                    x += colWidths[col];
                w.DrawLine(x, topY, x, bottomY, lw);
            }
        }

        w.SetStrokeColor(0, 0, 0);
    }

    private void RenderBlockImage(PdfWriter w, BlockImageNode image, int indentLevel)
    {
        w.EnsurePage();

        // SVG first (vector), then raster images, else a gray placeholder.
        bool vector = TryLoadSvg(image.Target, out var svg);
        ImageParser.ImageInfo raster = default;
        bool found = vector || TryLoadImage(image.Target, out raster);
        float width = w.ContentWidth, height = 60;
        if (found)
        {
            float own = vector ? svg.Width : raster.Width;
            float ratio = vector ? svg.ViewBoxHeight / svg.ViewBoxWidth : (float)raster.Height / raster.Width;
            width = ImageWidth(image, own, own * ratio, w.ContentWidth);
            height = width * ratio;
        }
        // On the next page when it doesn't fit on this one, with its caption.
        if (w.CursorY - height - (image.Title is null ? 0 : _codeLeading) < w.MarginBottomValue && w.PageHasContent)
        {
            w.FinishPage();
            w.StartPage();
        }

        if (image.Title is not null)
        {
            w.Tag("Caption", () => w.WriteWrappedText(image.Title, _fontItalic, _smallFontSize, _codeLeading));
        }
        // Taller than a whole page: as large as fits.
        float room = w.CursorY - w.MarginBottomValue;
        if (found && room > 0 && height > room)
        {
            width *= room / height;
            height = room;
        }

        // Figure with alternative text: the alt text, else the file name (and a warning).
        string alt = !string.IsNullOrWhiteSpace(image.Alt) ? image.Alt! : Path.GetFileNameWithoutExtension(image.Target);
        if (string.IsNullOrWhiteSpace(image.Alt) && w.Tagged)
            _warnings.Add($"Image '{image.Target}' has no alt text; its file name is used as the alternative text.");
        var figure = w.BeginTag("Figure", alt: alt);
        w.DrawingFigure = true;
        try
        {
            float left = w.MarginLeftValue + (w.ContentWidth - width) * image.Alignment switch { "center" => 0.5f, "right" => 1f, _ => 0f };
            if (found) w.MoveCursor(height);
            if (vector) w.DrawSvg(svg, left, w.CursorY, width, height);
            else if (found) w.DrawImage(w.EmbedImage(raster), left, w.CursorY, width, height);
            else RenderMissingImage(w, image);
        }
        finally { w.DrawingFigure = false; w.EndTag(figure); }
        w.MoveCursor(_paragraphSpacingAfter);
    }

    private void RenderMissingImage(PdfWriter w, BlockImageNode image)
    {
        w.SetFillColor(0.9f, 0.9f, 0.9f);
        w.DrawRect(w.MarginLeftValue, w.CursorY - 60, w.ContentWidth, 60, fill: true);
        w.SetFillColor(0, 0, 0);

        string label = string.IsNullOrEmpty(image.Alt) ? $"[Image: {image.Target}]" : $"[Image: {image.Alt}]";
        w.WriteText(label, _fontItalic, _bodyFontSize, w.MarginLeftValue + 8, w.CursorY - 35);
        w.MoveCursor(68f);
    }

    /// <summary>
    /// How wide an image of this size is drawn: as its width and height attributes say, else as wide as it is, and no
    /// wider than the text. It keeps its proportions: with both attributes it fits inside them.
    /// </summary>
    private static float ImageWidth(BlockImageNode image, float width, float height, float maxWidth)
    {
        float? given = ImageLength(image.Width, maxWidth);
        // ponytail: a height in percent has nothing to be a part of.
        if (ImageLength(image.Height, null) is { } tall) given = Math.Min(given ?? float.MaxValue, tall * width / height);
        return Math.Min(given ?? width, maxWidth);
    }

    /// <summary>A number of pixels (<c>300</c>, <c>300px</c>), drawn at the scale of an image without attributes, or a part of <paramref name="whole"/> (<c>50%</c>).</summary>
    private static float? ImageLength(string? value, float? whole)
    {
        var text = value?.Trim() ?? "";
        bool part = text.EndsWith("%", StringComparison.Ordinal);
        if (part) text = text.Substring(0, text.Length - 1);
        else if (text.EndsWith("px", StringComparison.OrdinalIgnoreCase)) text = text.Substring(0, text.Length - 2);
        if (!float.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out float number) || number <= 0) return null;
        return part ? whole * number / 100 : number;
    }

    /// <summary>
    /// Tries to load an SVG file from the base directory.
    /// </summary>
    private bool TryLoadSvg(string target, out SvgParser.SvgDocument svgDoc)
    {
        svgDoc = default;
        if (_baseDirectory is null) return false;
        if (!target.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return false;
        string fullPath = Path.Combine(_baseDirectory, target);
        if (!File.Exists(fullPath)) return false;
        byte[] data;
        try { data = File.ReadAllBytes(fullPath); }
        catch { return false; }
        var result = SvgParser.Parse(data);
        if (result is null) return false;
        svgDoc = result.Value;
        return true;
    }

    /// <summary>
    /// Tries to load an image file from the base directory and parse it.
    /// </summary>
    private bool TryLoadImage(string target, out ImageParser.ImageInfo info)
    {
        info = default;
        if (_baseDirectory is null) return false;
        string fullPath = Path.Combine(_baseDirectory, target);
        if (!File.Exists(fullPath)) return false;
        byte[] data;
        try { data = File.ReadAllBytes(fullPath); }
        catch { return false; }
        var result = ImageParser.TryParseJpeg(data) ?? ImageParser.TryParsePng(data);
        if (result is null) return false;
        info = result.Value;
        return true;
    }

    private void RenderBibliographyEntry(PdfWriter w, BibliographyEntryNode entry, FootnoteState footnotes)
    {
        w.EnsurePage();
        var label = entry.Label ?? entry.RefId;
        var segments = BuildInlineSegments(entry.Inlines, entry.Text, _fontRegular, _bodyFontSize, footnotes);
        segments.Insert(0, new TextSegment($"[{label}] ", _fontBold, _bodyFontSize));
        w.WriteWrappedSegments(segments, _bodyLeading);
        w.MoveCursor(_paragraphSpacingAfter / 2);
    }

    private void RenderDescriptionList(PdfWriter w, DescriptionListNode list, int indentLevel, FootnoteState footnotes)
    {
        foreach (var child in list.Children)
        {
            if (child is DescriptionItemNode item)
            {
                w.EnsurePage();

                var listItem = w.BeginTag("LI");
                // Term in bold
                var termSegments = BuildInlineSegments(item.TermInlines, item.Terms.Count > 0 ? item.Terms[0] : "", _fontBold, _bodyFontSize, footnotes);
                w.Tag("Lbl", () => w.WriteWrappedSegments(termSegments, _bodyLeading));
                var itemBody = w.BeginTag("LBody");

                // Description indented (only when present — empty when the item
                // body comes entirely from continuation blocks below).
                bool hasInlineDescription = item.DescriptionInlines.Count > 0
                    || !string.IsNullOrEmpty(item.Description);
                if (hasInlineDescription)
                {
                    var descSegments = BuildInlineSegments(item.DescriptionInlines, item.Description, _fontRegular, _bodyFontSize, footnotes);
                    w.WriteWrappedSegments(descSegments, _bodyLeading);
                }

                // Continuation blocks (source/listing blocks attached via "+",
                // nested lists, etc.) live in item.Children. Render them as
                // child blocks of the description entry — matches HTML/DocBook.
                foreach (var grandChild in item.Children)
                {
                    if (grandChild is BlockNode block)
                        RenderBlock(w, block, indentLevel, footnotes);
                }
                w.EndTag(itemBody);
                w.EndTag(listItem);
                w.MoveCursor(_paragraphSpacingAfter / 2);
            }
        }
        w.MoveCursor(_paragraphSpacingAfter);
    }

    /// <summary>The admonition's caption in capitals, as Asciidoctor PDF's default theme shows it ("NOTE", "HINWEIS").</summary>
    private string AdmonitionLabelText(AdmonitionNode admonition) => admonition.Caption(_documentAttributes).ToUpperInvariant();

    /// <summary>
    /// The admonition's label element (its text, icon glyph or drawn icon), created first so it
    /// reads first; spoken as the admonition's caption through /ActualText.
    /// </summary>
    private PdfWriter.StructElem AdmonitionLabel(PdfWriter w, AdmonitionNode admonition)
    {
        var label = w.BeginTag("P", actualText: admonition.Caption(_documentAttributes));
        w.EndTag(label);
        return label;
    }

    private void RenderAdmonition(PdfWriter w, AdmonitionNode admonition, int indentLevel, FootnoteState footnotes)
    {
        w.EnsurePage();
        if (_prawnMetrics && !_useIconAdmonitions)
        {
            RenderPrawnTextAdmonition(w, admonition, indentLevel, footnotes);
            return;
        }

        // Asciidoctor-pdf admonition layout (default theme):
        //   admonition.padding = [vertical_rhythm/3, horizontal_rhythm,
        //                          vertical_rhythm/3, horizontal_rhythm]
        //                      = [4, 12, 4, 12]
        //   icon column width = icon_size * 1.5 = 36pt (when icon_size = 24)
        //   column rule between icon column and content (base.border_color
        //   = #EEEEEE, base.border_width = 0.5pt)
        //   content column = remaining width minus right padding
        var color = AdmonitionColor(admonition.AdmonitionType);
        const float AdmonPaddingLeft = 12f;    // horizontal_rhythm
        const float IconColumnWidth = 36f;     // icon_size (24) * 1.5
        const float LabelPaddingRight = 12f;   // padding between icon column and rule
        const float ContentLeftPadding = 12f;  // padding between rule and content
        const float RuleWidth = 0.5f;          // base.border_width
        const float BarThickness = 3f;         // for text-label fallback only
        const float BarPadding = 4f;
        // X coordinate of the vertical column rule (between icon column and content).
        // Total horizontal layout per asciidoctor-pdf:
        //   [page_margin] [pad_left=12] [icon_col=36] [pad_right=12] [rule=0.5] [pad_left=12] [content]
        float ruleX = w.MarginLeftValue + AdmonPaddingLeft + IconColumnWidth + LabelPaddingRight;
        // Body content starts to the right of the rule + padding
        float labelWidth = AdmonPaddingLeft + IconColumnWidth + LabelPaddingRight + RuleWidth + ContentLeftPadding;

        float startY = w.CursorY;
        float startX = w.MarginLeftValue;

        // Compute icon vertical center upfront so the column rule (drawn after
        // body content) can be centered on it (matches asciidoctor-pdf).
        float bodyAscent = _bodyFontSize * 1.069f;
        float iconCenterY = startY - bodyAscent / 2f;

        if (_useIconAdmonitions)
        {
            // Asciidoctor-pdf renders admonition icons as Font Awesome 5 Solid glyphs
            // (fa-info-circle for NOTE, fa-exclamation-triangle for WARNING, etc.) at
            // ~24pt, in the type's accent color, with NO surrounding circle background.
            // We try to mirror that with the embedded FA font; fall back to a drawn
            // circle+glyph if FA loading failed (e.g. resource missing).
            // Icon is centered in its column (icon column width 36pt at offset 12pt).
            float iconCenterX = startX + AdmonPaddingLeft + IconColumnWidth / 2f;
            // Pick the right FA variant for this admonition (TIP uses FA Regular
            // far-lightbulb, others use FA Solid). Fall back to Solid if Regular
            // failed to load.
            bool useRegular = string.Equals(admonition.AdmonitionType, "tip", StringComparison.OrdinalIgnoreCase)
                              && _fontAwesomeRegular is not null;
            string? faFont = useRegular ? _fontAwesomeRegular : _fontAwesome;
            if (faFont is not null)
            {
                // Draw the FA glyph in the admonition's accent color, centered
                // on the body's first line baseline.
                string fa = AdmonitionFaGlyph(admonition.AdmonitionType);
                float faSize = 24f;
                w.SetFillColor(color.R, color.G, color.B);
                float gw = w.MeasureText(fa, faFont, faSize);
                // Vertical centering: glyph baseline ≈ glyph_top - cap_height. For FA
                // (cap_height ≈ 0.7 × font_size), baseline = center + 0.35×size.
                float baselineY = iconCenterY - faSize * 0.35f;
                w.InElement(AdmonitionLabel(w, admonition), () => w.WriteText(fa, faFont, faSize, iconCenterX - gw / 2f, baselineY));
            }
            else
            {
                // Fallback: drawn circle + vector glyph
                float iconRadius = 9f;
                w.InElement(AdmonitionLabel(w, admonition), () =>
                {
                    w.DrawingFigure = true; // the drawn icon is the label's content
                    w.SetFillColor(color.R, color.G, color.B);
                    w.DrawCircle(iconCenterX, iconCenterY, iconRadius, "f");
                    w.SetFillColor(1f, 1f, 1f);
                    DrawAdmonitionGlyph(w, admonition.AdmonitionType, iconCenterX, iconCenterY);
                    w.DrawingFigure = false;
                });
            }
            // Do NOT advance cursor — body text draws at startY, alongside the icon
            // (icon is in the LabelWidth gutter to the left of the indented body).
        }
        else
        {
            // Text label fallback (asciidoctor's behavior when :icons: is unset)
            var labelText = AdmonitionLabelText(admonition);
            w.SetFillColor(color.R, color.G, color.B);
            w.InElement(AdmonitionLabel(w, admonition), () => w.WriteWrappedText(labelText, _fontBold, _bodyFontSize, _bodyLeading));
        }
        w.SetFillColor(0, 0, 0);

        // Indent body content to the position right of the column rule.
        float savedIndent = w.PushIndent(labelWidth);
        if (admonition.Children.Count > 0)
        {
            foreach (var child in admonition.Children)
                RenderBlock(w, child, indentLevel, footnotes);
        }
        else
        {
            var segments = BuildInlineSegments(admonition.Inlines, admonition.Text ?? string.Empty,
                _fontRegular, _bodyFontSize, footnotes);
            w.WriteWrappedSegments(segments, _bodyLeading);
        }
        w.PopIndent(savedIndent);

        float endY = w.CursorY;
        if (_useIconAdmonitions)
        {
            // Asciidoctor-pdf draws a thin grey vertical "column rule"
            // (base.border_color = #EEEEEE, base.border_width = 0.5pt)
            // between the icon column and the content column. The rule is
            // VERTICALLY CENTERED ON THE ICON (REF measurement: rule center
            // y = icon center y to within rounding). Shift the rule so its
            // center aligns with iconCenterY while preserving its height.
            float ruleHeight = startY - endY;
            float ruleCenterCurrent = (startY + endY) / 2f;
            float ruleShift = iconCenterY - ruleCenterCurrent;
            float shiftedBottom = endY + ruleShift;
            w.SetFillColor(0xEE / 255f, 0xEE / 255f, 0xEE / 255f);
            w.DrawRect(ruleX, shiftedBottom, RuleWidth, ruleHeight, fill: true);
            w.SetFillColor(0, 0, 0);
        }
        else
        {
            // Text-label mode: thick colored accent bar in the indent gutter
            // (asciidoctor-pdf's behavior when :icons: is unset).
            float barX = startX + labelWidth - BarThickness - BarPadding;
            w.SetFillColor(color.R, color.G, color.B);
            w.DrawRect(barX, endY, BarThickness, startY - endY, fill: true);
            w.SetFillColor(0, 0, 0);
        }

        w.MoveCursor(_paragraphSpacingAfter);
    }

    /// <summary>
    /// Returns the FontAwesome 5 Solid codepoint for the given admonition type.
    /// These match asciidoctor-pdf's default theme icon mappings.
    /// </summary>
    private static string AdmonitionFaGlyph(string type) => type.ToLowerInvariant() switch
    {
        "note"      => "\uf05a", // fa-info-circle
        "tip"       => "\uf0eb", // fa-lightbulb
        "warning"   => "\uf071", // fa-exclamation-triangle
        "caution"   => "\uf06d", // fa-fire
        "important" => "\uf06a", // fa-exclamation-circle
        _           => "\uf05a", // default to info-circle
    };

    /// <summary>
    /// Draws the white glyph inside an admonition icon circle, using vector
    /// primitives (rectangles + small circles) to mimic FontAwesome's
    /// fa-info-circle / fa-warning / etc. without requiring font embedding.
    /// (cx, cy) is the circle's center; the circle radius is assumed to be 9pt.
    /// PDF y-axis: larger y = higher on page (top of icon = cy + offset).
    /// </summary>
    private static void DrawAdmonitionGlyph(PdfWriter w, string type, float cx, float cy)
    {
        switch (type.ToLowerInvariant())
        {
            case "note":
            case "tip":
                // "i" — info-style: small dot at TOP, taller bar BELOW.
                w.DrawCircle(cx, cy + 4f, 1.3f, "f");                    // dot above
                w.DrawRect(cx - 1.3f, cy - 4.5f, 2.6f, 6f, fill: true);  // bar below (y0=cy-4.5 → extends up to cy+1.5)
                break;
            case "warning":
            case "caution":
            case "important":
                // "!" — exclamation: taller bar ABOVE, small dot BELOW.
                w.DrawRect(cx - 1.3f, cy - 1.5f, 2.6f, 6f, fill: true);  // bar above (y0=cy-1.5 → extends up to cy+4.5)
                w.DrawCircle(cx, cy - 4f, 1.3f, "f");                    // dot below
                break;
            default:
                w.DrawCircle(cx, cy, 1.5f, "f");
                break;
        }
    }

    /// <summary>
    /// Returns asciidoctor-pdf's accent color for the given admonition type.
    /// These match the exact stroke_color values from asciidoctor-pdf's
    /// AdmonitionIcons constant (lib/asciidoctor/pdf/converter.rb).
    /// </summary>
    private static PdfColor AdmonitionColor(string type) => type.ToLowerInvariant() switch
    {
        "note"      => new PdfColor(0x19 / 255f, 0x40 / 255f, 0x7C / 255f), // #19407C dark navy
        "tip"       => new PdfColor(0x11 / 255f, 0x11 / 255f, 0x11 / 255f), // #111111 near-black
        "warning"   => new PdfColor(0xBF / 255f, 0x69 / 255f, 0x00 / 255f), // #BF6900 dark orange
        "caution"   => new PdfColor(0xBF / 255f, 0x34 / 255f, 0x00 / 255f), // #BF3400 red-orange
        "important" => new PdfColor(0xBF / 255f, 0x00 / 255f, 0x00 / 255f), // #BF0000 red
        _           => new PdfColor(0.5f, 0.5f, 0.5f),
    };

    // ── Inline segment building ─────────────────────────────────────────

    /// <summary>
    /// Converts inline AST nodes into styled text segments for the PDF writer.
    /// Falls back to plain text if no inlines are parsed.
    /// </summary>
    private List<TextSegment> BuildInlineSegments(
        IReadOnlyList<InlineNode> inlines, string fallbackText,
        string defaultFont, float defaultFontSize, FootnoteState footnotes)
    {
        var segments = new List<TextSegment>(Math.Max(inlines.Count, 1));

        if (inlines.Count > 0)
        {
            foreach (var inline in inlines)
                AppendInlineSegments(segments, inline, defaultFont, defaultFontSize, footnotes);
        }
        else
        {
            segments.Add(new TextSegment(fallbackText, defaultFont, defaultFontSize));
        }

        // Themed output drops zero-width spaces (Asciidoctor puts one after "..." -> ellipsis):
        // routed to a fallback font they only enlarged the line; asciidoctor-pdf output has none.
        if (_prawnMetrics)
        {
            for (int i = 0; i < segments.Count; i++)
                if (segments[i].Text.Contains('\u200B'))
                    segments[i] = segments[i] with { Text = segments[i].Text.Replace("\u200B", "") };
        }

        return segments;
    }

    /// <summary>The yellow behind marked text, as in asciidoctor-pdf's default theme.</summary>
    private static readonly PdfColor MarkBackground = new(1f, 1f, 0f);

    /// <summary>The text of a link to another document: its label, or the document's path.</summary>
    private static string InterDocumentText(InterDocumentXrefNode link) => link.Label ?? link.Path;

    private void AppendInlineSegments(List<TextSegment> segments, InlineNode node,
        string defaultFont, float defaultFontSize, FootnoteState footnotes,
        PdfColor? background = null, bool isBold = false, bool isItalic = false,
        PdfColor? color = null)
    {
        switch (node)
        {
            case HardBreakInlineNode hardBreak:
                if (hardBreak.Value.Length > 0)
                    segments.Add(new TextSegment(PdfWriter.HardBreak.ToString(), defaultFont, defaultFontSize, Background: background, Color: color));
                break;

            case TextInlineNode text:
                // Replace newlines with spaces — PDF text operators can't render \n. In a paragraph
                // with hard breaks they become hard-break marks the writer starts new lines at.
                string value = text.Value.Contains('\n')
                    ? text.Value.Replace('\n', _keepHardBreaks ? PdfWriter.HardBreak : ' ')
                    : text.Value;
                segments.Add(new TextSegment(value, defaultFont, defaultFontSize, Background: background, Color: color));
                break;

            case StrongInlineNode strong:
                foreach (var child in strong.Children)
                    AppendInlineSegments(segments, child, _fontBold, defaultFontSize, footnotes,
                        background: background, isBold: true, isItalic: isItalic);
                break;

            case EmphasisInlineNode emphasis:
                foreach (var child in emphasis.Children)
                    AppendInlineSegments(segments, child, _fontItalic, defaultFontSize, footnotes,
                        background: background, isBold: isBold, isItalic: true);
                break;

            case MonospaceInlineNode monospace:
                // Choose appropriate monospace variant based on parent formatting context
                string monoFont = ResolveMonoFont(isBold, isItalic);
                foreach (var child in monospace.Children)
                    AppendInlineSegments(segments, child, monoFont, _codeFontSize, footnotes,
                        background: _codespanBackground, isBold: isBold, isItalic: isItalic,
                        color: _codespanColor);
                break;

            case LinkInlineNode link:
                segments.Add(new TextSegment(link.Url, _fontRegular, defaultFontSize, link.Url));
                break;

            case StemInlineNode stem:
                // The source, spaces made unbreakable, is the formula's one word and its alternative text.
                if (_stemRenderer?.Render(stem.Content, stem.StemType, display: false) is { } graphic)
                    segments.Add(new TextSegment(System.Text.RegularExpressions.Regex.Replace(stem.Content, @"\s", "\u00A0"), defaultFont, defaultFontSize,
                        Color: color, Graphic: graphic));
                else
                    segments.Add(new TextSegment(stem.Content, ResolveMonoFont(isBold, isItalic), _codeFontSize,
                        Background: _codespanBackground, Color: _codespanColor));
                break;

            case InlineLinkMacroNode linkMacro:
                var linkMacroText = string.IsNullOrEmpty(linkMacro.Label) ? linkMacro.Url : linkMacro.Label;
                segments.Add(new TextSegment(linkMacroText, _fontRegular, defaultFontSize, linkMacro.Url));
                break;

            case InlineImageNode inlineImage:
                string alt = string.IsNullOrEmpty(inlineImage.Alt)
                    ? $"[image:{inlineImage.Target}]"
                    : $"[{inlineImage.Alt}]";
                segments.Add(new TextSegment(alt, _fontItalic, defaultFontSize));
                break;

            case HighlightInlineNode highlight:
                int first = segments.Count;
                foreach (var child in highlight.Children)
                    AppendInlineSegments(segments, child, defaultFont, defaultFontSize, footnotes, background, isBold, isItalic, color);
                for (int i = first; i < segments.Count; i++)
                    segments[i] = highlight.Roles is { Count: > 0 } roles
                        ? segments[i] with
                        {
                            Underline = segments[i].Underline || roles.Contains("underline"),
                            Strike = segments[i].Strike || roles.Contains("line-through"),
                        }
                        : segments[i] with { Background = segments[i].Background ?? MarkBackground };
                break;

            case SuperscriptInlineNode superscript:
                segments.Add(new TextSegment(superscript.Content, defaultFont, defaultFontSize * PdfWriter.SuperscriptScale,
                    Background: background, Color: color, Superscript: true));
                break;

            case SubscriptInlineNode subscript:
                segments.Add(new TextSegment(subscript.Content, defaultFont, defaultFontSize * PdfWriter.SuperscriptScale,
                    Background: background, Color: color, Subscript: true));
                break;

            case IndexTermNode term:
                segments.Add(new TextSegment(string.Join(", ", term.Terms), defaultFont, defaultFontSize, Background: background, Color: color));
                break;

            // ponytail: plain text; a link would need the name the other document gets as a PDF.
            case InterDocumentXrefNode other:
                segments.Add(new TextSegment(InterDocumentText(other), defaultFont, defaultFontSize, Background: background, Color: color));
                break;

            case PassthroughInlineNode passthrough:
                segments.Add(new TextSegment(passthrough.Content, defaultFont, defaultFontSize));
                break;

            case CrossReferenceInlineNode xref:
                var xrefLabel = XrefText(xref);
                // Use internal link for cross-references (resolved in WriteTo)
                segments.Add(new TextSegment(xrefLabel, defaultFont, defaultFontSize,
                    PdfLinkTarget.ForDestination(xref.Target)));
                break;

            case FootnoteInlineNode footnote:
                var (fnNum, fnFirst) = footnotes.Register(footnote);
                // Render the marker as a small superscript that links to the footnote
                // entry; the first reference also anchors the entry's back-link (#64).
                segments.Add(new TextSegment(
                    $"[{fnNum}]", defaultFont, defaultFontSize * PdfWriter.SuperscriptScale,
                    LinkUri: PdfLinkTarget.ForDestination(FootnoteDestId(fnNum)),
                    Superscript: true,
                    DestId: fnFirst ? FootnoteRefDestId(fnNum) : null));
                break;

            case InlineMacroNode macro:
                if (macro.Name == "kbd")
                    segments.Add(new TextSegment(macro.Content, _fontMono, defaultFontSize));
                else if (macro.Name == "menu")
                    segments.Add(new TextSegment($"{macro.Target} > {macro.Content}", _fontRegular, defaultFontSize));
                else if (macro.Name == "icon" && _useIconAdmonitions && _fontAwesome is not null)
                    AppendInlineIconSegments(segments, macro, defaultFontSize);
                else
                    segments.Add(new TextSegment(macro.Content, _fontRegular, defaultFontSize));
                break;
        }
    }

    /// <summary>
    /// Renders an inline `icon:name[]` macro as a FontAwesome glyph, mirroring
    /// asciidoctor-pdf's inline icon support. Looks up the icon name (e.g.
    /// "info-circle", "rocket") in the FA codepoint map and emits a single
    /// segment using the FA Solid (default) or Regular font as appropriate.
    /// </summary>
    private void AppendInlineIconSegments(List<TextSegment> segments, InlineMacroNode macro, float fontSize)
    {
        var codepoint = InlineIconCodepoint(macro.Target);
        if (codepoint is null)
        {
            // Unknown icon — fall back to literal name in regular font
            segments.Add(new TextSegment($"[{macro.Target}]", _fontRegular, fontSize));
            return;
        }
        // Asciidoctor-pdf's prawn-icon resolves icons by trying FA variants in
        // order: brands → regular → solid. For icons that exist in both Regular
        // and Solid (e.g. star, heart, user), Regular wins (outline style).
        var font = (_fontAwesomeRegular is not null && IsRegularIcon(macro.Target))
            ? _fontAwesomeRegular
            : _fontAwesome!;
        segments.Add(new TextSegment(codepoint, font, fontSize));
    }

    /// <summary>
    /// Returns true for icon names that exist in FontAwesome Regular and where
    /// the Regular variant should be preferred (matches asciidoctor-pdf's
    /// resolution order: brands → regular → solid).
    /// </summary>
    private static bool IsRegularIcon(string? name) => name?.ToLowerInvariant() switch
    {
        "lightbulb" or "lightbulb-o"
        or "bell" or "bookmark" or "building" or "calendar" or "chart-bar"
        or "check-circle" or "check-square" or "circle" or "clock" or "comment"
        or "envelope" or "file" or "flag" or "folder" or "handshake" or "heart"
        or "image" or "moon" or "newspaper" or "paper-plane" or "registered"
        or "save" or "smile" or "snowflake" or "square" or "star" or "sun"
        or "thumbs-down" or "thumbs-up" or "user"
        or "window-maximize" or "window-minimize" or "window-restore" => true,
        _ => false,
    };

    /// <summary>
    /// Maps common asciidoctor icon: macro names to FontAwesome 5 codepoints.
    /// Extend as needed; unknown names fall back to literal `[name]` text.
    /// </summary>
    private static string? InlineIconCodepoint(string? name) => name?.ToLowerInvariant() switch
    {
        null              => null,
        "info-circle"     => "\uf05a",
        "info"            => "\uf129",
        "lightbulb"       => "\uf0eb",
        "lightbulb-o"     => "\uf0eb",
        "warning"         => "\uf071",
        "exclamation-triangle" => "\uf071",
        "exclamation-circle"   => "\uf06a",
        "fire"            => "\uf06d",
        "check"           => "\uf00c",
        "check-square"    => "\uf14a",
        "square"          => "\uf0c8",
        "times"           => "\uf00d",
        "rocket"          => "\uf135",
        "cog"             => "\uf013",
        "user"            => "\uf007",
        "home"            => "\uf015",
        "bookmark"        => "\uf02e",
        "tag"             => "\uf02b",
        "tags"            => "\uf02c",
        "link"            => "\uf0c1",
        "globe"           => "\uf0ac",
        "search"          => "\uf002",
        "envelope"        => "\uf0e0",
        "phone"           => "\uf095",
        "calendar"        => "\uf073",
        "clock-o"         => "\uf017",
        "clock"           => "\uf017",
        "star"            => "\uf005",
        "heart"           => "\uf004",
        "thumbs-up"       => "\uf164",
        "thumbs-down"     => "\uf165",
        _                 => null,
    };

    /// <summary>
    /// Resolves the appropriate monospace font variant based on the parent formatting context.
    /// Matches Asciidoctor behavior where codespans inherit bold/italic from surrounding text.
    /// </summary>
    private string ResolveMonoFont(bool isBold, bool isItalic)
    {
        if (isBold && isItalic) return _fontMonoBoldItalic;
        if (isBold) return _fontMonoBold;
        if (isItalic) return _fontMonoItalic;
        return _fontMono;
    }
}
