using AdocNet.Ast;

namespace AdocNet.Converters.Pdf;

// Vertical metrics as asciidoctor-pdf (Prawn) computes them, used when the body font is
// an embedded TrueType font (themed output). For a font at size s and line height lh:
//   leading      = (lh - 1) * s
//   advance      = (ascender - descender + lineGap) * s + leading     (baseline to baseline)
//   first offset = leading / 2 + lineGap * s + ascender * s           (block top to first baseline)
//   bottom       = |descender| * s + leading / 2                      (last baseline to block bottom)
// Blocks stack top-to-bottom with their theme margins in between; heading margin-top is
// dropped at the top of a page. The writer's cursor stays "the next body baseline", so a
// block top is always cursor + body first offset.
public sealed partial class PdfRenderer
{
    private bool _prawnMetrics;
    private float _bodyFirstOffset;
    private float _headingLineHeight = 1f;
    private float _codeLineHeight = 1.25f;
    private float _codePadding = 11f;
    private float _tocLineHeight = 1.4f;
    private float _listIndent = 18f;
    private int _outlineLevels = 2;
    /// <summary>Tab stop width for verbatim blocks (<c>:tabsize:</c>, default 4).</summary>
    private int _tabSize = 4;
    private readonly string[] _headingFonts = new string[4];

    /// <summary>Font key for a section level's heading (per-level theme font in themed output).</summary>
    private string HeadingFont(int level) =>
        _prawnMetrics ? _headingFonts[Math.Min(Math.Max(level, 1), 4) - 1] : _fontHeading;
    private float _tableLineHeight = 1.15f;
    private float[] _tableCellPadding = { 3, 3, 3, 3 };
    private float _tableGridWidth = 0.5f;
    private float _tableHeadBorderBottomWidth = 1.25f;
    private float _tocIndent = 12f;
    private PdfColor _tocDotLeaderColor = new(169 / 255f, 169 / 255f, 169 / 255f);
    private readonly float[] _headingMarginTops = new float[4];
    private readonly float[] _headingMarginBottoms = new float[4];

    // prawn-table hands cell text 1pt of slack (Prawn::Table::Cell::FPTolerance).
    private float CellWrapTolerance => _prawnMetrics ? 1f : 0f;

    private readonly record struct LineMetrics(float Advance, float FirstOffset, float Bottom);

    private static LineMetrics MetricsFor(PdfWriter w, string fontKey, float size, float lineHeight)
    {
        var (asc, desc, gap) = FontMetrics(w, fontKey);
        float leading = (lineHeight - 1f) * size;
        return new LineMetrics(
            (asc + desc + gap) * size + leading,
            leading / 2 + gap * size + asc * size,
            desc * size + leading / 2);
    }

