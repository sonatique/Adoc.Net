using AdocNet.Ast;
using AdocNet.Parser;

namespace AdocNet.Tests;

[TestFixture]
public class ListParserTests
{
    // ── Single-item lists ───────────────────────────────────────────────────────

    [Test]
    public void Single_unordered_item()
    {
        var result = BlockParser.Parse("* Alpha");

        Assert.That(result.Document.Children, Has.Count.EqualTo(1));
        var list = (ListNode)result.Document.Children[0];
        Assert.Multiple(() =>
        {
            Assert.That(list.ListKind, Is.EqualTo(ListKind.Unordered));
            Assert.That(list.Children, Has.Count.EqualTo(1));
            Assert.That(((ListItemNode)list.Children[0]).Text, Is.EqualTo("Alpha"));
        });
    }

    [Test]
    public void Single_ordered_item()
    {
        var result = BlockParser.Parse(". First");

        Assert.That(result.Document.Children, Has.Count.EqualTo(1));
        var list = (ListNode)result.Document.Children[0];
        Assert.Multiple(() =>
        {
            Assert.That(list.ListKind, Is.EqualTo(ListKind.Ordered));
            Assert.That(list.Children, Has.Count.EqualTo(1));
            Assert.That(((ListItemNode)list.Children[0]).Text, Is.EqualTo("First"));
        });
    }

    // ── Multiple items ──────────────────────────────────────────────────────────

    [Test]
    public void Unordered_list_multiple_items_share_one_list_node()
    {
        var result = BlockParser.Parse("* Alpha\n* Beta\n* Gamma");

        Assert.That(result.Document.Children, Has.Count.EqualTo(1));
        var list = (ListNode)result.Document.Children[0];
        Assert.That(list.Children, Has.Count.EqualTo(3));
        Assert.That(((ListItemNode)list.Children[0]).Text, Is.EqualTo("Alpha"));
        Assert.That(((ListItemNode)list.Children[1]).Text, Is.EqualTo("Beta"));
        Assert.That(((ListItemNode)list.Children[2]).Text, Is.EqualTo("Gamma"));
    }

    [Test]
    public void Ordered_list_multiple_items_share_one_list_node()
    {
        var result = BlockParser.Parse(". First\n. Second\n. Third");

        Assert.That(result.Document.Children, Has.Count.EqualTo(1));
        var list = (ListNode)result.Document.Children[0];
        Assert.That(list.ListKind, Is.EqualTo(ListKind.Ordered));
        Assert.That(list.Children, Has.Count.EqualTo(3));
        Assert.That(((ListItemNode)list.Children[2]).Text, Is.EqualTo("Third"));
    }

    // ── Nesting ─────────────────────────────────────────────────────────────────

    [Test]
    public void Nested_unordered_list()
    {
        var result = BlockParser.Parse("* Outer\n** Inner");

        var outerList = (ListNode)result.Document.Children[0];
        Assert.That(outerList.ListKind, Is.EqualTo(ListKind.Unordered));
        Assert.That(outerList.Children, Has.Count.EqualTo(1));

        var outerItem = (ListItemNode)outerList.Children[0];
        Assert.That(outerItem.Text, Is.EqualTo("Outer"));
        Assert.That(outerItem.Children, Has.Count.EqualTo(1));

        var innerList = (ListNode)outerItem.Children[0];
        Assert.That(innerList.ListKind, Is.EqualTo(ListKind.Unordered));
        Assert.That(((ListItemNode)innerList.Children[0]).Text, Is.EqualTo("Inner"));
    }

    [Test]
    public void Nested_ordered_list()
    {
        var result = BlockParser.Parse(". First\n.. Sub");

        var outerList = (ListNode)result.Document.Children[0];
        Assert.That(outerList.ListKind, Is.EqualTo(ListKind.Ordered));

        var outerItem = (ListItemNode)outerList.Children[0];
        Assert.That(outerItem.Text, Is.EqualTo("First"));

        var innerList = (ListNode)outerItem.Children[0];
        Assert.That(innerList.ListKind, Is.EqualTo(ListKind.Ordered));
        Assert.That(((ListItemNode)innerList.Children[0]).Text, Is.EqualTo("Sub"));
    }

    [Test]
    public void Nested_item_can_return_to_outer_list()
    {
        // Alpha, then nested Nested, then back to Beta at depth 1
        var result = BlockParser.Parse("* Alpha\n** Nested\n* Beta");

        var outerList = (ListNode)result.Document.Children[0];
        Assert.That(outerList.Children, Has.Count.EqualTo(2));

        var alpha = (ListItemNode)outerList.Children[0];
        Assert.That(alpha.Text, Is.EqualTo("Alpha"));
        Assert.That(alpha.Children, Has.Count.EqualTo(1)); // has nested list

        var beta = (ListItemNode)outerList.Children[1];
        Assert.That(beta.Text, Is.EqualTo("Beta"));
        Assert.That(beta.Children, Is.Empty);
    }

