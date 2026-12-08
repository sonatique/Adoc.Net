using System.Globalization;
using AdocNet.Ast;

namespace AdocNet;

/// <summary>
/// Applies the file-derived date attributes (<c>:docdate:</c>, <c>:docyear:</c>,
/// <c>:doctime:</c>, <c>:docdatetime:</c>) to a parsed document.
/// <para>
/// This is the one implementation of Asciidoctor's file-context date behaviour.
/// Both <c>AdocParser.Parse</c> (when <c>SourceFilePath</c> is set) and
/// <c>AdocEngine.ConvertFile</c> call it, so every renderer sees the same values
/// regardless of which entry point produced the document.
/// </para>
/// </summary>
internal static class FileDateAttributes
{
    /// <summary>
    /// Sets the date attributes from <paramref name="filePath"/>'s last-write time.
    /// Explicit document attributes win, and <c>:reproducible:</c> suppresses the
    /// override entirely.
    /// </summary>
    internal static void Apply(DocumentNode document, string filePath)
    {
        if (document is null || string.IsNullOrEmpty(filePath))
            return;

        var attrs = document.Attributes;
        if (attrs.ContainsKey("reproducible"))
            return;

        if (attrs.TryGetValue("docdate", out var existing) &&
            !string.IsNullOrWhiteSpace(existing) &&
            !LooksLikeParserDefault(existing))
            return;

        try
        {
            var mtime = File.GetLastWriteTime(filePath);
            var inv = CultureInfo.InvariantCulture;
            // .NET "zzz" formats the UTC offset as "+01:00"; asciidoctor (Ruby
            // strftime %z) formats it as "+0100" with no colon. Strip it.
            var tz = mtime.ToString("zzz", inv).Replace(":", "");

            document.SetAttribute("docdate", mtime.ToString("yyyy-MM-dd", inv));
            document.SetAttribute("docyear", mtime.Year.ToString(inv));
            document.SetAttribute("doctime", mtime.ToString("HH:mm:ss", inv) + " " + tz);
            document.SetAttribute("docdatetime", mtime.ToString("yyyy-MM-dd HH:mm:ss", inv) + " " + tz);
        }
        catch (IOException) { /* file moved/deleted between read and stat */ }
        catch (UnauthorizedAccessException) { /* unreadable */ }
    }

    /// <summary>
    /// True when <paramref name="value"/> is the parser's own "today" default rather
    /// than something the document set, so the mtime should still replace it.
    /// </summary>
    internal static bool LooksLikeParserDefault(string value)
        => value == DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
