using System.Text;
using AdocNet.Ast;
using AdocNet.Converters.DocBook;
using AdocNet.Converters.Epub;
using AdocNet.Converters.Html;
using AdocNet.Converters.Man;
using AdocNet.Converters.Pdf;
using AdocNet.Converters.Revealjs;
using AdocNet.Parser;

namespace AdocNet.Tests;

/// <summary>
/// Cross-renderer tests verifying determinism, structural correctness, and independence
/// across all four renderers (HTML, PDF, DocBook, EPUB).
/// </summary>
[TestFixture]
public class CrossRendererTests
{
    private static DocumentNode ParseDoc(string input) => BlockParser.Parse(input).Document;

    private static readonly string FullDocument = """
        = Test Document
        Author Name
        :sectnums:

        == Introduction

        This is a *bold* and _italic_ paragraph with `monospace` text.

        == Lists

        * Item one
        * Item two
        ** Nested item

        . First
        . Second

        == Code

        [source,csharp]
        ----
        Console.WriteLine("Hello");
        ----

        == Table

        |===
        | Header 1 | Header 2

        | Cell 1 | Cell 2
        | Cell 3 | Cell 4
        |===

        NOTE: This is an admonition.

        > A quote
        """;

    [Test]
    public void Titles_of_paragraphs_and_lists_reach_every_format()
    {
        var doc = ParseDoc(".One\nText.\n\n.Two\n* item\n\n.Three\nterm:: text");

        var docBook = new DocBookRenderer().RenderToString(doc);
        Assert.That(docBook, Does.Match(@"<formalpara>\s*<title>One</title>\s*<para>Text\.</para>\s*</formalpara>"));
        Assert.That(docBook, Does.Match(@"<itemizedlist>\s*<title>Two</title>").And.Match(@"<variablelist>\s*<title>Three</title>"));
        foreach (var title in new[] { "One", "Two", "Three" })
        {
            Assert.That(new RevealjsRenderer().RenderToString(doc), Does.Contain($"<div class=\"title\">{title}</div>"));
            Assert.That(new ManRenderer().RenderToString(doc), Does.Contain($"\\fB{title}\\fP"));
        }
    }

    [Test]
    public void Ids_and_roles_of_formatted_text_reach_every_format()
    {
        var doc = ParseDoc("[#i.r]*a* [.r]#b# [#j]#c# [.r]`d` #e#");

        Assert.That(new DocBookRenderer().RenderToString(doc), Does.Contain("<anchor xml:id=\"i\" /><emphasis role=\"strong\"><phrase role=\"r\">a</phrase></emphasis> "
            + "<phrase role=\"r\">b</phrase> <anchor xml:id=\"j\" />c <literal role=\"r\">d</literal> <emphasis role=\"marked\">e</emphasis>"));
        Assert.That(new RevealjsRenderer().RenderToString(doc), Does.Contain("<strong id=\"i\" class=\"r\">a</strong> <span class=\"r\">b</span> "
            + "<span id=\"j\">c</span> <code class=\"r\">d</code> <mark>e</mark>"));
    }

    [Test]
    public void Links_without_a_text_show_their_address_in_every_format()
    {
        var doc = ParseDoc(":hide-uri-scheme:\n\nlink:https://a.example[] link:https://a.example[role=r] link:https://a.example[https://a.example]");

        Assert.That(new DocBookRenderer().RenderToString(doc), Does.Contain("<link xl:href=\"https://a.example\">a.example</link> "
            + "<link xl:href=\"https://a.example\">a.example</link> <link xl:href=\"https://a.example\">"));
        Assert.That(new RevealjsRenderer().RenderToString(doc), Does.Contain("<a class=\"bare\" href=\"https://a.example\">a.example</a> "
            + "<a class=\"bare r\" href=\"https://a.example\">a.example</a> <a href=\"https://a.example\">"));
        Assert.That(new ManRenderer().RenderToString(doc), Does.Contain("\\fIhttps://a.example\\fP \\fIhttps://a.example\\fP https://a.example (\\fI"));
    }

