using System.Text.RegularExpressions;
using AdocNet.Ast;
using AdocNet.Converters.Html;
using AdocNet.Parser;

namespace AdocNet.Tests;

/// <summary>
/// The HTML Asciidoctor 2.0.26 gives for small documents. The expected text is its output without the line breaks
/// between tags, with single quotes, the class before the id, and characters in place of their number.
/// </summary>
[TestFixture]
public class AsciidoctorCompatTests
{
    private static string Html(string source) => Html(AdocParser.Parse(source).Document);

    private static string Html(DocumentNode document) => new HtmlRenderer().RenderToString(document);

    private static string Flat(string source)
    {
        var html = Regex.Replace(Html(source).Trim().Replace('"', '\''), @">\n+<", "><");
        html = Regex.Replace(html, @"<(\w+) id='([^']*)' class='([^']*)'", "<$1 class='$3' id='$2'");
        return Regex.Replace(html, "&#([0-9]+);", m => int.Parse(m.Groups[1].Value) is >= 160 and var code ? char.ConvertFromUtf32(code) : m.Value);
    }

    // ── Lists ────────────────────────────────────────────────────────────

    [TestCase(null)]
    [TestCase("horizontal")]
    [TestCase("qanda")]
    public void Description_item_shows_every_attached_block(string? style)
    {
        var item = new DescriptionItemNode { Terms = ["Term"], Description = "Text.", TermInlines = [], DescriptionInlines = [] };
        item.AddChild(new BlockImageNode { Target = "a.png", Alt = "A" });
        item.AddChild(new ThematicBreakNode());
        var list = new DescriptionListNode { Style = style };
        list.AddChild(item);
        var document = new DocumentNode();
        document.AddChild(list);

        Assert.That(Html(document), Does.Contain("<p>Text.</p>\n<div class=\"imageblock\">").And.Contain("</div>\n<hr>\n"));
    }

    [Test]
    public void List_item_shows_every_attached_block()
    {
        var item = new ListItemNode { Text = "Text." };
        item.AddChild(new BlockImageNode { Target = "a.png", Alt = "A" });
        item.AddChild(new ThematicBreakNode());
        var list = new ListNode { ListKind = ListKind.Unordered };
        list.AddChild(item);
        var document = new DocumentNode();
        document.AddChild(list);

        Assert.That(Html(document), Does.Contain("<p>Text.</p>\n<div class=\"imageblock\">").And.Contain("</div>\n<hr>\n</li>"));
    }