    // ── Mixed kinds ──────────────────────────────────────────────────────────────

    [Test]
    public void Mixed_ordered_and_unordered_lists_nest_ordered_inside_unordered()
    {
        var result = BlockParser.Parse("* Alpha\n. One");

        // Without a blank line, a different list kind nests inside the last item
        Assert.That(result.Document.Children, Has.Count.EqualTo(1));
        var ul = (ListNode)result.Document.Children[0];
        Assert.That(ul.ListKind, Is.EqualTo(ListKind.Unordered));
        var item = (ListItemNode)ul.Children[0];
        Assert.That(item.Text, Is.EqualTo("Alpha"));
        var nestedOl = (ListNode)item.Children[^1];
        Assert.That(nestedOl.ListKind, Is.EqualTo(ListKind.Ordered));
        Assert.That(((ListItemNode)nestedOl.Children[0]).Text, Is.EqualTo("One"));
    }

    // ── Lists inside sections ────────────────────────────────────────────────────

    [Test]
    public void List_inside_a_section()
    {
        var input = "= Doc\n\n== Section\n\n* item";
        var result = BlockParser.Parse(input);

        Assert.That(result.Document.Title, Is.EqualTo("Doc"));
        var section = (SectionNode)result.Document.Children[0];
        Assert.That(section.Children, Has.Count.EqualTo(1));

        var list = (ListNode)section.Children[0];
        Assert.That(list.ListKind, Is.EqualTo(ListKind.Unordered));
        Assert.That(((ListItemNode)list.Children[0]).Text, Is.EqualTo("item"));
    }

    // ── Lists and paragraphs ─────────────────────────────────────────────────────

    [Test]
    public void Paragraph_before_and_after_list()
    {
        var input = "Before.\n\n* item\n\nAfter.";
        var result = BlockParser.Parse(input);

        Assert.That(result.Document.Children, Has.Count.EqualTo(3));
        Assert.That(result.Document.Children[0], Is.InstanceOf<ParagraphNode>());
        Assert.That(result.Document.Children[1], Is.InstanceOf<ListNode>());
        Assert.That(result.Document.Children[2], Is.InstanceOf<ParagraphNode>());

        Assert.That(((ParagraphNode)result.Document.Children[0]).Text, Is.EqualTo("Before."));
        Assert.That(((ParagraphNode)result.Document.Children[2]).Text, Is.EqualTo("After."));
    }

    // ── Malformed / edge cases ───────────────────────────────────────────────────

    [Test]
    public void Lines_missing_space_after_marker_are_paragraphs_not_list_items()
    {
        // *no-space and .no-space should both become paragraph text
        var result = BlockParser.Parse("*no-space\n.also-not-a-list");

        Assert.That(result.Document.Children, Has.Count.EqualTo(1));
        Assert.That(result.Document.Children[0], Is.InstanceOf<ParagraphNode>());
        Assert.That(((ParagraphNode)result.Document.Children[0]).Text,
            Is.EqualTo("*no-space\n.also-not-a-list"));
    }

    [Test]
    public void Bare_markers_with_no_text_are_not_list_items()
    {
        // "*" alone (no space) must not crash and must not produce a list
        var result = BlockParser.Parse("*\n.");

        Assert.That(result.Document.Children, Has.Count.EqualTo(1));
        Assert.That(result.Document.Children[0], Is.InstanceOf<ParagraphNode>());
    }

    [Test]
    public void Empty_list_item_text_is_accepted()
    {
        // "* " — marker + space, nothing after
        var result = BlockParser.Parse("* ");

        Assert.That(result.Document.Children, Has.Count.EqualTo(1));
        var list = (ListNode)result.Document.Children[0];
        Assert.That(((ListItemNode)list.Children[0]).Text, Is.EqualTo(string.Empty));
    }

    // ── Ordered list start and style ──────────────────────────────────────────────

    [Test]
    public void Ordered_list_with_start_attribute()
    {
        var doc = BlockParser.Parse("[start=5]\n. First\n. Second");
        var list = doc.Document.Children.OfType<ListNode>().First();
        Assert.That(list.Start, Is.EqualTo(5));
    }

    [Test]
    public void Ordered_list_with_loweralpha_style()
    {
        var doc = BlockParser.Parse("[loweralpha]\n. Alpha\n. Beta");
        var list = doc.Document.Children.OfType<ListNode>().First();
        Assert.That(list.ListStyle, Is.EqualTo("loweralpha"));
    }

