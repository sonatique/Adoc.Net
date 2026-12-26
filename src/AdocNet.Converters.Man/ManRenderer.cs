using System.Text;
using AdocNet.Ast;

namespace AdocNet.Converters.Man;

/// <summary>
/// Renders a <see cref="DocumentNode"/> AST to roff-format man page output.
/// Output uses <c>\n</c> line endings for cross-platform determinism.
/// </summary>
public sealed partial class ManRenderer : IDocumentRenderer
{
    // Per-render mutable state. Reset in Render() so multiple invocations on
    // the same renderer are deterministic.
    private int _nextExample;
    private IReadOnlyDictionary<string, string> _attributes = new Dictionary<string, string>();

    // Serializes concurrent renders on the same instance: _nextExample would
    // otherwise be clobbered. Use an instance per render for parallelism.
    private readonly object _renderLock = new();

    /// <inheritdoc />
    public string Format => "man";

    /// <inheritdoc />
    public void Render(DocumentNode document, Stream output, RenderOptions options)
    {
        lock (_renderLock)
        {
            _nextExample = 1;
            _attributes = document.Attributes;
            var sb = new StringBuilder();
            RenderDocument(sb, document);
            var bytes = Encoding.UTF8.GetBytes(sb.ToString());
            output.Write(bytes, 0, bytes.Length);
        }
    }

    private void RenderDocument(StringBuilder sb, DocumentNode document)
    {
        // Asciidoctor emits the tbl preprocessor request line at the very top
        // so groff/mandoc invoke tbl(1) for any tables in the page.
        sb.Append("'\\\" t\n");
        RenderTitleHeader(sb, document);

        foreach (var child in document.Children)
        {
            if (child is BlockNode block)
                RenderBlock(sb, block);
        }
    }

    // ── Title header ────────────────────────────────────────────────────

    private void RenderTitleHeader(StringBuilder sb, DocumentNode document)
    {
        var name = document.Title?.ToUpperInvariant() ?? "UNTITLED";
        var section = "1";
        var date = "";
        // Asciidoctor's default for unset source / manual fields is the roff
        // idiom "\ \&" — non-break space followed by a zero-width spacer. This
        // keeps the .TH layout from collapsing while making it visually empty.
        const string EmptyMan = "\\ \\&";
        var source = EmptyMan;
        var manual = EmptyMan;

        var attrs = document.Attributes;
        if (attrs.TryGetValue("mansource", out var src) && !string.IsNullOrEmpty(src))
            source = src;
        if (attrs.TryGetValue("manmanual", out var man) && !string.IsNullOrEmpty(man))
            manual = man;
        if (attrs.TryGetValue("revdate", out var rd))
            date = rd;

        // Asciidoctor uses the file basename (docname) for the .TH name field,
        // falling back to the doctitle when no source file is known. The basename
        // becomes UPPERCASE and hyphens are escaped (\-) per roff convention.
        if (attrs.TryGetValue("docname", out var docname) && !string.IsNullOrEmpty(docname))
        {
            name = docname.ToUpperInvariant();
        }
        else if (document.Title is not null)
        {
            var title = document.Title;
            var parenIdx = title.LastIndexOf('(');
            if (parenIdx > 0 && title.EndsWith(")", StringComparison.Ordinal))
            {
                name = title.Substring(0, parenIdx).Trim().ToUpperInvariant();
                section = title.Substring(parenIdx + 1, title.Length - parenIdx - 2);
            }
            else
            {
                name = title.ToUpperInvariant();
            }
        }

        sb.Append(".TH \"");
        // .TH name field escapes hyphens as \- so groff doesn't reflow word boundaries.
        sb.Append(EscapeRoffWithHyphens(name));
        sb.Append("\" \"");
        sb.Append(EscapeRoff(section));
        sb.Append("\" \"");
        sb.Append(EscapeRoff(date));
        sb.Append("\" \"");
        // mansource/manmanual default to "\ \&" already pre-escaped — pass through.
        sb.Append(source == EmptyMan ? source : EscapeRoff(source));
        sb.Append("\" \"");
        sb.Append(manual == EmptyMan ? manual : EscapeRoff(manual));
        sb.Append("\"\n");

        AppendStandardPreamble(sb);
    }

