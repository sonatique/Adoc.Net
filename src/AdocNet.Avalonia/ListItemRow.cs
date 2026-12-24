using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace AdocNet.Avalonia;

/// <summary>
/// A list item's marker and, in a column beside it, its text: the lines after the first start under the
/// text, not under the marker, which stands on the baseline of the first.
/// </summary>
internal sealed class ListItemRow : Panel
{
    private readonly int _digits;

    /// <summary>A row of <paramref name="marker"/> and <paramref name="text"/>.</summary>
    /// <param name="marker">The bullet, number or checkbox.</param>
    /// <param name="text">The item's text.</param>
    /// <param name="digits">How many digits the list's widest number has, so that the texts of all its items
    /// start at the same place; 0 for a bullet or a checkbox.</param>
    public ListItemRow(Control marker, Control text, int digits)
    {
        _digits = digits;
        Children.Add(marker);
        Children.Add(text);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (marker, text) = (Children[0], Children[1]);
        marker.Measure(Size.Infinity);
        var column = Column();
        text.Measure(new Size(Math.Max(0, availableSize.Width - column), availableSize.Height));
        return new Size(column + text.DesiredSize.Width, Math.Max(marker.DesiredSize.Height, text.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (marker, text) = (Children[0], Children[1]);
        var column = Column();
        // Numbers end at the same place: 9. above 10.
        var left = _digits > 0 ? Math.Max(0, column - Gap - marker.DesiredSize.Width) : 0;
        // Code or a formula can make the first line taller than the marker's.
        var top = marker is TextBlock mark && text is TextBlock words ? Math.Max(0, words.TextLayout.Baseline - mark.TextLayout.Baseline) : 0;
        marker.Arrange(new Rect(new Point(left, top), marker.DesiredSize));
        text.Arrange(new Rect(column, 0, Math.Max(0, finalSize.Width - column), Math.Max(text.DesiredSize.Height, finalSize.Height)));
        return finalSize;
    }

    private double Gap => Math.Round(TextElement.GetFontSize(this) * 0.3);

    private double Column() => Math.Max(Children[0].DesiredSize.Width, NumberWidth()) + Gap;

    /// <summary>The width of the widest number with that many digits: in many fonts a 1 is narrower than a 4.</summary>
    private double NumberWidth()
    {
        if (_digits == 0 || Children[0] is not TextBlock marker) return 0;
        var face = new Typeface(marker.FontFamily, marker.FontStyle, marker.FontWeight, marker.FontStretch);
        var (digit, period) = Widths.GetOrAdd((face, marker.FontSize), font =>
            (Enumerable.Range(0, 10).Max(d => Width(d.ToString(CultureInfo.InvariantCulture), font)), Width(".", font)));
        return Math.Ceiling(_digits * digit + period) + 1; // a text block rounds its own width up, to the screen's pixels

        static double Width(string text, (Typeface Face, double Size) font)
        {
            using var layout = new TextLayout(text, font.Face, font.Size, null);
            return layout.Width;
        }
    }

    // A page has a few fonts and sizes.
    private static readonly ConcurrentDictionary<(Typeface Face, double Size), (double Digit, double Period)> Widths = new();
}
