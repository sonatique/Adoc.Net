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

    private void RenderVideo(StringBuilder sb, VideoNode video, FootnoteState footnotes, HtmlRenderState state)
    {
        OpenBlock(sb, video, "videoblock");
        AppendTitle(sb, video.Title, footnotes, state);
        sb.Append("<div class=\"content\">\n");
        if (video.Provider is "youtube" or "vimeo")
        {
            sb.Append("<iframe");
            AppendAttribute(sb, "width", video.Width);
            AppendAttribute(sb, "height", video.Height);
            AppendAttribute(sb, "src", video.Provider == "youtube" ? YoutubeAddress(video) : VimeoAddress(video));
            sb.Append(" frameborder=\"0\"");
            if (!video.Options.Contains("nofullscreen")) sb.Append(" allowfullscreen");
            sb.Append("></iframe>\n");
        }
        else
        {
            sb.Append("<video src=\"");
            AppendMediaAddress(sb, video.Target, state);
            AppendTimeRange(sb, video.Settings);
            sb.Append('"');
            AppendAttribute(sb, "width", video.Width);
            AppendAttribute(sb, "height", video.Height);
            if (!string.IsNullOrEmpty(video.Poster))
            {
                sb.Append(" poster=\"");
                AppendMediaAddress(sb, video.Poster!, state);
                sb.Append('"');
            }
            if (video.Autoplay) sb.Append(" autoplay");
            if (video.Options.Contains("muted")) sb.Append(" muted");
            if (video.Controls) sb.Append(" controls");
            if (video.Loop) sb.Append(" loop");
            var preload = video.Settings.GetValueOrDefault("preload");
            AppendAttribute(sb, "preload", preload?.Length > 0 ? preload : null);
            sb.Append(">\nYour browser does not support the video tag.\n</video>\n");
        }
        sb.Append("</div>\n</div>\n");
    }

    /// <summary>A file of a player stands where the images do, and stays a file with <c>:data-uri:</c>.</summary>
    private static void AppendMediaAddress(StringBuilder sb, string target, HtmlRenderState state)
        => EscapeAttributeTo(sb, AssetPath.Image(target, state.ImagesDir));

    /// <summary>The address of an embedded video: <c>id</c>, <c>id/list</c> or <c>id,id,…</c> with the options as parameters.</summary>
    private static string YoutubeAddress(VideoNode video)
    {
        var parts = video.Target.Split('/', 2);
        var (id, list) = (parts[0], parts.Length > 1 ? parts[1] : video.Settings.GetValueOrDefault("list"));
        string? playlist = null;
        if (list is null)
        {
            parts = id.Split(',', 2);
            id = parts[0];
            // A video only repeats when it is in a playlist.
            playlist = parts.Length > 1 ? parts[1] : video.Settings.GetValueOrDefault("playlist");
            playlist = playlist is not null ? id + "," + playlist : video.Loop ? id : null;
        }

        var address = new StringBuilder("https://www.youtube.com/embed/").Append(id)
            .Append(video.Options.Contains("related") ? "?rel=1" : "?rel=0");
        Add("start", video.Settings.GetValueOrDefault("start"));
        Add("end", video.Settings.GetValueOrDefault("end"));
        Add("autoplay", video.Autoplay ? "1" : null);
        Add("loop", video.Loop ? "1" : null);
        Add("mute", video.Options.Contains("muted") ? "1" : null);
        Add("controls", video.Controls ? null : "0");
        Add("list", list);
        Add("playlist", playlist);
        Add("fs", video.Options.Contains("nofullscreen") ? "0" : null);
        Add("modestbranding", video.Options.Contains("modest") ? "1" : null);
        Add("theme", video.Settings.GetValueOrDefault("theme"));
        Add("hl", video.Settings.GetValueOrDefault("lang"));
        return address.ToString();

        void Add(string name, string? value)
        {
            if (value is not null) address.Append('&').Append(name).Append('=').Append(value);
        }
    }

    private static string VimeoAddress(VideoNode video)
    {
        var parts = video.Target.Split('/', 2);
        var hash = parts.Length > 1 ? parts[1] : video.Settings.GetValueOrDefault("hash");
        var parameters = new List<string>();
        if (hash is not null) parameters.Add("h=" + hash);
        if (video.Autoplay) parameters.Add("autoplay=1");
        if (video.Loop) parameters.Add("loop=1");
        if (video.Options.Contains("muted")) parameters.Add("muted=1");
        return "https://player.vimeo.com/video/" + parts[0]
            + (parameters.Count > 0 ? "?" + string.Join("&", parameters) : "")
            + (video.Settings.TryGetValue("start", out var start) ? "#at=" + start : "");
    }

    /// <summary>The part of the file to play, as the address says it: <c>#t=60,140</c>.</summary>
    private static void AppendTimeRange(StringBuilder sb, IReadOnlyDictionary<string, string> settings)
    {
        var (start, end) = (settings.GetValueOrDefault("start"), settings.GetValueOrDefault("end"));
        if (start is null && end is null) return;
        sb.Append("#t=");
        EscapeAttributeTo(sb, start ?? "");
        if (end is null) return;
        sb.Append(',');
        EscapeAttributeTo(sb, end);
    }

    private void RenderAudio(StringBuilder sb, AudioNode audio, FootnoteState footnotes, HtmlRenderState state)
    {
        OpenBlock(sb, audio, "audioblock");
        AppendTitle(sb, audio.Title, footnotes, state);
        sb.Append("<div class=\"content\">\n<audio src=\"");
        AppendMediaAddress(sb, audio.Target, state);
        AppendTimeRange(sb, audio.Settings);
        sb.Append('"');
        AppendAttribute(sb, "width", audio.Width);
        if (audio.Autoplay) sb.Append(" autoplay");
        if (audio.Controls) sb.Append(" controls");
        if (audio.Loop) sb.Append(" loop");
        sb.Append(">\nYour browser does not support the audio tag.\n</audio>\n</div>\n</div>\n");
    }
}
