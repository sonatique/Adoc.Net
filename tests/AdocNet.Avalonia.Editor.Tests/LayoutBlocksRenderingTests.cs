using global::Avalonia;
using global::Avalonia.Controls;
using global::Avalonia.Controls.Documents;
using global::Avalonia.Headless;
using global::Avalonia.Headless.NUnit;
using global::Avalonia.Layout;
using global::Avalonia.Media;
using global::Avalonia.Threading;
using AdocNet.Avalonia;
using AdocNet.Layout.Builders;
using AdocNet.Parser;

namespace AdocNet.Avalonia.Editor.Tests;

/// <summary>
/// The preview draws images, quotes, strikethrough, checklists and hard line breaks.
/// </summary>
[TestFixture]
public class LayoutBlocksRenderingTests
{
    // A 2x1 PNG.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAAD0lEQVR4nGP4z8DAwPAfAAcAAf9+CLHQAAAAAElFTkSuQmCC");

    private static StackPanel Render(string adoc, string? baseDirectory = null) =>
        (StackPanel)new AvaloniaRenderer { WrapInScrollViewer = false, BaseDirectory = baseDirectory }
            .Render(new LayoutBuilder().Build(AdocParser.Parse(adoc).Document));

    [AvaloniaTest]
    [TestCase(".Head\nText.", "Head|Text.")]
    [TestCase(".Head\n* a\n* b", "Head|\u2022|a|\u2022|b")]
    [TestCase(".Head\nterm:: text", "Head|term|text")]
    public void A_title_stands_above_its_block_in_one_control(string adoc, string texts)
    {
        var block = Render(adoc).Children.Single();
        var shown = All<TextBlock>(block).ToList();
        Assert.That(string.Join("|", shown.Select(t => t.Text ?? t.Inlines!.Text)), Is.EqualTo(texts));
        Assert.That(shown[0].FontWeight, Is.EqualTo(FontWeight.Bold));
    }

    [AvaloniaTest]
    [TestCase("")]
    [TestCase("[horizontal]\n")]
    public void Blocks_of_a_description_stand_below_its_text(string style)
    {
        var list = (Panel)Render(style + "a:: Text.\n+\nMore.\nb::\n* one").Children.Single();
        Assert.That(list.Children, Has.Count.EqualTo(4), "a term and a description for each item");
        Assert.That(list.Children.Select(c => string.Join("|", All<TextBlock>(c).Select(t => t.Text ?? t.Inlines!.Text))),
            Is.EqualTo(new[] { "a", "Text.|More.", "b", "\u2022|one" }));
    }

    /// <summary>Runs posted UI jobs until <paramref name="done"/> holds (images decode on a worker thread).</summary>
    private static void Settle(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!done() && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }

    private static IEnumerable<T> All<T>(Control root) where T : Control
    {
        if (root is T match) yield return match;
        var children = root switch
        {
            Panel panel => panel.Children.ToList(),
            Decorator { Child: { } child } => [child],
            _ => new List<Control>(),
        };
        foreach (var child in children)
            foreach (var found in All<T>(child))
                yield return found;
    }

    [AvaloniaTest]
    public void Strikethrough_is_a_struck_span()
    {
        var paragraph = Render("a [.line-through]#gone# b").Children.OfType<TextBlock>().Single();
        var span = paragraph.Inlines!.OfType<Span>().Single();
        Assert.That(span.TextDecorations, Is.EqualTo(TextDecorations.Strikethrough));
        Assert.That(span.Inlines.OfType<Run>().Single().Text, Is.EqualTo("gone"));
    }

    [AvaloniaTest]
    public void Lines_reach_every_word_they_are_for()
    {
        var paragraph = Render("a [.underline.line-through]#b *c _d_* https://x.org[e]# f").Children.OfType<TextBlock>().Single();
        paragraph.Measure(Size.Infinity);
        var lines = paragraph.TextLayout.TextLines.SelectMany(line => line.TextRuns)
            .Where(run => !string.IsNullOrWhiteSpace(run.Text.ToString()))
            .Select(run => run.Text.ToString().Trim() + string.Concat((run.Properties!.TextDecorations ?? [])
                .Select(line => line.Location.ToString()[0]).Order()));
        Assert.That(lines, Is.EqualTo(new[] { "a", "bSU", "cSU", "dSU", "eSU", "f" }));
    }

