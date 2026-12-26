using System.Linq;
using AdocNet.Ast;

namespace AdocNet.Emitter;

internal static class TableEmitter
{
    public static void Emit(TableNode table, EmitContext ctx)
    {
        if (!string.IsNullOrEmpty(table.Title))
        {
            ctx.Output.Append('.');
            ctx.Output.Append(table.Title);
            ctx.Output.Append('\n');
        }

        BlockAttributesEmitter.Emit(table, ctx);
        EmitTableAttributesLine(table, ctx);

        ctx.Output.Append("|===\n");

        var rows = table.Children.OfType<TableRowNode>().ToList();
        for (int r = 0; r < rows.Count; r++)
        {
            EmitRow(rows[r], ctx);
            // Asciidoctor signals the implicit header by a blank line after
            // the first row when [options="header"] is set.
            if (r == 0 && table.HasHeader && rows.Count > 1)
                ctx.Output.Append('\n');
        }

        ctx.Output.Append("|===\n");
    }

    internal static void EmitRow(TableRowNode row, EmitContext ctx)
    {
        foreach (var child in row.Children)
        {
            if (child is not TableCellNode cell) continue;
            EmitCell(cell, ctx);
        }
        ctx.Output.Append('\n');
    }

    internal static void EmitCell(TableCellNode cell, EmitContext ctx)
    {
        bool hasPrefix = cell.ColSpan > 1 || cell.RowSpan > 1
            || cell.Alignment is not null || cell.VerticalAlignment is not null
            || cell.ContentStyle != TableCellStyle.Default;

        // A span/style prefix is only recognised when whitespace precedes it:
        // `aa|` is plain text where `a a|` is style `a` plus content `a`. The
        // separator is needed after cell content *and* after a bare `|` (an
        // empty spanned cell, e.g. `4+|` followed by `2+|Total`), where the
        // following prefix would otherwise be read as the empty cell's
        // content and the row would come out short.
        if (hasPrefix && ctx.Output.Length > 0)
        {
            char prev = ctx.Output[ctx.Output.Length - 1];
            if (prev != ' ' && prev != '\t')
                ctx.Output.Append(' ');
        }
        else if (EndsLikeCellSpec(ctx.Output))
        {
            // Text that ends in what reads as a spec (`x a`, `x 2+`, `x ^`) must not touch
            // the next separator, or the parser takes it away from the cell.
            ctx.Output.Append(' ');
        }

        // Span / alignment / style prefix. Order matters for the parser:
        // colspan, [.rowspan], +, then optional alignment, then style letter,
        // then the | separator.
        if (cell.ColSpan > 1 || cell.RowSpan > 1)
        {
            if (cell.ColSpan > 1) ctx.Output.Append(cell.ColSpan);
            if (cell.RowSpan > 1)
            {
                ctx.Output.Append('.');
                ctx.Output.Append(cell.RowSpan);
            }
            ctx.Output.Append('+');
        }

        if (cell.Alignment is TableAlignment alignment)
        {
            ctx.Output.Append(alignment switch
            {
                TableAlignment.Center => '^',
                TableAlignment.Right => '>',
                _ => '<',
            });
        }

        if (cell.VerticalAlignment is TableVerticalAlignment vertical)
        {
            ctx.Output.Append('.').Append(vertical switch
            {
                TableVerticalAlignment.Middle => '^',
                TableVerticalAlignment.Bottom => '>',
                _ => '<',
            });
        }

        if (cell.ContentStyle != TableCellStyle.Default)
        {
            ctx.Output.Append(cell.ContentStyle switch
            {
                TableCellStyle.AsciiDoc => 'a',
                TableCellStyle.Emphasis => 'e',
                TableCellStyle.Header => 'h',
                TableCellStyle.Literal => 'l',
                TableCellStyle.Monospace => 'm',
                TableCellStyle.Strong => 's',
                _ => ' ',
            });
        }

        ctx.Output.Append('|');

        // Prefer raw Text (literal source) over synthesised inlines, mirroring
        // ParagraphEmitter / ListEmitter — keeps round-trip byte-faithful.
        if (!string.IsNullOrEmpty(cell.Text))
        {
            // The indentation of an AsciiDoc cell counts only on a line of its own.
            if (cell.ContentStyle == TableCellStyle.AsciiDoc && cell.Text[0] is ' ' or '\t')
                ctx.Output.Append('\n');
            ctx.Output.Append(BareSeparator.Replace(cell.Text, @"\|"));
        }
        else if (cell.Inlines.Count > 0)
            InlineEmitter.EmitAll(cell.Inlines, ctx);
    }

    // A separator in a cell's text; importers have already put the backslash.
    private static readonly System.Text.RegularExpressions.Regex BareSeparator =
        new(@"(?<!\\)\|", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Wider than the parser's rule on purpose: a space too many changes nothing.
    private static readonly System.Text.RegularExpressions.Regex CellSpecLike =
        new(@"^(?:[\d.]+[*+])?[<^>.]*[a-z]?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // True when the last word of the output, the text after its last whitespace, reads as a spec.
    private static bool EndsLikeCellSpec(System.Text.StringBuilder output)
    {
        int start = output.Length;
        while (start > 0 && !char.IsWhiteSpace(output[start - 1]))
            start--;
        return start < output.Length && CellSpecLike.IsMatch(output.ToString(start, output.Length - start));
    }

    private static void EmitTableAttributesLine(TableNode table, EmitContext ctx)
    {
        var parts = new List<string>();
        if (table.Columns is { Count: > 0 } cols)
        {
            var colStr = string.Join(",", cols.Select(c =>
            {
                var alignPrefix = c.Alignment switch
                {
                    TableAlignment.Center => "^",
                    TableAlignment.Right => ">",
                    _ => "",
                };
                var vAlign = c.VerticalAlignment switch
                {
                    TableVerticalAlignment.Middle => ".^",
                    TableVerticalAlignment.Bottom => ".>",
                    _ => "",
                };
                return $"{alignPrefix}{vAlign}{(c.IsAutoWidth ? "~" : c.Width.ToString())}";
            }));
            parts.Add($"cols=\"{colStr}\"");
        }
        // Not %autowidth: the shorthand is read only at the start of the brackets.
        var opts = new List<string>();
        if (table.HasHeader) opts.Add("header");
        if (table.HasFooter) opts.Add("footer");
        if (table.IsAutoWidth) opts.Add("autowidth");
        if (opts.Count > 0) parts.Add($"options=\"{string.Join(",", opts)}\"");
        if (!string.IsNullOrEmpty(table.Stripes)) parts.Add($"stripes={table.Stripes}");
        if (!string.IsNullOrEmpty(table.Grid)) parts.Add($"grid={table.Grid}");
        if (!string.IsNullOrEmpty(table.Frame)) parts.Add($"frame={table.Frame}");
        if (table.Width is { } width) parts.Add($"width={width}%");

        if (parts.Count == 0) return;

        ctx.Output.Append('[');
        ctx.Output.Append(string.Join(", ", parts));
        ctx.Output.Append("]\n");
    }
}
