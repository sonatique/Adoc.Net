using System.Text;
using System.Text.RegularExpressions;
using AdocNet;
using AdocNet.Ast;
using AdocNet.Parser;

namespace AdocNet.Converters.Html;

public sealed partial class HtmlRenderer
{
    /// <summary>Opens the div of a block, with its class, its roles and its id.</summary>
    private static void OpenBlock(StringBuilder sb, BlockNode block, string cssClass)
    {
        sb.Append("<div");
        AppendRoleClasses(sb, block, cssClass);
        AppendId(sb, block.Id);
        sb.Append(">\n");
    }

    private static void AppendId(StringBuilder sb, string? id)
    {
        if (id is null) return;
        sb.Append(" id=\"");
        EscapeTo(sb, id);
        sb.Append('"');
    }

    /// <summary>Appends the title of a block, if it has one, with its caption in front.</summary>
    private void AppendTitle(StringBuilder sb, string? title, FootnoteState footnotes, HtmlRenderState state, string caption = "")
    {
        if (title is null) return;
        sb.Append("<div class=\"title\">");
        AppendTitleText(sb, title, footnotes, state, caption);
        sb.Append("</div>\n");
    }

    private void AppendTitleText(StringBuilder sb, string title, FootnoteState footnotes, HtmlRenderState state, string caption = "")
    {
        EscapeTo(sb, caption);
        RenderInlines(sb, InlineParser.Parse(title, SubstitutionKind.Normal, state.DocumentAttributes), title, footnotes, state);
    }

    private void RenderParagraph(StringBuilder sb, ParagraphNode paragraph, FootnoteState footnotes, HtmlRenderState state)
    {
        // Asciidoctor always emits a <div class="paragraph"> wrapper around every paragraph.
        OpenBlock(sb, paragraph, "paragraph");
        AppendTitle(sb, paragraph.Title, footnotes, state);
        sb.Append("<p>");
        AppendParagraphText(sb, paragraph, footnotes, state);
        sb.Append("</p>\n");
        sb.Append("</div>\n");
    }

