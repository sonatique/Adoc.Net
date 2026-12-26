using System.Text;
using AdocNet;
using AdocNet.Ast;

namespace AdocNet.Converters.Html;

public sealed partial class HtmlRenderer
{
    private void RenderList(StringBuilder sb, ListNode list, bool useIconFont, FootnoteState footnotes, SectionNumberingContext secCtx, HtmlRenderState state, int orderedListDepth)
    {
        if (list.ListKind == ListKind.Callout)
        {
            RenderCalloutList(sb, list, useIconFont, footnotes, secCtx, state);
            return;
        }

        bool ordered = list.ListKind == ListKind.Ordered;
        bool isChecklist = !ordered && list.Children.OfType<ListItemNode>().Any(i => i.Checked is not null);

        // An ordered list without a style takes the one of its depth.
        var style = ordered ? list.ListStyle ?? orderedListDepth switch
        {
            1 => "loweralpha",
            2 => "lowerroman",
            _ => "arabic",
        } : list.ListStyle;
        int nextDepth = ordered ? orderedListDepth + 1 : orderedListDepth;

        // IDs and roles go on the outer div, not on the inner <ul>/<ol>.
        var cssClass = ordered ? "olist" : isChecklist ? "ulist checklist" : "ulist";
        OpenBlock(sb, list, style is null ? cssClass : cssClass + " " + style);
        AppendTitle(sb, list.Title, footnotes, state);

        sb.Append(ordered ? "<ol" : "<ul");
        if (isChecklist || style is not null)
        {
            sb.Append(" class=\"");
            EscapeTo(sb, isChecklist ? "checklist" : style!);
            sb.Append('"');
        }
        if (ordered)
        {
            if (list.Start is not null)
                sb.Append(" start=\"").Append(list.Start.Value).Append('"');
            var typeValue = style switch
            {
                "loweralpha" => "a",
                "upperalpha" => "A",
                "lowerroman" => "i",
                "upperroman" => "I",
                _ => null,
            };
            if (typeValue is not null)
                sb.Append(" type=\"").Append(typeValue).Append('"');
        }
        sb.Append(">\n");

        foreach (var child in list.Children)
        {
            if (child is ListItemNode item)
                RenderListItem(sb, item, useIconFont, footnotes, secCtx, state, nextDepth);
        }

        sb.Append(ordered ? "</ol>\n" : "</ul>\n");
        sb.Append("</div>\n");
    }

    private void RenderListItem(StringBuilder sb, ListItemNode item, bool useIconFont, FootnoteState footnotes, SectionNumberingContext secCtx, HtmlRenderState state, int orderedListDepth)
    {
        // Asciidoctor always wraps list item text in <p>
        sb.Append("<li>\n<p>");
        if (item.Checked is { } isChecked)
        {
            // Asciidoctor uses Unicode check/cross marks, not <input> checkboxes
            sb.Append(useIconFont
                ? isChecked ? "<i class=\"fa fa-check-square-o\"></i> " : "<i class=\"fa fa-square-o\"></i> "
                : isChecked ? "&#10003; " : "&#10063; ");
        }
        RenderInlines(sb, item.Inlines, item.Text, footnotes, state);
        sb.Append("</p>\n");

        // Nested lists and continuation blocks are children of the list item.
        RenderItemBlocks(sb, item, useIconFont, footnotes, secCtx, state, orderedListDepth);
        sb.Append("</li>\n");
    }

    private void RenderItemBlocks(StringBuilder sb, AstNode item, bool useIconFont, FootnoteState footnotes, SectionNumberingContext secCtx, HtmlRenderState state, int orderedListDepth = 0)
    {
        foreach (var child in item.Children)
        {
            // RenderBlock starts at depth 0; a nested list goes on from the depth of this one.
            if (child is not ListNode nestedList)
                RenderBlock(sb, child, useIconFont, footnotes, secCtx, state);
            else if (!TryRenderTemplate(sb, child, state))
                RenderList(sb, nestedList, useIconFont, footnotes, secCtx, state, orderedListDepth);
        }
    }

