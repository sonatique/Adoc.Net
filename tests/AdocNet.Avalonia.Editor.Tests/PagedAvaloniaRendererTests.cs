using System.Linq;
using System.Text;
using global::Avalonia;
using global::Avalonia.Controls;
using global::Avalonia.Headless;
using global::Avalonia.Headless.NUnit;
using AdocNet.Ast;
using AdocNet.Avalonia;
using AdocNet.Converters.Pdf;
using AdocNet.Layout.Builders;
using AdocNet.Parser;

namespace AdocNet.Avalonia.Editor.Tests;

/// <summary>
/// Behavioural tests for <see cref="PagedAvaloniaRenderer"/>: content flows
/// into fixed-size pages by measurement, explicit page breaks force
/// boundaries, and degenerate inputs (empty document, over-tall block) stay
/// well-formed.
/// </summary>
[TestFixture]
public class PagedAvaloniaRendererTests
{
    private static AdocNet.Layout.DocumentLayout Layout(string asciidoc)
    {
        var result = AdocParser.Parse(asciidoc);
        return new LayoutBuilder().Build(result.Document);
    }

    private static StackPanel Blocks(Border page) => (StackPanel)page.Child!;

    [AvaloniaTest]
    public void Empty_document_yields_a_single_empty_page()
    {
        var pages = new PagedAvaloniaRenderer().RenderPages(Layout(""), PageLayoutOptions.A4);

        Assert.That(pages, Has.Count.EqualTo(1));
        Assert.That(Blocks(pages[0]).Children, Is.Empty);
    }

    [AvaloniaTest]
    public void Pages_have_the_configured_dimensions()
    {
        var options = PageLayoutOptions.Letter;
        var pages = new PagedAvaloniaRenderer().RenderPages(Layout("Hello."), options);

        Assert.That(pages[0].Width, Is.EqualTo(options.PageWidth));
        Assert.That(pages[0].Height, Is.EqualTo(options.PageHeight));
    }

    [AvaloniaTest]
    public void Long_document_flows_onto_multiple_pages_without_losing_blocks()
    {
        var source = new StringBuilder();
        for (var i = 0; i < 120; i++)
            source.AppendLine($"Paragraph number {i} with a little bit of content.").AppendLine();

        var pages = new PagedAvaloniaRenderer().RenderPages(Layout(source.ToString()), PageLayoutOptions.A4);

        Assert.That(pages, Has.Count.GreaterThan(1));
        var totalBlocks = pages.Sum(p => Blocks(p).Children.Count);
        Assert.That(totalBlocks, Is.EqualTo(120));
        // Every page but the last should hold at least one block (greedy fill
        // never emits intermediate blank pages).
        foreach (var page in pages)
            Assert.That(Blocks(page).Children, Is.Not.Empty);
    }

    [AvaloniaTest]
    public void Explicit_page_break_forces_a_new_page()
    {
        var pages = new PagedAvaloniaRenderer().RenderPages(
            Layout("Before.\n\n<<<\n\nAfter."), PageLayoutOptions.A4);

        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(Blocks(pages[0]).Children, Has.Count.EqualTo(1));
        Assert.That(Blocks(pages[1]).Children, Has.Count.EqualTo(1));
    }

    [AvaloniaTest]
    public void Page_break_at_document_start_does_not_emit_a_blank_leading_page()
    {
        var pages = new PagedAvaloniaRenderer().RenderPages(
            Layout("<<<\n\nContent."), PageLayoutOptions.A4);

        Assert.That(pages, Has.Count.EqualTo(1));
        Assert.That(Blocks(pages[0]).Children, Has.Count.EqualTo(1));
    }

