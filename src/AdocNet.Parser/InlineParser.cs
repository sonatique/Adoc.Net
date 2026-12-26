using System.Text;
using AdocNet;
using AdocNet.Ast;

namespace AdocNet.Parser;

/// <summary>
/// A recursive-descent inline parser supporting nested formatting.
/// Supports: plain text, emphasis (_..._), strong (*...*), monospace (`...`),
/// bare URLs, link:URL[label], image:target[alt] inline macros,
/// passthrough (+...+ and pass:[...]), and cross-references (&lt;&lt;id&gt;&gt;).
/// Formatting markers can nest arbitrarily (e.g., *_bold italic_*) but a marker
/// cannot nest inside itself.
/// <para>
/// Substitution behavior is controlled by <see cref="SubstitutionKind"/> flags:
/// <list type="bullet">
///   <item><see cref="SubstitutionKind.Normal"/> — full inline processing (default for text contexts)</item>
///   <item><see cref="SubstitutionKind.Verbatim"/> — no processing (raw content returned as-is)</item>
/// </list>
/// </para>
/// </summary>
internal static class InlineParser
{
    [Flags]
    private enum ActiveMarkers
    {
        None = 0,
        Strong = 1,
        Emphasis = 2,
        Monospace = 4,
        Highlight = 8,
        Quote = 16,
    }

    /// <summary>
    /// Parses inline content with <see cref="SubstitutionKind.Normal"/> substitutions
    /// and no document attributes. Backward-compatible convenience overload.
    /// </summary>
    public static IReadOnlyList<InlineNode> Parse(string text) =>
        Parse(text, SubstitutionKind.Normal, attributes: null);

    /// <summary>
    /// Parses inline content applying the specified <paramref name="substitutions"/>.
    /// <para>
    /// When <see cref="SubstitutionKind.Attributes"/> is set, <c>{name}</c> references
    /// are expanded from <paramref name="attributes"/> before inline scanning.
    /// Unknown attribute references are left as-is.
    /// </para>
    /// </summary>
    /// <param name="text">The raw inline text to process.</param>
    /// <param name="substitutions">Which substitution types to apply.</param>
    /// <param name="attributes">
    /// Document attributes for <c>{name}</c> expansion. May be null if
    /// <see cref="SubstitutionKind.Attributes"/> is not set.
    /// </param>
    /// <param name="hardbreaks">
    /// True when every line break is a hard break (the <c>%hardbreaks</c> block option);
    /// the <c>hardbreaks-option</c> document attribute does the same.
    /// </param>
    /// <param name="passthroughs">True to read passthroughs without macros among the substitutions, as in a label.</param>
    /// <param name="bibliographyEntry">True when the text can begin with the anchor of a bibliography entry, <c>[[[id,label]]]</c>.</param>
    public static IReadOnlyList<InlineNode> Parse(
        string text,
        SubstitutionKind substitutions,
        IReadOnlyDictionary<string, string>? attributes,
        bool hardbreaks = false,
        bool passthroughs = false,
        bool bibliographyEntry = false)
    {
        if (string.IsNullOrEmpty(text)) return [];

        // ── Verbatim / None: no inline processing ──────────────────────────
        // Skip parsing when no inline-relevant phases are requested
        // (SpecialCharacters and Replacements are handled externally).
        const SubstitutionKind inlinePhases =
            SubstitutionKind.Quotes | SubstitutionKind.Macros |
            SubstitutionKind.Attributes | SubstitutionKind.Replacements |
            SubstitutionKind.PostReplacements;
        if ((substitutions & inlinePhases) == SubstitutionKind.None)
            return [new TextInlineNode { Value = text }];

        bool typographic = (substitutions & (SubstitutionKind.Replacements | SubstitutionKind.PostReplacements)) != SubstitutionKind.None;
        var outer = _scan;
        _scan = new Scan
        {
            Breaks = !typographic ? HardBreaks.None
                : hardbreaks || attributes?.ContainsKey("hardbreaks-option") == true ? HardBreaks.Every
                : HardBreaks.Marked,
            Raw = !substitutions.HasFlag(SubstitutionKind.SpecialCharacters),
            IsBibliographyEntry = bibliographyEntry,
        };
        try
        {
            if (passthroughs || substitutions.HasFlag(SubstitutionKind.Macros))
                text = TakePassthroughs(text, _scan.Passthroughs = [], attributes?.ContainsKey("stem") == true);
            if (substitutions.HasFlag(SubstitutionKind.Attributes) && attributes is { Count: > 0 })
                text = ExpandAttributes(text, attributes, true, int.MaxValue, _scan);
            return ParseInlines(text, 0, text.Length, ActiveMarkers.None, substitutions, attributes);
        }
        finally
        {
            _scan = outer;
        }
    }

    /// <summary>
    /// Parses the text of a link or a reference, which a converter does when it writes it. Macros are left out
    /// unless <paramref name="macros"/> asks for them: one in a label would lead back to here.
    /// </summary>
    internal static IReadOnlyList<InlineNode> ParseLabel(string label, IReadOnlyDictionary<string, string> attributes, bool macros = false)
    {
        var substitutions = SubstitutionKind.SpecialCharacters | SubstitutionKind.Quotes | SubstitutionKind.Replacements;
        if (!attributes.TryGetValue("smartquotes", out var typography) || !typography.StartsWith("!", StringComparison.Ordinal))
            substitutions |= SubstitutionKind.PostReplacements;
        if (macros) substitutions |= SubstitutionKind.Macros;
        return Parse(label, substitutions, attributes, passthroughs: true);
    }

    private enum HardBreaks
    {
        /// <summary>No hard breaks (substitutions without replacements).</summary>
        None,

        /// <summary>A line ending in <c>" +"</c> breaks.</summary>
        Marked,

        /// <summary>Every line break is hard (<c>%hardbreaks</c>).</summary>
        Every,
    }

    /// <summary>What is known about the text of a Parse call besides its characters.</summary>
    private sealed class Scan
    {
        public HardBreaks Breaks;

        /// <summary>The substitutions leave special characters alone: the markup in the text goes to the output.</summary>
        public bool Raw;

        /// <summary>The text is that of an item in a bibliography.</summary>
        public bool IsBibliographyEntry;

        /// <summary>The passthroughs taken out of the text, in the order of their numbers.</summary>
        public List<Passthrough>? Passthroughs;

        /// <summary>
        /// Where the values of attributes stand in the text. Asciidoctor looks for formatting before it puts them in,
        /// so a mark in a value is no mark, and the text beside one still has the braces of the reference beside it.
        /// </summary>
        public List<(int Start, int End)>? Values;

        public bool InValue(int i) => LastValueFrom(i) is >= 0 and var v && i < Values![v].End;

        public bool ValueStartsAt(int i) => LastValueFrom(i) is >= 0 and var v && Values![v].Start == i;

        public bool ValueEndsAt(int i)
        {
            int v = LastValueFrom(i);
            while (v >= 0 && Values![v].End > i) v--;
            return v >= 0 && Values![v].End == i;
        }

