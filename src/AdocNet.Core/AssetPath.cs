using System.Text.RegularExpressions;

namespace AdocNet;

/// <summary>
/// Image paths as the converters write them, following Asciidoctor's <c>image_uri</c>: a URL or a
/// <c>data:</c> URI stays as written, its spaces encoded; any other target is joined to
/// <c>:imagesdir:</c> unless it starts with <c>/</c>, its <c>.</c> segments dropped, its <c>..</c>
/// segments folded and its spaces encoded.
/// </summary>
public static class AssetPath
{
    // Asciidoctor's UriSniffRx: a scheme of two or more characters (C: is a drive), a colon, up to two slashes.
    private static readonly Regex UriSniff = new(@"\A\p{L}[\p{L}\p{Nd}.+-]+:/{0,2}", RegexOptions.CultureInvariant);

    /// <summary>The path an image <paramref name="target"/> is written with, given the document's
    /// <c>:imagesdir:</c> (null or empty: none).</summary>
    public static string Image(string target, string? imagesDir) =>
        IsUri(target) ? target.Replace(" ", "%20") : WebPath(target, imagesDir);

    /// <summary>
    /// An image's alt text: <paramref name="alt"/> as given, else Asciidoctor's <c>default-alt</c>,
    /// the file name of <paramref name="target"/> without its extension, with <c>_</c> and <c>-</c>
    /// as spaces (<c>my_pic-1.png</c> gives <c>my pic 1</c>).
    /// </summary>
    public static string ImageAlt(string alt, string target)
    {
        if (alt.Length > 0)
            return alt;
        var dot = target.LastIndexOf('.');
        var extension = dot >= 0 && target.IndexOf('/', dot) < 0 ? target.Substring(dot) : "";
        var name = target.Substring(target.LastIndexOf('/') + 1);
        if (extension.Length > 0 && name.Length > extension.Length && name.EndsWith(extension, StringComparison.Ordinal))
            name = name.Substring(0, name.Length - extension.Length);
        return name.Replace('_', ' ').Replace('-', ' ');
    }

    /// <summary>
    /// True when <paramref name="path"/> is <paramref name="baseDirectory"/> or lies under it. Both
    /// are made absolute first and the match ends at a directory separator, so
    /// <c>/docs-private/x</c> is not under <c>/docs</c>. The safe-mode test for a file a document names.
    /// </summary>
    public static bool IsWithin(string path, string baseDirectory)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetFullPath(baseDirectory);
        if (full.Equals(root, StringComparison.OrdinalIgnoreCase))
            return true;
        var prefix = root.Length > 0 && root[root.Length - 1] == Path.DirectorySeparatorChar
            ? root
            : root + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A URL, a <c>data:</c> URI or another URI, as Asciidoctor tells them from paths.</summary>
    public static bool IsUri(string text) => text.IndexOf(':') >= 0 && UriSniff.IsMatch(text);

    /// <summary>Asciidoctor's <c>PathResolver#web_path</c>: <paramref name="target"/> joined to
    /// <paramref name="start"/>, then normalized.</summary>
    private static string WebPath(string target, string? start)
    {
        string? uriPrefix = null;
        if (!string.IsNullOrEmpty(start) && !target.StartsWith("/", StringComparison.Ordinal))
        {
            target = start + (start!.EndsWith("/", StringComparison.Ordinal) ? "" : "/") + target;
            if (target.IndexOf(':') >= 0 && UriSniff.Match(target) is { Success: true } scheme)
            {
                uriPrefix = scheme.Value;
                target = target.Substring(scheme.Length);
            }
        }

        var root = target.StartsWith("/", StringComparison.Ordinal) ? "/"
            : target.StartsWith("./", StringComparison.Ordinal) ? "./"
            : null;
        var segments = (root is null ? target : target.Substring(root.Length)).Split('/').ToList();
        while (segments.Count > 0 && segments[segments.Count - 1].Length == 0)
            segments.RemoveAt(segments.Count - 1); // Ruby's split drops trailing empty fields
        var resolved = new List<string>();
        foreach (var segment in segments)
        {
            if (segment == ".") continue;
            if (segment != "..")
                resolved.Add(segment);
            else if (resolved.Count == 0)
            {
                if (root is null or "./") resolved.Add(segment); // above "/" there is nothing
            }
            else if (resolved[resolved.Count - 1] == "..")
                resolved.Add(segment);
            else
                resolved.RemoveAt(resolved.Count - 1);
        }

        var path = (root ?? "") + string.Join("/", resolved);
        return (uriPrefix ?? "") + path.Replace(" ", "%20");
    }
}
