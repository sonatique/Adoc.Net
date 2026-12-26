using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AdocNet.Converters.Pdf;
using AdocNet.Parser;

namespace AdocNet.Tests;

/// <summary>
/// What the PDF converter draws for an SVG image: the operators of the page content. Each SVG is
/// drawn at 1:1 in the page corner, so (x, y) of its view box is (x, height - y) on the page.
/// </summary>
[TestFixture]
public class SvgDrawingTests
{
    private static string File(string svg, Action<PdfWriter>? setup = null)
    {
        var doc = SvgParser.Parse(Encoding.UTF8.GetBytes(svg))!.Value;
        var w = new PdfWriter();
        setup?.Invoke(w);
        w.StartPage();
        w.DrawSvg(doc, 0, 0, doc.ViewBoxWidth, doc.ViewBoxHeight);
        using var output = new MemoryStream();
        w.WriteTo(output);
        return Encoding.Latin1.GetString(output.ToArray());
    }

    private static string Content(string file) =>
        Regex.Match(file, @"stream\n(.*?)endstream", RegexOptions.Singleline).Groups[1].Value;

    /// <summary>The page content for <paramref name="body"/> in a 100 × 100 drawing.</summary>
    private static string Draw(string body, string root = "viewBox=\"0 0 100 100\"") =>
        Content(File($"<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" {root}>{body}</svg>"));

    /// <summary>End points of the path operators, in the drawing's own coordinates (y down).</summary>
    private static List<(double X, double Y)> Points(string content, double height = 100) =>
        Regex.Matches(WithoutClips(content), @"([-\d.]+) ([-\d.]+) [mlc]\n")
            .Select(m => (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                          height - double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))).ToList();

    private static string WithoutClips(string content) => Regex.Replace(content, @"(?:[^\n]* (?:m|l|c|re)\n|h\n)+W\*? n\n", "");

    private static void AssertPoints(string content, params (double X, double Y)[] expected)
    {
        var points = Points(content);
        Assert.That(points, Has.Count.EqualTo(expected.Length), content);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.That(points[i].X, Is.EqualTo(expected[i].X).Within(0.011), content);
            Assert.That(points[i].Y, Is.EqualTo(expected[i].Y).Within(0.011), content);
        }
    }

    // ── Strokes ─────────────────────────────────────────────────────────

    [Test]
    public void Stroke_is_drawn_with_its_colour_width_dashes_caps_and_joins()
    {
        var pdf = Draw("<path d=\"M10 10 H60\" fill=\"none\" stroke=\"#ff0000\" stroke-width=\"2\" stroke-dasharray=\"5,4\" stroke-dashoffset=\"1\" stroke-linecap=\"round\" stroke-linejoin=\"bevel\"/>");

        Assert.That(pdf, Does.Contain("1 0 0 RG\n").And.Contain("2 w\n").And.Contain("[5 4] 1 d\n").And.Contain("1 J\n").And.Contain("2 j\n"));
        Assert.That(pdf, Does.Match(@"60 90 l\nS\n"));
        Assert.That(pdf, Does.Not.Match(@"\n(f|B)\*?\n"), "fill=\"none\" is not filled");
    }

    [TestCase("fill=\"#fff\" stroke=\"#000\"", "B")]
    [TestCase("fill=\"#fff\" stroke=\"#000\" fill-rule=\"evenodd\"", "B*")]
    [TestCase("fill=\"#fff\"", "f")]
    [TestCase("fill=\"#fff\" fill-rule=\"evenodd\"", "f*")]
    [TestCase("", "f")]
    [TestCase("fill=\"none\" stroke=\"black\"", "S")]
    [TestCase("fill=\"none\"", "")]
    [TestCase("fill=\"none\" stroke=\"black\" stroke-width=\"0\"", "")]
    [TestCase("visibility=\"hidden\"", "")]
    [TestCase("display=\"none\"", "")]
    public void Shape_is_filled_and_stroked_as_it_says(string attributes, string operation)
    {
        var pdf = Draw($"<rect x=\"10\" y=\"10\" width=\"20\" height=\"20\" {attributes}/>");
        Assert.That(string.Join(" ", Regex.Matches(pdf, @"^(f\*?|B\*?|S)$", RegexOptions.Multiline).Select(m => m.Value)), Is.EqualTo(operation), pdf);
    }

    [Test]
    public void Opacity_of_the_element_and_its_group_multiply()
    {
        var file = File("<svg viewBox=\"0 0 10 10\"><g opacity=\"0.5\"><rect width=\"5\" height=\"5\" fill-opacity=\"0.5\" stroke=\"red\" stroke-opacity=\"80%\"/></g></svg>");
        var state = Regex.Match(Content(file), @"/(GS\d+) gs\n").Groups[1].Value;

        Assert.That(state, Is.Not.Empty);
        var resources = Regex.Match(file, @"/ExtGState (\d+) 0 R").Groups[1].Value;
        var id = Regex.Match(file, $@"\n{resources} 0 obj\n<<.*?/{state} (\d+) 0 R").Groups[1].Value;
        Assert.That(file, Does.Match($@"\n{id} 0 obj\n<< /Type /ExtGState /ca 0\.25 /CA 0\.4 >>"));
    }

    [Test]
    public void Drawing_without_transparency_adds_no_resources() =>
        Assert.That(File("<svg viewBox=\"0 0 10 10\"><rect width=\"5\" height=\"5\"/></svg>"), Does.Not.Contain("/ExtGState").And.Not.Contain("/Pattern"));

    // ── Shapes and path commands ────────────────────────────────────────

    [Test]
    public void Line_and_polyline_are_stroked_open()
    {
        AssertPoints(Draw("<line x1=\"1\" y1=\"2\" x2=\"30\" y2=\"40\" stroke=\"black\"/>"), (1, 2), (30, 40));
        var polyline = Draw("<polyline points=\"0,0 10,5\n20 0\" fill=\"none\" stroke=\"black\"/>");
        AssertPoints(polyline, (0, 0), (10, 5), (20, 0));
        Assert.That(polyline, Does.Not.Contain("h\n"));
        Assert.That(Draw("<line x1=\"1\" y1=\"2\" x2=\"30\" y2=\"40\"/>"), Does.Not.Match(@"\nf\n"), "a line has no area");
    }

    [Test]
    public void Ellipse_and_rounded_rectangle_have_curved_corners()
    {
        AssertPoints(Draw("<ellipse cx=\"50\" cy=\"40\" rx=\"30\" ry=\"10\"/>"), (80, 40), (50, 50), (20, 40), (50, 30), (80, 40));
        // ry is taken from rx, and a radius is at most half a side.
        AssertPoints(Draw("<rect x=\"10\" y=\"10\" width=\"40\" height=\"20\" rx=\"5\"/>"),
            (15, 10), (45, 10), (50, 15), (50, 25), (45, 30), (15, 30), (10, 25), (10, 15), (15, 10));
        AssertPoints(Draw("<rect x=\"10\" y=\"10\" width=\"40\" height=\"20\" rx=\"99\" ry=\"99\"/>"),
            (30, 10), (30, 10), (50, 20), (50, 20), (30, 30), (30, 30), (10, 20), (10, 20), (30, 10));
    }

