using System.Text;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace AdocNet.Importers;

/// <summary>
/// GitHub's alerts: a quote whose first line holds only a label such as <c>[!NOTE]</c>. Markdig's own
/// extension takes any word as the label and drops it, so a quote starting with <c>[!FOO]</c> would lose text.
/// </summary>
internal static class GitHubAlert
{
    private static readonly string[] Kinds = ["NOTE", "TIP", "IMPORTANT", "WARNING", "CAUTION"];

    /// <summary>
    /// Takes the label out of <paramref name="quote"/> and returns its kind (<c>NOTE</c>). Returns null and
    /// changes nothing where GitHub shows a plain quote: inside another block, with other words on the
    /// label's line, with another label, or with nothing after it.
    /// </summary>
    public static string? TakeLabel(QuoteBlock quote)
    {
        if (quote.Parent is not MarkdownDocument || quote.FirstOrDefault() is not ParagraphBlock { Inline: { } inlines } paragraph)
            return null;

        var line = new StringBuilder();
        var inline = inlines.FirstChild;
        for (; inline is LiteralInline { IsFirstCharacterEscaped: false } literal; inline = inline.NextSibling)
            line.Append(literal.Content.ToString());
        if (inline is not (null or LineBreakInline)) return null;

        var label = line.ToString().Trim();
        var kind = Kinds.FirstOrDefault(k => label.Equals("[!" + k + "]", StringComparison.OrdinalIgnoreCase));
        var text = inline?.NextSibling;
        if (kind is null || (text is null && quote.Count == 1)) return null;

        while (inlines.FirstChild is { } first && first != text) first.Remove();
        if (text is null) quote.RemoveAt(0);
        else paragraph.Span = new SourceSpan(text.Span.Start, paragraph.Span.End);
        return kind;
    }
}
