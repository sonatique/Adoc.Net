using AdocNet;
using AdocNet.Ast;
using AdocNet.Emitter;

namespace AdocNet.Emitter.Tests;

/// <summary>
/// <see cref="AsciidocEmitter.Emit(AstNode, EmitOptions?)"/> accepts any node, so a caller
/// serialising a piece of inline content can hand it an <see cref="InlineNode"/>. Those must
/// go through the inline emitter: the block dispatch marker would write a comment into the
/// middle of a line, and silently corrupting the caller's text is the one outcome the emitter
/// must never produce. Each case pins the exact source form.
/// </summary>
[TestFixture]
public class InlineRootEmitTests
{
    private static readonly AsciidocEmitter Emitter = new();

    private static string Emit(AstNode node) => Emitter.Emit(node);

    private static IReadOnlyList<InlineNode> Text(string value) => [new TextInlineNode { Value = value }];

    [Test]
    public void Text_is_verbatim()
        => Assert.That(Emit(new TextInlineNode { Value = "plain" }), Is.EqualTo("plain"));

    [Test]
    public void Hard_break_keeps_its_marker_and_line_feed()
        => Assert.That(Emit(new HardBreakInlineNode()), Is.EqualTo(" +\n"));

    [TestCase("stem:[x[1\\]]")]
    [TestCase("latexmath:[a_{[1\\]}]")]
    [TestCase("link:a.html[see [1\\] here]")]
    [TestCase("xref:other.adoc[see [1\\]]")]
    [TestCase("kbd:[\\]]")]
    public void Brackets_in_a_macro_come_back_escaped(string source)
    {
        var node = AdocNet.Parser.AdocParser.Parse(source).Document.Children.OfType<ParagraphNode>().Single().Inlines.Single();
        Assert.That(Emit(node), Is.EqualTo(source.Replace("stem:", "asciimath:")));
    }

    [TestCase("link:a[]")]
    [TestCase("link:a[a]")]
    [TestCase("link:a[role=x]")]
    [TestCase("link:a[t,id=i,title=\"Go there\"]")]
    [TestCase("link:a[t^,opts=\"nofollow,noopener\"]")]
    [TestCase("link:a[b, c]")]
    [TestCase("link:a[\"b, c\",role=\"x y\"]")]
    [TestCase("link:a[\"b = c\"]")]
    [TestCase("link:a[\"say \\\"b\\\" = c\"]")]
    [TestCase("mailto:joe@example.org[\"Smith, Joe\"]")]
    [TestCase("xref:o.adoc#i[role=x]")]
    [TestCase("xref:o.adoc[\"b = c\",window=_blank]")]
    [TestCase("[#i.r]*a*")]
    [TestCase("[#j]_b_")]
    [TestCase("[#k.r]`c`")]
    [TestCase("+<x>+")]
    [TestCase("image:a.png[\"A, \\\"b\\\" = c\",10,20,role=\"r s\",title=\"Go, there\",link=b.html,window=_blank]")]
    [TestCase("image:a.png[A,,20]")]
    [TestCase("image:a.png[3\" pipe]")]
    [TestCase("image:a.png[\"\\\"a\\\"\"]")]
    [TestCase("footnote:x[see link:a[b] and *item [1\\]*, [2\\]]")]
    [TestCase("<<a.txt#b,c>>")]
    public void A_parsed_inline_comes_back(string source)
    {
        static InlineNode Parse(string text) => AdocNet.Parser.AdocParser.Parse(text).Document.Children.OfType<ParagraphNode>().Single().Inlines.Single();
        var node = Parse(source);
        Assert.That(Parse(Emit(node)).StructuralHash, Is.EqualTo(node.StructuralHash), Emit(node));
    }

    [Test]
    public void Strong_wraps_its_children()
        => Assert.That(Emit(new StrongInlineNode { Children = Text("bold") }), Is.EqualTo("*bold*"));

    [Test]
    public void Strong_carries_its_roles()
        => Assert.That(Emit(new StrongInlineNode { Children = Text("bold"), Roles = ["lead"] }),
            Is.EqualTo("[.lead]*bold*"));

    [Test]
    public void Emphasis_wraps_its_children()
        => Assert.That(Emit(new EmphasisInlineNode { Children = Text("it") }), Is.EqualTo("_it_"));

    [Test]
    public void Monospace_wraps_its_children()
        => Assert.That(Emit(new MonospaceInlineNode { Children = Text("code") }), Is.EqualTo("`code`"));

    [Test]
    public void Highlight_carries_its_id_and_roles()
        => Assert.That(
            Emit(new HighlightInlineNode { Children = Text("hi"), Id = "hid", Roles = ["lead"] }),
            Is.EqualTo("[#hid.lead]#hi#"));

    [Test]
    public void Subscript_wraps_its_content()
        => Assert.That(Emit(new SubscriptInlineNode { Content = "2" }), Is.EqualTo("~2~"));

    [Test]
    public void Superscript_wraps_its_content()
        => Assert.That(Emit(new SuperscriptInlineNode { Content = "2" }), Is.EqualTo("^2^"));

    [Test]
    public void Passthrough_without_substitutions_uses_the_triple_plus_form()
        => Assert.That(Emit(new PassthroughInlineNode { Content = "raw" }), Is.EqualTo("+++raw+++"));