    /// <summary>
    /// Emits the standard roff preamble Asciidoctor includes after .TH:
    /// portable apostrophe glyph, sentence spacing reset, no hyphenation,
    /// left-aligned (no justification), and the URL/MTO macros for
    /// hyperlinks. Matches `asciidoctor -b manpage` output line for line.
    /// </summary>
    private static void AppendStandardPreamble(StringBuilder sb)
    {
        sb.Append(".ie \\n(.g .ds Aq \\(aq\n");
        sb.Append(".el       .ds Aq '\n");
        sb.Append(".ss \\n[.ss] 0\n");
        sb.Append(".nh\n");
        sb.Append(".ad l\n");
        sb.Append(".de URL\n");
        sb.Append("\\fI\\\\$2\\fP <\\\\$1>\\\\$3\n");
        sb.Append("..\n");
        sb.Append(".als MTO URL\n");
        sb.Append(".if \\n[.g] \\{\\\n");
        sb.Append(".  mso www.tmac\n");
        sb.Append(".  am URL\n");
        sb.Append(".    ad l\n");
        sb.Append(".  .\n");
        sb.Append(".  am MTO\n");
        sb.Append(".    ad l\n");
        sb.Append(".  .\n");
        sb.Append(".  LINKSTYLE blue R < >\n");
        sb.Append(".\\}\n");
    }

    // ── Block rendering ─────────────────────────────────────────────────

    private void RenderBlock(StringBuilder sb, BlockNode node)
    {
        switch (node)
        {
            case SectionNode n: RenderSection(sb, n); break;
            case ParagraphNode n: AppendTitle(sb, n.Title); RenderParagraph(sb, n); break;
            case ListNode n: AppendTitle(sb, n.Title); RenderList(sb, n); break;
            case DescriptionListNode n: AppendTitle(sb, n.Title); RenderDescriptionList(sb, n); break;
            case DelimitedBlockNode n: RenderDelimitedBlock(sb, n); break;
            case AdmonitionNode n: RenderAdmonition(sb, n); break;
            case BlockImageNode n: RenderBlockImage(sb, n); break;
            case TableNode n: RenderTable(sb, n); break;
            case StemBlockNode n: RenderStemBlock(sb, n); break;
            case PageBreakNode: sb.Append(".bp\n"); break;
            case ThematicBreakNode: break; // No roff equivalent
            case TocNode: break; // Man pages don't have TOC
            case VideoNode: break; // Not renderable in man
            case AudioNode: break; // Not renderable in man
            case IndexNode: break;
            case BibliographyEntryNode n: RenderBibliographyEntry(sb, n); break;
            default: break;
        }
    }

    private void RenderSection(StringBuilder sb, SectionNode section)
    {
        if (section.Level == 1)
        {
            sb.Append(".SH \"");
            sb.Append(EscapeRoff(GetSectionTitleText(section).ToUpperInvariant()));
            sb.Append("\"\n");
        }
        else if (section.Level == 2)
        {
            sb.Append(".SS \"");
            sb.Append(EscapeRoff(GetSectionTitleText(section)));
            sb.Append("\"\n");
        }
        else
        {
            // Level 3+: bold paragraph (no deeper nesting in roff)
            sb.Append(".PP\n\\fB");
            sb.Append(EscapeBodyText(GetSectionTitleText(section)));
            sb.Append("\\fP\n");
        }

        foreach (var child in section.Children)
        {
            if (child is BlockNode block)
                RenderBlock(sb, block);
        }
    }

    private static string GetSectionTitleText(SectionNode section)
    {
        if (section.TitleInlines.Count > 0)
            return GetInlinesPlainText(section.TitleInlines);
        return section.Title;
    }

    private void AppendTitle(StringBuilder sb, string? title)
    {
        if (title is null) return;
        sb.Append(".PP\n\\fB");
        RenderTextAsInlines(sb, title);
        sb.Append("\\fP\n");
    }

    private void RenderParagraph(StringBuilder sb, ParagraphNode paragraph)
    {
        // Asciidoctor uses .sp (single vertical space) between paragraphs in man
        // output, not .PP (which is a paragraph macro that resets indentation).
        sb.Append(".sp\n");
        if (paragraph.Inlines.Count > 0)
        {
            RenderInlines(sb, paragraph.Inlines);
            sb.Append('\n');
        }
        else
        {
            sb.Append(EscapeBodyText(paragraph.Text));
            sb.Append('\n');
        }
    }

    private void RenderList(StringBuilder sb, ListNode list)
    {
        int itemNumber = list.Start ?? 1;
        foreach (var child in list.Children)
        {
            if (child is ListItemNode item)
            {
                if (list.ListKind != ListKind.Unordered)
                {
                    sb.Append(".IP \"");
                    sb.Append(itemNumber);
                    sb.Append(".\" 3\n");
                    itemNumber++;
                }
                else
                {
                    sb.Append(".IP \"\\(bu\" 2\n");
                }

                if (item.Inlines.Count > 0)
                {
                    RenderInlines(sb, item.Inlines);
                    sb.Append('\n');
                }
                else
                {
                    sb.Append(EscapeBodyText(item.Text));
                    sb.Append('\n');
                }

                // Nested blocks (e.g., nested lists)
                foreach (var nested in item.Children)
                {
                    if (nested is BlockNode nestedBlock)
                    {
                        sb.Append(".RS\n");
                        RenderBlock(sb, nestedBlock);
                        sb.Append(".RE\n");
                    }
                }
            }
        }
    }

