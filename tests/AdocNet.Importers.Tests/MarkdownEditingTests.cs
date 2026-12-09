using AdocNet.Importers.Editing;

namespace AdocNet.Importers.Tests;

/// <summary>The Markdown editor helpers: colouring, block grammar and pipe table edits.</summary>
[TestFixture]
public class MarkdownEditingTests
{
    // ── Colouring ───────────────────────────────────────────────────────

    private static MarkdownSyntax.Span Only(string line) => MarkdownSyntax.Classify(line).Single();

    private static IEnumerable<(string Text, MarkdownSyntaxKind Kind)> Coloured(string line)
        => MarkdownSyntax.Classify(line).Select(s => (line.Substring(s.Start, s.Length), s.Kind));

    [TestCase("# Title", MarkdownSyntaxKind.Heading)]
    [TestCase("### Section", MarkdownSyntaxKind.Heading)]
    [TestCase("#", MarkdownSyntaxKind.Heading)]
    [TestCase("<!-- a comment -->", MarkdownSyntaxKind.Comment)]
    [TestCase("```csharp", MarkdownSyntaxKind.Delimiter)]
    [TestCase("~~~", MarkdownSyntaxKind.Delimiter)]
    [TestCase("---", MarkdownSyntaxKind.Delimiter)]
    [TestCase("* * *", MarkdownSyntaxKind.Delimiter)]
    [TestCase("===", MarkdownSyntaxKind.Delimiter)]
    [TestCase("| --- | :---: |", MarkdownSyntaxKind.Delimiter)]
    [TestCase("---|--:", MarkdownSyntaxKind.Delimiter)]
    [TestCase("[docs]: https://example.org", MarkdownSyntaxKind.Macro)]
    public void Whole_line_constructs(string line, MarkdownSyntaxKind kind)
    {
        var span = Only(line);
        Assert.That((span.Start, span.Length, span.Kind), Is.EqualTo((0, line.Length, kind)));
    }

    [TestCase("#hashtag")]
    [TestCase("**bold** and _italic_")]
    [TestCase("| a | b |")]
    [TestCase("Plain text with no markup")]
    public void Plain_lines_stay_plain(string line) => Assert.That(MarkdownSyntax.Classify(line), Is.Empty);

    [Test]
    public void List_marker_then_code_and_links()
        => Assert.That(Coloured("- see `a [b](c)` and [the site](https://example.org) or <https://x.org>"),
            Is.EqualTo(new[]
            {
                ("-", MarkdownSyntaxKind.ListMarker), ("`a [b](c)`", MarkdownSyntaxKind.Monospace),
                ("[the site](https://example.org)", MarkdownSyntaxKind.Macro), ("<https://x.org>", MarkdownSyntaxKind.Macro),
            }));

    [TestCase("1. item", "1.")]
    [TestCase("  2) item", "2)")]
    [TestCase("- [ ] to do", "- [ ]")]
    [TestCase("* [x] done", "* [x]")]
    [TestCase("> quoted", ">")]
    [TestCase("> > - nested", "> > -")]
    public void Markers(string line, string marker)
        => Assert.That(Coloured(line).First(), Is.EqualTo((marker, MarkdownSyntaxKind.ListMarker)));

    [Test]
    public void Alert_colours_its_label()
        => Assert.That(Coloured("> [!NOTE]"),
            Is.EqualTo(new[] { (">", MarkdownSyntaxKind.ListMarker), ("[!NOTE]", MarkdownSyntaxKind.Admonition) }));

    [Test]
    public void Double_backtick_code_holds_a_single_backtick()
        => Assert.That(Coloured("x ``a ` b`` y"), Is.EqualTo(new[] { ("``a ` b``", MarkdownSyntaxKind.Monospace) }));

    [Test]
    public void Images_and_reference_links_are_links()
        => Assert.That(Coloured("![logo](a.png) the [guide][g] at https://e.org/p."),
            Is.EqualTo(new[]
            {
                ("![logo](a.png)", MarkdownSyntaxKind.Macro), ("[guide][g]", MarkdownSyntaxKind.Macro),
                ("https://e.org/p", MarkdownSyntaxKind.Macro),
            }));

    // ── Blocks ──────────────────────────────────────────────────────────

    [TestCase("```")]
    [TestCase("```js")]
    [TestCase("  ~~~")]
    public void Fence_lines(string line) => Assert.That(MarkdownBlocks.IsFence(line), Is.True);

    [TestCase("    ```")]
    [TestCase("text ```")]
    [TestCase("``")]
    public void Not_fence_lines(string line) => Assert.That(MarkdownBlocks.IsFence(line), Is.False);

    [Test]
    public void Closing_fence_is_the_openers_run()
    {
        Assert.That(MarkdownBlocks.ClosingFence("```js", "Text\n```js"), Is.EqualTo("```"));
        Assert.That(MarkdownBlocks.ClosingFence("```", "```js\ncode\n```"), Is.Null);
        Assert.That(MarkdownBlocks.ClosingFence("~~~", "~~~"), Is.EqualTo("~~~"));
    }

    [Test]
    public void Fence_line_reports_its_language_token()
    {
        Assert.That(MarkdownBlocks.Fence("```csharp")?.Language, Is.EqualTo("csharp"));
        Assert.That(MarkdownBlocks.Fence("  ~~~")?.Marker, Is.EqualTo("~~~"));
        Assert.That(MarkdownBlocks.Fence("text"), Is.Null);
        // Word characters as regex \w reads them, combining marks included.
        Assert.That(MarkdownBlocks.Fence("```éx")?.Language, Is.EqualTo("éx"));
    }