    [TestCase("M10 10 h20 v5 H5 V40 z", "10,10 30,10 30,15 5,15 5,40")]
    [TestCase("m10 10 20 0 0 5", "10,10 30,10 30,15")]
    [TestCase("M10,10l5-5.5.5.5", "10,10 15,4.5 15.5,5")]
    [TestCase("M0 0 C0 10 10 10 10 0 S20 -10 20 0", "0,0 10,0 20,0")]
    [TestCase("M0 0 Q5 10 10 0 T20 0 t10 0", "0,0 10,0 20,0 30,0")]
    [TestCase("M10 10 z l5 5", "10,10 15,15")]
    [TestCase("M10 10 L20 20 5", "10,10 20,20")]
    [TestCase("L20 20 M1 1 2 2", "1,1 2,2")]
    public void Path_commands_reach_their_end_points(string data, string expected) =>
        AssertPoints(Draw($"<path d=\"{data}\" stroke=\"black\"/>"), expected.Split(' ').Select(p => p.Split(','))
            .Select(p => (double.Parse(p[0], CultureInfo.InvariantCulture), double.Parse(p[1], CultureInfo.InvariantCulture))).ToArray());

    [Test]
    public void Smooth_and_quadratic_curves_have_the_control_points_of_the_cubic_they_stand_for()
    {
        static string Curves(string d) => string.Join("", Regex.Matches(Draw($"<path d=\"{d}\"/>"), @".* c\n").Select(m => m.Value));
        Assert.That(Curves("M0 0 C0 10 10 10 10 0 S20 -10 20 0"), Is.EqualTo(Curves("M0 0 C0 10 10 10 10 0 C10 -10 20 -10 20 0")));
        Assert.That(Curves("M0 0 Q6 9 12 0 T24 0"), Is.EqualTo(Curves("M0 0 C4 6 8 6 12 0 C16 -6 20 -6 24 0")));
        Assert.That(Curves("M0 0 S6 9 12 0"), Is.EqualTo(Curves("M0 0 C0 0 6 9 12 0")), "nothing to mirror");
    }

