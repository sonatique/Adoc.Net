using AdocNet.Parser;

namespace AdocNet.Tests;

/// <summary>Verbatim-block detection for editors: where completion must stay off.</summary>
[TestFixture]
public class AsciiDocBlocksTests
{
    private static bool LastLineInside(string text) => AsciiDocBlocks.IsInsideVerbatim(text, text.LastIndexOf('\n') + 1);

    [TestCase("----\ncode", true)]
    [TestCase("....\ncode", true)]
    [TestCase("++++\ncode", true)]
    [TestCase("```python\ncode", true)]
    [TestCase("  ----  \ncode", true)]                 // a fence may carry spaces around it
    [TestCase("----\ncode\n----\ntext", false)]
    [TestCase("```python\ncode\n```\ntext", false)]    // a ``` fence is closed by any ``` line
    [TestCase("-----\ncode\n----\ntext", true)]        // only the same fence closes a block
    [TestCase("----\n....\n----\ntext", false)]        // another fence inside is content
    [TestCase("|===\ncell", false)]                    // tables, examples, sidebars and quotes are not verbatim
    [TestCase("====\ntext", false)]
    [TestCase("****\ntext", false)]
    [TestCase("____\ntext", false)]
    [TestCase("---\ntext", false)]                     // three dashes are not a fence
    [TestCase("----\r\ncode\r\n----\r\ntext", false)]
    public void Verbatim_blocks_are_found_by_their_fences(string text, bool inside)
        => Assert.That(LastLineInside(text), Is.EqualTo(inside));

    [Test]
    public void Out_of_range_line_starts_are_clamped()
    {
        Assert.That(AsciiDocBlocks.IsInsideVerbatim("----\ncode", 99), Is.True);
        Assert.That(AsciiDocBlocks.IsInsideVerbatim("----\ncode", -1), Is.False);
    }

    [Test]
    public void A_caret_move_allocates_nothing_per_line()
    {
        // It runs on every caret move, over all the text above the caret.
        var text = string.Concat(Enumerable.Repeat("A line of prose.\n----\ncode\n----\n", 2000));
        AsciiDocBlocks.IsInsideVerbatim(text, text.Length);
        var before = GC.GetAllocatedBytesForCurrentThread();
        AsciiDocBlocks.IsInsideVerbatim(text, text.Length);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(1024));
    }
}
