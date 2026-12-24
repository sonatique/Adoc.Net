using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AdocNet.Converters.Pdf;
using AdocNet.Parser;

namespace AdocNet.Tests.Converters.Pdf;

/// <summary>Row spans, header cells, titles and links of tables, with the standard fonts and with embedded ones.</summary>
[TestFixture(false)]
[TestFixture(true)]
public class PdfTableLayoutTests(bool embeddedFonts)
{
    private static readonly PdfColor Blue = new(0.2f, 0.4f, 0.6f);
    private const string BlueFill = "0.2 0.4 0.6 rg";

    private static string RepoFont(string fileName)
    {
        var dir = TestContext.CurrentContext.TestDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "AdocNet.slnx")))
            dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir!, "src", "AdocNet.Converters.Epub", "Resources", fileName);
    }

    /// <summary>The content of each page.</summary>
    private List<string> Pages(string adoc)
    {
        var options = new PdfRenderOptions
        {
            FontPath = embeddedFonts ? RepoFont("notoserif-regular-latin.ttf") : null,
            BoldFontPath = embeddedFonts ? RepoFont("notoserif-bold-latin.ttf") : null,
            TableHeaderBackground = Blue,
            ShowPageNumbers = false,
        };
        var pdf = Encoding.Latin1.GetString(new PdfRenderer().RenderToBytes(AdocParser.Parse(adoc).Document, options));
        Document = pdf;
        return Regex.Matches(pdf, @"stream\r?\n(.*?)endstream", RegexOptions.Singleline).Select(m => m.Groups[1].Value)
            .Where(s => s.Contains(" Td\n")).ToList();
    }

    private string Document { get; set; } = "";

    private static float F(Group g) => float.Parse(g.Value, CultureInfo.InvariantCulture);

    private static List<(float X1, float Y1, float X2, float Y2)> Lines(string page) =>
        Regex.Matches(page, @"(-?[\d.]+) (-?[\d.]+) m (-?[\d.]+) (-?[\d.]+) l")
            .Select(m => (F(m.Groups[1]), F(m.Groups[2]), F(m.Groups[3]), F(m.Groups[4]))).ToList();

    private static List<float> Baselines(string page) =>
        Regex.Matches(page, @"(-?[\d.]+) (-?[\d.]+) Td").Select(m => F(m.Groups[2])).ToList();

    [Test]
    public void No_rule_crosses_a_cell_over_several_rows()
    {
        var lines = Lines(Pages("|===\n.2+|tall |a |b\n|c |d\n|e |f |g\n|===\n").Single());
        float left = lines.Min(l => l.X1), right = lines.Max(l => l.X2);
        var across = lines.Where(l => l.Y1 == l.Y2).OrderByDescending(l => l.Y1).ToList();
        Assert.That(across, Has.Count.EqualTo(4));
        Assert.That(across[1].X1, Is.GreaterThan(left + 1), "the rule between the spanned rows starts after the tall cell");
        Assert.That(across.Where((_, i) => i != 1).Select(l => l.X1), Is.All.EqualTo(left));
        Assert.That(across.Select(l => l.X2), Is.All.EqualTo(right).Within(0.02f));
    }

    [Test]
    public void A_held_column_has_its_edge_in_every_row()
    {
        var lines = Lines(Pages("|===\n|a .2+|tall |b\n|c |d\n|===\n").Single());
        var down = lines.Where(l => l.X1 == l.X2).ToList();
        Assert.That(down.GroupBy(l => l.X1).Select(g => g.Count()), Is.EqualTo(new[] { 2, 2, 2, 2 }));
    }

    [Test]
    public void A_cell_over_several_rows_uses_the_height_of_them_all()
    {
        var words = string.Join(" ", Enumerable.Repeat("word", 60));
        float Height(string adoc)
        {
            var lines = Lines(Pages(adoc).Single());
            return lines.Max(l => l.Y1) - lines.Min(l => l.Y2);
        }
        var text = Pages($"[cols=\"1,1\"]\n|===\n.3+|{words} |a\n|b\n|c\n|===\n").Single();
        float tall = Height($"[cols=\"1,1\"]\n|===\n.3+|{words} |a\n|b\n|c\n|===\n");
        float alone = Height($"[cols=\"1,1\"]\n|===\n|{words} |a\n|===\n");
        Assert.That(tall, Is.EqualTo(alone).Within(0.1f), "no more than its own text needs");
        Assert.That(Baselines(text).Min(), Is.GreaterThan(Lines(text).Min(l => l.Y2)), "its text stays in the table");
    }

    [TestCase("")]
    [TestCase("|Head |Head\n\n")]
    public void A_cell_over_rows_on_several_pages_goes_on_at_the_top_of_the_next(string header)
    {
        var words = string.Join(" ", Enumerable.Range(0, 700).Select(_ => "word"));
        var rows = string.Concat(Enumerable.Range(0, 79).Select(_ => "|row\n"));
        var pages = Pages($"[cols=\"1,1\"]\n|===\n{header}.80+|{words} |row\n{rows}|===\n");
        Assert.That(pages, Has.Count.GreaterThan(1));
        int words0 = 0;
        foreach (var page in pages)
        {
            var lines = Lines(page);
            Assert.That(Baselines(page).Min(), Is.GreaterThan(lines.Min(l => Math.Min(l.Y1, l.Y2))), "text stays in the table's part");
            Assert.That(Baselines(page).Min(), Is.GreaterThan(60), "and above the bottom margin");
            float left = lines.Min(l => l.X1), right = lines.Max(l => l.X2);
            var full = lines.Where(l => l.Y1 == l.Y2 && l.X1 <= left + 0.01f && l.X2 >= right - 0.01f).Select(l => l.Y1).ToList();
            Assert.That(full.Max(), Is.EqualTo(lines.Max(l => l.Y1)), "closed above");
            Assert.That(full.Min(), Is.EqualTo(lines.Min(l => l.Y2)).Within(0.02f), "closed below");
            words0 += Regex.Matches(page, "word").Count;
        }
        if (!embeddedFonts) Assert.That(words0, Is.EqualTo(700), "no word is lost or shown twice");
    }

    [Test]
    public void A_header_cell_in_a_body_row_looks_like_one()
    {
        var page = Pages("|===\nh|one |two\n.2+h|three |four\n|five\n|===\n").Single();
        var fills = Regex.Matches(page, Regex.Escape(BlueFill) + @"\s+(-?[\d.]+) (-?[\d.]+) (-?[\d.]+) (-?[\d.]+) re").ToList();
        Assert.That(fills, Has.Count.EqualTo(2));
        Assert.That(F(fills[1].Groups[4]), Is.EqualTo(2 * F(fills[0].Groups[4])).Within(0.1f), "the whole cell is filled");
        Assert.That(page, Does.Contain("1 1 1 rg"), "white text on it");
        Assert.That(Regex.Matches(page, @"/(F\d+) [\d.]+ Tf").Select(m => m.Groups[1].Value).Distinct().Count(), Is.EqualTo(2), "and bold");
    }

    [Test]
    public void Titled_tables_are_numbered()
    {
        var text = Text("= D\n\n.First\n|===\n|a\n|===\n\n|===\n|b\n|===\n\n.Second\n|===\n|c\n|===\n");
        Assert.That(text, Does.Contain("Table 1. First").And.Contain("Table 2. Second").And.Not.Contain("Table 3."));
        Assert.That(Text("= D\n:table-caption: Tableau\n\n.First\n|===\n|a\n|===\n"), Does.Contain("Tableau 1. First"));
    }

    private static string Text(string adoc) => PdfTextExtractor.NormalizeText(PdfTextExtractor.ExtractText(
        new PdfRenderer().RenderToBytes(AdocParser.Parse(adoc).Document, PdfRenderOptions.A4)));

    [Test]
    public void A_title_stays_with_its_table()
    {
        for (int lines = 30; lines < 60; lines++)
        {
            var pages = Pages(string.Concat(Enumerable.Range(0, lines).Select(i => $"p{i} +\n")) + "end\n\n.Title\n|===\n|Head\n\n|a\n|===\n");
            Assert.That(Lines(pages[^1]), Is.Not.Empty);
            if (pages.Count > 1 && Lines(pages[0]).Count == 0)
                Assert.That(Baselines(pages[1]).Max(), Is.GreaterThan(Lines(pages[1]).Max(l => l.Y1)), "the title is above its table");
        }
    }

    [Test]
    public void A_link_beside_a_footnote_stays_a_link()
    {
        Pages("|===\n|See https://example.org[site]footnote:[Note.]\n|===\n");
        Assert.That(Document, Does.Contain("/URI (https://example.org)").And.Contain("_footnotedef_1").And.Not.Contain("_footnotedef_2"));
    }

    [Test]
    public void A_footnote_mark_in_a_header_has_the_header_colour()
    {
        var page = Pages("|===\n|Head footnote:[Note.] end\n\n|a\n|===\n").First();
        var table = page[..page.LastIndexOf(" l", StringComparison.Ordinal)];
        Assert.That(table, Does.Not.Contain("0 0 0.8 rg"), "not the link colour");
    }

    [Test]
    public void A_footnote_mark_that_does_not_fit_takes_its_word_to_the_next_line()
    {
        var writer = new PdfWriter() { SynthesizeSegmentSpaces = false };
        float width = writer.MeasureText("Link Type", "F1", 10) + 2;
        var lines = writer.WrapSegments([new TextSegment("Link Type", "F1", 10), new TextSegment("[1]", "F1", 6)], width);
        Assert.That(lines.Select(l => string.Concat(l.Select(s => s.Text))), Is.EqualTo(new[] { "Link", "Type[1]" }));
        lines = writer.WrapSegments([new TextSegment("LinkType", "F1", 10), new TextSegment("[1]", "F1", 6)], writer.MeasureText("LinkType", "F1", 10));
        Assert.That(lines, Has.Count.EqualTo(1), "one word stays whole");
    }
}