    [AvaloniaTest]
    public void Overtall_block_gets_its_own_page_and_following_content_continues()
    {
        var huge = string.Join(" ", Enumerable.Repeat("word", 3000));
        var pages = new PagedAvaloniaRenderer().RenderPages(
            Layout($"Intro.\n\n{huge}\n\nOutro."), PageLayoutOptions.A4);

        // Intro | huge (alone, clipped) | outro — the over-tall paragraph must
        // not swallow its neighbours.
        Assert.That(pages, Has.Count.EqualTo(3));
        Assert.That(Blocks(pages[1]).Children, Has.Count.EqualTo(1));
        Assert.That(pages[1].ClipToBounds, Is.True);
    }

    [AvaloniaTest]
    public void Document_title_renders_on_the_first_page()
    {
        var pages = new PagedAvaloniaRenderer().RenderPages(
            Layout("= The Title\n\nBody."), PageLayoutOptions.A4);

        var first = Blocks(pages[0]).Children;
        Assert.That(first, Has.Count.EqualTo(2));
        Assert.That(first[0], Is.InstanceOf<TextBlock>());
        Assert.That(((TextBlock)first[0]).Text, Is.EqualTo("The Title"));
    }

    [AvaloniaTest]
    public void FromPdfPoints_converts_points_to_dips()
    {
        // A4 in points (595 × 842 @72dpi) → DIPs (@96dpi) is a 4/3 scale.
        var options = PageLayoutOptions.FromPdfPoints(595, 842);

        Assert.That(options.PageWidth, Is.EqualTo(595 * 96.0 / 72.0).Within(0.001));
        Assert.That(options.PageHeight, Is.EqualTo(842 * 96.0 / 72.0).Within(0.001));
        Assert.That(options.PageMargin.Left, Is.EqualTo(96).Within(0.001));
    }

    [AvaloniaTest]
    public void Degenerate_margins_are_rejected()
    {
        var options = new PageLayoutOptions
        {
            PageWidth = 100,
            PageHeight = 100,
            PageMargin = new global::Avalonia.Thickness(60),
        };

        Assert.Throws<System.ArgumentException>(() =>
            new PagedAvaloniaRenderer().RenderPages(Layout("x"), options));
    }

    // ── Pages that follow a PDF layout (PdfRenderer.LayoutPages) ──────────

    private static (AdocNet.Layout.DocumentLayout Layout, PdfPageLayout Pdf, PageLayoutOptions Options)
        Themed(string asciidoc, PdfRenderOptions pdfOptions)
    {
        var document = AdocParser.Parse(asciidoc).Document;
        return (new LayoutBuilder().Build(document),
            new PdfRenderer().LayoutPages(document, pdfOptions),
            PageLayoutOptions.FromPdf(pdfOptions));
    }

    private static List<StackPanel> Pieces(Border page) =>
        ((Canvas)page.Child!).Children
            .Select(c => c is Border { Child: StackPanel clipped } ? clipped : c as StackPanel)
            .Where(p => p?.Tag is SourceRange)
            .Select(p => p!)
            .ToList();

    private static IEnumerable<string> PageTexts(Border page) =>
        ((Canvas)page.Child!).Children.OfType<TextBlock>().Select(t => t.Text ?? "");

    [AvaloniaTest]
    public void FromPdf_takes_the_pdf_page_size_and_margins()
    {
        var options = PageLayoutOptions.FromPdf(new PdfRenderOptions
        {
            PageWidth = 612, PageHeight = 792, MarginLeft = 36, MarginTop = 48, MarginRight = 54, MarginBottom = 60,
        });

        Assert.That(options.PageWidth, Is.EqualTo(816).Within(0.001));
        Assert.That(options.PageHeight, Is.EqualTo(1056).Within(0.001));
        Assert.That(options.PageMargin, Is.EqualTo(new global::Avalonia.Thickness(48, 64, 72, 80)));
    }

