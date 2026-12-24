using System.Text;

namespace AdocNet.Converters.Pdf;

internal sealed partial class PdfWriter
{
    // ── Word wrapping ───────────────────────────────────────────────────

    /// <summary>Characters that must never appear at the start of a wrapped line.</summary>
    private static readonly HashSet<char> NoStartChars =
    [
        ')', ']', '}', '>', ',', '.', ';', ':', '!', '?',
        '\u2014', // em dash
        '\u2013', // en dash
        '\u2019', // right single quote
        '\u201D', // right double quote
        '\u2010', // hyphen
        '\u2026', // ellipsis
    ];

    internal List<string> WrapText(string text, string font, float fontSize, float maxWidth)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(text))
        {
            result.Add("");
            return result;
        }

        var words = text.Split(' ');
        var currentLine = new StringBuilder();
        float currentWidth = 0;
        float spaceWidth = MeasureText(" ", font, fontSize);
        float hyphenWidth = MeasureText("-", font, fontSize);

        foreach (var word in words)
        {
            float wordWidth = MeasureText(word, font, fontSize);

            if (currentLine.Length > 0 && currentWidth + spaceWidth + wordWidth > maxWidth)
            {
                // Try hyphenation before breaking to next line
                if (HyphenationEnabled && TryHyphenate(word, font, fontSize,
                    maxWidth - currentWidth - spaceWidth, hyphenWidth,
                    out var firstPart, out var remainder))
                {
                    currentLine.Append(' ');
                    currentLine.Append(firstPart);
                    currentLine.Append('-');
                    result.Add(currentLine.ToString());
                    currentLine.Clear();
                    currentLine.Append(remainder);
                    currentWidth = MeasureText(remainder, font, fontSize);
                    continue;
                }

                result.Add(currentLine.ToString());
                currentLine.Clear();
                currentWidth = 0;
            }

            if (currentLine.Length > 0)
            {
                currentLine.Append(' ');
                currentWidth += spaceWidth;
            }

            currentLine.Append(word);
            currentWidth += wordWidth;
        }

        if (currentLine.Length > 0)
            result.Add(currentLine.ToString());

        // Post-process: pull no-start punctuation back to previous line
        FixLineStartPunctuation(result);

        return result;
    }

    /// <summary>
    /// Attempts to break a word at a hyphenation point so the first part
    /// (plus a trailing hyphen) fits within the available width.
    /// Returns false if no suitable break point exists.
    /// </summary>
    private bool TryHyphenate(string word, string font, float fontSize,
        float availableWidth, float hyphenWidth,
        out string firstPart, out string remainder)
    {
        firstPart = "";
        remainder = "";

        var breakPoints = Hyphenator.GetBreakPoints(word);
        if (breakPoints.Count == 0)
            return false;

        // Try break points from largest to smallest to find the longest fragment that fits
        for (int i = breakPoints.Count - 1; i >= 0; i--)
        {
            int bp = breakPoints[i];
            string candidate = word.Substring(0, bp);
            float candidateWidth = MeasureText(candidate, font, fontSize) + hyphenWidth;

            if (candidateWidth <= availableWidth)
            {
                firstPart = candidate;
                remainder = word.Substring(bp);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// If a line starts with a character from <see cref="NoStartChars"/>,
    /// move that character (and any preceding space) back to the previous line.
    /// </summary>
    private static void FixLineStartPunctuation(List<string> lines)
    {
        for (int i = 1; i < lines.Count; i++)
        {
            if (lines[i].Length > 0 && NoStartChars.Contains(lines[i][0]))
            {
                // Find how many leading no-start characters to pull back
                int pullCount = 0;
                while (pullCount < lines[i].Length && NoStartChars.Contains(lines[i][pullCount]))
                    pullCount++;

                string pulled = lines[i].Substring(0, pullCount);
                string remaining = lines[i].Substring(pullCount).TrimStart();

                lines[i - 1] += pulled;

                if (remaining.Length > 0)
                    lines[i] = remaining;
                else
                {
                    lines.RemoveAt(i);
                    i--;
                }
            }
        }
    }

    /// <summary>
    /// Marks a hard line break in a segment's text: wrapping ends the line there. U+2028 LINE
    /// SEPARATOR, kept apart from the soft line feeds that inline text carries.
    /// </summary>
    internal const char HardBreak = (char)0x2028;

    /// <summary>Splits segments at their hard-break marks: one segment list per line.</summary>
    internal static List<List<TextSegment>> SplitAtHardBreaks(List<TextSegment> segments)
    {
        var lines = new List<List<TextSegment>> { new() };
        foreach (var seg in segments)
        {
            var parts = seg.Text.Split(HardBreak);
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) lines.Add(new List<TextSegment>());
                if (parts[i].Length > 0) lines[^1].Add(seg with { Text = parts[i] });
            }
        }
        return lines;
    }

    private static bool HasHardBreak(List<TextSegment> segments) =>
        segments.Exists(s => s.Text.IndexOf(HardBreak) >= 0);

    internal List<List<TextSegment>> WrapSegments(List<TextSegment> segments, float maxWidth)
    {
        if (HasHardBreak(segments))
            return SplitAtHardBreaks(segments).SelectMany(line => WrapSegments(line, maxWidth)).ToList();

        var result = new List<List<TextSegment>>();
        var currentLine = new List<TextSegment>();
        float currentWidth = 0;
        var wordBuffer = new StringBuilder();

        foreach (var seg in segments)
        {
            float spaceWidth = MeasureText(" ", seg.Font, seg.FontSize);

            // Split segment text into words for word-level wrapping
            var words = seg.Text.Split(' ');
            wordBuffer.Clear();

            for (int i = 0; i < words.Length; i++)
            {
                var word = words[i];
                bool bufferEndsWithSpace = wordBuffer.Length > 0 && wordBuffer[^1] == ' ';
                bool prevEndsWithSpace = currentLine.Count > 0
                    && currentLine[^1].Text.Length > 0 && currentLine[^1].Text[^1] == ' ';

                // Text glued to the previous segment ("LAP" + ".") is not a break opportunity:
                // lines only break at whitespace, so it stays on the line. Legacy layout only
                // treats closing punctuation that way (it inserts a space before other words).
                bool glued = i == 0 && wordBuffer.Length == 0 && currentLine.Count > 0 && !prevEndsWithSpace
                    && word.Length > 0 && (!SynthesizeSegmentSpaces || IsTightFollowingPunctuation(word[0]));

                // Separator before this word, decided once for both the fit check and the output:
                // inside a segment it is the space the split removed; before a segment's first word
                // the legacy layout synthesizes one unless the previous text already ends with a
                // space or this word opens with closing punctuation (issue #64).
                // A formula is one word drawn as is: the text around it carries its spaces.
                bool separator = seg.Graphic is null && (i > 0
                    ? (wordBuffer.Length > 0 ? !bufferEndsWithSpace : currentWidth > 0 && !prevEndsWithSpace)
                    : wordBuffer.Length == 0 && currentWidth > 0 && SynthesizeSegmentSpaces && !prevEndsWithSpace
                      && !glued && !(word.Length > 0 && IsTightFollowingPunctuation(word[0])));
                float wordWidth = seg.Graphic is not null ? MeasureSegment(seg) : MeasureText(word, seg.Font, seg.FontSize);
                float neededWidth = separator ? spaceWidth + wordWidth : wordWidth;

                // Prawn also breaks after a hyphen inside a word ("non-byte-" / "aligned"): put the
                // longest prefix ending in '-' that still fits on this line, wrap the rest.
                while (seg.Graphic is null && BreakAfterHyphens && !glued && currentWidth + neededWidth > maxWidth && word.Length > 1 && word.IndexOf('-', 1) > 0)
                {
                    float lead = neededWidth - wordWidth; // separator space before the word, if any
                    int cut = -1;
                    for (int k = word.Length - 2; k >= 1; k--)
                    {
                        if (word[k] == '-' && currentWidth + lead + MeasureText(word.Substring(0, k + 1), seg.Font, seg.FontSize) <= maxWidth)
                        {
                            cut = k;
                            break;
                        }
                    }
                    if (cut < 0) break;
                    if (separator)
                        wordBuffer.Append(' ');
                    wordBuffer.Append(word, 0, cut + 1);
                    currentLine.Add(seg with { Text = wordBuffer.ToString() });
                    wordBuffer.Clear();
                    result.Add(currentLine);
                    currentLine = new List<TextSegment>(currentLine.Count);
                    currentWidth = 0;
                    word = word.Substring(cut + 1);
                    wordWidth = MeasureText(word, seg.Font, seg.FontSize);
                    neededWidth = wordWidth;
                    separator = false;
                }

                // Like Prawn, a glued word that does not fit takes the word before it to the next line.
                if (glued && currentWidth + neededWidth > maxWidth && CutLastWord(currentLine) is { } lastWord)
                {
                    result.Add(currentLine);
                    currentLine = lastWord;
                    currentWidth = lastWord.Sum(MeasureSegment);
                }

                if (!glued && currentWidth + neededWidth > maxWidth && (currentLine.Count > 0 || wordBuffer.Length > 0))
                {
                    // Flush word buffer as a segment on the current line
                    if (wordBuffer.Length > 0)
                    {
                        currentLine.Add(seg with { Text = wordBuffer.ToString() });
                        wordBuffer.Clear();
                    }

                    result.Add(currentLine);
                    currentLine = new List<TextSegment>(currentLine.Count);
                    currentWidth = 0;
                    neededWidth = wordWidth;
                    separator = false;
                }

                if (separator)
                    wordBuffer.Append(' ');
                wordBuffer.Append(word);
                currentWidth += neededWidth;
            }

            // Flush remaining words in buffer
            if (wordBuffer.Length > 0)
            {
                currentLine.Add(seg with { Text = wordBuffer.ToString() });
            }
        }

        if (currentLine.Count > 0)
            result.Add(currentLine);

        if (result.Count == 0)
            result.Add([]);

        return result;
    }

    /// <summary>Takes the text after a line's last space off it; null when the line is one word.</summary>
    private static List<TextSegment>? CutLastWord(List<TextSegment> line)
    {
        for (int i = line.Count - 1; i >= 0; i--)
        {
            string text = line[i].Text;
            int space = line[i].Graphic is null ? text.LastIndexOf(' ') : -1;
            if (space < 0) continue;

            string rest = text[..space].TrimEnd(' ');
            if (rest.Length == 0 && i == 0) return null;
            var word = line.GetRange(i, line.Count - i);
            line.RemoveRange(i, line.Count - i);
            if (rest.Length > 0) line.Add(word[0] with { Text = rest });
            if (space == text.Length - 1) word.RemoveAt(0);
            else word[0] = word[0] with { Text = text[(space + 1)..] };
            return word;
        }
        return null;
    }

    /// <summary>
    /// Punctuation that should sit tight against the preceding text, so no space
    /// is synthesized before a segment that opens with it (closing punctuation
    /// and brackets). Used to keep a footnote marker flush with a following
    /// period/comma, etc. (issue #64).
    /// </summary>
    private static bool IsTightFollowingPunctuation(char c) =>
        c is '.' or ',' or ';' or ':' or '!' or '?' or ')' or ']' or '}';

    // ── Wrapped text output ─────────────────────────────────────────────

    /// <summary>
    /// Word-wraps text and writes it line by line, advancing the cursor.
    /// Returns the number of points consumed vertically.
    /// </summary>
    internal float WriteWrappedText(string text, string font, float fontSize, float leading,
        PdfAlignment alignment = PdfAlignment.Left)
    {
        var lines = WrapText(text, font, fontSize, ContentWidth);
        float consumed = 0;
        foreach (var line in lines)
        {
            EnsurePage();
            ReserveFirstLineLeading(leading);
            float x = MarginLeftValue;
            if (alignment != PdfAlignment.Left)
            {
                float lineW = MeasureText(line, font, fontSize);
                if (alignment == PdfAlignment.Center)
                    x = MarginLeftValue + (ContentWidth - lineW) / 2f;
                else if (alignment == PdfAlignment.Right)
                    x = MarginLeftValue + (ContentWidth - lineW);
            }
            WriteText(line, font, fontSize, x, _cursorY);
            _cursorY -= leading;
            consumed += leading;
        }
        return consumed;
    }

    /// <summary>
    /// Word-wraps mixed-style segments and writes them line by line.
    /// When <paramref name="justify"/> is true, full lines are stretched to fill the content width.
    /// </summary>
    internal float WriteWrappedSegments(List<TextSegment> segments, float leading, bool justify = true)
    {
        // Each piece between hard breaks wraps on its own, so a broken line is never
        // justified, like the last line of a paragraph.
        if (HasHardBreak(segments))
            return SplitAtHardBreaks(segments).Sum(line => WriteWrappedSegments(line, leading, justify));

        justify &= JustifyText;
        // Route characters the segment fonts can't show (✓, arrows, …) onto a
        // Unicode fallback font, splitting affected segments. Downstream wrapping
        // and the per-segment embedded-font emission then handle them as usual (#52).
        segments = ExpandSegmentsForFallback(segments);
        var lines = WrapSegments(segments, ContentWidth);
        float consumed = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            EnsurePage();
            ReserveFirstLineLeading(leading);
            bool isLastLine = i == lines.Count - 1;
            if (justify && !isLastLine)
                WriteJustifiedSegments(lines[i], MarginLeftValue, _cursorY, ContentWidth);
            else
                WriteTextSegments(lines[i], MarginLeftValue, _cursorY);
            _cursorY -= leading;
            consumed += leading;
        }
        return consumed;
    }

    /// <summary>
    /// Writes a line of segments justified to fill the given width.
    /// Extra space is distributed evenly across word gaps.
    /// </summary>
    private void WriteJustifiedSegments(List<TextSegment> segments, float x, float y, float targetWidth)
    {
        if (segments.Count == 0) return;

        // Measure natural width and count spaces
        float naturalWidth = 0;
        int spaceCount = 0;
        foreach (var seg in segments)
        {
            naturalWidth += MeasureSegment(seg);
            foreach (var ch in seg.Text)
                if (ch == ' ') spaceCount++;
        }

        float extraSpacing = spaceCount > 0 ? (targetWidth - naturalWidth) / spaceCount : 0;

        // Clamp to avoid absurd stretching: 1.5x with hyphenation, 2x without
        float maxMultiplier = HyphenationEnabled ? 1.5f : 2f;
        float maxSpacing = MeasureText(" ", segments[0].Font, segments[0].FontSize) * maxMultiplier;
        if (extraSpacing < 0) extraSpacing = 0;
        if (extraSpacing > maxSpacing) extraSpacing = 0; // fall back to left-aligned if gap is too large

        DrawSegmentBackgrounds(segments, x, y, extraSpacing);

        float currentX = x;
        // Tagged output: one text object per segment, so a link's Link element nests inside it.
        if (!Tagged)
        {
            _currentStream!.Append("BT\n");
            _currentStream.Append($"{Fmt(x)} {Fmt(y)} Td\n");
        }

        foreach (var seg in segments)
        {
            if (seg.Graphic is { } graphic)
            {
                currentX += DrawInlineGraphic(graphic, seg, currentX, y);
                continue;
            }
            StructElem? linkElem = null;
            if (Tagged)
            {
                if (seg.LinkUri is not null) linkElem = BeginTag("Link");
                MarkContent();
                _currentStream!.Append("BT\n");
                _currentStream.Append($"{Fmt(currentX)} {Fmt(y)} Td\n");
            }
            _currentStream!.Append($"/{seg.Font} {Fmt(seg.FontSize)} Tf\n");

            // Raise superscript segments (e.g. footnote markers) above the baseline, lower subscripts.
            float rise = seg.Rise;
            if (rise != 0f)
                _currentStream.Append($"{Fmt(rise)} Ts\n");

            bool isMonospaceFnt = IsMonospaceFont(seg.Font);

            // Set appropriate word spacing for this segment
            if (isMonospaceFnt)
                _currentStream.Append("0 Tw\n"); // No justification for monospace
            else
                _currentStream.Append($"{Fmt(extraSpacing)} Tw\n"); // Apply justification

            // Apply explicit color (e.g. codespan red) or link color when set.
            // Explicit Color takes precedence over LinkColor.
            PdfColor? activeColor = seg.Color
                ?? (seg.LinkUri is not null ? LinkColor : null);
            // Save the BodyColor so we restore it after temporary color changes
            // (rather than blasting to pure black, which would override the
            // body's #333333 fill set by RenderParagraph).
            if (activeColor is not null)
            {
                var c = activeColor.Value;
                _currentStream.Append($"{FmtColor(c.R)} {FmtColor(c.G)} {FmtColor(c.B)} rg\n");
            }
            RecordText(seg.Text, seg.Font, seg.FontSize, currentX, y + rise, isMonospaceFnt ? 0 : extraSpacing * CountSpaces(seg.Text), activeColor);
            if (_embeddedFonts.TryGetValue(seg.Font, out var ttFont))
            {
                TrackCodePoints(seg.Font, seg.Text);
                AppendGlyphShow(seg.Text, ttFont);
            }
            else
            {
                _currentStream.Append('(');
                _currentStream.Append(EscapePdfString(seg.Text));
                _currentStream.Append(") Tj\n");
            }
            if (activeColor is not null)
            {
                if (BodyColor is { } bc)
                    _currentStream.Append($"{FmtColor(bc.R)} {FmtColor(bc.G)} {FmtColor(bc.B)} rg\n");
                else
                    _currentStream.Append("0 0 0 rg\n");
                _fill = BodyColor ?? new PdfColor(0, 0, 0);
            }
            if (rise != 0f)
                _currentStream.Append("0 Ts\n");

            float segWidth = MeasureSegment(seg);
            float adjustedWidth = segWidth + SegmentSpacing(seg, extraSpacing);

            float rectY = y - 2 + rise;
            if (seg.DestId is not null)
                AddNamedDestination(seg.DestId, y + rise);
            if (Tagged) _currentStream.Append("ET\n");
            if (seg.LinkUri is not null && !(Tagged && linkElem is not { Attached: true }))
            {
                if (PdfLinkTarget.IsInternal(seg.LinkUri) && seg.LinkUri is { } internalUri)
                    _currentInternalLinks.Add(new PdfInternalLink(currentX, rectY, adjustedWidth, seg.FontSize + 4,
                        PdfLinkTarget.DestinationOf(internalUri), linkElem, seg.Text));
                else
                    _currentAnnotations.Add(new PdfAnnotation(currentX, rectY, adjustedWidth, seg.FontSize + 4, seg.LinkUri, linkElem, seg.Text));
            }
            if (linkElem is not null) EndTag(linkElem);

            currentX += adjustedWidth;
        }

        if (Tagged)
        {
            MarkContent();
            _currentStream!.Append("0 Tw\n"); // reset word spacing (text state outlives the text object)
        }
        else
        {
            _currentStream!.Append("0 Tw\n"); // reset word spacing
            _currentStream.Append("ET\n");
        }
        DrawSegmentLines(segments, x, y, extraSpacing);
    }
}
