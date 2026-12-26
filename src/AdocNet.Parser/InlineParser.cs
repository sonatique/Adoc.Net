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
    public static IReadOnlyList<InlineNode> Parse(
        string text,
        SubstitutionKind substitutions,
        IReadOnlyDictionary<string, string>? attributes,
        bool hardbreaks = false,
        bool passthroughs = false)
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
    /// Parses the text of a link or a reference, which a converter does when it writes it. Macros are left out:
    /// one in a label would lead back to here.
    /// </summary>
    internal static IReadOnlyList<InlineNode> ParseLabel(string label, IReadOnlyDictionary<string, string> attributes)
    {
        var substitutions = SubstitutionKind.SpecialCharacters | SubstitutionKind.Quotes | SubstitutionKind.Replacements;
        if (!attributes.TryGetValue("smartquotes", out var typography) || !typography.StartsWith("!", StringComparison.Ordinal))
            substitutions |= SubstitutionKind.PostReplacements;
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
        buffer[start] = PassthroughMark;
        buffer[start + 1] = (char)('\uE000' + taken.Count / NumberBase);
        buffer[start + 2] = (char)('\uE000' + taken.Count % NumberBase);
        taken.Add(new Passthrough(written, content, substitutions, attributes, end - start));
    }

    private static bool TryGetPassthrough(string text, int i, int end, out Passthrough passthrough)
    {
        passthrough = default;
        if (text[i] != PassthroughMark || i + 2 >= end || _scan?.Passthroughs is not { } taken) return false;
        int number = (text[i + 1] - '\uE000') * NumberBase + text[i + 2] - '\uE000';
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
                    if (content.Length > 2) Cover(buffer, open + 1, close, taken, content, content, SubstitutionKind.None, null);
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
        // kbd:[], btn:[] and menu:[] need the :experimental: attribute
        bool doExperimental = attributes?.ContainsKey("experimental") == true;
        var nodes = new List<InlineNode>();
        var plain = new StringBuilder();
        int dropped = 0; // characters of the source that `plain` leaves out: backslashes, the marks of curly quotes
        int unclosed = 0;                    // see FindSpan
        int single = -1, quoted = -1;        // see FindSpan
        int doubleEnd = -1, singleEnd = -1;  // where the open curly quotes end
        int literal = -1, literalEnd = -1;   // the last mark of a text whose first one has a backslash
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
                    && FindSpan(text, i + 1, startIndex, endIndex, activeMarkers, -1, false, ref unclosed, out var escaped))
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
                    && FindSpan(text, i + 2, startIndex, endIndex, activeMarkers, -1, false, ref unclosed, out escaped) && escaped.IsDoubled)
                {
                    (literal, literalEnd) = (escaped.Close, escaped.End);
                    plain.Append(text, i + 2, escaped.Start - i - 2);
                    dropped += 2;
                    i = escaped.Start;
                    continue;
                }
                if (doFormatting && (next == '<' && i + 2 < endIndex && text[i + 2] == '<'))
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
                // \http:// or \https:// — suppress URL autolink
                if (doMacros)
                {
                    var escSpan = text.AsSpan(i + 1, Math.Min(8, endIndex - i - 1));
                    if (escSpan.StartsWith("https://", StringComparison.Ordinal) || escSpan.StartsWith("http://", StringComparison.Ordinal))
                    {
                        // Skip the backslash, let the URL pass through as plain text
                        i++; // skip '\', next iteration will see 'h' but we need to prevent autolink
                        // Emit the URL as plain text
                        int urlStart = i;
                        while (i < endIndex && !char.IsWhiteSpace(text[i]) && text[i] != '[')
                            i++;
                        var url = text[urlStart..i];
                        plain.Append(url);
                        dropped++;
                        continue;
                    }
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

            // ── Cross-reference: <<id>> or <<id,label>> ────────────────────
            if (doFormatting && c == '<' && i + 1 < endIndex && text[i + 1] == '<')
            {
                int closeIdx = text.IndexOf(">>", i + 2, StringComparison.Ordinal);
                if (closeIdx > i + 2 && closeIdx < endIndex)
                {
                    var inner = Part(text, i + 2, closeIdx, written: true);
                    if (inner.Length > 0)
                    {
                        int nodeStart = i;
                        FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                        int commaIdx = inner.IndexOf(',');
                        var target = commaIdx > 0 ? inner[..commaIdx].Trim() : inner.Trim();
                        var label = commaIdx > 0 ? inner[(commaIdx + 1)..].Trim() : null;

                        // Detect inter-document xref: target contains .adoc# or ends with .adoc
                        if (target.Contains(".adoc#", StringComparison.Ordinal) || target.EndsWith(".adoc", StringComparison.Ordinal))
                        {
                            int hashIdx = target.IndexOf('#');
                            if (hashIdx >= 0)
                            {
                                var path = target[..hashIdx];
                                var id = target[(hashIdx + 1)..];
                                nodes.Add(new InterDocumentXrefNode { Path = path, Id = id.Length > 0 ? id : null, Label = label is { Length: > 0 } ? label : null });
                            }
                            else
                            {
                                nodes.Add(new InterDocumentXrefNode { Path = target, Id = null, Label = label is { Length: > 0 } ? label : null });
                            }
                        }
                        else if (commaIdx > 0)
                        {
                            nodes.Add(new CrossReferenceInlineNode { Target = target, Label = label is { Length: > 0 } ? label : null });
                        }
                        else
                        {
                            nodes.Add(new CrossReferenceInlineNode { Target = target });
                        }
                        i = closeIdx + 2;
                        nodes[^1].Source = RangeWithin(text, nodeStart, i);
                        continue;
                    }
                }
            }

            // ── Inline anchor: [[id]] or [[id,reftext]] ────────────────────────
            if (doFormatting && c == '[' && i + 1 < endIndex && text[i + 1] == '[')
            {
                int closeIdx = text.IndexOf("]]", i + 2, StringComparison.Ordinal);
                if (closeIdx > i + 2 && closeIdx + 2 <= endIndex)
                {
                    var content = Part(text, i + 2, closeIdx);
                    if (content.Length > 0)
                    {
                        int nodeStart = i;
                        FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                        var commaIdx = content.IndexOf(',');
                        string id;
                        string? reftext = null;
                        if (commaIdx > 0)
                        {
                            id = content[..commaIdx].Trim();
                            reftext = content[(commaIdx + 1)..].Trim();
                        }
                        else
                        {
                            id = content;
                        }
                        i = closeIdx + 2;
                        nodes.Add(new InlineAnchorNode { Id = id, Reftext = reftext, Source = RangeWithin(text, nodeStart, i) });
                        continue;
                    }
                }
            }

            // ── Inline macros: link:target[label], mailto:address[label], image:target[alt], anchor:id[reftext] ──
            if (doMacros && (c == 'l' || c == 'm' || c == 'i' || c == 'a'))
            {
                if (TryParseInlineMacro(text, i, endIndex, attributes, out var macroNode, out var macroEnd))
                {
                    int nodeStart = i;
                    FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                    i = macroEnd;
                    macroNode.Source = RangeWithin(text, nodeStart, i);
                    nodes.Add(macroNode);
                    continue;
                }
            }

            // ── Footnote macro: footnote:[text], footnote:id[text], footnote:id[] ─
            if (doMacros && c == 'f')
            {
                if (TryParseFootnoteMacro(text, i, endIndex, substitutions, attributes, out var footnoteNode, out var fnEnd))
                {
                    int nodeStart = i;
                    FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                    i = fnEnd;
                    footnoteNode.Source = RangeWithin(text, nodeStart, i);
                    nodes.Add(footnoteNode);
                    continue;
                }
            }

            // ── Xref macro: xref:path[label] or xref:path#id[label] ──────────
            if (doMacros && c == 'x')
            {
                if (TryParseXrefMacro(text, i, endIndex, out var xrefNode, out var xrefEnd))
                {
                    int nodeStart = i;
                    FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                    i = xrefEnd;
                    xrefNode.Source = RangeWithin(text, nodeStart, i);
                    nodes.Add(xrefNode);
                    continue;
                }
            }

            // ── Generic inline macros: kbd:[...], btn:[...], menu:target[...], icon:name[...] ──
            // kbd:, btn:, menu: require :experimental: attribute; icon: is always available
            if (doMacros && (c == 'k' || c == 'b' || c == 'm' || c == 'i' || c == 's' || c == 'l' || c == 'a'))
            {
                // Skip kbd/btn/menu when :experimental: is not set
                // icon:, stem:, latexmath:, asciimath: are always available
                bool isExperimentalMacro = c is 'k' or 'b' or 'm';
                if (!isExperimentalMacro || doExperimental)
                {
                    if (TryParseGenericMacro(text, i, endIndex, attributes, out var genericMacro, out var gmEnd))
                    {
                        int nodeStart = i;
                        FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                        i = gmEnd;
                        genericMacro.Source = RangeWithin(text, nodeStart, i);
                        nodes.Add(genericMacro);
                        continue;
                    }
                }
            }

            // ── Bare URL: http:// or https:// ─────────────────────────────────
            // Also handles URL[label] shorthand (e.g., https://example.com[Example])
            if (doMacros && c == 'h')
            {
                var remaining = text.AsSpan(i, Math.Min(8, endIndex - i));
                if (remaining.StartsWith("https://", StringComparison.Ordinal) || remaining.StartsWith("http://", StringComparison.Ordinal))
                {
                    // Determine scheme length to check for host component
                    int schemeEnd = i + (remaining.StartsWith("https://", StringComparison.Ordinal) ? 8 : 7);
                    // Don't auto-link bare scheme-only URLs (e.g., "https://" with no host)
                    if (schemeEnd >= endIndex || char.IsWhiteSpace(text[schemeEnd]) || text[schemeEnd] == '_' || text[schemeEnd] == '*' || text[schemeEnd] == '[')
                    {
                        plain.Append(c);
                        i++;
                        continue;
                    }

                    int nodeStart = i;
                    FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                    int start = i;
                    while (i < endIndex && !char.IsWhiteSpace(text[i]) && text[i] != '[') i++;
                    while (text[i - 1] is '.' or ',' or ';' or ':' or '!' or ')' or '?') i--; // the end of the sentence
                    var url = LinkTarget(Part(text, start, i));

                    // Check for [label] suffix
                    if (i < endIndex && text[i] == '[')
                    {
                        int closeBracket = IndexOfCloseBracket(text, i + 1, endIndex);
                        if (closeBracket > i + 1)
                        {
                            var label = BracketText(text, i + 1, closeBracket, written: true);
                            string? window = null;
                            // Strip trailing ^ (opens in new window indicator)
                            if (label.EndsWith('^'))
                            {
                                label = label[..^1];
                                window = "_blank";
                            }
                            i = closeBracket + 1;
                            nodes.Add(new InlineLinkMacroNode { Url = url, Label = label, Window = window, Source = RangeWithin(text, nodeStart, i) });
                        }
                        else if (closeBracket == i + 1)
                        {
                            // Empty brackets: URL[] — use URL as label
                            i = closeBracket + 1;
                            nodes.Add(new LinkInlineNode { Url = url, Source = RangeWithin(text, nodeStart, i) });
                        }
                        else
                        {
                            nodes.Add(new LinkInlineNode { Url = url, Source = RangeWithin(text, nodeStart, i) });
                        }
                    }
                    else
                    {
                        nodes.Add(new LinkInlineNode { Url = url, Source = RangeWithin(text, nodeStart, i) });
                    }
                    continue;
                }
            }

            // ── Email auto-link: user@domain.tld ─────────────────────────────
            if (doMacros && c == '@' && i > startIndex && i + 1 < endIndex)
            {
                // Walk backward to find start of local part
                int localStart = i - 1;
                while (localStart >= startIndex && (char.IsLetterOrDigit(text[localStart]) || text[localStart] == '.' || text[localStart] == '_' || text[localStart] == '-' || text[localStart] == '+'))
                    localStart--;
                localStart++; // back to first valid char

                if (localStart < i)
                {
                    // Walk forward to find end of domain part
                    int domainEnd = i + 1;
                    bool hasDot = false;
                    while (domainEnd < endIndex && (char.IsLetterOrDigit(text[domainEnd]) || text[domainEnd] == '.' || text[domainEnd] == '-'))
                    {
                        if (text[domainEnd] == '.') hasDot = true;
                        domainEnd++;
                    }

                    // Trim trailing dots/punctuation from domain
                    while (domainEnd > i + 1 && (text[domainEnd - 1] == '.' || text[domainEnd - 1] == ',' || text[domainEnd - 1] == ';' || text[domainEnd - 1] == ':'))
                        domainEnd--;

                    if (hasDot && domainEnd > i + 1)
                    {
                        var email = text[localStart..domainEnd];
                        // Remove the local part we already added to plain text buffer
                        var localPart = text[localStart..i];
                        if (plain.Length >= localPart.Length)
                            plain.Length -= localPart.Length;
                        FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, localStart, ref dropped);
                        i = domainEnd;
                        nodes.Add(new InlineLinkMacroNode { Url = "mailto:" + email, Label = email, Source = RangeWithin(text, localStart, i) });
                        continue;
                    }
                }
            }

            // ── Index terms: (((hidden))) and ((visible)) ─────────────────────
            if (doMacros && c == '(' && i + 1 < endIndex && text[i + 1] == '(')
            {
                // Check for hidden index term (((term))) first
                if (i + 2 < endIndex && text[i + 2] == '(')
                {
                    int closeIdx = text.IndexOf(")))", i + 3, StringComparison.Ordinal);
                    if (closeIdx > i + 3 && closeIdx + 3 <= endIndex)
                    {
                        int nodeStart = i;
                        var inner = Part(text, i + 3, closeIdx);
                        var terms = inner.Split(',').Select(t => t.Trim()).ToArray();
                        FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                        i = closeIdx + 3;
                        nodes.Add(new IndexTermHiddenNode { Terms = terms, Source = RangeWithin(text, nodeStart, i) });
                        continue;
                    }
                }
                // Check for visible index term ((term))
                // Make sure we don't match ((( which was handled above
                if (!(i + 2 < endIndex && text[i + 2] == '('))
                {
                    int closeIdx = text.IndexOf("))", i + 2, StringComparison.Ordinal);
                    if (closeIdx > i + 2 && closeIdx + 2 <= endIndex)
                    {
                        // Ensure we don't match ))) — the close should not be followed by )
                        if (closeIdx + 2 >= endIndex || text[closeIdx + 2] != ')')
                        {
                            int nodeStart = i;
                            var inner = text[(i + 2)..closeIdx];
                            var terms = inner.Split(',').Select(t => t.Trim()).ToArray();
                            FlushPlain(nodes, plain, doReplacements, doPostReplacements, text, i, ref dropped);
                            i = closeIdx + 2;
                            nodes.Add(new IndexTermNode { Terms = terms, Source = RangeWithin(text, nodeStart, i) });
                            continue;
                        }
                    }
                }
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
                && FindSpan(text, i, startIndex, endIndex, activeMarkers, single, i == quoted, ref unclosed, out var span))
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
    /// can open there; <paramref name="quoted"/> says that a curly quote stands right before <paramref name="i"/>.
    /// Marks without another end are kept in <paramref name="unclosed"/>, and not looked for again in the same range.
    /// </summary>
    private static bool FindSpan(string text, int i, int startIndex, int endIndex, ActiveMarkers active,
        int single, bool quoted, ref int unclosed, out Span span)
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
            || quoted && c != '*'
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
    /// Checks whether position <paramref name="pos"/> is a valid location for a
    /// constrained opening marker. The marker must not be preceded by a word character,
    /// and the character immediately after must not be whitespace.
    /// </summary>
    private static bool IsConstrainedOpenValid(string text, int pos, int endIndex)
    {
        if (pos > 0 && IsWordChar(text[pos - 1]))
            return false;
        if (pos + 1 >= endIndex || char.IsWhiteSpace(text[pos + 1]))
            return false;
        return true;
    }

    /// <summary>
    /// Checks whether position <paramref name="pos"/> is a valid location for a
    /// constrained closing marker. The character before the marker must not be whitespace,
    /// and the marker must not be followed by a word character.
    /// </summary>
    private static bool IsConstrainedCloseValid(string text, int pos, int endIndex)
    {
        if (pos > 0 && char.IsWhiteSpace(text[pos - 1]))
            return false;
        if (pos + 1 < endIndex && IsWordChar(text[pos + 1]))
            return false;
        return true;
    }

    /// <summary>
    /// Finds the first valid constrained closing marker for <paramref name="ch"/>
    /// in the range [<paramref name="startIndex"/>, <paramref name="endIndex"/>).
    /// A valid closing position must satisfy <see cref="IsConstrainedCloseValid"/>.
    /// Returns -1 if no valid closing marker is found.
    /// </summary>
    private static int FindConstrainedClose(string text, char ch, int startIndex, int endIndex)
    {
        for (int i = startIndex; i < endIndex; i++)
        {
            if (text[i] == ch && IsConstrainedCloseValid(text, i, endIndex))
                return i;
        }
        return -1;
    }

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

    /// <summary>
    /// Tries to parse an inline macro at position <paramref name="pos"/> in <paramref name="text"/>.
    /// Supported forms: <c>link:target[label]</c> and <c>image:target[alt]</c>.
    /// Single colon only (double-colon is a block macro, handled by BlockParser).
    /// </summary>
    private static bool TryParseInlineMacro(string text, int pos, int endIndex, IReadOnlyDictionary<string, string>? attributes, out InlineNode node, out int endPos)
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

        // Find the opening bracket within bounds.
        int openBracket = IndexOf(text, '[', targetStart, endIndex);
        if (openBracket < 0) return false;

        // Target is the text between the colon and the opening bracket.
        var target = Part(text, targetStart, openBracket);
        if (target.Length == 0 && macroName is "link" or "mailto") return false; // link: and mailto: require a target
        if (macroName == "mailto" && target.Any(char.IsWhiteSpace)) return false; // an address, as Asciidoctor reads it

        // Find the closing bracket within bounds. No nesting support.
        int closeBracket = IndexOfCloseBracket(text, openBracket + 1, endIndex);
        if (closeBracket < 0) return false;

        var bracketContent = BracketText(text, openBracket + 1, closeBracket, written: macroName is "link" or "mailto");

        if (macroName == "link")
        {
            target = LinkTarget(target);
            bool linkattrs = attributes is not null && attributes.ContainsKey("linkattrs");
            if (linkattrs && bracketContent.Contains(','))
            {
                ParseLinkAttributes(bracketContent, target, out node);
            }
            else
            {
                var label = bracketContent.Length > 0 ? bracketContent : target;
                string? window = null;
                if (label.EndsWith('^'))
                {
                    label = label[..^1];
                    window = "_blank";
                }
                node = new InlineLinkMacroNode { Url = target, Label = label, Window = window };
            }
        }
        else if (macroName == "mailto")
        {
            // As Asciidoctor: mailto:address[text, subject, body]; without text, the address.
            var parts = bracketContent.Split(',');
            var url = "mailto:" + target;
            if (parts.Length > 1 && parts[1].Trim().Length > 0)
            {
                url += "?subject=" + Uri.EscapeDataString(parts[1].Trim());
                if (parts.Length > 2 && parts[2].Trim().Length > 0)
                    url += "&body=" + Uri.EscapeDataString(parts[2].Trim());
            }
            var label = parts[0].Trim();
            node = new InlineLinkMacroNode { Url = url, Label = label.Length > 0 ? label : target };
        }
        else if (macroName == "anchor")
        {
            if (target.Length == 0) return false; // anchor: requires an id
            var reftext = bracketContent.Length > 0 ? bracketContent : null;
            node = new InlineAnchorNode { Id = target, Reftext = reftext };
        }
        else // image
        {
            var imgAttrs = BlockParser.ParseImageAttributes(bracketContent);
            node = new InlineImageNode
            {
                Target = target,
                Alt = imgAttrs.Alt,
                Width = imgAttrs.Width,
                Height = imgAttrs.Height,
            };
        }

        endPos = closeBracket + 1;
        return true;
    }

    /// <summary>
    /// Parses link bracket content with named attributes (when :linkattrs: is enabled).
    /// Format: "label, window=_blank, role=external"
    /// </summary>
    private static void ParseLinkAttributes(string bracketContent, string target, out InlineNode node)
    {
        string label = "";
        string? window = null;
        string? role = null;

        var parts = bracketContent.Split(',');
        for (int pi = 0; pi < parts.Length; pi++)
        {
            var part = parts[pi].Trim();
            var eqIdx = part.IndexOf('=');
            if (eqIdx > 0)
            {
                var key = part[..eqIdx].Trim();
                var value = part[(eqIdx + 1)..].Trim();
                // Strip surrounding quotes
                if (value.Length >= 2 && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
                    value = value[1..^1];
                if (string.Equals(key, "window", StringComparison.OrdinalIgnoreCase))
                    window = value;
                else if (string.Equals(key, "role", StringComparison.OrdinalIgnoreCase))
                    role = value;
            }
            else if (pi == 0)
            {
                label = part;
            }
        }

        if (label.Length == 0)
            label = target;

        node = new InlineLinkMacroNode { Url = target, Label = label, Window = window, Role = role };
    }

    /// <summary>
    /// Tries to parse a footnote macro at position <paramref name="pos"/> in <paramref name="text"/>.
    /// Supported forms: <c>footnote:[text]</c>, <c>footnote:id[text]</c>, <c>footnote:id[]</c>.
    /// </summary>
    private static bool TryParseFootnoteMacro(
        string text, int pos, int endIndex, SubstitutionKind substitutions, IReadOnlyDictionary<string, string>? attributes,
        out FootnoteInlineNode node, out int endPos)
    {
        node = null!;
        endPos = pos;

        var span = text.AsSpan(pos, Math.Min(10, endIndex - pos));
        if (!span.StartsWith("footnote:", StringComparison.Ordinal)) return false;

        // Ensure it's not a block macro (footnote::)
        int afterColon = pos + 9; // position after "footnote:"
        if (afterColon < endIndex && text[afterColon] == ':') return false;

        // Find the opening bracket
        int openBracket = -1;
        for (int j = afterColon; j < endIndex; j++)
        {
            if (text[j] == '[') { openBracket = j; break; }
            // Only allow word characters in the ID
            if (!char.IsLetterOrDigit(text[j]) && text[j] != '_' && text[j] != '-') return false;
        }
        if (openBracket < 0) return false;

        // Find the closing bracket (handle nested brackets for inline content)
        int closeBracket = FindMatchingCloseBracket(text, openBracket, endIndex);
        if (closeBracket < 0) return false;

        // Extract ID (between colon and bracket) — empty string means anonymous
        var idText = text[afterColon..openBracket];
        string? id = idText.Length > 0 ? idText : null;

        // Extract bracket content
        var bracketContent = Part(text, openBracket + 1, closeBracket, written: true);

        if (bracketContent.Length == 0 && id is not null)
        {
            // Back-reference: footnote:id[]
            node = new FootnoteInlineNode { Id = id, Text = null, Inlines = [] };
        }
        else
        {
            // Anonymous or named with text
            var inlines = Parse(bracketContent, substitutions & ~SubstitutionKind.Attributes, attributes, _scan!.Breaks == HardBreaks.Every);
            node = new FootnoteInlineNode { Id = id, Text = bracketContent, Inlines = inlines };
        }

        endPos = closeBracket + 1;
        return true;
    }

    /// <summary>
    /// Tries to parse an xref macro at position <paramref name="pos"/> in <paramref name="text"/>.
    /// Supported form: <c>xref:path#id[label]</c> or <c>xref:path[label]</c>.
    /// </summary>
    private static bool TryParseXrefMacro(string text, int pos, int endIndex, out InterDocumentXrefNode node, out int endPos)
    {
        node = null!;
        endPos = pos;

        var span = text.AsSpan(pos, Math.Min(5, endIndex - pos));
        if (!span.StartsWith("xref:", StringComparison.Ordinal)) return false;

        // Ensure it's not a block macro (xref::)
        int afterColon = pos + 5;
        if (afterColon < endIndex && text[afterColon] == ':') return false;

        // Scan path characters until '['
        int openBracket = -1;
        for (int j = afterColon; j < endIndex; j++)
        {
            if (text[j] == '[') { openBracket = j; break; }
            char ch = text[j];
            if (!(char.IsLetterOrDigit(ch) || ch == '/' || ch == '.' || ch == '-' || ch == '_' || ch == '#' || ch == ':'))
                return false;
        }
        if (openBracket < 0 || openBracket == afterColon) return false;

        // Find closing bracket
        int closeBracket = IndexOfCloseBracket(text, openBracket + 1, endIndex);
        if (closeBracket < 0) return false;

        var target = Part(text, afterColon, openBracket);
        var label = BracketText(text, openBracket + 1, closeBracket, written: true);

        // Split target on '#' for optional fragment
        int hashIdx = target.IndexOf('#');
        string path;
        string? id;
        if (hashIdx >= 0)
        {
            path = target[..hashIdx];
            var fragment = target[(hashIdx + 1)..];
            id = fragment.Length > 0 ? fragment : null;
        }
        else
        {
            path = target;
            id = null;
        }

        node = new InterDocumentXrefNode
        {
            Path = path,
            Id = id,
            Label = label.Length > 0 ? label : null,
        };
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
    /// Finds the matching closing bracket ']' for an opening bracket at <paramref name="openBracket"/>,
    /// handling nested bracket pairs.
    /// </summary>
    private static int FindMatchingCloseBracket(string text, int openBracket, int endIndex)
    {
        if (IndexOf(text, ']', openBracket, endIndex) < 0) return -1;
        int depth = 1;
        for (int j = openBracket + 1; j < endIndex; j++)
        {
            if (text[j] == '[') depth++;
            else if (text[j] == ']')
            {
                depth--;
                if (depth == 0) return j;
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
