using NUnit.Framework;
using AdocNet.Layout;
using AdocNet.Layout.Builders;
using AdocNet.Parser;

namespace AdocNet.Layout.Tests;

[TestFixture]
public class LayoutBuilderTests
{
    private readonly LayoutBuilder _builder = new();

    private DocumentLayout Build(string asciidoc)
    {
        var result = AdocParser.Parse(asciidoc);
        return _builder.Build(result.Document);
    }

    // ── Empty document ──────────────────────────────────────────────

    [Test]
    public void Empty_document_produces_empty_layout()
    {
        var layout = Build("");
        Assert.That(layout.Children, Is.Empty);
    }

    // ── Paragraphs ──────────────────────────────────────────────────

    [Test]
    public void Single_paragraph_produces_ParagraphLayout()
    {
        var layout = Build("Hello world.");
        Assert.That(layout.Children, Has.Count.EqualTo(1));
        Assert.That(layout.Children[0], Is.InstanceOf<ParagraphLayout>());

        var para = (ParagraphLayout)layout.Children[0];
        Assert.That(para.Inlines, Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(para.Inlines[0], Is.InstanceOf<TextRun>());
        Assert.That(((TextRun)para.Inlines[0]).Text, Does.Contain("Hello world"));
    }

    [Test]
    public void Paragraph_with_bold_contains_BoldRun()
    {
        var layout = Build("Hello *bold* world.");
        var para = (ParagraphLayout)layout.Children[0];

        Assert.That(para.Inlines.Any(i => i is BoldRun), Is.True);
        var bold = (BoldRun)para.Inlines.First(i => i is BoldRun);
        Assert.That(bold.Children, Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(bold.Children[0], Is.InstanceOf<TextRun>());
        Assert.That(((TextRun)bold.Children[0]).Text, Does.Contain("bold"));
    }

    [Test]
    public void Paragraph_with_italic_contains_ItalicRun()
    {
        var layout = Build("Hello _italic_ world.");
        var para = (ParagraphLayout)layout.Children[0];

        Assert.That(para.Inlines.Any(i => i is ItalicRun), Is.True);
        var italic = (ItalicRun)para.Inlines.First(i => i is ItalicRun);
        Assert.That(italic.Children, Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(((TextRun)italic.Children[0]).Text, Does.Contain("italic"));
    }

    [Test]
    public void Paragraph_with_monospace_contains_MonoRun()
    {
        var layout = Build("Hello `mono` world.");
        var para = (ParagraphLayout)layout.Children[0];

        Assert.That(para.Inlines.Any(i => i is MonoRun), Is.True);
        var mono = (MonoRun)para.Inlines.First(i => i is MonoRun);
        Assert.That(mono.Children, Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(((TextRun)mono.Children[0]).Text, Does.Contain("mono"));
    }

    [Test]
    public void Paragraph_with_link_contains_LinkRun()
    {
        var layout = Build("Visit https://example.com today.");
        var para = (ParagraphLayout)layout.Children[0];

        Assert.That(para.Inlines.Any(i => i is LinkRun), Is.True);
        var link = (LinkRun)para.Inlines.First(i => i is LinkRun);
        Assert.That(link.Href, Does.Contain("example.com"));
    }

    // ── Headings ────────────────────────────────────────────────────

    [Test]
    public void Heading_produces_HeadingLayout_with_correct_level()
    {
        var layout = Build("== My Heading");
        Assert.That(layout.Children, Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(layout.Children[0], Is.InstanceOf<HeadingLayout>());

        var heading = (HeadingLayout)layout.Children[0];
        Assert.That(heading.Level, Is.EqualTo(1));
        Assert.That(heading.Inlines, Has.Count.GreaterThanOrEqualTo(1));
    }

    // ── Lists ───────────────────────────────────────────────────────

    [Test]
    public void Unordered_list_produces_ListLayout_ordered_false()
    {
        var layout = Build("* Item one\n* Item two\n* Item three");

        Assert.That(layout.Children.Any(c => c is ListLayout), Is.True);
        var list = (ListLayout)layout.Children.First(c => c is ListLayout);
        Assert.That(list.Ordered, Is.False);
        Assert.That(list.Items, Has.Count.EqualTo(3));

        var firstItem = list.Items[0];
        Assert.That(firstItem.Inlines, Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(((TextRun)firstItem.Inlines[0]).Text, Does.Contain("Item one"));
    }

    [Test]
    public void Ordered_list_produces_ListLayout_ordered_true()
    {
        var layout = Build(". First\n. Second");

        Assert.That(layout.Children.Any(c => c is ListLayout), Is.True);
        var list = (ListLayout)layout.Children.First(c => c is ListLayout);
        Assert.That(list.Ordered, Is.True);
        Assert.That(list.Items, Has.Count.EqualTo(2));
    }

    // ── Code blocks ─────────────────────────────────────────────────

    [Test]
    public void Source_block_produces_CodeBlockLayout()
    {
        var layout = Build("[source,csharp]\n----\nint x = 42;\n----");

        Assert.That(layout.Children.Any(c => c is CodeBlockLayout), Is.True);
        var code = (CodeBlockLayout)layout.Children.First(c => c is CodeBlockLayout);
        Assert.That(code.Text, Does.Contain("int x = 42"));
        Assert.That(code.Language, Is.EqualTo("csharp"));
    }

    [Test]
    public void Listing_block_without_language_has_null_language()
    {
        var layout = Build("----\nsome code\n----");

        Assert.That(layout.Children.Any(c => c is CodeBlockLayout), Is.True);
        var code = (CodeBlockLayout)layout.Children.First(c => c is CodeBlockLayout);
        Assert.That(code.Text, Does.Contain("some code"));
        Assert.That(code.Language, Is.Null);
    }

    [Test]
    public void Listing_without_language_takes_the_documents()
    {
        var blocks = Build(":source-language: java\n\n[source]\n----\na\n----\n\n----\nb\n----").Children.OfType<CodeBlockLayout>();
        Assert.That(blocks.Select(b => b.Language), Is.EqualTo(new[] { "java", "java" }));
    }

    [Test]
    public void Description_items_keep_their_terms_and_blocks()
    {
        var items = Build("a::\nb:: Text.\n* one\n* two\n\nc::\n+\n----\ncode\n----").Children.OfType<DescriptionListLayout>().Single().Items;
        Assert.That(items.Select(i => PlainText(i.Term)), Is.EqualTo(new[] { "ab", "c" }));
        Assert.That(items[0].Term[1], Is.TypeOf<LineBreakRun>());
        Assert.That(PlainText(items[0].Description), Is.EqualTo("Text."));
        Assert.That(((ListLayout)items[0].Blocks.Single()).Items.Select(i => PlainText(i.Inlines)), Is.EqualTo(new[] { "one", "two" }));
        Assert.That(((CodeBlockLayout)items[1].Blocks.Single()).Text, Is.EqualTo("code"));
    }

    [TestCase("example")]
    [TestCase("sidebar")]
    [TestCase("quote")]
    [TestCase("open")]
    public void A_paragraph_styled_as_a_block_keeps_its_text(string style)
    {
        var block = Build($"Above.\n\n[{style}]\nSome *text*.").Children[1];
        var paragraph = (ParagraphLayout)(block switch
        {
            ExampleLayout x => x.Blocks.Single(), SidebarLayout x => x.Blocks.Single(), QuoteLayout x => x.Blocks.Single(), _ => block,
        });
        Assert.That(PlainText(paragraph), Is.EqualTo("Some text."));
        Assert.That(paragraph.Inlines[1].Source.Start, Is.EqualTo(new SourcePosition(4, 6)));
    }

    [Test]
    public void Title_of_a_paragraph_or_list_belongs_to_it()
    {
        var blocks = Build(".One\nText.\n\n.Two\n* item\n\n.Three\nterm:: text\n\nPlain.").Children;
        Assert.That(blocks.Select(b => b switch { ParagraphLayout p => p.Title, ListLayout l => l.Title, DescriptionListLayout d => d.Title, _ => "?" }),
            Is.EqualTo(new[] { "One", "Two", "Three", null }));
        Assert.That(blocks.Select(b => b.Source.Start.Line), Is.EqualTo(new[] { 2, 5, 8, 10 }));
    }

    // ── Admonitions ─────────────────────────────────────────────────

    [Test]
    public void Inline_admonition_produces_AdmonitionLayout()
    {
        var layout = Build("NOTE: Remember this.");

        Assert.That(layout.Children.Any(c => c is AdmonitionLayout), Is.True);
        var admonition = (AdmonitionLayout)layout.Children.First(c => c is AdmonitionLayout);
        Assert.That(admonition.Kind, Is.EqualTo(AdmonitionKind.Note));
        Assert.That(admonition.Blocks, Has.Count.EqualTo(1));
        Assert.That(admonition.Blocks[0], Is.InstanceOf<ParagraphLayout>());
    }

    [Test]
    public void Block_admonition_produces_AdmonitionLayout()
    {
        var layout = Build("[WARNING]\n====\nBe careful.\n====");

        Assert.That(layout.Children.Any(c => c is AdmonitionLayout), Is.True);
        var admonition = (AdmonitionLayout)layout.Children.First(c => c is AdmonitionLayout);
        Assert.That(admonition.Kind, Is.EqualTo(AdmonitionKind.Warning));
        Assert.That(admonition.Blocks, Has.Count.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void Admonition_caption_comes_from_the_document_attribute_else_the_type()
    {
        var layout = Build(":note-caption: Hinweis\n:caution-caption: Vorsicht\n\nNOTE: a\n\nCAUTION: b\n\nTIP: c\n\n[WARNING]\n====\nd\n====\n");

        var captions = layout.Children.OfType<AdmonitionLayout>().Select(a => a.Caption);
        Assert.That(captions, Is.EqualTo(new[] { "Hinweis", "Vorsicht", "Tip", "Warning" }));
    }

    // ── Mixed content ───────────────────────────────────────────────

    [Test]
    public void Mixed_content_produces_correct_sequence()
    {
        var layout = Build("== Introduction\n\nSome text.\n\n* Item A\n* Item B");

        Assert.That(layout.Children, Has.Count.GreaterThanOrEqualTo(3));
        Assert.That(layout.Children[0], Is.InstanceOf<HeadingLayout>());
        Assert.That(layout.Children[1], Is.InstanceOf<ParagraphLayout>());
        Assert.That(layout.Children[2], Is.InstanceOf<ListLayout>());
    }

    // ── Document title ──────────────────────────────────────────────

    [Test]
    public void Document_with_title_preserves_title()
    {
        var layout = Build("= My Document\n\nContent here.");
        Assert.That(layout.Title, Is.EqualTo("My Document"));
    }

    // ── Tables ──────────────────────────────────────────────────────

    [Test]
    public void Table_produces_TableLayout()
    {
        var layout = Build("|===\n| A | B\n| C | D\n|===");

        Assert.That(layout.Children.Any(c => c is TableLayout), Is.True);
        var table = (TableLayout)layout.Children.First(c => c is TableLayout);
        Assert.That(table.Rows, Has.Count.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void Table_with_header_marks_first_row()
    {
        var layout = Build("[options=\"header\"]\n|===\n| H1 | H2\n| A | B\n|===");

        var table = (TableLayout)layout.Children.First(c => c is TableLayout);
        Assert.That(table.HasHeader, Is.True);
        Assert.That(table.Rows[0].Cells[0].IsHeader, Is.True);
    }

    // ── Description lists ───────────────────────────────────────────

    [Test]
    public void Description_list_produces_DescriptionListLayout()
    {
        var layout = Build("Term A:: Description A\nTerm B:: Description B");

        Assert.That(layout.Children.Any(c => c is DescriptionListLayout), Is.True);
        var descList = (DescriptionListLayout)layout.Children.First(c => c is DescriptionListLayout);
        Assert.That(descList.Items, Has.Count.EqualTo(2));
    }

    [Test]
    public void Description_item_has_term_and_description()
    {
        var layout = Build("Foo:: Bar baz");

        var descList = (DescriptionListLayout)layout.Children.First(c => c is DescriptionListLayout);
        var item = descList.Items[0];
        Assert.That(item.Term, Has.Count.GreaterThanOrEqualTo(1));
        Assert.That(item.Description, Has.Count.GreaterThanOrEqualTo(1));
    }

    // ── Cross-references ────────────────────────────────────────────

    private const string XrefTargets =
        "= Doc\n\n[[install]]\n== Installing It\n\n[[setup,Set-up]]\n== Setting Things Up\n\nA [[spot,The Spot]]marked place.\n\n";

    private static LinkRun OnlyLink(DocumentLayout layout) =>
        ((ParagraphLayout)layout.Children.Last(c => c is ParagraphLayout)).Inlines.OfType<LinkRun>().Single();

    [TestCase("See <<install,My Label>>.")]
    [TestCase("See <<install, My Label>>.")]
    [TestCase("See xref:install[My Label].")]
    [TestCase("See xref:#install[My Label].")]
    public void Cross_reference_is_a_link_to_its_target(string paragraph)
    {
        var link = OnlyLink(Build(XrefTargets + paragraph));

        Assert.That(link.Href, Is.EqualTo("#install"));
        Assert.That(PlainText(link.Children), Is.EqualTo("My Label"));
    }

    [TestCase("<<install>>", "#install", "Installing It", TestName = "Bare xref shows the section title")]
    [TestCase("xref:install[]", "#install", "Installing It", TestName = "Empty xref macro shows the section title")]
    [TestCase("<<setup>>", "#setup", "Set-up", TestName = "Bare xref shows the section reftext")]
    [TestCase("<<spot>>", "#spot", "The Spot", TestName = "Bare xref shows an inline anchor's reftext")]
    [TestCase("<<Installing It>>", "#install", "Installing It", TestName = "Xref naming a title links to its id")]
    [TestCase("<<nowhere>>", "#nowhere", "[nowhere]", TestName = "Unresolved bare xref shows its target in brackets")]
    public void Bare_cross_reference_shows_the_targets_reftext_or_title(string xref, string href, string text)
    {
        var link = OnlyLink(Build(XrefTargets + "See " + xref + "."));

        Assert.That(link.Href, Is.EqualTo(href));
        Assert.That(PlainText(link.Children), Is.EqualTo(text));
    }

    [TestCase("See xref:other.adoc#install[Other].")]
    [TestCase("See <<other.adoc#install,Other>>.")]
    [TestCase("See xref:guide.pdf[Other].")]
    public void Cross_reference_to_another_document_stays_text(string paragraph)
    {
        var para = (ParagraphLayout)Build(XrefTargets + paragraph).Children.Last(c => c is ParagraphLayout);

        Assert.That(para.Inlines.OfType<LinkRun>(), Is.Empty);
        Assert.That(PlainText(para), Is.EqualTo("See Other."));
    }

    [Test]
    public void Cross_reference_texts_do_not_leak_into_the_next_build()
    {
        Build(XrefTargets + "See <<install>>.");

        Assert.That(PlainText(OnlyLink(Build("See <<install>>.")).Children), Is.EqualTo("[install]"));
    }

    // ── Table of contents ───────────────────────────────────────────

    [Test]
    public void Toc_entries_link_to_their_sections_at_every_level()
    {
        var layout = Build("= Doc\n:toc: macro\n\ntoc::[]\n\n== Alpha\n\n=== Beta\n\nText.\n\n== Gamma\n\nMore.\n");

        var entries = TocEntries(layout.Children.OfType<ListLayout>().First()).ToList();

        Assert.That(entries.Select(e => e.Href), Is.EqualTo(new[] { "#_alpha", "#_beta", "#_gamma" }));
        Assert.That(entries.Select(e => PlainText(e.Children)), Is.EqualTo(new[] { "Alpha", "Beta", "Gamma" }));
    }

    [Test]
    public void Sectnums_number_the_headings_and_toc_entries_as_the_pdf_does()
    {
        var document = AdocParser.Parse("= Doc\n:sectnums:\n:sectnumlevels: 2\n:toc: macro\n\ntoc::[]\n\n"
            + "== Alpha\n\n=== Beta\n\n==== Deep\n\n[discrete]\n=== Aside\n\n== Gamma\n").Document;

        var layout = _builder.Build(document);

        Assert.That(layout.Children.OfType<HeadingLayout>().Skip(1).Select(h => PlainText(h.Inlines)),
            Is.EqualTo(new[] { "1. Alpha", "1.1. Beta", "Deep", "Aside", "2. Gamma" }));
        Assert.That(TocEntries(layout.Children.OfType<ListLayout>().First()).Select(e => PlainText(e.Children)),
            Is.EqualTo(new[] { "1. Alpha", "1.1. Beta", "2. Gamma" }));
        // Laid out alone, as an incremental preview lays out each child, a section keeps its number in the document.
        var gamma = document.Children.OfType<AdocNet.Ast.SectionNode>().Last();
        Assert.That(PlainText(_builder.Build(document, new[] { gamma }).Children.OfType<HeadingLayout>().Single().Inlines),
            Is.EqualTo("2. Gamma"));
    }

    [Test]
    public void Special_sections_and_appendixes_are_numbered_as_Asciidoctor_does()
    {
        var layout = Build("= Doc\n:sectnums:\n:toc: macro\n\ntoc::[]\n\n== One\n\n[glossary]\n== Two\n\n[appendix]\n== Three\n\n=== Four\n");
        var titles = new[] { "1. One", "Two", "Appendix A: Three", "A.1. Four" };

        Assert.That(layout.Children.OfType<HeadingLayout>().Skip(1).Select(h => PlainText(h.Inlines)), Is.EqualTo(titles));
        Assert.That(TocEntries(layout.Children.OfType<ListLayout>().First()).Select(e => PlainText(e.Children)), Is.EqualTo(titles));
    }

    [Test]
    public void Headings_have_no_numbers_without_sectnums()
    {
        var layout = Build("= Doc\n:toc: macro\n\ntoc::[]\n\n== Alpha\n");

        Assert.That(PlainText(layout.Children.OfType<HeadingLayout>().Last().Inlines), Is.EqualTo("Alpha"));
        Assert.That(PlainText(TocEntries(layout.Children.OfType<ListLayout>().First()).Single().Children), Is.EqualTo("Alpha"));
    }

    /// <summary>The links of a table of contents' entries, nested ones after their parent.</summary>
    private static IEnumerable<LinkRun> TocEntries(ListLayout list) => list.Items.SelectMany(item =>
        item.Blocks.OfType<ListLayout>().SelectMany(TocEntries).Prepend((LinkRun)item.Inlines.Single()));

    // ── Footnotes (issue #63) ───────────────────────────────────────

    /// <summary>Flattens an inline tree to plain text, recursing through wrapper runs.</summary>
    private static string PlainText(IReadOnlyList<InlineLayout> inlines)
    {
        var sb = new System.Text.StringBuilder();
        void Walk(IReadOnlyList<InlineLayout> items)
        {
            foreach (var i in items)
            {
                switch (i)
                {
                    case TextRun t: sb.Append(t.Text); break;
                    case BoldRun b: Walk(b.Children); break;
                    case ItalicRun it: Walk(it.Children); break;
                    case MonoRun m: Walk(m.Children); break;
                    case SuperscriptRun s: Walk(s.Children); break;
                    case SubscriptRun sub: Walk(sub.Children); break;
                    case LinkRun l: Walk(l.Children); break;
                }
            }
        }
        Walk(inlines);
        return sb.ToString();
    }

    private static string PlainText(ParagraphLayout para) => PlainText(para.Inlines);

    /// <summary>The blocks, with the content of example and sidebar blocks in place of those blocks.</summary>
    private static IEnumerable<BlockLayout> Flat(IEnumerable<BlockLayout> blocks) => blocks.SelectMany(block => block switch
    {
        ExampleLayout example => Flat(example.Blocks),
        SidebarLayout sidebar => Flat(sidebar.Blocks),
        _ => new[] { block },
    });

    [Test]
    public void Footnote_reference_renders_as_numbered_marker_not_body()
    {
        var layout = Build("Some text.footnote:[This is a footnote.]");

        var para = (ParagraphLayout)layout.Children.First(c => c is ParagraphLayout);
        // The reference is a [1] marker; the body must NOT be inlined at the reference.
        Assert.That(PlainText(para), Does.Contain("[1]"));
        Assert.That(PlainText(para), Does.Not.Contain("This is a footnote"));
    }

    [Test]
    public void Page_break_produces_PageBreakLayout_between_blocks()
    {
        var layout = Build("Before.\n\n<<<\n\nAfter.");

        Assert.That(layout.Children, Has.Count.EqualTo(3));
        Assert.That(layout.Children[0], Is.InstanceOf<ParagraphLayout>());
        Assert.That(layout.Children[1], Is.InstanceOf<PageBreakLayout>());
        Assert.That(layout.Children[2], Is.InstanceOf<ParagraphLayout>());
    }

    [Test]
    public void Page_break_carries_its_source_range()
    {
        var layout = Build("Before.\n\n<<<\n\nAfter.");

        var pageBreak = layout.Children.OfType<PageBreakLayout>().Single();
        Assert.That(pageBreak.Source.IsNone, Is.False);
    }

    [Test]
    public void Footnote_body_is_collected_into_trailing_footnotes_area()
    {
        var layout = Build("Some text.footnote:[This is a footnote.]");

        // A thematic break separates the body from the footnotes area, whose
        // entry carries the body text prefixed with its number.
        Assert.That(layout.Children.Any(c => c is ThematicBreakLayout), Is.True);
        var entry = layout.Children.OfType<ParagraphLayout>().Last();
        Assert.That(PlainText(entry), Does.Contain("[1]"));
        Assert.That(PlainText(entry), Does.Contain("This is a footnote."));
    }

    [Test]
    public void Footnotes_number_sequentially()
    {
        var layout = Build("First footnote:[one] and second footnote:[two].");

        var para = (ParagraphLayout)layout.Children.First(c => c is ParagraphLayout);
        Assert.That(PlainText(para), Does.Contain("[1]"));
        Assert.That(PlainText(para), Does.Contain("[2]"));

        // Two footnote-area entries, in document order.
        var entries = layout.Children.OfType<ParagraphLayout>().Skip(1).ToList();
        Assert.That(entries, Has.Count.EqualTo(2));
        Assert.That(PlainText(entries[0]), Does.Contain("one"));
        Assert.That(PlainText(entries[1]), Does.Contain("two"));
    }

    [Test]
    public void Named_footnote_and_back_reference_share_one_number_and_one_entry()
    {
        var layout = Build("See footnote:fn[the body] then again footnote:fn[].");

        var para = (ParagraphLayout)layout.Children.First(c => c is ParagraphLayout);
        // Both the definition and the back-reference render the same [1] marker.
        Assert.That(
            System.Text.RegularExpressions.Regex.Matches(PlainText(para), @"\[1\]"),
            Has.Count.EqualTo(2));

        // The back-reference does not add a second body entry.
        var entries = layout.Children.OfType<ParagraphLayout>().Skip(1).ToList();
        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.That(PlainText(entries[0]), Does.Contain("the body"));
    }

    [Test]
    public void Footnote_in_table_cell_renders_marker_not_inlined_body()
    {
        // The originally-observed case: a footnote inside a table cell.
        var layout = Build("|===\n| Header footnote:[cell note] | B\n| x | y\n|===");

        var table = (TableLayout)layout.Children.First(c => c is TableLayout);
        var cellText = PlainText(table.Rows[0].Cells[0].Inlines);
        Assert.That(cellText, Does.Contain("[1]"));
        Assert.That(cellText, Does.Not.Contain("cell note"));

        // The body surfaces in the trailing footnotes area instead.
        var entry = layout.Children.OfType<ParagraphLayout>().Last();
        Assert.That(PlainText(entry), Does.Contain("cell note"));
    }

    [Test]
    public void Footnote_marker_is_a_superscript_link_to_its_definition()
    {
        var layout = Build("x footnote:[note body].");

        var para = (ParagraphLayout)layout.Children.First(c => c is ParagraphLayout);
        var sup = para.Inlines.OfType<SuperscriptRun>().FirstOrDefault();
        Assert.That(sup, Is.Not.Null, "the footnote marker should be a superscript run");

        var link = sup!.Children.OfType<LinkRun>().FirstOrDefault();
        Assert.That(link, Is.Not.Null, "the superscript marker should wrap a link to the definition");
        Assert.That(link!.Href, Does.StartWith("#_footnotedef_"));
        Assert.That(PlainText(link.Children), Is.EqualTo("[1]"));
    }

    // ── Superscript / subscript (issue #71) ─────────────────────────

    [Test]
    public void Superscript_produces_a_SuperscriptRun()
    {
        var layout = Build("E=mc^2^ is famous.");

        var para = (ParagraphLayout)layout.Children.First(c => c is ParagraphLayout);
        var sup = para.Inlines.OfType<SuperscriptRun>().FirstOrDefault();
        Assert.That(sup, Is.Not.Null, "^2^ should map to a SuperscriptRun, not a plain TextRun");
        Assert.That(PlainText(sup!.Children), Is.EqualTo("2"));
    }

    [Test]
    public void Subscript_produces_a_SubscriptRun()
    {
        var layout = Build("H~2~O is water.");

        var para = (ParagraphLayout)layout.Children.First(c => c is ParagraphLayout);
        var sub = para.Inlines.OfType<SubscriptRun>().FirstOrDefault();
        Assert.That(sub, Is.Not.Null, "~2~ should map to a SubscriptRun, not a plain TextRun");
        Assert.That(PlainText(sub!.Children), Is.EqualTo("2"));
    }

    // ── Passthrough ─────────────────────────────────────────────────

    [Test]
    public void Passthrough_renders_content_as_text()
    {
        var layout = Build("Hello pass:[<b>world</b>] end.");

        var para = (ParagraphLayout)layout.Children.First(c => c is ParagraphLayout);
        Assert.That(para.Inlines.Any(i => i is TextRun t && t.Text.Contains("<b>world</b>")), Is.True);
    }

    // ── Source positions (issue #19) ────────────────────────────────

    [Test]
    public void Block_layouts_carry_source_lines_from_originating_ast_nodes()
    {
        // The source has well-known line numbers for each block; check that
        // the matching layout block exposes a non-empty source range that
        // starts on the expected line.
        var source = """
            = Title

            == Section one

            First paragraph.

            == Section two

            Second paragraph.

            |===
            | Cell
            |===

            ----
            code
            ----
            """;
        var layout = Build(source);

        // Locate blocks by kind in document order.
        var headings = layout.Children.OfType<HeadingLayout>().ToList();
        var paragraphs = layout.Children.OfType<ParagraphLayout>().ToList();
        var tables = layout.Children.OfType<TableLayout>().ToList();
        var codeBlocks = layout.Children.OfType<CodeBlockLayout>().ToList();

        Assert.That(headings, Has.Count.GreaterThanOrEqualTo(2));
        Assert.That(paragraphs, Has.Count.GreaterThanOrEqualTo(2));
        Assert.That(tables, Has.Count.EqualTo(1));
        Assert.That(codeBlocks, Has.Count.EqualTo(1));

        // Every emitted block should carry a non-empty source range.
        foreach (var b in headings)
            Assert.That(b.Source.IsNone, Is.False, $"HeadingLayout at level {b.Level} should have source set");
        foreach (var b in paragraphs)
            Assert.That(b.Source.IsNone, Is.False, "ParagraphLayout should have source set");
        Assert.That(tables[0].Source.IsNone, Is.False, "TableLayout should have source set");
        Assert.That(codeBlocks[0].Source.IsNone, Is.False, "CodeBlockLayout should have source set");

        // Sanity: blocks appear in document order, source line monotone non-decreasing.
        int prevLine = 0;
        foreach (var child in layout.Children)
        {
            if (child.Source.IsNone) continue;
            int line = child.Source.Start.Line;
            Assert.That(line, Is.GreaterThanOrEqualTo(prevLine),
                $"Layout child at line {line} must not precede prior child at line {prevLine}");
            prevLine = line;
        }
    }

    [Test]
    public void BlockLayout_Source_defaults_to_None_when_built_directly()
    {
        // Layouts constructed without going through LayoutBuilder (e.g. by
        // tests or third-party code) should have Source = SourceRange.None.
        var p = new ParagraphLayout(System.Array.Empty<InlineLayout>());
        Assert.That(p.Source.IsNone, Is.True);
    }

    [Test]
    public void Inline_layouts_carry_source_ranges_from_originating_ast_nodes()
    {
        // Each rendered inline run must expose a non-None source range so an
        // editor can map a run back to (and hit-test a click into) its source
        // span at inline — not just block — granularity.
        var layout = Build("Hello *bold* and _italic_ world");
        var para = layout.Children.OfType<ParagraphLayout>().First();

        Assert.That(para.Inlines, Is.Not.Empty);
        foreach (var inline in para.Inlines)
            Assert.That(inline.Source.IsNone, Is.False,
                $"{inline.GetType().Name} should carry a source range");

        // The bold run, and its nested children, must also be mapped.
        var bold = para.Inlines.OfType<BoldRun>().First();
        Assert.That(bold.Source.IsNone, Is.False);
        foreach (var child in bold.Children)
            Assert.That(child.Source.IsNone, Is.False, "nested inline run should carry a source range");
    }

    [Test]
    public void InlineLayout_Source_defaults_to_None_when_built_directly()
    {
        var run = new TextRun("x");
        Assert.That(run.Source.IsNone, Is.True);
    }

    // ── Inline source ranges are absolute, not block-relative (issue #38) ──

    [Test]
    public void Inline_source_ranges_are_absolute_document_positions()
    {
        // Exact repro from issue #38. Inline ranges must be absolute document
        // positions (consistent with BlockLayout.Source), NOT relative to the
        // owning block (which made every inline report line 1).
        var src = "= Document Title\n\n== Section At Line 3\n\nA paragraph that starts at line 5 with *bold* text.\n";
        var layout = Build(src);

        var heading = layout.Children.OfType<HeadingLayout>().First();
        var headingText = heading.Inlines.OfType<TextRun>().First();
        // "Section At Line 3" begins at line 3, column 4 (past "== ").
        Assert.That(headingText.Source.Start, Is.EqualTo(new SourcePosition(3, 4)));
        Assert.That(headingText.Source.End, Is.EqualTo(new SourcePosition(3, 20)));

        var para = layout.Children.OfType<ParagraphLayout>().First();
        var firstText = para.Inlines.OfType<TextRun>().First();
        Assert.That(firstText.Source.Start, Is.EqualTo(new SourcePosition(5, 1)));
        Assert.That(firstText.Source.End, Is.EqualTo(new SourcePosition(5, 39)));

        var bold = para.Inlines.OfType<BoldRun>().First();
        Assert.That(bold.Source.Start, Is.EqualTo(new SourcePosition(5, 40)));
        Assert.That(bold.Source.End, Is.EqualTo(new SourcePosition(5, 45)));
        // The nested text inside the bold run is also absolute.
        var boldInner = bold.Children.OfType<TextRun>().First();
        Assert.That(boldInner.Source.Start.Line, Is.EqualTo(5));
        Assert.That(boldInner.Source.Start.Column, Is.EqualTo(41));
    }

    // ── Nested blocks carry absolute source ranges ──────────────────

    private static SourceRange Range(int line, int startCol, int endCol) =>
        new(new SourcePosition(line, startCol), new SourcePosition(line, endCol));

    [Test]
    public void List_continuation_paragraph_has_absolute_source()
    {
        var item = Build("Intro.\n\n* item\n+\nnested paragraph\n")
            .Children.OfType<ListLayout>().Single().Items.Single();
        var para = (ParagraphLayout)item.Blocks[0];
        Assert.That(para.Source, Is.EqualTo(Range(5, 1, 16)));
        Assert.That(para.Inlines.OfType<TextRun>().Single().Source, Is.EqualTo(Range(5, 1, 16)));
    }

    [TestCase("====")]
    [TestCase("****")]
    [TestCase("--")]
    public void Paragraph_inside_compound_block_has_absolute_source(string delimiter)
    {
        var para = Flat(Build($"Intro.\n\n{delimiter}\nInside example.\n{delimiter}\n").Children)
            .OfType<ParagraphLayout>().Last();
        Assert.That(para.Source, Is.EqualTo(Range(4, 1, 15)));
        Assert.That(para.Inlines.OfType<TextRun>().Single().Source, Is.EqualTo(Range(4, 1, 15)));
    }

    // ── Quotes, images, strikethrough, checklists, line breaks ─────

    [Test]
    public void Quote_block_keeps_its_blocks_and_attribution()
    {
        var quote = Build("Intro.\n\n[quote, Ann, Book]\n____\nInside *quote*.\n____\n")
            .Children.OfType<QuoteLayout>().Single();
        Assert.That((quote.Attribution, quote.Citation), Is.EqualTo(("Ann", "Book")));
        Assert.That(quote.Source, Is.EqualTo(new SourceRange(new SourcePosition(4, 1), new SourcePosition(6, 4))));
        var para = (ParagraphLayout)quote.Blocks.Single();
        Assert.That(para.Source, Is.EqualTo(Range(5, 1, 15)));
        Assert.That(para.Inlines.OfType<BoldRun>().Single().Source, Is.EqualTo(Range(5, 8, 14)));
    }

    [Test]
    public void Verse_keeps_its_lines()
    {
        var verse = Build("[verse, Poet]\n____\nline one\nline two\n____\n").Children.OfType<QuoteLayout>().Single();
        Assert.That(verse.Attribution, Is.EqualTo("Poet"));
        var inlines = ((ParagraphLayout)verse.Blocks.Single()).Inlines;
        Assert.That(inlines.Select(i => i.GetType().Name), Is.EqualTo(new[] { "TextRun", "LineBreakRun", "TextRun" }));
        Assert.That(inlines[0].Source, Is.EqualTo(Range(3, 1, 8)));
        Assert.That(inlines[2].Source, Is.EqualTo(Range(4, 1, 8)));
    }

    [Test]
    public void Block_and_inline_images()
    {
        var layout = Build("Intro.\n\n.Caption\nimage::img/a.png[Alt text,300]\n\nSee image:b.png[icon] here.\n");
        var image = layout.Children.OfType<ImageLayout>().Single();
        Assert.That((image.Target, image.Alt, image.Title, image.Width), Is.EqualTo(("img/a.png", "Alt text", "Caption", "300")));
        Assert.That(image.Source.Start.Line, Is.EqualTo(4));
        Assert.That(image.Alignment, Is.Null);
        Assert.That(Build("image::a.png[Alt,align=center]").Children.OfType<ImageLayout>().Single().Alignment, Is.EqualTo("center"));

        var run = layout.Children.OfType<ParagraphLayout>().Last().Inlines.OfType<ImageRun>().Single();
        Assert.That((run.Target, run.Alt), Is.EqualTo(("b.png", "icon")));
        Assert.That(run.Source, Is.EqualTo(Range(6, 5, 21)));
    }

    [Test]
    public void Line_through_role_is_strikethrough()
    {
        var para = Build("a [.line-through]#gone# and #marked#\n").Children.OfType<ParagraphLayout>().Single();
        var strike = para.Inlines.OfType<StrikethroughRun>().Single();
        Assert.That(strike.Children.OfType<TextRun>().Single().Text, Is.EqualTo("gone"));
        Assert.That(para.Inlines.OfType<HighlightRun>().Single().Children.OfType<TextRun>().Single().Text, Is.EqualTo("marked"));
    }

    [Test]
    public void Underline_role_is_underlined_and_combines_with_a_strike()
    {
        var para = Build("a [.underline]#so# and [.line-through.underline]#both#\n").Children.OfType<ParagraphLayout>().Single();
        Assert.That(para.Inlines.OfType<UnderlineRun>().Single().Children.OfType<TextRun>().Single().Text, Is.EqualTo("so"));
        var both = para.Inlines.OfType<StrikethroughRun>().Single().Children.OfType<UnderlineRun>().Single();
        Assert.That(both.Children.OfType<TextRun>().Single().Text, Is.EqualTo("both"));
    }

    [Test]
    public void Index_term_shows_all_its_text()
    {
        var para = Build("see ((knights, round table)) here\n").Children.OfType<ParagraphLayout>().Single();
        Assert.That(string.Concat(para.Inlines.OfType<TextRun>().Select(run => run.Text)), Is.EqualTo("see knights, round table here"));
    }

    [Test]
    public void Checklist_items_carry_their_state()
    {
        var items = Build("* [x] done\n* [ ] todo\n* plain\n").Children.OfType<ListLayout>().Single().Items;
        Assert.That(items.Select(i => i.Checked), Is.EqualTo(new bool?[] { true, false, null }));
        Assert.That(items[0].Inlines.OfType<TextRun>().Single().Text, Is.EqualTo("done"));
    }

    [Test]
    public void Soft_line_breaks_become_spaces()
    {
        var para = Build("one\ntwo\n").Children.OfType<ParagraphLayout>().Single();
        var run = para.Inlines.OfType<TextRun>().Single();
        Assert.That(run.Text, Is.EqualTo("one two"));
        Assert.That(run.Source, Is.EqualTo(new SourceRange(new SourcePosition(1, 1), new SourcePosition(2, 3))));
    }

    [TestCase("first +\nsecond\n", 1)]
    [TestCase("[%hardbreaks]\nfirst\nsecond\n", 2)]
    public void Hard_line_breaks_split_the_text(string adoc, int line)
    {
        var inlines = Build(adoc).Children.OfType<ParagraphLayout>().Single().Inlines;
        Assert.That(inlines.Select(i => i.GetType().Name), Is.EqualTo(new[] { "TextRun", "LineBreakRun", "TextRun" }));
        Assert.That(((TextRun)inlines[0]).Text, Is.EqualTo("first"));
        Assert.That(inlines[0].Source, Is.EqualTo(Range(line, 1, 5)));
        Assert.That(inlines[2].Source, Is.EqualTo(Range(line + 1, 1, 6)));
    }

    [Test]
    public void Hard_line_breaks_split_list_items_and_cells_but_soft_ones_wrap()
    {
        var layout = Build("* first +\nsecond\nthird\n\n|===\n|cell +\nnext\n|===\n");
        var item = layout.Children.OfType<ListLayout>().Single().Items.Single().Inlines;
        Assert.That(item.Select(i => i.GetType().Name), Is.EqualTo(new[] { "TextRun", "LineBreakRun", "TextRun" }));
        Assert.That(((TextRun)item[2]).Text, Is.EqualTo("second third"));
        Assert.That(item[1].Source, Is.EqualTo(Range(1, 8, 9)), "the break maps to its \" +\" marker");

        var cell = layout.Children.OfType<TableLayout>().Single().Rows.Single().Cells.Single().Inlines;
        Assert.That(cell.Select(i => i.GetType().Name), Is.EqualTo(new[] { "TextRun", "LineBreakRun", "TextRun" }));
    }

    [Test]
    public void Trailing_plus_at_the_end_adds_no_line()
    {
        var inlines = Build("end +\n").Children.OfType<ParagraphLayout>().Single().Inlines;
        Assert.That(inlines.Select(i => i.GetType().Name), Is.EqualTo(new[] { "TextRun" }));
    }

    [Test]
    public void Paragraph_inside_nested_compound_blocks_has_absolute_source()
    {
        var para = Flat(Build("Intro.\n\n====\nfirst\n\n****\nInside sidebar.\n****\n====\n").Children)
            .OfType<ParagraphLayout>().Last();
        Assert.That(para.Inlines.OfType<TextRun>().Single().Source, Is.EqualTo(Range(7, 1, 15)));
    }

    [Test]
    public void Code_and_table_inside_example_block_have_absolute_source()
    {
        var blocks = Flat(Build("Intro.\n\n====\n----\ncode\n----\n\n|===\n|cell\n|===\n====\n").Children).ToList();
        Assert.That(blocks.OfType<CodeBlockLayout>().Single().Source.Start.Line, Is.EqualTo(4));
        var table = blocks.OfType<TableLayout>().Single();
        Assert.That(table.Source.Start.Line, Is.EqualTo(8));
        var cell = table.Rows.Single().Cells.Single();
        Assert.That(cell.Source.Start.Line, Is.EqualTo(9));
        Assert.That(cell.Inlines.OfType<TextRun>().Single().Source.Start.Line, Is.EqualTo(9));
    }

    [Test]
    public void Paragraph_inside_admonition_block_has_absolute_source()
    {
        var admonition = Build("Intro.\n\n[NOTE]\n====\nInside note.\n====\n")
            .Children.OfType<AdmonitionLayout>().Single();
        var para = (ParagraphLayout)admonition.Blocks.Single();
        Assert.That(para.Source, Is.EqualTo(Range(5, 1, 12)));
        Assert.That(para.Inlines.OfType<TextRun>().Single().Source, Is.EqualTo(Range(5, 1, 12)));
    }

    [TestCase("* item", 3, 6)]
    [TestCase(". item", 3, 6)]
    [TestCase("- item", 3, 6)]
    [TestCase("* [x] item", 7, 10)]
    public void List_item_text_columns_start_after_the_marker(string itemLine, int startCol, int endCol)
    {
        var item = Build($"Intro.\n\n{itemLine}\n")
            .Children.OfType<ListLayout>().Single().Items.Single();
        Assert.That(item.Inlines.OfType<TextRun>().Single().Source, Is.EqualTo(Range(3, startCol, endCol)));
    }

    [Test]
    public void Nested_list_item_text_columns_start_after_the_marker()
    {
        var item = Build("Intro.\n\n* item\n** deeper\n")
            .Children.OfType<ListLayout>().Single().Items.Single();
        var nested = ((ListLayout)item.Blocks.Single()).Items.Single();
        Assert.That(nested.Inlines.OfType<TextRun>().Single().Source, Is.EqualTo(Range(4, 4, 9)));
    }

    [Test]
    public void List_item_inside_example_block_has_absolute_columns()
    {
        var item = Flat(Build("Intro.\n\n====\n* item\n====\n").Children)
            .OfType<ListLayout>().Single().Items.Single();
        Assert.That(item.Inlines.OfType<TextRun>().Single().Source, Is.EqualTo(Range(4, 3, 6)));
    }

    [Test]
    public void Description_text_columns_start_after_the_delimiter()
    {
        var item = Build("Intro.\n\nterm:: definition\n")
            .Children.OfType<DescriptionListLayout>().Single().Items.Single();
        Assert.That(item.Term.OfType<TextRun>().Single().Source, Is.EqualTo(Range(3, 1, 4)));
        Assert.That(item.Description.OfType<TextRun>().Single().Source, Is.EqualTo(Range(3, 8, 17)));
    }

    [Test]
    public void Inline_source_line_matches_owning_block_not_line_one()
    {
        // The headline symptom of #38: every inline resolved to line 1, so a
        // click-to-source editor sent every click to the document's first
        // line. Inlines deep in the document must carry their true line.
        var src = "para one\n\npara two\n\npara three with *emphasis* near the end\n";
        var layout = Build(src);

        var paras = layout.Children.OfType<ParagraphLayout>().ToList();
        Assert.That(paras, Has.Count.EqualTo(3));

        Assert.That(paras[0].Inlines.OfType<TextRun>().First().Source.Start.Line, Is.EqualTo(1));
        Assert.That(paras[1].Inlines.OfType<TextRun>().First().Source.Start.Line, Is.EqualTo(3));

        var third = paras[2];
        Assert.That(third.Inlines.OfType<TextRun>().First().Source.Start.Line, Is.EqualTo(5));
        var emph = third.Inlines.OfType<BoldRun>().FirstOrDefault();   // highlight maps to BoldRun; emphasis to ItalicRun
        var italic = third.Inlines.OfType<ItalicRun>().FirstOrDefault();
        var formatted = (InlineLayout?)emph ?? italic;
        Assert.That(formatted, Is.Not.Null);
        Assert.That(formatted!.Source.Start.Line, Is.EqualTo(5),
            "Formatted inline on document line 5 must report line 5, not 1");
    }

    [Test]
    public void Inline_source_lines_are_absolute_across_all_block_kinds()
    {
        // Lines must be absolute for every inline-bearing block kind, not just
        // paragraphs and headings.
        var src =
            "== H\n\n" +          // heading on line 1
            "Para.\n\n" +         // paragraph on line 3
            "* item *x*\n\n" +    // list item on line 5
            "|===\n| cell *y*\n|===\n";  // table cell on line 8
        var layout = Build(src);

        var heading = layout.Children.OfType<HeadingLayout>().First();
        Assert.That(heading.Inlines.OfType<TextRun>().First().Source.Start.Line, Is.EqualTo(1));

        var para = layout.Children.OfType<ParagraphLayout>().First();
        Assert.That(para.Inlines.OfType<TextRun>().First().Source.Start.Line, Is.EqualTo(3));

        var list = layout.Children.OfType<ListLayout>().First();
        Assert.That(list.Items[0].Inlines.OfType<TextRun>().First().Source.Start.Line, Is.EqualTo(5));

        var table = layout.Children.OfType<TableLayout>().First();
        var cellInlines = table.Rows[0].Cells[0].Inlines;
        Assert.That(cellInlines.OfType<TextRun>().First().Source.Start.Line, Is.EqualTo(8));
    }

    [Test]
    public void Inline_source_range_on_continuation_line_uses_absolute_line()
    {
        // A paragraph that spans two source lines: an inline on the second
        // physical line must report the absolute line, with its column taken
        // from that line (not offset by the block's first-line column).
        var src = "intro\n\nfirst line of para\nsecond *bold* line\n";
        var layout = Build(src);

        var para = layout.Children.OfType<ParagraphLayout>().Last();
        var bold = para.Inlines.OfType<BoldRun>().First();
        // "second *bold*" is on document line 4; the bold opens at column 8.
        Assert.That(bold.Source.Start.Line, Is.EqualTo(4));
        Assert.That(bold.Source.Start.Column, Is.EqualTo(8));
    }

    [Test]
    public void ToAbsolute_offsets_first_line_column_but_not_continuation_lines()
    {
        // Unit-level check of the promotion math. Origin is the absolute
        // position of relative (1,1).
        var origin = new SourcePosition(10, 4);

        // First-line relative position: both line and column compose.
        var firstLine = LayoutBuilder.ToAbsolute(
            new SourceRange(new SourcePosition(1, 1), new SourcePosition(1, 5)), origin);
        Assert.That(firstLine.Start, Is.EqualTo(new SourcePosition(10, 4)));
        Assert.That(firstLine.End, Is.EqualTo(new SourcePosition(10, 8)));

        // Continuation-line relative position: line composes, column is taken
        // as-is (the buffer preserves the source's own line breaks).
        var secondLine = LayoutBuilder.ToAbsolute(
            new SourceRange(new SourcePosition(2, 3), new SourcePosition(2, 9)), origin);
        Assert.That(secondLine.Start, Is.EqualTo(new SourcePosition(11, 3)));
        Assert.That(secondLine.End, Is.EqualTo(new SourcePosition(11, 9)));

        // None range / None origin are passed through unchanged.
        Assert.That(LayoutBuilder.ToAbsolute(SourceRange.None, origin).IsNone, Is.True);
        var rel = new SourceRange(new SourcePosition(1, 1), new SourcePosition(1, 2));
        Assert.That(LayoutBuilder.ToAbsolute(rel, SourcePosition.None), Is.EqualTo(rel));
    }

    // ── Table column weights (issue #26) ────────────────────────────

    [Test]
    public void TableColumnWeights_caps_outlier_column_at_three_times_median()
    {
        // Issue #26 repro: 8-column table with one cell of long prose.
        // Without the cap, the prose column's raw weight (~150 chars)
        // dwarfs the other columns (~4–15 chars), takes ~half the
        // viewport, and squeezes everything else to one-letter-per-line.
        var source = """
            |===
            | Record ID | Link Type | Content | Result | Unit | Writer | Reader | Description

            | EXAMPLE_LONG_IDENTIFIER
            | alpha or beta
            | enabled
            | enabled
            | => X
            | => Y
            | => Z
            | One column holds prose long enough to overflow the available row width, and must wrap across several lines instead of collapsing to one word per line.
            |===
            """;
        var layout = Build(source);
        var table = layout.Children.OfType<TableLayout>().Single();

        int colCount = table.Rows[0].Cells.Sum(c => c.ColSpan);
        var weights = TableColumnWeights.Compute(table, colCount);

        Assert.That(weights, Has.Length.EqualTo(8));

        double max = weights.Max();
        double median = weights.OrderBy(w => w).ElementAt(weights.Length / 2);
        Assert.That(max, Is.LessThanOrEqualTo(median * 3 + 0.01),
            "The longest column's weight must not exceed 3× the median.");

        // The prose column (last column) must not exceed ~⅓ of total
        // weight — otherwise the rest of the table loses too much room.
        double total = weights.Sum();
        double proseShare = weights[7] / total;
        Assert.That(proseShare, Is.LessThan(0.35),
            $"Prose column took {proseShare:P0} of total weight; expected < 35%.");
    }

    [Test]
    public void TableColumnWeights_longest_words_by_kind_of_text()
    {
        var table = Build("|===\n|Head words |B\n\n|encrypted or RECOVERY `some code` |x\n2+|unbreakableunbreakable\n|===\n").Children.OfType<TableLayout>().Single();

        var words = TableColumnWeights.LongestWords(table, 2);

        Assert.That(words, Is.EqualTo(new[] { ("RECOVERY", "words", "some"), ((string?)"x", (string?)"B", (string?)null) }));
    }

    [Test]
    public void TableColumnWeights_leaves_uniform_tables_unchanged()
    {
        // A table where every column has similar content should keep its
        // raw weights — the cap only fires for outliers.
        var source = """
            |===
            | aaaa | bbbb | cccc | dddd
            | eeee | ffff | gggg | hhhh
            |===
            """;
        var layout = Build(source);
        var table = layout.Children.OfType<TableLayout>().Single();
        int colCount = table.Rows[0].Cells.Sum(c => c.ColSpan);

        var weights = TableColumnWeights.Compute(table, colCount);

        // Every cell is 4 chars long; median is 4 → cap is 12. No weight
        // exceeds the cap, so all four weights stay at the raw value of 4
        // and the table renders with equal column shares.
        Assert.That(weights, Is.EquivalentTo(new[] { 4.0, 4.0, 4.0, 4.0 }));
    }

    [Test]
    public void TableColumnWeights_empty_table_returns_empty()
    {
        // Pathological: zero columns → empty result.
        var table = new TableLayout(title: null, hasHeader: false, hasFooter: false,
            rows: System.Array.Empty<TableRowLayout>());
        var weights = TableColumnWeights.Compute(table, columnCount: 0);
        Assert.That(weights, Is.Empty);
    }

    [Test]
    public void TableColumnWeights_caps_at_one_when_median_is_zero()
    {
        // All-zero raw weights (empty cells) must not produce Star(0) —
        // weights are floored at 1 so the Grid sizes columns equally.
        var raw = new double[] { 0, 0, 0, 0 };
        var capped = TableColumnWeights.CapAtMedianMultiple(raw, multiple: 3);
        foreach (var w in capped)
            Assert.That(w, Is.EqualTo(1));
    }

    [Test]
    public void TableColumnWeights_tracks_rowspans_when_assigning_to_columns()
    {
        // Issue #26 re-opened: a continuation row whose cells follow a
        // row-spanned cell from the prior row was being placed at the
        // wrong column index. Here the long cell is the 3rd in row 2 of
        // the AST, but it must land in column 3 of the visual grid
        // because column 0 is held by the row-spanned cell from row 1.
        //
        //   row 1:  [A rowspan=2] [B] [C] [D]
        //   row 2:               [E] [F] [LONG]
        //
        // Visual grid columns: 0=A, 1=B/E, 2=C/F, 3=D/LONG.
        // Therefore column 3 must carry the LONG weight, not column 2.
        var source = """
            |===
            | A | B | C | D

            .2+| A
            | B
            | C
            | D

            | E
            | F
            | This is a long prose cell that the algorithm must attribute to column 3 because column 0 is held by the row-spanned cell A.
            |===
            """;
        var layout = Build(source);
        var table = layout.Children.OfType<TableLayout>().Single();
        int colCount = table.Rows.Max(r => r.Cells.Sum(c => c.ColSpan));

        var weights = TableColumnWeights.Compute(table, colCount);

        // Column 3 should have the largest weight — that's where the
        // long prose lands once row-spans are honoured. With the v1.0.4
        // algorithm (no row-span tracking) the long cell was attributed
        // to column 2 instead.
        int widestCol = -1;
        double widest = -1;
        for (int c = 0; c < colCount; c++)
        {
            if (weights[c] > widest) { widest = weights[c]; widestCol = c; }
        }
        Assert.That(widestCol, Is.EqualTo(3),
            $"Long prose cell must be attributed to column 3 (visual grid), not column {widestCol}. Weights: [{string.Join(", ", weights.Select(w => w.ToString("F1")))}]");
    }

    [Test]
    public void TableColumnWeights_ComputeMinWidthsPixels_floors_at_longest_word()
    {
        // Each column's MinWidth in pixels must accommodate its longest
        // single (unbreakable) word — otherwise the cell renders with
        // one letter per line on a narrow star allocation.
        var source = """
            |===
            | Short | Description

            | Identifier_With_Long_Name
            | normal prose with several words
            |===
            """;
        var layout = Build(source);
        var table = layout.Children.OfType<TableLayout>().Single();
        int colCount = 2;

        var minWidths = TableColumnWeights.ComputeMinWidthsPixels(table, colCount);

        Assert.That(minWidths, Has.Length.EqualTo(2));
        // Column 0's longest word is "Identifier_With_Long_Name" (25 chars).
        // 25 × 7.5 + 16 = 203.5
        Assert.That(minWidths[0], Is.GreaterThan(150),
            "Col 0 min must fit 'Identifier_With_Long_Name' (25 chars)");
        // Column 1's longest word is "Description" (11) or "several" (7);
        // "Description" wins: 11 × 7.5 + 16 = 98.5
        Assert.That(minWidths[1], Is.GreaterThan(70).And.LessThan(150),
            "Col 1 min must fit 'Description' but not the whole sentence");
    }

    [Test]
    public void TableColumnWeights_ComputeMinWidthsPixels_assigns_one_char_floor_to_empty_cols()
    {
        // Edge case: a column whose every cell is empty must still get a
        // small minimum so the Grid doesn't collapse it to zero width.
        var source = """
            |===
            | First | | Third

            | a |  | b
            |===
            """;
        var layout = Build(source);
        var table = layout.Children.OfType<TableLayout>().Single();

        var minWidths = TableColumnWeights.ComputeMinWidthsPixels(table, columnCount: 3);
        Assert.That(minWidths[1], Is.GreaterThan(0),
            "Empty column must have a non-zero minimum width");
    }

    // ── Per-row source positions (issue #31) ────────────────────────

    [Test]
    public void TableRowLayout_carries_source_lines_from_originating_row_nodes()
    {
        // Each row's Source must be populated from the originating
        // TableRowNode, and the start lines must advance row-by-row in
        // the source — otherwise sync-scroll consumers can't map editor
        // scroll position to preview row.
        var source = """
            = Doc

            |===
            | H1 | H2

            | a1 | a2
            | b1 | b2
            | c1 | c2
            |===
            """;
        var layout = Build(source);
        var table = layout.Children.OfType<TableLayout>().Single();

        Assert.That(table.Rows, Has.Count.EqualTo(4));
        foreach (var row in table.Rows)
            Assert.That(row.Source.IsNone, Is.False,
                "Every TableRowLayout must have a non-None Source");

        // Each row's source line is strictly later than the previous
        // (there are no rowspans here that would compress multiple rows
        // into one source span).
        int prevLine = 0;
        foreach (var row in table.Rows)
        {
            Assert.That(row.Source.Start.Line, Is.GreaterThan(prevLine),
                $"Row source line {row.Source.Start.Line} must be after prior row at line {prevLine}");
            prevLine = row.Source.Start.Line;
        }
    }

    [Test]
    public void TableCellLayout_carries_source_lines_from_originating_cell_nodes()
    {
        // Cell-level source ranges power hover-to-source and per-cell
        // diagnostics. Each cell must end up tagged with the line it
        // was parsed from.
        var source = """
            |===
            | Cell A
            | Cell B
            | Cell C
            |===
            """;
        var layout = Build(source);
        var table = layout.Children.OfType<TableLayout>().Single();

        // Flatten all cells (this table is 1 column × 3 rows).
        var cells = table.Rows.SelectMany(r => r.Cells).ToList();
        Assert.That(cells, Has.Count.EqualTo(3));
        foreach (var cell in cells)
            Assert.That(cell.Source.IsNone, Is.False, "Every cell must have a non-None Source");

        // Cells should be in source-line order.
        int prev = 0;
        foreach (var cell in cells)
        {
            Assert.That(cell.Source.Start.Line, Is.GreaterThan(prev));
            prev = cell.Source.Start.Line;
        }
    }

    [Test]
    public void TableRowLayout_source_spans_multi_line_cells()
    {
        // When a cell's content spans multiple source lines (because the
        // continuation-joining folded subsequent lines into it), the row's
        // Source range must cover the full span — Start at the first line,
        // End at the last.
        var source = """
            [cols="1,1"]
            |===
            | first cell
              continuation line for first cell
            | second cell

            | other row first
            | other row second
            |===
            """;
        var layout = Build(source);
        var table = layout.Children.OfType<TableLayout>().Single();

        Assert.That(table.Rows.Count, Is.GreaterThanOrEqualTo(1));
        var firstRow = table.Rows[0];
        Assert.That(firstRow.Source.IsNone, Is.False);
        // First cell starts on line 3, but its content runs through line 4
        // (the continuation). Row's End line must be ≥ Start line + 1.
        Assert.That(firstRow.Source.End.Line, Is.GreaterThan(firstRow.Source.Start.Line),
            "Multi-line cell content must extend the row's Source.End past Source.Start");
    }

    // ── Per-cell source ranges (issue #45) ────────────────────────────────

    [Test]
    public void TableCellLayout_carries_its_own_span_not_the_row_range()
    {
        // Before #45 every cell in a row reported the identical row-wide range.
        // Now each cell carries its own content span (line 2: "| H1 | H2 | H3").
        var layout = Build("|===\n| H1 | H2 | H3\n|===");
        var cells = layout.Children.OfType<TableLayout>().Single()
            .Rows.SelectMany(r => r.Cells).ToList();
        Assert.That(cells, Has.Count.EqualTo(3));

        Assert.That(cells[0].Source, Is.EqualTo(new SourceRange(new(2, 3), new(2, 4))));
        Assert.That(cells[1].Source, Is.EqualTo(new SourceRange(new(2, 8), new(2, 9))));
        Assert.That(cells[2].Source, Is.EqualTo(new SourceRange(new(2, 13), new(2, 14))));
        Assert.That(cells.Select(c => c.Source).Distinct().Count(), Is.EqualTo(3),
            "each cell must report a distinct range, not the whole row");
    }

    [Test]
    public void Cell_inline_ranges_use_absolute_document_columns()
    {
        // Inline ranges inside a cell are absolute, like every inline since #38 —
        // the column is the document column, not relative to the cell content.
        var layout = Build("|===\n| a2 with *bold* | x\n|===");
        var cells = layout.Children.OfType<TableLayout>().Single()
            .Rows.SelectMany(r => r.Cells).ToList();

        // "| a2 with *bold* | x": the *bold* run sits at columns 11-16 of line 2.
        var bold = cells[0].Inlines.OfType<BoldRun>().First();
        Assert.That(bold.Source.Start, Is.EqualTo(new SourcePosition(2, 11)));
        Assert.That(bold.Source.End, Is.EqualTo(new SourcePosition(2, 16)));
    }

    [Test]
    public void AsciiDoc_cell_content_has_an_absolute_source_range()
    {
        // A multi-line a| cell used to surface its content with Source = None.
        // It now carries the cell's own absolute span (issue #45).
        var layout = Build("[cols=\"1\"]\n|===\na| multi\nline cell\n|===");
        var cell = layout.Children.OfType<TableLayout>().Single()
            .Rows.SelectMany(r => r.Cells).Single();

        Assert.That(cell.Source.IsNone, Is.False);
        Assert.That(cell.Source.Start.Line, Is.EqualTo(3));
        Assert.That(cell.Source.End.Line, Is.EqualTo(4));

        var run = cell.Inlines.OfType<TextRun>().First();
        Assert.That(run.Source.IsNone, Is.False,
            "a| cell content must carry a source range, not None (issue #45)");
        Assert.That(run.Source, Is.EqualTo(cell.Source));
    }

    // ── STEM ────────────────────────────────────────────────────────

    [Test]
    public void Stem_blocks_and_inline_formulas_keep_their_source()
    {
        var layout = Build(":stem: latexmath\n\nEnergy stem:[E = mc^2] here.\n\n.Sum\n[stem]\n++++\nx + y\n++++\n");

        var run = layout.Children.OfType<ParagraphLayout>().Single().Inlines.OfType<StemRun>().Single();
        var block = layout.Children.OfType<StemLayout>().Single();
        Assert.Multiple(() =>
        {
            Assert.That((run.Content, run.StemType), Is.EqualTo(("E = mc^2", "latexmath")));
            Assert.That(run.Source.Start.Line, Is.EqualTo(3));
            Assert.That((block.Content, block.StemType, block.Title), Is.EqualTo(("x + y", "latexmath", "Sum")));
            Assert.That(block.Source.Start.Line, Is.EqualTo(7), "the ++++ line");
        });
    }

    // ── Images, tables, callouts, macros, examples and sidebars ─────

    [Test]
    public void Inline_images_keep_their_size()
    {
        var images = Build("A image:a.png[alt,48] b image:b.png[alt,width=32,height=16] c image:c.png[alt].")
            .Children.OfType<ParagraphLayout>().Single().Inlines.OfType<ImageRun>().ToList();
        Assert.That(images.Select(i => (i.Width, i.Height)),
            Is.EqualTo(new (string?, string?)[] { ("48", null), ("32", "16"), (null, null) }));
    }

    [Test]
    public void Table_cells_take_their_column_alignment()
    {
        var table = Build("[cols=\"<,^,>\",options=\"header\"]\n|===\n|L |C |R\n|1 |2 |3\n|===\n")
            .Children.OfType<TableLayout>().Single();
        Assert.That(table.Rows.Select(r => r.Cells.Select(c => c.Alignment)), Is.EqualTo(new[]
        {
            new[] { Ast.TableAlignment.Left, Ast.TableAlignment.Center, Ast.TableAlignment.Right },
            new[] { Ast.TableAlignment.Left, Ast.TableAlignment.Center, Ast.TableAlignment.Right },
        }));

        var spanned = Build("[cols=\"<,^,>\"]\n|===\n2+|wide |r\n|===\n").Children.OfType<TableLayout>().Single();
        Assert.That(spanned.Rows.Single().Cells.Select(c => c.Alignment),
            Is.EqualTo(new[] { Ast.TableAlignment.Left, Ast.TableAlignment.Center }), "as in Asciidoctor, the second cell of a row takes the second column, also after a column span");
    }

    [Test]
    public void Source_callouts_mark_their_lines_and_keep_their_explanations()
    {
        var code = Build("[source,c]\n----\nint main() // <1>\n{\n  return 0; // <2>\n}\n----\n<1> The *entry* point.\n<2> Success.\n")
            .Children.OfType<CodeBlockLayout>().Single();
        Assert.That(code.Text, Is.EqualTo("int main() //\n{\n  return 0; //\n}"));
        Assert.That(code.Callouts.Select(c => (c.Number, c.Line)), Is.EqualTo(new[] { (1, 0), (2, 2) }));
        Assert.That(PlainText(code.Callouts[0].Inlines), Is.EqualTo("The entry point."));
        Assert.That(code.Callouts[0].Inlines.OfType<BoldRun>(), Has.Exactly(1).Items);

        var bare = Build("----\nx // <1>\n----\n").Children.OfType<CodeBlockLayout>().Single();
        Assert.That(bare.Callouts.Select(c => (c.Number, c.Line, c.Inlines.Count)), Is.EqualTo(new[] { (1, 0, 0) }),
            "a marker without an explanation list still shows");
        Assert.That(Build("----\nx\n----\n").Children.OfType<CodeBlockLayout>().Single().Callouts, Is.Empty);
    }

    [Test]
    public void Mailto_macro_links_its_text()
    {
        var links = Build("Write mailto:someone@example.com[write to us] or mailto:ann@example.org[].")
            .Children.OfType<ParagraphLayout>().Single().Inlines.OfType<LinkRun>().ToList();
        Assert.That(links.Select(l => (l.Href, PlainText(l.Children))), Is.EqualTo(new[]
        {
            ("mailto:someone@example.com", "write to us"),
            ("mailto:ann@example.org", "ann@example.org"),
        }));
    }

    [Test]
    public void Menu_button_and_keyboard_macros_are_styled()
    {
        var inlines = Build(":experimental:\n\nmenu:File[Save As] menu:View[Zoom > Reset] menu:Help[] btn:[OK] kbd:[Ctrl+S] kbd:[F1]")
            .Children.OfType<ParagraphLayout>().Single().Inlines;
        Assert.That(inlines.OfType<BoldRun>().Select(b => PlainText(b.Children)), Is.EqualTo(new[]
        {
            "File\u00a0\u203a Save As", "View\u00a0\u203a Zoom\u00a0\u203a Reset", "Help", "[OK]",
        }));
        Assert.That(inlines.OfType<KeyboardRun>().Select(k => k.Keys), Is.EqualTo(new[] { new[] { "Ctrl", "S" }, new[] { "F1" } }));
    }

    [Test]
    public void Example_and_sidebar_blocks_keep_their_title_and_content()
    {
        var layout = Build(".First\n====\nOne.\n====\n\n====\nUntitled.\n====\n\n.Second\n====\nTwo.\n====\n\n.Aside\n****\nNote.\n****\n");
        var examples = layout.Children.OfType<ExampleLayout>().ToList();
        Assert.That(examples.Select(e => e.Title), Is.EqualTo(new[] { "Example 1. First", null, "Example 2. Second" }),
            "only titled examples are numbered, as in Asciidoctor");
        Assert.That(PlainText((ParagraphLayout)examples[0].Blocks.Single()), Is.EqualTo("One."));
        Assert.That(examples[0].Source.IsNone, Is.False);
        var sidebar = layout.Children.OfType<SidebarLayout>().Single();
        Assert.That(sidebar.Title, Is.EqualTo("Aside"));
        Assert.That(PlainText((ParagraphLayout)sidebar.Blocks.Single()), Is.EqualTo("Note."));

        Assert.That(Build(":example-caption: Exemple\n\n.Un\n====\nx\n====\n").Children.OfType<ExampleLayout>().Single().Title,
            Is.EqualTo("Exemple 1. Un"));

        var collapsible = Build("[%collapsible]\n.More\n====\nx\n====\n\n.Next\n====\ny\n====\n").Children.OfType<ExampleLayout>();
        Assert.That(collapsible.Select(e => e.Title), Is.EqualTo(new[] { "More", "Example 1. Next" }),
            "a collapsible example shows its title alone and takes no number, as in the HTML");
    }

    [Test]
    public void Examples_are_numbered_across_the_document_when_children_are_laid_out_alone()
    {
        var document = AdocParser.Parse(".A\n====\na\n====\n\n.B\n====\nb\n====\n").Document;
        var second = _builder.Build(document, new[] { document.Children[1] }).Children.OfType<ExampleLayout>().Single();
        Assert.That(second.Title, Is.EqualTo("Example 2. B"));
    }

    [TestCase("NOTE: Some *bold*\nand _more_", 1, 12)]
    [TestCase("* a\n+\nNOTE: Some *bold*", 3, 12)]
    [TestCase("====\nNOTE: Some *bold*\n====", 2, 12)]
    [TestCase("[NOTE]\nSome *bold*", 2, 6)]
    public void Inline_admonition_text_is_placed_past_its_marker(string text, int line, int column)
    {
        var bold = AllBlocks(Build(text).Children).OfType<AdmonitionLayout>().Single()
            .Blocks.OfType<ParagraphLayout>().Single().Inlines.OfType<BoldRun>().Single();
        Assert.That(bold.Source.Start, Is.EqualTo(new SourcePosition(line, column)));
    }

    private static IEnumerable<BlockLayout> AllBlocks(IEnumerable<BlockLayout> blocks) => blocks.SelectMany(block => AllBlocks(block switch
    {
        ListLayout list => list.Items.SelectMany(item => item.Blocks),
        ExampleLayout example => example.Blocks,
        _ => Array.Empty<BlockLayout>(),
    }).Prepend(block));

    [TestCase("[format=csv]\n|===\na, bb *c*,\"d,e\",,a\n|===", "a@1-1 bb c@4-9 d,e@12-14 @17-17 a@18-18")]
    [TestCase("[format=dsv]\n|===\na:b c\n|===", "a@1-1 b c@3-5")]
    [TestCase("[format=csv]\n|===\n\"a \"\"b\"\"\",b\n|===", "a \"b\"@2-8 b@11-11")]
    public void Separated_cells_are_placed_where_their_text_is(string text, string cells)
    {
        var row = Build(text).Children.OfType<TableLayout>().Single().Rows.Single();
        Assert.That(string.Join(" ", row.Cells.Select(cell =>
                string.Concat(cell.Inlines.Select(run => run is BoldRun bold ? string.Concat(bold.Children.OfType<TextRun>().Select(r => r.Text)) : ((TextRun)run).Text))
                + "@" + cell.Source.Start.Column + "-" + cell.Source.End.Column)),
            Is.EqualTo(cells));
    }

    [Test]
    public void Quote_written_as_a_paragraph_keeps_its_text()
    {
        var quote = Build("[quote, Jane]\nA *quoted*\nline.").Children.OfType<QuoteLayout>().Single();
        var text = (ParagraphLayout)quote.Blocks.Single();
        Assert.That(quote.Attribution, Is.EqualTo("Jane"));
        Assert.That(text.Inlines.OfType<BoldRun>().Single().Source.Start, Is.EqualTo(new SourcePosition(2, 3)));
        Assert.That(PlainText(text), Does.StartWith("A ").And.EndWith("line."));
    }
}
