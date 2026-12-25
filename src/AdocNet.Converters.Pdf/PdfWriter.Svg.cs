using System.Globalization;
using System.Text;

namespace AdocNet.Converters.Pdf;

/// <summary>SVG drawings as vector graphics.</summary>
internal sealed partial class PdfWriter
{
    // Transparency states, by their definition. The pages share one resource dictionary of them:
    // running content is drawn when its page is already written.
    private readonly Dictionary<string, int> _alphaStates = [];

    /// <summary>The page resources that the drawings of the document use; empty when there are none.</summary>
    private string SvgResources() => ResourceEntry("ExtGState", "GS", _alphaStates);

    private string ResourceEntry(string type, string prefix, Dictionary<string, int> objects) =>
        objects.Count == 0 ? ""
            : $"/{type} {AllocObject(new PdfObject($"<< {string.Join(" ", objects.Values.Select(id => $"/{prefix}{id} {id} 0 R"))} >>"))} 0 R ";

    private int SharedObject(Dictionary<string, int> objects, string definition) =>
        objects.TryGetValue(definition, out int id) ? id : objects[definition] = AllocObject(new PdfObject(definition));

    /// <summary>
    /// Draws a parsed SVG document as vector graphics at the given position and size.
    /// </summary>
    internal void DrawSvg(SvgParser.SvgDocument svg, float x, float y, float width, float height)
    {
        // The view box's y axis points down.
        var toPage = new SvgMatrix(width / svg.ViewBoxWidth, 0, 0, -height / svg.ViewBoxHeight, x, y + height);
        Ink(y + height);
        // ponytail: the page layout holds filled shapes only; strokes need new members on PdfPageShape.
        if (Recorder is { Capturing: true } recorder)
            recorder.Add(_currentPageNumber, new PdfPageImage(null,
                svg.Shapes.Where(s => s.Style.Fill is not null).Select(s => new PdfPageShape(s.Style.Fill!.Color,
                    s.Transform == SvgMatrix.Identity ? s.PathData : SvgPath.ToData(SvgPath.Parse(s.PathData), s.Transform))).ToList(),
                svg.ViewBoxWidth, svg.ViewBoxHeight, x, _pageHeight - y - height, width, height));

        BeginDecoration();
        _currentStream!.Append("q\n"); // Save graphics state
        if (svg.Clip)
            _currentStream.Append($"{Fmt(x)} {Fmt(y)} {Fmt(width)} {Fmt(height)} re W n\n");
        foreach (var shape in svg.Shapes)
            DrawSvgPath(shape, toPage * shape.Transform);
        _currentStream.Append("Q\n"); // Restore graphics state
        EndDecoration();
    }

    private void DrawSvgPath(SvgParser.SvgShape shape, SvgMatrix m)
    {
        var style = shape.Style;
        var sb = _currentStream!;
        bool fill = style.Fill is not null, stroke = style is { Stroke: not null, StrokeWidth: > 0 };
        if (!fill && !stroke) return;

        int start = sb.Length;
        AppendAlpha(style);
        if (stroke) AppendStrokeState(style, m.Scaling);
        bool ownState = sb.Length > start;
        if (ownState) sb.Insert(start, "q\n");

        if (fill) AppendPaint(style.Fill!, stroke: false);
        if (stroke) AppendPaint(style.Stroke!, stroke: true);
        SvgPath.AppendPdf(sb, SvgPath.Parse(shape.PathData), m);
        sb.Append(fill ? stroke ? "B" : "f" : "S").Append(fill && style.EvenOdd ? "*\n" : "\n");
        if (ownState) sb.Append("Q\n");
    }

    private void AppendAlpha(SvgStyle style)
    {
        double fill = style.Opacity * style.FillOpacity * (style.Fill?.Alpha ?? 1);
        double stroke = style.Opacity * style.StrokeOpacity * (style.Stroke?.Alpha ?? 1);
        if (fill >= 1 && stroke >= 1) return;
        int id = SharedObject(_alphaStates, $"<< /Type /ExtGState /ca {FmtColor((float)fill)} /CA {FmtColor((float)stroke)} >>");
        _currentStream!.Append($"/GS{id} gs\n");
    }

    /// <summary>
    /// The pen of a stroke, for a path whose coordinates are already on the page.
    /// ponytail: one width in every direction; a transform that is not uniform (<c>scale(3 1)</c>,
    /// <c>skewX</c>) should flatten the pen too, which needs the transform in the content stream.
    /// </summary>
    private void AppendStrokeState(SvgStyle style, double scale)
    {
        var sb = _currentStream!;
        sb.Append(Fine(style.StrokeWidth * scale)).Append(" w\n");
        if (style.LineCap != 0) sb.Append(style.LineCap).Append(" J\n");
        if (style.LineJoin != 0) sb.Append(style.LineJoin).Append(" j\n");
        else sb.Append(Fine(style.MiterLimit)).Append(" M\n");
        // A pattern finer than the page can show is a solid line, and a burden to viewers.
        if (style.Dashes.Sum() * scale > 0.01)
            sb.Append($"[{string.Join(" ", style.Dashes.Select(d => Fine(d * scale)))}] {Fine(style.DashOffset * scale)} d\n");
    }

    private void AppendPaint(SvgPaint paint, bool stroke)
    {
        var c = paint.Color;
        _currentStream!.Append($"{FmtColor(c.R)} {FmtColor(c.G)} {FmtColor(c.B)} {(stroke ? "RG" : "rg")}\n");
    }

    /// <summary>A position on the page, bounded to what PDF viewers accept.</summary>
    internal static string Coordinate(double value) => Fmt((float)Bounded(value));

    /// <summary>A number that needs more digits than a position: a width, a factor of a transform.</summary>
    private static string Fine(double value) => Bounded(value).ToString("0.######", CultureInfo.InvariantCulture);

    private static double Bounded(double value) => double.IsNaN(value) ? 0 : Math.Max(-1e6, Math.Min(1e6, value));
}