    /// <summary>
    /// Renders a callout list. With icons Asciidoctor writes a table, whose first column holds the numbers.
    /// </summary>
    private void RenderCalloutList(StringBuilder sb, ListNode list, bool useIconFont, FootnoteState footnotes, SectionNumberingContext secCtx, HtmlRenderState state)
    {
        OpenBlock(sb, list, "colist " + (list.ListStyle ?? "arabic"));
        AppendTitle(sb, list.Title, footnotes, state);
        sb.Append(useIconFont ? "<table>\n" : "<ol>\n");
        int number = 0;
        foreach (var child in list.Children)
        {
            if (child is not ListItemNode item) continue;
            OpenCallout(sb, ++number, useIconFont);
            RenderInlines(sb, item.Inlines, item.Text, footnotes, state);
            if (!useIconFont) sb.Append("</p>\n");
            else if (item.Children.Count > 0) sb.Append('\n');
            RenderItemBlocks(sb, item, useIconFont, footnotes, secCtx, state);
            CloseCallout(sb, useIconFont);
        }
        sb.Append(useIconFont ? "</table>\n</div>\n" : "</ol>\n</div>\n");
    }

    private static void OpenCallout(StringBuilder sb, int number, bool useIconFont)
    {
        if (useIconFont)
            sb.Append("<tr>\n<td><i class=\"conum\" data-value=\"").Append(number).Append("\"></i><b>").Append(number).Append("</b></td>\n<td>");
        else
            sb.Append("<li>\n<p>");
    }

    private static void CloseCallout(StringBuilder sb, bool useIconFont)
        => sb.Append(useIconFont ? "</td>\n</tr>\n" : "</li>\n");

    private void RenderDescriptionList(StringBuilder sb, DescriptionListNode list, bool useIconFont, FootnoteState footnotes, SectionNumberingContext secCtx, HtmlRenderState state)
    {
        bool qanda = list.Style == "qanda", horizontal = list.Style == "horizontal";
        OpenBlock(sb, list, qanda ? "qlist qanda" : horizontal ? "hdlist" : list.Style is null ? "dlist" : "dlist " + list.Style);
        AppendTitle(sb, list.Title, footnotes, state);
        sb.Append(qanda ? "<ol>\n" : horizontal ? "<table>\n" : "<dl>\n");
        foreach (var child in list.Children)
        {
            if (child is not DescriptionItemNode item) continue;

            sb.Append(qanda ? "<li>\n" : horizontal ? "<tr>\n<td class=\"hdlist1\">\n" : "");
            for (int t = 0; t < item.Terms.Count; t++)
            {
                if (horizontal)
                    sb.Append(t > 0 ? "<br>\n" : "");
                else
                    sb.Append(qanda ? "<p><em>" : list.Style is null ? "<dt class=\"hdlist1\">" : "<dt>");
                RenderInlines(sb, item.AllTermInlines is { } all && t < all.Count ? all[t] : t == 0 ? item.TermInlines : [], item.Terms[t], footnotes, state);
                sb.Append(qanda ? "</em></p>\n" : horizontal ? "\n" : "</dt>\n");
            }

            bool hasText = item.DescriptionInlines.Count > 0 || !string.IsNullOrEmpty(item.Description);
            // Asciidoctor writes no <dd> for a term without a description.
            bool hasBody = hasText || item.Children.Count > 0;
            if (horizontal) sb.Append("</td>\n<td class=\"hdlist2\">\n");
            else if (!qanda && hasBody) sb.Append("<dd>\n");
            if (hasText)
            {
                sb.Append("<p>");
                RenderInlines(sb, item.DescriptionInlines, item.Description, footnotes, state);
                sb.Append("</p>\n");
            }
            RenderItemBlocks(sb, item, useIconFont, footnotes, secCtx, state);
            sb.Append(qanda ? "</li>\n" : horizontal ? "</td>\n</tr>\n" : hasBody ? "</dd>\n" : "");
        }
        sb.Append(qanda ? "</ol>\n" : horizontal ? "</table>\n" : "</dl>\n");
        sb.Append("</div>\n");
    }
}