    [AvaloniaTest]
    public void Pdf_pages_keep_the_page_count_title_page_toc_and_running_content()
    {
        var (layout, pdf, options) = Themed(
            "= Main Title: Subtitle\nAda Writer\n:title-page:\n:toc: macro\n\ntoc::[]\n\n<<<\n== Alpha\n\nText.\n\n<<<\n== Beta\n\nMore.\n",
            new PdfRenderOptions { FooterText = "{page-number} of {page-count}" });

        var pages = new PagedAvaloniaRenderer().RenderPages(layout, pdf, options);

        Assert.That(pages, Has.Count.EqualTo(pdf.Pages.Count).And.Count.EqualTo(4));
        Assert.That(PageTexts(pages[0]), Does.Contain("Main Title").And.Contain("Subtitle").And.Contain("Ada Writer"));
        Assert.That(Pieces(pages[0]), Is.Empty, "the title page has no body blocks (no duplicate title)");
        Assert.That(PageTexts(pages[1]), Does.Contain("Table of Contents").And.Contain("Alpha"));
        Assert.That(Pieces(pages[1]), Is.Empty, "the TOC is drawn from page items, not from the TOC list block");
        Assert.That(PageTexts(pages[2]), Does.Contain("2 of 3"));
        Assert.That(PageTexts(pages[3]), Does.Contain("3 of 3"));
        var beta = layout.Children.OfType<AdocNet.Layout.HeadingLayout>().Last();
        Assert.That(Pieces(pages[3]).Select(p => p.Tag), Has.Member(beta.Source));
    }

    [AvaloniaTest]
    public void Pdf_pages_start_the_body_below_a_toc_drawn_under_the_title()
    {
        var (layout, pdf, options) = Themed("= Doc\n:toc:\n\n== Alpha\n\nText.\n\n=== Beta\n\nMore.\n", new PdfRenderOptions());

        var pages = new PagedAvaloniaRenderer().RenderPages(layout, pdf, options);

        var canvas = (Canvas)pages[0].Child!;
        var tocEntry = canvas.Children.OfType<TextBlock>().Last(t => t.Text == "Beta");
        var firstBody = canvas.Children.OfType<StackPanel>().Where(p => p.Tag is SourceRange { IsNone: false }).Min(Canvas.GetTop);
        Assert.That(firstBody, Is.GreaterThan(Canvas.GetTop(tocEntry)), "the body starts below the TOC, as in the PDF");
    }