        /// <summary>The last value that starts at or before <paramref name="i"/>, or -1.</summary>
        private int LastValueFrom(int i)
        {
            int low = 0, high = Values?.Count ?? 0;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (Values![middle].Start <= i) low = middle + 1;
                else high = middle;
            }
            return low - 1;
        }
    }

    // The scan of the Parse call in progress on this thread; the recursive scanner reads it
    // instead of taking one more parameter at every call.
    [ThreadStatic] private static Scan? _scan;

    /// <summary>A passthrough: how it is written, its content, and how many characters it takes in the text.</summary>
    private readonly record struct Passthrough(string Written, string Content, SubstitutionKind Substitutions, string? Attributes, int Length);

    // A passthrough is taken out of the text before anything else reads it, and leaves these in its place: a mark,
    // its number in two digits, and filling up to its length, so that the text after it keeps its position.
    // They are noncharacters, which Unicode keeps for such use inside a program.
    private const char PassthroughMark = '\uFDD0', Filling = '\uFDD1', DroppedBackslash = '\uFDD2';
    private const int NumberBase = 4096;

    private static void Cover(char[] buffer, int start, int end, List<Passthrough> taken, string written, string content,
        SubstitutionKind substitutions, string? attributes)
    {
        for (int i = start; i < end; i++)
            if (buffer[i] != '\n') buffer[i] = Filling;
        // Line feeds stay where they are, for the positions of what follows.
        int high = Array.FindIndex(buffer, start + 1, c => c != '\n'), low = Array.FindIndex(buffer, high + 1, c => c != '\n');
        buffer[start] = PassthroughMark;
        buffer[high] = (char)('\uE000' + taken.Count / NumberBase);
        buffer[low] = (char)('\uE000' + taken.Count % NumberBase);
        taken.Add(new Passthrough(written, content, substitutions, attributes, end - start));
    }

    private static int PastLineFeeds(string text, int i)
    {
        while (i < text.Length && text[i] == '\n') i++;
        return i;
    }

    private static bool TryGetPassthrough(string text, int i, int end, out Passthrough passthrough)
    {
        passthrough = default;
        if (text[i] != PassthroughMark || _scan?.Passthroughs is not { } taken) return false;
        int high = PastLineFeeds(text, i + 1), low = PastLineFeeds(text, high + 1);
        if (low >= end) return false;
        int number = (text[high] - '\uE000') * NumberBase + text[low] - '\uE000';
        if (number < 0 || number >= taken.Count) return false;
        passthrough = taken[number];
        return true;
    }

    /// <summary>
    /// Takes the passthroughs out of <paramref name="text"/>: <c>+++x+++</c>, <c>++x++</c>, <c>$$x$$</c>, <c>pass:[x]</c>
    /// and then <c>+x+</c>, by the rules of Asciidoctor's patterns. The formulas of stem macros go the same way.
    /// The text keeps its length.
    /// </summary>
    private static string TakePassthroughs(string text, List<Passthrough> taken, bool dollarsAreFormulas)
    {
        bool plus = text.IndexOf('+') >= 0;
        bool formula = text.IndexOf("stem:[", StringComparison.Ordinal) >= 0 || text.IndexOf("math:[", StringComparison.Ordinal) >= 0;
        if (!plus && !formula && text.IndexOf("pass:", StringComparison.Ordinal) < 0 && text.IndexOf("$$", StringComparison.Ordinal) < 0)
            return text;

        var buffer = text.ToCharArray();
        int done = 0; // what stands before is taken out, or stays as it is
        bool noTriple = false, noDouble = false, noDollars = dollarsAreFormulas, noBracket = false;
        for (int i = 0; i + 1 < text.Length; i++)
        {
            char c = text[i];
            if (c is '+' or '$' && text[i + 1] == c)
            {
                int size = 3, close = -1;
                if (c == '+' && !noTriple && i + 2 < text.Length && text[i + 2] == '+')
                {
                    close = text.IndexOf("+++", i + 3, StringComparison.Ordinal);
                    noTriple = close < 0;
                }
                if (close < 0 && !(c == '+' ? noDouble : noDollars))
                {
                    size = 2;
                    close = text.IndexOf(c == '+' ? "++" : "$$", i + 2, StringComparison.Ordinal);
                    if (close < 0 && c == '+') noDouble = true;
                    else if (close < 0) noDollars = true;
                }
                if (close < 0) continue;

                if (i > done && text[i - 1] == '\\')
                {
                    buffer[i - 1] = DroppedBackslash;
                }
                else
                {
                    int start = AttributesBefore(buffer, i, done, out var attributes);
                    if (attributes is not null && start > done && buffer[start - 1] == '\\')
                    {
                        buffer[start - 1] = DroppedBackslash;
                        attributes = null;
                        start = i;
                    }
                    Cover(buffer, start, close + size, taken, text[start..(close + size)], text[(i + size)..close],
                        size == 3 ? SubstitutionKind.None : SubstitutionKind.SpecialCharacters, attributes);
                }
                done = close + size;
                i = done - 1;
            }
            else if (c is 'p' or 's' or 'a' or 'l' && !noBracket && MacroBracket(text, i) is > 0 and var open)
            {
                int close = IndexOfCloseBracket(text, open + 1, text.Length);
                noBracket = close < 0;
                if (noBracket || close == open + 1 && c != 'p') continue;
                var content = text[(open + 1)..close];
                if (c != 'p')
                {
                    // the macro stays, with its formula out of reach
                    var covered = content.TrimStart('\n');
                    if (covered.Count(ch => ch != '\n') > 2)
                        Cover(buffer, close - covered.Length, close, taken, covered, covered, SubstitutionKind.None, null);
                }
                else if (i > done && text[i - 1] == '\\')
                    buffer[i - 1] = DroppedBackslash;
                else
                    Cover(buffer, i, close + 1, taken, text[i..(close + 1)], content.Replace("\\]", "]"), PassSubstitutions(text[(i + 5)..open]), null);
                done = close + 1;
                i = done - 1;
            }
        }

        done = 0;
        for (int i = 0; plus && i + 2 < buffer.Length; i++)
        {
            if (buffer[i] != '+') continue;
            bool escaped = i > done && buffer[i - 1] == '\\';
            int start = AttributesBefore(buffer, i, done, out var attributes);
            char before = CharBefore(buffer, start);
            if (attributes is not null && (IsWordChar(before) || before is ';' or ':'))
            {
                attributes = null;
                start = i;
                before = ']';
            }
            if (!escaped && attributes is null && (IsWordChar(before) || before is ';' or ':') || char.IsWhiteSpace(buffer[i + 1])) continue;

            int close = i + 2;
            while (close < buffer.Length
                && (buffer[close] != '+' || char.IsWhiteSpace(buffer[close - 1]) || close + 1 < buffer.Length && IsWordChar(buffer[close + 1])))
                close++;
            if (close == buffer.Length) break;

            if (escaped)
            {
                buffer[i - 1] = DroppedBackslash;
            }
            else
            {
                if (attributes is not null && before == '\\')
                {
                    buffer[start - 1] = DroppedBackslash;
                    attributes = null;
                    start = i;
                }
                Cover(buffer, start, close + 1, taken, text[start..(close + 1)], Restore(new string(buffer, i + 1, close - i - 1), 0, close - i - 1, written: false),
                    SubstitutionKind.SpecialCharacters, attributes);
            }
            done = close + 1;
            i = close;
        }
        return new string(buffer);
    }

    /// <summary>The character before <paramref name="i"/>, leaving out a dropped backslash.</summary>
    private static char CharBefore(char[] buffer, int i)
    {
        while (i > 0 && buffer[i - 1] == DroppedBackslash) i--;
        return i > 0 ? buffer[i - 1] : '\0';
    }

    /// <summary>The start of the <c>[attributes]</c> right before <paramref name="i"/>, or <paramref name="i"/> when there are none.</summary>
    private static int AttributesBefore(char[] buffer, int i, int from, out string? attributes)
    {
        attributes = null;
        if (i < from + 3 || buffer[i - 1] != ']') return i;
        for (int j = i - 2; j >= from && buffer[j] != ']'; j--)
        {
            if (buffer[j] != '[') continue;
            if (j < i - 2) attributes = new string(buffer, j + 1, i - j - 2);
            return attributes is null ? i : j;
        }
        return i;
    }

    /// <summary>The bracket of the pass or stem macro at <paramref name="i"/>, or -1 when there is none.</summary>
    private static int MacroBracket(string text, int i)
    {
        foreach (var name in PassthroughMacros)
        {
            if (string.CompareOrdinal(text, i, name, 0, name.Length) != 0) continue;
            int j = i + name.Length;
            while (name == "pass:" && j < text.Length && text[j] is >= 'a' and <= 'z' or ',' or '-') j++;
            return j < text.Length && text[j] == '[' ? j : -1;
        }
        return -1;
    }

    private static readonly string[] PassthroughMacros = ["pass:", "stem:", "latexmath:", "asciimath:"];

    /// <summary>The substitutions of a pass macro; there one letter can do for a name.</summary>
    private static SubstitutionKind PassSubstitutions(string names)
    {
        var result = SubstitutionKind.None;
        foreach (var name in names.Split(','))
        {
            result |= name switch
            {
                "a" => SubstitutionKind.Attributes,
                "c" or "v" => SubstitutionKind.SpecialCharacters,
                "m" => SubstitutionKind.Macros,
                "n" => SubstitutionKind.Normal,
                "p" => SubstitutionKind.PostReplacements,
                "q" => SubstitutionKind.Quotes,
                "r" or "replacements" => SubstitutionKind.Replacements | SubstitutionKind.PostReplacements,
                _ => BlockAttributes.ParseSubstitutions(name),
            };
        }
        return result;
    }

    /// <summary>
    /// A part of the scanned text on its own, with its passthroughs back in it: as they are written, for a text that
    /// is parsed again, or else only their content.
    /// </summary>
    private static string Part(string text, int start, int end, bool written = false)
        => _scan?.Passthroughs is { Count: > 0 } ? Restore(text, start, end, written) : text[start..end];

    private static string Restore(string text, int start, int end, bool written)
    {
        var sb = new StringBuilder(end - start);
        for (int i = start; i < end; i++)
        {
            if (TryGetPassthrough(text, i, end, out var passthrough))
            {
                sb.Append(written ? passthrough.Written : passthrough.Content);
                i += passthrough.Length - 1;
            }
            else if (text[i] == DroppedBackslash)
            {
                if (written) sb.Append('\\');
            }
            else
            {
                sb.Append(text[i]);
            }
        }
        return sb.ToString();
    }

    /// <summary>The nodes of a passthrough, for its content with its substitutions.</summary>
    private static IReadOnlyList<InlineNode> PassthroughNodes(Passthrough passthrough, IReadOnlyDictionary<string, string>? attributes, SourceRange source)
    {
        var (id, roles) = SpanAttributes(passthrough.Attributes);
        var nodes = (passthrough.Substitutions & ~SubstitutionKind.SpecialCharacters) == SubstitutionKind.None
            ? [new PassthroughInlineNode { Content = passthrough.Content, Substitutions = passthrough.Substitutions, Source = source }]
            : Parse(passthrough.Content, passthrough.Substitutions, attributes);
        return id is null && roles is null ? nodes
            : [new HighlightInlineNode { Children = nodes, Id = id, Roles = roles, Source = source }];
    }

    /// <summary>
    /// The end of the hard break starting at <paramref name="i"/> (past its line feed), or -1.
    /// Like Asciidoctor, <c>" +"</c> also breaks at the end of the text, except under
    /// <c>%hardbreaks</c>, where the last line stays as written.
    /// </summary>
    private static int HardBreakEnd(string text, int i, int endIndex)
    {
        var breaks = _scan!.Breaks;
        if (breaks == HardBreaks.None) return -1;
        int end = -1;
        if (text[i] == ' ' && i + 1 < text.Length && text[i + 1] == '+')
        {
            if (i + 2 < text.Length && text[i + 2] == '\n') end = i + 3;
            else if (i + 2 == text.Length && breaks == HardBreaks.Marked) end = i + 2;
        }
        else if (text[i] == '\n' && breaks == HardBreaks.Every)
        {
            end = i + 1;
        }
        return end <= endIndex ? end : -1;
    }

    // Macros that parse their own text (a footnote inside a footnote, …) nest without limit
    // in the source. Past this depth the remaining text is kept as plain text, so a hostile
    // document cannot overflow the stack. Mirrors BlockParser.MaxBlockNestingDepth.
    private const int MaxInlineNestingDepth = 32;
    [ThreadStatic] private static int _inlineDepth;

    private static List<InlineNode> ParseInlines(
        string text, int startIndex, int endIndex,
        ActiveMarkers activeMarkers, SubstitutionKind substitutions, IReadOnlyDictionary<string, string>? attributes)
    {
        if (_inlineDepth >= MaxInlineNestingDepth)
        {
            var plainOnly = new List<InlineNode>();
            int nothingDropped = 0;
            FlushPlain(plainOnly, new StringBuilder(text, startIndex, endIndex - startIndex, endIndex - startIndex),
                substitutions.HasFlag(SubstitutionKind.Replacements), substitutions.HasFlag(SubstitutionKind.PostReplacements),
                text, endIndex, ref nothingDropped);
            return plainOnly;
        }

        _inlineDepth++;
        try
        {
            return ParseInlinesCore(text, startIndex, endIndex, activeMarkers, substitutions, attributes);
        }
        finally
        {
            _inlineDepth--;
        }
    }

    /// <summary>
    /// Recursive inline parser. Scans from <paramref name="startIndex"/> to <paramref name="endIndex"/>
    /// within <paramref name="text"/>, respecting <paramref name="activeMarkers"/> to prevent
    /// self-nesting of formatting markers.
    /// </summary>
    private static List<InlineNode> ParseInlinesCore(
        string text, int startIndex, int endIndex,
        ActiveMarkers activeMarkers, SubstitutionKind substitutions, IReadOnlyDictionary<string, string>? attributes)
    {
        bool doFormatting = substitutions.HasFlag(SubstitutionKind.InlineFormatting);
        bool doMacros = substitutions.HasFlag(SubstitutionKind.Macros);
        bool doReplacements = substitutions.HasFlag(SubstitutionKind.Replacements);
        bool doPostReplacements = substitutions.HasFlag(SubstitutionKind.PostReplacements);
        var nodes = new List<InlineNode>();
        var plain = new StringBuilder();
        int dropped = 0; // characters of the source that `plain` leaves out: backslashes, the marks of curly quotes
        int unclosed = 0;                       // see FindSpan
        int single = -1, quoted = -1, closed = -1; // see FindSpan
        int doubleEnd = -1, singleEnd = -1;     // where the open curly quotes end
        int literal = -1, literalEnd = -1;      // the last mark of a text whose first one has a backslash
        int i = startIndex;

        while (i < endIndex)
        {
            char c = text[i];

            if (i == literal)
            {
                plain.Append(text, i, literalEnd - i);
                i = literalEnd;
                continue;
            }

            // ── Hard line break: " +" at a line end, or any line break under %hardbreaks ──
            if ((c == ' ' || c == '\n') && HardBreakEnd(text, i, endIndex) is var breakEnd and > 0)
            {
                FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                nodes.Add(new HardBreakInlineNode
                {
                    Value = text[breakEnd - 1] == '\n' ? "\n" : "",
                    Source = RangeWithin(text, i, c == ' ' ? i + 2 : i + 1),
                });
                i = breakEnd;
                continue;
            }

            // ── Passthroughs, taken out of the text before ─────────────────────
            if (c == PassthroughMark && TryGetPassthrough(text, i, endIndex, out var passthrough))
            {
                FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                nodes.AddRange(PassthroughNodes(passthrough, attributes, RangeWithin(text, i, i + passthrough.Length)));
                i += passthrough.Length;
                continue;
            }
            if (c is DroppedBackslash or Filling)
            {
                dropped++;
                i++;
                continue;
            }

            // ── Backslash escape: \* \_ \` \< \http etc. ────────────────────
            if (c == '\\' && i + 1 < endIndex)
            {
                char next = text[i + 1];
                if (doFormatting && IsSpanStart(next)
                    && FindSpan(text, i + 1, startIndex, endIndex, activeMarkers, -1, false, false, ref unclosed, out var escaped))
                {
                    int mark = escaped.Start - 2;
                    dropped++;
                    i++;
                    if (escaped.IsDoubled)
                    {
                        single = mark; // \**x** leaves **x**, where *x* is still strong
                        continue;
                    }
                    // \[role]*x*: the attributes are the text, *x* is strong
                    if (next != '[') (literal, literalEnd) = (escaped.Close, escaped.End);
                    int kept = next == '[' ? text.IndexOf(']', i) + 1 : i + 1;
                    plain.Append(text, i, kept - i);
                    i = kept;
                    continue;
                }
                if (doFormatting && next == '\\' && i + 2 < endIndex && IsSpanStart(text[i + 2])
                    && FindSpan(text, i + 2, startIndex, endIndex, activeMarkers, -1, false, false, ref unclosed, out escaped) && escaped.IsDoubled)
                {
                    (literal, literalEnd) = (escaped.Close, escaped.End);
                    plain.Append(text, i + 2, escaped.Start - i - 2);
                    dropped += 2;
                    i = escaped.Start;
                    continue;
                }
                if (doMacros && next == '<' && ReferenceEnd(text, i + 1, endIndex) > 0)
                {
                    plain.Append(next);
                    dropped++;
                    i += 2;
                    continue;
                }
                // \$$ — escape stem delimiter
                if (next == '$' && i + 2 < endIndex && text[i + 2] == '$'
                    && attributes?.ContainsKey("stem") == true)
                {
                    plain.Append("$$");
                    dropped++;
                    i += 3;
                    continue;
                }
                // \link:a[b], \https://..., \[[id]]: without the backslash, and no macro
                if (doMacros && (next == '[' && TryParseAnchor(text, i + 1, endIndex, out _, out _)
                    || next == '(' && IndexTermEnd(text, i + 1, endIndex) > 0
                    || UrlStart(text, i + 1, endIndex) > 0 && (i == startIndex || IsBeforeUrl(text[i - 1]))
                    || TryParseMacro(text, i + 1, endIndex, substitutions, attributes, out _, out _)))
                {
                    plain.Append(next);
                    dropped++;
                    i += 2;
                    continue;
                }
                if (doMacros && next == '<' && i + 2 < endIndex && UrlStart(text, i + 2, endIndex) > 0)
                {
                    plain.Append(text, i + 1, 2);
                    dropped++;
                    i += 3;
                    continue;
                }
            }

            // ── $$ inline stem delimiter (only when :stem: is set) ────────
            if (c == '$' && i + 1 < endIndex && text[i + 1] == '$'
                && attributes?.ContainsKey("stem") == true)
            {
                // Look for closing $$
                int stemStart = i + 2;
                int stemClose = text.IndexOf("$$", stemStart, endIndex - stemStart, StringComparison.Ordinal);
                if (stemClose > stemStart || (stemClose == stemStart)) // allow empty $$$$
                {
                    int nodeStart = i;
                    FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                    var content = Part(text, stemStart, stemClose);
                    i = stemClose + 2;
                    nodes.Add(new StemInlineNode { Content = content, StemType = "latexmath", Source = RangeWithin(text, nodeStart, i) });
                    continue;
                }
                // No closing $$ found — fall through to plain text
            }

            // ── Cross-reference: <<id>>, <<id,text>> or <<path#id,text>> ────────────────────
            if (doMacros && c == '<' && ReferenceEnd(text, i, endIndex) is > 0 and var referenceEnd)
            {
                FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                var inner = Part(text, i + 2, referenceEnd - 2, written: true);
                int comma = inner.IndexOf(',');
                var label = comma > 0 ? inner[(comma + 1)..].Trim() : "";
                nodes.Add(Reference(comma > 0 ? inner[..comma].Trim() : inner.Trim(), label, isMacro: false, null));
                nodes[^1].Source = RangeWithin(text, i, referenceEnd);
                i = referenceEnd;
                continue;
            }

            // ── The anchor of a bibliography entry: [[[id]]] or [[[id,label]]] shows [id] or [label], and so do its references ──
            if (doMacros && i == 0 && _scan!.IsBibliographyEntry && c == '[' && TryParseAnchor(text, 1, endIndex, out var entry, out var entryEnd)
                && entryEnd < endIndex && text[entryEnd] == ']')
            {
                var shown = $"[{entry.Reftext ?? entry.Id}]";
                var range = RangeWithin(text, 0, entryEnd + 1);
                nodes.Add(new InlineAnchorNode { Id = entry.Id, Reftext = shown, Source = range });
                nodes.Add(new TextInlineNode { Value = shown, Source = range });
                i = entryEnd + 1;
                continue;
            }

            // ── Inline anchor: [[id]] or [[id,reftext]] ────────────────────────
            if (doMacros && c == '[' && TryParseAnchor(text, i, endIndex, out var anchor, out var anchorEnd))
            {
                FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                anchor.Source = RangeWithin(text, i, anchorEnd);
                nodes.Add(anchor);
                i = anchorEnd;
                continue;
            }

            // ── Macros with a name: link:target[text], image:target[alt], footnote:[text], kbd:[keys] … ──
            if (doMacros && TryParseMacro(text, i, endIndex, substitutions, attributes, out var macro, out var macroEnd))
            {
                FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                macro.Source = RangeWithin(text, i, macroEnd);
                nodes.Add(macro);
                i = macroEnd;
                continue;
            }

            // ── URLs: https://example.org, https://example.org[text], <https://example.org> ──
            if (doMacros && UrlStart(text, i, endIndex) > 0 && (i == startIndex || plain.Length == 0 || IsBeforeUrl(text[i - 1]))
                && TryParseUrl(text, i, i > startIndex ? text[i - 1] : ' ', endIndex, out var link, out var linkEnd))
            {
                int linkStart = i;
                if (text[linkEnd - 1] == '>' && plain.Length > 0 && text[i - 1] == '<')
                {
                    // the angle brackets are not shown
                    plain.Length--;
                    dropped++;
                    linkStart--;
                }
                FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                link.Source = RangeWithin(text, linkStart, linkEnd);
                nodes.Add(link);
                i = linkEnd;
                continue;
            }

            // ── E-mail address: user@domain.tld ─────────────────────────────
            if (doMacros && c == '@' && TryFindAddress(text, i, startIndex, endIndex, out int addressStart, out int addressEnd)
                && plain.Length >= i - addressStart)
            {
                char before = addressStart > startIndex ? text[addressStart - 1] : ' ';
                if (before == '\\')
                {
                    plain.Remove(plain.Length - (i - addressStart) - 1, 1);
                    dropped++;
                }
                else if (before is not ('>' or ':' or '/'))
                {
                    var address = text[addressStart..addressEnd];
                    plain.Length -= i - addressStart;
                    FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, addressStart, ref dropped);
                    nodes.Add(new InlineLinkMacroNode { Url = "mailto:" + address, Label = address, Source = RangeWithin(text, addressStart, addressEnd) });
                    i = addressEnd;
                    continue;
                }
            }

            // ── Index terms: (((hidden))) and ((visible)) ─────────────────────
            if (doMacros && c == '(' && IndexTermEnd(text, i, endIndex) is > 0 and var termEnd)
            {
                // One parenthesis more on one side only stands around the term.
                int termStart = i + 2, termClose = termEnd - 2;
                bool opens = text[termStart] == '(' && termClose - termStart > 1, closes = text[termClose - 1] == ')' && termClose - termStart > 1;
                if (opens) termStart++;
                if (closes) termClose--;
                if (opens && !closes) plain.Append('(');
                FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                var terms = Part(text, termStart, termClose).Split(',').Select(t => t.Trim()).ToArray();
                var range = RangeWithin(text, i, termEnd);
                nodes.Add(opens && closes ? new IndexTermHiddenNode { Terms = terms, Source = range } : new IndexTermNode { Terms = terms, Source = range });
                if (closes && !opens) plain.Append(')');
                i = termEnd;
                continue;
            }

            // ── The end of a curly quote ─────────────────────────────────────
            if (i == doubleEnd || i == singleEnd)
            {
                plain.Append(i == doubleEnd ? '\u201D' : '\u2019');
                dropped++;
                i = quoted = i + 2;
                continue;
            }

            // ── Formatted text: *strong*, _emphasis_, `mono`, #mark#, ^super^, ~sub~, "`quotes`", with or without [attributes] ──
            if (doFormatting && IsSpanStart(c) && !(c == '"' && i < doubleEnd) && !(c == '\'' && i < singleEnd)
                && FindSpan(text, i, startIndex, endIndex, activeMarkers, single, i == quoted, i == closed, ref unclosed, out var span))
            {
                var (id, roles) = SpanAttributes(span.Attributes);
                bool styled = id is not null || roles is not null;
                if (span.Marker == ActiveMarkers.Quote && !styled)
                {
                    // The quote is a part of the plain text around it.
                    plain.Append(c == '"' ? '\u201C' : '\u2018');
                    dropped++;
                    if (c == '"') doubleEnd = span.Close;
                    else singleEnd = span.Close;
                    i = quoted = span.Start;
                    continue;
                }

                FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                char mark = text[span.Start - 1];
                InlineNode node;
                if (mark is '^' or '~')
                {
                    var content = Part(text, span.Start, span.Close);
                    var range = RangeWithin(text, span.Start - 1, span.End);
                    node = mark == '^'
                        ? new SuperscriptInlineNode { Content = content, Source = range }
                        : new SubscriptInlineNode { Content = content, Source = range };
                    if (styled) node = new HighlightInlineNode { Children = new List<InlineNode> { node }, Id = id, Roles = roles };
                }
                else
                {
                    // a doubled mark can hold a single one of its kind
                    var children = ParseInlines(text, span.Start, span.Close,
                        span.IsDoubled || span.Marker == ActiveMarkers.Quote ? activeMarkers : activeMarkers | span.Marker,
                        substitutions, attributes);
                    switch (span.Marker)
                    {
                        case ActiveMarkers.Strong: node = new StrongInlineNode { Children = children, Id = id, Roles = roles }; break;
                        case ActiveMarkers.Emphasis: node = new EmphasisInlineNode { Children = children, Id = id, Roles = roles }; break;
                        case ActiveMarkers.Monospace: node = new MonospaceInlineNode { Children = children, Id = id, Roles = roles }; break;
                        case ActiveMarkers.Quote:
                            bool twice = text[span.Start - 2] == '"';
                            children.Insert(0, new TextInlineNode { Value = twice ? "\u201C" : "\u2018" });
                            children.Add(new TextInlineNode { Value = twice ? "\u201D" : "\u2019" });
                            goto default;
                        default: node = new HighlightInlineNode { Children = children, Id = id, Roles = roles }; break;
                    }
                }
                node.Source = RangeWithin(text, i, span.End);
                nodes.Add(node);
                i = span.End;
                if (!span.IsDoubled) closed = i;
                continue;
            }

            plain.Append(c);
            i++;
        }

        FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
        return nodes;
    }

    /// <summary>Formatted text: what stands in the brackets before its mark, and where its content and its last mark end.</summary>
    private readonly record struct Span(ActiveMarkers Marker, string? Attributes, int Start, int Close, int End)
    {
        public bool IsDoubled => End - Close == 2 && Marker != ActiveMarkers.Quote;
    }

    private static bool IsSpanStart(char c) => c is '*' or '_' or '`' or '#' or '^' or '~' or '"' or '\'' or '[';

    /// <summary>
    /// Finds the formatted text that opens at <paramref name="i"/>, by the rules of Asciidoctor's patterns: a doubled
    /// mark can stand anywhere, a single one has to stand free of words, and attributes can come before both.
    /// <paramref name="single"/> is where a backslash was taken out before a doubled mark, so that only a single one
    /// can open there; <paramref name="quoted"/> says that a curly quote stands right before <paramref name="i"/>,
    /// <paramref name="closed"/> that formatted text with single marks ends there, whose mark cannot stand before another of its kind.
    /// Marks without another end are kept in <paramref name="unclosed"/>, and not looked for again in the same range.
    /// </summary>
    private static bool FindSpan(string text, int i, int startIndex, int endIndex, ActiveMarkers active,
        int single, bool quoted, bool closed, ref int unclosed, out Span span)
    {
        span = default;
        int mark = i;
        string? attributes = null;
        if (text[i] == '[')
        {
            int bracket = i + 1 < endIndex ? text.IndexOf(']', i + 1, endIndex - i - 1) : -1;
            if (bracket <= i + 1 || bracket + 1 >= endIndex) return false;
            attributes = Part(text, i + 1, bracket);
            mark = bracket + 1;
        }

        var scan = _scan!;
        if (scan.InValue(i) || scan.InValue(mark)) return false;
        char c = text[mark];
        char next = mark + 1 < endIndex ? text[mark + 1] : '\0';
        if (c is '^' or '~')
        {
            for (int j = mark + 1; j < endIndex && !char.IsWhiteSpace(text[j]); j++)
            {
                if (j == mark + 1 || text[j] != c || scan.InValue(j)) continue;
                span = new Span(ActiveMarkers.None, attributes, mark + 1, j, j + 1);
                return true;
            }
            return false;
        }

        var marker = c switch
        {
            '*' => ActiveMarkers.Strong,
            '_' => ActiveMarkers.Emphasis,
            '`' => ActiveMarkers.Monospace,
            '#' => ActiveMarkers.Highlight,
            '"' or '\'' when next == '`' => ActiveMarkers.Quote,
            _ => ActiveMarkers.None,
        };
        if (marker == ActiveMarkers.None || active.HasFlag(marker)) return false;

        int seen = (int)marker << (c == '"' ? 1 : 0);
        if (next == c && mark != single && (unclosed & seen << 8) == 0)
        {
            for (int j = mark + 3; j + 1 < endIndex; j++)
            {
                if (text[j] != c || text[j + 1] != c || scan.InValue(j)) continue;
                if (text[mark + 2] == c && j + 2 < endIndex && text[j + 2] == c) j++; // ***x*** is **(*x*)**
                span = new Span(marker, attributes, mark + 2, j, j + 2);
                return true;
            }
            unclosed |= seen << 8;
        }

        // What Asciidoctor has made of the text by then decides: it looks for strong text first and for marked
        // text last, and "<" is "&lt;" and a curly quote "&#8220;" in it.
        int first = mark == single && text[i - 1] == '\\' ? i - 2 : i - 1;
        char before = first < 0 || i == startIndex && c == '#' ? '\0' : text[first];
        if (IsWordChar(before) || before is ';' or ':' or '}' || !scan.Raw && before is '<' or '>' or '&' || scan.ValueEndsAt(first + 1)
            || quoted && c != '*' || closed && before == c
            || c is '`' or '\'' && before == '`' || c == '`' && before is '"' or '\'')
            return false;

        int size = marker == ActiveMarkers.Quote ? 2 : 1;
        int start = mark + size;
        if (start >= endIndex || char.IsWhiteSpace(text[start]) || (unclosed & seen) != 0) return false;
        int limit = c == '#' ? endIndex : text.Length;
        for (int j = start + 1; j + size <= endIndex; j++)
        {
            if (text[j] != (size == 2 ? '`' : c) || size == 2 && text[j + 1] != c || char.IsWhiteSpace(text[j - 1]) || scan.InValue(j)) continue;
            char after = j + size < limit ? text[j + size] : '\0';
            if (IsWordChar(after) && !scan.ValueStartsAt(j + size) || c == '`' && after is '"' or '\'' or '`') continue;
            span = new Span(marker, attributes, start, j, j + size);
            return true;
        }
        unclosed |= seen;
        return false;
    }

    /// <summary>
    /// The id and the roles in the brackets before formatted text: <c>#id.role1.role2</c>, or else a role.
    /// Only what stands before a comma counts.
    /// </summary>
    private static (string? Id, IReadOnlyList<string>? Roles) SpanAttributes(string? list)
    {
        if (list is null) return default;
        int comma = list.IndexOf(',');
        if (comma >= 0) list = list[..comma];
        list = list.Trim();
        string? id = null;
        if (list.Length > 0 && list[0] is '.' or '#')
        {
            int hash = list.IndexOf('#');
            if (hash >= 0)
            {
                int dot = list.IndexOf('.', hash);
                if (dot < 0) dot = list.Length;
                id = dot > hash + 1 ? list[(hash + 1)..dot] : null;
                list = list[..hash] + list[dot..];
            }
            list = list.Replace('.', ' ');
        }
        var roles = list.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return (id, roles.Length > 0 ? roles : null);
    }

    /// <summary>
    /// Finds the first occurrence of <paramref name="ch"/> in <paramref name="text"/>
    /// between <paramref name="startIndex"/> (inclusive) and <paramref name="endIndex"/> (exclusive).
    /// Returns -1 if not found.
    /// </summary>
    private static int IndexOf(string text, char ch, int startIndex, int endIndex)
        => startIndex < endIndex ? text.IndexOf(ch, startIndex, endIndex - startIndex) : -1;

    /// <summary>The <c>]</c> that ends a macro's text; one written <c>\]</c> belongs to the text. -1 when there is none.</summary>
    private static int IndexOfCloseBracket(string text, int startIndex, int endIndex)
    {
        int j = IndexOf(text, ']', startIndex, endIndex);
        while (j > startIndex && text[j - 1] == '\\')
            j = IndexOf(text, ']', j + 1, endIndex);
        return j;
    }

    /// <summary>A macro's text, with <c>\]</c> read as <c>]</c>.</summary>
    private static string BracketText(string text, int start, int end, bool written = false) => Part(text, start, end, written).Replace("\\]", "]");

    /// <summary>
    /// Returns true if <paramref name="c"/> is a word character (letter, digit, or underscore).
    /// Constrained formatting markers cannot open when preceded by a word char,
    /// and cannot close when followed by a word char.
    /// </summary>
    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>
    /// Expands <c>{name}</c> attribute references in <paramref name="text"/>
    /// using the provided <paramref name="attributes"/> dictionary.
    /// Unknown references are left as-is.
    /// </summary>
    // When incrementCounters is false, {counter:name} references expand to their next value but
    // the counter state is NOT mutated. Used by callers that expand a line speculatively (e.g. to
    // test whether it is a block macro) and would otherwise double-increment counters.
    // maxLength: expansion stops once the result is longer than this; the rest is copied as
    // written. For a caller that throws away a result over its limit and must not build it first.
    internal static string ExpandAttributes(string text, IReadOnlyDictionary<string, string> attributes, bool incrementCounters = true,
        int maxLength = int.MaxValue) => ExpandAttributes(text, attributes, incrementCounters, maxLength, scan: null);

    private static string ExpandAttributes(string text, IReadOnlyDictionary<string, string> attributes, bool incrementCounters,
        int maxLength, Scan? scan)
    {
        // Fast path: if no '{' exists, nothing to expand.
        if (!text.Contains('{')) return text;

        var sb = new StringBuilder(text.Length);
        int segmentStart = 0;

        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '{') continue;
            if (sb.Length > maxLength) break;

            // Backslash-escaped brace: \{ → literal { (skip expansion, consume backslash)
            if (i > 0 && text[i - 1] == '\\')
            {
                // Flush text before the backslash (not including it)
                if (i - 1 > segmentStart)
                    sb.Append(text.AsSpan(segmentStart, i - 1 - segmentStart));
                sb.Append('{');
                segmentStart = i + 1; // skip past the '{'
                continue;
            }

            int close = text.IndexOf('}', i + 1);
            if (close > i + 1)
            {
                var name = text[(i + 1)..close];

                // ── Inline counter expansion: {counter:name} / {counter2:name} ──
                if (name.StartsWith("counter:", StringComparison.Ordinal) || name.StartsWith("counter2:", StringComparison.Ordinal))
                {
                    bool silent = name.StartsWith("counter2:", StringComparison.Ordinal);
                    var counterSpec = name[(silent ? "counter2:".Length : "counter:".Length)..];
                    var parts = counterSpec.Split(':', 2);
                    var counterName = parts[0];
                    var seed = parts.Length > 1 ? parts[1] : null;

                    // Get current value
                    attributes.TryGetValue(counterName, out var currentVal);
                    string newVal;
                    if (currentVal == null)
                    {
                        newVal = seed ?? "1";
                    }
                    else if (int.TryParse(currentVal, out var num))
                    {
                        newVal = (num + 1).ToString();
                    }
                    else if (currentVal.Length == 1 && char.IsLetter(currentVal[0]))
                    {
                        newVal = ((char)(currentVal[0] + 1)).ToString();
                    }
                    else
                    {
                        newVal = currentVal;
                    }

                    // Store back via mutable dictionary (unless this is a non-mutating probe).
                    if (incrementCounters && attributes is IDictionary<string, string> mutable)
                        mutable[counterName] = newVal;

                    // Flush preceding plain text
                    if (i > segmentStart)
                        sb.Append(text.AsSpan(segmentStart, i - segmentStart));

                    if (!silent)
                        sb.Append(newVal);

                    i = close;
                    segmentStart = close + 1;
                    continue;
                }

                // ── Conditional attribute substitution: {foo?yes} / {foo!no} ──
                int qIdx = name.IndexOf('?');
                int bIdx = qIdx < 0 ? name.IndexOf('!') : -1; // ? takes precedence over !
                if (qIdx > 0 || bIdx > 0)
                {
                    bool isIfSet = qIdx > 0;
                    int opIdx = isIfSet ? qIdx : bIdx;
                    var attrName = name[..opIdx];
                    var condValue = name[(opIdx + 1)..];
                    if (IsValidAttributeName(attrName))
                    {
                        bool defined = attributes.ContainsKey(attrName);
                        // Flush preceding plain text
                        if (i > segmentStart)
                            sb.Append(text.AsSpan(segmentStart, i - segmentStart));
                        // {foo?yes}: emit condValue when defined; {foo!no}: emit condValue when NOT defined
                        if (isIfSet ? defined : !defined)
                            sb.Append(condValue);
                        i = close;
                        segmentStart = close + 1;
                        continue;
                    }
                }

                if (IsValidAttributeName(name) && attributes.TryGetValue(name, out var value))
                {
                    // Flush preceding plain text as a bulk copy.
                    if (i > segmentStart)
                        sb.Append(text.AsSpan(segmentStart, i - segmentStart));
                    AppendValue(sb, value, scan);
                    i = close; // loop will increment to close + 1
                    segmentStart = close + 1;
                    continue;
                }
            }
            // Not a valid/known attribute reference — leave '{' in place, continue scanning.
        }

        // If no substitutions occurred, return the original string (no allocation).
        if (segmentStart == 0) return text;

        // Flush any remaining text after the last substitution.
        if (segmentStart < text.Length)
            sb.Append(text.AsSpan(segmentStart));

        return sb.ToString();
    }

    private static void AppendValue(StringBuilder sb, string value, Scan? scan)
    {
        if (value.StartsWith("pass:", StringComparison.Ordinal) && value[^1] == ']' && MacroBracket(value, 0) is > 0 and var open)
        {
            // :name: pass:q[...] says which substitutions the value has
            var content = value[(open + 1)..^1];
            if (scan is null)
            {
                sb.Append(content);
                return;
            }
            var taken = scan.Passthroughs ??= [];
            var mark = new char[3];
            Cover(mark, 0, mark.Length, taken, value, content, PassSubstitutions(value[5..open]), null);
            sb.Append(mark);
            return;
        }
        int start = sb.Length;
        sb.Append(value);
        if (scan is not null) (scan.Values ??= []).Add((start, sb.Length));
    }

    /// <summary>
    /// Validates that a string is a legal attribute name: starts with a letter or underscore,
    /// followed by letters, digits, underscores, or hyphens.
    /// </summary>
    private static bool IsValidAttributeName(string name)
    {
        if (name.Length == 0) return false;

        char first = name[0];
        if (!char.IsLetter(first) && first != '_') return false;

        for (int j = 1; j < name.Length; j++)
        {
            char c = name[j];
            if (!char.IsLetterOrDigit(c) && c != '_' && c != '-') return false;
        }

        return true;
    }

    private static readonly string[] UrlSchemes = ["https://", "http://", "file://", "ftp://", "irc://"];

    /// <summary>Where the address begins after the <c>https://</c> (http, file, ftp, irc) at <paramref name="i"/>, or 0 when there is none.</summary>
    private static int UrlStart(string text, int i, int endIndex)
    {
        if (text[i] is not ('h' or 'f' or 'i')) return 0;
        foreach (var scheme in UrlSchemes)
        {
            int start = i + scheme.Length;
            if (start < endIndex && string.CompareOrdinal(text, i, scheme, 0, scheme.Length) == 0)
                return char.IsWhiteSpace(text[start]) || text[start] is '[' or ']' or '_' or '*' ? 0 : start;
        }
        return 0;
    }

    private static bool IsBeforeUrl(char c) => char.IsWhiteSpace(c) || c is '<' or '>' or '&' or '(' or ')' or '[' or ']' or ';' or '"' or '\'';

    private static bool TryParseUrl(string text, int i, char before, int endIndex, out InlineNode link, out int end)
    {
        link = null!;
        int start = UrlStart(text, i, endIndex);
        end = start;
        while (end < endIndex && !char.IsWhiteSpace(text[end]) && text[end] is not ('[' or ']') && !(text[end] == '<' && _scan!.Raw)) end++;

        if (end < endIndex && text[end] == '[' && IndexOfCloseBracket(text, end + 1, endIndex) is > 0 and var close)
        {
            var url = LinkTarget(Part(text, i, end));
            link = close == end + 1 ? new LinkInlineNode { Url = url } : Link(url, text, end + 1, close);
            end = close + 1;
            return true;
        }
        if (before is '"' or '\'') return false;
        if (before == '<')
        {
            int angle = IndexOf(text, '>', start, end);
            if (angle < 0) return false;
            link = new LinkInlineNode { Url = LinkTarget(Part(text, i, angle)) };
            end = angle + 1;
            return true;
        }
        // the end of the sentence is not a part of the address
        while (end > start && text[end - 1] is ',' or '.' or '?' or '!' or ')') end--;
        if (end > start && text[end - 1] is ';' or ':' && text[--end - 1] == ')') end--;
        if (end <= start) return false;
        link = new LinkInlineNode { Url = LinkTarget(Part(text, i, end)) };
        return true;
    }

    /// <summary>The address around the at sign at <paramref name="at"/>, as <c>name@example.org</c>.</summary>
    private static bool TryFindAddress(string text, int at, int startIndex, int endIndex, out int start, out int end)
    {
        start = at;
        end = at + 1;
        while (start > startIndex && (IsWordChar(text[start - 1]) || text[start - 1] is '-' or '.' or '%' or '+')) start--;
        while (start < at && !IsWordChar(text[start])) start++;
        if (start == at || end >= endIndex || !char.IsLetterOrDigit(text[end])) return false;

        while (end < endIndex && (IsWordChar(text[end]) || text[end] is '-' or '.')) end++;
        for (int dot = end - 1; dot > at + 1; dot--)
        {
            if (text[dot] != '.') continue;
            int last = dot + 1;
            while (last < end && text[last] is >= 'a' and <= 'z' or >= 'A' and <= 'Z') last++;
            if (last - dot is < 3 or > 6 || last < end && IsWordChar(text[last])) continue;
            end = last;
            return true;
        }
        return false;
    }

    /// <summary>Where the reference <c>&lt;&lt;id,text&gt;&gt;</c> at <paramref name="i"/> ends, or 0 when there is none.</summary>
    private static int ReferenceEnd(string text, int i, int endIndex)
    {
        if (i + 4 >= endIndex || text[i + 1] != '<' || !IsReferenceStart(text[i + 2])) return 0;
        return text.IndexOf(">>", i + 3, endIndex - i - 3, StringComparison.Ordinal) + 2 is > 1 and var end ? end : 0;
    }

    private static bool IsReferenceStart(char c) => IsWordChar(c) || c is '#' or '/' or '.' or ':' or '{';

    private static readonly string[] SourceExtensions = [".adoc", ".asciidoc", ".asc", ".ad", ".txt"];

    /// <summary>
    /// A reference to an id of this document, or to another document: a path before a number sign, and in the
    /// xref macro also a path with an extension. A path without one is that of an AsciiDoc file; between angle
    /// brackets one with any other extension is too, so <c>&lt;&lt;a.b#c&gt;&gt;</c> goes to what is made of a.b.adoc.
    /// </summary>
    private static InlineNode Reference(string target, string label, bool isMacro, BlockAttributes? list)
    {
        var text = label.Length > 0 ? label : null;
        int hash = target.IndexOf('#');
        var path = hash >= 0 ? target[..hash] : target;
        bool hasExtension = path.LastIndexOf('.') is >= 0 and var dot && path.IndexOf('/', dot) < 0;
        if (hash == 0 || hash < 0 && !(isMacro ? hasExtension : path.EndsWith(".adoc", StringComparison.Ordinal)))
            return new CrossReferenceInlineNode { Target = target[(hash + 1)..], Label = text };
        bool isSource = !isMacro && hasExtension && SourceExtensions.Contains(path[path.LastIndexOf('.')..]);
        return new InterDocumentXrefNode
        {
            Path = isSource || isMacro && hasExtension ? path : path + ".adoc",
            IsSource = isSource,
            Id = hash >= 0 && hash + 1 < target.Length ? target[(hash + 1)..] : null,
            Label = text,
            Role = list?.Named.GetValueOrDefault("role"),
            Window = list?.Named.GetValueOrDefault("window"),
        };
    }

    /// <summary>Where the index term <c>((term))</c> or <c>(((term)))</c> at <paramref name="i"/> ends, or 0 when there is none.</summary>
    private static int IndexTermEnd(string text, int i, int endIndex)
    {
        if (i + 4 >= endIndex || text[i + 1] != '(') return 0;
        int close = text.IndexOf("))", i + 3, endIndex - i - 3, StringComparison.Ordinal);
        if (close < 0) return 0;
        while (close + 2 < endIndex && text[close + 2] == ')') close++;
        return close + 2;
    }

    /// <summary>An anchor, <c>[[id]]</c> or <c>[[id,text]]</c>.</summary>
    private static bool TryParseAnchor(string text, int i, int endIndex, out InlineAnchorNode anchor, out int end)
    {
        anchor = null!;
        end = 0;
        if (i + 2 >= endIndex || text[i + 1] != '[') return false;
        int idEnd = IdEnd(text, i + 2, endIndex);
        if (idEnd == i + 2 || idEnd >= endIndex || text[idEnd] is not (']' or ',' or ' ')) return false;
        int close = text.IndexOf("]]", idEnd, endIndex - idEnd, StringComparison.Ordinal);
        if (close < 0 || text[idEnd] == ' ' && close != idEnd + 1 || text[idEnd] == ']' && close != idEnd) return false;
        var reftext = text[idEnd] == ',' ? Part(text, idEnd + 1, close, written: true).Trim() : null;
        anchor = new InlineAnchorNode { Id = text[(i + 2)..idEnd], Reftext = reftext is { Length: > 0 } ? reftext : null };
        end = close + 2;
        return true;
    }

    /// <summary>The end of the id of an anchor: a letter, <c>_</c> or <c>:</c>, then also digits, <c>-</c> and <c>.</c>.</summary>
    private static int IdEnd(string text, int i, int endIndex)
    {
        if (i < endIndex && (char.IsLetter(text[i]) || text[i] is '_' or ':'))
            while (++i < endIndex && (IsWordChar(text[i]) || text[i] is '-' or ':' or '.')) { }
        return i;
    }

    /// <summary>
    /// A link with the text between its brackets. Where that has an equals sign it is an attribute list,
    /// <c>text,role=name,window=_blank</c>, and a caret at the end of the text opens a new window.
    /// </summary>
    private static InlineLinkMacroNode Link(string url, string text, int start, int close)
    {
        var (label, list) = TextAndAttributes(text, start, close, '=');
        var window = list?.Named.GetValueOrDefault("window");
        if (label.EndsWith('^'))
        {
            label = label[..^1];
            window ??= "_blank";
        }
        return new InlineLinkMacroNode
        {
            Url = url,
            Label = label.Length > 0 ? label : url,
            IsBare = label.Length == 0,
            Window = window,
            Role = list?.Named.GetValueOrDefault("role"),
            Id = list?.Id,
            Title = list?.Title,
            Options = list is { Options.Count: > 0 } ? list.Options : null,
        };
    }

    private static (string Text, BlockAttributes? Attributes) TextAndAttributes(string text, int start, int close, char sign)
    {
        var written = BracketText(text, start, close, written: true);
        if (IndexOf(text, sign, start, close) < 0) return (written, null);
        var list = BlockAttributes.Parse("[" + written.Replace('\n', ' ') + "]", shorthands: false)!;
        var first = list.Positional.Count > 0 ? list.Positional[0] : "";
        return first.Length == written.Length ? (written, null) : (first, list);
    }

    /// <summary>The macro with a name at <paramref name="i"/>: a link, an image, a footnote, a reference, keys, a formula and so on.</summary>
    private static bool TryParseMacro(string text, int i, int endIndex, SubstitutionKind substitutions,
        IReadOnlyDictionary<string, string>? attributes, out InlineNode node, out int end)
    {
        switch (text[i])
        {
            case 'f':
                return TryParseFootnoteMacro(text, i, endIndex, substitutions, attributes, out node, out end);
            case 'x':
                return TryParseXrefMacro(text, i, endIndex, out node, out end);
            case 'l' or 'm' or 'i' or 'a' or 'k' or 'b' or 's':
                return TryParseInlineMacro(text, i, endIndex, out node, out end)
                    || TryParseGenericMacro(text, i, endIndex, attributes, out node, out end);
            default:
                node = null!;
                end = i;
                return false;
        }
    }

    /// <summary>
    /// Tries to parse an inline macro at position <paramref name="pos"/> in <paramref name="text"/>.
    /// Supported forms: <c>link:target[text]</c>, <c>mailto:address[text]</c>, <c>image:target[alt]</c> and <c>anchor:id[text]</c>.
    /// Single colon only (double-colon is a block macro, handled by BlockParser).
    /// </summary>
    private static bool TryParseInlineMacro(string text, int pos, int endIndex, out InlineNode node, out int endPos)
    {
        node = null!;
        endPos = pos;

        // Try "link:" (5), "image:" (6), or "anchor:" (7).
#if !NETSTANDARD2_0
        ReadOnlySpan<char> span = text.AsSpan(pos, Math.Min(8, endIndex - pos));
#else
        string span = text.AsSpan(pos, Math.Min(8, endIndex - pos));
#endif

        string? macroName = null;
        int colonOffset = 0;

        if (span.StartsWith("link:", StringComparison.Ordinal) && (span.Length < 6 || span[5] != ':'))
        {
            macroName = "link";
            colonOffset = 5; // position after "link:"
        }
        else if (span.StartsWith("image:", StringComparison.Ordinal) && (span.Length < 7 || span[6] != ':'))
        {
            macroName = "image";
            colonOffset = 6; // position after "image:"
        }
        else if (span.StartsWith("anchor:", StringComparison.Ordinal) && (span.Length < 8 || span[7] != ':'))
        {
            macroName = "anchor";
            colonOffset = 7; // position after "anchor:"
        }
        else if (span.StartsWith("mailto:", StringComparison.Ordinal) && (span.Length < 8 || span[7] != ':'))
        {
            macroName = "mailto";
            colonOffset = 7; // position after "mailto:"
        }

        if (macroName is null) return false;

        int targetStart = pos + colonOffset;

        // The target ends at the bracket. Only an image can have spaces in its name.
        int openBracket = IndexOf(text, '[', targetStart, endIndex);
        if (openBracket < 0) return false;
        var written = text.AsSpan(targetStart, openBracket - targetStart);
        if (written.IndexOf('\n') >= 0 || macroName != "image" && written.IndexOfAny([' ', '\t', '\u00A0']) >= 0) return false;
        if (macroName == "image" ? text[targetStart] == ' ' || text[openBracket - 1] == ' ' : openBracket == targetStart) return false;
        if (macroName == "anchor" && IdEnd(text, targetStart, openBracket) != openBracket) return false;
        var target = Part(text, targetStart, openBracket);

        // Find the closing bracket within bounds. No nesting support.
        int closeBracket = IndexOfCloseBracket(text, openBracket + 1, endIndex);
        if (closeBracket < 0) return false;

        if (macroName == "link")
        {
            node = Link(LinkTarget(target), text, openBracket + 1, closeBracket);
        }
        else if (macroName == "mailto")
        {
            // As Asciidoctor: mailto:address[text, subject, body]; without text, the address.
            var (label, list) = TextAndAttributes(text, openBracket + 1, closeBracket, ',');
            var url = "mailto:" + target;
            if (list?.Value("subject", 2) is { } subject)
            {
                url += "?subject=" + Uri.EscapeDataString(subject);
                if (list.Value("body", 3) is { } body)
                    url += "&body=" + Uri.EscapeDataString(body);
            }
            node = new InlineLinkMacroNode { Url = url, Label = label.Length > 0 ? label : target, Role = list?.Named.GetValueOrDefault("role") };
        }
        else if (macroName == "anchor")
        {
            var reftext = BracketText(text, openBracket + 1, closeBracket, written: true);
            node = new InlineAnchorNode { Id = target, Reftext = reftext.Length > 0 ? reftext : null };
        }
        else // image
        {
            var list = BlockAttributes.Parse("[" + BracketText(text, openBracket + 1, closeBracket) + "]", shorthands: false)!;
            var role = string.Join(" ", new[] { list.Named.GetValueOrDefault("float"), list.Named.GetValueOrDefault("role") }.Where(r => !string.IsNullOrEmpty(r)));
            node = new InlineImageNode
            {
                Target = target,
                Alt = BlockParser.ImageText(list.Value("alt", 1)) ?? "",
                Width = list.Value("width", 2),
                Height = list.Value("height", 3),
                Role = role.Length > 0 ? role : null,
                Title = BlockParser.ImageText(list.Title),
                Link = list.Named.GetValueOrDefault("link"),
                Window = list.Named.GetValueOrDefault("window"),
            };
        }

        endPos = closeBracket + 1;
        return true;
    }

    /// <summary>
    /// Tries to parse a footnote macro at position <paramref name="pos"/> in <paramref name="text"/>.
    /// Supported forms: <c>footnote:[text]</c>, <c>footnote:id[text]</c>, <c>footnote:id[]</c>, <c>footnoteref:[id,text]</c>.
    /// </summary>
    private static bool TryParseFootnoteMacro(
        string text, int pos, int endIndex, SubstitutionKind substitutions, IReadOnlyDictionary<string, string>? attributes,
        out InlineNode node, out int endPos)
    {
        node = null!;
        endPos = pos;

        const string Name = "footnote", OldName = "footnoteref:[";
        if (string.CompareOrdinal(text, pos, Name, 0, Name.Length) != 0) return false;
        bool isOld = string.CompareOrdinal(text, pos, OldName, 0, OldName.Length) == 0;
        int openBracket = isOld ? pos + OldName.Length - 1 : pos + Name.Length + 1;
        if (openBracket >= endIndex || text[openBracket - 1] != ':') return false;
        while (!isOld && openBracket < endIndex && (IsWordChar(text[openBracket]) || text[openBracket] == '-')) openBracket++;
        if (openBracket >= endIndex || text[openBracket] != '[') return false;

        int closeBracket = FindFootnoteEnd(text, openBracket, endIndex);
        if (closeBracket < 0) return false;

        var id = isOld ? "" : text[(pos + Name.Length + 1)..openBracket];
        var content = BracketText(text, openBracket + 1, closeBracket, written: true);
        if (isOld)
        {
            // The older form has the id in the brackets: footnoteref:[id,text], and footnoteref:[id] to show it again.
            int comma = content.IndexOf(',');
            id = comma < 0 ? content : content[..comma];
            content = comma < 0 ? "" : content[(comma + 1)..];
        }

        if (content.Length == 0)
        {
            if (id.Length == 0) return false;
            node = new FootnoteInlineNode { Id = id, Text = null, Inlines = [] };
        }
        else
        {
            // The text is one line, so it has no hard line break either.
            content = content.Trim().Replace('\n', ' ');
            var inlines = Parse(content, substitutions & ~SubstitutionKind.Attributes, attributes);
            node = new FootnoteInlineNode { Id = id.Length > 0 ? id : null, Text = content, Inlines = inlines };
        }

        endPos = closeBracket + 1;
        return true;
    }

    /// <summary>
    /// Tries to parse an xref macro at position <paramref name="pos"/> in <paramref name="text"/>:
    /// <c>xref:id[text]</c>, <c>xref:path#id[text]</c> or <c>xref:path.adoc[text]</c>.
    /// </summary>
    private static bool TryParseXrefMacro(string text, int pos, int endIndex, out InlineNode node, out int endPos)
    {
        node = null!;
        endPos = pos;

        var span = text.AsSpan(pos, Math.Min(5, endIndex - pos));
        if (!span.StartsWith("xref:", StringComparison.Ordinal)) return false;

        // Ensure it's not a block macro (xref::)
        int start = pos + 5;
        if (start >= endIndex || text[start] == ':' || !IsReferenceStart(text[start])) return false;

        int openBracket = IndexOf(text, '[', start, endIndex);
        if (openBracket < 0 || IndexOf(text, '\n', start, openBracket) >= 0) return false;
        int closeBracket = IndexOfCloseBracket(text, openBracket + 1, endIndex);
        if (closeBracket < 0) return false;

        var (label, list) = TextAndAttributes(text, openBracket + 1, closeBracket, '=');
        node = Reference(Part(text, start, openBracket), label, isMacro: true, list);
        endPos = closeBracket + 1;
        return true;
    }

    private static readonly HashSet<string> KnownMacroNames = ["kbd", "btn", "menu", "icon", "stem", "latexmath", "asciimath", "indexterm", "indexterm2"];
    private static readonly HashSet<string> StemMacroNames = ["stem", "latexmath", "asciimath"];

    /// <summary>
    /// Tries to parse a generic inline macro (kbd, btn, menu) at position <paramref name="pos"/>.
    /// Forms: <c>name:[content]</c> or <c>name:target[content]</c>.
    /// </summary>
    private static bool TryParseGenericMacro(string text, int pos, int endIndex,
        IReadOnlyDictionary<string, string>? attributes,
        out InlineNode node, out int endPos)
    {
        node = null!;
        endPos = pos;

        // Scan forward to find a colon that terminates a word
        int colonIdx = -1;
        for (int j = pos; j < endIndex; j++)
        {
            if (text[j] == ':') { colonIdx = j; break; }
            if (!char.IsLetterOrDigit(text[j])) return false;
        }
        if (colonIdx < 0 || colonIdx == pos) return false;

        var name = text[pos..colonIdx];
        if (!KnownMacroNames.Contains(name)) return false;
        if (name is "kbd" or "btn" or "menu" && attributes?.ContainsKey("experimental") != true) return false;

        // Don't match block macros (::)
        int afterColon = colonIdx + 1;
        if (afterColon < endIndex && text[afterColon] == ':') return false;

        // Find opening bracket
        int openBracket = -1;
        for (int j = afterColon; j < endIndex; j++)
        {
            if (text[j] == '[') { openBracket = j; break; }
            // Target chars: allow letters, digits, spaces, and common punctuation but not whitespace-only
            if (char.IsWhiteSpace(text[j]) && text[j] != ' ') return false;
        }
        if (openBracket < 0) return false;

        var target = Part(text, afterColon, openBracket);

        // Find closing bracket
        int closeBracket = IndexOfCloseBracket(text, openBracket + 1, endIndex);
        if (closeBracket < 0) return false;

        var content = BracketText(text, openBracket + 1, closeBracket);

        if (StemMacroNames.Contains(name))
        {
            // stem:[...] resolves to the document's :stem: interpreter (default asciimath, matching
            // Asciidoctor); latexmath:[...] / asciimath:[...] are explicit.
            var stemType = name == "stem"
                ? (attributes is not null && attributes.TryGetValue("stem", out var s) && s.Length > 0
                    ? s.ToLowerInvariant() : "asciimath")
                : name;
            node = new StemInlineNode { Content = content, StemType = stemType };
        }
        else if (name == "indexterm")
        {
            // indexterm:[primary, secondary, tertiary] — hidden index term (same as (((term))))
            var terms = content.Split(',').Select(t => t.Trim()).ToArray();
            node = new IndexTermHiddenNode { Terms = terms };
        }
        else if (name == "indexterm2")
        {
            // indexterm2:[primary, secondary, tertiary] — visible index term (same as ((term)))
            var terms = content.Split(',').Select(t => t.Trim()).ToArray();
            node = new IndexTermNode { Terms = terms };
        }
        else
        {
            node = new InlineMacroNode { Name = name, Target = target, Content = content };
        }
        endPos = closeBracket + 1;
        return true;
    }

    /// <summary>
    /// The <c>]</c> that ends a footnote: the first that is not written <c>\]</c> and does not belong to a macro
    /// or to the roles before a mark, as in <c>link:a[b]</c> and <c>[.role]#text#</c>. -1 when there is none.
    /// </summary>
    private static int FindFootnoteEnd(string text, int openBracket, int endIndex)
    {
        int wordStart = openBracket + 1, close = 0, depth = 0;
        bool hasColon = false;
        for (int j = openBracket + 1; j < endIndex; j++)
        {
            switch (text[j])
            {
                case ']' when text[j - 1] != '\\':
                    if (depth-- == 0) return j;
                    break;
                case '[' when text[j - 1] != '\\':
                    if (close <= j) close = IndexOfCloseBracket(text, j + 1, endIndex);
                    if (close < 0) return -1;
                    if (hasColon && j > wordStart) depth++;
                    else if (close + 1 < endIndex && text[close + 1] is '#' or '*' or '_' or '`' or '^' or '~') j = close;
                    break;
                case ':':
                    hasColon = true;
                    break;
                case ' ' or '\n':
                    wordStart = j + 1;
                    hasColon = false;
                    break;
            }
        }
        return -1;
    }

    private static readonly char[] SpecialCharacters = ['<', '>', '&'];

    private static void FlushPlain(
        List<InlineNode> nodes, StringBuilder sb, bool doReplacements, bool doPostReplacements,
        string sourceText, int currentIndex, ref int dropped)
    {
        // The run of plain text accumulated so far is `sb` and the characters dropped from it.
        // This is approximate when an attribute substitution made the buffer length diverge from
        // the input length.
        int startIdx = Math.Max(0, currentIndex - sb.Length - dropped);
        dropped = 0;
        if (sb.Length == 0) return;
        var text = sb.ToString();
        if (doReplacements || doPostReplacements)
            text = ReplacementsProcessor.Apply(text, doReplacements, doPostReplacements,
                startsText: startIdx == 0, endsText: currentIndex == sourceText.Length, references: !_scan!.Raw);
        var range = RangeWithin(sourceText, startIdx, currentIndex);
        nodes.Add(_scan!.Raw && text.IndexOfAny(SpecialCharacters) >= 0 ? new PassthroughInlineNode { Content = text, Source = range } : new TextInlineNode { Value = text, Source = range });
        sb.Clear();
    }

    /// <summary>
    /// The target of a link, without the backslashes that protect it from the replacements (<c>v1\...v2</c>).
    /// Asciidoctor also replaces what is not protected, which breaks the link; here the target stays as written.
    /// </summary>
    private static string LinkTarget(string target) => ReplacementsProcessor.Apply(target, typography: true, escapesOnly: true);

    // Memoized newline-offset index for the most recently queried text. Every
    // inline node calls PositionWithin twice (range start + end), and the whole
    // block shares one `text` instance, so caching the newline offsets turns the
    // per-node O(offset) rescan into an O(log n) binary search — i.e. the inline
    // source-range pass drops from O(n·k) to O(n + k·log n). ThreadStatic keeps
    // concurrent parses isolated; the cache is pure (read-only) memoization.
    [ThreadStatic] private static string? _lineIndexText;
    [ThreadStatic] private static int[]? _lineIndexNewlines;

    /// <summary>
    /// Converts a 0-based character offset into <paramref name="text"/> into a
    /// 1-based <see cref="SourcePosition"/>. The returned position is RELATIVE
    /// to <paramref name="text"/> (line 1, col 1 at the start of the buffer);
    /// the block parser that owns the surrounding context can shift these
    /// into document coordinates if it wants document-absolute ranges.
    /// </summary>
    internal static SourcePosition PositionWithin(string text, int charOffset)
    {
        int limit = Math.Min(charOffset, text.Length);

        if (!ReferenceEquals(_lineIndexText, text))
        {
            _lineIndexText = text;
            _lineIndexNewlines = BuildNewlineIndex(text);
        }
        var newlines = _lineIndexNewlines!;

        // lower_bound: number of newline offsets strictly less than `limit` is
        // both the count of line breaks before the offset and the 0-based line.
        int lo = 0, hi = newlines.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (newlines[mid] < limit) lo = mid + 1;
            else hi = mid;
        }
        int line = lo + 1;
        int lineStart = lo == 0 ? 0 : newlines[lo - 1] + 1;
        int col = limit - lineStart + 1;
        return new SourcePosition(line, col);
    }

    private static int[] BuildNewlineIndex(string text)
    {
        int count = 0;
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\n') count++;
        if (count == 0) return Array.Empty<int>();

        var offsets = new int[count];
        int k = 0;
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\n') offsets[k++] = i;
        return offsets;
    }

    /// <summary>
    /// Builds a slice-relative <see cref="SourceRange"/> covering character
    /// offsets <c>[startIdx, endIdxExclusive)</c> in <paramref name="text"/>.
    /// Returns <see cref="SourceRange.None"/> for empty or invalid spans.
    /// </summary>
    internal static SourceRange RangeWithin(string text, int startIdx, int endIdxExclusive)
    {
        if (string.IsNullOrEmpty(text) || endIdxExclusive <= startIdx) return SourceRange.None;
        var start = PositionWithin(text, startIdx);
        // SourceRange end is INCLUSIVE in the AdocNet model, so we point at the
        // last character of the range, not one past it.
        var end = PositionWithin(text, endIdxExclusive - 1);
        return new SourceRange(start, end);
    }
}