    [TestCase("```\ncode\n```", 9, true)]   // the fence that closes the block
    [TestCase("```\ncode\n```\n", 13, false)] // after it
    [TestCase("```\ncode\n", 9, true)]      // still open
    public void Inside_fence(string text, int lineStart, bool inside)
        => Assert.That(MarkdownBlocks.IsInsideFence(text, lineStart), Is.EqualTo(inside));

    [TestCase("# Title", true)]
    [TestCase("  ### Section", true)]
    [TestCase("#hashtag", false)]
    [TestCase("    # indented", false)]
    public void Headings(string line, bool heading) => Assert.That(MarkdownBlocks.IsHeading(line), Is.EqualTo(heading));

    [TestCase("| --- | :---: |", true)]
    [TestCase("---|--:", true)]
    [TestCase("| a | b |", false)]
    [TestCase("| --- |", true)]
    public void Table_delimiter_rows(string line, bool delimiter)
        => Assert.That(MarkdownBlocks.IsTableDelimiterRow(line), Is.EqualTo(delimiter));

    [Test]
    public void Row_cells_drop_outer_pipes_and_keep_escaped_ones()
    {
        Assert.That(MarkdownBlocks.Cells("| a | b \\| c |"), Is.EqualTo(new[] { "a", "b \\| c" }));
        Assert.That(MarkdownBlocks.Cells("a|b"), Is.EqualTo(new[] { "a", "b" }));
    }

    [Test]
    public void Link_labels_come_from_definitions()
        => Assert.That(MarkdownBlocks.LinkLabels("[docs]: https://a.org\n [home]: /\n[docs]: /other\n[x$1]: /\n"),
            Is.EqualTo(new[] { "docs", "home" }));

    // ── Table editing ───────────────────────────────────────────────────

    private static string? Run(MarkdownTableOp op, string marked)
    {
        var caret = marked.IndexOf('‸');
        var text = marked.Remove(caret, 1);
        if (MarkdownTableEditing.Apply(op, text, caret) is not { } edit) return null;
        var result = text[..edit.Start] + edit.Text + text[(edit.Start + edit.Length)..];
        return result.Insert(edit.Caret, "‸");
    }

    private const string Md = "Intro.\n\n| Name | Age |\n| --- | ---: |\n| Ada | 3 |\n\nAfter.";

    [Test]
    public void Row_below_aligns_the_table()
        => Assert.That(Run(MarkdownTableOp.RowBelow, Md.Replace("Ada", "A‸da")),
            Is.EqualTo("Intro.\n\n| Name | Age |\n| ---- | --: |\n| Ada  | 3   |\n| ‸     |     |\n\nAfter."));

    [Test]
    public void Row_below_the_header_is_the_first_body_row()
        => Assert.That(Run(MarkdownTableOp.RowBelow, Md.Replace("Name", "‸Name")),
            Is.EqualTo("Intro.\n\n| Name | Age |\n| ---- | --: |\n| ‸     |     |\n| Ada  | 3   |\n\nAfter."));

    [Test]
    public void Column_left_keeps_the_other_alignment()
        => Assert.That(Run(MarkdownTableOp.ColumnLeft, Md.Replace("Age", "A‸ge")),
            Is.EqualTo("Intro.\n\n| Name | ‸    | Age |\n| ---- | --- | --: |\n| Ada  |     | 3   |\n\nAfter."));

    [Test]
    public void A_table_in_a_list_item_stays_indented()
        => Assert.That(Run(MarkdownTableOp.RowBelow, "- Item\n\n  | a | b |\n  |---|---|\n  | ‸1 | 2 |\n"),
            Is.EqualTo("- Item\n\n  | a   | b   |\n  | --- | --- |\n  | 1   | 2   |\n  | ‸    |     |\n"));

    [Test]
    public void Delete_column()
        => Assert.That(Run(MarkdownTableOp.DeleteColumn, Md.Replace("Name", "Na‸me")),
            Is.EqualTo("Intro.\n\n| ‸Age |\n| --: |\n| 3   |\n\nAfter."));

    [TestCase(MarkdownTableOp.RowAbove)]
    [TestCase(MarkdownTableOp.DeleteRow)]
    public void Refuses_what_it_cannot_do(MarkdownTableOp op)
        => Assert.That(Run(op, Md.Replace("Name", "‸Name")), Is.Null);

    [Test]
    public void Keeps_cells_past_the_header()
        => Assert.That(Run(MarkdownTableOp.RowBelow, "| a |\n| --- |\n| b‸ | x |"), Does.Contain("| x   |"));

    [Test]
    public void Pipe_prose_is_not_a_table()
        => Assert.That(MarkdownTableEditing.IsInTable("a | b\n\nc | d", 1), Is.False);

    [Test]
    public void Sorts_the_body_and_leaves_the_header()
        => Assert.That(Run(MarkdownTableOp.SortAscending, "| n |\n| --- |\n| b‸ |\n| a |\n| c |"),
            Is.EqualTo("| n   |\n| --- |\n| ‸a   |\n| b   |\n| c   |"));

    [Test]
    public void Moves_a_row_and_keeps_the_header_first()
        => Assert.That(Run(MarkdownTableOp.MoveRowUp, "| n |\n| --- |\n| a |\n| b‸ |"),
            Is.EqualTo("| n   |\n| --- |\n| ‸b   |\n| a   |"));

    [Test]
    public void Keeps_crlf()
        => Assert.That(Run(MarkdownTableOp.RowBelow, "| a | b |\r\n| --- | --- |\r\n| 1‸ | 2 |"),
            Is.EqualTo("| a   | b   |\r\n| --- | --- |\r\n| 1   | 2   |\r\n| ‸    |     |"));
}
