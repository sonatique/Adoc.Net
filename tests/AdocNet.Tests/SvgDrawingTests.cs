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
        Regex.Matches(content, @"([-\d.]+) ([-\d.]+) [mlc]\n")
            .Select(m => (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                          height - double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))).ToList();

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
}
