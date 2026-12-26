using System.Linq;

namespace AdocNet.Ast;

/// <summary>
/// A table block node. Children are <see cref="TableRowNode"/> instances.
/// When <see cref="HasHeader"/> is true, the first child row is a header row.
/// </summary>
public sealed class TableNode : BlockNode
{
    public override AstNodeKind Kind => AstNodeKind.Table;

    /// <summary>
    /// Optional title for the table, rendered as a <c>&lt;caption&gt;</c> element.
    /// Set from a <c>.Title</c> line preceding the table.
    /// </summary>
    public string? Title { get; set; }

    /// <summary>
    /// When true, the first row should be rendered as a header row (thead/th).
    /// Set when <c>[options="header"]</c> precedes the table or when the first row
    /// is followed by a blank line.
    /// </summary>
    public bool HasHeader { get; init; }

    /// <summary>
    /// When true, the table should use automatic column widths instead of fixed percentages.
    /// Set when <c>[%autowidth]</c> precedes the table.
    /// </summary>
    public bool IsAutoWidth { get; init; }

    /// <summary>
    /// When true, the last row should be rendered as a footer row (tfoot).
    /// Set when <c>[%footer]</c> or <c>[options="footer"]</c> precedes the table.
    /// </summary>
    public bool HasFooter { get; init; }

    /// <summary>
    /// Parsed column specifications from <c>[cols="..."]</c>, or null if not specified.
    /// </summary>
    public IReadOnlyList<TableColumnSpec>? Columns { get; init; }

    /// <summary>
    /// Table striping mode: "even", "odd", "all", or "none". Null when not specified.
    /// Rendered as <c>class="stripes-{value}"</c> on the table element.
    /// </summary>
    public string? Stripes { get; init; }

    /// <summary>
    /// Table grid mode: "all" (default), "cols", "rows", or "none". Null when not specified.
    /// Rendered as <c>class="grid-{value}"</c> on the table element (except "all", which is the default).
    /// </summary>
    public string? Grid { get; init; }

    /// <summary>
    /// The width of the table in percent of the text width, from <c>width="50%"</c>. Null when not specified.
    /// </summary>
    public int? Width { get; init; }

    /// <summary>
    /// Table frame mode: "all" (default), "topbot" or "ends", "sides", or "none". Null when not specified.
    /// Rendered as <c>class="frame-{value}"</c> on the table element (except "all", which is the default).
    /// </summary>
    public string? Frame { get; init; }

    /// <summary>The number of columns: those of <c>cols</c>, else those the first row covers.</summary>
    internal int ColumnCount => Columns is { Count: > 0 } columns ? columns.Count
        : Children.OfType<TableRowNode>().FirstOrDefault()?.Children.OfType<TableCellNode>().Sum(c => Math.Max(1, c.ColSpan)) ?? 0;

    /// <summary>
    /// The column whose alignment a cell takes over. As in Asciidoctor, the cells of the row count, not the columns they cover.
    /// </summary>
    internal TableColumnSpec? ColumnOf(int cell) => Columns is { } columns && cell < columns.Count ? columns[cell] : null;

    /// <summary>
    /// The width of each column in percent, as Asciidoctor has it: cut off after four decimals, with the rest of the
    /// 100 in the last column. Columns with the width <c>~</c> share what the others leave.
    /// </summary>
    internal decimal[] ColumnWidths()
    {
        var widths = new decimal[ColumnCount];
        if (widths.Length == 0) return widths;
        decimal total = 0;
        int automatic = 0;
        foreach (var column in Columns ?? [])
        {
            if (column.IsAutoWidth) automatic++;
            else total += column.Width;
        }
        decimal share = 0;
        if (automatic > 0 && total <= 100)
        {
            share = (100 - total) / automatic;
            total = 100;
        }
        decimal others = 0;
        for (int i = 0; i < widths.Length; i++)
        {
            decimal width = total == 0 ? 100m / widths.Length
                : ColumnOf(i) is { } column ? (column.IsAutoWidth ? share : column.Width) * 100 / total
                : 0;
            widths[i] = Math.Truncate(width * 10000) / 10000;
            if (i < widths.Length - 1) others += widths[i];
        }
        widths[^1] = 100 - others;
        return widths;
    }

    public override IEnumerable<KeyValuePair<string, string>> GetProperties()
    {
        if (HasHeader)
            yield return new("HasHeader", "True");
        if (IsAutoWidth)
            yield return new("IsAutoWidth", "True");
        if (HasFooter)
            yield return new("HasFooter", "True");
        if (Stripes is not null)
            yield return new("Stripes", Stripes);
        if (Grid is not null)
            yield return new("Grid", Grid);
        if (Frame is not null)
            yield return new("Frame", Frame);
        if (Width is not null)
            yield return new("Width", $"{Width}%");
        if (Columns is not null)
        {
            var colStrs = Columns.Select(c =>
            {
                var alignPrefix = c.Alignment switch
                {
                    TableAlignment.Center => "^",
                    TableAlignment.Right  => ">",
                    _                     => "",
                };
                var vertical = c.VerticalAlignment switch
                {
                    TableVerticalAlignment.Middle => ".^",
                    TableVerticalAlignment.Bottom => ".>",
                    _                             => "",
                };
                return $"{alignPrefix}{vertical}{(c.IsAutoWidth ? "~" : c.Width.ToString())}";
            });
            yield return new("Columns", string.Join(",", colStrs));
        }
    }
}