    [Test]
    public void Callout_lists_reach_every_format()
    {
        var doc = ParseDoc("----\na <1>\nb <2>\nc <1>\n----\n<1> One\n<2> Two\n\nText.\n\n<.> Own\n+\nMore.");

        var docBook = new DocBookRenderer().RenderToString(doc);
        Assert.That(docBook, Does.Contain("<callout arearefs=\"CO1-1 CO1-3\">").And.Contain("<callout arearefs=\"CO1-2\">")
            .And.Match(@"<callout arearefs="""">\s*<para>Own</para>\s*<simpara>More\.</simpara>"));
        var slides = new RevealjsRenderer().RenderToString(doc);
        Assert.That(slides, Does.Contain("<div class=\"arabic colist\">\n<ol>\n<li>\n<p>Own</p>").And.Not.Contain("<p></p>"));
        Assert.That(new ManRenderer().RenderToString(doc), Does.Contain(".IP \"1.\" 3\nOwn"));
    }

    [Test]
    public void Paragraphs_and_widths_of_table_cells_reach_every_format()
    {
        var doc = ParseDoc("[cols=\"1m,>3,1l\",frame=ends]\n|===\n|one\n\ntwo |three\n\nfour\n|a\n  *b*\n|===");

        var docBook = new DocBookRenderer().RenderToString(doc);
        Assert.That(docBook, Does.Contain("<informaltable frame=\"topbot\" rowsep=\"1\" colsep=\"1\">").And.Contain("colname=\"col_2\" colwidth=\"60*\"")
            .And.Match(@"<simpara>\s*<literal>one</literal>\s*</simpara>\s*<simpara>\s*<literal>two</literal>\s*</simpara>")
            .And.Contain("<literallayout class=\"monospaced\">a\n  *b*</literallayout>"));

        Assert.That(new RevealjsRenderer().RenderToString(doc), Does.Contain(
            "<p class=\"tableblock\"><code>one</code></p>\n<p class=\"tableblock\"><code>two</code></p>")
            .And.Contain("<p class=\"tableblock\">three</p>\n<p class=\"tableblock\">four</p>")
            .And.Match("halign-right [^>]*><p class=\"tableblock\">three").And.Contain("<div class=\"literal\"><pre>a\n  *b*</pre></div>"));

        // Each paragraph, and each line of the literal cell, starts a line of its own.
        var drawn = string.Concat(Converters.Pdf.PdfTextExtractor.ExtractText(new PdfRenderer().RenderToBytes(doc)));
        Assert.That(drawn, Does.Not.Contain("one two").And.Not.Contain("three four").And.Not.Contain("a *b*").And.Contain("*b*"));
    }

    [Test]
    public void An_AsciiDoc_cell_without_blocks_shows_only_a_text_given_in_code()
    {
        var row = new TableRowNode();
        row.AddChild(new TableCellNode { Text = "given", ContentStyle = TableCellStyle.AsciiDoc });
        var table = new TableNode();
        table.AddChild(row);
        var given = new DocumentNode();
        given.AddChild(table);
        var parsed = ParseDoc("|===\na|// given\n|===");

        foreach (IDocumentRenderer renderer in new IDocumentRenderer[] { new HtmlRenderer(), new RevealjsRenderer(), new DocBookRenderer() })
        {
            Assert.That(renderer.RenderToString(given), Does.Contain("given"), renderer.GetType().Name);
            Assert.That(renderer.RenderToString(parsed), Does.Not.Contain("given"), renderer.GetType().Name);
        }
    }

    [Test]
    public void Links_and_roles_of_images_in_text_reach_every_format()
    {
        var doc = ParseDoc("See image:a_b.png[role=r,link=b.html].");

        Assert.That(new DocBookRenderer().RenderToString(doc), Does.Contain("<link xl:href=\"b.html\">").And.Contain("<inlinemediaobject role=\"r\">")
            .And.Contain("<phrase>a b</phrase>"));
        Assert.That(new RevealjsRenderer().RenderToString(doc), Does.Contain(
            "<span class=\"image r\"><a class=\"image\" href=\"b.html\"><img src=\"a_b.png\" alt=\"a b\"></a></span>"));
        Assert.That(new ManRenderer().RenderToString(doc), Does.Contain("[Image: a_b.png] <b.html>"));
        Assert.That(Encoding.ASCII.GetString(new PdfRenderer().RenderToBytes(doc)), Does.Contain("b.html"));
    }

    [Test]
    public void The_comment_sign_before_a_callout_is_left_out_in_DocBook_and_slides()
    {
        var doc = ParseDoc("----\na # <1>\nb ;;<2><3>\nc<1>\nd <!--2-->\n----");

        Assert.That(new DocBookRenderer().RenderToString(doc), Does.Contain("a <co xml:id=\"CO1-1\" />\nb <co xml:id=\"CO1-2\" /><co xml:id=\"CO1-3\" />\n"
            + "c<co xml:id=\"CO1-4\" />\nd <co xml:id=\"CO1-5\" />"));
        Assert.That(new RevealjsRenderer().RenderToString(doc), Does.Contain("<pre>a <b>(1)</b>\nb <b>(2)</b><b>(3)</b>\nc<b>(1)</b>\nd <b>(2)</b></pre>"));
    }

    [Test]
    public void Blank_lines_around_a_listing_are_shown_in_no_format_but_stay_in_the_document()
    {
        var doc = ParseDoc("----\n\na <1>\nb\n\n----");

        Assert.That(((DelimitedBlockNode)doc.Children[0]).Content, Is.EqualTo("\na\nb\n"));
        Assert.That(new DocBookRenderer().RenderToString(doc), Does.Contain(">a <co xml:id=\"CO1-1\" />\nb</screen>"));
        Assert.That(new RevealjsRenderer().RenderToString(doc), Does.Contain("<pre>a <b>(1)</b>\nb</pre>"));
        Assert.That(new ManRenderer().RenderToString(doc), Does.Contain(".nf\na\nb\n.fi"));
    }

    [Test]
    public void A_reference_to_an_AsciiDoc_file_goes_to_what_is_made_of_it()
    {
        var doc = ParseDoc("<<b.asciidoc#c,t>> xref:b.asciidoc[u]");

        Assert.That(new DocBookRenderer().RenderToString(doc), Does.Contain("href=\"b.xml#c\"").And.Contain("href=\"b.asciidoc\""));
        Assert.That(new RevealjsRenderer().RenderToString(doc), Does.Contain("href=\"b.html#c\"").And.Contain("href=\"b.asciidoc\""));
    }

    [Test]
    public void The_entries_of_a_bibliography_are_shown_in_every_format()
    {
        var doc = ParseDoc("[bibliography]\n== Refs\n\n.Books\n* [[[one,1]]] First\n+\nmore\n* plain");

        var docBook = new DocBookRenderer().RenderToString(doc);
        Assert.That(docBook, Does.Contain("<bibliography xml:id=\"_refs\">"));
        Assert.That(System.Text.RegularExpressions.Regex.Replace(docBook.Replace(" />", "/>"), @">\s+<", "><"), Does.Contain(
            "<bibliodiv><title>Books</title><bibliomixed><bibliomisc><anchor xml:id=\"one\" xreflabel=\"[1]\"/>[1] First</bibliomisc>"
            + "<simpara>more</simpara></bibliomixed><bibliomixed><bibliomisc>plain</bibliomisc></bibliomixed></bibliodiv>"));
        foreach (var renderer in new IDocumentRenderer[] { new HtmlRenderer(), new RevealjsRenderer(), new ManRenderer() })
            Assert.That(renderer.RenderToString(doc), Does.Contain("[1] First").And.Contain("more").And.Contain("plain"), renderer.Format);
    }

    [Test]
    public void Special_sections_are_numbered_alike_in_every_format()
    {
        var doc = ParseDoc("= T\n:doctype: book\n:sectnums:\n:toc:\n\n[preface]\n== First\n\nx\n\n== Second\n\n=== Third\n\n[appendix]\n== Fourth\n\n=== Fifth\n\n[appendix]\n== Sixth\n\n== Seventh");
        string[] titles = ["1. Second", "1.1. Third", "Appendix A: Fourth", "A.1. Fifth", "Appendix B: Sixth", "2. Seventh"];

        var html = new HtmlRenderer().RenderToString(doc);
        var slides = new RevealjsRenderer().RenderToString(doc);
        var drawn = string.Concat(Converters.Pdf.PdfTextExtractor.ExtractText(new PdfRenderer().RenderToBytes(doc)));
        var epub = EpubText(new EpubRenderer().RenderToBytes(doc));
        Assert.Multiple(() =>
        {
            foreach (var title in titles)
            {
                Assert.That(html.Split([">" + title + "<"], StringSplitOptions.None), Has.Length.EqualTo(3), "html, in the contents and above the text: " + title);
                Assert.That(slides, Does.Contain(">" + title + "<"), "revealjs");
                Assert.That(drawn.Split([title], StringSplitOptions.None), Has.Length.EqualTo(3), "pdf: " + title);
                Assert.That(epub, Does.Contain(">" + title + "<"), "epub");
            }
            foreach (var text in new[] { html, slides, epub })
                Assert.That(text, Does.Contain(">First<"));
        });
    }

    private static string EpubText(byte[] epub)
    {
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(epub));
        return string.Concat(zip.Entries.Where(entry => entry.FullName.EndsWith(".xhtml", StringComparison.Ordinal)).Select(entry =>
        {
            using var reader = new StreamReader(entry.Open());
            return reader.ReadToEnd();
        }));
    }

    // ── Determinism ─────────────────────────────────────────────────────

    [Test]
    public void Html_rendering_is_deterministic()
    {
        var doc = ParseDoc(FullDocument);
        var renderer = new HtmlRenderer();
        var result1 = renderer.RenderToString(doc);
        var result2 = renderer.RenderToString(doc);
        Assert.That(result1, Is.EqualTo(result2));
    }

    [Test]
    public void Pdf_rendering_is_deterministic()
    {
        var doc = ParseDoc(FullDocument);
        var renderer = new PdfRenderer();
        var result1 = renderer.RenderToBytes(doc);
        var result2 = renderer.RenderToBytes(doc);
        Assert.That(result1, Is.EqualTo(result2));
    }

    [Test]
    public void DocBook_rendering_is_deterministic()
    {
        var doc = ParseDoc(FullDocument);
        var renderer = new DocBookRenderer();
        var result1 = renderer.RenderToString(doc);
        var result2 = renderer.RenderToString(doc);
        Assert.That(result1, Is.EqualTo(result2));
    }

    [Test]
    public void Epub_rendering_is_deterministic()
    {
        var doc = ParseDoc(FullDocument);
        var renderer = new EpubRenderer();
        var result1 = renderer.RenderToBytes(doc);
        var result2 = renderer.RenderToBytes(doc);
        Assert.That(result1, Is.EqualTo(result2));
    }

    // ── Structural correctness ──────────────────────────────────────────

    [Test]
    public void Html_contains_expected_structural_elements()
    {
        var doc = ParseDoc(FullDocument);
        var html = new HtmlRenderer().RenderToString(doc);

        Assert.Multiple(() =>
        {
            // Title suppressed in embedded mode — assert <h2> for first section instead.
            Assert.That(html, Does.Contain("<h2"), "Section headings");
            Assert.That(html, Does.Contain("<strong>"), "Bold text");
            Assert.That(html, Does.Contain("<em>"), "Italic text");
            Assert.That(html, Does.Contain("<code>"), "Monospace text");
            Assert.That(html, Does.Contain("<ul>"), "Unordered list");
            Assert.That(html, Does.Contain("<ol class=\"arabic\">"), "Ordered list");
            Assert.That(html, Does.Contain("<table"), "Table");
            Assert.That(html, Does.Contain("admonitionblock"), "Admonition");
            Assert.That(html, Does.Contain("<pre class=\"highlight\">"), "Code block");
        });
    }

    [Test]
    public void Pdf_starts_with_pdf_header()
    {
        var doc = ParseDoc(FullDocument);
        var bytes = new PdfRenderer().RenderToBytes(doc);
        Assert.That(Encoding.ASCII.GetString(bytes[..5]), Is.EqualTo("%PDF-"));
    }

    [Test]
    public void DocBook_produces_valid_xml_structure()
    {
        var doc = ParseDoc(FullDocument);
        var xml = new DocBookRenderer().RenderToString(doc);

        Assert.Multiple(() =>
        {
            Assert.That(xml, Does.Contain("<?xml version="));
            Assert.That(xml, Does.Contain("<article"));
            Assert.That(xml, Does.Contain("xmlns=\"http://docbook.org/ns/docbook\""));
            Assert.That(xml, Does.Contain("<section"));
            // Asciidoctor parity: inline-only paragraphs use <simpara>; <para>
            // is reserved for paragraphs containing nested block content.
            Assert.That(xml, Does.Contain("<simpara>").Or.Contains("<para>"));
            Assert.That(xml, Does.Contain("<emphasis"));
            Assert.That(xml, Does.Contain("<programlisting"));
            Assert.That(xml, Does.Contain("table"));
            Assert.That(xml, Does.Contain("</article>"));
        });
    }

    [Test]
    public void Epub_produces_valid_zip_with_expected_entries()
    {
        var doc = ParseDoc(FullDocument);
        var bytes = new EpubRenderer().RenderToBytes(doc);

        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
        var entryNames = zip.Entries.Select(e => e.FullName).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(entryNames, Does.Contain("mimetype"));
            Assert.That(entryNames, Does.Contain("META-INF/container.xml"));
            Assert.That(entryNames, Does.Contain("EPUB/package.opf"));
            Assert.That(entryNames, Does.Contain("EPUB/nav.xhtml"));
            // Chapter file is named after the document title slug
            Assert.That(entryNames, Does.Contain("EPUB/_test_document.xhtml"));
            Assert.That(entryNames, Does.Contain("EPUB/styles/epub3.css"));
        });
    }

    // ── Independence: renderers don't share state ───────────────────────

    [Test]
    public void Renderers_produce_independent_output_from_same_document()
    {
        var doc = ParseDoc("= Title\n\nHello *world*.");

        var html = new HtmlRenderer().RenderToString(doc);
        var pdf = new PdfRenderer().RenderToBytes(doc);
        var docbook = new DocBookRenderer().RenderToString(doc);
        var epub = new EpubRenderer().RenderToBytes(doc);

        // Each produces non-empty output
        Assert.Multiple(() =>
        {
            Assert.That(html, Is.Not.Empty);
            Assert.That(pdf, Is.Not.Empty);
            Assert.That(docbook, Is.Not.Empty);
            Assert.That(epub, Is.Not.Empty);
        });

        // HTML and DocBook are distinct text formats
        Assert.That(html, Is.Not.EqualTo(docbook));
    }

    [Test]
    public void Sequential_rendering_with_different_renderers_is_stable()
    {
        var doc = ParseDoc(FullDocument);

        // Render with each renderer, then render again — second pass should match first
        var html1 = new HtmlRenderer().RenderToString(doc);
        var pdf1 = new PdfRenderer().RenderToBytes(doc);
        var docbook1 = new DocBookRenderer().RenderToString(doc);
        var epub1 = new EpubRenderer().RenderToBytes(doc);

        var html2 = new HtmlRenderer().RenderToString(doc);
        var pdf2 = new PdfRenderer().RenderToBytes(doc);
        var docbook2 = new DocBookRenderer().RenderToString(doc);
        var epub2 = new EpubRenderer().RenderToBytes(doc);

        Assert.Multiple(() =>
        {
            Assert.That(html2, Is.EqualTo(html1), "HTML stable across renders");
            Assert.That(pdf2, Is.EqualTo(pdf1), "PDF stable across renders");
            Assert.That(docbook2, Is.EqualTo(docbook1), "DocBook stable across renders");
            Assert.That(epub2, Is.EqualTo(epub1), "EPUB stable across renders");
        });
    }

    // ── Concurrent rendering across renderers ───────────────────────────

    [Test]
    public void Concurrent_rendering_across_all_renderers()
    {
        var doc = ParseDoc(FullDocument);
        var htmlRenderer = new HtmlRenderer();
        var pdfRenderer = new PdfRenderer();
        var docbookRenderer = new DocBookRenderer();
        var epubRenderer = new EpubRenderer();

        // Capture reference output
        var refHtml = htmlRenderer.RenderToString(doc);
        var refPdf = pdfRenderer.RenderToBytes(doc);
        var refDocBook = docbookRenderer.RenderToString(doc);
        var refEpub = epubRenderer.RenderToBytes(doc);

        // Run all four concurrently 5 times each
        var tasks = new List<Task>();
        var htmlResults = new string[5];
        var pdfResults = new byte[5][];
        var docbookResults = new string[5];
        var epubResults = new byte[5][];

        for (int i = 0; i < 5; i++)
        {
            int idx = i;
            tasks.Add(Task.Run(() => htmlResults[idx] = htmlRenderer.RenderToString(doc)));
            tasks.Add(Task.Run(() => pdfResults[idx] = pdfRenderer.RenderToBytes(doc)));
            tasks.Add(Task.Run(() => docbookResults[idx] = docbookRenderer.RenderToString(doc)));
            tasks.Add(Task.Run(() => epubResults[idx] = epubRenderer.RenderToBytes(doc)));
        }

        Task.WaitAll(tasks.ToArray());

        Assert.Multiple(() =>
        {
            for (int i = 0; i < 5; i++)
            {
                Assert.That(htmlResults[i], Is.EqualTo(refHtml), $"HTML concurrent run {i}");
                Assert.That(pdfResults[i], Is.EqualTo(refPdf), $"PDF concurrent run {i}");
                Assert.That(docbookResults[i], Is.EqualTo(refDocBook), $"DocBook concurrent run {i}");
                Assert.That(epubResults[i], Is.EqualTo(refEpub), $"EPUB concurrent run {i}");
            }
        });
    }

    // ── Format property correctness ─────────────────────────────────────

    [TestCase(typeof(HtmlRenderer), "html")]
    [TestCase(typeof(PdfRenderer), "pdf")]
    [TestCase(typeof(DocBookRenderer), "docbook")]
    [TestCase(typeof(EpubRenderer), "epub")]
    public void Renderer_format_property_is_correct(Type rendererType, string expectedFormat)
    {
        var renderer = (IDocumentRenderer)Activator.CreateInstance(rendererType)!;
        Assert.That(renderer.Format, Is.EqualTo(expectedFormat));
    }

    // ── Empty document handling ─────────────────────────────────────────

    [Test]
    public void All_renderers_handle_empty_document()
    {
        var doc = ParseDoc("");

        Assert.Multiple(() =>
        {
            Assert.DoesNotThrow(() => new HtmlRenderer().RenderToString(doc), "HTML");
            Assert.DoesNotThrow(() => new PdfRenderer().RenderToBytes(doc), "PDF");
            Assert.DoesNotThrow(() => new DocBookRenderer().RenderToString(doc), "DocBook");
            Assert.DoesNotThrow(() => new EpubRenderer().RenderToBytes(doc), "EPUB");
        });
    }

    // ── LF-only output (HTML, DocBook) ──────────────────────────────────

    [Test]
    public void Html_output_uses_lf_only()
    {
        var doc = ParseDoc("= Title\r\n\r\nParagraph\r\n");
        var html = new HtmlRenderer().RenderToString(doc);
        Assert.That(html, Does.Not.Contain("\r"), "HTML output should use LF-only line endings");
    }

    [Test]
    public void DocBook_output_uses_lf_only()
    {
        var doc = ParseDoc("= Title\r\n\r\nParagraph\r\n");
        var xml = new DocBookRenderer().RenderToString(doc);
        Assert.That(xml, Does.Not.Contain("\r"), "DocBook output should use LF-only line endings");
    }

    // ── HTML themed vs fragment ─────────────────────────────────────────

    [Test]
    public void Html_themed_output_contains_fragment_content()
    {
        var doc = ParseDoc("= Title\n\nHello *world*.");
        var fragment = new HtmlRenderer().RenderToString(doc);
        var themed = new HtmlRenderer().RenderToString(doc, HtmlRenderOptions.Styled);

        // The themed output should contain the same content as the fragment
        Assert.That(themed, Does.Contain("<h1>Title</h1>"));
        Assert.That(themed, Does.Contain("<strong>world</strong>"));
        // Plus document wrapper
        Assert.That(themed, Does.Contain("<!DOCTYPE html>"));
        Assert.That(themed, Does.Contain("<style>"));
    }
}