    [AvaloniaTest]
    public void Marked_text_has_the_highlight_background()
    {
        var renderer = new AvaloniaRenderer { WrapInScrollViewer = false };
        var root = (StackPanel)renderer.Render(new LayoutBuilder().Build(AdocParser.Parse("a #marked# b").Document));
        var span = root.Children.OfType<TextBlock>().Single().Inlines!.OfType<Span>().Single();
        Assert.That(span.Background, Is.SameAs(renderer.Theme.HighlightBackground));
        Assert.That(span.Foreground, Is.SameAs(renderer.Theme.HighlightForeground));
        Assert.That(span.Inlines.OfType<Run>().Single().Text, Is.EqualTo("marked"));
    }

    [AvaloniaTest]
    public void Links_are_underlined_spans_of_the_text()
    {
        var paragraph = Render("Some text with https://example.org and https://example.org[named] here.").Children.OfType<TextBlock>().Single();
        var links = paragraph.Inlines!.OfType<LinkSpan>().ToList();
        Assert.That(links.Select(l => l.Href), Is.EqualTo(new[] { "https://example.org", "https://example.org" }));
        Assert.That(links.Select(l => l.TextDecorations), Is.All.EqualTo(TextDecorations.Underline));
        Assert.That(paragraph.Inlines!.OfType<InlineUIContainer>(), Is.Empty, "no embedded control, so links wrap with the text");
    }

    /// <summary>The centre of the character at <paramref name="index"/>, in window coordinates.</summary>
    private static global::Avalonia.Point CharacterCentre(TextBlock text, Window window, int index)
    {
        var rect = text.TextLayout.HitTestTextPosition(index);
        return text.TranslatePoint(rect.Center, window)!.Value;
    }

    [AvaloniaTest]
    public void Clicking_a_link_on_any_line_raises_LinkClicked_once()
    {
        // A hard break first: a LineBreak takes a newline's worth of text positions.
        const string source = "Intro +\nsee https://example.org/a/long/path/that/wraps/over/several/lines/index.html and more";
        var renderer = new AvaloniaRenderer { WrapInScrollViewer = false };
        var clicks = new List<string>();
        renderer.LinkClicked += (_, e) => { clicks.Add(e.Url); e.Handled = true; };
        var panel = (StackPanel)renderer.Render(new LayoutBuilder().Build(AdocParser.Parse(source).Document));
        var window = new Window { Width = 160, Height = 400, Content = panel };
        window.Show();
        window.UpdateLayout();
        var paragraph = panel.Children.OfType<TextBlock>().Single();
        Assert.That(paragraph.TextLayout.TextLines, Has.Count.GreaterThan(3), "the link wraps");
        // Headless drawing does not hit-test bare text; a background makes the block hittable.
        paragraph.Background = Brushes.Transparent;

        int linkStart = "Intro".Length + Environment.NewLine.Length + "see ".Length;
        int linkEnd = linkStart + "https://example.org/a/long/path/that/wraps/over/several/lines/index.html".Length;
        foreach (var index in new[] { 0, linkStart - 1, linkStart, (linkStart + linkEnd) / 2, linkEnd - 1, linkEnd + 1 })
        {
            clicks.Clear();
            var point = CharacterCentre(paragraph, window, index);
            window.MouseDown(point, global::Avalonia.Input.MouseButton.Left);
            window.MouseUp(point, global::Avalonia.Input.MouseButton.Left);
            bool onLink = index >= linkStart && index < linkEnd;
            Assert.That(clicks, Is.EqualTo(onLink ? new[] { "https://example.org/a/long/path/that/wraps/over/several/lines/index.html" } : Array.Empty<string>()), $"character {index}");
        }

        // Past the end of a line is not on the link, even beside it.
        var lastLine = paragraph.TextLayout.TextLines[^1];
        var beyond = paragraph.TranslatePoint(new global::Avalonia.Point(lastLine.WidthIncludingTrailingWhitespace + 5, paragraph.TextLayout.Height - 2), window)!.Value;
        clicks.Clear();
        window.MouseDown(beyond, global::Avalonia.Input.MouseButton.Left);
        Assert.That(clicks, Is.Empty);
    }

