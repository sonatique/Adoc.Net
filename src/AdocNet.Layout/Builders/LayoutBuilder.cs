using System;
using System.Collections.Generic;
using AdocNet.Ast;

namespace AdocNet.Layout.Builders;

/// <summary>
/// Converts an AST <see cref="DocumentNode"/> into a <see cref="DocumentLayout"/> tree.
/// </summary>
/// <remarks>
/// A single <see cref="Build(DocumentNode)"/> call is self-contained: it carries transient
/// footnote-numbering and cross-reference state for the duration of that call only and clears it
/// before returning, so one builder instance can be reused across documents
/// (as the incremental renderer does). Output is a deterministic function of
/// the input document.
/// </remarks>
public class LayoutBuilder
{
    /// <summary>
    /// Footnotes collected during the current <see cref="Build(DocumentNode)"/> call. Non-null
    /// only while building; cleared before the footnotes area is rendered so a
    /// footnote nested inside a footnote body can't renumber the document.
    /// </summary>
    private FootnoteCollector? _footnotes;

    /// <summary>
    /// True while building a paragraph whose line breaks are hard (<c>%hardbreaks</c>, a trailing
    /// <c> +</c>, a Markdown hard break, a literal or verse paragraph). Elsewhere a newline in text
    /// is a soft break and becomes a space, as in the HTML and PDF output.
    /// </summary>
    private bool _keepLineBreaks;

    private static readonly IReadOnlyDictionary<string, string> NoAttributes = new Dictionary<string, string>();

    /// <summary>The attributes of the document being built (admonition captions read them).</summary>
    private IReadOnlyDictionary<string, string> _attributes = NoAttributes;

    /// <summary>Text of a cross reference without its own, by target id: the reftext, else the title.</summary>
    private readonly Dictionary<string, string> _refTexts = new(StringComparer.Ordinal);

    /// <summary>Target ids by that text, for a cross reference that names a title (<c>&lt;&lt;Section Title&gt;&gt;</c>).</summary>
    private readonly Dictionary<string, string> _idsByRefText = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The number of each titled example block, in document order ("Example 2.").</summary>
    private readonly Dictionary<DelimitedBlockNode, int> _exampleNumbers = new();

    /// <summary>The number before each numbered section's title ("1.2. "), as the PDF converter numbers them.</summary>
    private readonly Dictionary<SectionNode, string> _sectionNumbers = new();

    /// <summary>
    /// The document whose sections are still to number: the first heading numbers them all, so a
    /// build of some children (each child of an incremental render) counts the whole document.
    /// </summary>
    private DocumentNode? _unnumbered;

    /// <summary>
    /// The document whose cross reference texts and example numbers are still to collect: the first
    /// cross reference or titled example does, so a build without one (each child of an incremental
    /// render) doesn't walk the whole document.
    /// </summary>
    private DocumentNode? _uncollected;

    /// <summary>
    /// True while building inlines whose source position is unknown (a callout's explanation, after
    /// its block): they get no source range rather than one relative to the wrong place.
    /// </summary>
    private bool _unplaced;

    /// <summary>
    /// Builds a <see cref="DocumentLayout"/> from the given AST document.
    /// </summary>
    /// <param name="document">The parsed AST document.</param>
    /// <returns>A layout tree suitable for rendering.</returns>
    public DocumentLayout Build(DocumentNode document) => Build(document, document.Children);

    /// <summary>
    /// Builds the layout of some top-level children of <paramref name="document"/>, in the whole
    /// document's context: its attributes, and the titles its cross references show. For a renderer
    /// that lays out one child at a time. Footnotes are numbered within <paramref name="children"/>.
    /// </summary>
    /// <param name="document">The parsed AST document.</param>
    /// <param name="children">The children of <paramref name="document"/> to lay out.</param>
    /// <returns>A layout tree of those children.</returns>
    public DocumentLayout Build(DocumentNode document, IEnumerable<AstNode> children)
    {
        _footnotes = new FootnoteCollector();
        _keepLineBreaks = false;
        _unplaced = false;
        _attributes = document.Attributes;
        _refTexts.Clear();
        _idsByRefText.Clear();
        _exampleNumbers.Clear();
        _uncollected = document;
        _sectionNumbers.Clear();
        _unnumbered = document;

        var blocks = new List<BlockLayout>();
        foreach (var child in children)
        {
            BuildBlock(child, blocks);
        }

        // Footnote references become [n] markers in the body (see BuildInlineCore);
        // their bodies are collected here into a trailing footnotes area, matching
        // the HTML/PDF converters (issue #63).
        AppendFootnotesArea(blocks);

        _footnotes = null;
        _attributes = NoAttributes;
        _refTexts.Clear();
        _idsByRefText.Clear();
        _exampleNumbers.Clear();
        _uncollected = null;
        _sectionNumbers.Clear();
        _unnumbered = null;
        return new DocumentLayout(document.Title, blocks);
    }