    [AvaloniaTest]
    public void Clicking_a_pdf_toc_line_raises_LinkClicked_with_its_section()
    {
        var (layout, pdf, options) = Themed("= Doc\n:toc:\n\n== Alpha\n\nText.\n\n=== Beta\n\nMore.\n", new PdfRenderOptions());
        var renderer = new AvaloniaRenderer();
        var clicks = new List<string>();
        renderer.LinkClicked += (_, e) => { clicks.Add(e.Url); e.Handled = true; };
        var page = new PagedAvaloniaRenderer(renderer).RenderPages(layout, pdf, options)[0];
        var window = new Window { Width = 1000, Height = 1200, Content = page };
        window.Show();
        window.UpdateLayout();

        var items = ((Canvas)page.Child!).Children.OfType<TextBlock>().ToList();
        var betaLine = items.SkipWhile(t => t.Text != "Beta").Take(3).ToList();
        Assert.That(betaLine.Select(t => t.Text), Has.Exactly(1).StartsWith(". "), "title, dot leader, page number");
        var expected = betaLine.Select(t => (Piece: t, Href: (string?)"#_beta"))
            .Append((items.Single(t => t.Text == "Table of Contents"), null));
        foreach (var (piece, href) in expected)
        {
            clicks.Clear();
            var point = piece.TranslatePoint(new global::Avalonia.Point(piece.Bounds.Width / 2, piece.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, global::Avalonia.Input.MouseButton.Left);
            window.MouseUp(point, global::Avalonia.Input.MouseButton.Left);
            Assert.That(clicks, Is.EqualTo(href is null ? Array.Empty<string>() : new[] { href }), piece.Text);
        }
    }

    [AvaloniaTest]
    public void Pdf_pages_start_each_block_on_its_pdf_page()
    {
        var source = new StringBuilder("= Doc\n\n");
        for (var i = 0; i < 60; i++)
            source.AppendLine($"Paragraph {i} with a few words of content.").AppendLine();
        var (layout, pdf, options) = Themed(source.ToString(), new PdfRenderOptions());

        var pages = new PagedAvaloniaRenderer().RenderPages(layout, pdf, options);

        Assert.That(pdf.Pages, Has.Count.GreaterThan(1));
        var firstPiecePage = new Dictionary<SourceRange, int>();
        for (var i = 0; i < pages.Count; i++)
            foreach (var piece in Pieces(pages[i]))
                firstPiecePage.TryAdd((SourceRange)piece.Tag!, i + 1);
        foreach (var block in pdf.Blocks)
            Assert.That(firstPiecePage[block.Source], Is.GreaterThanOrEqualTo(block.PageNumber),
                "never earlier than the PDF; later only when screen text runs longer");
        var onPdfPage = pdf.Blocks.Count(b => firstPiecePage[b.Source] == b.PageNumber);
        Assert.That(onPdfPage, Is.GreaterThan(pdf.Blocks.Count * 9 / 10), $"{onPdfPage}/{pdf.Blocks.Count} on the PDF's page");
    }

    [AvaloniaTest]
    public void Pdf_pages_place_the_block_after_a_new_picture_below_it()
    {
        // A file never shown before: its picture is still decoding when the page is laid out.
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "adocnet-paged-" + System.Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "tall.svg"),
                "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"40\" height=\"300\"><rect width=\"40\" height=\"300\" fill=\"red\"/></svg>");
            var (layout, pdf, options) = Themed("= Doc\n\nimage::tall.svg[Tall]\n\nAfter.\n", new PdfRenderOptions { BaseDirectory = dir });

            var page = new PagedAvaloniaRenderer(new AvaloniaRenderer { BaseDirectory = dir }).RenderPages(layout, pdf, options)[0];

