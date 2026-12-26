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
}
