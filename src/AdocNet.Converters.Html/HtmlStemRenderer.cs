using System.Text;
using System.Text.RegularExpressions;
using AdocNet;
using AdocNet.Ast;
using AdocNet.Parser;

namespace AdocNet.Converters.Html;

public sealed partial class HtmlRenderer
{
    private void RenderStemBlock(StringBuilder sb, StemBlockNode block, FootnoteState footnotes, HtmlRenderState state)
    {
        OpenBlock(sb, block, "stemblock");
        AppendTitle(sb, block.Title, footnotes, state);
        sb.Append("<div class=\"content\">\n");
        if (state.StemRenderer?.Render(block.Content, block.StemType, display: true) is { } graphic)
        {
            sb.Append(graphic.ToSvg(block.Content, display: true));
        }
        else if (string.Equals(block.StemType, "asciimath", StringComparison.OrdinalIgnoreCase))
        {
            sb.Append("\\$");
            EscapeTo(sb, block.ShownContent);
            sb.Append("\\$");
        }
        else
        {
            sb.Append("\\[");
            EscapeTo(sb, block.ShownContent);
            sb.Append("\\]");
        }
        sb.Append("\n</div>\n</div>\n");
    }
}