    private void RenderDescriptionList(StringBuilder sb, DescriptionListNode list)
    {
        foreach (var child in list.Children)
        {
            if (child is DescriptionItemNode item)
            {
                sb.Append(".TP\n\\fB");
                if (item.TermInlines.Count > 0)
                    RenderInlines(sb, item.TermInlines);
                else
                    sb.Append(EscapeBodyText(item.Terms[0]));
                sb.Append("\\fP\n");

                if (item.DescriptionInlines.Count > 0)
                {
                    RenderInlines(sb, item.DescriptionInlines);
                    sb.Append('\n');
                }
                else
                {
                    sb.Append(EscapeBodyText(item.Description));
                    sb.Append('\n');
                }

                // Block children within description item
                foreach (var nested in item.Children)
                {
                    if (nested is BlockNode nestedBlock)
                        RenderBlock(sb, nestedBlock);
                }
            }
        }
    }

    private void RenderDelimitedBlock(StringBuilder sb, DelimitedBlockNode block)
    {
        switch (block.BlockKind)
        {
            case DelimitedBlockKind.Source:
            case DelimitedBlockKind.Listing:
            case DelimitedBlockKind.Literal:
                AppendTitle(sb, block.Title);
                sb.Append(".nf\n");
                // Asciidoctor parity: tabs in verbatim content expand to 8 spaces
                // (default tabsize) so source code aligns the same way in any
                // man-page viewer regardless of its tab handling.
                sb.Append(EscapeBodyText(ExpandTabs(block.ShownContent, 8)));
                sb.Append('\n');
                sb.Append(".fi\n");
                break;

            case DelimitedBlockKind.Quote:
                sb.Append(".RS\n");
                if (block.Content is not null)
                {
                    sb.Append(".PP\n");
                    sb.Append(EscapeBodyText(block.Content));
                    sb.Append('\n');
                }
                foreach (var child in block.Children)
                {
                    if (child is BlockNode childBlock)
                        RenderBlock(sb, childBlock);
                }
                if (block.Attribution is not null)
                {
                    sb.Append(".PP\n\\(em ");
                    sb.Append(EscapeBodyText(block.Attribution));
                    sb.Append('\n');
                }
                sb.Append(".RE\n");
                break;

            case DelimitedBlockKind.Example:
                if (block.Title is not null)
                {
                    // Numbered "Example N. <title>" prefix matches Asciidoctor.
                    sb.Append(".PP\n\\fB");
                    sb.Append(EscapeBodyText(BlockCaption.For(block, _attributes, "example-caption", "Example", ref _nextExample)));
                    RenderTextAsInlines(sb, block.Title);
                    sb.Append("\\fP\n");
                }
                sb.Append(".RS\n");
                foreach (var child in block.Children)
                {
                    if (child is BlockNode childBlock)
                        RenderBlock(sb, childBlock);
                }
                sb.Append(".RE\n");
                break;

            case DelimitedBlockKind.Sidebar:
            case DelimitedBlockKind.Open:
                AppendTitle(sb, block.Title);
                sb.Append(".RS\n");
                foreach (var child in block.Children)
                {
                    if (child is BlockNode childBlock)
                        RenderBlock(sb, childBlock);
                }
                sb.Append(".RE\n");
                break;

            case DelimitedBlockKind.Verse:
                sb.Append(".nf\n");
                sb.Append(EscapeBodyText(ExpandTabs(block.ShownContent, 8)));
                sb.Append('\n');
                sb.Append(".fi\n");
                break;

            case DelimitedBlockKind.Passthrough:
                if (block.Content is not null)
                    sb.Append(block.ShownContent);
                break;
        }
    }

    private void RenderAdmonition(StringBuilder sb, AdmonitionNode admonition)
    {
        sb.Append(".PP\n\\fB");
        sb.Append(admonition.AdmonitionType.ToUpperInvariant());
        sb.Append(":\\fP ");
        if (admonition.Inlines.Count > 0)
        {
            RenderInlines(sb, admonition.Inlines);
            sb.Append('\n');
        }
        else if (admonition.Text is not null)
        {
            sb.Append(EscapeBodyText(admonition.Text));
            sb.Append('\n');
        }
        else
        {
            sb.Append('\n');
        }

        foreach (var child in admonition.Children)
        {
            if (child is BlockNode block)
                RenderBlock(sb, block);
        }
    }

    private void RenderBlockImage(StringBuilder sb, BlockImageNode image)
    {
        sb.Append(".PP\n[Image: ");
        sb.Append(EscapeBodyText(image.Alt.Length > 0 ? image.Alt : image.Target));
        sb.Append(" (");
        sb.Append(EscapeBodyText(image.Target));
        sb.Append(")]\n");
    }