    private void ApplyPrawnLineMetrics(PdfWriter writer, PdfRenderOptions options)
    {
        _prawnMetrics = _hasTrueTypeBodyFont;
        if (!_prawnMetrics)
        {
            writer.FirstLineOffset = null;
            writer.VerbatimWrapAtSpaces = false;
            writer.Kerning = false;
            writer.SynthesizeSegmentSpaces = false;
            writer.BreakAfterHyphens = false;
            return;
        }

        var body = MetricsFor(writer, _fontRegular, _bodyFontSize, options.LineSpacing);
        _bodyLeading = body.Advance;
        _bodyFirstOffset = body.FirstOffset;
        writer.BodyLeading = body.Advance;
        writer.FirstLineOffset = body.FirstOffset;
        writer.VerbatimWrapAtSpaces = true;
        writer.Kerning = true; // asciidoctor-pdf: base.font-kerning defaults to normal
        writer.SynthesizeSegmentSpaces = false;
        writer.BreakAfterHyphens = true;
        _codeLineHeight = options.CodeLineHeight ?? 1.25f;
        _codeLeading = MetricsFor(writer, _fontMono, _codeFontSize, _codeLineHeight).Advance;
        _codePadding = options.CodePadding ?? 11f;
        // asciidoctor-pdf: a level without its own colour uses heading.font-color, whose default-theme
        // value is #333333 — not the h1 colour (the legacy layout falls back to that).
        var levelDefault = options.HeadingFontColor ?? new PdfColor(0x33 / 255f, 0x33 / 255f, 0x33 / 255f);
        _h2Color = options.Heading2Color ?? levelDefault;
        _h3Color = options.Heading3Color ?? levelDefault;
        _h4Color = options.Heading4Color ?? levelDefault;
        _h5Color = options.Heading5Color ?? levelDefault;
        writer.CodeBlockBorderWidth = options.CodeBorderWidth ?? 0.75f;
        _tocLineHeight = options.TocLineHeight ?? 1.4f;
        _listIndent = options.ListIndent ?? 18f;
        // Reuse fonts already embedded under another role instead of embedding the file twice.
        if (options.HeadingFontPath is { } headingPath) _fontKeysByPath.TryAdd(headingPath, _fontHeading);
        if (options.BoldFontPath is { } boldPath) _fontKeysByPath.TryAdd(boldPath, _fontBold);
        if (options.FontPath is { } bodyPath) _fontKeysByPath.TryAdd(bodyPath, _fontRegular);
        string?[] headingPaths = { options.Heading2FontPath, options.Heading3FontPath, options.Heading4FontPath, options.Heading5FontPath };
        for (int i = 0; i < 4; i++)
            _headingFonts[i] = headingPaths[i] is { } hp ? FontKeyForPath(writer, hp) : _fontHeading;
        _tableLineHeight = options.TableLineHeight ?? options.LineSpacing;
        _tableCellPadding = options.TableCellPadding is { Length: 4 } pad ? pad : new float[] { 3, 3, 3, 3 };
        _tableGridWidth = options.TableGridWidth ?? 0.5f;
        _tableHeadBorderBottomWidth = options.TableHeadBorderBottomWidth ?? 1.25f;
        _tocIndent = options.TocIndent ?? 12f;
        _tocDotLeaderColor = options.TocDotLeaderColor ?? new PdfColor(169 / 255f, 169 / 255f, 169 / 255f);
        _headingLineHeight = options.HeadingLineHeight ?? 1f;

        float defaultTop = options.HeadingMarginTop ?? 4.8f;
        float defaultBottom = options.HeadingMarginBottom ?? 10.8f;
        float?[] tops = { options.Heading2MarginTop, options.Heading3MarginTop, options.Heading4MarginTop, options.Heading5MarginTop };
        float?[] bottoms = { options.Heading2MarginBottom, options.Heading3MarginBottom, options.Heading4MarginBottom, options.Heading5MarginBottom };
        for (int i = 0; i < 4; i++)
        {
            _headingMarginTops[i] = tops[i] ?? defaultTop;
            _headingMarginBottoms[i] = bottoms[i] ?? defaultBottom;
        }
    }

    /// <summary>Top edge of the next block, from the cursor (next body baseline).</summary>
    private float NextBlockTop(PdfWriter w) => w.CursorY + _bodyFirstOffset;

    /// <summary>Moves the cursor so the next block's top edge is <paramref name="top"/>.</summary>
    private void SetNextBlockTop(PdfWriter w, float top) => w.SetCursor(top - _bodyFirstOffset);

    private void WritePrawnHeading(PdfWriter w, List<TextSegment> segments, float fontSize, int level, Action register)
    {
        int i = Math.Min(Math.Max(level, 1), 4) - 1;
        var m = MetricsFor(w, HeadingFont(level), fontSize, _headingLineHeight);

        float top = NextBlockTop(w);
        if (w.PageHasContent)
            top -= _headingMarginTops[i];
        // Keep the heading with at least one line of what follows.
        float needed = m.FirstOffset + m.Bottom + _headingMarginBottoms[i] + _bodyLeading;
        if (w.PageHasContent && top - needed < w.MarginBottomValue)
        {
            w.FinishPage();
            w.StartPage();
            top = NextBlockTop(w);
        }

        w.SetCursor(top - m.FirstOffset);
        register();
        w.WriteWrappedSegments(segments, m.Advance);
        float lastBaseline = w.CursorY + m.Advance;
        SetNextBlockTop(w, lastBaseline - m.Bottom - _headingMarginBottoms[i]);
    }