    /// <summary>Collects the document-wide texts and numbers on first use (see <see cref="_uncollected"/>).</summary>
    private void CollectOnce()
    {
        if (_uncollected is { } document)
        {
            _uncollected = null;
            CollectRefTexts(document);
        }
    }

    /// <summary>
    /// Fills the cross reference texts as the HTML converter does: a section's reftext or title, a
    /// block's reftext, else a delimited block's title or an image's alt, and inline anchors' reftext.
    /// Numbers the titled example blocks, as Asciidoctor does.
    /// </summary>
    private void CollectRefTexts(AstNode node)
    {
        if (node is DelimitedBlockNode { BlockKind: DelimitedBlockKind.Example, Title: not null, IsCollapsible: false } example)
            _exampleNumbers[example] = _exampleNumbers.Count + 1;

        if (node is BlockNode { Id: { } id } block
            && (block.Reftext ?? node switch
            {
                SectionNode section => section.Title,
                DelimitedBlockNode delimited => delimited.Title,
                BlockImageNode image => image.Alt,
                _ => null,
            }) is { } text)
            AddRefText(id, text);

        if (node is ParagraphNode paragraph)
        {
            foreach (var inline in paragraph.Inlines)
            {
                if (inline is InlineAnchorNode { Reftext: { } reftext } anchor)
                    AddRefText(anchor.Id, reftext);
            }
        }

        foreach (var child in node.Children)
            CollectRefTexts(child);
    }

    private void AddRefText(string id, string text)
    {
        if (_refTexts.ContainsKey(id))
            return;
        _refTexts.Add(id, text);
        if (!_idsByRefText.ContainsKey(text))
            _idsByRefText.Add(text, id);
    }

    /// <summary>
    /// A link to <paramref name="target"/> in this document, an id or a title. Without
    /// <paramref name="label"/> it shows the target's reftext or title, else <c>[target]</c>, as Asciidoctor does.
    /// </summary>
    private LinkRun CrossReference(string target, string? label)
    {
        CollectOnce();
        var id = !_refTexts.ContainsKey(target) && _idsByRefText.TryGetValue(target, out var titled) ? titled : target;
        var text = label ?? (_refTexts.TryGetValue(id, out var refText) ? refText : "[" + target + "]");
        return new LinkRun("#" + id, new InlineLayout[] { new TextRun(text) });
    }

    /// <summary>
    /// The id an <c>xref:</c> macro points to in this document, as Asciidoctor reads it:
    /// <c>xref:#id[]</c>, or <c>xref:id[]</c> where the target has no file extension. Null for another document.
    /// </summary>
    private static string? LocalXrefId(InterDocumentXrefNode xref)
    {
        if (xref.Path.Length == 0)
            return xref.Id;
        if (xref.Id is not null)
            return null;
        int dot = xref.Path.LastIndexOf('.');
        return dot >= 0 && xref.Path.IndexOf('/', dot) < 0 ? null : xref.Path;
    }

    private IReadOnlyList<BlockLayout> BuildBlocks(IReadOnlyList<AstNode> children)
    {
        if (children.Count == 0)
            return Array.Empty<BlockLayout>();

        var result = new List<BlockLayout>();
        foreach (var child in children)
        {
            BuildBlock(child, result);
        }
        return result;
    }

    private void BuildBlock(AstNode node, List<BlockLayout> output)
    {
        switch (node)
        {
            case SectionNode section:
                BuildSection(section, output);
                break;
            case ParagraphNode paragraph:
                AddTitle(paragraph.Title, output);
                output.Add(BuildParagraph(paragraph));
                break;
            case ListNode list:
                AddTitle(list.Title, output);
                output.Add(BuildList(list));
                break;
            case DelimitedBlockNode delimited:
                BuildDelimitedBlock(delimited, output);
                break;
            case AdmonitionNode admonition:
                output.Add(BuildAdmonition(admonition));
                break;
            case TableNode table:
                output.Add(BuildTable(table));
                break;
            case DescriptionListNode descList:
                AddTitle(descList.Title, output);
                output.Add(BuildDescriptionList(descList));
                break;
            case ThematicBreakNode thematic:
                output.Add(new ThematicBreakLayout { Source = thematic.Source });
                break;
            case BlockImageNode image:
                output.Add(new ImageLayout(image.Target, image.Alt)
                {
                    Title = image.Title,
                    Width = image.Width,
                    Height = image.Height,
                    Alignment = image.Alignment,
                    Source = image.Source,
                });
                break;
            case PageBreakNode pageBreak:
                output.Add(new PageBreakLayout { Source = pageBreak.Source });
                break;
            case StemBlockNode stem:
                output.Add(new StemLayout(stem.Content, stem.StemType) { Title = stem.Title, Source = stem.Source });
                break;
            case TocNode toc:
                BuildToc(toc, output);
                break;
            // Unknown/unsupported nodes: skip silently
        }
    }