    [TestCase(". one\n+\n----\ncode\n----\n+\nAttached.\n. two",
        "<div class='olist arabic'><ol class='arabic'><li><p>one</p><div class='listingblock'><div class='content'><pre>code</pre></div></div><div class='paragraph'><p>Attached.</p></div></li><li><p>two</p></li></ol></div>")]
    [TestCase("* one\n+\n====\nExample.\n====\n* two",
        "<div class='ulist'><ul><li><p>one</p><div class='exampleblock'><div class='content'><div class='paragraph'><p>Example.</p></div></div></div></li><li><p>two</p></li></ul></div>")]
    [TestCase(". one\n\n  literal\n\n. two",
        "<div class='olist arabic'><ol class='arabic'><li><p>one</p><div class='literalblock'><div class='content'><pre>literal</pre></div></div></li><li><p>two</p></li></ol></div>")]
    [TestCase("* one\n** nested\n+\nto nested\n\n+\nto one",
        "<div class='ulist'><ul><li><p>one</p><div class='ulist'><ul><li><p>nested</p><div class='paragraph'><p>to nested</p></div></li></ul></div><div class='paragraph'><p>to one</p></div></li></ul></div>")]
    [TestCase("Term::\n+\n--\nIn an open block.\n\n* item\n--\nNext:: more",
        "<div class='dlist'><dl><dt class='hdlist1'>Term</dt><dd><div class='openblock'><div class='content'><div class='paragraph'><p>In an open block.</p></div><div class='ulist'><ul><li><p>item</p></li></ul></div></div></div></dd><dt class='hdlist1'>Next</dt><dd><p>more</p></dd></dl></div>")]
    public void Blocks_attached_to_an_item_stay_in_it(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("Term::\n- alpha\n- beta\nOther:: text",
        "<div class='dlist'><dl><dt class='hdlist1'>Term</dt><dd><div class='ulist'><ul><li><p>alpha</p></li><li><p>beta</p></li></ul></div></dd><dt class='hdlist1'>Other</dt><dd><p>text</p></dd></dl></div>")]
    [TestCase("Term::\n  * alpha\n  ** nested",
        "<div class='dlist'><dl><dt class='hdlist1'>Term</dt><dd><div class='ulist'><ul><li><p>alpha</p><div class='ulist'><ul><li><p>nested</p></li></ul></div></li></ul></div></dd></dl></div>")]
    public void List_right_below_a_term_belongs_to_it(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("[.compact]\n* one",
        "<div class='ulist compact'><ul><li><p>one</p></li></ul></div>")]
    [TestCase("[.output]\n....\ntext\n....",
        "<div class='literalblock output'><div class='content'><pre>text</pre></div></div>")]
    public void Roles_above_a_list_or_a_literal_block_stay(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    // ── Delimited blocks ──────────────────────────────────────────────────────

    [TestCase(".Title *bold*\n[quote#id.role,Author]\n____\nQuoted.\n____",
        "<div class='quoteblock role' id='id'><div class='title'>Title <strong>bold</strong></div><blockquote><div class='paragraph'><p>Quoted.</p></div></blockquote><div class='attribution'>\n— Author\n</div></div>")]
    [TestCase("[quote,,Source]\n____\nQuoted.\n____",
        "<div class='quoteblock'><blockquote><div class='paragraph'><p>Quoted.</p></div></blockquote><div class='attribution'><cite>Source</cite></div></div>")]
    [TestCase(".Title\n[verse#id.role,Author,Source]\n____\nLine *one*\n line two\n____",
        "<div class='verseblock role' id='id'><div class='title'>Title</div><pre class='content'>Line <strong>one</strong>\n line two</pre><div class='attribution'>\n— Author<br><cite>Source</cite></div></div>")]
    [TestCase(".Title\n[NOTE#id.role]\n====\nText.\n====",
        "<div class='admonitionblock note role' id='id'><table><tr><td class='icon'><div class='title'>Note</div></td><td class='content'><div class='title'>Title</div><div class='paragraph'><p>Text.</p></div></td></tr></table></div>")]
    [TestCase(".Title\n[#id.role]\n--\nText.\n--",
        "<div class='openblock role' id='id'><div class='title'>Title</div><div class='content'><div class='paragraph'><p>Text.</p></div></div></div>")]
    [TestCase(".Title\n[abstract#id.role]\n--\nText.\n--",
        "<div class='quoteblock abstract role' id='id'><div class='title'>Title</div><blockquote><div class='paragraph'><p>Text.</p></div></blockquote></div>")]
    [TestCase("[abstract#id.role]\nText.",
        "<div class='quoteblock abstract role' id='id'><blockquote>\nText.\n</blockquote></div>")]
    [TestCase("[%collapsible#id.role]\n====\nText.\n====",
        "<details class='role' id='id'><summary class='title'>Details</summary><div class='content'><div class='paragraph'><p>Text.</p></div></div></details>")]
    [TestCase(".A *title*\n[stem#id.role]\n++++\nx\n++++",
        "<div class='stemblock role' id='id'><div class='title'>A <strong>title</strong></div><div class='content'>\n\\$x\\$\n</div></div>")]
    [TestCase(".A *title*\n[#id.role]\nimage::a.png[A]",
        "<div class='imageblock role' id='id'><div class='content'><img src='a.png' alt='A'></div><div class='title'>Figure 1. A <strong>title</strong></div></div>")]
    [TestCase(".A *title*\n|===\n|a\n|===",
        "<table class='tableblock frame-all grid-all stretch'><caption class='title'>Table 1. A <strong>title</strong></caption><colgroup><col style='width: 100%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td></tr></tbody></table>")]
    public void Every_block_shows_its_id_roles_and_title(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase(":icons: font\n\n====\nNOTE: Text.\n====",
        "<div class='exampleblock'><div class='content'><div class='admonitionblock note'><table><tr><td class='icon'><i class='fa icon-note' title='Note'></i></td><td class='content'>\nText.\n</td></tr></table></div></div></div>")]
    public void Icons_reach_nested_blocks(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("[source,ruby,subs=\"+quotes\"]\n----\na < *b* -> c\n----",
        "<div class='listingblock'><div class='content'><pre class='highlight'><code class='language-ruby' data-lang='ruby'>a &lt; <strong>b</strong> -&gt; c</code></pre></div></div>")]
    [TestCase("[subs=\"normal\"]\n----\na < *b* -> c\n----",
        "<div class='listingblock'><div class='content'><pre>a &lt; <strong>b</strong> → c</pre></div></div>")]
    [TestCase(":v: x\n\n[subs=\"attributes\"]\n....\n{v} <b>\n....",
        "<div class='literalblock'><div class='content'><pre>x <b></pre></div></div>")]
    [TestCase(":v: x\n\n[subs=\"+attributes,+quotes\"]\n----\n{v} <b> *c* <1>\n----\n<1> Note.",
        "<div class='listingblock'><div class='content'><pre>x &lt;b&gt; <strong>c</strong> <b class='conum'>(1)</b></pre></div></div><div class='colist arabic'><ol><li><p>Note.</p></li></ol></div>")]
    [TestCase(":v: x\n\n[subs=\"attributes\"]\n++++\n{v} <b>\n++++",
        "x <b>")]
    public void Listing_takes_the_substitutions_of_its_subs_attribute(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    // ── Attribute lines ───────────────────────────────────────────────────────

    [TestCase("[,ruby]\nputs 1",
        "<div class='paragraph'><p>puts 1</p></div>")]
    [TestCase(":v: 2\n\n[,ruby,subs=attributes+]\n----\nputs {v} < 3\n----",
        "<div class='listingblock'><div class='content'><pre class='highlight'><code class='language-ruby' data-lang='ruby'>puts 2 &lt; 3</code></pre></div></div>")]
    [TestCase("[source,subs=\"+quotes\",ruby]\n----\n*puts* 1\n----",
        "<div class='listingblock'><div class='content'><pre class='highlight'><code><strong>puts</strong> 1</code></pre></div></div>")]
    [TestCase("[source,subs=normal]\n----\n*a* -> b\n----",
        "<div class='listingblock'><div class='content'><pre class='highlight'><code><strong>a</strong> → b</code></pre></div></div>")]
    [TestCase("[source#id.role,ruby]\n----\nputs 1\n----",
        "<div class='listingblock role' id='id'><div class='content'><pre class='highlight'><code class='language-ruby' data-lang='ruby'>puts 1</code></pre></div></div>")]
    [TestCase("[source]\nputs 1",
        "<div class='listingblock'><div class='content'><pre class='highlight'><code>puts 1</code></pre></div></div>")]
    [TestCase("[listing]\nputs 1",
        "<div class='listingblock'><div class='content'><pre>puts 1</pre></div></div>")]
    [TestCase("[sidebar#id.role]\nIn a sidebar.",
        "<div class='sidebarblock role' id='id'><div class='content'>\nIn a sidebar.\n</div></div>")]
    [TestCase("[quote#id.role, Author, Source]\nQuoted.",
        "<div class='quoteblock role' id='id'><blockquote>\nQuoted.\n</blockquote><div class='attribution'>\n— Author<br><cite>Source</cite></div></div>")]
    [TestCase("[.one]\n[.two#id]\nText.",
        "<div class='paragraph one two' id='id'><p>Text.</p></div>")]
    [TestCase("[role=\"one two\",id=id]\nText.",
        "<div class='paragraph one two' id='id'><p>Text.</p></div>")]
    [TestCase("Text\n[foo]\nmore.",
        "<div class='paragraph'><p>Text</p></div><div class='paragraph'><p>more.</p></div>")]
    [TestCase(":source-language: java\n\n[source]\n----\na\n----\n\n----\nb\n----",
        "<div class='listingblock'><div class='content'><pre class='highlight'><code class='language-java' data-lang='java'>a</code></pre></div></div><div class='listingblock'><div class='content'><pre class='highlight'><code class='language-java' data-lang='java'>b</code></pre></div></div>")]
    public void Attribute_line_above_a_block_is_read_as_asciidoctor_does(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    // ── Paragraphs and lists ──────────────────────────────────────────────────

    [TestCase(".Title\n\n----\ncode\n----",
        "<div class='listingblock'><div class='title'>Title</div><div class='content'><pre>code</pre></div></div>")]
    [TestCase("[NOTE]\n\nText.",
        "<div class='admonitionblock note'><table><tr><td class='icon'><div class='title'>Note</div></td><td class='content'>\nText.\n</td></tr></table></div>")]
    [TestCase("[#id.role]\n\n* one",
        "<div class='ulist role' id='id'><ul><li><p>one</p></li></ul></div>")]
    public void Blank_line_keeps_the_lines_above_a_block(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("> one\ntwo\n> three",
        "<div class='quoteblock'><blockquote><div class='paragraph'><p>one\ntwo\nthree</p></div></blockquote></div>")]
    [TestCase("> Quoted.\n> -- Author, Source",
        "<div class='quoteblock'><blockquote><div class='paragraph'><p>Quoted.</p></div></blockquote><div class='attribution'>\n— Author<br><cite>Source</cite></div></div>")]
    [TestCase("> * one\n> * two\n>\n> > nested",
        "<div class='quoteblock'><blockquote><div class='ulist'><ul><li><p>one</p></li><li><p>two</p></li></ul></div><div class='quoteblock'><blockquote><div class='paragraph'><p>nested</p></div></blockquote></div></blockquote></div>")]
    [TestCase("one\n\n---\n\ntwo\n\n***\n\n- - -\n\n* * *\n\n___",
        "<div class='paragraph'><p>one</p></div><hr><div class='paragraph'><p>two</p></div><hr><hr><hr><hr>")]
    [TestCase("'''\n<<<",
        "<hr><div style='page-break-after: always;'></div>")]
    public void Markdown_quote_and_breaks(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("* one\n== Not a section\n* two",
        "<div class='ulist'><ul><li><p>one\n== Not a section</p></li><li><p>two</p></li></ul></div>")]
    [TestCase("* one\n[.lead]\ntwo",
        "<div class='ulist'><ul><li><p>one\ntwo</p></li></ul></div>")]
    [TestCase("* one\n.Title\n* two",
        "<div class='ulist'><ul><li><p>one\n.Title</p></li><li><p>two</p></li></ul></div>")]
    [TestCase("* one\n// comment\n* two\n\n//-\n\n* three",
        "<div class='ulist'><ul><li><p>one</p></li><li><p>two</p></li></ul></div><div class='ulist'><ul><li><p>three</p></li></ul></div>")]
    [TestCase("* ",
        "<div class='paragraph'><p>*</p></div>")]
    [TestCase("* one\n\n== Section\n\n* two",
        "<div class='ulist'><ul><li><p>one</p></li></ul></div><div class='sect1'><h2 id='_section'>Section</h2><div class='sectionbody'><div class='ulist'><ul><li><p>two</p></li></ul></div></div></div>")]
    [TestCase(". one\n.. two\n... three\n.... four\n..... five\n. six",
        "<div class='olist arabic'><ol class='arabic'><li><p>one</p><div class='olist loweralpha'><ol class='loweralpha' type='a'><li><p>two</p><div class='olist lowerroman'><ol class='lowerroman' type='i'><li><p>three</p><div class='olist upperalpha'><ol class='upperalpha' type='A'><li><p>four</p><div class='olist upperroman'><ol class='upperroman' type='I'><li><p>five</p></li></ol></div></li></ol></div></li></ol></div></li></ol></div></li><li><p>six</p></li></ol></div>")]
    [TestCase("term:: one\ntwo\n\n  literal\n\nnext:: three",
        "<div class='dlist'><dl><dt class='hdlist1'>term</dt><dd><p>one\ntwo</p><div class='literalblock'><div class='content'><pre>literal</pre></div></div></dd><dt class='hdlist1'>next</dt><dd><p>three</p></dd></dl></div>")]
    public void Lines_right_below_an_item_join_its_text(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("|===\n|a |b\n\n|c |d",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><thead><tr><th class='tableblock halign-left valign-top'>a</th><th class='tableblock halign-left valign-top'>b</th></tr></thead><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>c</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>d</p></td></tr></tbody></table>")]
    public void Table_without_an_end_takes_the_rest(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("* one\n\n[square]\n* two",
        "<div class='ulist'><ul><li><p>one</p></li></ul></div><div class='ulist square'><ul class='square'><li><p>two</p></li></ul></div>")]
    [TestCase("[none.role#id]\n* one",
        "<div class='ulist none role' id='id'><ul class='none'><li><p>one</p></li></ul></div>")]
    [TestCase(":icons: font\n\n* [x] done\n* [ ] open",
        "<div class='ulist checklist'><ul class='checklist'><li><p><i class='fa fa-check-square-o'></i> done</p></li><li><p><i class='fa fa-square-o'></i> open</p></li></ul></div>")]
    [TestCase("term::\nother:: text",
        "<div class='dlist'><dl><dt class='hdlist1'>term</dt><dt class='hdlist1'>other</dt><dd><p>text</p></dd></dl></div>")]
    [TestCase("[glossary]\nterm:: text",
        "<div class='dlist glossary'><dl><dt>term</dt><dd><p>text</p></dd></dl></div>")]
    [TestCase("[#id.role]\nterm:: text",
        "<div class='dlist role' id='id'><dl><dt class='hdlist1'>term</dt><dd><p>text</p></dd></dl></div>")]
    [TestCase("[qanda#id.role]\nQuestion::\nSame question:: Answer\n+\nMore.",
        "<div class='qlist qanda role' id='id'><ol><li><p><em>Question</em></p><p><em>Same question</em></p><p>Answer</p><div class='paragraph'><p>More.</p></div></li></ol></div>")]
    [TestCase("[horizontal#id.role]\nterm::\nother:: text\n+\nMore.\nlast::",
        "<div class='hdlist role' id='id'><table><tr><td class='hdlist1'>\nterm\n<br>\nother\n</td><td class='hdlist2'><p>text</p><div class='paragraph'><p>More.</p></div></td></tr><tr><td class='hdlist1'>\nlast\n</td><td class='hdlist2'></td></tr></table></div>")]
    [TestCase("[horizontal]\na:: b",
        "<div class='hdlist'><table><tr><td class='hdlist1'>\na\n</td><td class='hdlist2'><p>b</p></td></tr></table></div>")]
    [TestCase("[upperroman]\n. one\n.. two",
        "<div class='olist upperroman'><ol class='upperroman' type='I'><li><p>one</p><div class='olist loweralpha'><ol class='loweralpha' type='a'><li><p>two</p></li></ol></div></li></ol></div>")]
    public void Lists_have_the_classes_and_parts_of_asciidoctor(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase(".The *title*\nText.",
        "<div class='paragraph'><div class='title'>The <strong>title</strong></div><p>Text.</p></div>")]
    [TestCase(".Title\n* one",
        "<div class='ulist'><div class='title'>Title</div><ul><li><p>one</p></li></ul></div>")]
    [TestCase(".Title\n[%hardbreaks]\n. one",
        "<div class='olist arabic'><div class='title'>Title</div><ol class='arabic'><li><p>one</p></li></ol></div>")]
    [TestCase(".Title\nterm:: text",
        "<div class='dlist'><div class='title'>Title</div><dl><dt class='hdlist1'>term</dt><dd><p>text</p></dd></dl></div>")]
    [TestCase(".Title\n[qanda]\nQuestion:: Answer",
        "<div class='qlist qanda'><div class='title'>Title</div><ol><li><p><em>Question</em></p><p>Answer</p></li></ol></div>")]
    [TestCase(".Title\n[horizontal]\nterm:: text",
        "<div class='hdlist'><div class='title'>Title</div><table><tr><td class='hdlist1'>\nterm\n</td><td class='hdlist2'><p>text</p></td></tr></table></div>")]
    [TestCase(".Title\n[abstract]\nText.",
        "<div class='quoteblock abstract'><div class='title'>Title</div><blockquote>\nText.\n</blockquote></div>")]
    [TestCase("* one\n+\n.Title\nAttached.",
        "<div class='ulist'><ul><li><p>one</p><div class='paragraph'><div class='title'>Title</div><p>Attached.</p></div></li></ul></div>")]
    public void Titles_on_paragraphs_and_lists(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    // ── Captions ──────────────────────────────────────────────────────────────

    [TestCase(":table-caption!:\n\n.Title\n|===\n|a\n|===",
        "<table class='tableblock frame-all grid-all stretch'><caption class='title'>Title</caption><colgroup><col style='width: 100%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td></tr></tbody></table>")]
    [TestCase(":figure-caption: Abb.\n\n.Title\nimage::a.png[A]\n\n.Next\nimage::b.png[B]",
        "<div class='imageblock'><div class='content'><img src='a.png' alt='A'></div><div class='title'>Abb. 1. Title</div></div><div class='imageblock'><div class='content'><img src='b.png' alt='B'></div><div class='title'>Abb. 2. Next</div></div>")]
    [TestCase(":example-caption!:\n\n.Title\n====\nText.\n====",
        "<div class='exampleblock'><div class='title'>Title</div><div class='content'><div class='paragraph'><p>Text.</p></div></div></div>")]
    [TestCase("[caption=\"Plate A. \"]\n.Title\n|===\n|a\n|===\n\n.Next\n|===\n|b\n|===",
        "<table class='tableblock frame-all grid-all stretch'><caption class='title'>Plate A. Title</caption><colgroup><col style='width: 100%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td></tr></tbody></table><table class='tableblock frame-all grid-all stretch'><caption class='title'>Table 1. Next</caption><colgroup><col style='width: 100%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>b</p></td></tr></tbody></table>")]
    [TestCase(":caption: Exhibit:{sp}\n\n.Title\n====\nText.\n====",
        "<div class='exampleblock'><div class='title'>Exhibit: Title</div><div class='content'><div class='paragraph'><p>Text.</p></div></div></div>")]
    [TestCase(":listing-caption: Listing\n\n.One\n----\na\n----\n\n.Two\n[source,ruby]\n----\nb\n----\n\n.Three\n....\nc\n....",
        "<div class='listingblock'><div class='title'>Listing 1. One</div><div class='content'><pre>a</pre></div></div><div class='listingblock'><div class='title'>Listing 2. Two</div><div class='content'><pre class='highlight'><code class='language-ruby' data-lang='ruby'>b</code></pre></div></div><div class='literalblock'><div class='title'>Three</div><div class='content'><pre>c</pre></div></div>")]
    [TestCase("[NOTE,caption=Take care]\nText.",
        "<div class='admonitionblock note'><table><tr><td class='icon'><div class='title'>Take care</div></td><td class='content'>\nText.\n</td></tr></table></div>")]
    [TestCase("[NOTE]\n.Title\n====\nText.\n====\n\n====\n.Title\n=====\nText.\n=====\n====",
        "<div class='admonitionblock note'><table><tr><td class='icon'><div class='title'>Note</div></td><td class='content'><div class='title'>Title</div><div class='paragraph'><p>Text.</p></div></td></tr></table></div><div class='exampleblock'><div class='content'><div class='exampleblock'><div class='title'>Example 1. Title</div><div class='content'><div class='paragraph'><p>Text.</p></div></div></div></div></div>")]
    public void Captions_follow_the_document_and_the_block(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase(".More\n[%collapsible%open]\n====\nText.\n====",
        "<details open><summary class='title'>More</summary><div class='content'><div class='paragraph'><p>Text.</p></div></div></details>")]
    public void Collapsible_block_can_stand_open(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    // ── Callouts ──────────────────────────────────────────────────────────────

    [TestCase("----\na <1>\nb <2>\n----\n<1> One\n+\nMore.\n<2> Two",
        "<div class='listingblock'><div class='content'><pre>a <b class='conum'>(1)</b>\nb <b class='conum'>(2)</b></pre></div></div><div class='colist arabic'><ol><li><p>One</p><div class='paragraph'><p>More.</p></div></li><li><p>Two</p></li></ol></div>")]
    [TestCase("<1> One\n<2> Two",
        "<div class='colist arabic'><ol><li><p>One</p></li><li><p>Two</p></li></ol></div>")]
    [TestCase(":icons: font\n\n----\na <1>\n----\n<1> One",
        "<div class='listingblock'><div class='content'><pre>a <i class='conum' data-value='1'></i><b>(1)</b></pre></div></div><div class='colist arabic'><table><tr><td><i class='conum' data-value='1'></i><b>1</b></td><td>One</td></tr></table></div>")]
    [TestCase("----\na <1>\n----\n\nText between.\n\n.Title\n[#id.role]\n<.> One\n<.> Two",
        "<div class='listingblock'><div class='content'><pre>a <b class='conum'>(1)</b></pre></div></div><div class='paragraph'><p>Text between.</p></div><div class='colist arabic role' id='id'><div class='title'>Title</div><ol><li><p>One</p></li><li><p>Two</p></li></ol></div>")]
    [TestCase("----\na <1> <2>\nb <1>\n----\n<1> One\n<2> Two",
        "<div class='listingblock'><div class='content'><pre>a <b class='conum'>(1)</b> <b class='conum'>(2)</b>\nb <b class='conum'>(1)</b></pre></div></div><div class='colist arabic'><ol><li><p>One</p></li><li><p>Two</p></li></ol></div>")]
    public void Callout_list_keeps_its_blocks_and_attributes(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    // ── Contents ──────────────────────────────────────────────────────────────

    [TestCase(":toc: macro\n\n== One\n\ntoc::[]\n\n== Two",
        "<div class='sect1'><h2 id='_one'>One</h2><div class='sectionbody'><div class='toc' id='toc'><div class='title' id='toctitle'>Table of Contents</div><ul class='sectlevel1'><li><a href='#_one'>One</a></li><li><a href='#_two'>Two</a></li></ul></div></div></div><div class='sect1'><h2 id='_two'>Two</h2><div class='sectionbody'></div></div>")]
    [TestCase(":toc: macro\n\n== One",
        "<div class='sect1'><h2 id='_one'>One</h2><div class='sectionbody'></div></div>")]
    [TestCase("== One\n\ntoc::[]",
        "<div class='sect1'><h2 id='_one'>One</h2><div class='sectionbody'><!-- toc disabled --></div></div>")]
    [TestCase(":toc:\n:toc-placement: macro\n\n== One\n\ntoc::[]",
        "<div class='sect1'><h2 id='_one'>One</h2><div class='sectionbody'><div class='toc' id='toc'><div class='title' id='toctitle'>Table of Contents</div><ul class='sectlevel1'><li><a href='#_one'>One</a></li></ul></div></div></div>")]
    [TestCase(":toc:\n:toc-placement!:\n\n== One\n\ntoc::[]",
        "<div class='sect1'><h2 id='_one'>One</h2><div class='sectionbody'><div class='toc' id='toc'><div class='title' id='toctitle'>Table of Contents</div><ul class='sectlevel1'><li><a href='#_one'>One</a></li></ul></div></div></div>")]
    [TestCase(":toc:\n\n[#one]\n== *One* https://example.org[link]\n\n[#two]\n=== Two `code`",
        "<div class='toc' id='toc'><div id='toctitle'>Table of Contents</div><ul class='sectlevel1'><li><a href='#one'><strong>One</strong> link</a><ul class='sectlevel2'><li><a href='#two'>Two <code>code</code></a></li></ul></li></ul></div><div class='sect1'><h2 id='one'><strong>One</strong> <a href='https://example.org'>link</a></h2><div class='sectionbody'><div class='sect2'><h3 id='two'>Two <code>code</code></h3></div></div></div>")]
    [TestCase(":toc: macro\n\n[#contents.role]\ntoc::[]\n\n== One",
        "<div class='role' id='contents'><div class='title' id='contentstitle'>Table of Contents</div><ul class='sectlevel1'><li><a href='#_one'>One</a></li></ul></div><div class='sect1'><h2 id='_one'>One</h2><div class='sectionbody'></div></div>")]
    public void Contents_stand_where_the_document_says(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    // ── Preamble ──────────────────────────────────────────────────────────────

    [TestCase("= Title\n\nPreamble.\n\n== One",
        "<div id='preamble'><div class='sectionbody'><div class='paragraph'><p>Preamble.</p></div></div></div><div class='sect1'><h2 id='_one'>One</h2><div class='sectionbody'></div></div>")]
    [TestCase("= Title\n\nOnly text.",
        "<div class='paragraph'><p>Only text.</p></div>")]
    [TestCase("Text without a title.\n\n== One",
        "<div class='paragraph'><p>Text without a title.</p></div><div class='sect1'><h2 id='_one'>One</h2><div class='sectionbody'></div></div>")]
    [TestCase("= Title\n:doctype: book\n\nText.",
        "<div id='preamble'><div class='sectionbody'><div class='paragraph'><p>Text.</p></div></div></div>")]
    [TestCase("= Title\n:toc:\n\nPreamble.\n\n== One",
        "<div class='toc' id='toc'><div id='toctitle'>Table of Contents</div><ul class='sectlevel1'><li><a href='#_one'>One</a></li></ul></div><div id='preamble'><div class='sectionbody'><div class='paragraph'><p>Preamble.</p></div></div></div><div class='sect1'><h2 id='_one'>One</h2><div class='sectionbody'></div></div>")]
    [TestCase("= Title\n:toc: preamble\n\nPreamble.\n\n== One",
        "<div id='preamble'><div class='sectionbody'><div class='paragraph'><p>Preamble.</p></div></div><div class='toc' id='toc'><div id='toctitle'>Table of Contents</div><ul class='sectlevel1'><li><a href='#_one'>One</a></li></ul></div></div><div class='sect1'><h2 id='_one'>One</h2><div class='sectionbody'></div></div>")]
    public void Preamble_has_its_div(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    // ── Section ids ───────────────────────────────────────────────────────────

    [TestCase("== A.b-c d_e",
        "<div class='sect1'><h2 id='_a_b_c_d_e'>A.b-c d_e</h2><div class='sectionbody'></div></div>")]
    [TestCase("== What's `new` in *2.0*?",
        "<div class='sect1'><h2 id='_whats_new_in_2_0'>What’s <code>new</code> in <strong>2.0</strong>?</h2><div class='sectionbody'></div></div>")]
    [TestCase("== C++ & C# / (F#)",
        "<div class='sect1'><h2 id='_c_c_f'>C++ &amp; C# / (F#)</h2><div class='sectionbody'></div></div>")]
    [TestCase("== Über Größe: 100 %",
        "<div class='sect1'><h2 id='_über_größe_100'>Über Größe: 100 %</h2><div class='sectionbody'></div></div>")]
    [TestCase(":idprefix:\n:idseparator: -\n\n== The {empty}End -- really",
        "<div class='sect1'><h2 id='the-endreally'>The End — really</h2><div class='sectionbody'></div></div>")]
    [TestCase(":idprefix: sec.\n\n== A -> B",
        "<div class='sect1'><h2 id='sec_a_b'>A → B</h2><div class='sectionbody'></div></div>")]
    [TestCase(":!sectids:\n\n== One",
        "<div class='sect1'><h2>One</h2><div class='sectionbody'></div></div>")]
    [TestCase("== One\n\n== One\n\n== One 2",
        "<div class='sect1'><h2 id='_one'>One</h2><div class='sectionbody'></div></div><div class='sect1'><h2 id='_one_2'>One</h2><div class='sectionbody'></div></div><div class='sect1'><h2 id='_one_2_2'>One 2</h2><div class='sectionbody'></div></div>")]
    [TestCase("== A https://example.org[link] and <<x,label>>\n\n=== &amp; more",
        "<div class='sect1'><h2 id='_a_link_and_label'>A <a href='https://example.org'>link</a> and <a href='#x'>label</a></h2><div class='sectionbody'><div class='sect2'><h3 id='_more'>&amp; more</h3></div></div></div>")]
    [TestCase("== 日本語 テスト",
        "<div class='sect1'><h2 id='_日本語_テスト'>日本語 テスト</h2><div class='sectionbody'></div></div>")]
    [TestCase("[discrete]\n== Heading One",
        "<h2 class='discrete' id='_heading_one'>Heading One</h2>")]
    [TestCase("== version 1.0.0-beta.1",
        "<div class='sect1'><h2 id='_version_1_0_0_beta_1'>version 1.0.0-beta.1</h2><div class='sectionbody'></div></div>")]
    public void Section_ids_are_made_as_in_asciidoctor(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("C{pp} and {cpp}.",
        "<div class='paragraph'><p>C++ and C++.</p></div>")]
    public void Predefined_attributes_have_their_value(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    // ── Inline ────────────────────────────────────────────────────────────────

    [TestCase("\\(C) \\(R) \\(TM) a\\...b \\-> \\=> \\<- \\<= a \\-- b, a\\--b, a\\'b, x\\`'y \\&copy; \\\\...",
        "<div class='paragraph'><p>(C) (R) (TM) a...b -&gt; =&gt; &lt;- &lt;= a -- b, a--b, a'b, x`'y &amp;copy; \\...</p></div>")]
    [TestCase("(C) (R) (TM) a...b -> => <- <= a -- b, a--b, a'b, x`'y",
        "<div class='paragraph'><p>© ® ™ a…​b → ⇒ ← ⇐ a — b, a—​b, a’b, x’y</p></div>")]
    [TestCase("https://example.org/v1\\...v2[changes] link:v1\\...v2[] https://example.org/a\\--b",
        "<div class='paragraph'><p><a href='https://example.org/v1...v2'>changes</a> <a href='v1...v2' class='bare'>v1...v2</a> <a href='https://example.org/a--b' class='bare'>https://example.org/a--b</a></p></div>")]
    public void A_backslash_keeps_a_replacement_as_written(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("one --\ntwo, three --- four, a_--_b, 90's, &#9731;",
        "<div class='paragraph'><p>one — two, three --- four, a_—​_b, 90’s, ☃</p></div>")]
    [TestCase("-- *one* -- two --*three*-- four --",
        "<div class='paragraph'><p> — <strong>one</strong> — two --<strong>three</strong>-- four — </p></div>")]
    public void Dashes_apostrophes_and_character_references_are_replaced(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("[#id.role]*x* [#only]#mark# [big]#large# [.a.b]_em_ [x,y]`code` [.a,b]#z# [ .a ]#z# [#i]`c`",
        "<div class='paragraph'><p><strong class='role' id='id'>x</strong> <span id='only'>mark</span> <span class='big'>large</span> <em class='a b'>em</em> <code class='x'>code</code> <span class='a'>z</span> <span class='a'>z</span> <code id='i'>c</code></p></div>")]
    [TestCase("a[big]#large# b[big]##large##s c:[big]#large# [.r.s#i]_x_ [.r]#a.b# d#",
        "<div class='paragraph'><p>a[big]<mark>large</mark> b<span class='big'>large</span>s c:[big]<mark>large</mark> <em class='r s' id='i'>x</em> <span class='r'>a.b</span> d#</p></div>")]
    [TestCase("[.r]\"`quoted`\" and [.r]'`q`' x",
        "<div class='paragraph'><p><span class='r'>“quoted”</span> and <span class='r'>‘q’</span> x</p></div>")]
    public void Attributes_before_a_mark_set_the_id_and_the_roles(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("note:*a* a;*a* }*a* >*a* <*a* &*a* &#a# \"`_a_ *b*`\" '`a \"`b`\" c`'",
        "<div class='paragraph'><p>note:*a* a;*a* }*a* &gt;*a* &lt;*a* &amp;*a* &amp;#a# “_a_ <strong>b</strong>” ‘a “b” c’</p></div>")]
    [TestCase("`a`\" and \"`a and `a`b and '`a, _a *b*_ and _#a#_ and #a_b#",
        "<div class='paragraph'><p>`a`' and '`a and `a`b and '`a, <em>a *b*</em> and <em><mark>a</mark></em> and <mark>a_b</mark></p></div>")]
    [TestCase("x^2^ and x^a b^ and H~2~O and H~a b~ and ***a*** and *a* b*",
        "<div class='paragraph'><p>x<sup>2</sup> and x^a b^ and H<sub>2</sub>O and H~a b~ and <strong><strong>a</strong></strong> and <strong>a</strong> b*</p></div>")]
    public void A_single_mark_stands_free(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("\\*x* \\**x** \\\\**x** a\\**x** \\[.r]*x* \\\\*x* \\* a \\_x_ \\__x__ \\`x` \\``x`` \\#x# \\##x## \\^x^ \\~x~ \\\"`x`\" \\*a _b_* c",
        "<div class='paragraph'><p>*x* <strong>*x</strong>* **x** a*<strong>x</strong>* [.r]<strong>x</strong> \\*x* \\* a _x_ <em>_x_</em> `x` <code>`x`</code> #x# <mark>#x</mark># ^x^ ~x~ '`x`' *a <em>b</em>* c</p></div>")]
    public void A_backslash_keeps_a_mark_as_written(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase(":experimental:\n\n*kbd:[F1]* and _btn:[OK]_",
        "<div class='paragraph'><p><strong><kbd>F1</kbd></strong> and <em><b class='button'>OK</b></em></p></div>")]
    public void A_macro_in_a_formatted_text_knows_the_document(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase(":foo: bar\n\n+{foo}+ `+{foo}+` pass:[{foo}] pass:a[{foo}] +++{foo}+++ ++{foo}++ `pass:[{foo}]` {foo} stem:[{foo}]",
        "<div class='paragraph'><p>{foo} <code>{foo}</code> {foo} bar {foo} {foo} <code>{foo}</code> bar \\${foo}\\$</p></div>")]
    [TestCase("+<u>&amp;</u>+ and pass:[<u>x</u>] and pass:c[<u>x</u>] and pass:q[<u>*x*</u>] and pass:c,q[<u>*x*</u>] and pass:r[(C) -- <] and pass:m[link:a[b\\]]",
        "<div class='paragraph'><p>&lt;u&gt;&amp;amp;&lt;/u&gt; and <u>x</u> and &lt;u&gt;x&lt;/u&gt; and <u><strong>x</strong></u> and &lt;u&gt;*x*&lt;/u&gt; and © — < and <a href='a'>b</a></p></div>")]
    [TestCase("$$<u>*x*</u>$$ and a++*b*++c and [.r]##+a+## and [.r]+*a*+ and [#i]++*b*++ and +a b+ and a +b and _+a_b+_",
        "<div class='paragraph'><p>&lt;u&gt;*x*&lt;/u&gt; and a*b*c and <span class='r'>a</span> and <span class='r'>*a*</span> and <span id='i'>*b*</span> and a b and a +b and <em>+a_b+</em></p></div>")]
    [TestCase("\\+x+ \\++x++ \\+++<x>+++ \\pass:[<x>] \\[.r]+*x*+ +a ++*b*++ c+ link:++https://example.org/a__b__c++[+*x*+]",
        "<div class='paragraph'><p>+x+ +x+ +&lt;x&gt;+ pass:[&lt;x&gt;] [.r]*x* a *b* c <a href='https://example.org/a__b__c'>*x*</a></p></div>")]
    [TestCase("1+1 and a+b+c and + a + and (+*a*+) and \"+*a*+\" and x:+*a*+",
        "<div class='paragraph'><p>1+1 and a+b+c and + a + and (*a*) and '*a*' and x:+<strong>a</strong>+</p></div>")]
    public void Passthroughs_are_taken_out_first(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase(":star: *x* `y` +z+\n:pass: pass:q[<u>*y*</u>]\n:lt: <u>&</u>\n:url: https://example.org/_a_b_/\n:s: #\n\n{star} {pass} {lt} {url} {s}a{s} *{star}*",
        "<div class='paragraph'><p>*x* `y` +z+ <u><strong>y</strong></u> &lt;u&gt;&amp;&lt;/u&gt; <a href='https://example.org/_a_b_/' class='bare'>https://example.org/_a_b_/</a> #a# <strong>*x* `y` +z+</strong></p></div>")]
    [TestCase(":foo: bar\n\n{empty}*b* and *b*{foo} and {foo}*b* and _b_{empty}c",
        "<div class='paragraph'><p>*b* and <strong>b</strong>bar and bar*b* and <em>b</em>c</p></div>")]
    public void An_attribute_value_has_no_formatting_marks(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("[subs=quotes]\n<u>*x*</u> &amp; <b>\n\n[subs=\"attributes,quotes\"]\n++++\n<u>*x*</u> &copy; _y_\n++++",
        "<div class='paragraph'><p><u><strong>x</strong></u> &amp; <b></p></div><u><strong>x</strong></u> &copy; <em>y</em>")]
    public void Markup_stays_markup_without_special_characters(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("\\link:a[b] \\image:a.png[b] \\xref:a[b] \\icon:a[] \\footnote:[x] \\mailto:a@b.c[x] \\anchor:x[]",
        "<div class='paragraph'><p>link:a[b] image:a.png[b] xref:a[b] icon:a[] footnote:[x] mailto:a@b.c[x] anchor:x[]</p></div>")]
    [TestCase("\\[[id]] \\stem:[x] \\indexterm:[x] \\indexterm2:[x] \\((x)) \\(((x))) \\joe@example.org \\<<a>>",
        "<div class='paragraph'><p>[[id]] stem:[x] indexterm:[x] indexterm2:[x] ((x)) (x) joe@example.org &lt;&lt;a&gt;&gt;</p></div>")]
    [TestCase(":experimental:\n\n\\kbd:[F1] \\btn:[x] \\menu:F[x]",
        "<div class='paragraph'><p>kbd:[F1] btn:[x] menu:F[x]</p></div>")]
    [TestCase("\\https://a.example[c] \\irc://a.example \\<https://a.example> \\link:x y",
        "<div class='paragraph'><p>https://a.example[c] irc://a.example &lt;https://a.example&gt; \\link:x y</p></div>")]
    public void A_backslash_keeps_a_macro_as_text(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("link:LICENSE[] link:LICENSE[LICENSE] link:a[role=x] https://example.org[role=q]",
        "<div class='paragraph'><p><a href='LICENSE' class='bare'>LICENSE</a> <a href='LICENSE'>LICENSE</a> <a href='a' class='bare x'>a</a> <a href='https://example.org' class='bare q'>https://example.org</a></p></div>")]
    [TestCase("link:a[b,role=x] link:a[b, window=_blank] link:a[\"b, c\",role=\"x y\"] link:a[a,b] link:a[a.b,role=c]",
        "<div class='paragraph'><p><a href='a' class='x'>b</a> <a href='a' target='_blank' rel='noopener'>b</a> <a href='a' class='x y'>b, c</a> <a href='a'>a,b</a> <a href='a' class='c'>a.b</a></p></div>")]
    [TestCase("https://example.org[a,role=x] https://example.org[a=b] link:a[x^] link:a[t^,role=z] link:a[t,id=i,title=T]",
        "<div class='paragraph'><p><a href='https://example.org' class='x'>a</a> <a href='https://example.org' class='bare'>https://example.org</a> <a href='a' target='_blank' rel='noopener'>x</a> <a href='a' class='z' target='_blank' rel='noopener'>t</a> <a href='a' id='i' title='T'>t</a></p></div>")]
    [TestCase("link:a[t,window=_blank,opts=nofollow] link:a[t,window=w,opts=noopener] link:a[t,opts=nofollow]",
        "<div class='paragraph'><p><a href='a' target='_blank' rel='nofollow noopener'>t</a> <a href='a' target='w' rel='noopener'>t</a> <a href='a' rel='nofollow'>t</a></p></div>")]
    [TestCase(":hide-uri-scheme:\n\nlink:https://example.org[] https://example.org[role=q] mailto:a@example.org[Joe,Hi there,Text]",
        "<div class='paragraph'><p><a href='https://example.org' class='bare'>example.org</a> <a href='https://example.org' class='bare q'>example.org</a> <a href='mailto:a@example.org?subject=Hi%20there&amp;body=Text'>Joe</a></p></div>")]
    public void A_link_reads_its_attributes(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("ftp://a.example/c irc://b.example/#x file:///a https://a.example?x=1&y=2",
        "<div class='paragraph'><p><a href='ftp://a.example/c' class='bare'>ftp://a.example/c</a> <a href='irc://b.example/#x' class='bare'>irc://b.example/#x</a> <a href='file:///a' class='bare'>file:///a</a> <a href='https://a.example?x=1&amp;y=2' class='bare'>https://a.example?x=1&amp;y=2</a></p></div>")]
    [TestCase("<https://a.example/x> https://a.example/c) (https://a.example/c) https://a.example/c; (https://a.example/c); x (https://a.example/c):",
        "<div class='paragraph'><p><a href='https://a.example/x' class='bare'>https://a.example/x</a> <a href='https://a.example/c' class='bare'>https://a.example/c</a>) (<a href='https://a.example/c' class='bare'>https://a.example/c</a>) <a href='https://a.example/c' class='bare'>https://a.example/c</a>; (<a href='https://a.example/c' class='bare'>https://a.example/c</a>); x (<a href='https://a.example/c' class='bare'>https://a.example/c</a>):</p></div>")]
    [TestCase("\"https://a.example\" 'https://a.example' |https://a.example| xhttps://a.example [https://a.example] \"https://a.example[x]\"",
        "<div class='paragraph'><p>'https://a.example' 'https://a.example' |https://a.example| xhttps://a.example [<a href='https://a.example' class='bare'>https://a.example</a>] '<a href='https://a.example'>x</a>'</p></div>")]
    [TestCase("joe@example.org, x:joe@example.org /joe@example.org joe@example joe@example.c joe@a.example.museum_ j.o+e@example.org.",
        "<div class='paragraph'><p><a href='mailto:joe@example.org'>joe@example.org</a>, x:joe@example.org /joe@example.org joe@example joe@example.c joe@a.example.museum_ <a href='mailto:j.o+e@example.org'>j.o+e@example.org</a>.</p></div>")]
    public void An_address_becomes_a_link(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("if [[ -f x ]] && [[ $a ]] then a << b >> c [[1]] <<!x>>",
        "<div class='paragraph'><p>if [[ -f x ]] &amp;&amp; [[ $a ]] then a &lt;&lt; b &gt;&gt; c [[1]] &lt;&lt;!x&gt;&gt;</p></div>")]
    [TestCase("((a)) (((b, c))) ((a))) (((a)) \\((a))) x (((d)))) (((e)",
        "<div class='paragraph'><p>a  a) (a ((a))) x  (((e)</p></div>")]
    public void Double_brackets_and_angles_in_text(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("[[i]]\nimage::a.png[Alt]\n\n[[t]]\n.Table *one*\n|===\n|[[c,Cell]]a\n|===\n\n[[l]]\n.List\n* [[li,Item]]a\n\n<<i>> <<t>> <<c>> <<l>> <<li>>",
        "<div class='imageblock' id='i'><div class='content'><img src='a.png' alt='Alt'></div></div><table class='tableblock frame-all grid-all stretch' id='t'><caption class='title'>Table 1. Table <strong>one</strong></caption><colgroup><col style='width: 100%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'><a id='c'></a>a</p></td></tr></tbody></table><div class='ulist' id='l'><div class='title'>List</div><ul><li><p><a id='li'></a>a</p></li></ul></div><div class='paragraph'><p><a href='#i'>[i]</a> <a href='#t'>Table <strong>one</strong></a> <a href='#c'>Cell</a> <a href='#l'>List</a> <a href='#li'>Item</a></p></div>")]
    [TestCase("[[p]]\n.Paragraph\nText\n\n[[q,Text *x* it's]]\nText\n\n[#r,reftext=\"R -- r\"]\n.Title\n----\na\n----\n\n<<p>> <<q>> <<r>> <<R -- r>> <<Text *x* it's>> <<Title>> <<Paragraph>> <<paragraph>>",
        "<div class='paragraph' id='p'><div class='title'>Paragraph</div><p>Text</p></div><div class='paragraph' id='q'><p>Text</p></div><div class='listingblock' id='r'><div class='title'>Title</div><div class='content'><pre>a</pre></div></div><div class='paragraph'><p><a href='#p'>Paragraph</a> <a href='#q'>Text <strong>x</strong> it’s</a> <a href='#r'>R — r</a> <a href='#r'>R — r</a> <a href='#q'>Text <strong>x</strong> it’s</a> <a href='#Title'>[Title]</a> <a href='#p'>Paragraph</a> <a href='#paragraph'>[paragraph]</a></p></div>")]
    [TestCase("Text *[[v,V]]a* and `[[w,W]]x`\n\n[[k]]term:: def\n\n<<v>> <<w>> <<k>>",
        "<div class='paragraph'><p>Text <strong><a id='v'></a>a</strong> and <code><a id='w'></a>x</code></p></div><div class='dlist'><dl><dt class='hdlist1'><a id='k'></a>term</dt><dd><p>def</p></dd></dl></div><div class='paragraph'><p><a href='#v'>V</a> <a href='#w'>W</a> <a href='#k'>term</a></p></div>")]
    [TestCase("== One *two* `three`\n\n[#s]\n=== See <<_one_two_three>>\n\n<<_one_two_three>> <<One *two* `three`>> <<s>>",
        "<div class='sect1'><h2 id='_one_two_three'>One <strong>two</strong> <code>three</code></h2><div class='sectionbody'><div class='sect2'><h3 id='s'>See <a href='#_one_two_three'>One <strong>two</strong> <code>three</code></a></h3><div class='paragraph'><p><a href='#_one_two_three'>One <strong>two</strong> <code>three</code></a> <a href='#_one_two_three'>One <strong>two</strong> <code>three</code></a> <a href='#s'>See One <strong>two</strong> <code>three</code></a></p></div></div></div></div>")]
    [TestCase(":sectnums:\n:xrefstyle: full\n\n== One *two*\n\n<<_one_two>>",
        "<div class='sect1'><h2 id='_one_two'>1. One <strong>two</strong></h2><div class='sectionbody'><div class='paragraph'><p><a href='#_one_two'>Section 1, “One <strong>two</strong>”</a></p></div></div></div>")]
    public void A_reference_shows_the_text_of_its_target(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("[[here]]\n== Here\n\nxref:here[] xref:here[text] xref:#here[] <<#here>> <<#here,text>> <<here,>> xref:nope[] <<nope>>",
        "<div class='sect1'><h2 id='here'>Here</h2><div class='sectionbody'><div class='paragraph'><p><a href='#here'>Here</a> <a href='#here'>text</a> <a href='#here'>Here</a> <a href='#here'>Here</a> <a href='#here'>text</a> <a href='#here'>Here</a> <a href='#nope'>[nope]</a> <a href='#nope'>[nope]</a></p></div></div></div>")]
    [TestCase("xref:other.adoc[] xref:other.adoc#sec[] xref:other#sec[] xref:other#[] xref:a/b.html[] xref:other.pdf[x] xref:my page.adoc[x]",
        "<div class='paragraph'><p><a href='other.html'>other.html</a> <a href='other.html#sec'>other.html</a> <a href='other.html#sec'>other.html</a> <a href='other.html'>other.html</a> <a href='a/b.html'>a/b.html</a> <a href='other.pdf'>x</a> <a href='my page.html'>x</a></p></div>")]
    [TestCase("<<other.adoc#sec>> <<other#>> <<other#sec>> <<other#sec,it's *b*>>",
        "<div class='paragraph'><p><a href='other.html#sec'>other.html</a> <a href='other.html'>other.html</a> <a href='other.html#sec'>other.html</a> <a href='other.html#sec'>it’s <strong>b</strong></a></p></div>")]
    [TestCase("xref:other.adoc[a,role=x,window=_blank] xref:other.adoc[\"a, b\",role=x] xref:other.adoc[role=x]",
        "<div class='paragraph'><p><a href='other.html' class='x' target='_blank' rel='noopener'>a</a> <a href='other.html' class='x'>a, b</a> <a href='other.html' class='x'>other.html</a></p></div>")]
    [TestCase(":relfileprefix: ../\n:relfilesuffix: /\n\nxref:other.adoc[] xref:other.adoc#sec[x]",
        "<div class='paragraph'><p><a href='../other/'>../other/</a> <a href='../other/#sec'>x</a></p></div>")]
    public void A_reference_can_be_an_id_or_a_path(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("|===\n|a |b\n|c\n|d |e\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>b</p></td></tr><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>c</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>d</p></td></tr></tbody></table>")]
    [TestCase("|===\ntext |b\n|c\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>text</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>b</p></td></tr></tbody></table>")]
    [TestCase("|===\n|a\nmore\n\n|c\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 100%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a\nmore</p></td></tr><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>c</p></td></tr></tbody></table>")]
    [TestCase("[%noheader]\n|===\n|a |b\n\n|c |d\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>b</p></td></tr><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>c</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>d</p></td></tr></tbody></table>")]
    [TestCase("|===\n3*|a\n2*^s|b |c\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 33.3333%;'><col style='width: 33.3333%;'><col style='width: 33.3334%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td></tr><tr><td class='tableblock halign-center valign-top'><p class='tableblock'><strong>b</strong></p></td><td class='tableblock halign-center valign-top'><p class='tableblock'><strong>b</strong></p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>c</p></td></tr></tbody></table>")]
    [TestCase("[cols=2]\n|===\n|a|b|\n3+|c\n|d|e\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>b</p></td></tr><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>d</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>e</p></td></tr></tbody></table>")]
    [TestCase("[cols=\">1,<1,^1e\"]\n|===\n.2+|a |b |c\n|d |e\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 33.3333%;'><col style='width: 33.3333%;'><col style='width: 33.3334%;'></colgroup><tbody><tr><td class='tableblock halign-right valign-top' rowspan='2'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>b</p></td><td class='tableblock halign-center valign-top'><p class='tableblock'><em>c</em></p></td></tr><tr><td class='tableblock halign-right valign-top'><p class='tableblock'>d</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>e</p></td></tr></tbody></table>")]
    public void Table_rows_are_read_across_lines(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("[separator=;]\n|===\n;a ;b\n;c;d\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>b</p></td></tr><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>c</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>d</p></td></tr></tbody></table>")]
    [TestCase(",===\na,\"b, \"\"c\"\" \"\n\n\"d\ne\", f\n,===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><thead><tr><th class='tableblock halign-left valign-top'>a</th><th class='tableblock halign-left valign-top'>b, 'c'</th></tr></thead><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>d\ne</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>f</p></td></tr></tbody></table>")]
    [TestCase(":===\na:b\\:c\nd:e\n:===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>b:c</p></td></tr><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>d</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>e</p></td></tr></tbody></table>")]
    [TestCase("[format=dsv,separator=;]\n|===\na;b\nc;d\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>b</p></td></tr><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>c</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>d</p></td></tr></tbody></table>")]
    [TestCase("[format=csv,separator=;]\n|===\na;b\nc;\"d;e\"\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>b</p></td></tr><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>c</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>d;e</p></td></tr></tbody></table>")]
    public void Table_formats_share_their_rules(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase(":table-frame: none\n:table-grid: cols\n\n|===\n|a |b\n|===",
        "<table class='tableblock frame-none grid-cols stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>b</p></td></tr></tbody></table>")]
    public void Table_attributes_of_the_document_count(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("[cols=\"1a,1m\"]\n|===\n|* a |b\n\nm|c |*d*\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><thead><tr><th class='tableblock halign-left valign-top'>* a</th><th class='tableblock halign-left valign-top'>b</th></tr></thead><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'><code>c</code></p></td><td class='tableblock halign-left valign-top'><p class='tableblock'><code><strong>d</strong></code></p></td></tr></tbody></table>")]
    [TestCase("[%header,cols=\"1h,1\"]\n|===\ns|a |*b*\ns|c |d\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><thead><tr><th class='tableblock halign-left valign-top'>a</th><th class='tableblock halign-left valign-top'><strong>b</strong></th></tr></thead><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'><strong>c</strong></p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>d</p></td></tr></tbody></table>")]
    public void Table_header_has_no_cell_styles(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("[cols=\"1m,1a,1l,1h\"]\n|===\n|a\nb\n\n*c*\n\n\n\nd\n|* x\n\ny\n|\n  lit *x*\n|h\n\ni\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 25%;'><col style='width: 25%;'><col style='width: 25%;'><col style='width: 25%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'><code>a\nb</code></p><p class='tableblock'><code><strong>c</strong></code></p><p class='tableblock'><code>d</code></p></td><td class='tableblock halign-left valign-top'><div class='content'><div class='ulist'><ul><li><p>x</p></li></ul></div><div class='paragraph'><p>y</p></div></div></td><td class='tableblock halign-left valign-top'><div class='literal'><pre>  lit *x*</pre></div></td><th class='tableblock halign-left valign-top'><p class='tableblock'>h</p><p class='tableblock'>i</p></th></tr></tbody></table>")]
    [TestCase("[cols=\"1a,1l,1\"]\n|===\n| | |\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 33.3333%;'><col style='width: 33.3333%;'><col style='width: 33.3334%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><div class='content'></div></td><td class='tableblock halign-left valign-top'><div class='literal'><pre></pre></div></td><td class='tableblock halign-left valign-top'></td></tr></tbody></table>")]
    public void A_cell_has_the_markup_of_its_style(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("[width=\"75%\",cols=\"1,~,2\"]\n|===\n|a |b |c\n|===",
        "<table class='tableblock frame-all grid-all' style='width: 75%;'><colgroup><col style='width: 1%;'><col><col style='width: 2%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>b</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>c</p></td></tr></tbody></table>")]
    [TestCase("[%autowidth,width=30,role=r,float=left,stripes=even,frame=topbot,grid=rows]\n|===\n|a |b\n|===",
        "<table class='tableblock frame-ends grid-rows stripes-even left r' style='width: 30%;'><colgroup><col><col></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>b</p></td></tr></tbody></table>")]
    [TestCase("[%autowidth.r]\n|===\n|a |b\n|===",
        "<table class='tableblock frame-all grid-all fit-content r'><colgroup><col><col></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>b</p></td></tr></tbody></table>")]
    [TestCase("[cols=\"0,1,2\"]\n|===\n|===",
        "<table class='tableblock frame-all grid-all stretch'></table>")]
    [TestCase("[%header%footer,cols=\"1,>2,^1\"]\n|===\n|a |b |c\n2+|a |b\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 25%;'><col style='width: 50%;'><col style='width: 25%;'></colgroup><thead><tr><th class='tableblock halign-left valign-top'>a</th><th class='tableblock halign-right valign-top'>b</th><th class='tableblock halign-center valign-top'>c</th></tr></thead><tfoot><tr><td class='tableblock halign-left valign-top' colspan='2'><p class='tableblock'>a</p></td><td class='tableblock halign-right valign-top'><p class='tableblock'>b</p></td></tr></tfoot></table>")]
    public void Table_widths_and_classes(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("A footnote:[One.]\n\n|===\n|b footnote:[Two.] a|c footnote:[Three.]\n|===\n\nd footnote:[Four.]",
        "<div class='paragraph'><p>A <sup class='footnote'>[<a class='footnote' id='_footnoteref_1' href='#_footnotedef_1' title='View footnote.'>1</a>]</sup></p></div><table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>b <sup class='footnote'>[<a class='footnote' id='_footnoteref_2' href='#_footnotedef_2' title='View footnote.'>2</a>]</sup></p></td><td class='tableblock halign-left valign-top'><div class='content'><div class='paragraph'><p>c <sup class='footnote'>[<a class='footnote' id='_footnoteref_3' href='#_footnotedef_3' title='View footnote.'>3</a>]</sup></p></div><div id='footnotes'><hr><div class='footnote' id='_footnotedef_3'><a href='#_footnoteref_3'>3</a>. Three.\n</div></div></div></td></tr></tbody></table><div class='paragraph'><p>d <sup class='footnote'>[<a class='footnote' id='_footnoteref_4' href='#_footnotedef_4' title='View footnote.'>4</a>]</sup></p></div><div id='footnotes'><hr><div class='footnote' id='_footnotedef_1'><a href='#_footnoteref_1'>1</a>. One.\n</div><div class='footnote' id='_footnotedef_2'><a href='#_footnoteref_2'>2</a>. Two.\n</div><div class='footnote' id='_footnotedef_4'><a href='#_footnoteref_4'>4</a>. Four.\n</div></div>")]
    public void Footnotes_of_an_AsciiDoc_cell_stand_in_the_cell(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("*a**b* #a##b# *a*[.x]*b* _a__b_ `a``b`",
        "<div class='paragraph'><p><strong>a</strong>*b* <mark>a</mark>#b# <strong>a</strong>[.x]<strong>b</strong> <em>a__b</em> <code>a``b</code></p></div>")]
    public void Single_marks_do_not_share_a_mark(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [Test]
    public void A_quote_in_a_role_or_frame_stays_in_the_class()
        => Assert.That(Html("[role=\"r\\\" x=\\\"\",frame=\"f\\\" y=\\\"\"]\n|===\n|a\n|===\n\n[role=\"r\\\" x=\\\"\"]\ntext"),
            Does.Contain("frame-f&quot; y=&quot; ").And.Contain("<div class=\"paragraph r&quot; x=&quot;\">"));

    [TestCase("image:a_b.png[it's -- x,10] image:a.png[\"A, b\",role=\"r s\",float=left] image:a.png[A,link=b.html,window=_blank,title=\"It's\"] image:a.png[alt=\"say \\\"x\\\"\"] image:a.png[.r]",
        "<div class='paragraph'><p><span class='image'><img src='a_b.png' alt='it’s — x' width='10'></span> <span class='image left r s'><img src='a.png' alt='A, b'></span> <span class='image'><a class='image' href='b.html' target='_blank' rel='noopener'><img src='a.png' alt='A' title='It’s'></a></span> <span class='image'><img src='a.png' alt='say &quot;x&quot;'></span> <span class='image'><img src='a.png' alt='.r'></span></p></div>")]
    [TestCase("image::a.png[it's,10,20]",
        "<div class='imageblock'><div class='content'><img src='a.png' alt='it’s' width='10' height='20'></div></div>")]
    [TestCase("image::a.png[A,role=r,float=left,align=center]",
        "<div class='imageblock left text-center r'><div class='content'><img src='a.png' alt='A'></div></div>")]
    [TestCase("[role=s,width=5,link=b.html]\nimage::a.png[A,role=r,window=_blank]",
        "<div class='imageblock r'><div class='content'><a class='image' href='b.html' target='_blank' rel='noopener'><img src='a.png' alt='A' width='5'></a></div></div>")]
    [TestCase("image::a.png[x = y]",
        "<div class='imageblock'><div class='content'><img src='a.png' alt='a'></div></div>")]
    public void Images_have_every_attribute_of_their_brackets(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase(":icons: font\n\nicon:heart[] icon:heart[2x,role=\"a b\",float=left] icon:heart[size=3x,flip=vertical,rotate=90] icon:heart[rotate=90,title=\"It's\"] icon:heart[link=b.html,window=_blank]",
        "<div class='paragraph'><p><span class='icon'><i class='fa fa-heart'></i></span> <span class='icon left a b'><i class='fa fa-heart fa-2x'></i></span> <span class='icon'><i class='fa fa-heart fa-3x fa-flip-vertical'></i></span> <span class='icon'><i class='fa fa-heart fa-rotate-90' title='It’s'></i></span> <span class='icon'><a class='image' href='b.html' target='_blank' rel='noopener'><i class='fa fa-heart'></i></a></span></p></div>")]
    [TestCase("icon:heart[2x,role=red] icon:a_b-c[] icon:x[alt=love,link=b.html]",
        "<div class='paragraph'><p><span class='icon red'>[heart&#93;</span> <span class='icon'>[a b c&#93;</span> <span class='icon'><a class='image' href='b.html'>[love&#93;</a></span></p></div>")]
    [TestCase(":icons:\n:imagesdir: img\n\nicon:heart[2x,role=red,width=5,title=t]",
        "<div class='paragraph'><p><span class='icon red'><img src='./images/icons/heart.png' alt='heart' width='5' title='t'></span></p></div>")]
    [TestCase(":icons:\n:iconsdir: ic\n:icontype: svg\n\nicon:a_b[]",
        "<div class='paragraph'><p><span class='icon'><img src='ic/a_b.svg' alt='a b'></span></p></div>")]
    public void Icons_have_every_attribute_of_their_brackets(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("----\na # <1>\nb #<2>\nc<1>\nd   <1><2> <.>\ne <!--3--><!--.-->\nf \\<1>\ng \\<1> <2>\nh <1>  <2>\ni <1> x\n----",
        "<div class='listingblock'><div class='content'><pre>a # <b class='conum'>(1)</b>\nb #<b class='conum'>(2)</b>\nc<b class='conum'>(1)</b>\nd   <b class='conum'>(1)</b><b class='conum'>(2)</b> <b class='conum'>(1)</b>\ne &lt;!--<b class='conum'>(3)</b>--&gt;&lt;!--<b class='conum'>(2)</b>--&gt;\nf &lt;1&gt;\ng &lt;1&gt; <b class='conum'>(2)</b>\nh &lt;1&gt;  <b class='conum'>(2)</b>\ni &lt;1&gt; x</pre></div></div>")]
    [TestCase(":icons: font\n\n[source,ruby]\n----\na # <1>\nb //<2> <3>\nc -- <.>\nd ;; <.>\ne <!--3-->\nf #  <1>\ng\n----",
        "<div class='listingblock'><div class='content'><pre class='highlight'><code class='language-ruby' data-lang='ruby'>a <i class='conum' data-value='1'></i><b>(1)</b>\nb <i class='conum' data-value='2'></i><b>(2)</b> <i class='conum' data-value='3'></i><b>(3)</b>\nc <i class='conum' data-value='1'></i><b>(1)</b>\nd <i class='conum' data-value='2'></i><b>(2)</b>\ne <i class='conum' data-value='3'></i><b>(3)</b>\nf #  <i class='conum' data-value='1'></i><b>(1)</b>\ng</code></pre></div></div>")]
    [TestCase("[subs=attributes+]\n----\na <1>\n----\n\n[subs=specialchars]\n----\na <1>\n----\n\n[subs=\"-callouts\"]\n----\na <1>\n----\n\n[subs=\"attributes,callouts\"]\n----\na <1>\n----",
        "<div class='listingblock'><div class='content'><pre>a <b class='conum'>(1)</b></pre></div></div><div class='listingblock'><div class='content'><pre>a &lt;1&gt;</pre></div></div><div class='listingblock'><div class='content'><pre>a &lt;1&gt;</pre></div></div><div class='listingblock'><div class='content'><pre>a <1></pre></div></div>")]
    public void Callout_markers_are_shown_as_they_are_written(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("----\n\na\n\nb\n \n----",
        "<div class='listingblock'><div class='content'><pre>a\n\nb</pre></div></div>")]
    [TestCase("----\n\n\n----",
        "<div class='listingblock'><div class='content'><pre></pre></div></div>")]
    [TestCase("----\n\na <1>\n\n<2>\n\n----",
        "<div class='listingblock'><div class='content'><pre>a <b class='conum'>(1)</b><b class='conum'>(2)</b></pre></div></div>")]
    [TestCase("....\n\na\n....\n\n++++\n\n<b>a</b>\n\n++++\n\n[verse]\n____\n\na\n____\n\n[latexmath]\n++++\n\na\n++++",
        "<div class='literalblock'><div class='content'><pre>a</pre></div></div><b>a</b><div class='verseblock'><pre class='content'>a</pre></div><div class='stemblock'><div class='content'>\n\\[a\\]\n</div></div>")]
    public void Blank_lines_around_the_content_of_a_block_are_not_shown(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("= T\n\n:toc:\n\n== A",
        "<div class='sect1'><h2 id='_a'>A</h2><div class='sectionbody'></div></div>")]
    [TestCase("= T\n:toc:\n:toclevels: 1\n\n:toc!:\n\n== A\n\n=== B",
        "<div class='toc' id='toc'><div id='toctitle'>Table of Contents</div><ul class='sectlevel1'><li><a href='#_a'>A</a></li></ul></div><div class='sect1'><h2 id='_a'>A</h2><div class='sectionbody'><div class='sect2'><h3 id='_b'>B</h3></div></div></div>")]
    [TestCase("= T\n\n:toc: macro\n\n== A\n\ntoc::[]",
        "<div class='sect1'><h2 id='_a'>A</h2><div class='sectionbody'><!-- toc disabled --></div></div>")]
    public void Only_the_header_gives_a_table_of_contents(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [Test]
    public void The_page_keeps_the_place_the_header_gives_the_table_of_contents()
    {
        var html = new HtmlRenderer().RenderToString(AdocParser.Parse("= T\n:toc: left\n\n:toc!:\n\n== A").Document, new HtmlRenderOptions { FullDocument = true });

        Assert.That(html, Does.Contain("class=\"article toc2 toc-left\"").And.Contain("<div id=\"toc\" class=\"toc2\">"));
        Assert.That(html.IndexOf("id=\"toc\"", StringComparison.Ordinal), Is.LessThan(html.IndexOf("id=\"content\"", StringComparison.Ordinal)));
    }

    // ── Footnotes ─────────────────────────────────────────────────────────────

    [TestCase("a footnote:[one\ntwo *three\nfour* +\nfive \\]\n ]",
        "<div class='paragraph'><p>a <sup class='footnote'>[<a class='footnote' id='_footnoteref_1' href='#_footnotedef_1' title='View footnote.'>1</a>]</sup></p></div><div id='footnotes'><hr><div class='footnote' id='_footnotedef_1'><a href='#_footnoteref_1'>1</a>. one two <strong>three four</strong> + five ]\n</div></div>")]
    [TestCase("a footnote:x[link:a[b] [.r]#c# https://a.b[d] <<e>> [1] f] footnote:x[]",
        "<div class='paragraph'><p>a <sup class='footnote' id='_footnote_x'>[<a class='footnote' id='_footnoteref_1' href='#_footnotedef_1' title='View footnote.'>1</a>]</sup> f] <sup class='footnoteref'>[<a class='footnote' href='#_footnotedef_1' title='View footnote.'>1</a>]</sup></p></div><div id='footnotes'><hr><div class='footnote' id='_footnotedef_1'><a href='#_footnoteref_1'>1</a>. <a href='a'>b</a> <span class='r'>c</span> <a href='https://a.b'>d</a> <a href='#e'>[e]</a> [1\n</div></div>")]
    [TestCase("a footnoteref:[x,one,two] footnoteref:[x] footnoteref:[]",
        "<div class='paragraph'><p>a <sup class='footnote' id='_footnote_x'>[<a class='footnote' id='_footnoteref_1' href='#_footnotedef_1' title='View footnote.'>1</a>]</sup> <sup class='footnoteref'>[<a class='footnote' href='#_footnotedef_1' title='View footnote.'>1</a>]</sup> footnoteref:[]</p></div><div id='footnotes'><hr><div class='footnote' id='_footnotedef_1'><a href='#_footnoteref_1'>1</a>. one,two\n</div></div>")]
    [TestCase("a footnote:x[] footnote:[] \\footnote:[b]",
        "<div class='paragraph'><p>a <sup class='footnoteref red' title='Unresolved footnote reference.'>[x]</sup> footnote:[] footnote:[b]</p></div>")]
    public void Footnotes_as_Asciidoctor_reads_them(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    // ── Images ────────────────────────────────────────────────────────────────

    [TestCase("video::m.mp4[start=60,end=140]\n\naudio::m.mp3[start=60,opts=\"autoplay,nocontrols\"]",
        "<div class='videoblock'><div class='content'><video src='m.mp4#t=60,140' controls>\nYour browser does not support the video tag.\n</video></div></div><div class='audioblock'><div class='content'><audio src='m.mp3#t=60' autoplay>\nYour browser does not support the audio tag.\n</audio></div></div>")]
    [TestCase(":imagesdir: img\n\n.T\n[#v.r]\nvideo::m.mp4[p.png,100,200,align=center,float=left,end=60,preload=auto,opts=\"nocontrols,muted,loop,autoplay\"]",
        "<div class='videoblock left text-center r' id='v'><div class='title'>T</div><div class='content'><video src='img/m.mp4#t=,60' width='100' height='200' poster='img/p.png' autoplay muted loop preload='auto'>\nYour browser does not support the video tag.\n</video></div></div>")]
    [TestCase("video::abc[youtube,start=10,end=20,opts=\"loop,autoplay,related,nofullscreen,muted,modest,nocontrols\",theme=light,lang=fr,width=3,height=4]\n\nvideo::abc/def[youtube]\n\nvideo::abc,def,ghi[youtube]",
        "<div class='videoblock'><div class='content'><iframe width='3' height='4' src='https://www.youtube.com/embed/abc?rel=1&amp;start=10&amp;end=20&amp;autoplay=1&amp;loop=1&amp;mute=1&amp;controls=0&amp;playlist=abc&amp;fs=0&amp;modestbranding=1&amp;theme=light&amp;hl=fr' frameborder='0'></iframe></div></div><div class='videoblock'><div class='content'><iframe src='https://www.youtube.com/embed/abc?rel=0&amp;list=def' frameborder='0' allowfullscreen></iframe></div></div><div class='videoblock'><div class='content'><iframe src='https://www.youtube.com/embed/abc?rel=0&amp;playlist=abc,def,ghi' frameborder='0' allowfullscreen></iframe></div></div>")]
    [TestCase("video::123[vimeo,start=5,opts=\"loop,autoplay,muted\",width=4]\n\nvideo::123/45[vimeo,opts=nofullscreen]",
        "<div class='videoblock'><div class='content'><iframe width='4' src='https://player.vimeo.com/video/123?autoplay=1&amp;loop=1&amp;muted=1#at=5' frameborder='0' allowfullscreen></iframe></div></div><div class='videoblock'><div class='content'><iframe src='https://player.vimeo.com/video/123?h=45' frameborder='0'></iframe></div></div>")]
    [TestCase(":imagesdir: img\n\n.T _x_\n[.r]\naudio::a.mp3[autoplay]",
        "<div class='audioblock r'><div class='title'>T <em>x</em></div><div class='content'><audio src='img/a.mp3' controls>\nYour browser does not support the audio tag.\n</audio></div></div>")]
    public void Videos_and_sounds_keep_every_attribute(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    // ── References ────────────────────────────────────────────────────────────

    [TestCase("x <<b.asciidoc#c,t>> <<b.rb#c>> <<b.txt#>> xref:b.asciidoc#c[] xref:b.rb[] <<../b.asc#>>",
        "<div class='paragraph'><p>x <a href='b.html#c'>t</a> <a href='b.rb.html#c'>b.rb.html</a> <a href='b.html'>b.html</a> <a href='b.asciidoc#c'>b.asciidoc</a> <a href='b.rb'>b.rb</a> <a href='../b.html'>../b.html</a></p></div>")]
    public void References_know_the_extensions_of_AsciiDoc_files(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    // ── Bibliographies ────────────────────────────────────────────────────────

    [TestCase("[bibliography]\n== Refs\n\n* [[[a]]] A *b*\n* [[[c,1]]] C\n* plain\n\nSee <<a>> and <<c>>.",
        "<div class='sect1'><h2 id='_refs'>Refs</h2><div class='sectionbody'><div class='ulist bibliography'><ul class='bibliography'><li><p><a id='a'></a>[a] A <strong>b</strong></p></li><li><p><a id='c'></a>[1] C</p></li><li><p>plain</p></li></ul></div><div class='paragraph'><p>See <a href='#a'>[a]</a> and <a href='#c'>[1]</a>.</p></div></div></div>")]
    [TestCase("[bibliography]\n== Refs\n\n- [[[a]]]\n- x [[[b]]] y\n- \\[[[c]]] z\n- [[[1a]]] no id\n\npara\n\n- [[[d]]] still an entry",
        "<div class='sect1'><h2 id='_refs'>Refs</h2><div class='sectionbody'><div class='ulist bibliography'><ul class='bibliography'><li><p><a id='a'></a>[a]</p></li><li><p>x [<a id='b'></a>] y</p></li><li><p>\\[<a id='c'></a>] z</p></li><li><p>[[[1a]]] no id</p></li></ul></div><div class='paragraph'><p>para</p></div><div class='ulist bibliography'><ul class='bibliography'><li><p><a id='d'></a>[d] still an entry</p></li></ul></div></div></div>")]
    [TestCase("[bibliography]\n== Refs\n\n. [[[a]]] not an entry\n\n* one\n** [[[b]]] nested\n\n=== Below\n\n* [[[c]]] C\n\n== Next\n\n* [[[d]]] D",
        "<div class='sect1'><h2 id='_refs'>Refs</h2><div class='sectionbody'><div class='olist arabic'><ol class='arabic'><li><p>[<a id='a'></a>] not an entry</p><div class='ulist'><ul><li><p>one</p><div class='ulist'><ul><li><p>[<a id='b'></a>] nested</p></li></ul></div></li></ul></div></li></ol></div><div class='sect2'><h3 id='_below'>Below</h3><div class='ulist'><ul><li><p>[<a id='c'></a>] C</p></li></ul></div></div></div></div><div class='sect1'><h2 id='_next'>Next</h2><div class='sectionbody'><div class='ulist'><ul><li><p>[<a id='d'></a>] D</p></li></ul></div></div></div>")]
    public void Entries_of_a_bibliography_are_a_list_with_labels(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("[bibliography#refs.small]\n.Title\n* [[[d]]] D\n+\nmore\n* [[[e]]] E\n** nested",
        "<div class='ulist bibliography small' id='refs'><div class='title'>Title</div><ul class='bibliography'><li><p><a id='d'></a>[d] D</p><div class='paragraph'><p>more</p></div></li><li><p><a id='e'></a>[e] E</p><div class='ulist'><ul><li><p>nested</p></li></ul></div></li></ul></div>")]
    [TestCase("[bibliography]\n== Refs\n\n[square]\n* [[[a]]] A\n\n[bibliography]\n. [[[b]]] B",
        "<div class='sect1'><h2 id='_refs'>Refs</h2><div class='sectionbody'><div class='ulist square'><ul class='square'><li><p>[<a id='a'></a>] A</p></li></ul></div><div class='olist bibliography'><ol class='bibliography'><li><p><a id='b'></a>[b] B</p></li></ol></div></div></div>")]
    public void A_bibliography_keeps_the_title_and_the_blocks_of_its_entries(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    // ── Section numbers ───────────────────────────────────────────────────────

    [TestCase("= T\n:sectnums:\n\n== A\n\n[bibliography]\n== B\n\n=== BB\n\n[foo]\n== M\n\n=== MM\n\n==== MMM\n\n== C\n\n=== CC",
        "<div class='sect1'><h2 id='_a'>1. A</h2><div class='sectionbody'></div></div><div class='sect1'><h2 id='_b'>B</h2><div class='sectionbody'><div class='sect2'><h3 id='_bb'>BB</h3></div></div></div><div class='sect1'><h2 id='_m'>M</h2><div class='sectionbody'><div class='sect2'><h3 id='_mm'>MM</h3><div class='sect3'><h4 id='_mmm'>MMM</h4></div></div></div></div><div class='sect1'><h2 id='_c'>2. C</h2><div class='sectionbody'><div class='sect2'><h3 id='_cc'>2.1. CC</h3></div></div></div>")]
    [TestCase("= T\n:sectnums: all\n\n== A\n\n[glossary]\n== B\n\n=== BB\n\n== C",
        "<div class='sect1'><h2 id='_a'>1. A</h2><div class='sectionbody'></div></div><div class='sect1'><h2 id='_b'>2. B</h2><div class='sectionbody'><div class='sect2'><h3 id='_bb'>2.1. BB</h3></div></div></div><div class='sect1'><h2 id='_c'>3. C</h2><div class='sectionbody'></div></div>")]
    public void Special_sections_have_a_number_only_when_all_have(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("= T\n:sectnums:\n:toc:\n\n== A\n\n=== AA\n\n[appendix]\n== D\n\n=== DD\n\n==== DDD\n\n===== DDDD\n\n[appendix]\n== E\n\n=== EE",
        "<div class='toc' id='toc'><div id='toctitle'>Table of Contents</div><ul class='sectlevel1'><li><a href='#_a'>1. A</a><ul class='sectlevel2'><li><a href='#_aa'>1.1. AA</a></li></ul></li><li><a href='#_d'>Appendix A: D</a><ul class='sectlevel2'><li><a href='#_dd'>A.1. DD</a></li></ul></li><li><a href='#_e'>Appendix B: E</a><ul class='sectlevel2'><li><a href='#_ee'>B.1. EE</a></li></ul></li></ul></div><div class='sect1'><h2 id='_a'>1. A</h2><div class='sectionbody'><div class='sect2'><h3 id='_aa'>1.1. AA</h3></div></div></div><div class='sect1'><h2 id='_d'>Appendix A: D</h2><div class='sectionbody'><div class='sect2'><h3 id='_dd'>A.1. DD</h3><div class='sect3'><h4 id='_ddd'>A.1.1. DDD</h4><div class='sect4'><h5 id='_dddd'>DDDD</h5></div></div></div></div></div><div class='sect1'><h2 id='_e'>Appendix B: E</h2><div class='sectionbody'><div class='sect2'><h3 id='_ee'>B.1. EE</h3></div></div></div>")]
    [TestCase("= T\n:sectnums:\n:appendix-caption: Exhibit\n\n[appendix]\n== D\n\n=== DD",
        "<div class='sect1'><h2 id='_d'>Exhibit A: D</h2><div class='sectionbody'><div class='sect2'><h3 id='_dd'>A.1. DD</h3></div></div></div>")]
    [TestCase("= T\n:appendix-caption!:\n\n[appendix]\n== D\n\n=== DD\n\n[appendix]\n== EE\n\n== F",
        "<div class='sect1'><h2 id='_d'>A. D</h2><div class='sectionbody'><div class='sect2'><h3 id='_dd'>DD</h3></div></div></div><div class='sect1'><h2 id='_ee'>B. EE</h2><div class='sectionbody'></div></div><div class='sect1'><h2 id='_f'>F</h2><div class='sectionbody'></div></div>")]
    public void Subsections_of_an_appendix_begin_with_its_letter(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("= T\n:sectnumlevels: 5\n\n== A\n\n:sectnums:\n\n=== AB\n\n==== ABC\n\n:sectnums!:\n\n== B\n\n:sectnums:\n\n== C\n\n==== CCC\n\n=== CC",
        "<div class='sect1'><h2 id='_a'>A</h2><div class='sectionbody'><div class='sect2'><h3 id='_ab'>.1. AB</h3><div class='sect3'><h4 id='_abc'>.1.1. ABC</h4></div></div></div></div><div class='sect1'><h2 id='_b'>B</h2><div class='sectionbody'></div></div><div class='sect1'><h2 id='_c'>1. C</h2><div class='sectionbody'><div class='sect3'><h4 id='_ccc'>1.1. CCC</h4></div><div class='sect2'><h3 id='_cc'>1.2. CC</h3></div></div></div>")]
    public void Sections_are_counted_among_those_of_their_parent(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("= T\n:doctype: book\n:toc:\n:sectnums:\n:partnums:\n\n= P\n\n== A\n\n=== AA\n\n[preface]\n== Pre\n\n= Q\n\n== B\n\n[appendix]\n== X\n\n=== XX",
        "<div class='toc' id='toc'><div id='toctitle'>Table of Contents</div><ul class='sectlevel0'><li><a href='#_p'>I: P</a><ul class='sectlevel1'><li><a href='#_a'>1. A</a><ul class='sectlevel2'><li><a href='#_aa'>1.1. AA</a></li></ul></li><li><a href='#_pre'>Pre</a></li></ul></li><li><a href='#_q'>II: Q</a><ul class='sectlevel1'><li><a href='#_b'>2. B</a></li><li><a href='#_x'>Appendix A: X</a><ul class='sectlevel2'><li><a href='#_xx'>A.1. XX</a></li></ul></li></ul></li></ul></div><h1 class='sect0' id='_p'>I: P</h1><div class='sect1'><h2 id='_a'>1. A</h2><div class='sectionbody'><div class='sect2'><h3 id='_aa'>1.1. AA</h3></div></div></div><div class='sect1'><h2 id='_pre'>Pre</h2><div class='sectionbody'></div></div><h1 class='sect0' id='_q'>II: Q</h1><div class='sect1'><h2 id='_b'>2. B</h2><div class='sectionbody'></div></div><div class='sect1'><h2 id='_x'>Appendix A: X</h2><div class='sectionbody'><div class='sect2'><h3 id='_xx'>A.1. XX</h3></div></div></div>")]
    [TestCase("= T\n:doctype: book\n:sectnums:\n:partnums:\n:part-signifier: Part\n:chapter-signifier: Chapter\n\n= P\n\n== A\n\n=== AA",
        "<h1 class='sect0' id='_p'>Part I: P</h1><div class='sect1'><h2 id='_a'>Chapter 1. A</h2><div class='sectionbody'><div class='sect2'><h3 id='_aa'>1.1. AA</h3></div></div></div>")]
    public void Chapters_are_counted_through_the_parts_of_a_book(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("= T\n:sectnums:\n:xrefstyle: full\n\n<<_a>> <<_b>> <<_x>> <<_xx>> <<_q>> <<_a,own>>\n\n== A\n\n=== B\n\n[preface]\n== Q\n\n[appendix]\n== X\n\n=== XX",
        "<div id='preamble'><div class='sectionbody'><div class='paragraph'><p><a href='#_a'>Section 1, “A”</a> <a href='#_b'>Section 1.1, “B”</a> <a href='#_x'>Appendix A, <em>X</em></a> <a href='#_xx'>Section A.1, “XX”</a> <a href='#_q'>Q</a> <a href='#_a'>own</a></p></div></div></div><div class='sect1'><h2 id='_a'>1. A</h2><div class='sectionbody'><div class='sect2'><h3 id='_b'>1.1. B</h3></div></div></div><div class='sect1'><h2 id='_q'>Q</h2><div class='sectionbody'></div></div><div class='sect1'><h2 id='_x'>Appendix A: X</h2><div class='sectionbody'><div class='sect2'><h3 id='_xx'>A.1. XX</h3></div></div></div>")]
    [TestCase("= T\n:doctype: book\n:sectnums:\n:xrefstyle: short\n:section-refsig: Sect.\n\n<<_a>> <<_b>> <<_x>>\n\n== A\n\n=== B\n\n[appendix]\n== X",
        "<div id='preamble'><div class='sectionbody'><div class='paragraph'><p><a href='#_a'>Chapter 1</a> <a href='#_b'>Sect. 1.1</a> <a href='#_x'>Appendix A</a></p></div></div></div><div class='sect1'><h2 id='_a'>1. A</h2><div class='sectionbody'><div class='sect2'><h3 id='_b'>1.1. B</h3></div></div></div><div class='sect1'><h2 id='_x'>Appendix A: X</h2><div class='sectionbody'></div></div>")]
    [TestCase("= T\n:doctype: book\n:xrefstyle: basic\n\n<<_a>> <<_b>> <<_x>>\n\n== A\n\n=== B\n\n[appendix]\n== X",
        "<div id='preamble'><div class='sectionbody'><div class='paragraph'><p><a href='#_a'><em>A</em></a> <a href='#_b'>B</a> <a href='#_x'><em>X</em></a></p></div></div></div><div class='sect1'><h2 id='_a'>A</h2><div class='sectionbody'><div class='sect2'><h3 id='_b'>B</h3></div></div></div><div class='sect1'><h2 id='_x'>Appendix A: X</h2><div class='sectionbody'></div></div>")]
    public void A_reference_can_show_the_number_of_a_section(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("= T\n:doctype: book\n\n[.r]\n= P\n\none\n\ntwo\n\n[discrete]\n== Three\n\n== A\n\n= Q\n\n== B",
        "<h1 class='sect0 r' id='_p'>P</h1><div class='openblock partintro'><div class='content'><div class='paragraph'><p>one</p></div><div class='paragraph'><p>two</p></div><h2 class='discrete' id='_three'>Three</h2></div></div><div class='sect1'><h2 id='_a'>A</h2><div class='sectionbody'></div></div><h1 class='sect0' id='_q'>Q</h1><div class='sect1'><h2 id='_b'>B</h2><div class='sectionbody'></div></div>")]
    [TestCase("= T\n:doctype: book\n\n= P\n\n[partintro]\n.Title\none\n\n== A\n\n= Q\n\n[partintro]\n--\none\n\ntwo\n--\n\n== B",
        "<h1 class='sect0' id='_p'>P</h1><div class='openblock partintro'><div class='title'>Title</div><div class='content'><div class='paragraph'><p>one</p></div></div></div><div class='sect1'><h2 id='_a'>A</h2><div class='sectionbody'></div></div><h1 class='sect0' id='_q'>Q</h1><div class='openblock partintro'><div class='content'><div class='paragraph'><p>one</p></div><div class='paragraph'><p>two</p></div></div></div><div class='sect1'><h2 id='_b'>B</h2><div class='sectionbody'></div></div>")]
    public void The_text_before_the_first_chapter_of_a_part_is_its_introduction(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("= T\n:sectanchors: after\n:sectlinks:\n\n== A\n\n[discrete#i.r]\n== B\n\n[float]\n== C\n\n[sect1]\n== D",
        "<div class='sect1'><h2 id='_a'><a class='link' href='#_a'>A</a><a class='anchor' href='#_a'></a></h2><div class='sectionbody'><h2 class='discrete r' id='i'>B</h2><h2 class='float' id='_c'>C</h2></div></div><div class='sect1'><h2 id='_d'><a class='link' href='#_d'>D</a><a class='anchor' href='#_d'></a></h2><div class='sectionbody'></div></div>")]
    public void A_heading_keeps_its_roles_and_its_place_for_the_anchor(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    // ── Header, comments, styles ──────────────────────────────────────────────

    [TestCase("////\na\n\nb",
        "")]
    [TestCase("x\n\n////\na\n/////\n\nb",
        "<div class='paragraph'><p>x</p></div>")]
    [TestCase("====\n////\na\n====\n\nb",
        "<div class='exampleblock'><div class='content'></div></div><div class='paragraph'><p>b</p></div>")]
    public void Comment_block_without_an_end_takes_the_rest(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("Red *fox*\n=========\nAnn Lee\n:c: d\n\n{doctitle} {author} {c}",
        "<div class='paragraph'><p>Red *fox* Ann Lee d</p></div>")]
    [TestCase("== A\n====\n\nx",
        "<div class='sect1'><h2 id='_a'>A</h2><div class='sectionbody'><div class='exampleblock'><div class='content'><div class='paragraph'><p>x</p></div></div></div></div></div>")]
    [TestCase("Y\n=\n\nZ\n-\n\nx",
        "<div class='sect1'><h2 id='_z'>Z</h2><div class='sectionbody'><div class='paragraph'><p>x</p></div></div></div>")]
    public void Underlined_title_is_the_title_of_the_document(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("|===\n// c\n|a |b\n// |x\n\n// y\n|c\n// z\n|d\n// w\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><thead><tr><th class='tableblock halign-left valign-top'>a</th><th class='tableblock halign-left valign-top'>b</th></tr></thead><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>c</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>d</p></td></tr></tbody></table>")]
    [TestCase("|===\na|\n----\nx\n// y\nz\n----\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 100%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><div class='content'><div class='listingblock'><div class='content'><pre>x\nz</pre></div></div></div></td></tr></tbody></table>")]
    [TestCase(",===\na,\"b\n// x\nc\"\n// y\n,===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 50%;'><col style='width: 50%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a</p></td><td class='tableblock halign-left valign-top'><p class='tableblock'>b\nc</p></td></tr></tbody></table>")]
    public void Comments_in_a_table_are_not_shown(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("|===\n|a +\n\nb\n|===",
        "<table class='tableblock frame-all grid-all stretch'><colgroup><col style='width: 100%;'></colgroup><tbody><tr><td class='tableblock halign-left valign-top'><p class='tableblock'>a<br></p><p class='tableblock'>b</p></td></tr></tbody></table>")]
    public void Blank_line_after_a_hard_break_ends_the_paragraph_of_a_cell(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("[%reversed]\n. a\n. b",
        "<div class='olist arabic'><ol class='arabic' reversed><li><p>a</p></li><li><p>b</p></li></ol></div>")]
    [TestCase("[%reversed,start=5]\n. a",
        "<div class='olist arabic'><ol class='arabic' start='5' reversed><li><p>a</p></li></ol></div>")]
    [TestCase("[%reversed]\n* a",
        "<div class='ulist'><ul><li><p>a</p></li></ul></div>")]
    public void List_can_count_down(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("[%hardbreaks]\n[sidebar]\na\nb",
        "<div class='sidebarblock'><div class='content'>\na<br>\nb\n</div></div>")]
    [TestCase("[quote%hardbreaks]\na\nb",
        "<div class='quoteblock'><blockquote>\na<br>\nb\n</blockquote></div>")]
    [TestCase("[verse%hardbreaks]\na\nb",
        "<div class='verseblock'><pre class='content'>a<br>\nb</pre></div>")]
    public void Hardbreaks_count_in_paragraphs_with_a_style(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));

    [TestCase("[red]\n--\na\n--",
        "<div class='openblock red'><div class='content'><div class='paragraph'><p>a</p></div></div></div>")]
    [TestCase("[red]\n<1> a",
        "<div class='colist arabic'><ol><li><p>a</p></li></ol></div>")]
    public void Style_of_an_open_block_is_its_class(string source, string html) => Assert.That(Flat(source), Is.EqualTo(html));
}
