using System.Text;
using System.Text.RegularExpressions;
using AdocNet;
using AdocNet.Ast;
using AdocNet.Parser;

namespace AdocNet.Converters.Html;

public sealed partial class HtmlRenderer
{
    /// <summary>
    /// Renders inline nodes when available, or falls back to escaped raw text.
    /// This supports both parser-produced nodes (with Inlines populated) and
    /// hand-constructed test nodes (with only Text/Title set).
    /// </summary>
    private void RenderInlines(StringBuilder sb, IReadOnlyList<InlineNode> inlines, string fallbackText, FootnoteState footnotes, HtmlRenderState state)
    {
        if (inlines.Count > 0)
        {
            foreach (var inline in inlines)
                RenderInline(sb, inline, footnotes, state);
        }
        else
        {
            EscapeTo(sb, fallbackText);
        }
    }

    private void RenderInline(StringBuilder sb, InlineNode node, FootnoteState footnotes, HtmlRenderState state)
    {
        if (TryRenderTemplate(sb, node, state))
            return;

        switch (node)
        {
            case HardBreakInlineNode hardBreak:
                sb.Append("<br>").Append(hardBreak.Value);
                break;

            case TextInlineNode text:
                EscapeTo(sb, text.Value);
                break;

            case EmphasisInlineNode emphasis:
                OpenSpan(sb, "em", emphasis.Id, emphasis.Roles);
                foreach (var child in emphasis.Children)
                    RenderInline(sb, child, footnotes, state);
                sb.Append("</em>");
                break;

            case StrongInlineNode strong:
                OpenSpan(sb, "strong", strong.Id, strong.Roles);
                foreach (var child in strong.Children)
                    RenderInline(sb, child, footnotes, state);
                sb.Append("</strong>");
                break;

            case MonospaceInlineNode monospace:
                OpenSpan(sb, "code", monospace.Id, monospace.Roles);
                foreach (var child in monospace.Children)
                    RenderInline(sb, child, footnotes, state);
                sb.Append("</code>");
                break;

            case HighlightInlineNode highlight:
                var highlightTag = highlight.Id is null && highlight.Roles is not { Count: > 0 } ? "mark" : "span";
                OpenSpan(sb, highlightTag, highlight.Id, highlight.Roles);
                foreach (var child in highlight.Children)
                    RenderInline(sb, child, footnotes, state);
                sb.Append("</").Append(highlightTag).Append('>');
                break;

            case LinkInlineNode link:
                sb.Append("<a href=\"");
                EscapeTo(sb, link.Url);
                sb.Append("\" class=\"bare\">");
                var displayUrl = state.DocumentAttributes.ContainsKey("hide-uri-scheme")
                    ? StripUriScheme(link.Url)
                    : link.Url;
                EscapeTo(sb, displayUrl);
                sb.Append("</a>");
                break;

            case InlineLinkMacroNode linkMacro:
            {
                // Without a text the link shows its address.
                bool isBare = linkMacro.IsBare || linkMacro.Label.Length == 0;
                bool nofollow = linkMacro.Options?.Contains("nofollow") == true;
                bool noopener = linkMacro.Window == "_blank" || linkMacro.Window is not null && linkMacro.Options?.Contains("noopener") == true;
                sb.Append("<a href=\"");
                EscapeTo(sb, linkMacro.Url);
                sb.Append('"');
                AppendAttribute(sb, "id", linkMacro.Id);
                AppendAttribute(sb, "class", !isBare ? linkMacro.Role : linkMacro.Role is null ? "bare" : "bare " + linkMacro.Role);
                AppendAttribute(sb, "title", linkMacro.Title);
                AppendAttribute(sb, "target", linkMacro.Window);
                AppendAttribute(sb, "rel", nofollow ? noopener ? "nofollow noopener" : "nofollow" : noopener ? "noopener" : null);
                sb.Append('>');
                if (isBare)
                {
                    EscapeTo(sb, state.DocumentAttributes.ContainsKey("hide-uri-scheme") ? StripUriScheme(linkMacro.Url) : linkMacro.Url);
                }
                else
                {
                    var labelInlines = InlineParser.ParseLabel(linkMacro.Label, state.DocumentAttributes);
                    RenderInlines(sb, labelInlines, linkMacro.Label, footnotes, state);
                }
                sb.Append("</a>");
                break;
            }

            case InlineImageNode inlineImage:
                sb.Append("<span");
                AppendAttribute(sb, "class", inlineImage.Role is null ? "image" : "image " + inlineImage.Role);
                sb.Append('>');
                OpenImageLink(sb, inlineImage.Link, inlineImage.Window);
                AppendImage(sb, inlineImage.Target, inlineImage.Alt, inlineImage.Width, inlineImage.Height, inlineImage.Title, state);
                sb.Append(inlineImage.Link is null ? "</span>" : "</a></span>");
                break;

            case SuperscriptInlineNode superscript:
                sb.Append("<sup>");
                EscapeTo(sb, superscript.Content);
                sb.Append("</sup>");
                break;

            case SubscriptInlineNode subscript:
                sb.Append("<sub>");
                EscapeTo(sb, subscript.Content);
                sb.Append("</sub>");
                break;

            case PassthroughInlineNode { Substitutions: SubstitutionKind.SpecialCharacters } literal:
                EscapeTo(sb, literal.Content);
                break;

            case PassthroughInlineNode passthrough:
                sb.Append(passthrough.Content);
                break;

            case CrossReferenceInlineNode xref:
                var resolvedId = state.References.Resolve(xref.Target);
                sb.Append("<a href=\"#");
                EscapeTo(sb, resolvedId);
                sb.Append("\">");
                if (xref.Label is not null)
                {
                    var xrefLabelInlines = InlineParser.ParseLabel(xref.Label, state.DocumentAttributes);
                    RenderInlines(sb, xrefLabelInlines, xref.Label, footnotes, state);
                }
                else
                {
                    var style = state.DocumentAttributes.TryGetValue("xrefstyle", out var given) ? given : null;
                    bool isChapter = style is not null && state.SectionNumbers.IsChapter(resolvedId);
                    var number = style is "full" or "short" ? state.SectionNumbers.Reference(resolvedId) : null;
                    if (number is not null) EscapeTo(sb, number);
                    if (number is null || style == "full")
                    {
                        if (number is not null) sb.Append(", ");
                        sb.Append(isChapter ? "<em>" : number is not null ? "&#8220;" : "");
                        RenderReferenceText(sb, resolvedId, footnotes, state);
                        sb.Append(isChapter ? "</em>" : number is not null ? "&#8221;" : "");
                    }
                }
                sb.Append("</a>");
                break;

            case InterDocumentXrefNode interXref:
                {
                    var attributes = state.DocumentAttributes;
                    var href = interXref.OutputPath(attributes.TryGetValue("relfilesuffix", out var suffix) || attributes.TryGetValue("outfilesuffix", out suffix) ? suffix : ".html");
                    if (interXref.IsSource && attributes.TryGetValue("relfileprefix", out var prefix)) href = prefix + href;
                    sb.Append("<a href=\"");
                    EscapeTo(sb, interXref.Id is null ? href : href + "#" + interXref.Id);
                    sb.Append('"');
                    AppendAttribute(sb, "class", interXref.Role);
                    AppendAttribute(sb, "target", interXref.Window);
                    AppendAttribute(sb, "rel", interXref.Window == "_blank" ? "noopener" : null);
                    sb.Append('>');
                    if (interXref.Label is not null)
                    {
                        var ixLabelInlines = InlineParser.ParseLabel(interXref.Label, state.DocumentAttributes);
                        RenderInlines(sb, ixLabelInlines, interXref.Label, footnotes, state);
                    }
                    else
                    {
                        EscapeTo(sb, href);
                    }
                    sb.Append("</a>");
                    break;
                }

            case FootnoteInlineNode when state.ReferenceDepth > 0:
                break; // its title has the footnote already

            case FootnoteInlineNode { Text: null, Inlines.Count: 0, Id: { } unknown } when !footnotes.Footnotes.Any(f => f.Id == unknown):
                sb.Append("<sup class=\"footnoteref red\" title=\"Unresolved footnote reference.\">[");
                EscapeTo(sb, unknown);
                sb.Append("]</sup>");
                break;

            case FootnoteInlineNode footnote:
            {
                var (num, isBackRef) = footnotes.Register(footnote);
                // Asciidoctor uses "footnoteref" class on back-references (no id),
                // and adds id="_footnote_NAME" on <sup> for named first references.
                sb.Append("<sup class=\"");
                sb.Append(isBackRef ? "footnoteref" : "footnote");
                sb.Append('"');
                if (!isBackRef && footnote.Id is not null)
                {
                    sb.Append(" id=\"_footnote_");
                    EscapeTo(sb, footnote.Id);
                    sb.Append('"');
                }
                sb.Append(">[<a");
                if (!isBackRef)
                {
                    sb.Append(" id=\"_footnoteref_");
                    sb.Append(num);
                    sb.Append('"');
                }
                sb.Append(" class=\"footnote\" href=\"#_footnotedef_");
                sb.Append(num);
                sb.Append("\" title=\"View footnote.\">");
                sb.Append(num);
                sb.Append("</a>]</sup>");
                break;
            }

            case InlineAnchorNode anchor:
                sb.Append("<a id=\"");
                EscapeTo(sb, anchor.Id);
                sb.Append("\"></a>");
                break;

            case StemInlineNode stemInline:
                if (state.StemRenderer?.Render(stemInline.Content, stemInline.StemType, display: false) is { } graphic)
                {
                    sb.Append(graphic.ToSvg(stemInline.Content));
                }
                else if (string.Equals(stemInline.StemType, "asciimath", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append("\\$");
                    EscapeTo(sb, stemInline.Content);
                    sb.Append("\\$");
                }
                else
                {
                    sb.Append("\\(");
                    EscapeTo(sb, stemInline.Content);
                    sb.Append("\\)");
                }
                break;

            case InlineMacroNode macro:
                RenderInlineMacro(sb, macro, state);
                break;

            case IndexTermNode indexTerm:
                // Visible index term: render all terms as comma-separated text
                for (int t = 0; t < indexTerm.Terms.Count; t++)
                {
                    if (t > 0) sb.Append(", ");
                    EscapeTo(sb, indexTerm.Terms[t]);
                }
                break;

            case IndexTermHiddenNode:
                // Hidden index term: renders nothing
                break;
        }
    }

    private static readonly Regex AnchorTags = new("</?a\\b[^>]*>", RegexOptions.CultureInvariant);

    /// <summary>The text of the target of a reference, without the links in it, or else <c>[id]</c>.</summary>
    private void RenderReferenceText(StringBuilder sb, string id, FootnoteState footnotes, HtmlRenderState state)
    {
        // A title can hold a reference, and that one lead back to it: Asciidoctor goes no deeper than one either.
        if (state.ReferenceDepth > 1 || state.References.For(id) is not { } text)
        {
            sb.Append('[');
            EscapeTo(sb, id);
            sb.Append(']');
            return;
        }
        state.ReferenceDepth++;
        int start = sb.Length;
        text = InlineParser.ExpandAttributes(text, state.DocumentAttributes, incrementCounters: false);
        RenderInlines(sb, InlineParser.ParseLabel(text, state.DocumentAttributes, macros: true), text, footnotes, state);
        state.ReferenceDepth--;
        var written = sb.ToString(start, sb.Length - start);
        if (written.Contains("<a", StringComparison.Ordinal))
        {
            sb.Length = start;
            sb.Append(AnchorTags.Replace(written, ""));
        }
    }

    private static void AppendAttribute(StringBuilder sb, string name, string? value)
    {
        if (value is null) return;
        sb.Append(' ').Append(name).Append("=\"");
        EscapeAttributeTo(sb, value);
        sb.Append('"');
    }

    private static void OpenSpan(StringBuilder sb, string tag, string? id, IReadOnlyList<string>? roles)
    {
        sb.Append('<').Append(tag);
        if (id is not null)
        {
            sb.Append(" id=\"");
            EscapeTo(sb, id);
            sb.Append('"');
        }
        if (roles is { Count: > 0 })
        {
            sb.Append(" class=\"");
            AppendRoles(sb, roles);
            sb.Append('"');
        }
        sb.Append('>');
    }

    private void RenderInlineMacro(StringBuilder sb, InlineMacroNode macro, HtmlRenderState state)
    {
        switch (macro.Name)
        {
            case "kbd":
                var keys = macro.Content.Split('+');
                if (keys.Length == 1)
                {
                    sb.Append("<kbd>");
                    EscapeTo(sb, keys[0].Trim());
                    sb.Append("</kbd>");
                }
                else
                {
                    sb.Append("<span class=\"keyseq\">");
                    for (int k = 0; k < keys.Length; k++)
                    {
                        if (k > 0) sb.Append('+');
                        sb.Append("<kbd>");
                        EscapeTo(sb, keys[k].Trim());
                        sb.Append("</kbd>");
                    }
                    sb.Append("</span>");
                }
                break;

            case "btn":
                sb.Append("<b class=\"button\">");
                EscapeTo(sb, macro.Content);
                sb.Append("</b>");
                break;

            case "menu":
            {
                // Asciidoctor markup: empty content renders a single menuref;
                // otherwise the content path is split on '>' into submenu items
                // (the final item is the menuitem), separated by a caret.
                if (string.IsNullOrWhiteSpace(macro.Content))
                {
                    sb.Append("<b class=\"menuref\">");
                    EscapeTo(sb, macro.Target);
                    sb.Append("</b>");
                }
                else
                {
                    var path = macro.Content.Split('>');
                    sb.Append("<span class=\"menuseq\"><b class=\"menu\">");
                    EscapeTo(sb, macro.Target);
                    sb.Append("</b>");
                    for (int k = 0; k < path.Length; k++)
                    {
                        sb.Append("&#160;<b class=\"caret\">&#8250;</b> <b class=\"");
                        sb.Append(k == path.Length - 1 ? "menuitem" : "submenu");
                        sb.Append("\">");
                        EscapeTo(sb, path[k].Trim());
                        sb.Append("</b>");
                    }
                    sb.Append("</span>");
                }
                break;
            }

            case "icon":
                RenderIconMacro(sb, macro, state);
                break;

            default:
                sb.Append("<span class=\"");
                EscapeTo(sb, macro.Name);
                sb.Append("\">");
                EscapeTo(sb, macro.Content);
                sb.Append("</span>");
                break;
        }
    }

    private static void RenderIconMacro(StringBuilder sb, InlineMacroNode macro, HtmlRenderState state)
    {
        var name = macro.Target.Length > 0 ? macro.Target : macro.Content;
        var attributes = BlockAttributes.Parse("[" + macro.Content + "]", shorthands: false)!;
        var icons = state.DocumentAttributes.GetValueOrDefault("icons");
        var alt = BlockParser.ImageText(Named("alt")) ?? AssetPath.ImageAlt("", name);
        var title = BlockParser.ImageText(attributes.Title);
        var link = Named("link");

        sb.Append("<span");
        AppendAttribute(sb, "class", string.Join(" ", new[] { "icon", Named("float"), Named("role") }.Where(v => !string.IsNullOrEmpty(v))));
        sb.Append('>');
        OpenImageLink(sb, link, Named("window"));
        if (string.Equals(icons, "font", StringComparison.OrdinalIgnoreCase))
        {
            var classes = "fa fa-" + name;
            if (attributes.Value("size", 1) is { } size) classes += " fa-" + size;
            if (Named("flip") is { } flip) classes += " fa-flip-" + flip;
            else if (Named("rotate") is { } rotate) classes += " fa-rotate-" + rotate;
            sb.Append("<i");
            AppendAttribute(sb, "class", classes);
            AppendAttribute(sb, "title", title);
            sb.Append("></i>");
        }
        else if (icons is not null)
        {
            var directory = state.DocumentAttributes.GetValueOrDefault("iconsdir", "./images/icons");
            sb.Append("<img");
            AppendAttribute(sb, "src", AssetPath.Image($"{name}.{state.DocumentAttributes.GetValueOrDefault("icontype", "png")}", directory));
            AppendAttribute(sb, "alt", alt);
            AppendAttribute(sb, "width", Named("width"));
            AppendAttribute(sb, "height", Named("height"));
            AppendAttribute(sb, "title", title);
            sb.Append('>');
        }
        else
        {
            sb.Append('[');
            EscapeTo(sb, alt);
            sb.Append("&#93;");
        }
        sb.Append(link is null ? "</span>" : "</a></span>");

        string? Named(string attribute) => attributes.Named.GetValueOrDefault(attribute);
    }
}