    private void BuildSection(SectionNode section, List<BlockLayout> output)
    {
        var inlines = BuildInlines(section.TitleInlines, HeadingContentOrigin(section));
        if (SectionNumber(section) is { } number)
        {
            var numbered = new List<InlineLayout>(inlines.Count + 1) { new TextRun(number) };
            numbered.AddRange(inlines);
            inlines = numbered;
        }
        output.Add(new HeadingLayout(section.Level, inlines) { Source = section.Source });

        foreach (var child in section.Children)
        {
            BuildBlock(child, output);
        }
    }

    /// <summary>The number shown before a section's title ("1.2. "), or null; numbers the document on first use.</summary>
    private string? SectionNumber(SectionNode section)
    {
        if (_unnumbered is { } document)
        {
            _unnumbered = null;
            var (enabled, levels) = Sectnums(document.Attributes);
            NumberSections(document.Children, enabled, levels, new int[6]);
        }
        return _sectionNumbers.TryGetValue(section, out var number) ? number : null;
    }

    /// <summary>Whether <c>:sectnums:</c> is set and how deep it numbers (<c>:sectnumlevels:</c>, 3 by default), read as the PDF converter reads them.</summary>
    private static (bool Enabled, int Levels) Sectnums(IReadOnlyDictionary<string, string> attributes)
        => (attributes.ContainsKey("sectnums"),
            attributes.TryGetValue("sectnumlevels", out var levels) && int.TryParse(levels, out var parsed) && parsed >= 0 ? parsed : 3);

    /// <summary>
    /// Numbers the sections in document order as the PDF converter does: a section's own <c>:sectnums:</c>
    /// state wins over the document's, and discrete headings and levels past <c>:sectnumlevels:</c> get no number.
    /// </summary>
    private void NumberSections(IEnumerable<AstNode> nodes, bool enabled, int levels, int[] counters)
    {
        foreach (var node in nodes)
        {
            if (node is not SectionNode section)
                continue;
            if ((section.SectnumsEnabled ?? enabled) && !section.IsDiscrete
                && section.Level >= 1 && section.Level <= levels && section.Level <= counters.Length)
            {
                var at = section.Level - 1;
                counters[at]++;
                for (var i = at + 1; i < counters.Length; i++)
                    counters[i] = 0;
                var number = new System.Text.StringBuilder();
                for (var i = 0; i <= at; i++)
                    number.Append(counters[i]).Append('.');
                _sectionNumbers[section] = number.Append(' ').ToString();
            }
            NumberSections(section.Children, enabled, levels, counters);
        }
    }

    private ParagraphLayout BuildParagraph(ParagraphNode paragraph)
    {
        // A paragraph's inline buffer begins exactly at its source start
        // (col 1, no marker), so the block start is the content origin.
        bool keep = _keepLineBreaks;
        _keepLineBreaks = paragraph.HasHardbreaks || paragraph.Style is "literal" or "verse";
        var inlines = BuildInlines(paragraph.Inlines, paragraph.Source.Start);
        _keepLineBreaks = keep;
        return new ParagraphLayout(inlines) { Source = paragraph.Source };
    }

    /// <summary>The title of a paragraph or a list, as a bold line above it.</summary>
    private void AddTitle(string? title, List<BlockLayout> output)
    {
        if (title is null) return;
        _unplaced = true;
        output.Add(new ParagraphLayout(BuildInlines(
            new InlineNode[] { new StrongInlineNode { Children = new[] { new TextInlineNode { Value = title } } } }, SourcePosition.None)));
        _unplaced = false;
    }

    private ListLayout BuildList(ListNode list)
    {
        bool ordered = list.ListKind == ListKind.Ordered;
        var items = new List<ListItemLayout>();
        foreach (var child in list.Children)
        {
            if (child is ListItemNode item)
            {
                items.Add(BuildListItem(item));
            }
        }
        return new ListLayout(ordered, items) { Source = list.Source };
    }

    private ListItemLayout BuildListItem(ListItemNode item)
    {
        // The item's source range starts at the list marker; the inline text
        // begins at ContentStart, past the marker.
        var origin = item.ContentStart.IsNone ? item.Source.Start : item.ContentStart;
        var inlines = BuildInlines(item.Inlines, origin);
        var blocks = BuildBlocks(item.Children);
        return new ListItemLayout(inlines, blocks) { Checked = item.Checked };
    }