    [Test]
    public void Passthrough_with_substitutions_uses_the_pass_macro()
        => Assert.That(
            Emit(new PassthroughInlineNode { Content = "*bold*", Substitutions = SubstitutionKind.Quotes }),
            Is.EqualTo("pass:quotes[*bold*]"));

    [Test]
    public void Bare_link_emits_its_url()
        => Assert.That(Emit(new LinkInlineNode { Url = "https://example.com/a" }),
            Is.EqualTo("https://example.com/a"));

    [Test]
    public void Link_macro_carries_its_attributes()
        => Assert.That(
            Emit(new InlineLinkMacroNode
            {
                Url = "https://example.com",
                Label = "docs",
                Window = "_blank",
                Role = "ext",
            }),
            Is.EqualTo("link:https://example.com[docs, window=_blank, role=ext]"));

    [Test]
    public void Inline_image_carries_its_dimensions()
        => Assert.That(
            Emit(new InlineImageNode { Target = "a.png", Alt = "alt", Width = "10", Height = "20" }),
            Is.EqualTo("image:a.png[alt,10,20]"));

    [Test]
    public void Generic_macro_emits_its_brackets()
        => Assert.That(Emit(new InlineMacroNode { Name = "kbd", Target = "", Content = "Ctrl" }),
            Is.EqualTo("kbd:[Ctrl]"));

    [Test]
    public void Cross_reference_carries_its_label()
        => Assert.That(Emit(new CrossReferenceInlineNode { Target = "s1", Label = "Section" }),
            Is.EqualTo("<<s1,Section>>"));

    [Test]
    public void Inter_document_xref_carries_its_id_and_label()
        => Assert.That(
            Emit(new InterDocumentXrefNode { Path = "other.adoc", Id = "x", Label = "Other" }),
            Is.EqualTo("xref:other.adoc#x[Other]"));

    [Test]
    public void Anonymous_footnote_emits_its_text()
        => Assert.That(Emit(new FootnoteInlineNode { Text = "note" }), Is.EqualTo("footnote:[note]"));

    [Test]
    public void Named_footnote_emits_its_id_and_inlines()
        => Assert.That(
            Emit(new FootnoteInlineNode { Id = "fn1", Inlines = Text("note") }),
            Is.EqualTo("footnote:fn1[note]"));

    [Test]
    public void Anchor_carries_its_reftext()
        => Assert.That(Emit(new InlineAnchorNode { Id = "a", Reftext = "A" }),
            Is.EqualTo("[[a,A]]"));

    [Test]
    public void Stem_inline_uses_its_type_as_the_macro_name()
        => Assert.That(Emit(new StemInlineNode { StemType = "latexmath", Content = "x^2" }),
            Is.EqualTo("latexmath:[x^2]"));

    [Test]
    public void Visible_index_term_uses_double_parentheses()
        => Assert.That(Emit(new IndexTermNode { Terms = ["term", "sub"] }),
            Is.EqualTo("((term, sub))"));

    [Test]
    public void Hidden_index_term_uses_triple_parentheses()
        => Assert.That(Emit(new IndexTermHiddenNode { Terms = ["term"] }),
            Is.EqualTo("(((term)))"));

    [Test]
    public void No_inline_kind_reaches_an_unhandled_marker()
    {
        foreach (var node in EveryInlineKind())
        {
            var emitted = Emit(node);

            Assert.That(emitted, Does.Not.Contain("[emitter: unhandled"),
                $"block sentinel emitted for {node.Kind}");
            Assert.That(emitted, Does.Not.Contain("<!emitter:unhandled:"),
                $"inline sentinel emitted for {node.Kind}");
            Assert.That(emitted, Is.Not.Empty, $"nothing emitted for {node.Kind}");
        }
    }

    /// <summary>One instance of every inline node type in the AST.</summary>
    private static IEnumerable<InlineNode> EveryInlineKind()
    {
        yield return new TextInlineNode { Value = "text" };
        yield return new HardBreakInlineNode();
        yield return new StrongInlineNode { Children = Text("s") };
        yield return new EmphasisInlineNode { Children = Text("e") };
        yield return new MonospaceInlineNode { Children = Text("m") };
        yield return new HighlightInlineNode { Children = Text("h") };
        yield return new SubscriptInlineNode { Content = "2" };
        yield return new SuperscriptInlineNode { Content = "2" };
        yield return new PassthroughInlineNode { Content = "p" };
        yield return new LinkInlineNode { Url = "https://example.com" };
        yield return new InlineLinkMacroNode { Url = "https://example.com", Label = "l" };
        yield return new InlineImageNode { Target = "i.png", Alt = "a" };
        yield return new InlineMacroNode { Name = "kbd", Target = "", Content = "c" };
        yield return new CrossReferenceInlineNode { Target = "t" };
        yield return new InterDocumentXrefNode { Path = "d.adoc" };
        yield return new FootnoteInlineNode { Text = "f" };
        yield return new InlineAnchorNode { Id = "a" };
        yield return new StemInlineNode { StemType = "latexmath", Content = "x" };
        yield return new IndexTermNode { Terms = ["term"] };
        yield return new IndexTermHiddenNode { Terms = ["term"] };
    }
}
