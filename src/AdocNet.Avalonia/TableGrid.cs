using global::Avalonia;
using global::Avalonia.Controls;
using global::Avalonia.Controls.Documents;
using global::Avalonia.Media;
using global::Avalonia.Media.TextFormatting;

namespace AdocNet.Avalonia;

/// <summary>
/// The grid of a rendered table. Each column is at least as wide as its longest word. When those words
/// do not fit side by side in the width given, the table's text gets smaller, as in the PDF, down to
/// <see cref="SmallestScale"/>; past that the widest columns break their words. It never overflows.
/// The cells' first lines have the same baseline, also one with a symbol from a taller substitute font.
/// </summary>
internal sealed class TableGrid : Grid
{
    private const double SmallestScale = 0.6;

    private readonly (string? Regular, string? Bold, string? Mono)[]? _words;
    private readonly double _cellSpace;
    private readonly FontFamily _monospace;
    private (FontFamily Font, double Size, double[] Widths)? _measured;

    /// <param name="words">The longest words of each column; null to keep the columns as they are.</param>
    /// <param name="cellSpace">The width of a cell's padding and border together.</param>
    /// <param name="monospace">The font of the monospace words.</param>
    public TableGrid((string? Regular, string? Bold, string? Mono)[]? words, double cellSpace, FontFamily monospace)
    {
        _words = words;
        _cellSpace = cellSpace + 1; // rounding the columns to whole pixels must not break a word
        _monospace = monospace;
    }

    protected override Type StyleKeyOverride => typeof(Grid);

    protected override Size MeasureOverride(Size constraint)
    {
        if (_words is not null) Fit(_words, constraint.Width);
        var size = base.MeasureOverride(constraint);
        return AlignFirstLines() ? base.MeasureOverride(constraint) : size;
    }

    /// <summary>Moves up the cells whose first line a substitute font pushes down; true when one moved.</summary>
    private bool AlignFirstLines()
    {
        double? usual = null;
        bool moved = false;
        foreach (var child in Children)
        {
            if (child is not Border { Child: TextBlock text } cell || text.TextLayout.TextLines is not [var line, ..]) continue;
            // A picture or a formula is as tall as it is; only letters are moved.
            double up = line.TextRuns.All(run => run is ShapedTextRun or not DrawableTextRun)
                ? line.Baseline - (usual ??= Baseline()) : 0;
            var margin = new Thickness(0, up > 0.5 ? -up : 0, 0, 0);
            if (text.Margin == margin) continue;
            text.Margin = margin;
            cell.InvalidateMeasure(); // or the grid takes the size the cell had
            moved = true;
        }
        return moved;
    }

    private double Baseline()
    {
        using var layout = new TextLayout("x", new Typeface(TextElement.GetFontFamily(this)), TextElement.GetFontSize(this), null);
        return layout.TextLines[0].Baseline;
    }

    private void Fit((string? Regular, string? Bold, string? Mono)[] longest, double width)
    {
        // The size around the table: this grid's own may be the smaller one of the last measure.
        double size = Parent is Control parent ? TextElement.GetFontSize(parent) : TextElement.GetFontSize(this);
        var words = WordWidths(longest, size);
        double space = _cellSpace * words.Length;
        double total = words.Sum();

        double scale = total + space <= width || total <= 0 ? 1 : Math.Max(SmallestScale, (width - space) / total);
        if (scale < 1) TextElement.SetFontSize(this, size * scale);
        else ClearValue(TextElement.FontSizeProperty);

        var widths = words.Select(w => w * scale + _cellSpace).ToArray();
        double limit = WidestThatFits(widths, width);
        for (int c = 0; c < widths.Length; c++)
            ColumnDefinitions[c].MinWidth = Math.Min(widths[c], limit); // no change when equal
    }

    /// <summary>The width to cut the widest columns to so that all fit in <paramref name="available"/>.</summary>
    private static double WidestThatFits(double[] widths, double available)
    {
        double left = available;
        var ascending = widths.OrderBy(w => w).ToArray();
        for (int i = 0; i < ascending.Length; i++)
        {
            double share = left / (ascending.Length - i);
            if (ascending[i] > share) return Math.Max(0, share);
            left -= ascending[i];
        }
        return double.PositiveInfinity;
    }

    private double[] WordWidths((string? Regular, string? Bold, string? Mono)[] longest, double size)
    {
        var font = TextElement.GetFontFamily(this);
        if (_measured is { } m && m.Size == size && m.Font.Equals(font)) return m.Widths;
        var widths = longest.Select(w => Math.Max(Width(w.Regular, font, FontWeight.Normal),
            Math.Max(Width(w.Bold, font, FontWeight.Bold), Width(w.Mono, _monospace, FontWeight.Normal)))).ToArray();
        _measured = (font, size, widths);
        return widths;

        double Width(string? word, FontFamily family, FontWeight weight)
        {
            if (string.IsNullOrEmpty(word)) return 0;
            using var layout = new TextLayout(word, new Typeface(family, FontStyle.Normal, weight), size, null);
            return layout.Width;
        }
    }
}