    private void AppendParagraphText(StringBuilder sb, ParagraphNode paragraph, FootnoteState footnotes, HtmlRenderState state)
    {
        if (paragraph.HasHardbreaks)
        {
            // Render inlines into a temporary buffer, then replace \n with <br>\n, except after a
            // <br> already rendered for a HardBreakInlineNode.
            var inlineSb = new StringBuilder();
            RenderInlines(inlineSb, paragraph.Inlines, paragraph.Text, footnotes, state);
            var rendered = inlineSb.ToString();
            var parts = rendered.Split('\n');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0)
                    sb.Append(parts[i - 1].EndsWith("<br>", StringComparison.Ordinal) ? "\n" : "<br>\n");
                sb.Append(parts[i]);
            }
        }
        else
        {
            RenderInlines(sb, paragraph.Inlines, paragraph.Text, footnotes, state);
        }
    }

    private void RenderDelimitedBlock(StringBuilder sb, DelimitedBlockNode block, bool useIconFont, FootnoteState footnotes, SectionNumberingContext secCtx, HtmlRenderState state)
    {
        // Collapsible blocks wrap in <details>/<summary>.
        if (block.IsCollapsible)
        {
            sb.Append("<details");
            AppendRoleClasses(sb, block);
            AppendId(sb, block.Id);
            sb.Append(block.IsOpen ? " open>\n" : ">\n");
            sb.Append("<summary class=\"title\">");
            AppendTitleText(sb, block.Title ?? "Details", footnotes, state);
            sb.Append("</summary>\n<div class=\"content\">\n");
            RenderChildBlocks(sb, block.Children, useIconFont, footnotes, secCtx, state);
            sb.Append("</div>\n</details>\n");
            return;
        }

        switch (block.BlockKind)
        {
            case DelimitedBlockKind.Literal or DelimitedBlockKind.Listing or DelimitedBlockKind.Source:
                bool literal = block.BlockKind == DelimitedBlockKind.Literal;
                OpenBlock(sb, block, literal ? "literalblock" : "listingblock");
                if (block.Title is not null)
                    AppendTitle(sb, block.Title, footnotes, state,
                        literal ? "" : BlockCaption.For(block, state.DocumentAttributes, "listing-caption", null, ref state.ListingCounter));
                sb.Append("<div class=\"content\">\n");
                if (block.BlockKind == DelimitedBlockKind.Source)
                {
                    RenderSourceContent(sb, block, footnotes, state);
                }
                else
                {
                    sb.Append("<pre>");
                    RenderVerbatimContent(sb, block, footnotes, state);
                    sb.Append("</pre>\n");
                }
                sb.Append("</div>\n</div>\n");
                // The callout list is a sibling of the outer div (Asciidoctor behavior).
                RenderCallouts(sb, block, useIconFont, footnotes, state);
                break;

            case DelimitedBlockKind.Example:
                OpenBlock(sb, block, "exampleblock");
                if (block.Title is not null)
                    AppendTitle(sb, block.Title, footnotes, state,
                        BlockCaption.For(block, state.DocumentAttributes, "example-caption", "Example", ref state.ExampleCounter));
                RenderBlockContent(sb, block, "content", useIconFont, footnotes, secCtx, state);
                sb.Append("</div>\n");
                break;

            case DelimitedBlockKind.Quote:
                RenderQuote(sb, block, "quoteblock", useIconFont, footnotes, secCtx, state);
                break;

            case DelimitedBlockKind.Sidebar:
                // Asciidoctor places the title inside <div class="content"> for sidebars.
                OpenBlock(sb, block, "sidebarblock");
                sb.Append("<div class=\"content\">\n");
                AppendTitle(sb, block.Title, footnotes, state);
                RenderContent(sb, block, useIconFont, footnotes, secCtx, state);
                sb.Append("</div>\n</div>\n");
                break;

            case DelimitedBlockKind.Passthrough:
                RenderPassthrough(sb, block, footnotes, state);
                break;

            case DelimitedBlockKind.Open:
                if (string.Equals(block.Style, "abstract", StringComparison.OrdinalIgnoreCase))
                {
                    RenderQuote(sb, block, "quoteblock abstract", useIconFont, footnotes, secCtx, state);
                    break;
                }
                OpenBlock(sb, block, block.Style is null ? "openblock" : "openblock " + block.Style);
                AppendTitle(sb, block.Title, footnotes, state);
                RenderBlockContent(sb, block, "content", useIconFont, footnotes, secCtx, state);
                sb.Append("</div>\n");
                break;

            case DelimitedBlockKind.Verse:
                OpenBlock(sb, block, "verseblock");
                AppendTitle(sb, block.Title, footnotes, state);
                sb.Append("<pre class=\"content\">");
                var verse = block.Content ?? string.Empty;
                RenderInlines(sb, InlineParser.Parse(verse, block.Substitutions ?? SubstitutionKind.Normal, state.DocumentAttributes), verse, footnotes, state);
                sb.Append("</pre>\n");
                AppendAttribution(sb, block);
                sb.Append("</div>\n");
                break;
        }
    }

    private void RenderBlockContent(StringBuilder sb, DelimitedBlockNode block, string cssClass, bool useIconFont, FootnoteState footnotes, SectionNumberingContext secCtx, HtmlRenderState state)
    {
        sb.Append("<div class=\"").Append(cssClass).Append("\">\n");
        RenderContent(sb, block, useIconFont, footnotes, secCtx, state);
        sb.Append("</div>\n");
    }

    /// <summary>Renders the blocks inside a block, or its text when it is a paragraph with a style (<c>[quote]</c>, <c>[sidebar]</c>).</summary>
    private void RenderContent(StringBuilder sb, DelimitedBlockNode block, bool useIconFont, FootnoteState footnotes, SectionNumberingContext secCtx, HtmlRenderState state)
    {
        if (block.Content is null || block.Children.Count > 0)
        {
            RenderChildBlocks(sb, block.Children, useIconFont, footnotes, secCtx, state);
            return;
        }
        RenderInlines(sb, InlineParser.Parse(block.Content, block.Substitutions ?? SubstitutionKind.Normal, state.DocumentAttributes), block.Content, footnotes, state);
        sb.Append('\n');
    }

    private void RenderQuote(StringBuilder sb, DelimitedBlockNode block, string cssClass, bool useIconFont, FootnoteState footnotes, SectionNumberingContext secCtx, HtmlRenderState state)
    {
        OpenBlock(sb, block, cssClass);
        AppendTitle(sb, block.Title, footnotes, state);
        sb.Append("<blockquote>\n");
        RenderContent(sb, block, useIconFont, footnotes, secCtx, state);
        sb.Append("</blockquote>\n");
        AppendAttribution(sb, block);
        sb.Append("</div>\n");
    }

    private static void AppendAttribution(StringBuilder sb, DelimitedBlockNode block)
    {
        if (block.Attribution is null && block.CitationSource is null) return;
        sb.Append("<div class=\"attribution\">\n");
        if (block.Attribution is not null)
        {
            // Use HTML entity for em-dash (matches asciidoctor's output)
            sb.Append("&#8212; ");
            EscapeTo(sb, block.Attribution);
            if (block.CitationSource is not null) sb.Append("<br>\n");
        }
        if (block.CitationSource is not null)
        {
            sb.Append("<cite>");
            EscapeTo(sb, block.CitationSource);
            sb.Append("</cite>");
        }
        sb.Append("\n</div>\n");
    }

    /// <summary>Writes a passthrough block as it is, or with the substitutions its <c>subs</c> attribute asks for.</summary>
    private void RenderPassthrough(StringBuilder sb, DelimitedBlockNode block, FootnoteState footnotes, HtmlRenderState state)
    {
        var content = block.Content ?? string.Empty;
        var subs = block.Substitutions ?? SubstitutionKind.None;
        AppendSubstituted(sb, content, subs, footnotes, state);
        sb.Append('\n');
    }

    /// <summary>Appends text with <paramref name="subs"/> applied; without special characters among them its markup is kept.</summary>
    private void AppendSubstituted(StringBuilder sb, string content, SubstitutionKind subs, FootnoteState footnotes, HtmlRenderState state, string? language = null)
    {
        if ((subs & ~(SubstitutionKind.Attributes | SubstitutionKind.SpecialCharacters)) == SubstitutionKind.None)
        {
            if (subs.HasFlag(SubstitutionKind.Attributes)) content = ExpandAttributes(content, state.DocumentAttributes);
            if (subs.HasFlag(SubstitutionKind.SpecialCharacters)) AppendCode(sb, content, language);
            else sb.Append(content);
            return;
        }
        RenderInlines(sb, InlineParser.Parse(content, subs, state.DocumentAttributes), content, footnotes, state);
    }

    private void RenderSourceContent(StringBuilder sb, DelimitedBlockNode block, FootnoteState footnotes, HtmlRenderState state)
    {
        // Resolve effective language: explicit > :source-language: attribute > null.
        var effectiveLang = block.Language;
        if (effectiveLang is null)
            state.DocumentAttributes.TryGetValue("source-language", out effectiveLang);

        // Asciidoctor adds highlightjs/hljs classes when source-highlighter is set.
        bool useHighlightJs = state.DocumentAttributes.TryGetValue("source-highlighter", out var highlighter)
            && highlighter is "highlight.js" or "highlightjs";

        sb.Append(useHighlightJs ? "<pre class=\"highlight highlightjs\"><code" : "<pre class=\"highlight\"><code");
        if (effectiveLang is not null)
        {
            sb.Append(useHighlightJs ? " class=\"hljs language-" : " class=\"language-");
            EscapeTo(sb, effectiveLang);
            sb.Append("\" data-lang=\"");
            EscapeTo(sb, effectiveLang);
            sb.Append('"');
        }
        sb.Append('>');

        // Parse highlight line numbers if specified
        var highlightLines = block.Highlight is not null
            ? ParseHighlightLines(block.Highlight) : null;

        // Use server-side syntax highlighting when available and enabled
        var colored = !useHighlightJs && state.EnableSyntaxHighlighting
            && effectiveLang is not null
            && Highlighting.SyntaxTokenizer.IsLanguageSupported(effectiveLang) ? effectiveLang : null;

        RenderVerbatimContent(sb, block, footnotes, state, colored, highlightLines);

        sb.Append("</code></pre>\n");
    }

    /// <summary>Renders the callout list that explains the markers of a listing, when one stands below it.</summary>
    private void RenderCallouts(StringBuilder sb, DelimitedBlockNode block, bool useIconFont, FootnoteState footnotes, HtmlRenderState state)
    {
        // An entry without text is a marker that no list explains.
        if (block.Callouts is null || block.Callouts.All(e => e.Text.Length == 0)) return;
        sb.Append(useIconFont ? "<div class=\"colist arabic\">\n<table>\n" : "<div class=\"colist arabic\">\n<ol>\n");
        int number = 0;
        foreach (var entry in block.Callouts)
        {
            if (entry.Text.Length == 0) continue;
            OpenCallout(sb, ++number, useIconFont);
            RenderInlines(sb, entry.Inlines, entry.Text, footnotes, state);
            if (!useIconFont) sb.Append("</p>\n");
            CloseCallout(sb, useIconFont);
        }
        sb.Append(useIconFont ? "</table>\n</div>\n" : "</ol>\n</div>\n");
    }

    private void RenderAdmonition(StringBuilder sb, AdmonitionNode admonition, bool useIconFont, FootnoteState footnotes, SectionNumberingContext secCtx, HtmlRenderState state)
    {
        var typeLower = admonition.AdmonitionType.ToLowerInvariant();
        OpenBlock(sb, admonition, "admonitionblock " + typeLower);
        sb.Append("<table>\n<tr>\n");

        // Icon / label cell
        sb.Append("<td class=\"icon\">\n");
        // Asciidoctor writes the caption as is ("Note", "Hinweis"); its stylesheet shows it in capitals.
        var caption = admonition.Caption(state.DocumentAttributes);
        if (useIconFont)
        {
            sb.Append("<i class=\"fa icon-");
            sb.Append(typeLower);
            sb.Append("\" title=\"");
            EscapeTo(sb, caption);
            sb.Append("\"></i>\n");
        }
        else
        {
            sb.Append("<div class=\"title\">");
            EscapeTo(sb, caption);
            sb.Append("</div>\n");
        }
        sb.Append("</td>\n");

        // Content cell
        sb.Append("<td class=\"content\">\n");
        AppendTitle(sb, admonition.Title, footnotes, state);
        if (admonition.Children.Count > 0)
        {
            // Block admonition -- render children.
            foreach (var child in admonition.Children)
                RenderBlock(sb, child, useIconFont, footnotes, secCtx, state);
        }
        else
        {
            // Inline admonition -- render content directly (no <p> wrapper).
            // Asciidoctor outputs bare text inside <td class="content"> for
            // single-line admonitions like "NOTE: text".
            RenderInlines(sb, admonition.Inlines, admonition.Text ?? string.Empty, footnotes, state);
            sb.Append('\n');
        }
        sb.Append("</td>\n");

        sb.Append("</tr>\n</table>\n");
        sb.Append("</div>\n");
    }

    // RenderVideo, RenderAudio -> HtmlImageRenderer.cs
    // RenderIndex -> HtmlDocumentRenderer.cs

    /// <summary>
    /// Writes code escaped, and with a language each non-plain token in a &lt;span class="hl-XX"&gt;
    /// element. A token over several lines has one on each line, so the result can be cut into lines.
    /// </summary>
    private static void AppendCode(StringBuilder sb, string content, string? language)
    {
        foreach (var token in Highlighting.SyntaxTokenizer.Tokenize(content, language))
        {
            var cssClass = Highlighting.SyntaxTokenizer.GetCssClass(token.Kind);
            if (cssClass is null)
            {
                EscapeTo(sb, token.Text);
                continue;
            }
            var lines = token.Text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) sb.Append('\n');
                if (lines[i].Length == 0) continue;
                sb.Append("<span class=\"").Append(cssClass).Append("\">");
                EscapeTo(sb, lines[i]);
                sb.Append("</span>");
            }
        }
    }

    /// <summary>
    /// Renders the text of a listing with its substitutions, its callout numbers at the ends of their lines and its
    /// highlighted lines marked.
    /// </summary>
    private void RenderVerbatimContent(StringBuilder sb, DelimitedBlockNode block, FootnoteState footnotes, HtmlRenderState state,
        string? language = null, HashSet<int>? highlightLines = null)
    {
        var callouts = block.Callouts?.Where(c => c.LineNumber >= 0).OrderBy(c => c.Order).ToLookup(c => c.LineNumber);
        var content = block.Content ?? string.Empty;
        if (callouts is not { Count: > 0 } && highlightLines is not { Count: > 0 })
        {
            AppendVerbatim(sb, content, block.Substitutions, footnotes, state, language);
            return;
        }

        // With font icons a number is an icon, and the comment sign before it is left out.
        bool iconsFont = state.DocumentAttributes.GetValueOrDefault("icons") == "font";
        string[] lines;
        string[]? spaces = null;
        if (iconsFont && callouts is not null)
        {
            lines = content.Split('\n');
            spaces = new string[lines.Length];
            for (int i = 0; i < lines.Length; i++)
                if (callouts[i].FirstOrDefault() is { } first)
                    (lines[i], spaces[i]) = first.WithoutCommentSign(lines[i]);
            content = string.Join("\n", lines);
        }

        var html = new StringBuilder();
        AppendVerbatim(html, content, block.Substitutions, footnotes, state, language);
        lines = html.ToString().Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) sb.Append('\n');
            bool isHighlighted = highlightLines?.Contains(i + 1) == true;
            if (isHighlighted) sb.Append("<span class=\"highlight\">");
            sb.Append(lines[i]);
            if (isHighlighted) sb.Append("</span>");
            if (callouts is null) continue;
            var space = spaces?.ElementAtOrDefault(i);
            foreach (var callout in callouts[i])
            {
                sb.Append(space ?? callout.Space);
                space = null;
                sb.Append(iconsFont ? $"<i class=\"conum\" data-value=\"{callout.Number}\"></i><b>({callout.Number})</b>"
                    : callout.IsXml ? $"&lt;!--<b class=\"conum\">({callout.Number})</b>--&gt;"
                    : $"<b class=\"conum\">({callout.Number})</b>");
            }
        }
    }

    private void AppendVerbatim(StringBuilder sb, string content, SubstitutionKind? substitutions, FootnoteState footnotes, HtmlRenderState state, string? language)
    {
        if ((substitutions ?? SubstitutionKind.Verbatim) == SubstitutionKind.Verbatim)
            AppendCode(sb, content, language);
        else
            AppendSubstituted(sb, content, substitutions!.Value, footnotes, state, language);
    }

    // Cached, compiled once. The previous static Regex.Replace(text, pattern, …)
    // re-parsed the pattern on every verbatim block that requested attribute subs.
    private static readonly Regex s_attributeRefRegex = new(@"\{(\w[\w-]*)\}", RegexOptions.Compiled);

    private static string ExpandAttributes(string text, IReadOnlyDictionary<string, string> attributes)
    {
        if (!text.Contains('{')) return text;

        return s_attributeRefRegex.Replace(text, match =>
        {
            var name = match.Groups[1].Value;
            return attributes.TryGetValue(name, out var value) ? value : match.Value;
        });
    }

    /// <summary>
    /// Parses a highlight range string like "1,3,5-7" into a set of 1-based line numbers.
    /// </summary>
    private static HashSet<int> ParseHighlightLines(string spec)
    {
        var result = new HashSet<int>();
        foreach (var part in spec.Split(','))
        {
            var trimmed = part.Trim();
            var dashIdx = trimmed.IndexOf('-');
            if (dashIdx > 0 && int.TryParse(trimmed[..dashIdx], out var start)
                && int.TryParse(trimmed[(dashIdx + 1)..], out var end))
            {
                for (int n = start; n <= end; n++)
                    result.Add(n);
            }
            else if (int.TryParse(trimmed, out var single))
            {
                result.Add(single);
            }
        }
        return result;
    }
}
