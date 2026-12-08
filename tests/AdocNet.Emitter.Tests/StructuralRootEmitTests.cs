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
}