    private void BuildDelimitedBlock(DelimitedBlockNode delimited, List<BlockLayout> output)
    {
        switch (delimited.BlockKind)
        {
            case DelimitedBlockKind.Literal:
            case DelimitedBlockKind.Listing:
            case DelimitedBlockKind.Source:
                var language = delimited.Language;
                if (language is null && delimited.BlockKind == DelimitedBlockKind.Source)
                    _attributes.TryGetValue("source-language", out language);
                output.Add(new CodeBlockLayout(delimited.Content ?? string.Empty, language)
                {
                    Source = delimited.Source,
                    Callouts = BuildCallouts(delimited.Callouts),
                });
                break;
            case DelimitedBlockKind.Quote:
                var quoted = delimited.Inlines.Count == 0 ? BuildBlocks(delimited.Children)
                    : new BlockLayout[] { new ParagraphLayout(BuildInlines(delimited.Inlines, delimited.Source.Start)) { Source = delimited.Source } };
                output.Add(new QuoteLayout(quoted)
                {
                    Attribution = delimited.Attribution,
                    Citation = delimited.CitationSource,
                    Source = delimited.Source,
                });
                break;
            case DelimitedBlockKind.Verse:
                output.Add(new QuoteLayout(new BlockLayout[] { BuildVerse(delimited) })
                {
                    Attribution = delimited.Attribution,
                    Citation = delimited.CitationSource,
                    Source = delimited.Source,
                });
                break;
            case DelimitedBlockKind.Example:
                output.Add(new ExampleLayout(BuildBlocks(delimited.Children)) { Title = ExampleTitle(delimited), Source = delimited.Source });
                break;
            case DelimitedBlockKind.Sidebar:
                output.Add(new SidebarLayout(BuildBlocks(delimited.Children)) { Title = delimited.Title, Source = delimited.Source });
                break;
            case DelimitedBlockKind.Open:
                foreach (var child in delimited.Children)
                {
                    BuildBlock(child, output);
                }
                break;
        }
    }

    /// <summary>
    /// A titled example's caption, number and title ("Example 1. Results"), as Asciidoctor writes it;
    /// a collapsible one's title alone, as the HTML converter shows it.
    /// </summary>
    private string? ExampleTitle(DelimitedBlockNode example)
    {
        if (example.Title is not { } title)
            return null;
        CollectOnce();
        if (!_exampleNumbers.TryGetValue(example, out var number))
            return title;
        var caption = _attributes.TryGetValue("example-caption", out var own) ? own : "Example";
        return caption + " " + number + ". " + title;
    }

    private IReadOnlyList<CalloutLayout> BuildCallouts(IReadOnlyList<CalloutEntry>? callouts)
    {
        if (callouts is not { Count: > 0 })
            return Array.Empty<CalloutLayout>();
        // A list of numbers without explanations (markers with no list after the block) shows no list, as in HTML.
        bool explained = false;
        foreach (var callout in callouts)
            explained |= callout.Text.Length > 0;
        var result = new List<CalloutLayout>(callouts.Count);
        _unplaced = true;
        foreach (var callout in callouts)
            result.Add(new CalloutLayout(callout.Number, callout.LineNumber,
                explained ? BuildInlines(callout.Inlines, SourcePosition.None) : Array.Empty<InlineLayout>()));
        _unplaced = false;
        return result;
    }