            var tops = Pieces(page).ToDictionary(p => (SourceRange)p.Tag!, Canvas.GetTop);
            Assert.That(tops[layout.Children[1].Source] - tops[layout.Children[0].Source], Is.GreaterThanOrEqualTo(300),
                "the paragraph starts below the picture, not over it");
        }
        finally
        {
            System.IO.Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaTest]
    public void A_block_split_by_the_pdf_continues_on_the_next_page_between_lines()
    {
        // Hard line breaks: headless drawing does not wrap, but it does lay out explicit lines.
        var words = string.Join(" +\n", Enumerable.Range(0, 70).Select(i => $"line {i} of a long paragraph"));
        var (layout, pdf, options) = Themed($"= Doc\n\n{words}\n\n{words}\n", new PdfRenderOptions());

        var pages = new PagedAvaloniaRenderer().RenderPages(layout, pdf, options);

        var continued = pages.Skip(1).SelectMany(Pieces).Where(p => p.RenderTransform is not null).ToList();
        Assert.That(continued, Is.Not.Empty, "a paragraph continues onto a following page");
        foreach (var piece in continued)
        {
            Assert.That(((Border)piece.Parent!).ClipToBounds, Is.True);
            var shift = -((global::Avalonia.Media.TranslateTransform)piece.RenderTransform!).Y;
            // Re-parenting reset the layout: lay the piece out again, alone, to read its lines.
            piece.Measure(new global::Avalonia.Size(piece.Width, double.PositiveInfinity));
            piece.Arrange(new global::Avalonia.Rect(piece.DesiredSize));
            var text = (TextBlock)piece.Children[0];
            Assert.That(text.TextLayout.TextLines, Has.Count.GreaterThan(1), "laid out at the content width");
            var lines = text.TextLayout.TextLines;
            var lineTops = Enumerable.Range(1, lines.Count - 1).Select(i => text.Margin.Top + lines.Take(i).Sum(l => l.Height));
            Assert.That(lineTops, Has.Some.EqualTo(shift).Within(0.01), "the cut falls between two lines");
        }
    }

    private static readonly string LongListing =
        "= Doc\n\n[source,text]\n----\n" +
        string.Join("\n", Enumerable.Range(0, 220).Select(i => $"listing line {i}")) + "\n----\n";

    private static readonly string LongList =
        "= Doc\n\n" + string.Join("\n", Enumerable.Range(0, 160).Select(i => $"* list item {i}")) + "\n";

    private static readonly string LongTable =
        "= Doc\n\n|===\n| Name | Value\n\n" +
        string.Join("\n", Enumerable.Range(0, 140).Select(i => $"| row {i} | value {i}")) + "\n|===\n";

    private static readonly string LongOrderedList =
        "= Doc\n\n" + string.Join("\n", Enumerable.Range(0, 160).Select(i => $". numbered item {i}")) + "\n";

    // Every seventh row starts a cell spanning three rows, so spans cross page cuts.
    private static readonly string LongSpanningTable =
        "= Doc\n\n.Spanning table\n[cols=\"1,1\"]\n|===\n| Key | Value\n\n" +
        string.Join("\n", Enumerable.Range(0, 140).Select(i =>
            i % 7 == 0 ? $".3+| span {i} | value {i}" : i % 7 is 1 or 2 ? $"| value {i}" : $"| key {i} | value {i}")) + "\n|===\n";

    /// <summary>
    /// Text lines wholly inside the window of <paramref name="piece"/> that its page shows:
    /// from its upward shift, as tall as its clipping parent (or the whole piece when not clipped).
    /// </summary>
    private static IEnumerable<(double Top, double Left, string Text)> ShownLines(StackPanel piece)
    {
        double shift = piece.RenderTransform is global::Avalonia.Media.TranslateTransform t ? -t.Y : 0;
        // Re-parenting reset the layout: lay the piece out again, alone, to read its lines.
        piece.Measure(new global::Avalonia.Size(piece.Width, double.PositiveInfinity));
        piece.Arrange(new global::Avalonia.Rect(piece.DesiredSize));
        double height = piece.Parent is Border { ClipToBounds: true } clip ? clip.Height : piece.DesiredSize.Height;
        return TextLines(piece).Where(l => l.Top >= shift - 0.01 && l.Bottom <= shift + height + 0.01)
            .Select(l => (l.Top - shift, l.Left, l.Text));
    }

    private static IEnumerable<(double Top, double Bottom, double Left, string Text)> TextLines(global::Avalonia.Visual root)
    {
        foreach (var textBlock in global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<TextBlock>())
        {
            if (global::Avalonia.VisualExtensions.TranslatePoint(textBlock, new global::Avalonia.Point(0, textBlock.Padding.Top), root) is not { } origin) continue;
            double top = origin.Y;
            foreach (var line in textBlock.TextLayout.TextLines)
            {
                var text = string.Concat(line.TextRuns.Select(r => r.Text.ToString())).TrimEnd('\r', '\n');
                yield return (top, top + line.Height, origin.X, text);
                top += line.Height;
            }
        }
    }

    [AvaloniaTest]
    [TestCase("listing")]
    [TestCase("list")]
    [TestCase("ordered list")]
    [TestCase("titled list")]
    [TestCase("table")]
    [TestCase("table with row spans")]
    public void A_block_spanning_several_pages_shows_each_of_its_lines_once(string kind) =>
        AssertEachLineShownOnce(kind switch
        {
            "titled list" => LongList.Replace("= Doc\n\n", "= Doc\n\n.Titled\n"),
            "listing" => LongListing,
            "list" => LongList,
            "ordered list" => LongOrderedList,
            "table" => LongTable,
            _ => LongSpanningTable,
        }, new AvaloniaRenderer());

    [AvaloniaTest]
    public void A_renderer_overriding_RenderBlock_keeps_its_rendering_on_every_page() =>
        AssertEachLineShownOnce(LongList, new MarkedListRenderer());

    /// <summary>Marks every list item, keeping the list's structure: a custom rendering the pages must keep.</summary>
    private sealed class MarkedListRenderer : AvaloniaRenderer
    {
        protected override Control? RenderBlock(AdocNet.Layout.BlockLayout block)
        {
            var control = base.RenderBlock(block);
            if (block is AdocNet.Layout.ListLayout && control is StackPanel panel)
                foreach (var item in panel.Children.OfType<StackPanel>())
                    if (item.Children.FirstOrDefault() is TextBlock { Inlines: { } inlines })
                        inlines.Insert(0, new global::Avalonia.Controls.Documents.Run("marked "));
            return control;
        }
    }

    private static void AssertEachLineShownOnce(string asciidoc, AvaloniaRenderer renderer)
    {
        var (layout, pdf, options) = Themed(asciidoc, new PdfRenderOptions());
        var block = layout.Children.Single(b => b is not AdocNet.Layout.HeadingLayout);

        var pages = new PagedAvaloniaRenderer(renderer).RenderPages(layout, pdf, options);

        var shown = pages
            .Select(page => Pieces(page).Where(p => Equals(p.Tag, block.Source)).ToList())
            .Where(pieces => pieces.Count > 0)
            .SelectMany(pieces => pieces.SelectMany(ShownLines).OrderBy(l => l.Top).ThenBy(l => l.Left))
            .Select(l => l.Text)
            .Where(text => text.Length > 0)
            .ToList();
        var whole = new StackPanel { Width = options.PageWidth - options.PageMargin.Left - options.PageMargin.Right };
        whole.Children.Add(renderer.Render(block)!);
        whole.Measure(new global::Avalonia.Size(whole.Width, double.PositiveInfinity));
        whole.Arrange(new global::Avalonia.Rect(whole.DesiredSize));
        var expected = TextLines(whole).OrderBy(l => l.Top).ThenBy(l => l.Left).Select(l => l.Text).Where(text => text.Length > 0).ToList();

        Assert.That(pages.Count(page => Pieces(page).Any(p => Equals(p.Tag, block.Source))), Is.GreaterThan(2), "the block spans several pages");
        Assert.That(expected, Has.Count.GreaterThan(100));
        Assert.That(shown, Is.EqualTo(expected), "every line shown once, in order");
        var continued = pages.SelectMany(page => Pieces(page).Where(p => Equals(p.Tag, block.Source))).Skip(1).ToList();
        Assert.That(continued.Select(p => TextLines(p).Count()), Has.All.LessThan(expected.Count / 2),
            "pages after the first lay out only part of the block");
    }

    [AvaloniaTest]
    public void Pdf_pages_add_a_page_rather_than_drop_text_that_runs_longer_on_screen()
    {
        var (layout, pdf, _) = Themed("= Doc\n\n" + string.Join("\n\n", Enumerable.Range(0, 30).Select(i => $"Para {i}.")),
            new PdfRenderOptions());
        // Screen pages much shorter than the PDF's: everything must still be placed.
        var small = new PageLayoutOptions { PageWidth = 794, PageHeight = 374, PageMargin = new global::Avalonia.Thickness(96) };

        var pages = new PagedAvaloniaRenderer().RenderPages(layout, pdf, small);

        Assert.That(pages, Has.Count.GreaterThan(pdf.Pages.Count));
        Assert.That(pages.SelectMany(Pieces).Select(p => p.Tag).Distinct().Count(), Is.EqualTo(31), "title + 30 paragraphs");
    }

    // ── Blocks measure as they show, whatever text size the host passes down ──

    /// <summary>Every formula is a box 10 em wide and 1 em tall: its width follows the text size.</summary>
    private sealed class WideFormula : IStemRenderer
    {
        public StemGraphic? Render(string content, string stemType, bool display) =>
            new("M0 0L10 0L10 1L0 1Z", 10, 0.75, 0.25);
    }

    /// <summary>Shows the pages in a window whose text size differs from Avalonia's default (12).</summary>
    private static Window Host(IEnumerable<Border> pages)
    {
        var stack = new StackPanel();
        foreach (var page in pages) stack.Children.Add(page);
        var window = new Window { Width = 900, Height = 1200, FontSize = 24, Content = new ScrollViewer { Content = stack } };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    [AvaloniaTest]
    public void A_heading_keeps_its_top_margin_after_a_wrapped_paragraph_with_or_without_a_formula()
    {
        // At 24 px the formula paragraph wraps; at Avalonia's default 12 px it would fit on one line.
        const string withFormula = "Un jeune axolotl grandit selon stem:[x] et atteint 25 cm.";
        const string withoutFormula = "Un jeune axolotl grandit selon une loi de croissance bien connue et atteint 25 cm.";
        double Gap(string paragraph)
        {
            var pdfOptions = new PdfRenderOptions { StemRenderer = new WideFormula() };
            var (layout, pdf, options) = Themed($"= Doc\n:stem: latexmath\n\n== Growth\n\n{paragraph}\n\n== Care\n\nKeep the water cool.\n", pdfOptions);
            var renderer = new AvaloniaRenderer { StemRenderer = new WideFormula(), Theme = new AvaloniaRenderTheme { BodyFontSize = 24 } };
            var pages = new PagedAvaloniaRenderer(renderer).RenderPages(layout, pdf, options);
            var window = Host(pages);

            var canvas = (Canvas)pages[0].Child!;
            TextBlock Shown(AdocNet.Layout.BlockLayout block) =>
                (TextBlock)Pieces(pages[0]).Single(p => Equals(p.Tag, block.Source)).Children[0];
            var text = Shown(layout.Children.OfType<AdocNet.Layout.ParagraphLayout>().First());
            var care = Shown(layout.Children.OfType<AdocNet.Layout.HeadingLayout>().Last());
            Assert.That(text.TextLayout.TextLines, Has.Count.EqualTo(2), "the paragraph wraps");
            double textBottom = global::Avalonia.VisualExtensions.TranslatePoint(text, new global::Avalonia.Point(0, text.Bounds.Height), canvas)!.Value.Y;
            double careTop = global::Avalonia.VisualExtensions.TranslatePoint(care, default, canvas)!.Value.Y;
            window.Close();
            return careTop - textBottom;
        }

        double gapWith = Gap(withFormula), gapWithout = Gap(withoutFormula);

        Assert.That(gapWith, Is.EqualTo(gapWithout).Within(0.5), "same gap with and without the formula");
        Assert.That(gapWithout, Is.EqualTo(8 + 12).Within(0.5), "the paragraph's bottom margin plus the heading's top margin");
    }

    [AvaloniaTest]
    public void Pages_filled_by_measure_hold_their_blocks_at_the_host_text_size()
    {
        var source = new StringBuilder();
        for (var i = 0; i < 80; i++)
            source.AppendLine($"Paragraph {i}.").AppendLine();
        var renderer = new AvaloniaRenderer { Theme = new AvaloniaRenderTheme { BodyFontSize = 24 } };
        var options = PageLayoutOptions.A4;

        var pages = new PagedAvaloniaRenderer(renderer).RenderPages(Layout(source.ToString()), options);
        Host(pages);

        var contentHeight = options.PageHeight - options.PageMargin.Top - options.PageMargin.Bottom;
        foreach (var page in pages)
            Assert.That(Blocks(page).Children.Sum(c => c.DesiredSize.Height), Is.LessThanOrEqualTo(contentHeight + 0.5),
                "no block cut at the page's bottom");
    }
}