    // ── Source ranges ────────────────────────────────────────────────────────────

    [Test]
    public void List_node_source_range_spans_first_to_last_direct_item()
    {
        var result = BlockParser.Parse("* Alpha\n* Beta");

        var list = (ListNode)result.Document.Children[0];
        Assert.Multiple(() =>
        {
            Assert.That(list.Source.Start.Line, Is.EqualTo(1));
            Assert.That(list.Source.End.Line, Is.EqualTo(2));
        });
    }

    [Test]
    public void List_item_source_range_is_set_to_its_line()
    {
        var result = BlockParser.Parse("* Alpha\n* Beta");

        var list = (ListNode)result.Document.Children[0];
        var item0 = (ListItemNode)list.Children[0];
        var item1 = (ListItemNode)list.Children[1];
        Assert.Multiple(() =>
        {
            Assert.That(item0.Source.Start.Line, Is.EqualTo(1));
            Assert.That(item0.Source.End.Line, Is.EqualTo(1));
            Assert.That(item1.Source.Start.Line, Is.EqualTo(2));
            Assert.That(item1.Source.End.Line, Is.EqualTo(2));
        });
    }

    [TestCase("* a\nb", 2, 1)]
    [TestCase("* a\n+\nb c", 3, 3)]
    [TestCase("* a\n+\n----\ncode\n----", 5, 4)]
    [TestCase("* a\n+\nNOTE: x\ny", 4, 1)]
    [TestCase("* a\n+\n--\nx\n\ny\n--", 7, 2)]
    [TestCase("* a\n** b\nc", 3, 1)]
    [TestCase("* a\n. b", 2, 3)]
    [TestCase("term:: a\n+\nb", 3, 1)]
    [TestCase("term:: a\n+\nNOTE: b", 3, 7)]
    [TestCase("term:: a\n+\n----\nb\n----", 5, 4)]
    [TestCase("term::\n  * a\n  b", 3, 3)]
    [TestCase("term::\n  * a\n+\nmore", 4, 4)]
    [TestCase("a:: x\nb::: y", 2, 6)]
    public void List_and_last_item_source_range_end_with_the_last_line_of_the_item(string text, int line, int column)
    {
        var document = BlockParser.Parse(text + "\n\nAfter.").Document;
        Assert.That(document.Children, Has.Count.EqualTo(2));

        // Down the last children: the list, its last item, and a list nested there.
        for (AstNode? node = document.Children[0]; node is ListNode or ListItemNode or DescriptionListNode or DescriptionItemNode;
             node = node.Children.Count > 0 ? node.Children[^1] : null)
            Assert.That(node.Source.End, Is.EqualTo(new SourcePosition(line, column)), node.Kind.ToString());
    }

    [Test]
    public void Item_source_range_stops_before_the_next_item_and_the_next_block()
    {
        var list = (ListNode)BlockParser.Parse("* a\n** b\nc\n* d\n\n[NOTE]\n====\nx\n====").Document.Children[0];
        Assert.Multiple(() =>
        {
            Assert.That(list.Source.End, Is.EqualTo(new SourcePosition(4, 3)));
            Assert.That(list.Children[0].Source.End, Is.EqualTo(new SourcePosition(3, 1)));
            Assert.That(list.Children[1].Source, Is.EqualTo(new SourceRange(new(4, 1), new(4, 3))));
        });
    }

    // ── Blank-line separation parity (Asciidoctor) ──────────────────────────────
    // Asciidoctor keeps list items in one list across blank lines as long as the
    // next non-blank line is a list item of the same kind.

    [Test]
    public void Blank_line_between_unordered_items_keeps_one_list()
    {
        var result = BlockParser.Parse("* A\n\n* B\n\n* C");

        Assert.That(result.Document.Children, Has.Count.EqualTo(1));
        var list = (ListNode)result.Document.Children[0];
        Assert.That(list.ListKind, Is.EqualTo(ListKind.Unordered));
        Assert.That(list.Children, Has.Count.EqualTo(3));
    }

    [Test]
    public void Mixed_continuation_and_plain_items_stay_in_one_list()
    {
        // Item with continuation block, plain item, item with continuation block.
        // Asciidoctor keeps all three in one list. AdocNet previously split
        // because the preservation rule only kept context when the previous item
        // had children. This is the HOWTO/DocBook diff bug.
        var input = "* Item 1\n+\n----\nblock 1\n----\n\n* Item 2\n\n* Item 3\n+\n----\nblock 3\n----";
        var result = BlockParser.Parse(input);

        Assert.That(result.Document.Children, Has.Count.EqualTo(1));
        var list = (ListNode)result.Document.Children[0];
        Assert.That(list.ListKind, Is.EqualTo(ListKind.Unordered));
        Assert.That(list.Children, Has.Count.EqualTo(3));
        Assert.That(((ListItemNode)list.Children[0]).Children, Has.Count.EqualTo(1));
        Assert.That(((ListItemNode)list.Children[1]).Children, Is.Empty);
        Assert.That(((ListItemNode)list.Children[2]).Children, Has.Count.EqualTo(1));
    }