    [TestCase("M20 50 A30 30 0 0 1 80 50", 50, 20)]    // over the top
    [TestCase("M20 50 a30 30 0 0060 0", 50, 80)]       // under; flags without a space
    [TestCase("M50 20 A30 30 0 1 1 20 50", 50, 80)]    // three quarters
    [TestCase("M20 50 A3 3 0 0 1 80 50", 50, 20)]      // radius too small: scaled up
    public void Arc_follows_its_circle(string data, double throughX, double throughY)
    {
        const double cx = 50, cy = 50, r = 30;
        var numbers = Regex.Matches(Draw($"<path d=\"{data}\" fill=\"none\" stroke=\"black\"/>"), @"[-\d.]+(?=[ \d.-]* [mc]\n)")
            .Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
        var from = (X: numbers[0], Y: 100 - numbers[1]);
        double nearest = double.MaxValue;
        for (int i = 2; i < numbers.Count; i += 6)
        {
            var p = Enumerable.Range(0, 3).Select(k => (X: numbers[i + 2 * k], Y: 100 - numbers[i + 2 * k + 1])).ToArray();
            for (double t = 0; t <= 1; t += 0.125)
            {
                double a = Math.Pow(1 - t, 3), b = 3 * t * (1 - t) * (1 - t), c = 3 * t * t * (1 - t), d = t * t * t;
                double x = a * from.X + b * p[0].X + c * p[1].X + d * p[2].X, y = a * from.Y + b * p[0].Y + c * p[1].Y + d * p[2].Y;
                Assert.That(Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)), Is.EqualTo(r).Within(0.05));
                nearest = Math.Min(nearest, Math.Abs(x - throughX) + Math.Abs(y - throughY));
            }
            from = p[2];
        }
        Assert.That(nearest, Is.LessThan(0.1), "takes the side the flags name");
    }

    // ── Groups and transforms ───────────────────────────────────────────

    [Test]
    public void Group_hands_its_attributes_down_and_the_element_overrides_them()
    {
        var pdf = Draw("<g fill=\"none\" stroke=\"#0000ff\" stroke-width=\"3\"><g><path d=\"M0 0 H5\"/><path d=\"M0 0 H5\" stroke=\"#ff0000\"/></g></g><path d=\"M0 0 H5 V5\"/>");
        Assert.That(Regex.Matches(pdf, @".* RG").Select(m => m.Value), Is.EqualTo(new[] { "0 0 1 RG", "1 0 0 RG" }));
        Assert.That(Regex.Matches(pdf, @"3 w\n"), Has.Count.EqualTo(2));
        Assert.That(pdf, Does.Match(@"0 0 0 rg\n[^f]*f\n"), "outside the group the defaults hold");
    }

    [TestCase("translate(10,20)", 11, 22)]
    [TestCase("translate(10)", 11, 2)]
    [TestCase("scale(2)", 2, 4)]
    [TestCase("scale(2 3)", 2, 6)]
    [TestCase("rotate(90)", -2, 1)]
    [TestCase("rotate(90 10 10)", 18, 1)]
    [TestCase("matrix(1 2 3 4 5 6)", 12, 16)]
    [TestCase("skewX(45)", 3, 2)]
    [TestCase("skewY(45)", 1, 3)]
    [TestCase("translate(10 20) scale(2), rotate(90)", 6, 22)]
    [TestCase("wobble(3) translate(10 20)", 11, 22)]
    [TestCase("translate(10 20", 1, 2)]
    public void Transform_moves_the_shape(string transform, double x, double y) =>
        Assert.That(Points(Draw($"<path transform=\"{transform}\" d=\"M1 2 H9 V9\"/>"))[0], Is.EqualTo((x, y)));

    [Test]
    public void Transforms_nest_and_scale_the_stroke()
    {
        var pdf = Draw("<g transform=\"translate(10 10)\"><g transform=\"scale(4)\"><path d=\"M1 2 H5\" stroke=\"black\" stroke-width=\".5\" stroke-dasharray=\"1\"/></g></g>");
        AssertPoints(pdf, (14, 18), (30, 18));
        Assert.That(pdf, Does.Contain("2 w\n").And.Contain("[4] 0 d\n"));
    }

    // ── The view box and the size ───────────────────────────────────────

    [Test]
    public void View_box_may_start_anywhere() =>
        AssertPoints(Draw("<path d=\"M-50 -20 H0 V30\"/>", "viewBox=\"-50 -20 100 100\""), (0, 0), (50, 0), (50, 50));

    [TestCase("width=\"200\" height=\"100\" viewBox=\"0 0 50 50\"", 100, 100)] // fits inside, in the view box's proportions
    [TestCase("height=\"100\" viewBox=\"0 0 50 25\"", 200, 100)]
    [TestCase("width=\"100\" viewBox=\"0 0 50 25\"", 100, 50)]
    [TestCase("width=\"100%\" viewBox=\"0 0 500 250\"", 500, 250)]
    [TestCase("width=\"120px\" height=\"80\"", 120, 80)]
    public void Drawing_has_the_size_its_root_gives(string root, double width, double height)
    {
        var doc = SvgParser.Parse(Encoding.UTF8.GetBytes($"<svg {root}/>"))!.Value;
        Assert.That(((double)doc.Width, (double)doc.Height), Is.EqualTo((width, height)).Within(0.01));
    }

    [Test]
    public void Drawing_is_cut_at_the_view_box() =>
        Assert.That(Draw("<circle cx=\"0\" cy=\"0\" r=\"500\"/>"), Does.Contain("0 0 100 100 re W n\n"));

    // ── Colours and CSS ─────────────────────────────────────────────────

    [TestCase("#f00", "1 0 0")]
    [TestCase("#ff0000", "1 0 0")]
    [TestCase("#FF0000FF", "1 0 0")]
    [TestCase("rgb(255, 0, 51)", "1 0 0.2")]
    [TestCase("rgb(100%, 0%, 20%)", "1 0 0.2")]
    [TestCase("rebeccapurple", "0.4 0.2 0.6")]
    [TestCase("Coral", "1 0.498 0.3137")]
    [TestCase("lightgrey", "0.8275 0.8275 0.8275")]
    [TestCase("currentColor", "0 0 1")]
    [TestCase("no-such-colour", "0 1 0")]  // as if it were not there: the group's
    [TestCase("var(--x)", "0 1 0")]
    public void Colours_are_read(string colour, string expected) =>
        Assert.That(Draw($"<g fill=\"#00ff00\" color=\"#0000ff\"><path d=\"M0 0 H5 V5\" fill=\"{colour}\"/></g>"), Does.Match($@"{Regex.Escape(expected)} rg\n[^f]*f\n"));

    [TestCase("rect", "", "1 0 0")]
    [TestCase(".a", "", "1 0 0")]
    [TestCase("#me", "", "1 0 0")]
    [TestCase("circle, .z , rect.a", "", "1 0 0")]
    [TestCase("*", "", "1 0 0")]
    [TestCase(".a.b", "", "1 0 0")]
    [TestCase(".a.c", "", "0 1 0")]
    [TestCase("circle", "", "0 1 0")]
    [TestCase("g .a", "", "0 1 0")]              // not a simple selector: left out
    [TestCase("rect", "style=\"fill: blue\"", "0 0 1")]
    public void Css_rules_set_the_same_properties(string selector, string style, string expected)
    {
        var pdf = Draw($"<style>/* x */ @import url(x.css); @media print {{ .a {{ fill: black }} }} {selector} {{ stroke:none; fill : red ; --y: 1 }}</style>" +
                       $"<rect id=\"me\" class=\"a b\" width=\"5\" height=\"5\" fill=\"#00ff00\" {style}/>");
        Assert.That(pdf, Does.Match($@"{Regex.Escape(expected)} rg\n[^f]*f\n"));
    }

    [Test]
    public void More_specific_css_rule_wins_then_the_later_one()
    {
        var pdf = Draw("<style>#i{fill:#010000}</style><style>.c{fill:#020000}.d{fill:#030000}rect{fill:#040000}</style>" +
                       "<rect class=\"d c\" width=\"5\" height=\"5\"/><rect id=\"i\" class=\"c\" width=\"5\" height=\"5\"/><rect width=\"5\" height=\"5\"/>");
        Assert.That(Regex.Matches(pdf, @"([\d.]+) 0 0 rg").Select(m => Math.Round(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 255)), Is.EqualTo(new[] { 3, 1, 4 }));
    }

    [Test]
    public void Stroke_painted_first_leaves_the_fill_on_top()
    {
        Assert.That(Regex.Matches(Draw("<path d=\"M1 1H9V9\" stroke=\"red\" style=\"paint-order: stroke\"/>"), @"\n(S|f|B)\n").Select(m => m.Groups[1].Value), Is.EqualTo(new[] { "S", "f" }));
        // A halo as wide as the letters would hide them.
        Assert.That(Draw("<text y=\"9\" stroke=\"white\" stroke-width=\"5\" paint-order=\"stroke fill\">x</text>"), Does.Not.Contain(" Tr\n").And.Contain("0 0 0 rg\n"));
    }

    [Test]
    public void Dash_offset_is_never_negative() =>
        Assert.That(Draw("<path d=\"M1 1H9\" stroke=\"red\" stroke-dasharray=\"3 1 1\" stroke-dashoffset=\"-2\"/>"), Does.Contain("[3 1 1] 8 d\n"));

    // ── Text ────────────────────────────────────────────────────────────

    /// <summary>The text pieces of a page: font, size, position (y down) and what a reader extracts.</summary>
    private static List<(string Font, double Size, double X, double Y, string Text)> Texts(string file, string? content = null)
    {
        var result = new List<(string, double, double, double, string)>();
        foreach (Match text in Regex.Matches(content ?? Content(file), @"BT\n(.*?)ET\n", RegexOptions.Singleline))
        {
            var at = Regex.Match(text.Value, @"([-\d.]+) ([-\d.]+) Tm");
            foreach (Match run in Regex.Matches(text.Value, @"/(F\d+) ([\d.]+) Tf\n([^/]*)"))
                result.Add((run.Groups[1].Value, Value(run.Groups[2]), Value(at.Groups[1]), Math.Round(100 - Value(at.Groups[2]), 2), Decode(file, run.Groups[1].Value, run.Groups[3].Value)));
        }
        return result;
        static double Value(Group g) => double.Parse(g.Value, CultureInfo.InvariantCulture);
    }

    private static string Decode(string file, string font, string shown)
    {
        if (Regex.Match(shown, @"\((.*)\) Tj") is { Success: true } literal) return literal.Groups[1].Value;
        string id = Regex.Match(file, $@"/{font} (\d+) 0 R").Groups[1].Value;
        string map = Regex.Match(file, $@"\n{id} 0 obj\n<<.*?/ToUnicode (\d+) 0 R").Groups[1].Value;
        var letters = Regex.Matches(Regex.Match(file, $@"\n{map} 0 obj.*?endobj", RegexOptions.Singleline).Value, @"<(\w{4})> <(\w+)>\r?\n")
            .GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => g.First().Groups[2].Value);
        var hex = string.Concat(Regex.Matches(shown, "<(\\w*)>").Select(m => m.Groups[1].Value));
        return Encoding.BigEndianUnicode.GetString(Convert.FromHexString(string.Concat(Enumerable.Range(0, hex.Length / 4).Select(i => letters.GetValueOrDefault(hex.Substring(4 * i, 4), "FFFD")))));
    }

    private static List<(string Font, double Size, double X, double Y, string Text)> DrawText(string body, Action<PdfWriter>? setup = null) =>
        Texts(File($"<svg viewBox=\"0 0 100 100\">{body}</svg>", setup));

    private static double Width(string text, string font, float size) => PdfWriter.MeasureStandardText(text, font, size);

    [Test]
    public void Text_is_real_text_at_its_position()
    {
        var pdf = Draw("<text x=\"10\" y=\"20\" font-size=\"8px\" fill=\"#ff0000\">Größe &amp; (Maß) &lt;&#8364;&gt;</text>");
        Assert.That(pdf, Does.Match(@"1 0 0 rg\nBT\n/F1 8 Tf\n1 0 0 1 10 80 Tm\n"));
        Assert.That(pdf, Does.Contain(@"(Gr\366\337e & \(Ma\337\) <\200>) Tj"));
    }

    [TestCase("start", 0)]
    [TestCase("middle", 0.5)]
    [TestCase("end", 1)]
    public void Text_anchor_places_the_whole_line(string anchor, double part)
    {
        var line = DrawText($"<g text-anchor=\"{anchor}\"><text x=\"50\" y=\"20\" font-size=\"10\">One <tspan font-weight=\"bold\">two</tspan></text></g>");
        double one = Width("One ", "F1", 10), two = Width("two", "F2", 10);
        Assert.That(line.Select(t => (t.Font, t.Text)), Is.EqualTo(new[] { ("F1", "One "), ("F2", "two") }));
        Assert.That(line[0].X, Is.EqualTo(50 - part * (one + two)).Within(0.01));
        Assert.That(line[1].X, Is.EqualTo(50 - part * (one + two) + one).Within(0.01));
    }

    [Test]
    public void Tspans_start_lines_of_their_own()
    {
        var lines = DrawText("""
            <text x="50" y="40" font-size="10" text-anchor="middle">
              <tspan x="50" dy="-0.5em">First </tspan>
              <tspan x="50" dy="1.2em"> Second</tspan>
              <tspan x="50" dy="1em"></tspan>
              <tspan x="50" y="90" dx="3">Third</tspan>
            </text>
            """);
        Assert.That(lines.Select(l => (l.Text, l.Y)), Is.EqualTo(new[] { ("First", 35d), ("Second", 47d), ("Third", 90d) }));
        Assert.That(lines[1].X, Is.EqualTo(50 - Width("Second", "F1", 10) / 2).Within(0.01));
        Assert.That(lines[2].X, Is.EqualTo(53 - Width("Third", "F1", 10) / 2).Within(0.01));
    }

    [TestCase("dy=\"0.35em\"", 23.5)]
    [TestCase("dy=\"5\"", 25)]
    [TestCase("dominant-baseline=\"middle\"", 22.6)]
    [TestCase("dominant-baseline=\"central\"", 23.5)]
    [TestCase("alignment-baseline=\"central\"", 23.5)]
    [TestCase("dominant-baseline=\"hanging\"", 27.2)]
    [TestCase("style=\"dominant-baseline: text-after-edge\"", 17.9)]
    [TestCase("dominant-baseline=\"alphabetic\"", 20)]
    public void Text_baseline_is_moved(string attributes, double y) =>
        Assert.That(DrawText($"<text x=\"5\" y=\"20\" font-size=\"10\" {attributes}>x</text>").Single().Y, Is.EqualTo(y).Within(0.06));

    [TestCase("", "Helvetica")]
    [TestCase("font-family=\"'Arial', system-ui, sans-serif\"", "Helvetica")]
    [TestCase("font-family=\"Unknown Face\" font-weight=\"600\"", "Helvetica-Bold")]
    [TestCase("font-weight=\"500\" font-style=\"italic\"", "Helvetica-Oblique")]
    [TestCase("font-family=\"ui-monospace, 'SF Mono', monospace\"", "Courier")]
    [TestCase("font-family=\"Consolas\" font-weight=\"bold\" font-style=\"oblique\"", "Courier-BoldOblique")]
    [TestCase("style=\"font-family: Times New Roman, serif\"", "NotoSerif")]
    [TestCase("font-family=\"Georgia\" font-weight=\"bolder\"", "NotoSerif-Bold")]
    public void Font_family_weight_and_style_choose_the_font(string attributes, string expected)
    {
        var file = File($"<svg viewBox=\"0 0 100 100\"><text y=\"20\" {attributes}>Label</text></svg>");
        var text = Texts(file).Single();
        Assert.That(text.Text, Is.EqualTo("Label"));
        var font = Regex.Match(file, $@"/{text.Font} (\d+) 0 R").Groups[1].Value;
        Assert.That(file, Does.Match($@"\n{font} 0 obj\n<<[^\n]*/BaseFont /{expected}[ -]"));
    }

    [Test]
    public void Font_size_may_depend_on_the_parent() =>
        Assert.That(DrawText("<g font-size=\"20\"><text y=\"9\" font-size=\"50%\">a<tspan font-size=\"2em\">b</tspan><tspan style=\"font-size:9pt\">c</tspan></text></g>").Select(t => t.Size),
            Is.EqualTo(new[] { 10d, 20d, 12d }));

    [TestCase("bold 12px 'DejaVu Sans Mono', monospace", "F5", 12)]
    [TestCase("italic 400 0.5em/1.2 sans-serif", "F3", 10)]
    [TestCase("700 9pt Arial", "F2", 12)]
    [TestCase("menu", "F1", 20)]
    public void Font_shorthand_is_read(string font, string expected, double size) =>
        Assert.That(DrawText($"<g font-size=\"20\"><text y=\"30\" style=\"font: {font}\">a</text></g>").Select(t => (t.Font, t.Size)), Is.EqualTo(new[] { (expected, size) }));

    [Test]
    public void Inherit_keeps_what_the_parent_has() =>
        Assert.That(DrawText("<g font-weight=\"bold\" text-anchor=\"end\"><text x=\"50\" y=\"9\" font-weight=\"inherit\" style=\"text-anchor: inherit\">a</text></g>").Select(t => (t.Font, t.X < 50)), Is.EqualTo(new[] { ("F2", true) }));

    [Test]
    public void Text_turns_and_grows_with_its_transform()
    {
        var pdf = Draw("<g transform=\"translate(50 50) rotate(90) scale(2)\"><text x=\"5\" font-size=\"6\">up</text></g>");
        Assert.That(pdf, Does.Contain("/F1 12 Tf\n0 -1 1 0 50 40 Tm\n"));
    }

    [Test]
    public void White_space_is_collapsed_unless_it_is_kept()
    {
        Assert.That(DrawText("<text>\n  a \t b\n c <tspan> d </tspan> </text>").Select(t => t.Text), Is.EqualTo(new[] { "a b c ", "d" }));
        Assert.That(DrawText("<text xml:space=\"preserve\"> a\n b </text>").Single().Text, Is.EqualTo(" a  b "));
    }

    [Test]
    public void Letters_the_font_lacks_come_from_the_fallback_fonts_and_then_from_the_document_font()
    {
        var text = DrawText("<text x=\"5\" y=\"20\" font-size=\"10\">a → \U0001F6C7 \uF05A?</text>", w =>
        {
            using var resource = typeof(PdfWriter).Assembly.GetManifestResourceStream("AdocNet.Converters.Pdf.Resources.fa-solid.ttf")!;
            using var font = new MemoryStream();
            resource.CopyTo(font);
            w.RegisterEmbeddedFont("F1", TrueTypeFont.Parse(font.ToArray()));
        });
        Assert.That(string.Concat(text.Select(t => t.Text)), Is.EqualTo("a → \U0001F6C7 \uF05A?"));
        Assert.That(text[0].Font, Is.EqualTo("F1"), "Latin text stays in Helvetica");
        Assert.That(text.Select(t => t.Font).Distinct().Count(), Is.EqualTo(4));
    }

    [Test]
    public void Letters_are_spaced_and_the_line_is_measured_with_the_spaces()
    {
        var file = File("<svg viewBox=\"0 0 100 100\"><text x=\"50\" y=\"20\" font-size=\"10\" letter-spacing=\"0.2em\" text-anchor=\"end\">abc</text></svg>");
        Assert.That(Content(file), Does.Contain("2 Tc\n"));
        Assert.That(Texts(file).Single().X, Is.EqualTo(50 - Width("abc", "F1", 10) - 6).Within(0.01));
    }

    [Test]
    public void A_wider_font_is_narrowed_to_the_width_the_drawing_expects()
    {
        // Boxes are laid out for the author's font: Noto Serif would run over their edge.
        var pdf = Draw("<text y=\"20\" font-size=\"10\" font-family=\"serif\">Nothing leaves the computer</text>");
        double narrowed = double.Parse(Regex.Match(pdf, @"([\d.]+) Tz").Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.That(narrowed, Is.InRange(75, 99));
    }

    [TestCase("fill=\"none\" stroke=\"red\"", "1 Tr")]
    [TestCase("stroke=\"red\"", "2 Tr")]
    [TestCase("fill=\"none\"", "")]
    [TestCase("visibility=\"hidden\"", "")]
    public void Outlined_text_is_stroked(string attributes, string mode)
    {
        var pdf = Draw($"<text y=\"20\" {attributes}>x</text>");
        Assert.That(Regex.Match(pdf, @"\d Tr").Value, Is.EqualTo(mode));
        Assert.That(pdf.Contains("BT\n"), Is.EqualTo(mode.Length > 0));
    }

    [TestCase("&#xD800;a&#xDC00;&#x1;&#0;&#xFFFF;")]
    [TestCase("a</tspan>b</text>")]
    [TestCase("&undefined;")]
    public void Characters_that_are_none_do_no_harm(string text) =>
        Assert.DoesNotThrow(() => Draw($"<text y=\"20\">{text}</text>"));

    // ── Markers, use ────────────────────────────────────────────────────

    private const string Arrow = "<path d=\"M0 0L10 5L0 10Z\"/></marker></defs>";

    [Test]
    public void Marker_end_points_along_the_line()
    {
        const string marker = "<defs><marker id=\"a\" markerUnits=\"userSpaceOnUse\" markerWidth=\"10\" markerHeight=\"10\" refX=\"10\" refY=\"5\" orient=\"auto\">" + Arrow;
        AssertPoints(Draw(marker + "<path d=\"M10 20 H50\" fill=\"none\" stroke=\"red\" marker-end=\"url(#a)\"/>"), (10, 20), (50, 20), (40, 15), (50, 20), (40, 25));
        AssertPoints(Draw(marker + "<line x1=\"50\" y1=\"10\" x2=\"50\" y2=\"40\" stroke=\"red\" style=\"marker-end: url('#a')\"/>"), (50, 10), (50, 40), (55, 30), (50, 40), (45, 30));
        // The end of a curve points away from its last control point.
        AssertPoints(Draw(marker + "<path d=\"M10 20 C10 20 50 0 50 40\" stroke=\"red\" marker-end=\"url(#a)\"/>"), (10, 20), (50, 40), (55, 30), (50, 40), (45, 30));
    }

    [Test]
    public void Marker_grows_with_the_stroke_and_takes_its_colour_from_its_own_place()
    {
        var pdf = Draw("<defs fill=\"#0000ff\"><marker id=\"a\" markerWidth=\"10\" markerHeight=\"10\" refX=\"0\" refY=\"5\">" + Arrow +
                       "<g fill=\"none\" stroke=\"red\" stroke-width=\"2\"><path d=\"M10 20 H50\" marker-end=\"url(#a)\"/></g>");
        AssertPoints(pdf, (10, 20), (50, 20), (50, 10), (70, 20), (50, 30));
        Assert.That(pdf, Does.Match(@"0 0 1 rg\n(?:[^\n]* [ml]\n)+h\nf\n"));
    }

    [Test]
    public void Marker_start_can_be_turned_around()
    {
        var pdf = Draw("<defs><marker id=\"a\" markerUnits=\"userSpaceOnUse\" markerWidth=\"10\" markerHeight=\"10\" refX=\"10\" refY=\"5\" orient=\"auto-start-reverse\">" + Arrow +
                       "<path d=\"M10 20 H50\" stroke=\"red\" marker-start=\"url(#a)\" marker-end=\"url(#a)\"/>");
        AssertPoints(pdf, (10, 20), (50, 20), (20, 25), (10, 20), (20, 15), (40, 15), (50, 20), (40, 25));
    }

    [Test]
    public void Marker_mid_is_at_every_corner_and_not_inside_an_arc()
    {
        const string marker = "<defs><marker id=\"a\" markerUnits=\"userSpaceOnUse\" markerWidth=\"4\" markerHeight=\"4\" viewBox=\"0 0 8 8\" refX=\"4\" refY=\"4\" orient=\"0\"><path d=\"M4 4H8\"/></marker></defs>";
        AssertPoints(Draw(marker + "<polyline points=\"10,10 30,10 30,40 50,40\" fill=\"none\" stroke=\"red\" marker-mid=\"url(#a)\"/>"),
            (10, 10), (30, 10), (30, 40), (50, 40), (30, 10), (32, 10), (30, 40), (32, 40));
        Assert.That(Regex.Matches(Draw(marker + "<path d=\"M20 50 A30 30 0 0 1 80 50 H90\" fill=\"none\" stroke=\"red\" marker-mid=\"url(#a)\"/>"), @"\nf\n").Count, Is.EqualTo(1));
    }

    [Test]
    public void Marker_at_a_corner_points_between_its_two_sides()
    {
        var pdf = Draw("<defs><marker id=\"a\" markerUnits=\"userSpaceOnUse\" orient=\"auto\" overflow=\"visible\"><path d=\"M0 0H10\"/></marker></defs>" +
                       "<path d=\"M10 10 H30 V40\" fill=\"none\" stroke=\"red\" marker-mid=\"url(#a)\"/>");
        AssertPoints(pdf, (10, 10), (30, 10), (30, 40), (30, 10), (37.07, 17.07));
        Assert.That(Regex.Matches(pdf, "W n").Count, Is.EqualTo(1), "overflow=\"visible\" leaves only the clip of the drawing");
    }

    [Test]
    public void Use_draws_a_copy_at_its_place_in_its_style()
    {
        var pdf = Draw("<defs><g id=\"box\"><path d=\"M0 0H5\"/></g></defs><use href=\"#box\" x=\"10\" y=\"20\" fill=\"#ff0000\"/><use xlink:href=\"#box\" transform=\"scale(2)\" x=\"3\"/>");
        AssertPoints(pdf, (10, 20), (15, 20), (6, 0), (16, 0));
        Assert.That(Regex.Matches(pdf, @"([\d. ]+) rg").Select(m => m.Groups[1].Value), Is.EqualTo(new[] { "1 0 0", "0 0 0" }));
    }

    [Test]
    public void Used_symbol_fits_its_view_box_in_the_size_of_the_use()
    {
        var pdf = Draw("<symbol id=\"s\" viewBox=\"0 0 10 10\"><path d=\"M0 0H10V10\"/></symbol><use href=\"#s\" x=\"10\" y=\"10\" width=\"40\" height=\"20\"/>");
        AssertPoints(pdf, (20, 10), (40, 10), (40, 30));
        Assert.That(pdf, Does.Match(@"\nW n\nq\n|h\nW n\n"), "and is cut there");
    }

    [TestCase("<use href=\"other.svg#a\"/><use href=\"#missing\"/><use href=\"http://localhost:9/a.svg#b\"/><use/>")]
    [TestCase("<image href=\"file:///C:/secret.png\" width=\"9\" height=\"9\"/><foreignObject width=\"9\" height=\"9\"><path d=\"M0 0H5\"/></foreignObject>")]
    public void References_out_of_the_file_draw_nothing(string body) =>
        AssertPoints(Draw(body + "<path id=\"b\" d=\"M1 1 H5\"/>"), (1, 1), (5, 1));

    [Test]
    public void Switch_draws_the_first_child_it_can() =>
        AssertPoints(Draw("<switch><foreignObject/><path d=\"M1 1 H5\"/><path d=\"M2 2 H5\"/></switch>"), (1, 1), (5, 1));

    // ── Gradients ───────────────────────────────────────────────────────

    /// <summary>The gradients a drawing uses: where their coordinates (x, y pairs) are in the drawing, and the shading.</summary>
    private static List<(List<(double X, double Y)> At, string Shading)> Gradients(string body)
    {
        var file = File($"<svg viewBox=\"0 0 100 100\">{body}</svg>");
        string resources = Regex.Match(file, @"/Type /Page /.*?/Pattern (\d+) 0 R").Groups[1].Value;
        var result = new List<(List<(double, double)>, string)>();
        foreach (Match used in Regex.Matches(Content(file), @"/Pattern cs /(P\d+) scn\n"))
        {
            string id = Regex.Match(file, $@"\n{resources} 0 obj\n<<.*?/{used.Groups[1].Value} (\d+) 0 R").Groups[1].Value;
            var pattern = Regex.Match(file, $@"\n{id} 0 obj\n<< /Type /Pattern /PatternType 2 /Shading (\d+) 0 R /Matrix \[(.*?)\] >>");
            Assert.That(pattern.Success, Is.True, file);
            var m = Numbers(pattern.Groups[2].Value);
            string shading = Regex.Match(file, $@"\n{pattern.Groups[1].Value} 0 obj\n(.*?)\nendobj", RegexOptions.Singleline).Groups[1].Value;
            var c = Numbers(Regex.Match(shading, @"/Coords \[(.*?)\]").Groups[1].Value);
            result.Add(((c.Length == 4 ? new[] { (c[0], c[1]), (c[2], c[3]) } : [(c[0], c[1]), (c[3], c[4]), (c[3] + c[5], c[4])])
                .Select(p => (Math.Round(m[0] * p.Item1 + m[2] * p.Item2 + m[4], 2), Math.Round(100 - (m[1] * p.Item1 + m[3] * p.Item2 + m[5]), 2))).ToList(), shading));
        }
        return result;
        static double[] Numbers(string list) => list.Split(' ').Select(n => double.Parse(n, CultureInfo.InvariantCulture)).ToArray();
    }

    private const string RedToBlue = "<stop offset=\"0\" stop-color=\"#ff0000\"/><stop offset=\"100%\" style=\"stop-color:#0000ff\"/>";

    [Test]
    public void Linear_gradient_spans_the_shape()
    {
        var (at, shading) = Gradients($"<linearGradient id=\"g\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\">{RedToBlue}</linearGradient><g transform=\"translate(10 0)\"><rect x=\"10\" y=\"20\" width=\"40\" height=\"30\" fill=\"url(#g)\"/></g>").Single();
        Assert.That(at, Is.EqualTo(new[] { (20d, 20d), (20d, 50d) }));
        Assert.That(shading, Does.Contain("/ShadingType 2").And.Contain("/Extend [true true]").And.Contain("/C0 [1 0 0] /C1 [0 0 1]"));
    }

    [Test]
    public void Gradient_defaults_run_from_left_to_right() =>
        Assert.That(Gradients($"<linearGradient id=\"g\">{RedToBlue}</linearGradient><circle cx=\"50\" cy=\"50\" r=\"20\" fill=\"url(#g)\"/>").Single().At,
            Is.EqualTo(new[] { (30d, 30d), (70d, 30d) }));

    [Test]
    public void Radial_gradient_in_the_space_of_the_drawing()
    {
        var (at, shading) = Gradients($"<radialGradient id=\"g\" gradientUnits=\"userSpaceOnUse\" cx=\"40\" cy=\"30\" r=\"10%\" fx=\"42\" gradientTransform=\"translate(5 0)\">{RedToBlue}</radialGradient><rect x=\"10\" y=\"20\" width=\"40\" height=\"30\" fill=\"url(#g)\"/>").Single();
        Assert.That(at, Is.EqualTo(new[] { (47d, 30d), (45d, 30d), (55d, 30d) }), "focus, centre, right edge");
        Assert.That(shading, Does.Contain("/ShadingType 3"));
    }

    [Test]
    public void Gradient_takes_what_it_lacks_from_the_one_it_names()
    {
        var (at, shading) = Gradients($"<linearGradient id=\"base\" x2=\"0\" y2=\"1\">{RedToBlue}</linearGradient><linearGradient id=\"g\" xlink:href=\"#base\" y2=\"0.5\"/><rect width=\"40\" height=\"30\" fill=\"url(#g)\"/>").Single();
        Assert.That(at, Is.EqualTo(new[] { (0d, 0d), (0d, 15d) }));
        Assert.That(shading, Does.Contain("/C0 [1 0 0] /C1 [0 0 1]"));
    }

    [Test]
    public void Stops_become_pieces_and_two_at_one_place_a_hard_edge()
    {
        string shading = Gradients("<linearGradient id=\"g\"><stop offset=\"0.2\" stop-color=\"#ff0000\"/><stop offset=\"0.6\" stop-color=\"#0000ff\"/><stop offset=\"0.1\" stop-color=\"white\"/><stop offset=\"1\"/></linearGradient><rect width=\"40\" height=\"30\" fill=\"url(#g)\"/>").Single().Shading;
        Assert.That(shading, Does.Contain("/FunctionType 3").And.Contain("/Bounds [0.2 0.6]").And.Contain("/Encode [0 1 0 1 0 1]"));
        Assert.That(Regex.Matches(shading, @"/C0 \[(.*?)\] /C1 \[(.*?)\]").Select(m => m.Groups[1].Value + ">" + m.Groups[2].Value), Is.EqualTo(new[] { "1 0 0>1 0 0", "1 0 0>0 0 1", "1 1 1>0 0 0" }));
    }

    [TestCase("<linearGradient id=\"g\"><stop stop-color=\"#ff0000\"/></linearGradient>", "fill=\"url(#g)\"", "1 0 0")]
    [TestCase("<linearGradient id=\"g\" x2=\"0\">" + RedToBlue + "</linearGradient>", "fill=\"url(#g)\"", "0 0 1")]
    [TestCase("<linearGradient id=\"g\"/>", "fill=\"url(#g)\"", null)]
    [TestCase("", "fill=\"url(#g) #00ff00\"", "0 1 0")]
    [TestCase("", "fill=\"url(#g)\"", null)]
    [TestCase("", "fill=\"url(http://localhost:9/x.svg#g)\"", null)]
    public void Gradient_that_is_none_is_one_colour_or_nothing(string gradient, string fill, string? colour) =>
        Assert.That(Regex.Match(Draw($"{gradient}<rect width=\"40\" height=\"30\" {fill}/>"), @"([\d. ]+) rg\n") is { Success: true } m ? m.Groups[1].Value : null, Is.EqualTo(colour));

    [Test]
    public void Gradient_on_a_flat_line_and_on_text_is_its_average_colour()
    {
        string gradient = $"<linearGradient id=\"g\">{RedToBlue}</linearGradient>";
        Assert.That(Draw(gradient + "<path d=\"M0 5H9\" stroke=\"url(#g)\"/>"), Does.Contain("0.5 0 0.5 RG\n"));
        Assert.That(Draw(gradient + "<text y=\"9\" fill=\"url(#g)\">x</text>"), Does.Contain("0.5 0 0.5 rg\n"));
        Assert.That(Draw(gradient + "<path d=\"M0 5L9 9\" stroke=\"url(#g)\"/>"), Does.Match(@"/Pattern CS /P\d+ SCN\n"));
    }

    // ── Clip paths ──────────────────────────────────────────────────────

    [TestCase("<rect x=\"10\" y=\"10\" width=\"20\" height=\"30\"/>", "", "10 90 m\n30 90 l\n30 60 l\n10 60 l\nh\nW n\n")]
    [TestCase("<rect x=\"10\" y=\"10\" width=\"20\" height=\"30\" fill=\"none\" clip-rule=\"evenodd\"/>", "", "10 90 m\n30 90 l\n30 60 l\n10 60 l\nh\nW* n\n")]
    [TestCase("<rect x=\"0.5\" width=\"0.5\" height=\"1\"/>", "clipPathUnits=\"objectBoundingBox\"", "25 100 m\n50 100 l\n50 50 l\n25 50 l\nh\nW n\n")]
    public void Clip_path_cuts_what_uses_it(string clip, string units, string expected)
    {
        var pdf = Draw($"<clipPath id=\"c\" {units}>{clip}</clipPath><rect width=\"50\" height=\"50\" clip-path=\"url(#c)\"/><path d=\"M1 1H9\"/>");
        Assert.That(pdf, Does.Match("q\n" + Regex.Escape(expected) + @"[^qQ]*Q\n[^qQ]*9 99 l\nf\n"));
    }

    [Test]
    public void Clip_paths_of_a_group_and_its_child_both_count()
    {
        var pdf = Draw("<clipPath id=\"a\"><path d=\"M0 0H50V50Z\"/></clipPath><clipPath id=\"b\"><path d=\"M0 0H20V20Z\"/><circle r=\"5\"/></clipPath>" +
                       "<g clip-path=\"url(#a)\" transform=\"translate(10 0)\"><path clip-path=\"url(#b)\" d=\"M1 1H9\"/><path d=\"M2 2H9\"/></g>");
        Assert.That(Regex.Matches(pdf, @"^W n$", RegexOptions.Multiline).Count, Is.EqualTo(3), "a and b, then a for the second shape");
        AssertPoints(pdf, (11, 1), (19, 1), (12, 2), (19, 2));
        Assert.That(pdf, Does.Contain("10 100 m\n60 100 l\n60 50 l\nh\nW n\n"));
    }

    [Test]
    public void Empty_clip_path_hides_and_a_missing_one_does_not()
    {
        Assert.That(Draw("<clipPath id=\"c\"/><path clip-path=\"url(#c)\" d=\"M1 1H9\"/>"), Does.Match(@"q\n0 0 0 0 re\nW n\n[^qQ]*1 99 m\n9 99 l\nf\nQ\n"));
        AssertPoints(Draw("<path clip-path=\"url(#c)\" d=\"M1 1H9\"/>"), (1, 1), (9, 1));
    }

    // ── Input that cannot be trusted ────────────────────────────────────

    [Test]
    public void Malformed_file_is_drawn_up_to_the_error() =>
        AssertPoints(Draw("<path d=\"M1 1 H5\"/><g><path d=\"M2 2 H5\"/><oops</g><path d=\"M3 3 H5\"/>"), (1, 1), (5, 1), (2, 2), (5, 2));

    [Test]
    public void Document_type_and_its_entities_are_not_read()
    {
        var secret = Path.GetTempFileName();
        try
        {
            System.IO.File.WriteAllText(secret, "SECRET");
            string bomb = string.Concat(Enumerable.Range(1, 30).Select(i => $"<!ENTITY e{i} \"&e{i - 1};&e{i - 1};&e{i - 1};&e{i - 1};\">"));
            var file = File($"<?xml version=\"1.0\"?><!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"http://localhost:9/svg11.dtd\" [<!ENTITY e0 \"boom\">{bomb}<!ENTITY x SYSTEM \"{new Uri(secret)}\">]>" +
                            "<svg viewBox=\"0 0 100 100\"><text x=\"1\" y=\"9\">a&e30;&x;b</text><path d=\"M1 1 H5\"/></svg>");
            AssertPoints(Content(file), (1, 1), (5, 1));
            Assert.That(file, Does.Not.Contain("SECRET").And.Not.Contain("boom"));
        }
        finally { System.IO.File.Delete(secret); }
    }

    [TestCase("<g>", "</g>", 50_000)]
    [TestCase("<g>", "", 50_000)]
    [TestCase("<svg viewBox=\"0 0 9 9\">", "</svg>", 5_000)]
    public void Deep_nesting_ends(string open, string close, int count) =>
        Assert.DoesNotThrow(() => Draw(string.Concat(Enumerable.Repeat(open, count)) + "<path d=\"M1 1 H5\"/>" + string.Concat(Enumerable.Repeat(close, count))));

    [TestCase("<g id=\"e0\"><path d=\"M1 1 H5\"/></g>", "<g id=\"e{0}\"><use href=\"#e{1}\"/><use href=\"#e{1}\"/><use href=\"#e{1}\"/></g>", "<use href=\"#e60\"/>", 60)]
    [TestCase("", "<g id=\"e{0}\"><use href=\"#e{2}\"/></g>", "<use href=\"#e1\"/>", 30_000)]
    [TestCase("", "<g id=\"e{0}\"><use href=\"#e{0}\"/><path d=\"M1 1 H5\"/><use href=\"#e{0}\"/></g>", "", 2_000)]
    [TestCase("", "<marker id=\"e{0}\" overflow=\"visible\"><path d=\"M1 1L2 2L3 3L4 4\" marker=\"url(#e{0})\" marker-mid=\"url(#e{1})\"/></marker>", "<path d=\"M1 1L2 2L3 3L4 4\" marker=\"url(#e60)\"/>", 60)]
    [TestCase("", "<linearGradient id=\"e{0}\" href=\"#e{2}\"/>", "<rect width=\"5\" height=\"5\" fill=\"url(#e1)\"/>", 30_000)]
    [TestCase("<linearGradient id=\"all\">", "<a/>", "</linearGradient>", 40_000)]
    [TestCase("", "<clipPath id=\"e{0}\" clip-path=\"url(#e{0})\"><use href=\"#e{0}\"/><path clip-path=\"url(#e{1})\" d=\"M1 1 H5\"/></clipPath><rect width=\"5\" height=\"5\" clip-path=\"url(#e{0})\"/>", "", 5_000)]
    [TestCase("<style>.a.a.a.a.a.a.a.a.a.a.a.a{fill:red}</style>", "<g class=\"b c d e f g h i j k l m n o p q a\"/><style>*{{stroke-dasharray:1 2 3 4 5 6 7 8 9 1 2 3 4 5 6 7 8 9}}</style>", "", 20_000)]
    public void Drawing_that_multiplies_itself_ends(string first, string repeated, string last, int count)
    {
        var svg = new StringBuilder("<svg viewBox=\"0 0 100 100\">").Append(first);
        for (int i = 1; i <= count; i++) svg.AppendFormat(CultureInfo.InvariantCulture, repeated, i, i - 1, i + 1);
        svg.Append(last);
        if (first.Contains("\"all\""))
            for (int i = 0; i < count; i++) svg.Append(CultureInfo.InvariantCulture, $"<linearGradient id=\"g{i}\" href=\"#all\"/><path fill=\"url(#g{i})\" d=\"M1 1 H5\"/>");
        var time = Stopwatch.StartNew();
        var file = File(svg.Append("<path d=\"M7 7 H9\"/></svg>").ToString());
        Assert.That(time.Elapsed, Is.LessThan(TimeSpan.FromSeconds(8)));
        Assert.That(file, Has.Length.LessThan(60_000_000));
    }

    [TestCase("transform=\"scale(1e300) scale(1e300)\" d=\"M1e999 0 L1e308 -1e308 A1e200 1e-200 0 0 1 NaN 5\"")]
    [TestCase("d=\"M0 0 A0 0 0 0 0 5 5 a1 1 0 2 2 1 1 A\"")]
    [TestCase("d=\"M - L . , e e5 5e 5e+ --1 +-3 ٣ 𝟛\"")]
    [TestCase("d=\"M0 0 H5\" stroke=\"red\" stroke-width=\"-1\" stroke-dasharray=\"0 0 -5\" stroke-miterlimit=\"x\"")]
    [TestCase("d=\"M0 0 H5\" fill=\"rgb(\" stroke=\"url(\" style=\"fill:;:;stroke\" transform=\"rotate(\"")]
    public void Nonsense_gives_well_formed_operators(string attributes)
    {
        var pdf = Draw($"<path {attributes}/>");
        Assert.That(pdf, Does.Not.Match("NaN|Infinity|∞|E[+-]?[0-9]"));
        Assert.That(Regex.Matches(pdf, @"^q$", RegexOptions.Multiline).Count, Is.EqualTo(Regex.Matches(pdf, @"^Q$", RegexOptions.Multiline).Count));
    }

    [TestCase("viewBox=\"0 0 1e-300 5\"")]
    [TestCase("viewBox=\"0 0 5 1e-60\" width=\"5\"")]
    [TestCase("viewBox=\"0 0 -5 5\" width=\"5\" height=\"5\"")]
    [TestCase("width=\"0\" height=\"5\"")]
    public void Drawing_without_a_size_is_none(string root) =>
        Assert.That(SvgParser.Parse(Encoding.UTF8.GetBytes($"<svg {root}><path d=\"M1 1 H5\"/></svg>")), Is.Null);

    [TestCase("<?xml version=\"1.0\" encoding=\"utf-16\"?>")]
    [TestCase("\r\n  <?xml version=\"1.0\"?>")]
    [TestCase("")]
    public void Encodings_are_detected(string start)
    {
        string svg = start + "<svg viewBox=\"0 0 100 100\"><path d=\"M1 1 H5\"/></svg>";
        foreach (var encoding in new Encoding[] { new UTF8Encoding(false), new UTF8Encoding(true), Encoding.Unicode, Encoding.BigEndianUnicode, new UnicodeEncoding(false, false), new UnicodeEncoding(true, false) })
        {
            var bytes = encoding.GetPreamble().Concat(encoding.GetBytes(svg)).ToArray();
            Assert.That(SvgParser.Parse(bytes)?.Shapes, Has.Count.EqualTo(1), encoding.EncodingName);
        }
    }

    [TestCase("ISO-8859-1", "é")]
    [TestCase("windows-1252", "é")]
    [TestCase("utf-8", "\uFFFD")]
    public void Declared_single_byte_encoding_is_read(string encoding, string letter)
    {
        var bytes = Encoding.Latin1.GetBytes($"<?xml version=\"1.0\" encoding='{encoding}'?><svg viewBox=\"0 0 9 9\"><text>é</text></svg>");
        Assert.That(SvgParser.Parse(bytes)?.Shapes[0].Text?[0].Text, Is.EqualTo(letter));
    }

    [Test]
    public void Prefixed_elements_are_read_and_foreign_ones_are_not()
    {
        var file = File("<svg:svg xmlns:svg=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 100\"><svg:path d=\"M1 1 H5\"/><other:path d=\"M2 2 H5\"/><svg:script>x</svg:script></svg:svg>");
        AssertPoints(Content(file), (1, 1), (5, 1));
    }

    // ── In a document ───────────────────────────────────────────────────

    private static (string File, PdfPageLayout Layout) Document(string svg, bool accessible = false, bool titlePage = false)
    {
        var dir = Directory.CreateTempSubdirectory("adocnet-svg-").FullName;
        try
        {
            var path = Path.Combine(dir, "drawing.svg");
            System.IO.File.WriteAllText(path, svg);
            var doc = AdocParser.Parse(titlePage ? "= Title\n:title-page:\n\nBody.\n" : "Before.\n\nimage::drawing.svg[A drawing]\n\nAfter.\n").Document;
            var options = new PdfRenderOptions
            {
                BaseDirectory = dir,
                Accessibility = accessible,
                TitlePage = titlePage ? new PdfTitlePageOptions { LogoImagePath = path, LogoWidth = 100 } : null,
                FooterImagePath = titlePage ? path : null,
            };
            return (Encoding.Latin1.GetString(new PdfRenderer().RenderToBytes(doc, options)), new PdfRenderer().LayoutPages(doc, options));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test]
    public void Preview_shapes_carry_their_transform_and_leave_out_what_is_not_filled()
    {
        var (_, layout) = Document("<svg viewBox=\"0 0 20 10\"><g transform=\"translate(1 2) scale(2)\" fill=\"#ff0000\"><path d=\"M0 0 H3 V3 Z\"/><path fill=\"none\" stroke=\"red\" d=\"M0 0 H3\"/></g></svg>", titlePage: true);
        var shape = layout.Pages[0].Items.OfType<PdfPageImage>().First().Shapes!.Single();
        Assert.That(shape, Is.EqualTo(new PdfPageShape(new PdfColor(1, 0, 0), "M1 2L7 2L7 8Z")));
    }

    [Test]
    public void Accessible_output_embeds_the_fonts_of_a_drawing_and_keeps_it_one_figure()
    {
        var (file, _) = Document("<svg viewBox=\"0 0 100 40\"><text x=\"5\" y=\"20\">Label</text><text x=\"5\" y=\"30\" font-family=\"monospace\">code</text><text x=\"5\" y=\"30\" font-family=\"serif\">serif</text></svg>", accessible: true);
        var figure = Regex.Match(file, @"/Figure <</MCID \d+>> BDC\n(.*?)EMC\n", RegexOptions.Singleline).Groups[1].Value;

        Assert.That(Texts(file, figure).Select(t => t.Text), Is.EqualTo(new[] { "Label", "code", "serif" }));
        Assert.That(Regex.Matches(file, "/BaseFont /NotoSerif ").Count, Is.EqualTo(2), "the one of the document: a composite font and its descendant");
        Assert.That(Regex.Match(file, "/Resources << /Font <<(.*?)>>").Groups[1].Value, Does.Not.Match(@"/F[1-7] "));
        Assert.That(Regex.Matches(file, @"\bB(DC|MC)\n").Count, Is.EqualTo(Regex.Matches(file, @"\bEMC\n").Count));
    }

    [Test]
    public void Text_of_a_logo_is_in_the_page_layout()
    {
        var (_, layout) = Document("<svg viewBox=\"0 0 50 25\"><text x=\"5\" y=\"20\" font-size=\"10\" font-weight=\"bold\" fill=\"#0000ff\">Logo</text></svg>", titlePage: true);
        var items = layout.Pages[0].Items;
        var image = items.OfType<PdfPageImage>().First();
        var text = items.OfType<PdfPageText>().First(t => t.Text == "Logo");
        Assert.That((text.X, text.Baseline, text.FontSize), Is.EqualTo((image.X + 10, image.Y + 40, 20f)).Within(0.01));
        Assert.That((text.Bold, text.Color), Is.EqualTo((true, new PdfColor(0, 0, 1))));
    }

    [Test]
    public void Footer_drawing_finds_its_resources_on_every_page()
    {
        // The footer is drawn when the pages are already written.
        var (file, _) = Document($"<svg viewBox=\"0 0 100 40\"><text x=\"5\" y=\"20\">→</text><text x=\"5\" y=\"20\" font-family=\"serif\">s</text><linearGradient id=\"g\">{RedToBlue}</linearGradient><rect width=\"9\" height=\"9\" opacity=\"0.5\" fill=\"url(#g)\"/></svg>", titlePage: true);
        var pages = Regex.Matches(file, "/Type /Page /.*").Select(m => m.Value).ToList();
        Assert.That(pages, Has.Count.EqualTo(2));
        foreach (Match font in Regex.Matches(file, @"/(F\d+) [\d.]+ Tf"))
            Assert.That(pages, Has.All.Contain($"/{font.Groups[1].Value} "));
        Assert.That(pages, Has.All.Contain("/ExtGState ").And.All.Contain("/Pattern "));
    }
}
