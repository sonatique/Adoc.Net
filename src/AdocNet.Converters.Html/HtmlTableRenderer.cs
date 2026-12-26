using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AdocNet;
using AdocNet.Ast;
using AdocNet.Parser;

namespace AdocNet.Converters.Html;

public sealed partial class HtmlRenderer
{
    private void RenderTable(StringBuilder sb, TableNode table, bool useIconFont, FootnoteState footnotes, SectionNumberingContext secCtx, HtmlRenderState state)
    {
        sb.Append("<table");
        if (table.Id is not null)
        {
            sb.Append(" id=\"");
            EscapeTo(sb, table.Id);
            sb.Append('"');
        }

        var classes = $"tableblock frame-{(table.Frame == "topbot" ? "ends" : table.Frame ?? "all")} grid-{table.Grid ?? "all"}";
        if (table.Stripes is not null) classes += " stripes-" + table.Stripes;
        string? style = null;
        if (table.IsAutoWidth && table.Width is null) classes += " fit-content";
        else if (table.Width is { } percent and not 100) style = $" style=\"width: {percent}%;\"";
        else classes += " stretch";
        AppendRoleClasses(sb, table, classes);
        sb.Append(style).Append(">\n");

        if (table.Title is not null)
        {
            sb.Append("<caption class=\"title\">");
            AppendTitleText(sb, table.Title, footnotes, state,
                BlockCaption.For(table, state.DocumentAttributes, "table-caption", "Table", ref state.TableCounter));
            sb.Append("</caption>\n");
        }

        if (table.Children.Count == 0)
        {
            sb.Append("</table>\n");
            return;
        }

        sb.Append("<colgroup>\n");
        var widths = table.ColumnWidths();
        for (int c = 0; c < widths.Length; c++)
        {
            if (table.IsAutoWidth || table.ColumnOf(c) is { IsAutoWidth: true })
                sb.Append("<col>\n");
            else
                sb.Append("<col style=\"width: ").Append(widths[c].ToString("0.####", CultureInfo.InvariantCulture)).Append("%;\">\n");
        }
        sb.Append("</colgroup>\n");

        int startRow = 0;
        if (table.HasHeader && table.Children.Count > 0)
        {
            sb.Append("<thead>\n");
            if (table.Children[0] is TableRowNode headerRow)
                RenderTableRow(sb, headerRow, "th", table, useIconFont, footnotes, secCtx, state);
            sb.Append("</thead>\n");
            startRow = 1;
        }

        int endRow = table.Children.Count;
        if (table.HasFooter && table.Children.Count > startRow)
            endRow = table.Children.Count - 1;

        if (endRow > startRow)
        {
            sb.Append("<tbody>\n");
            for (int i = startRow; i < endRow; i++)
            {
                if (table.Children[i] is TableRowNode row)
                    RenderTableRow(sb, row, "td", table, useIconFont, footnotes, secCtx, state);
            }
            sb.Append("</tbody>\n");
        }

        if (table.HasFooter && table.Children.Count > startRow)
        {
            sb.Append("<tfoot>\n");
            if (table.Children[^1] is TableRowNode footerRow)
                RenderTableRow(sb, footerRow, "td", table, useIconFont, footnotes, secCtx, state);
            sb.Append("</tfoot>\n");
        }

        sb.Append("</table>\n");
    }

    private void RenderTableRow(StringBuilder sb, TableRowNode row, string cellTag,
        TableNode table, bool useIconFont, FootnoteState footnotes, SectionNumberingContext secCtx, HtmlRenderState state)
    {
        sb.Append("<tr>\n");
        int cellIndex = 0;
        foreach (var child in row.Children)
        {
            if (child is TableCellNode cell)
            {
                // Header style overrides cell tag to <th>
                var effectiveTag = cell.ContentStyle == TableCellStyle.Header ? "th" : cellTag;

                sb.Append('<');
                sb.Append(effectiveTag);

                // The cell's own alignment, then that of its column.
                var column = table.ColumnOf(cellIndex++);
                var hAlign = cell.Alignment ?? column?.Alignment;
                var vAlign = cell.VerticalAlignment ?? column?.VerticalAlignment;

                // Asciidoctor emits class before colspan/rowspan
                var hAlignClass = hAlign switch
                {
                    TableAlignment.Center => "halign-center",
                    TableAlignment.Right => "halign-right",
                    _ => "halign-left",
                };
                var vAlignClass = vAlign switch
                {
                    TableVerticalAlignment.Middle => "valign-middle",
                    TableVerticalAlignment.Bottom => "valign-bottom",
                    _ => "valign-top",
                };
                sb.Append($" class=\"tableblock {hAlignClass} {vAlignClass}\"");

                if (cell.ColSpan > 1)
                {
                    sb.Append(" colspan=\"");
                    sb.Append(cell.ColSpan);
                    sb.Append('"');
                }

                if (cell.RowSpan > 1)
                {
                    sb.Append(" rowspan=\"");
                    sb.Append(cell.RowSpan);
                    sb.Append('"');
                }

                sb.Append('>');

                // A header row has no styles; an h| cell in another row is a body cell in a <th>.
                if (cellTag == "th")
                    RenderInlines(sb, cell.Inlines, cell.Text, footnotes, state);
                else
                    RenderCellContent(sb, cell, useIconFont, footnotes, secCtx, state);

                sb.Append("</");
                sb.Append(effectiveTag);
                sb.Append(">\n");
            }
        }
        sb.Append("</tr>\n");
    }

    private void RenderCellContent(StringBuilder sb, TableCellNode cell, bool useIconFont, FootnoteState footnotes,
        SectionNumberingContext secCtx, HtmlRenderState state)
    {
        if (cell.ContentStyle == TableCellStyle.AsciiDoc && (cell.Children.Count > 0 || cell.Paragraphs().Count == 0))
        {
            // A document of its own, which shows its footnotes itself.
            int earlier = footnotes.Footnotes.Count;
            sb.Append("<div class=\"content\">");
            foreach (var block in cell.Children)
                RenderBlock(sb, block, useIconFont, footnotes, secCtx, state);
            RenderFootnotesSection(sb, footnotes, state, earlier);
            if (sb[sb.Length - 1] == '\n') sb.Length--;
            sb.Append("</div>");
            return;
        }

        if (cell.ContentStyle == TableCellStyle.Literal)
        {
            sb.Append("<div class=\"literal\"><pre>");
            RenderInlines(sb, cell.Inlines, cell.Text, footnotes, state);
            sb.Append("</pre></div>");
            return;
        }

        var paragraphs = cell.Paragraphs();
        for (int i = 0; i < paragraphs.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append("<p class=\"tableblock\">");
            foreach (var inline in paragraphs[i])
                RenderInline(sb, inline, footnotes, state);
            sb.Append("</p>");
        }
    }
}