    /// <summary>
    /// A verse keeps its lines: one run per line, from the line after the opening delimiter.
    /// </summary>
    private static ParagraphLayout BuildVerse(DelimitedBlockNode verse)
    {
        var inlines = new List<InlineLayout>();
        var lines = (verse.Content ?? string.Empty).Split('\n');
        int firstLine = verse.Source.IsNone ? 0 : verse.Source.Start.Line + 1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
                inlines.Add(new LineBreakRun());
            if (lines[i].Length == 0)
                continue;
            var run = new TextRun(lines[i]);
            if (firstLine > 0)
                run.Source = new SourceRange(new SourcePosition(firstLine + i, 1), new SourcePosition(firstLine + i, lines[i].Length));
            inlines.Add(run);
        }
        var paragraphSource = firstLine > 0
            ? new SourceRange(new SourcePosition(firstLine, 1),
                new SourcePosition(firstLine + lines.Length - 1, Math.Max(1, lines[lines.Length - 1].Length)))
            : SourceRange.None;
        return new ParagraphLayout(inlines) { Source = paragraphSource };
    }

    private AdmonitionLayout BuildAdmonition(AdmonitionNode admonition)
    {
        var kind = ParseAdmonitionKind(admonition.AdmonitionType);

        var blocks = new List<BlockLayout>();
        if (admonition.Inlines.Count > 0)
        {
            var inlines = BuildInlines(admonition.Inlines, admonition.ContentStart.IsNone ? admonition.Source.Start : admonition.ContentStart);
            blocks.Add(new ParagraphLayout(inlines) { Source = admonition.Source });
        }
        else
        {
            foreach (var child in admonition.Children)
            {
                BuildBlock(child, blocks);
            }
        }

        return new AdmonitionLayout(kind, blocks) { Source = admonition.Source, Caption = admonition.Caption(_attributes) };
    }

    private TableLayout BuildTable(TableNode table)
    {
        var rows = new List<TableRowLayout>();
        for (int i = 0; i < table.Children.Count; i++)
        {
            if (table.Children[i] is TableRowNode rowNode)
            {
                bool isHeaderRow = table.HasHeader && i == 0;
                rows.Add(BuildTableRow(rowNode, isHeaderRow, table.Columns));
            }
        }
        return new TableLayout(table.Title, table.HasHeader, table.HasFooter, rows) { Source = table.Source };
    }

    private TableRowLayout BuildTableRow(TableRowNode rowNode, bool isHeaderRow, IReadOnlyList<TableColumnSpec>? columns)
    {
        var cells = new List<TableCellLayout>();
        int column = 0; // as the HTML converter counts: by column spans, not rows spanned from above
        foreach (var child in rowNode.Children)
        {
            if (child is TableCellNode cellNode)
            {
                // cellNode.Source is the cell's own content span (issue #45), so its
                // Start is the content origin: inline columns promote to absolute
                // document coordinates here, like every other inline since #38.
                var inlines = BuildInlines(cellNode.Inlines, cellNode.Source.Start);
                if (inlines.Count == 0 && !string.IsNullOrEmpty(cellNode.Text))
                {
                    // AsciiDoc (a|) cells expose no inline list (their content is a
                    // nested block tree). Surface the raw text as one run, tagged with
                    // the cell's absolute span so it has a source range rather than None.
                    inlines = new InlineLayout[] { new TextRun(cellNode.Text) { Source = cellNode.Source } };
                }
                bool isHeader = isHeaderRow || cellNode.ContentStyle == TableCellStyle.Header;
                cells.Add(new TableCellLayout(inlines, cellNode.ColSpan, cellNode.RowSpan, isHeader)
                {
                    Source = cellNode.Source,
                    Alignment = cellNode.Alignment ?? (columns is not null && column < columns.Count ? columns[column].Alignment : TableAlignment.Left),
                });
                column += Math.Max(1, cellNode.ColSpan);
            }
        }
        return new TableRowLayout(cells) { Source = rowNode.Source };
    }

    private DescriptionListLayout BuildDescriptionList(DescriptionListNode descList)
    {
        var items = new List<DescriptionItemLayout>();
        foreach (var child in descList.Children)
        {
            if (child is DescriptionItemNode item)
            {
                // The term begins at the item's source start; the description
                // begins at DescriptionStart, past the `::` delimiter.
                var origin = item.Source.Start;
                var term = BuildInlines(item.TermInlines, origin);
                if (term.Count == 0 && item.Terms.Count > 0 && !string.IsNullOrEmpty(item.Terms[0]))
                    term = new InlineLayout[] { new TextRun(item.Terms[0]) };

                var desc = BuildInlines(item.DescriptionInlines,
                    item.DescriptionStart.IsNone ? origin : item.DescriptionStart);
                if (desc.Count == 0 && !string.IsNullOrEmpty(item.Description))
                    desc = new InlineLayout[] { new TextRun(item.Description) };

                items.Add(new DescriptionItemLayout(term, desc));
            }
        }
        return new DescriptionListLayout(items) { Source = descList.Source, Style = descList.Style };
    }

    private void BuildToc(TocNode toc, List<BlockLayout> output)
    {
        if (toc.Entries.Count == 0)
            return;

        var items = new List<ListItemLayout>();
        BuildTocEntries(toc.Entries, items, Sectnums(_attributes), "");
        output.Add(new HeadingLayout(2, new InlineLayout[] { new TextRun("Table of Contents") })
        {
            Source = toc.Source,
        });
        output.Add(new ListLayout(false, items) { Source = toc.Source });
    }

    /// <summary>
    /// The entries, numbered as the PDF converter numbers its table of contents when <c>:sectnums:</c>
    /// is set: each entry by its place among its siblings, under its parent's number ("1.2. ").
    /// </summary>
    private static void BuildTocEntries(IReadOnlyList<TocEntry> entries, List<ListItemLayout> items, (bool Enabled, int Levels) sectnums, string parent)
    {
        var counter = 0;
        foreach (var entry in entries)
        {
            counter++;
            var numbered = sectnums.Enabled && entry.Level <= sectnums.Levels;
            var number = numbered ? parent + counter + "." : "";
            var title = new TextRun(numbered ? number + " " + entry.Title : entry.Title);
            var inlines = new InlineLayout[]
            {
                string.IsNullOrEmpty(entry.Id) ? title : new LinkRun("#" + entry.Id, new InlineLayout[] { title }),
            };
            var nestedBlocks = new List<BlockLayout>();
            if (entry.Children.Count > 0)
            {
                var childItems = new List<ListItemLayout>();
                BuildTocEntries(entry.Children, childItems, sectnums, number);
                nestedBlocks.Add(new ListLayout(false, childItems));
            }
            items.Add(new ListItemLayout(inlines, nestedBlocks));
        }
    }

    private static AdmonitionKind ParseAdmonitionKind(string type)
    {
        switch (type.ToUpperInvariant())
        {
            case "NOTE": return AdmonitionKind.Note;
            case "TIP": return AdmonitionKind.Tip;
            case "WARNING": return AdmonitionKind.Warning;
            case "IMPORTANT": return AdmonitionKind.Important;
            case "CAUTION": return AdmonitionKind.Caution;
            default: return AdmonitionKind.Note;
        }
    }

    /// <summary>
    /// Appends a trailing footnotes area (a thematic break followed by one
    /// paragraph per footnote, each prefixed with its <c>[n]</c> number) when the
    /// document defined any footnotes. Mirrors the HTML converter's
    /// <c>&lt;div id="footnotes"&gt;&lt;hr&gt;…</c> section so the live-preview
    /// path shows footnote bodies in a dedicated area rather than inlining them
    /// at the reference (issue #63).
    /// </summary>
    private void AppendFootnotesArea(List<BlockLayout> blocks)
    {
        var collector = _footnotes;
        if (collector is null || collector.Footnotes.Count == 0)
            return;

        // Clear the collector before rendering bodies so a footnote nested inside
        // a footnote body falls back to literal text instead of registering a new
        // (and renumbering an existing) entry.
        _footnotes = null;

        blocks.Add(new ThematicBreakLayout());
        foreach (var (number, _, node) in collector.Footnotes)
        {
            var inlines = new List<InlineLayout> { new TextRun("[" + number + "] ") };
            if (node.Inlines.Count > 0)
                inlines.AddRange(BuildInlines(node.Inlines, node.Source.Start));
            else if (node.Text is { Length: > 0 } bodyText)
                inlines.Add(new TextRun(bodyText));
            blocks.Add(new ParagraphLayout(inlines) { Source = node.Source });
        }
    }

    private IReadOnlyList<InlineLayout> BuildInlines(IReadOnlyList<InlineNode> nodes, SourcePosition contentOrigin)
    {
        if (nodes.Count == 0)
            return Array.Empty<InlineLayout>();

        var result = new List<InlineLayout>();
        foreach (var node in nodes)
        {
            if (_keepLineBreaks && node is TextInlineNode text && text.Value.IndexOf('\n') >= 0)
            {
                AddLines(result, text.Value, ToAbsolute(node.Source, contentOrigin));
                continue;
            }
            var inline = BuildInline(node, contentOrigin);
            if (inline != null)
            {
                result.Add(inline);
            }
        }
        return result;
    }

    private InlineLayout? BuildInline(InlineNode node, SourcePosition contentOrigin)
    {
        // Stamp the source range once here so every inline layout node carries
        // it (for editor caret/selection ↔ source mapping) without repeating the
        // assignment in each switch arm below.
        //
        // InlineParser produces ranges that are RELATIVE to the block's inline
        // text buffer (line 1, col 1 at the start of that buffer). Promote them
        // to absolute document coordinates here using the owning block's
        // content origin — otherwise every inline would report line 1 and an
        // editor doing click-to-source would resolve every click to the first
        // line of the document (issue #38).
        var layout = BuildInlineCore(node, contentOrigin);
        if (layout is not null)
            layout.Source = _unplaced ? SourceRange.None : ToAbsolute(node.Source, contentOrigin);
        return layout;
    }

    /// <summary>
    /// Adds text holding hard line breaks as runs separated by <see cref="LineBreakRun"/>s. Each run
    /// gets its own line of <paramref name="source"/>; a line after the first starts at column 1,
    /// because the text keeps the source's own line starts.
    /// </summary>
    private static void AddLines(List<InlineLayout> output, string text, SourceRange source)
    {
        var parts = text.Split('\n');
        for (int k = 0; k < parts.Length; k++)
        {
            if (k > 0)
            {
                var lineBreak = new LineBreakRun();
                if (text == "\n") lineBreak.Source = source;
                output.Add(lineBreak);
            }
            if (parts[k].Length == 0)
                continue;
            var run = new TextRun(parts[k]);
            if (!source.IsNone)
            {
                int line = source.Start.Line + k;
                int startColumn = k == 0 ? source.Start.Column : 1;
                int endColumn = k == parts.Length - 1 ? source.End.Column : startColumn + parts[k].Length - 1;
                run.Source = new SourceRange(new SourcePosition(line, startColumn), new SourcePosition(line, endColumn));
            }
            output.Add(run);
        }
    }

    /// <summary>
    /// Promotes a block-relative inline <see cref="SourceRange"/> to absolute
    /// document coordinates given the absolute position of relative
    /// <c>(line 1, col 1)</c> of the owning block's inline text buffer.
    /// </summary>
    /// <remarks>
    /// The line component composes for every line of the buffer. The column
    /// composes with the origin only on the buffer's first line; on a
    /// continuation line the relative column already equals the source column,
    /// because the buffer preserves the source's own line breaks. If either the
    /// range or the origin is <see cref="SourceRange.None"/> / unknown, the
    /// range is returned unchanged so callers without a reliable origin keep
    /// the previous (relative) value rather than a corrupted one.
    /// </remarks>
    internal static SourceRange ToAbsolute(SourceRange relative, SourcePosition contentOrigin)
    {
        if (relative.IsNone || contentOrigin.IsNone)
            return relative;
        return new SourceRange(
            OffsetPosition(relative.Start, contentOrigin),
            OffsetPosition(relative.End, contentOrigin));
    }

    private static SourcePosition OffsetPosition(SourcePosition p, SourcePosition origin)
    {
        if (p.IsNone)
            return p;
        int line = origin.Line + (p.Line - 1);
        int column = p.Line == 1 ? origin.Column + (p.Column - 1) : p.Column;
        return new SourcePosition(line, column);
    }

    /// <summary>
    /// Absolute source position of the first character of a section heading's
    /// title text — i.e. just past the <c>== </c> marker. The ATX marker is
    /// <c>(Level + 1)</c> equals signs followed by one space.
    /// </summary>
    private static SourcePosition HeadingContentOrigin(SectionNode section)
    {
        if (!section.TitleStart.IsNone)
            return section.TitleStart;
        var start = section.Source.Start;
        if (start.IsNone)
            return SourcePosition.None;
        int markerWidth = section.Level + 2; // (Level + 1) '=' + 1 space
        return new SourcePosition(start.Line, start.Column + markerWidth);
    }

    private InlineLayout? BuildInlineCore(InlineNode node, SourcePosition contentOrigin)
    {
        switch (node)
        {
            case HardBreakInlineNode hardBreak:
                // A break at the very end of the text adds no line, as in HTML.
                return hardBreak.Value.Length > 0 ? new LineBreakRun() : null;

            case TextInlineNode text:
                // A newline here is a soft break (under %hardbreaks they were split off in BuildInlines).
                return new TextRun(text.Value.Replace('\n', ' '));

            case StrongInlineNode strong:
                return new BoldRun(BuildInlines(strong.Children, contentOrigin));

            case EmphasisInlineNode emphasis:
                return new ItalicRun(BuildInlines(emphasis.Children, contentOrigin));

            case MonospaceInlineNode mono:
                return new MonoRun(BuildInlines(mono.Children, contentOrigin));

            case HighlightInlineNode highlight when highlight.Roles is { } roles && (roles.Contains("line-through") || roles.Contains("underline")):
                var words = BuildInlines(highlight.Children, contentOrigin);
                if (!roles.Contains("underline"))
                    return new StrikethroughRun(words);
                var underline = new UnderlineRun(words);
                return roles.Contains("line-through") ? new StrikethroughRun([underline]) : underline;

            case HighlightInlineNode { Roles: null or { Count: 0 } } marked:
                return new HighlightRun(BuildInlines(marked.Children, contentOrigin));

            case HighlightInlineNode highlight:
                return new BoldRun(BuildInlines(highlight.Children, contentOrigin));

            case LinkInlineNode link:
                return new LinkRun(link.Url, new InlineLayout[] { new TextRun(link.Url) });

            case InlineLinkMacroNode linkMacro:
                var macroLabel = string.IsNullOrEmpty(linkMacro.Label) ? linkMacro.Url : linkMacro.Label;
                return new LinkRun(linkMacro.Url, new InlineLayout[] { new TextRun(macroLabel) });

            case CrossReferenceInlineNode xref:
                return CrossReference(xref.Target, xref.Label);

            case FootnoteInlineNode footnote:
                return BuildFootnoteMarker(footnote);

            case PassthroughInlineNode passthrough:
                return new TextRun(passthrough.Content);

            case SuperscriptInlineNode superscript:
                return new SuperscriptRun(new InlineLayout[] { new TextRun(superscript.Content) });

            case SubscriptInlineNode subscript:
                return new SubscriptRun(new InlineLayout[] { new TextRun(subscript.Content) });

            case InlineAnchorNode:
                return null;

            case IndexTermNode indexTerm:
                return new TextRun(string.Join(", ", indexTerm.Terms));

            case IndexTermHiddenNode:
                return null;

            case InlineMacroNode macro:
                return BuildMacro(macro);

            case InlineImageNode image:
                return new ImageRun(image.Target, image.Alt) { Width = image.Width, Height = image.Height };

            case StemInlineNode stem:
                return new StemRun(stem.Content, stem.StemType);

            case InterDocumentXrefNode xdoc when LocalXrefId(xdoc) is { Length: > 0 } localId:
                return CrossReference(localId, xdoc.Label);

            case InterDocumentXrefNode xdoc:
                return new TextRun(xdoc.Label ?? xdoc.Path);

            default:
                return null;
        }
    }

    /// <summary>
    /// The UI macros as Asciidoctor shows them: a menu path in bold with › between its items, a button
    /// in bold brackets, keys as keys. Other macros show their text.
    /// </summary>
    private static InlineLayout BuildMacro(InlineMacroNode macro)
    {
        switch (macro.Name)
        {
            case "menu":
                var path = macro.Target;
                if (!string.IsNullOrWhiteSpace(macro.Content))
                    foreach (var item in macro.Content.Split('>'))
                        path += "\u00a0\u203a " + item.Trim();
                return new BoldRun(new InlineLayout[] { new TextRun(path) });
            case "btn":
                return new BoldRun(new InlineLayout[] { new TextRun("[" + macro.Content + "]") });
            case "kbd":
                // Split as the HTML converter does.
                var keys = macro.Content.Split('+');
                for (int k = 0; k < keys.Length; k++)
                    keys[k] = keys[k].Trim();
                return new KeyboardRun(keys);
            default:
                return new TextRun(macro.Content);
        }
    }

    /// <summary>
    /// Renders a footnote reference as a superscript <c>[n]</c> marker that links to
    /// its definition (matching the HTML/PDF converters: a raised, clickable marker)
    /// and registers its body for the trailing footnotes area. When the collector has
    /// been cleared — i.e. we are already rendering a footnote body — a nested footnote
    /// falls back to a plain superscript marker (no link/number) so its content is
    /// never silently dropped (issues #63, #71).
    /// </summary>
    private InlineLayout? BuildFootnoteMarker(FootnoteInlineNode footnote)
    {
        if (_footnotes is null)
        {
            if (footnote.Text is not null)
                return Superscript(new TextRun("[" + footnote.Text + "]"));
            if (footnote.Id is not null)
                return Superscript(new TextRun("[" + footnote.Id + "]"));
            return null;
        }

        int number = _footnotes.Register(footnote);
        // A superscript marker wrapping a link to the footnote definition, so the
        // Avalonia preview raises it and makes it navigable (LinkRun is clickable).
        return Superscript(new LinkRun(FootnoteDefHref(number),
            new InlineLayout[] { new TextRun("[" + number + "]") }));
    }

    private static SuperscriptRun Superscript(InlineLayout child) =>
        new(new[] { child });

    /// <summary>
    /// Anchor href of a footnote's definition in the trailing footnotes area,
    /// using the same <c>_footnotedef_N</c> convention as the HTML converter so a
    /// host can resolve the marker's link to the note.
    /// </summary>
    private static string FootnoteDefHref(int number) => "#_footnotedef_" + number;

    /// <summary>
    /// Assigns document-wide footnote numbers during a single build, mirroring
    /// the HTML converter's footnote state: anonymous footnotes get the next
    /// number, named footnotes (and their <c>footnote:id[]</c> back-references)
    /// reuse the first number seen for that id.
    /// </summary>
    private sealed class FootnoteCollector
    {
        public List<(int Number, string? Id, FootnoteInlineNode Node)> Footnotes { get; } = new();
        private int _next = 1;

        /// <summary>
        /// Registers a footnote and returns its display number. A named footnote
        /// or a back-reference whose id was already registered reuses the existing
        /// number (and does not add a second body entry).
        /// </summary>
        public int Register(FootnoteInlineNode node)
        {
            if (node.Id is not null)
            {
                foreach (var (num, id, _) in Footnotes)
                {
                    if (id == node.Id)
                        return num;
                }
            }

            int number = _next++;
            Footnotes.Add((number, node.Id, node));
            return number;
        }
    }
}
