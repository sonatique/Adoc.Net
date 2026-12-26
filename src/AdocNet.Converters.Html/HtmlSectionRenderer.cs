using System.Text;
using System.Text.RegularExpressions;
using AdocNet;
using AdocNet.Ast;
using AdocNet.Parser;

namespace AdocNet.Converters.Html;

public sealed partial class HtmlRenderer
{
    private void RenderSection(StringBuilder sb, SectionNode section, bool useIconFont, FootnoteState footnotes, HtmlRenderState state)
    {
        // Level 0 = = (book parts) -> <h1>, Level 1 = == -> <h2>, etc.
        var tag = section.Level switch
        {
            0 => "h1",
            1 => "h2",
            2 => "h3",
            3 => "h4",
            4 => "h5",
            _ => "h6",
        };

        // Discrete headings: bare heading element, no wrapper div.
        // class="discrete" (or "float") marks the heading as a floating title.
        if (section.IsDiscrete)
        {
            sb.Append('<');
            sb.Append(tag);
            if (section.Id is not null)
            {
                sb.Append(" id=\"");
                EscapeTo(sb, section.Id);
                sb.Append('"');
            }
            AppendRoleClasses(sb, section, section.Style ?? "discrete");
            sb.Append('>');
            RenderInlines(sb, section.TitleInlines, section.Title, footnotes, state);
            sb.Append("</");
            sb.Append(tag);
            sb.Append(">\n");
            RenderChildBlocks(sb, section.Children, useIconFont, footnotes, state);
            return;
        }

        // Non-discrete sections: <div class="sectN [roles]"> wrapper. A book part has none, and its class on the heading.
        bool isPart = section.Level == 0;
        if (!isPart)
        {
            sb.Append("<div");
            AppendRoleClasses(sb, section, "sect" + section.Level);
            sb.Append(">\n");
        }

        // Heading tag with id
        sb.Append('<');
        sb.Append(tag);
        if (section.Id is not null)
        {
            sb.Append(" id=\"");
            EscapeTo(sb, section.Id);
            sb.Append('"');
        }
        if (isPart) AppendRoleClasses(sb, section, "sect0");
        sb.Append('>');

        // :sectanchors: — anchor icon before heading content, or behind it
        var anchors = section.Id is not null && state.DocumentAttributes.TryGetValue("sectanchors", out var place) ? place : null;
        if (anchors is not (null or "after")) AppendAnchor();
        // :sectlinks: — wrap heading content in self-link
        var sectlinkId = section.Id is not null && state.DocumentAttributes.ContainsKey("sectlinks")
            ? section.Id : null;
        if (sectlinkId is not null)
        {
            sb.Append("<a class=\"link\" href=\"#");
            EscapeTo(sb, sectlinkId);
            sb.Append("\">");
        }
        if (state.SectionNumbers.Before(section) is { } number) EscapeTo(sb, number);
        RenderInlines(sb, section.TitleInlines, section.Title, footnotes, state);
        if (sectlinkId is not null)
            sb.Append("</a>");
        if (anchors == "after") AppendAnchor();
        sb.Append("</");
        sb.Append(tag);
        sb.Append(">\n");

        // Level-1 sections (sect1) wrap children in <div class="sectionbody">.
        // Level 2+ sections render children directly inside the sectN div.
        if (section.Level == 1)
        {
            sb.Append("<div class=\"sectionbody\">\n");
            RenderChildBlocks(sb, section.Children, useIconFont, footnotes, state);
            sb.Append("</div>\n");
        }
        else
        {
            int intro = isPart && state.IsBook ? section.PartIntroLength : 0;
            if (intro > 0)
            {
                sb.Append("<div class=\"openblock partintro\">\n<div class=\"content\">\n");
                RenderChildBlocks(sb, section.Children.Take(intro).ToList(), useIconFont, footnotes, state);
                sb.Append("</div>\n</div>\n");
            }
            RenderChildBlocks(sb, intro > 0 ? section.Children.Skip(intro).ToList() : section.Children, useIconFont, footnotes, state);
        }

        if (!isPart) sb.Append("</div>\n");

        void AppendAnchor()
        {
            sb.Append("<a class=\"anchor\" href=\"#");
            EscapeTo(sb, section.Id!);
            sb.Append("\"></a>");
        }
    }

    private void RenderToc(StringBuilder sb, TocNode toc, FootnoteState footnotes, HtmlRenderState state, string cssClass = "toc")
    {
        bool isMacro = toc.Placement == TocPlacement.Macro;
        if (toc.Entries.Count == 0)
        {
            // toc::[] shows nothing unless :toc: macro asks for it.
            if (isMacro) sb.Append("<!-- toc disabled -->\n");
            return;
        }

        sb.Append("<div id=\"");
        EscapeTo(sb, toc.Id ?? "toc");
        sb.Append('"');
        AppendRoleClasses(sb, toc, toc.Roles.Count > 0 ? null : cssClass);
        sb.Append(">\n<div id=\"");
        EscapeTo(sb, toc.Id ?? "toc");
        sb.Append(isMacro ? "title\" class=\"title\">" : "title\">");
        EscapeTo(sb, state.DocumentAttributes.TryGetValue("toc-title", out var title) ? title : "Table of Contents");
        sb.Append("</div>\n");
        RenderTocEntries(sb, toc.Entries, footnotes, state);
        sb.Append("</div>\n");
    }

    private void RenderTocEntries(StringBuilder sb, IReadOnlyList<TocEntry> entries, FootnoteState footnotes, HtmlRenderState state)
    {
        // Asciidoctor emits sectlevelN classes on TOC <ul> elements.
        sb.Append("<ul class=\"sectlevel").Append(entries[0].Level).Append("\">\n");
        foreach (var entry in entries)
        {
            sb.Append("<li><a href=\"#");
            EscapeTo(sb, entry.Id);
            sb.Append("\">");
            if (state.SectionNumbers.Before(entry) is { } number) EscapeTo(sb, number);
            if (entry.TitleInlines.Count == 0)
            {
                EscapeTo(sb, entry.Title);
            }
            else
            {
                var html = new StringBuilder();
                foreach (var inline in entry.TitleInlines)
                {
                    // A footnote is numbered where the title stands.
                    if (inline is not FootnoteInlineNode) RenderInline(html, inline, footnotes, state);
                }
                // A link cannot hold another one.
                sb.Append(AnchorTag.Replace(html.ToString(), ""));
            }
            sb.Append("</a>");
            if (entry.Children.Count > 0)
            {
                sb.Append('\n');
                RenderTocEntries(sb, entry.Children, footnotes, state);
            }
            sb.Append("</li>\n");
        }
        sb.Append("</ul>\n");
    }

    private static readonly Regex AnchorTag = new(@"<(?:a\b[^>]*|/a)>", RegexOptions.CultureInvariant);
}
