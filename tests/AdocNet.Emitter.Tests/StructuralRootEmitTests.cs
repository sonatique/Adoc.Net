using AdocNet.Ast;
using AdocNet.Emitter;

namespace AdocNet.Emitter.Tests;

/// <summary>
/// Structural nodes are children of a list or table in a parsed document, but
/// <see cref="AsciidocEmitter.Emit(AstNode, EmitOptions?)"/> accepts any node, so an editor
/// splicing a single item or row can hand one over directly. These pin the exact source form.
/// </summary>
[TestFixture]
public class StructuralRootEmitTests
{
    private static readonly AsciidocEmitter Emitter = new();

    private static string Emit(AstNode node) => Emitter.Emit(node);

    [Test]
    public void List_item_emits_a_top_level_marker_line()
        => Assert.That(Emit(new ListItemNode { Text = "one" }), Is.EqualTo("* one\n"));

    [Test]
    public void List_item_keeps_its_checklist_box()
        => Assert.That(Emit(new ListItemNode { Text = "one", Checked = true }),
            Is.EqualTo("* [x] one\n"));

    [Test]
    public void List_item_writes_its_nested_list_one_level_deeper()
    {
        var item = new ListItemNode { Text = "one" };
        var subList = new ListNode { ListKind = ListKind.Unordered };
        subList.AddChild(new ListItemNode { Text = "sub" });
        item.AddChild(subList);

        Assert.That(Emit(item), Is.EqualTo("* one\n** sub\n"));
    }

    [Test]
    public void Description_item_emits_its_term_then_description()
        => Assert.That(
            Emit(new DescriptionItemNode
            {
                Terms = ["term"],
                Description = "definition",
                TermInlines = [new TextInlineNode { Value = "term" }],
                DescriptionInlines = [new TextInlineNode { Value = "definition" }],
            }),
            Is.EqualTo("term::\ndefinition\n"));

    [Test]
    public void Table_row_emits_its_cells_on_one_line()
    {
        var row = new TableRowNode();
        row.AddChild(new TableCellNode { Text = "a" });
        row.AddChild(new TableCellNode { Text = "b" });

        Assert.That(Emit(row), Is.EqualTo("|a|b\n"));
    }

    [Test]
    public void Table_cell_emits_its_span_and_style_prefix()
        => Assert.That(
            Emit(new TableCellNode { Text = "x", ColSpan = 2, ContentStyle = TableCellStyle.Strong }),
            Is.EqualTo("2+s|x"));

    // A spec is what touches a separator after whitespace: the writer must not make one out of text.
    [TestCase("x a", "|x a |b\n")]
    [TestCase("vitamin b", "|vitamin b |b\n")]
    [TestCase("x 2+", "|x 2+ |b\n")]
    [TestCase("x ^", "|x ^ |b\n")]
    [TestCase("x .>s", "|x .>s |b\n")]
    [TestCase("x 3*", "|x 3* |b\n")]
    [TestCase("x ab", "|x ab|b\n")]
    [TestCase("a", "|a|b\n")]
    [TestCase("x \\| a", "|x \\| a |b\n")]
    public void Table_row_keeps_text_that_reads_as_a_cell_spec_off_the_next_separator(string first, string expected)
    {
        var row = new TableRowNode();
        row.AddChild(new TableCellNode { Text = first });
        row.AddChild(new TableCellNode { Text = "b" });

        Assert.That(Emit(row), Is.EqualTo(expected));
    }

    [Test]
    public void Table_cell_emits_its_alignment_in_both_directions()
        => Assert.That(
            Emit(new TableCellNode { Text = "x", Alignment = TableAlignment.Center, VerticalAlignment = TableVerticalAlignment.Bottom }),
            Is.EqualTo("^.>|x"));

    [TestCase("[%autowidth]\n|===\n|a |b\n|===")]
    [TestCase("[%header%footer%autowidth,cols=\"1,>.^2a,~\",width=50%,frame=ends,grid=rows,stripes=odd]\n|===\n|a |b |c\n|d |* e |f\n|g 2+|h\n|===")]
    [TestCase("|===\n|a \\| b |c\n|d\n\n* e |`f`\n|===")]
    [TestCase("[cols=\"1l,1a\"]\n|===\n|  a\n  b\n|\n  c\n\nd\n|===")]
    [TestCase("[float=left,role=r]\n|===\n.2+|a |b\n|c\n|===")]
    [TestCase(",===\n\"a|b\",\"c \"\"d\"\"\"\n,===")]
    public void A_parsed_table_comes_back(string source)
    {
        static TableNode Parse(string text) => AdocNet.Parser.AdocParser.Parse(text).Document.Children.OfType<TableNode>().Single();
        var table = Parse(source);
        Assert.That(Parse(Emit(table)).StructuralHash, Is.EqualTo(table.StructuralHash), Emit(table));
    }

    [TestCase("video::a.mp4[p.png,640,480,start=5,end=9,opts=\"muted,autoplay\"]")]
    [TestCase(".T\n[#v.r]\nvideo::a/b[youtube,theme=light,opts=nocontrols]")]
    [TestCase("audio::a.mp3[start=5,opts=\"loop,x\"]")]
    [TestCase("audio::a.mp3[]")]
    public void A_parsed_player_comes_back(string source)
    {
        static BlockNode Parse(string text) => (BlockNode)AdocNet.Parser.AdocParser.Parse(text).Document.Children.Single();
        var player = Parse(source);
        Assert.That(Parse(Emit(player)).StructuralHash, Is.EqualTo(player.StructuralHash), Emit(player));
    }

    [TestCase("[loweralpha%reversed, start=5]\n. a\n. b")]
    [TestCase("[%reversed]\n. a\n.. b")]
    public void A_list_that_counts_down_comes_back(string source)
    {
        static ListNode Parse(string text) => (ListNode)AdocNet.Parser.AdocParser.Parse(text).Document.Children.Single();
        var list = Parse(source);
        Assert.That(list.IsReversed, Is.True);
        Assert.That(Parse(Emit(list)).StructuralHash, Is.EqualTo(list.StructuralHash), Emit(list));
    }
}