    [AvaloniaTest]
    public void The_hand_cursor_shows_only_over_links()
    {
        var panel = Render("plain https://example.org plain");
        var window = new Window { Width = 400, Height = 200, Content = panel };
        window.Show();
        window.UpdateLayout();
        var paragraph = panel.Children.OfType<TextBlock>().Single();
        paragraph.Background = Brushes.Transparent; // hittable under headless drawing

        window.MouseMove(CharacterCentre(paragraph, window, "plain ".Length + 3));
        Assert.That(paragraph.Cursor, Is.Not.Null);
        window.MouseMove(CharacterCentre(paragraph, window, 1));
        Assert.That(paragraph.IsSet(global::Avalonia.Input.InputElement.CursorProperty), Is.False);
    }

    [AvaloniaTest]
    public void Checklist_items_show_their_boxes()
    {
        var list = Render("* [x] done\n* [ ] todo\n* plain").Children.OfType<StackPanel>().Single();
        var texts = All<TextBlock>(list).ToList(); // each item's marker, then its text

        // Boxes are drawn: a glyph falls back to a colour emoji for the checked one.
        foreach (var (marker, isChecked) in new[] { (texts[0], true), (texts[2], false) })
        {
            var box = (Viewbox)((InlineUIContainer)marker.Inlines!.Single()).Child!;
            var drawing = (Canvas)box.Child!;
            Assert.That(drawing.Children.OfType<global::Avalonia.Controls.Shapes.Path>().Any(), Is.EqualTo(isChecked));
        }
        Assert.That(texts[4].Inlines!.OfType<Run>().Single().Text, Is.EqualTo("\u2022"));
        Assert.That(texts.Where((_, i) => i % 2 == 1).Select(t => t.Inlines!.Text), Is.EqualTo(new[] { "done", "todo", "plain" }));

        var checkbox = (Viewbox)((InlineUIContainer)texts[0].Inlines![0]).Child!;
        texts[0].FontSize = 20;
        Assert.That(checkbox.Width, Is.EqualTo(15), "three quarters of the font size");
    }

    [AvaloniaTest]
    public void List_texts_line_up_beside_their_markers()
    {
        var words = string.Concat(Enumerable.Repeat("many words ", 30));
        var root = Render(string.Join("\n", Enumerable.Range(1, 10).Select(i => $". {i} {words}")) + "\n\n//-\n\n* a\n* `b`\n");
        var window = new Window { Width = 400, Height = 2000, Content = root };
        window.Show();
        var lists = root.Children.OfType<StackPanel>().ToList();

        var numbered = All<TextBlock>(lists[0]).ToList();
        var starts = numbered.Where((_, i) => i % 2 == 1).Select(t => t.TranslatePoint(default, root)!.Value.X).Distinct().ToList();
        Assert.That(starts, Has.Count.EqualTo(1), "1. and 10. have their texts at the same place");
        Assert.That(numbered[1].TextLayout.TextLines, Has.Count.GreaterThan(1));
        foreach (var marker in numbered.Where((_, i) => i % 2 == 0))
            Assert.That(marker.TranslatePoint(new Point(marker.Bounds.Width, 0), root)!.Value.X, Is.LessThanOrEqualTo(starts[0]));

        foreach (var row in All<TextBlock>(lists[1]).Chunk(2))
            Assert.That(Baseline(row[0]), Is.EqualTo(Baseline(row[1])).Within(0.01), "the marker stands on the text's baseline");
        double Baseline(TextBlock t) => t.TranslatePoint(default, root)!.Value.Y + t.TextLayout.Baseline;
        window.Close();
    }

    [AvaloniaTest]
    public void Quote_has_its_content_and_attribution()
    {
        var border = Render("[quote, Ann, Book]\n____\nWise words.\n____").Children.OfType<Border>().Single();
        var texts = All<TextBlock>(border).ToList();
        Assert.That(texts[0].Inlines!.OfType<Run>().Single().Text, Is.EqualTo("Wise words."));
        Assert.That(texts[1].Text, Is.EqualTo("\u2014 Ann, Book"));
        Assert.That(border.BorderThickness.Left, Is.GreaterThan(0));
    }

