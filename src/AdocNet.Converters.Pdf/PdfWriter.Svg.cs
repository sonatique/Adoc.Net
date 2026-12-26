using System.Globalization;
using System.Text;

namespace AdocNet.Converters.Pdf;

/// <summary>SVG drawings as vector graphics.</summary>
internal sealed partial class PdfWriter
{
    // Transparency states, by their definition. The pages share one resource dictionary of them:
    // running content is drawn when its page is already written.
    private readonly Dictionary<string, int> _alphaStates = [];
    private readonly Dictionary<string, int> _patterns = [];
    private readonly Dictionary<SvgGradient, int> _shadings = [];

    /// <summary>The page resources that the drawings of the document use; empty when there are none.</summary>
    private string SvgResources() => ResourceEntry("ExtGState", "GS", _alphaStates) + ResourceEntry("Pattern", "P", _patterns);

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
                svg.Shapes.Where(s => s.Text is null && s.Style.Fill is not null).Select(s => new PdfPageShape(s.Style.Fill!.Color,
                    s.Transform == SvgMatrix.Identity ? s.PathData : SvgPath.ToData(SvgPath.Parse(s.PathData), s.Transform))).ToList(),
                svg.ViewBoxWidth, svg.ViewBoxHeight, x, _pageHeight - y - height, width, height));

        BeginDecoration();
        _currentStream!.Append("q\n"); // Save graphics state
        if (svg.Clip)
            _currentStream.Append($"{Fmt(x)} {Fmt(y)} {Fmt(width)} {Fmt(height)} re W n\n");
        SvgParser.SvgClip? clip = null;
        foreach (var shape in svg.Shapes)
        {
            if (!ReferenceEquals(shape.Clip, clip))
            {
                if (clip is not null) _currentStream.Append("Q\n");
                clip = shape.Clip;
                if (clip is not null)
                {
                    _currentStream.Append("q\n");
                    AppendClip(clip, toPage);
                }
            }
            if (shape.Text is { } text) DrawSvgText(text, toPage * shape.Transform);
            else DrawSvgPath(shape, toPage * shape.Transform);
        }
        if (clip is not null) _currentStream.Append("Q\n");
        _currentStream.Append("Q\n"); // Restore graphics state
        EndDecoration();
    }

    private void AppendClip(SvgParser.SvgClip clip, SvgMatrix toPage)
    {
        if (clip.Outer is not null) AppendClip(clip.Outer, toPage);
        var sb = _currentStream!;
        int start = sb.Length;
        foreach (var shape in clip.Shapes) SvgPath.AppendPdf(sb, SvgPath.Parse(shape.PathData), toPage * shape.Transform);
        if (sb.Length == start) sb.Append("0 0 0 0 re\n"); // nothing shows through
        sb.Append(clip.Shapes.Any(s => s.Style.ClipEvenOdd) ? "W* n\n" : "W n\n");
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

        var path = SvgPath.Parse(shape.PathData);
        if (fill) AppendPaint(style.Fill!, stroke: false, path, m);
        if (stroke) AppendPaint(style.Stroke!, stroke: true, path, m);
        if (fill && stroke && style.StrokeFirst)
        {
            Paint("S\n");
            stroke = false;
        }
        Paint((fill ? stroke ? "B" : "f" : "S") + (fill && style.EvenOdd ? "*\n" : "\n"));
        if (ownState) sb.Append("Q\n");

        void Paint(string operation)
        {
            SvgPath.AppendPdf(sb, path, m);
            sb.Append(operation);
        }
    }

    // ── Text ────────────────────────────────────────────────────────────

    /// <summary>A piece of text with its font, the width it takes and the scale (≤ 1) that fits it in there.</summary>
    private readonly record struct SvgRun(SvgParser.SvgText Text, string Font, double Width, double Squeeze);

    private void DrawSvgText(IReadOnlyList<SvgParser.SvgText> text, SvgMatrix m)
    {
        double x = 0, y = 0;
        for (int start = 0, end; start < text.Count; start = end)
        {
            // A piece with a position of its own starts a line, which the anchor places as a whole.
            end = start + 1;
            while (end < text.Count && text[end].X is null && text[end].Y is null) end++;
            var line = new List<SvgRun>();
            for (int i = start; i < end; i++) line.Add(MeasureSvgText(text[i]));

            x = (text[start].X ?? x) - text[start].Style.Anchor * line.Select((run, i) => run.Width + (i > 0 ? run.Text.Dx : 0)).Sum();
            y = text[start].Y ?? y;
            foreach (var run in line)
            {
                x += run.Text.Dx;
                y += run.Text.Dy;
                DrawSvgRun(run, m * SvgMatrix.Translate(x, y + run.Text.Style.BaselineDrop * run.Text.Style.FontSize));
                x += run.Width;
            }
        }
    }

    private SvgRun MeasureSvgText(SvgParser.SvgText text)
    {
        var style = text.Style;
        // Italic and bold together exist in Courier only.
        string standard = style.Font == SvgFont.Monospace ? style.Bold ? style.Italic ? "F7" : "F5" : style.Italic ? "F6" : "F4"
            : style.Bold ? "F2" : style.Italic ? "F3" : "F1";
        // Sans-serif text is Helvetica, of the widths of the Arial that drawings are made for, and
        // whatever font the document has. Accessible output must embed its fonts: it takes those of
        // the document, as monospace text always does.
        string font = style.Font == SvgFont.Serif ? SerifFont(standard)
            : style.Font == SvgFont.Monospace || Tagged ? ResolveFontKey(standard) : standard;

        double width = MeasureText(text.Text, font, (float)Bounded(style.FontSize)), squeeze = 1;
        // Labels must stay in the boxes that were made for them, in a font that may be narrower.
        if (IsEmbeddedFont(font) && text.Text.All(c => c < '\u0250')
            && MeasureStandardText(text.Text, standard, (float)Bounded(style.FontSize)) is var room && width > room * 1.01)
            (width, squeeze) = (room, room / width);
        return new SvgRun(text, font, width + style.LetterSpacing * text.Text.Length, squeeze);
    }

    /// <summary>The document's font of this face when that is a serif one, else Noto Serif.</summary>
    private string SerifFont(string standard)
    {
        string own = ResolveFontKey(standard), key = "SvgSerif" + standard;
        if (IsEmbeddedFont(own) && Face(own).Family?.IndexOf("Serif", StringComparison.Ordinal) >= 0) return own;
        if (_fontKeyMapping.TryGetValue(key, out var loaded)) return loaded;
        string file = standard switch { "F2" => "bold", "F3" => "italic", _ => "regular" };
        return PdfRenderer.TryLoadEmbeddedFont(this, $"AdocNet.Converters.Pdf.Resources.notoserif-{file}-latin.ttf", key) ?? own;
    }

    private void RegisterSvgFonts(SvgParser.SvgDocument svg)
    {
        foreach (var shape in svg.Shapes)
            foreach (var text in shape.Text ?? []) MeasureSvgText(text);
    }

    private void DrawSvgRun(SvgRun run, SvgMatrix m)
    {
        var style = run.Text.Style;
        double scale = m.Scaling, size = style.FontSize * scale;
        // ponytail: an outline painted first is a halo around the letters; it is left out, because
        // writing the text twice would also copy it twice.
        bool fill = style.Fill is not null, stroke = style is { Stroke: not null, StrokeWidth: > 0 } && !(fill && style.StrokeFirst);
        if (!style.Visible || (!fill && !stroke) || !(size > 0.001) || run.Text.Text.Length == 0) return;

        if (m is { A: > 0, B: 0, C: 0 })
            RecordText(run.Text.Text, run.Font, (float)Bounded(size), (float)Bounded(m.E), (float)Bounded(m.F), 0, (style.Fill ?? style.Stroke)!.Color);

        var sb = _currentStream!;
        sb.Append("q\n");
        AppendAlpha(style);
        if (fill) AppendPaint(style.Fill!, stroke: false);
        if (stroke)
        {
            AppendStrokeState(style, scale);
            AppendPaint(style.Stroke!, stroke: true);
            sb.Append(fill ? "2 Tr\n" : "1 Tr\n");
        }
        if (style.LetterSpacing != 0) sb.Append(Fine(style.LetterSpacing * scale / run.Squeeze)).Append(" Tc\n");
        if (run.Squeeze < 1) sb.Append(Fine(run.Squeeze * 100)).Append(" Tz\n");
        sb.Append("BT\n");
        // Letters stand upright: their y axis points up, the drawing's down.
        string matrix = $"{Fine(m.A / scale)} {Fine(m.B / scale)} {Fine(-m.C / scale)} {Fine(-m.D / scale)} {Coordinate(m.E)} {Coordinate(m.F)} Tm\n";
        string? font = null;
        foreach (var (letters, letterFont) in SplitFontRuns(run.Text.Text, run.Font) ?? [(run.Text.Text, run.Font)])
        {
            sb.Append($"/{letterFont} {Fine(size)} Tf\n");
            if (font is null) sb.Append(matrix);
            font = letterFont;
            AppendShowText(letters, letterFont);
        }
        sb.Append("ET\nQ\n");
    }

    // ── Paint ───────────────────────────────────────────────────────────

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
        double pattern = 2 * style.Dashes.Sum();
        if (pattern * scale > 0.02)
            sb.Append($"[{string.Join(" ", style.Dashes.Select(d => Fine(d * scale)))}] {Fine((style.DashOffset % pattern + pattern) % pattern * scale)} d\n");
    }

    // ponytail: text, which comes without a path, has the average colour of a gradient.
    private void AppendPaint(SvgPaint paint, bool stroke, List<SvgPath.Segment>? path = null, SvgMatrix m = default)
    {
        if (paint.Gradient is { } gradient && path is not null)
        {
            if (!gradient.UserSpace)
            {
                var box = SvgPath.Bounds(path);
                m *= SvgMatrix.Translate(box.X, box.Y) * SvgMatrix.Scale(box.Width, box.Height);
            }
            m *= gradient.Transform;
            // A line has no height to spread a gradient over.
            if (Math.Abs(m.Determinant) is > 1e-9 and < 1e12)
            {
                if (!_shadings.TryGetValue(gradient, out int shading)) _shadings[gradient] = shading = AllocObject(new PdfObject(Shading(gradient)));
                int id = SharedObject(_patterns, $"<< /Type /Pattern /PatternType 2 /Shading {shading} 0 R /Matrix [{Fine(m.A)} {Fine(m.B)} {Fine(m.C)} {Fine(m.D)} {Fine(m.E)} {Fine(m.F)}] >>");
                _currentStream!.Append(stroke ? $"/Pattern CS /P{id} SCN\n" : $"/Pattern cs /P{id} scn\n");
                return;
            }
        }
        var c = paint.Color;
        _currentStream!.Append($"{FmtColor(c.R)} {FmtColor(c.G)} {FmtColor(c.B)} {(stroke ? "RG" : "rg")}\n");
    }

    private static string Shading(SvgGradient gradient)
    {
        var pieces = new List<string>();
        var bounds = new List<string>();
        void Piece(double from, PdfColor start, double to, PdfColor end)
        {
            if (to - from < 1e-5) return; // two stops at one place: a hard edge
            if (pieces.Count > 0) bounds.Add(Fine(from));
            pieces.Add($"<< /FunctionType 2 /Domain [0 1] /C0 [{Rgb(start)}] /C1 [{Rgb(end)}] /N 1 >>");
        }
        var stops = gradient.Stops;
        Piece(0, stops[0].Color, stops[0].Offset, stops[0].Color);
        for (int i = 1; i < stops.Count; i++) Piece(stops[i - 1].Offset, stops[i - 1].Color, stops[i].Offset, stops[i].Color);
        var last = stops[stops.Count - 1];
        Piece(last.Offset, last.Color, 1, last.Color);

        string function = pieces.Count == 1 ? pieces[0]
            : $"<< /FunctionType 3 /Domain [0 1] /Functions [{string.Join(" ", pieces)}] /Bounds [{string.Join(" ", bounds)}] /Encode [{string.Join(" ", pieces.Select(_ => "0 1"))}] >>";
        return $"<< /ShadingType {(gradient.Coordinates.Length == 4 ? 2 : 3)} /ColorSpace /DeviceRGB /Coords [{string.Join(" ", gradient.Coordinates.Select(Fine))}] /Function {function} /Extend [true true] >>";

        static string Rgb(PdfColor c) => $"{FmtColor(c.R)} {FmtColor(c.G)} {FmtColor(c.B)}";
    }

    /// <summary>A position on the page, bounded to what PDF viewers accept.</summary>
    internal static string Coordinate(double value) => Fmt((float)Bounded(value));

    /// <summary>A number that needs more digits than a position: a width, a factor of a transform.</summary>
    private static string Fine(double value) =>
        Bounded(value).ToString("0.######", CultureInfo.InvariantCulture) is var text && text == "-0" ? "0" : text;

    private static double Bounded(double value) => double.IsNaN(value) ? 0 : Math.Max(-1e6, Math.Min(1e6, value));
}
