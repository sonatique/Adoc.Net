using System.Net;
using System.Text;

namespace AdocNet.Parser;

/// <summary>
/// AsciiDoc replacements: symbols (<c>(C)</c> → ©, <c>-></c> → →), character references
/// (<c>&amp;#169;</c>, <c>&amp;hellip;</c>) and typography (<c>--</c>, <c>...</c>, apostrophes).
/// A backslash before any of them keeps it as written.
/// </summary>
internal static class ReplacementsProcessor
{
    private static readonly char[] Triggers = ['(', '&', '-', '<', '=', '.', '\'', '`'];

    /// <summary>
    /// Applies the replacements to <paramref name="text"/>, or returns it as it is when there are none.
    /// </summary>
    /// <param name="text">A run of plain text.</param>
    /// <param name="symbols">Replace symbols and character references.</param>
    /// <param name="typography">Replace dashes, dots and apostrophes.</param>
    /// <param name="startsText">Nothing stands before the run, so <c>"-- "</c> can begin it.</param>
    /// <param name="endsText">Nothing stands after the run, so <c>" --"</c> can end it.</param>
    /// <param name="references">False to leave character references alone: the text is markup.</param>
    /// <param name="escapesOnly">Only take the backslashes out: for the target of a link, which is no prose.</param>
    public static string Apply(string text, bool symbols = true, bool typography = false,
        bool startsText = false, bool endsText = false, bool references = true, bool escapesOnly = false)
    {
        StringBuilder? sb = null;
        int done = 0; // the text before this is in sb
        int i = text.IndexOfAny(Triggers);
        while (i >= 0)
        {
            bool escaped = i > done && text[i - 1] == '\\';
            int before = escaped ? i - 2 : i - 1;
            string? with = null;
            int length = symbols && (references || text[i] != '&') ? Symbol(text, i, out with) : 0;
            if (length == 0 && typography)
                length = Typography(text, i, before, escaped, before >= done || startsText && before < 0, endsText, out with);

            if (length > 0 && (escaped || !escapesOnly))
            {
                sb ??= new StringBuilder(text.Length);
                sb.Append(text, done, (escaped ? i - 1 : i) - done);
                if (escaped)
                    sb.Append(text, i, length);
                else
                {
                    if (with == SpacedDash && sb.Length > 0) sb.Length--; // the space before it
                    sb.Append(with);
                }
                done = i += length;
            }
            else
            {
                i++;
            }
            i = i < text.Length ? text.IndexOfAny(Triggers, i) : -1;
        }

        return sb is null ? text : sb.Append(text, done, text.Length - done).ToString();
    }

    /// <summary>The length of the symbol or character reference at <paramref name="i"/>, 0 when there is none.</summary>
    private static int Symbol(string text, int i, out string? with)
    {
        with = null;
        char next = i + 1 < text.Length ? text[i + 1] : '\0';
        switch (text[i])
        {
            case '(':
                with = At(text, i, "(C)") ? "\u00A9" : At(text, i, "(R)") ? "\u00AE" : At(text, i, "(TM)") ? "\u2122" : null;
                return with is null ? 0 : with == "\u2122" ? 4 : 3;
            case '-' when next == '>': with = "\u2192"; return 2;
            case '=' when next == '>': with = "\u21D2"; return 2;
            case '<' when next == '-': with = "\u2190"; return 2;
            case '<' when next == '=': with = "\u21D0"; return 2;
            case '&':
                int end = text.IndexOf(';', i, Math.Min(12, text.Length - i));
                if (end < 0) return 0;
                var reference = text.Substring(i, end + 1 - i);
                with = WebUtility.HtmlDecode(reference);
                return with == reference ? 0 : reference.Length;
            default:
                return 0;
        }
    }

    private const string SpacedDash = "\u2009\u2014\u2009";

    /// <summary>The length of the dash, ellipsis or apostrophe at <paramref name="i"/>, 0 when there is none.</summary>
    private static int Typography(string text, int i, int before, bool escaped, bool free, bool endsText, out string? with)
    {
        with = null;
        char previous = before >= 0 ? text[before] : '\0';
        char next = i + 1 < text.Length ? text[i + 1] : '\0';
        switch (text[i])
        {
            case '-' when next == '-':
                // " -- ", where a line break or the end of the text does for a space
                if ((escaped || free && previous is ' ' or '\n' or '\0')
                    && (i + 2 == text.Length ? endsText : text[i + 2] is ' ' or '\n'))
                {
                    with = SpacedDash;
                    return Math.Min(3, text.Length - i);
                }
                if (!IsWord(previous) || i + 2 == text.Length || !IsWord(text[i + 2])) return 0;
                with = "\u2014\u200B";
                return 2;
            case '.' when At(text, i, "..."): with = "\u2026\u200B"; return 3;
            case '`' when next == '\'': with = "\u2019"; return 2;
            case '\'' when char.IsLetterOrDigit(previous) && char.IsLetter(next): with = "\u2019"; return 1;
            default: return 0;
        }
    }

    private static bool At(string text, int i, string token) => string.CompareOrdinal(text, i, token, 0, token.Length) == 0;

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';
}
