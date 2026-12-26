using System.Text;
using System.Text.RegularExpressions;
using AdocNet;
using AdocNet.Ast;
using AdocNet.Parser;

namespace AdocNet.Converters.Html;

public sealed partial class HtmlRenderer
{
    private void RenderBlockImage(StringBuilder sb, BlockImageNode image, FootnoteState footnotes, HtmlRenderState state)
    {
        OpenBlock(sb, image, "imageblock");
        sb.Append("<div class=\"content\">\n");
        OpenImageLink(sb, image.Link, image.Window);
        AppendImage(sb, image.Target, image.Alt, image.Width, image.Height, title: null, state);
        if (image.Link is not null)
            sb.Append("</a>");
        sb.Append('\n');
        sb.Append("</div>\n");
        // Asciidoctor renders block image titles below the image.
        if (image.Title is not null)
            AppendTitle(sb, image.Title, footnotes, state,
                BlockCaption.For(image, state.DocumentAttributes, "figure-caption", "Figure", ref state.FigureCounter));
        sb.Append("</div>\n");
    }

    private static void OpenImageLink(StringBuilder sb, string? link, string? window)
    {
        if (link is null) return;
        sb.Append("<a");
        AppendAttribute(sb, "class", "image");
        AppendAttribute(sb, "href", link);
        AppendAttribute(sb, "target", window);
        AppendAttribute(sb, "rel", window == "_blank" ? "noopener" : null);
        sb.Append('>');
    }

    private static void AppendImage(StringBuilder sb, string target, string alt, string? width, string? height, string? title, HtmlRenderState state)
    {
        sb.Append("<img src=\"");
        AppendImageSrc(sb, target, state);
        sb.Append('"');
        AppendAttribute(sb, "alt", AssetPath.ImageAlt(alt, target));
        AppendAttribute(sb, "width", width);
        AppendAttribute(sb, "height", height);
        AppendAttribute(sb, "title", title);
        sb.Append('>');
    }

    private static void RenderVideo(StringBuilder sb, VideoNode video)
    {
        sb.Append("<div class=\"videoblock\">\n<div class=\"content\">\n");

        if (video.Provider is "youtube" or "vimeo")
        {
            // Embed via iframe (matching Asciidoctor output)
            sb.Append("<iframe");
            if (video.Width is not null)
            {
                sb.Append(" width=\"");
                EscapeTo(sb, video.Width);
                sb.Append('"');
            }
            if (video.Height is not null)
            {
                sb.Append(" height=\"");
                EscapeTo(sb, video.Height);
                sb.Append('"');
            }
            sb.Append(" src=\"");
            if (video.Provider == "youtube")
            {
                sb.Append("https://www.youtube.com/embed/");
                EscapeTo(sb, video.Target);
                sb.Append("?rel=0");
            }
            else
            {
                sb.Append("https://player.vimeo.com/video/");
                EscapeTo(sb, video.Target);
            }
            sb.Append("\" frameborder=\"0\" allowfullscreen></iframe>\n");
        }
        else
        {
            // Local file: <video> element
            sb.Append("<video src=\"");
            EscapeTo(sb, video.Target);
            sb.Append('"');
            if (video.Width is not null)
            {
                sb.Append(" width=\"");
                EscapeTo(sb, video.Width);
                sb.Append('"');
            }
            if (video.Height is not null)
            {
                sb.Append(" height=\"");
                EscapeTo(sb, video.Height);
                sb.Append('"');
            }
            if (video.Poster is not null)
            {
                sb.Append(" poster=\"");
                EscapeTo(sb, video.Poster);
                sb.Append('"');
            }
            if (video.Autoplay) sb.Append(" autoplay");
            if (video.Controls) sb.Append(" controls");
            if (video.Loop) sb.Append(" loop");
            sb.Append(">\nYour browser does not support the video tag.\n</video>\n");
        }

        sb.Append("</div>\n</div>\n");
    }

    private static void RenderAudio(StringBuilder sb, AudioNode audio)
    {
        sb.Append("<div class=\"audioblock\">\n<div class=\"content\">\n<audio src=\"");
        EscapeTo(sb, audio.Target);
        sb.Append('"');
        if (audio.Width is not null)
        {
            sb.Append(" width=\"");
            EscapeTo(sb, audio.Width);
            sb.Append('"');
        }
        if (audio.Autoplay) sb.Append(" autoplay");
        if (audio.Controls) sb.Append(" controls");
        if (audio.Loop) sb.Append(" loop");
        sb.Append(">\nYour browser does not support the audio tag.\n</audio>\n</div>\n</div>\n");
    }
}
