using AdocNet.Ast;
using AdocNet.Converters.Html;
using AdocNet.Parser;

namespace AdocNet.Tests;

/// <summary>The HTML Asciidoctor 2.0.26 gives for small documents.</summary>
[TestFixture]
public class AsciidoctorCompatTests
{
    private static string Html(string source) => Html(AdocParser.Parse(source).Document);

    private static string Html(DocumentNode document) => new HtmlRenderer().RenderToString(document);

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
}