    [Test]
    public void Blank_line_between_ordered_items_keeps_one_list()
    {
        var result = BlockParser.Parse(". A\n\n. B\n\n. C");

        Assert.That(result.Document.Children, Has.Count.EqualTo(1));
        var list = (ListNode)result.Document.Children[0];
        Assert.That(list.ListKind, Is.EqualTo(ListKind.Ordered));
        Assert.That(list.Children, Has.Count.EqualTo(3));
    }

    [Test]
    public void Paragraph_between_lists_still_separates_them()
    {
        // Negative test: a paragraph BETWEEN two lists must still produce two lists.
        var input = "* A\n\nSome paragraph\n\n* B";
        var result = BlockParser.Parse(input);

        Assert.That(result.Document.Children, Has.Count.EqualTo(3));
        Assert.That(result.Document.Children[0], Is.InstanceOf<ListNode>());
        Assert.That(result.Document.Children[1], Is.InstanceOf<ParagraphNode>());
        Assert.That(result.Document.Children[2], Is.InstanceOf<ListNode>());
    }

    // ── Hyphen marker (alternative first-level unordered marker) ───────────────

    [Test]
    public void Hyphen_marker_parses_as_first_level_unordered_list()
    {
        var result = BlockParser.Parse("- first\n- second\n- third");

        Assert.That(result.Document.Children, Has.Count.EqualTo(1));
        var list = (ListNode)result.Document.Children[0];
        Assert.Multiple(() =>
        {
            Assert.That(list.ListKind, Is.EqualTo(ListKind.Unordered));
            Assert.That(list.Children, Has.Count.EqualTo(3));
            Assert.That(((ListItemNode)list.Children[0]).Text, Is.EqualTo("first"));
            Assert.That(((ListItemNode)list.Children[1]).Text, Is.EqualTo("second"));
            Assert.That(((ListItemNode)list.Children[2]).Text, Is.EqualTo("third"));
        });
    }

    [Test]
    public void Hyphen_and_asterisk_markers_produce_equivalent_lists()
    {
        var hyphen = BlockParser.Parse("- a\n- b\n- c");
        var asterisk = BlockParser.Parse("* a\n* b\n* c");

        var hyphenList = (ListNode)hyphen.Document.Children[0];
        var asteriskList = (ListNode)asterisk.Document.Children[0];

        Assert.That(hyphenList.ListKind, Is.EqualTo(asteriskList.ListKind));
        Assert.That(hyphenList.Children, Has.Count.EqualTo(asteriskList.Children.Count));
        for (int i = 0; i < hyphenList.Children.Count; i++)
        {
            Assert.That(((ListItemNode)hyphenList.Children[i]).Text,
                Is.EqualTo(((ListItemNode)asteriskList.Children[i]).Text));
        }
    }

    [Test]
    public void Double_hyphen_is_not_a_list_marker()
    {
        // "--" is the open-block delimiter, not a deeper list marker.
        var result = BlockParser.Parse("-- not a list");
        Assert.That(result.Document.Children.OfType<ListNode>(), Is.Empty);
    }

    [TestCase(". one\n* [ ] two\n* [x] three", "False,True")]
    [TestCase(". one\n.. two\n\n* [ ] three\n** four", "False")]
    [TestCase("* [ ] one\n. two\n* [x] three", "False,True")]
    public void Checklist_item_that_starts_a_list_in_another_kind_of_list_has_its_box(string source, string expected)
    {
        var result = BlockParser.Parse(source);

        static IEnumerable<AstNode> All(AstNode n) => n.Children.SelectMany(c => new[] { c }.Concat(All(c)));
        var boxes = All(result.Document).OfType<ListItemNode>().Where(i => i.Checked is not null).ToList();
        Assert.That(string.Join(",", boxes.Select(i => i.Checked)), Is.EqualTo(expected));
        Assert.That(boxes.Select(i => i.Text), Has.None.StartsWith("["));
    }

    [Test]
    public void Checklist_boxes_in_html_are_the_ones_Asciidoctor_writes()
    {
        var html = new AdocNet.Converters.Html.HtmlRenderer().RenderToString(BlockParser.Parse("* [ ] one\n* [x] two").Document);

        Assert.That(html, Does.Contain("<p>&#10063; one</p>"));
        Assert.That(html, Does.Contain("<p>&#10003; two</p>"));
    }
}