    /// <summary>
    /// Text-label admonition as asciidoctor-pdf lays it out without icons: padding
    /// [4, 12, 4, 12], the bold label vertically centred in its column, a 0.5pt #EEEEEE
    /// column rule, and the content 12pt right of the rule.
    /// </summary>
    private void RenderPrawnTextAdmonition(PdfWriter w, AdmonitionNode admonition, int indentLevel, FootnoteState footnotes)
    {
        const float padV = 4f, padH = 12f, ruleWidth = 0.5f;
        var label = AdmonitionLabelText(admonition);
        float left = w.MarginLeftValue;
        float ruleX = left + padH + w.MeasureText(label, _fontBold, _bodyFontSize) + padH;
        var body = MetricsFor(w, _fontRegular, _bodyFontSize, _baseLineHeight);

        float top = NextBlockTop(w);
        if (top - (2 * padV + body.FirstOffset + body.Bottom) < w.MarginBottomValue && w.PageHasContent)
        {
            w.FinishPage();
            w.StartPage();
            top = NextBlockTop(w);
        }

        // The rule (and, on the first page, the label) are drawn per page: when the content runs
        // onto another page, the part on the page being finished is closed at its content bottom,
        // as asciidoctor-pdf does; the label stays centred on the first page's part.
        var (asc, desc, gap) = FontMetrics(w, _fontBold);
        float labelHeight = (asc + desc + gap) * _bodyFontSize;
        float partTop = top;
        bool labelDrawn = false;
        var labelElem = AdmonitionLabel(w, admonition);
        void ClosePart(float partBottom)
        {
            w.SetStrokeColor(0xEE / 255f, 0xEE / 255f, 0xEE / 255f);
            w.DrawLine(ruleX, partTop, ruleX, partBottom, ruleWidth);
            w.SetStrokeColor(0, 0, 0);
            if (labelDrawn) return;
            labelDrawn = true;
            float labelTop = (partTop + partBottom) / 2 + labelHeight / 2;
            RestoreBodyFill(w);
            w.InElement(labelElem, () => w.WriteText(label, _fontBold, _bodyFontSize, left + padH, labelTop - (gap + asc) * _bodyFontSize));
        }
        var outerHook = w.BeforeFinishPage;
        w.BeforeFinishPage = () =>
        {
            outerHook?.Invoke();
            ClosePart(w.MarginBottomValue);
            partTop = w.PageHeight - w.MarginTopValue;
        };

        SetNextBlockTop(w, top - padV);
        float savedIndent = w.PushIndent(ruleX - w.MarginLeftBase + padH);
        float savedRight = w.ContentRightIndent;
        w.ContentRightIndent = savedRight + padH;
        float contentBottom;
        if (admonition.Children.Count > 0)
        {
            foreach (var child in admonition.Children)
                RenderBlock(w, child, indentLevel, footnotes);
            // The last block's margin-bottom does not apply inside the box.
            contentBottom = NextBlockTop(w) + _paragraphSpacingAfter;
        }
        else
        {
            var segments = BuildInlineSegments(admonition.Inlines, admonition.Text ?? string.Empty,
                _fontRegular, _bodyFontSize, footnotes);
            w.Tag("P", () => w.WriteWrappedSegments(segments, _bodyLeading));
            contentBottom = w.CursorY + _bodyLeading - body.Bottom;
        }
        w.ContentRightIndent = savedRight;
        w.PopIndent(savedIndent);

        w.BeforeFinishPage = outerHook;
        float bottom = contentBottom - padV;
        // Label: one line, centred on its part using the font height (asc + desc + gap).
        ClosePart(bottom);

        SetNextBlockTop(w, bottom - _paragraphSpacingAfter);
    }
}
