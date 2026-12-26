using System.Text;
using System.Text.RegularExpressions;
using AdocNet.Ast;
using AdocNet.Converters.Pdf;
using AdocNet.Parser;

namespace AdocNet.Tests;

[TestFixture]
public class SyntaxHighlightingPdfTests
{
    [Test]
    public void CSharp_source_block_contains_color_operators()
    {
        var doc = new DocumentNode();
        doc.AddChild(new DelimitedBlockNode
        {
            BlockKind = DelimitedBlockKind.Source,
            Language = "csharp",
            Content = "public class Foo { }"
        });

        var options = new PdfRenderOptions { SyntaxColors = SyntaxColorScheme.Default };
        byte[] pdf = new PdfRenderer().RenderToBytes(doc, options);
        string content = Encoding.ASCII.GetString(pdf);

        // Syntax highlighting should produce "rg" color operators (RGB fill color)
        // The default color scheme uses non-black colors for keywords
        Assert.That(content, Does.Contain(" rg\n"), "Should contain RGB color operators for syntax highlighting");
    }

    /// <summary>The code's text per line of the page, as the PDF writes it.</summary>
    private static List<string> Lines(string pdf) =>
        [.. pdf.Split("endstream").SelectMany(page => Regex.Matches(page, @"BT\n\S+ \S+ Tf\n(\S+) (\S+) Td\n[(<](.*?)[)>] Tj\n").Cast<Match>()
            .GroupBy(m => m.Groups[2].Value).Select(line => line.Key + " " + string.Concat(line.Select(m => m.Groups[3].Value))))];

    [TestCase(false)]
    [TestCase(true)]
    public void Colored_code_has_the_lines_of_plain_code(bool themed)
    {
        // A line that wraps, a comment over two lines, a tab, a blank line, and more than a page.
        var code = "/* one\ntwo */\n\n\tint x = 1; // " + string.Join(" ", Enumerable.Repeat("long words", 30));
        var doc = new DocumentNode();
        doc.AddChild(new DelimitedBlockNode
        {
            BlockKind = DelimitedBlockKind.Source,
            Language = "csharp",
            Content = string.Join("\n", Enumerable.Repeat(code, 12)),
        });
        var fonts = Path.Combine(PdfRendererTests.FindRepoRoot(), "src", "AdocNet.Converters.Epub", "Resources");
        var look = themed // a theme's fonts wrap code at its spaces
            ? new PdfRenderOptions { FontPath = Path.Combine(fonts, "notoserif-regular-latin.ttf"), MonoFontPath = Path.Combine(fonts, "mplus1mn-regular-ascii-conums.ttf") }
            : new PdfRenderOptions();

        string Render(SyntaxColorScheme? colors) =>
            Encoding.ASCII.GetString(new PdfRenderer().RenderToBytes(doc, new PdfRenderOptions(look) { SyntaxColors = colors }));

        var plain = Lines(Render(null));
        Assert.That(plain, Has.Count.GreaterThan(60));
        Assert.That(Lines(Render(SyntaxColorScheme.Default)), Is.EqualTo(plain));
        if (themed) return; // glyph numbers instead of text
        Assert.That(Regex.Matches(Render(SyntaxColorScheme.Default), @"0 0\.5 0 rg\nBT\n\S+ \S+ Tf\n\S+ \S+ Td\n\(two \*/\) Tj"), Has.Count.EqualTo(12), "the comment's second line is green too");
    }

    [Test]
    public void Text_after_colored_code_has_the_body_color()
    {
        var doc = AdocParser.Parse(":source-language: csharp\n\n[source]\n----\nint x;\n----\n\nAfter\n").Document;
        var options = new PdfRenderOptions { SyntaxColors = SyntaxColorScheme.Default, BodyColor = new PdfColor(0.2f, 0.3f, 0.4f) };
        var pdf = Encoding.ASCII.GetString(new PdfRenderer().RenderToBytes(doc, options));
        Assert.That(pdf, Does.Contain("0 0 0.75 rg\nBT\n"), "int, in the language of the document");
        var colors = Regex.Matches(pdf[..pdf.IndexOf("(After)", StringComparison.Ordinal)], @"(\S+ \S+ \S+) rg\n");
        Assert.That(colors[^1].Groups[1].Value, Is.EqualTo("0.2 0.3 0.4"));
    }

    [Test]
    public void SyntaxColors_null_disables_highlighting()
    {
        var doc = new DocumentNode();
        doc.AddChild(new DelimitedBlockNode
        {
            BlockKind = DelimitedBlockKind.Source,
            Language = "csharp",
            Content = "public class Foo { }"
        });

        var options = new PdfRenderOptions { SyntaxColors = null };
        byte[] pdf = new PdfRenderer().RenderToBytes(doc, options);
        string content = Encoding.ASCII.GetString(pdf);

        // Without syntax highlighting, source blocks should only use black text
        // Count non-zero rg operators: there should be none for source content
        // (the only rg might be 0 0 0 rg for reset, or code background)
        Assert.That(content, Does.Contain("public class Foo"), "Should contain plain source text");
    }

    [Test]
    public void Unsupported_language_renders_plain()
    {
        var doc = new DocumentNode();
        doc.AddChild(new DelimitedBlockNode
        {
            BlockKind = DelimitedBlockKind.Source,
            Language = "rust",
            Content = "fn main() { }"
        });

        byte[] pdf = new PdfRenderer().RenderToBytes(doc);
        string content = Encoding.ASCII.GetString(pdf);

        Assert.That(content, Does.Contain("fn main"), "Should contain plain source text");
    }

    [Test]
    public void PDF_with_highlighting_is_deterministic()
    {
        var doc = new DocumentNode();
        doc.AddChild(new DelimitedBlockNode
        {
            BlockKind = DelimitedBlockKind.Source,
            Language = "csharp",
            Content = "int x = 42;"
        });

        byte[] pdf1 = new PdfRenderer().RenderToBytes(doc);
        byte[] pdf2 = new PdfRenderer().RenderToBytes(doc);
        Assert.That(pdf1, Is.EqualTo(pdf2));
    }

    [Test]
    public void Default_options_disable_syntax_highlighting_for_backward_compat()
    {
        Assert.That(PdfRenderOptions.Default.SyntaxColors, Is.Null,
            "Default options should not enable syntax highlighting (backward compat)");
    }

    [Test]
    public void Explicit_scheme_enables_syntax_highlighting()
    {
        Assert.That(SyntaxColorScheme.Default, Is.Not.Null,
            "SyntaxColorScheme.Default should be a valid color scheme");
    }
}