    private void RenderTable(StringBuilder sb, TableNode table)
    {
        if (table.Title is not null)
        {
            sb.Append(".PP\n\\fB");
            RenderTextAsInlines(sb, table.Title);
            sb.Append("\\fP\n");
        }

        sb.Append(".nf\n");
        foreach (var child in table.Children)
        {
            if (child is TableRowNode row)
            {
                bool first = true;
                foreach (var cell in row.Children)
                {
                    if (cell is TableCellNode cellNode)
                    {
                        if (!first) sb.Append('\t');
                        sb.Append(EscapeBodyText(cellNode.Text));
                        first = false;
                    }
                }
                sb.Append('\n');
            }
        }
        sb.Append(".fi\n");
    }

    private void RenderStemBlock(StringBuilder sb, StemBlockNode stem)
    {
        if (stem.Title is not null)
        {
            sb.Append(".PP\n\\fB");
            RenderTextAsInlines(sb, stem.Title);
            sb.Append("\\fP\n");
        }
        sb.Append(".nf\n");
        sb.Append(EscapeBodyText(stem.Content));
        sb.Append('\n');
        sb.Append(".fi\n");
    }

    private void RenderBibliographyEntry(
        StringBuilder sb, BibliographyEntryNode entry)
    {
        sb.Append(".IP \"[");
        sb.Append(EscapeRoff(entry.RefId));
        sb.Append("]\" 6\n");
        if (entry.Inlines.Count > 0)
        {
            RenderInlines(sb, entry.Inlines);
            sb.Append('\n');
        }
        else
        {
            sb.Append(EscapeBodyText(entry.Text));
            sb.Append('\n');
        }
    }

    // Inline rendering, utilities, escaping -> ManRendererInlines.cs

    /// <summary>
    /// Escapes special characters for use inside roff quoted arguments.
    /// </summary>
    internal static string EscapeRoff(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '"':
                    sb.Append("\\(dq");
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Like <see cref="EscapeRoff"/> but additionally escapes hyphen-minus as \-.
    /// Used for the .TH name field where Asciidoctor writes hyphens explicitly so
    /// groff renders them as ASCII '-' rather than reflowing them as soft breaks.
    /// </summary>
    internal static string EscapeRoffWithHyphens(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"':  sb.Append("\\(dq"); break;
                case '-':  sb.Append("\\-"); break;
                default:   sb.Append(c); break;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Escapes text for use in roff body content (not inside quotes).
    /// Handles leading dots and apostrophes that would be interpreted as directives.
    /// </summary>
    internal static string EscapeBodyText(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        var sb = new StringBuilder(text.Length);
        bool lineStart = true;
        for (int i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (lineStart && (c == '.' || c == '\''))
            {
                sb.Append("\\&");
                sb.Append(c);
                lineStart = false;
            }
            else if (c == '\\')
            {
                sb.Append("\\\\");
                lineStart = false;
            }
            else if (c == '\n')
            {
                sb.Append('\n');
                lineStart = true;
            }
            else
            {
                // Asciidoctor maps Unicode typographic punctuation to roff escape
                // sequences so the man output stays portable across terminals that
                // can't render UTF-8 directly.
                switch (c)
                {
                    case '\u2018': sb.Append("\\(oq"); break; // left single quote
                    case '\u2019': sb.Append("\\(cq"); break; // right single quote / apostrophe
                    case '\u201C': sb.Append("\\(lq"); break; // left double quote
                    case '\u201D': sb.Append("\\(rq"); break; // right double quote
                    case '\u2014': sb.Append("\\(em"); break; // em dash
                    case '\u2013': sb.Append("\\(en"); break; // en dash
                    case '\u2026': sb.Append("\\&..."); break; // horizontal ellipsis
                    case '-':      sb.Append("\\-"); break;     // ASCII hyphen-minus
                    default:       sb.Append(c); break;
                }
                lineStart = false;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Expands tab characters to <paramref name="tabWidth"/> spaces, matching
    /// Asciidoctor's default verbatim-block behaviour. Required so source code
    /// indentation aligns identically across man-page viewers regardless of
    /// their tab-rendering settings.
    /// </summary>
    internal static string ExpandTabs(string text, int tabWidth)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf('\t') < 0)
            return text;
        var sb = new StringBuilder(text.Length);
        int col = 0;
        for (int i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\n')
            {
                sb.Append('\n');
                col = 0;
            }
            else if (c == '\t')
            {
                int spaces = tabWidth - (col % tabWidth);
                for (int s = 0; s < spaces; s++) sb.Append(' ');
                col += spaces;
            }
            else
            {
                sb.Append(c);
                col++;
            }
        }
        return sb.ToString();
    }
}