    [AvaloniaTest]
    public void Hard_breaks_render_line_breaks_and_soft_breaks_do_not()
    {
        var hard = Render("one +\ntwo").Children.OfType<TextBlock>().Single();
        Assert.That(hard.Inlines!.OfType<LineBreak>().Count(), Is.EqualTo(1));
        var soft = Render("one\ntwo").Children.OfType<TextBlock>().Single();
        Assert.That(soft.Inlines!.OfType<LineBreak>(), Is.Empty);
        Assert.That(soft.Inlines!.OfType<Run>().Single().Text, Is.EqualTo("one two"));
    }

    [AvaloniaTest]
    public void Local_image_loads_relative_to_the_base_directory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "adocnet-img-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "dot.png"), Png);
            var panel = Render(".Caption\nimage::dot.png[A dot]\n\nInline image:dot.png[d] here.", dir);
            var paragraph = panel.Children.OfType<TextBlock>().Last();
            var inlineHost = (Decorator)paragraph.Inlines!.OfType<InlineUIContainer>().Single().Child!;
            Settle(() => All<Image>(panel).Any() && inlineHost.Child is Image);

            Assert.That(All<Image>(panel).Single().Source, Is.Not.Null);
            Assert.That(All<TextBlock>(panel).Any(t => t.Text == "Caption"), Is.True);
            Assert.That(((Image)inlineHost.Child!).Source, Is.Not.Null);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaTest]
    public void Images_have_the_size_and_the_place_they_are_given()
    {
        var dir = Path.Combine(Path.GetTempPath(), "adocnet-img-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "dot.png"), Png);
            var panel = Render("image::dot.png[a]\n\nimage::dot.png[b,300,align=center]\n\n.Caption\nimage::dot.png[c,width=50%,align=right]", dir);
            Settle(() => All<Image>(panel).Count() == 3);
            var images = All<Image>(panel).ToList();
            Assert.That(images.Select(i => i.HorizontalAlignment), Is.EqualTo(new[] { HorizontalAlignment.Left, HorizontalAlignment.Center, HorizontalAlignment.Right }));
            // Larger than it is only where a size says so.
            Assert.That(images.Select(i => i.StretchDirection), Is.EqualTo(new[] { StretchDirection.DownOnly, StretchDirection.Both, StretchDirection.DownOnly }));
            Assert.That(images[1].MaxWidth, Is.EqualTo(300));
            Assert.That(All<TextBlock>(panel).Single(t => t.Text == "Caption").TextAlignment, Is.EqualTo(TextAlignment.Right));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaTest]
    public void Images_sit_on_the_theme_image_background()
    {
        var dir = Path.Combine(Path.GetTempPath(), "adocnet-img-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "dot.png"), Png);
            var renderer = new AvaloniaRenderer { WrapInScrollViewer = false, BaseDirectory = dir };
            var background = new SolidColorBrush(Colors.White);
            renderer.Theme.ImageBackground = background;
            var panel = (StackPanel)renderer.Render(new LayoutBuilder().Build(AdocParser.Parse("image::dot.png[A dot]\n\nInline image:dot.png[d] here.").Document));
            renderer.Theme.ImageBackground = null; // the render keeps the brush it started with
            var inlineHost = (Decorator)panel.Children.OfType<TextBlock>().Last().Inlines!.OfType<InlineUIContainer>().Single().Child!;
            Settle(() => All<Image>(panel).Any() && inlineHost.Child is Border);

            var block = All<Border>(panel).Single(b => b.Child is Image);
            Assert.That(block.Background, Is.SameAs(background));
            Assert.That(block.Padding, Is.EqualTo(default(Thickness)));
            Assert.That(((Border)inlineHost.Child!).Background, Is.SameAs(background));
            Assert.That(((Border)inlineHost.Child!).Child, Is.InstanceOf<Image>());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaTest]
    public void Missing_remote_and_network_images_show_their_alt_text()
    {
        foreach (var target in new[] { "missing.png", "https://example.com/a.png", "//server/share/a.png", @"\\server\share\a.png" })
        {
            var panel = Render($"image::{target}[Alt for {target}]", Path.GetTempPath());
            Assert.That(All<Image>(panel), Is.Empty, target);
            Assert.That(All<TextBlock>(panel).Single().Text, Is.EqualTo("Alt for " + target), target);
        }

        var paragraph = Render("See image:https://example.com/b.png[badge].").Children.OfType<TextBlock>().Single();
        Assert.That(paragraph.Inlines!.OfType<Run>().Select(r => r.Text), Does.Contain("[image: badge]"));
    }

    [AvaloniaTest]
    public void Relative_image_without_base_directory_is_not_loaded()
    {
        var dir = Path.Combine(Path.GetTempPath(), "adocnet-img-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "dot.png"), Png);
            Assert.That(All<Image>(Render("image::dot.png[x]")), Is.Empty, "no base directory");
            var absolute = Render("image::" + Path.Combine(dir, "dot.png") + "[x]");
            Settle(() => All<Image>(absolute).Any());
            Assert.That(All<Image>(absolute), Has.Exactly(1).Items, "absolute path");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaTest]
    public void Decoded_images_are_reused_until_the_file_changes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "adocnet-img-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "dot.png");
            File.WriteAllBytes(file, Png);
            var renderer = new AvaloniaRenderer { WrapInScrollViewer = false, BaseDirectory = dir };
            var layout = new LayoutBuilder().Build(AdocParser.Parse("image::dot.png[x]").Document);
            IImage? Decoded()
            {
                var panel = (StackPanel)renderer.Render(layout);
                Settle(() => All<Image>(panel).Any());
                return All<Image>(panel).Single().Source;
            }

            var first = Decoded();
            var again = (StackPanel)renderer.Render(layout);
            Assert.That(All<Image>(again).Single().Source, Is.SameAs(first), "a cached image shows at once");

            File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddSeconds(5));
            Assert.That(Decoded(), Is.Not.SameAs(first), "a changed file decodes again");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
    [AvaloniaTest]
    public void Svg_images_are_drawn_unless_they_reach_out()
    {
        var dir = Path.Combine(Path.GetTempPath(), "adocnet-img-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "box.svg"),
                "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"20\" height=\"10\"><rect width=\"20\" height=\"10\" fill=\"red\"/></svg>");
            var panel = Render("image::box.svg[A box]\n\nInline image:box.svg[box] here.", dir);
            var inlineHost = (Decorator)panel.Children.OfType<TextBlock>().Last().Inlines!.OfType<InlineUIContainer>().Single().Child!;
            Settle(() => All<Image>(panel).Any() && inlineHost.Child is Image);
            Assert.That(All<Image>(panel).Single().Source!.Size, Is.EqualTo(new Size(20, 10)));
            Assert.That(((Image)inlineHost.Child!).Source!.Size, Is.EqualTo(new Size(20, 10)));

            foreach (var (name, svg) in new[]
            {
                ("remote.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"9\" height=\"9\"><image href=\"https://example.com/a.png\" width=\"9\" height=\"9\"/></svg>"),
                ("styled.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"9\" height=\"9\"><rect width=\"9\" height=\"9\" style=\"fill:url( 'https://example.com/p.svg#a')\"/></svg>"),
                ("empty.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"),
                ("broken.svg", "not svg"),
            })
            {
                File.WriteAllText(Path.Combine(dir, name), svg);
                var refused = Render($"image::{name}[Alt of {name}]", dir);
                Settle(() => All<TextBlock>(refused).Any());
                Assert.That(All<Image>(refused), Is.Empty, name);
                Assert.That(All<TextBlock>(refused).Single().Text, Is.EqualTo("Alt of " + name), name);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaTest]
    public void Inline_images_are_drawn_at_their_width()
    {
        var dir = Path.Combine(Path.GetTempPath(), "adocnet-img-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "dot.png"), Png);
            var paragraph = Render("A image:dot.png[d,1] b image:dot.png[d,width=2,height=3] c.", dir).Children.OfType<TextBlock>().Single();
            var hosts = paragraph.Inlines!.OfType<InlineUIContainer>().Select(c => (Decorator)c.Child!).ToList();
            Settle(() => hosts.All(h => h.Child is Image));
            Assert.That(hosts.Select(h => (((Image)h.Child!).MaxWidth, ((Image)h.Child!).MaxHeight)),
                Is.EqualTo(new[] { (1.0, double.PositiveInfinity), (2.0, 3.0) }));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaTest]
    public void Table_cells_are_aligned_as_their_columns()
    {
        var table = Render("[cols=\"<,^,>\"]\n|===\n|a |b |c\n|===\n");
        var cells = All<Border>(table).Where(b => b.Child is TextBlock).Select(b => (TextBlock)b.Child!).ToList();
        Assert.That(cells.Select(c => c.TextAlignment), Is.EqualTo(new[] { TextAlignment.Left, TextAlignment.Center, TextAlignment.Right }));
    }

    private const string WideTable =
        "|===\n|Identifier |Second |Third |Fourth |Fifth |Sixth\n\n|LONG_UNBREAKABLE_IDENTIFIER |secondary |something |different |elsewhere |otherwise\n|===\n";

    private static (Grid Grid, double Size) LaidOut(string adoc, double width)
    {
        var root = Render(adoc);
        TextElement.SetFontSize(root, 14);
        root.Measure(new Size(width, double.PositiveInfinity));
        root.Arrange(new Rect(0, 0, width, root.DesiredSize.Height));
        var grid = All<Grid>(root).Single();
        return (grid, TextElement.GetFontSize(grid));
    }

    [AvaloniaTest]
    public void A_table_with_room_keeps_the_text_size()
    {
        var (grid, size) = LaidOut(WideTable, 1400);
        Assert.That(size, Is.EqualTo(14));
        Assert.That(grid.ColumnDefinitions.Sum(c => c.ActualWidth), Is.EqualTo(grid.Bounds.Width).Within(1));
    }

    [AvaloniaTest]
    public void A_table_wider_than_the_page_gets_smaller_text_and_fits()
    {
        var (grid, size) = LaidOut(WideTable, 600);
        Assert.That(size, Is.LessThan(14).And.GreaterThan(8));
        Assert.That(grid.ColumnDefinitions.Sum(c => c.ActualWidth), Is.LessThanOrEqualTo(600));
    }

    [AvaloniaTest]
    public void A_table_far_wider_than_the_page_fits_and_stays_readable()
    {
        var (grid, size) = LaidOut(WideTable, 300);
        Assert.That(size, Is.GreaterThanOrEqualTo(14 * 0.6));
        Assert.That(grid.ColumnDefinitions.Sum(c => c.ActualWidth), Is.LessThanOrEqualTo(300));
    }

    [AvaloniaTest]
    public void A_table_given_its_room_back_has_its_text_size_back()
    {
        var root = Render(WideTable);
        TextElement.SetFontSize(root, 14);
        root.Measure(new Size(300, double.PositiveInfinity));
        root.Measure(new Size(1400, double.PositiveInfinity));
        Assert.That(TextElement.GetFontSize(All<Grid>(root).Single()), Is.EqualTo(14));
    }

    [AvaloniaTest]
    public void A_horizontal_description_list_has_its_terms_beside_the_descriptions()
    {
        var list = Render("[horizontal]\nA:: first\nB:: second\n");
        var grid = All<Grid>(list).Single();
        Assert.That(grid.Children.Select(c => (PlainText((TextBlock)c), Grid.GetRow(c), Grid.GetColumn(c))),
            Is.EqualTo(new[] { ("A", 0, 0), ("first", 0, 1), ("B", 1, 0), ("second", 1, 1) }));
        Assert.That(All<Grid>(Render("A:: first\n")), Is.Empty);
    }

    [AvaloniaTest]
    public void A_link_in_a_table_header_has_the_header_colour()
    {
        var renderer = new AvaloniaRenderer { WrapInScrollViewer = false };
        renderer.Theme.TableHeaderForeground = Brushes.White;
        var root = (StackPanel)renderer.Render(new LayoutBuilder().Build(AdocParser.Parse("|===\n|Head footnote:[Note.]\n\n|body https://x.org[link]\n|===\n").Document));
        var links = All<Grid>(root).Single().Children.OfType<Border>().Select(b => Links(((TextBlock)b.Child!).Inlines!).Single().Foreground).ToList();
        Assert.That(links, Is.EqualTo(new[] { Brushes.White, renderer.Theme.LinkBrush }));

        static IEnumerable<LinkSpan> Links(IEnumerable<Inline> inlines) =>
            inlines.OfType<Span>().SelectMany(s => s is LinkSpan link ? [link] : Links(s.Inlines));
    }

    [AvaloniaTest]
    public void Source_callouts_show_their_numbers_and_explanations()
    {
        var panel = Render("[source,c]\n----\nint main() // <1>\n{\n  return 0; // <2>\n}\n----\n<1> The entry point.\n<2> Success.\n");
        var texts = All<TextBlock>(panel).ToList();
        var code = texts.Single(t => t.FontFamily == new AvaloniaRenderer().Theme.MonospaceFont && t.Inlines!.Count > 0);
        Assert.That(PlainText(code), Is.EqualTo("int main() // \u2460\n{\n  return 0; // \u2461\n}"));
        Assert.That(texts.Select(PlainText), Does.Contain("\u2460 The entry point.").And.Contain("\u2461 Success."));
    }

    [AvaloniaTest]
    public void Keys_have_the_key_look()
    {
        var renderer = new AvaloniaRenderer { WrapInScrollViewer = false };
        var root = (StackPanel)renderer.Render(new LayoutBuilder().Build(AdocParser.Parse(":experimental:\n\nPress kbd:[Ctrl+S] now.").Document));
        var paragraph = root.Children.OfType<TextBlock>().Single();
        Assert.That(PlainText(paragraph), Is.EqualTo("Press \u2009Ctrl\u2009+\u2009S\u2009 now."));
        var keys = paragraph.Inlines!.OfType<Span>().Single().Inlines.OfType<Span>().ToList();
        Assert.That(keys, Has.Count.EqualTo(2));
        Assert.That(keys.Select(k => k.Background), Is.All.SameAs(renderer.Theme.CodeBlockBackground));
        Assert.That(keys.Select(k => k.FontFamily), Is.All.EqualTo(renderer.Theme.MonospaceFont));
    }

    [AvaloniaTest]
    public void Long_source_lines_wrap_and_page_breaks_show_as_a_dashed_rule()
    {
        var line = string.Join(" ", Enumerable.Repeat("word", 60));
        var panel = Render($"Before.\n\n[source,text]\n----\n{line}\n----\n\n<<<\n\nAfter.");
        panel.Measure(new Size(300, double.PositiveInfinity));
        panel.Arrange(new Rect(panel.DesiredSize));

        var code = All<TextBlock>(panel).Single(t => t.Text == line);
        Assert.That(code.TextLayout.TextLines, Has.Count.GreaterThan(1), "the line goes on below, as in the PDF");
        Assert.That(panel.Children[2], Is.InstanceOf<global::Avalonia.Controls.Shapes.Rectangle>()
            .With.Property("StrokeDashArray").Not.Empty);
        Assert.That(All<TextBlock>(panel.Children[3]).Select(PlainText), Is.EqualTo(new[] { "After." }));
    }

    [AvaloniaTest]
    public void Example_and_sidebar_blocks_are_framed_with_their_titles()
    {
        var panel = Render(".Results\n====\nOne.\n====\n\n.Aside\n****\nNote.\n****\n");
        var example = panel.Children[0];
        var sidebar = panel.Children[1];
        Assert.That(All<TextBlock>(example).Select(PlainText), Is.EqualTo(new[] { "Example 1. Results", "One." }));
        Assert.That(All<Border>(example).Single().BorderThickness, Is.EqualTo(new Thickness(1)));
        Assert.That(All<TextBlock>(sidebar).Select(PlainText), Is.EqualTo(new[] { "Aside", "Note." }));
        var sidebarFrame = All<Border>(sidebar).First();
        Assert.That(sidebarFrame.BorderThickness, Is.EqualTo(new Thickness(1)));
        Assert.That(sidebarFrame.Background, Is.Not.Null);
    }

    /// <summary>The text of a TextBlock, its inlines flattened (a line break as a newline).</summary>
    private static string PlainText(TextBlock textBlock) =>
        textBlock.Inlines is { Count: > 0 } inlines ? PlainText(inlines) : textBlock.Text ?? "";

    private static string PlainText(IEnumerable<global::Avalonia.Controls.Documents.Inline> inlines) => string.Concat(inlines.Select(inline => inline switch
    {
        Run run => run.Text,
        LineBreak => "\n",
        Span span => PlainText(span.Inlines),
        _ => "",
    }));
}
