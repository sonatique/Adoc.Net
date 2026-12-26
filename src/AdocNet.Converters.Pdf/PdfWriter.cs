using System.Globalization;
using System.IO.Compression;
using System.Text;
#if NETSTANDARD2_0
using AdocNet.Internal.Compatibility;
#endif

namespace AdocNet.Converters.Pdf;

/// <summary>
/// Low-level PDF file writer. Builds a valid PDF 1.4 document using
/// the 14 standard fonts (no embedding required). All output is
/// deterministic — fixed metadata, consistent object numbering,
/// and sorted dictionary keys.
/// </summary>
internal sealed partial class PdfWriter
{
    // ── Default dimensions ───────────────────────────────────────────────
    private const float DefaultPageWidth = 595f;  // A4 in points (72 dpi)
    private const float DefaultPageHeight = 842f;
    private const float DefaultMarginLeft = 72f;
    private const float DefaultMarginRight = 72f;
    private const float DefaultMarginTop = 72f;
    private const float DefaultMarginBottom = 72f;

#if !NETSTANDARD2_0
    private static readonly byte[] PdfHeader = "%PDF-1.4\n%\xe2\xe3\xcf\xd3\n"u8.ToArray();
#else
    private static readonly byte[] PdfHeader = Encoding.UTF8.GetBytes("%PDF-1.4\n%\xe2\xe3\xcf\xd3\n");
#endif

    // ── Instance dimensions ──────────────────────────────────────────────
    private readonly float _marginLeft;
    private readonly float _marginRight;
    private readonly float _marginTop;
    private readonly float _marginBottom;

    // ── Object storage ──────────────────────────────────────────────────
    private readonly List<PdfObject> _objects = [];
    private readonly List<int> _pageObjectIds = [];

    // Font object IDs (allocated lazily)
    private int _fontHelveticaId;
    private int _fontHelveticaBoldId;
    private int _fontHelveticaObliqueId;
    private int _fontCourierId;
    private int _fontCourierBoldId;
    private int _fontCourierObliqueId;
    private int _fontCourierBoldObliqueId;

    // ── Embedded TrueType font support ──────────────────────────────────
    private readonly Dictionary<string, TrueTypeFont> _embeddedFonts = [];
    private readonly HashSet<string> _monospaceFonts = [];
    private readonly Dictionary<string, HashSet<int>> _usedCodePoints = [];
    private readonly Dictionary<string, int> _embeddedFontPlaceholders = [];
    private int _nextEmbeddedFontId = 8; // F8, F9, F10, ... (F4-F7 reserved for standard Courier variants)

    // ── Current page state ──────────────────────────────────────────────
    private StringBuilder? _currentStream;
    // Content builder of the open page, cleared and reused for each page.
    private readonly StringBuilder _pageStreamBuffer = new();

    /// <summary>Only the layout is needed, the file is not written: finished pages drop their content.</summary>
    internal bool LayoutOnly { get; set; }
    private float _cursorY;
    private float _pageWidth;
    private float _pageHeight;
    private float _contentWidth;
    private int _currentPageNumber;

    // ── Superscript geometry (footnote markers, issue #64) ───────────
    /// <summary>Fraction of the surrounding text size used for superscript glyphs.</summary>
    internal const float SuperscriptScale = 0.7f;
    /// <summary>Baseline rise of a superscript segment, as a fraction of its (already reduced) font size.</summary>
    internal const float SuperscriptRiseFactor = 0.45f;
    /// <summary>How far below the baseline a subscript segment sits, as a fraction of its (already reduced) font size.</summary>
    internal const float SubscriptDropFactor = 0.2f;

    // ── Link annotations for the current page ─────────────────────────
    private readonly List<PdfAnnotation> _currentAnnotations = [];
    // Internal link annotations (GoTo destinations within the document)
    private readonly List<PdfInternalLink> _currentInternalLinks = [];

    // ── Image XObjects for the current page ─────────────────────────────
    private readonly Dictionary<string, int> _currentPageImages = [];
    private int _imageCounter;

    // ── Outline / bookmark tree ─────────────────────────────────────────
    private readonly List<OutlineEntry> _outlineEntries = [];
    // Named destinations: id -> (pageIndex, yPosition) for cross-references
    private readonly Dictionary<string, (int PageIndex, float Y)> _namedDestinations = [];
    // Internal links deferred for resolution after all pages are rendered
    private readonly List<DeferredInternalLink> _deferredInternalLinks = [];

    // ── Link styling ────────────────────────────────────────────────────
    /// <summary>RGB color used to render link text. Null = body color.</summary>
    internal PdfColor? LinkColor { get; set; }
    /// <summary>RGB body text color. Used to restore fill color after temporary
    /// segment-level color overrides (link blue, codespan red, etc.).</summary>
    internal PdfColor? BodyColor { get; set; }

    // ── Header/Footer ───────────────────────────────────────────────────
    internal bool ShowPageNumbers { get; set; }
    internal string? HeaderTemplate { get; set; }
    internal string? FooterTemplate { get; set; }
    internal float HeaderFontSize { get; set; } = 9f;
    internal float FooterFontSize { get; set; } = 9f;
    internal PdfColor? HeaderFontColor { get; set; }
    internal PdfColor? FooterFontColor { get; set; }
    internal PdfAlignment HeaderAlignment { get; set; } = PdfAlignment.Center;
    internal PdfAlignment FooterAlignment { get; set; } = PdfAlignment.Center;
    internal float HeaderHeight { get; set; }
    internal float FooterHeight { get; set; }
    /// <summary>Body line leading (font-size × line-spacing). When set, the first text baseline
    /// on each page is positioned one leading below the top margin so text fits inside the body
    /// area instead of climbing into the top margin (matches Asciidoctor PDF behavior).</summary>
    internal float BodyLeading { get; set; }

    /// <summary>
    /// Insert a space between wrapped segments that don't already have one (legacy layout).
    /// Themed output keeps the source spacing, as asciidoctor-pdf does.
    /// </summary>
    internal bool SynthesizeSegmentSpaces { get; set; } = true;

    /// <summary>Break after a hyphen inside a word when the word doesn't fit (Prawn).</summary>
    internal bool BreakAfterHyphens { get; set; }

    /// <summary>Apply the fonts' 'kern' pairs when measuring and drawing embedded-font text (Prawn default).</summary>
    internal bool Kerning { get; set; }

    /// <summary>Wrap long code lines at spaces (Prawn) instead of at the character limit.</summary>
    internal bool VerbatimWrapAtSpaces { get; set; }

    /// <summary>Justify wrapped body text and table cells (theme base.text-align: justify).</summary>
    internal bool JustifyText { get; set; } = true;

    /// <summary>
    /// Distance from the content top to the first body baseline. Null = <see cref="BodyLeading"/>
    /// (legacy). Set from font metrics (Prawn's half leading + line gap + ascender) for embedded fonts.
    /// </summary>
    internal float? FirstLineOffset { get; set; }

    /// <summary>Places the cursor (next baseline) explicitly; no first-line reservation applies after.</summary>
    internal void SetCursor(float y)
    {
        _cursorY = y;
        _atTopOfPage = false;
    }
    /// <summary>Section title for the {section-title} placeholder. Updated by SetSectionTitleForPage.
    /// Carries over across pages until a new section starts on a page.</summary>
    internal string? CurrentSectionTitle { get; private set; }

    private bool _sectionTitleSetThisPage;

    /// <summary>Set the current section title. Called by the renderer when a level-1 section starts.
    /// Within a single page, only the FIRST call takes effect — subsequent sections on the same page
    /// don't override the title (matches Asciidoctor: footer shows the first section that started on
    /// the page, or the section that carried over from the previous page).</summary>
    internal void SetSectionTitleForPage(string title)
    {
        _latestSectionTitle = title;
        if (_sectionTitleSetThisPage) return;
        CurrentSectionTitle = title;
        _sectionTitleSetThisPage = true;
    }

    // Last section started so far: a page with no section of its own shows it (asciidoctor-pdf).
    private string? _latestSectionTitle;
    internal string? DocumentTitle { get; set; }
    /// <summary>Overrides the document information /Title only (running content keeps DocumentTitle).</summary>
    internal string? MetadataTitle { get; set; }
    /// <summary>Optional override for {header-title} template token. Falls back to DocumentTitle.</summary>
    internal string? HeaderTitle { get; set; }
    internal SvgParser.SvgDocument? FooterImage { get; set; }

    /// <summary>Records the page structure (<see cref="PdfRenderer.LayoutPages"/>); null when not requested.</summary>
    internal PdfPageRecorder? Recorder { get; set; }

    /// <summary>The <see cref="PdfPageText.Href"/> of the text recorded meanwhile (a TOC line's section); the PDF itself is unchanged.</summary>
    internal string? RecordedHref { get; set; }

    /// <summary>Pages finished so far.</summary>
    internal int PageCount => _pageObjectIds.Count;

    // Current non-stroking colour, tracked for the recorder (the stream is the source of truth).
    private PdfColor _fill = new(0, 0, 0);
    private readonly Dictionary<string, (string? Family, bool Bold, bool Italic, bool Mono)> _faces = [];

    /// <summary>The first mark of a pending top-level block places it (<paramref name="topY"/> in PDF space).</summary>
    private void Ink(float topY)
    {
        // What closes a page belongs to the blocks around, not to the one about to start on the next page.
        if (!_closingPage) Recorder?.Ink(_currentPageNumber, _pageHeight, topY);
    }

    private bool _closingPage;

    private float AscentPerEm(string font) =>
        GetEmbeddedFont(font) is { } f && f.UnitsPerEm > 0 ? f.Ascender / (float)f.UnitsPerEm
        : font is "F4" or "F5" or "F6" or "F7" ? 0.629f : 0.718f;

    /// <summary>Marks a text run as ink and, while page furniture is being captured, records it.</summary>
    private void RecordText(string text, string font, float fontSize, float x, float baseline, float extraWidth, PdfColor? color)
    {
        if (Recorder is null) return;
        Ink(baseline + AscentPerEm(font) * fontSize);
        if (Recorder is not { Capturing: true } recorder || text.Length == 0) return;
        var (family, bold, italic, mono) = Face(font);
        recorder.Add(_currentPageNumber, new PdfPageText(text, x, _pageHeight - baseline,
            MeasureText(text, font, fontSize) + extraWidth, fontSize, family, bold, italic, mono, color ?? _fill, RecordedHref));
    }

    private (string? Family, bool Bold, bool Italic, bool Mono) Face(string font)
    {
        if (_faces.TryGetValue(font, out var face)) return face;
        face = GetEmbeddedFont(font) is { } f
            ? (TrueTypeFont.ReadFamilyName(f.FontData), (f.MacStyle & 1) != 0, (f.MacStyle & 2) != 0, _monospaceFonts.Contains(font))
            : font switch
            {
                "F2" => (null, true, false, false),
                "F3" => (null, false, true, false),
                "F4" => (null, false, false, true),
                "F5" => (null, true, false, true),
                "F6" => (null, false, true, true),
                "F7" => (null, true, true, true),
                _ => (null, false, false, false),
            };
        return _faces[font] = face;
    }

    /// <summary>Records a raster image drawn as page furniture (the stream holds only its XObject).</summary>
    internal void RecordImage(string path, float x, float y, float width, float height)
    {
        Ink(y + height);
        if (Recorder is { Capturing: true } recorder)
            recorder.Add(_currentPageNumber, new PdfPageImage(path, null, 0, 0, x, _pageHeight - y - height, width, height));
    }
    internal float FooterImageWidth { get; set; } = 64f;

    /// <summary>Page number from which headers/footers start appearing (1-based). Default: 1 (all pages).</summary>
    internal int RunningContentStartPage { get; set; } = 1;

    /// <summary>
    /// Pages before numbering starts (the title page): {page-number} and {page-count}
    /// count from the page after them, as asciidoctor-pdf does.
    /// </summary>
    internal int PageNumberOffset { get; set; }

    private string DisplayPageNumber =>
        (_currentPageNumber - PageNumberOffset).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Baseline of running content when the body font is embedded (asciidoctor-pdf placement):
    /// header text centred in the header height (line height 1), footer text top-aligned below
    /// its 6pt top padding. Null for built-in fonts (legacy calibration).
    /// </summary>
    private float? PrawnRunningBaseline(bool header, float fontSize)
    {
        if (FirstLineOffset is null || GetEmbeddedFont(ResolveFontKey("F1")) is not { } f) return null;
        // Whole 1/1000 em, truncated, as Prawn keeps them.
        float Milli(int units) => (int)(units * 1000.0 / f.UnitsPerEm) / 1000f * fontSize;
        float asc = Milli(f.Ascender), desc = Math.Abs(Milli(f.Descender)), gap = Milli(f.LineGap);
        if (header)
            return HeaderHeight > 0 ? _pageHeight - ((HeaderHeight - (asc + desc + gap)) / 2 + asc) : null;
        return FooterHeight > 0 ? FooterHeight - 6f - asc : null;
    }

    // ── Hyphenation ──────────────────────────────────────────────────────
    internal bool HyphenationEnabled { get; set; }

    // ── Code block background ────────────────────────────────────────────
    private PdfColor? _codeBlockBg;
    private float _codeBlockLeading;
    private float _codeBlockFontSize;
    private float _codeBlockStartY;
    private int _codeBlockStartPage;
    private int _codeBlockStreamInsertPos;
    private PdfColor? _codeBlockBorderColor;
    private float _codeBlockSavedIndent;
    private int _codeBlockOriginalPage;
    /// <summary>Inner padding of code blocks (theme <c>code.padding</c>). Default 10 (legacy calibration).</summary>
    internal float CodeBlockPadding { get; set; } = 10f;
    private float _codeBlockFirstOffset;
    private float _codeBlockDescent;
    private const float CodeBlockRadius = 4f;
    /// <summary>Code block border width (theme code.border-width). Default 0.5 (legacy).</summary>
    internal float CodeBlockBorderWidth { get; set; } = 0.5f;

    /// <summary>
    /// Begins a code block region. Pushes padding indent and records the
    /// stream position so the background can be inserted behind the text.
    /// </summary>
    internal void BeginCodeBlockBackground(PdfColor bg, float fontSize, float leading,
        PdfColor? borderColor = null, float? firstLineOffset = null, float? descent = null)
    {
        // Box top = first baseline + offset; box bottom = last baseline - descent (then padding).
        _codeBlockFirstOffset = firstLineOffset ?? fontSize * 0.75f;
        _codeBlockDescent = descent ?? fontSize * 0.25f;
        _codeBlockBg = bg;
        _codeBlockFontSize = fontSize;
        _codeBlockLeading = leading;
        _codeBlockBorderColor = borderColor;

        // Add vertical padding before content
        _cursorY -= CodeBlockPadding;
        _codeBlockStartY = _cursorY + _codeBlockFirstOffset + CodeBlockPadding;
        _codeBlockStartPage = _currentPageNumber;
        _codeBlockOriginalPage = _currentPageNumber;

        // Record stream position so we can insert the background BEFORE the text
        // (tagged output: between marked-content sequences, never inside one).
        CloseMarked();
        _codeBlockStreamInsertPos = _currentStream!.Length;

        // Push horizontal padding so code text is inset from the background edges
        _codeBlockSavedIndent = PushIndent(_contentLeftIndent + CodeBlockPadding);
    }

    /// <summary>Ends the code block region. Inserts the rounded-rect background
    /// at the saved stream position so it appears behind the text.</summary>
    internal void EndCodeBlockBackground()
    {
        // Restore indent
        PopIndent(_codeBlockSavedIndent);

        if (_codeBlockBg is { } bg)
        {
            float descent = _codeBlockDescent;
            float top = _codeBlockStartY;
            // Bottom: padding below the last line's descender
            // Last baseline = _cursorY + _codeBlockLeading (cursor moved down after last line)
            float lastBaseline = _cursorY + _codeBlockLeading;
            float bottom = lastBaseline - descent - CodeBlockPadding;

            if (top > bottom)
            {
                // Build the background drawing commands.
                // Background aligns with the current content area (inside the page margins,
                // and inside any list/quote/section indent). The inner text padding is provided
                // by the PushIndent above (CodeBlockPadding); we don't extend the background
                // outward into the page margins as Asciidoctor keeps it inside the body width.
                var bgCmd = new StringBuilder();
                // MarginLeftValue already includes _contentLeftIndent, so don't add it again.
                // For top-level: rx=48 (page margin). For nested (e.g. in a list): rx=48+listIndent.
                float rx = MarginLeftValue;
                float rw = ContentWidth;
                float rh = top - bottom;

                if (_codeBlockOriginalPage == _currentPageNumber)
                {
                    // Single-page: rounded rect with border
                    AppendRoundedRectFill(bgCmd, bg, rx, bottom, rw, rh);
                    if (_codeBlockBorderColor is { } bc)
                        AppendRoundedRectStroke(bgCmd, bc, rx, bottom, rw, rh);
                }
                else
                {
                    // Multi-page: plain rect on this (last) page
                    bgCmd.Append("q\n");
                    bgCmd.Append($"{FmtColor(bg.R)} {FmtColor(bg.G)} {FmtColor(bg.B)} rg\n");
                    bgCmd.Append($"{Fmt(rx)} {Fmt(bottom)} {Fmt(rw)} {Fmt(rh)} re f\n");
                    bgCmd.Append("Q\n");
                    if (_codeBlockBorderColor is { } bc)
                    {
                        bgCmd.Append("q\n");
                        bgCmd.Append($"{Fmt(CodeBlockBorderWidth)} w\n");
                        bgCmd.Append($"{FmtColor(bc.R)} {FmtColor(bc.G)} {FmtColor(bc.B)} RG\n");
                        bgCmd.Append($"{Fmt(rx)} {Fmt(bottom)} {Fmt(rw)} {Fmt(rh)} re S\n");
                        bgCmd.Append("Q\n");
                    }
                }

                // Insert background at the saved position (before the text)
                _currentStream!.Insert(_codeBlockStreamInsertPos, AsArtifact(bgCmd.ToString()));
            }

            // Add vertical padding after content
            _cursorY -= CodeBlockPadding;
        }
        _codeBlockBg = null;
        _codeBlockBorderColor = null;
    }

    /// <summary>
    /// Draws the code block background on the current page (used at page breaks).
    /// Uses a plain rectangle (no rounded corners) for continuation pages.
    /// </summary>
    private void FlushCodeBlockBackgroundOnPage()
    {
        if (_codeBlockBg is not { } bg) return;

        float top = _codeBlockStartY;
        float bottom = _marginBottom;
        float pad = CodeBlockPadding;

        if (top > bottom)
        {
            var bgCmd = new StringBuilder();
            float rx = MarginLeftValue - pad;
            float rw = ContentWidth + pad * 2;
            float rh = top - bottom;

            // Continuation page: simple rect (no rounded corners at page boundary)
            bgCmd.Append("q\n");
            bgCmd.Append($"{FmtColor(bg.R)} {FmtColor(bg.G)} {FmtColor(bg.B)} rg\n");
            bgCmd.Append($"{Fmt(rx)} {Fmt(bottom)} {Fmt(rw)} {Fmt(rh)} re f\n");
            bgCmd.Append("Q\n");
            if (_codeBlockBorderColor is { } bc)
            {
                bgCmd.Append("q\n");
                bgCmd.Append($"{Fmt(CodeBlockBorderWidth)} w\n");
                bgCmd.Append($"{FmtColor(bc.R)} {FmtColor(bc.G)} {FmtColor(bc.B)} RG\n");
                bgCmd.Append($"{Fmt(rx)} {Fmt(bottom)} {Fmt(rw)} {Fmt(rh)} re S\n");
                bgCmd.Append("Q\n");
            }

            _currentStream!.Insert(_codeBlockStreamInsertPos, AsArtifact(bgCmd.ToString()));
        }

        // Clear bg so FinishPage doesn't try to draw it again
        _codeBlockBg = null;
        _codeBlockBorderColor = null;
    }

    private void AppendRoundedRectFill(StringBuilder sb, PdfColor color,
        float x, float y, float w, float h)
    {
        float r = CodeBlockRadius;
        r = Math.Min(r, Math.Min(w / 2, h / 2));
        float k = r * 0.5523f;
        sb.Append("q\n");
        sb.Append($"{FmtColor(color.R)} {FmtColor(color.G)} {FmtColor(color.B)} rg\n");
        AppendRoundedRectPath(sb, x, y, w, h, r, k);
        sb.Append("f\n");
        sb.Append("Q\n");
    }

    private void AppendRoundedRectStroke(StringBuilder sb, PdfColor color,
        float x, float y, float w, float h)
    {
        float r = CodeBlockRadius;
        r = Math.Min(r, Math.Min(w / 2, h / 2));
        float k = r * 0.5523f;
        sb.Append("q\n");
        sb.Append($"{Fmt(CodeBlockBorderWidth)} w\n");
        sb.Append($"{FmtColor(color.R)} {FmtColor(color.G)} {FmtColor(color.B)} RG\n");
        AppendRoundedRectPath(sb, x, y, w, h, r, k);
        sb.Append("S\n");
        sb.Append("Q\n");
    }

    private static void AppendRoundedRectPath(StringBuilder sb,
        float x, float y, float w, float h, float r, float k)
    {
        sb.Append($"{Fmt(x)} {Fmt(y + r)} m\n");
        sb.Append($"{Fmt(x)} {Fmt(y + r - k)} {Fmt(x + r - k)} {Fmt(y)} {Fmt(x + r)} {Fmt(y)} c\n");
        sb.Append($"{Fmt(x + w - r)} {Fmt(y)} l\n");
        sb.Append($"{Fmt(x + w - r + k)} {Fmt(y)} {Fmt(x + w)} {Fmt(y + r - k)} {Fmt(x + w)} {Fmt(y + r)} c\n");
        sb.Append($"{Fmt(x + w)} {Fmt(y + h - r)} l\n");
        sb.Append($"{Fmt(x + w)} {Fmt(y + h - r + k)} {Fmt(x + w - r + k)} {Fmt(y + h)} {Fmt(x + w - r)} {Fmt(y + h)} c\n");
        sb.Append($"{Fmt(x + r)} {Fmt(y + h)} l\n");
        sb.Append($"{Fmt(x + r - k)} {Fmt(y + h)} {Fmt(x)} {Fmt(y + h - r + k)} {Fmt(x)} {Fmt(y + h - r)} c\n");
        sb.Append("h\n");
    }

    /// <summary>
    /// No-op for single-rect code blocks. Kept for API compatibility.
    /// </summary>
    internal void DrawCodeLineBackground()
    {
        // Background is now drawn as a single rect in EndCodeBlockBackground.
    }

    // ── Content indent (for nested blocks like quotes) ─────────────────
    private float _contentLeftIndent;

    /// <summary>Effective content width accounting for indent.</summary>
    internal float ContentWidth => _contentWidth - _contentLeftIndent - ContentRightIndent;

    /// <summary>Right inset of the content area (admonition padding); running content ignores it.</summary>
    internal float ContentRightIndent { get; set; }

    internal float CursorY => _cursorY;
    internal float PageHeight => _pageHeight;
    internal float PageWidth => _pageWidth;
    internal float MarginBottomValue => _marginBottom;

    /// <summary>Effective left edge accounting for indent.</summary>
    internal float MarginLeftValue => _marginLeft + _contentLeftIndent;

    /// <summary>Base left margin without indent (for positioning border lines).</summary>
    internal float MarginLeftBase => _marginLeft;

    internal float MarginTopValue => _marginTop;
    internal int CurrentPageNumber => _currentPageNumber;
    // True once anything has advanced the cursor on the open page (a fresh page sits
    // at the StartPage position).
    internal bool PageHasContent =>
        _currentStream is not null && _cursorY < _pageHeight - _marginTop - (FirstLineOffset ?? BodyLeading);

    /// <summary>
    /// Temporarily indents all content by the given amount from the left margin.
    /// Returns the previous indent so it can be restored.
    /// </summary>
    internal float PushIndent(float indent)
    {
        float previous = _contentLeftIndent;
        _contentLeftIndent = indent;
        return previous;
    }

    /// <summary>Restores a previously saved indent value.</summary>
    internal void PopIndent(float previous) => _contentLeftIndent = previous;

    // Font metrics are in HelveticaMetrics.cs

    internal PdfWriter(float pageWidth = DefaultPageWidth, float pageHeight = DefaultPageHeight,
        float marginLeft = DefaultMarginLeft, float marginRight = DefaultMarginRight,
        float marginTop = DefaultMarginTop, float marginBottom = DefaultMarginBottom)
    {
        _pageWidth = pageWidth;
        _pageHeight = pageHeight;
        _marginLeft = marginLeft;
        _marginRight = marginRight;
        _marginTop = marginTop;
        _marginBottom = marginBottom;
        _contentWidth = _pageWidth - _marginLeft - _marginRight;
        AllocateFontObjects();
    }

    // ── Font allocation ─────────────────────────────────────────────────

    private void AllocateFontObjects()
    {
        _fontHelveticaId = AllocObject(new PdfObject(
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"));
        _fontHelveticaBoldId = AllocObject(new PdfObject(
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"));
        _fontHelveticaObliqueId = AllocObject(new PdfObject(
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Oblique /Encoding /WinAnsiEncoding >>"));
        _fontCourierId = AllocObject(new PdfObject(
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>"));
        _fontCourierBoldId = AllocObject(new PdfObject(
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier-Bold /Encoding /WinAnsiEncoding >>"));
        _fontCourierObliqueId = AllocObject(new PdfObject(
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier-Oblique /Encoding /WinAnsiEncoding >>"));
        _fontCourierBoldObliqueId = AllocObject(new PdfObject(
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier-BoldOblique /Encoding /WinAnsiEncoding >>"));
    }

    /// <summary>
    /// Registers a TrueType font for embedding. Returns the font key (e.g. "F5")
    /// that should be used instead of the standard font key.
    /// </summary>
    internal string RegisterEmbeddedFont(string standardFontKey, TrueTypeFont font)
    {
        string embeddedKey = $"F{_nextEmbeddedFontId++}";
        _embeddedFonts[embeddedKey] = font;
        _usedCodePoints[embeddedKey] = [];
        _embeddedFontPlaceholders[embeddedKey] = AllocPlaceholder();

        // Track monospace fonts (F4-F7 = Courier variants/monospace)
        if (standardFontKey == "F4" || standardFontKey == "F5"
            || standardFontKey == "F6" || standardFontKey == "F7")
            _monospaceFonts.Add(embeddedKey);

        // Map the standard key to the embedded key for resolution
        _fontKeyMapping[standardFontKey] = embeddedKey;
        return embeddedKey;
    }

    // Maps standard font keys (F1-F4) to embedded font keys (F5+)
    private readonly Dictionary<string, string> _fontKeyMapping = [];

    /// <summary>
    /// Resolves a font key: if an embedded font is registered for the given standard key,
    /// returns the embedded key; otherwise returns the original key.
    /// </summary>
    internal string ResolveFontKey(string fontKey) =>
        _fontKeyMapping.GetValueOrDefault(fontKey, fontKey);

    /// <summary>Returns true if the given font key refers to an embedded TrueType font.</summary>
    internal bool IsEmbeddedFont(string fontKey) => _embeddedFonts.ContainsKey(fontKey);

    /// <summary>Gets the TrueType font for the given embedded font key, or null.</summary>
    internal TrueTypeFont? GetEmbeddedFont(string fontKey) =>
        _embeddedFonts.GetValueOrDefault(fontKey);

    // ── Object management ───────────────────────────────────────────────

    private int AllocObject(PdfObject obj)
    {
        _objects.Add(obj);
        return _objects.Count; // 1-based ID
    }

    private int AllocPlaceholder()
    {
        _objects.Add(new PdfObject(""));
        return _objects.Count;
    }

    private void SetObject(int id, PdfObject obj) => _objects[id - 1] = obj;

    // ── Page management ─────────────────────────────────────────────────

    internal void StartPage()
    {
        _currentStream = _pageStreamBuffer.Clear();
        // First text baseline starts one body-leading below the top margin so text ascender
        // doesn't climb above the top margin into the header area. Matches Asciidoctor PDF.
        _cursorY = _pageHeight - _marginTop - (FirstLineOffset ?? BodyLeading);
        _currentPageNumber++;
        _atTopOfPage = true;
        // Allow the next section on this page to set the {section-title} for footer/header.
        // CurrentSectionTitle carries over from the previous page until then.
        _sectionTitleSetThisPage = false;
        if (_latestSectionTitle is not null)
            CurrentSectionTitle = _latestSectionTitle;
        // Running content is drawn when the pages are written: its fonts must be known before the first one is.
        if (_currentPageNumber == 1 && FooterImage is { } footer) RegisterSvgFonts(footer);
    }

    /// <summary>
    /// Tracks whether the cursor is still at the page-top reset position (no content drawn yet).
    /// Used to apply a one-time leading adjustment when the first line is taller than body text.
    /// </summary>
    private bool _atTopOfPage;

    /// <summary>
    /// Reserves additional vertical space above the next baseline if the upcoming line's
    /// leading is larger than BodyLeading. Called before writing the first line on a page.
    /// This ensures the line's ascent does not extend into the top margin / header zone.
    /// </summary>
    internal void ReserveFirstLineLeading(float leading)
    {
        if (_atTopOfPage && leading > BodyLeading)
        {
            _cursorY -= (leading - BodyLeading);
        }
        _atTopOfPage = false;
    }

    /// <summary>
    /// Called at the start of <see cref="FinishPage"/>, while the page is still open, so a block
    /// that continues on the next page can close its part of this page (e.g. an admonition rule).
    /// </summary>
    internal Action? BeforeFinishPage { get; set; }

    internal void FinishPage()
    {
        if (_currentStream is null) return;
        _closingPage = true;
        BeforeFinishPage?.Invoke();
        _closingPage = false;

        int? structParents = FinishPageTags();
        var streamContent = LayoutOnly ? "" : _currentStream.ToString();
        var streamBytes = Encoding.ASCII.GetByteCount(streamContent);
        int streamObjId = AllocObject(new PdfObject($"<< /Length {streamBytes} >>\nstream\n", TextStream: streamContent));

        // Header/footer go in a second content stream, written in WriteTo once the page
        // count is known ({page-count}); the page's state is captured now.
        int runningObjId = AllocPlaceholder();
        _deferredRunningContent.Add(new DeferredRunningContent(runningObjId, _currentPageNumber, CurrentSectionTitle));

        // Create annotation objects for links on this page
        var annotIds = new List<int>();
        foreach (var annot in _currentAnnotations)
        {
            int annotId = AllocPlaceholder();
            string tagging = "";
            if (Tagged && annot.Owner is { } owner)
            {
                var annotRef = new AnnotRef(_currentPageNumber - 1) { ObjectId = annotId };
                tagging = $"/StructParent {RegisterAnnotationOwner(owner, annotRef)} /Contents {PdfTextString(annot.Contents ?? annot.Uri)} ";
            }
            SetObject(annotId, new PdfObject(
                $"<< /Type /Annot /Subtype /Link " +
                $"/Rect [{Fmt(annot.X)} {Fmt(annot.Y)} {Fmt(annot.X + annot.Width)} {Fmt(annot.Y + annot.Height)}] " +
                $"/Border [0 0 0] {tagging}" +
                $"/A << /Type /Action /S /URI /URI ({EscapePdfString(annot.Uri)}) >> >>"));
            annotIds.Add(annotId);
        }
        _currentAnnotations.Clear();

        // Create internal link annotations (deferred — resolved in WriteTo)
        foreach (var link in _currentInternalLinks)
        {
            int annotId = AllocPlaceholder(); // will be filled in WriteTo
            int? structParent = null;
            if (Tagged && link.Owner is { } owner)
                structParent = RegisterAnnotationOwner(owner, new AnnotRef(_currentPageNumber - 1) { ObjectId = annotId });
            _deferredInternalLinks.Add(new DeferredInternalLink(annotId, link, structParent));
            annotIds.Add(annotId);
        }
        _currentInternalLinks.Clear();

        var fontResourcesSb = new StringBuilder();
        // Tagged (PDF/UA) output embeds every font: the standard-14 fonts stay out of the resources.
        if (!Tagged)
        {
            fontResourcesSb.Append($"/F1 {_fontHelveticaId} 0 R ");
            fontResourcesSb.Append($"/F2 {_fontHelveticaBoldId} 0 R ");
            fontResourcesSb.Append($"/F3 {_fontHelveticaObliqueId} 0 R ");
            fontResourcesSb.Append($"/F4 {_fontCourierId} 0 R ");
            fontResourcesSb.Append($"/F5 {_fontCourierBoldId} 0 R ");
            fontResourcesSb.Append($"/F6 {_fontCourierObliqueId} 0 R ");
            fontResourcesSb.Append($"/F7 {_fontCourierBoldObliqueId} 0 R");
        }
        foreach (var (key, placeholderId) in _embeddedFontPlaceholders)
        {
            fontResourcesSb.Append($" /{key} {placeholderId} 0 R");
        }
        var fontResources = fontResourcesSb.ToString();

        string annotsEntry = annotIds.Count > 0
            ? $"/Annots [{string.Join(" ", annotIds.Select(id => $"{id} 0 R"))}] "
            : "";

        string xobjectEntry = _currentPageImages.Count > 0
            ? $"/XObject << {string.Join(" ", _currentPageImages.Select(kv => $"/{kv.Key} {kv.Value} 0 R"))} >> "
            : "";

        string taggingEntries = structParents is { } sp
            ? $"/StructParents {sp} " + (annotIds.Count > 0 ? "/Tabs /S " : "")
            : "";
        int pageId = AllocObject(new PdfObject(
            $"<< /Type /Page /MediaBox [0 0 {Fmt(_pageWidth)} {Fmt(_pageHeight)}] " +
            $"/Contents [{streamObjId} 0 R {runningObjId} 0 R] " +
            $"{annotsEntry}{taggingEntries}" +
            $"/Resources << /Font << {fontResources} >> {xobjectEntry}{{SVG}}>> " +
            $"/Parent {{PAGES}} >>"));

        _pageObjectIds.Add(pageId);
        _currentStream = null;
        _currentPageImages.Clear();
    }

    private readonly record struct DeferredRunningContent(int ObjectId, int PageNumber, string? SectionTitle);
    private readonly List<DeferredRunningContent> _deferredRunningContent = [];

    /// <summary>Displayed page count ({page-count}); known only when the document is complete.</summary>
    private int _finalPageCount;

    /// <summary>
    /// Writes each page's header/footer stream now that the page count is known. Runs before
    /// font embedding so the running content's glyphs are part of the font subsets.
    /// </summary>
    private void WriteDeferredRunningContent()
    {
        _finalPageCount = _pageObjectIds.Count - PageNumberOffset;
        int savedPage = _currentPageNumber;
        string? savedTitle = CurrentSectionTitle;
        if (Recorder is not null) { Recorder.EndBlocks(); Recorder.Capturing = true; }
        foreach (var page in _deferredRunningContent)
        {
            _currentPageNumber = page.PageNumber;
            CurrentSectionTitle = page.SectionTitle;
            _currentStream = _pageStreamBuffer.Clear();
            BeginArtifact();
            AppendHeaderFooter();
            EndArtifact();
            var content = _currentStream.ToString();
            SetObject(page.ObjectId, new PdfObject(
                $"<< /Length {Encoding.ASCII.GetByteCount(content)} >>\nstream\n", TextStream: content));
        }
        if (Recorder is not null) Recorder.Capturing = false;
        _currentStream = null;
        _currentPageNumber = savedPage;
        CurrentSectionTitle = savedTitle;
    }

    private void AppendHeaderFooter()
    {
        if (_currentStream is null) return;

        // Suppress headers/footers before the configured start page
        if (_currentPageNumber < RunningContentStartPage) return;

        string? footer = FooterTemplate;
        if (footer is null && ShowPageNumbers)
            footer = "Page {page}";

        if (footer is not null)
        {
            // Position footer text vertically within the footer area.
            // Match Asciidoctor PDF: text is top-aligned in the footer area (Y=0 to Y=footerHeight).
            // Baseline = footerHeight - font_size * 1.30 (accounts for font ascent + line spacing).
            // Verified against Asciidoctor: footer.height=48, font=11pt => Y=33.75 ≈ 48 - 11*1.295.
            float footerY = PrawnRunningBaseline(header: false, FooterFontSize)
                ?? (FooterHeight > 0
                    ? FooterHeight - FooterFontSize * 1.30f
                    : _marginBottom - 20);
            // asciidoctor-pdf footer padding [6, 1, 0, 1]: 1pt horizontal inset in themed output.
            AppendHeaderFooterText(footer, footerY, FooterFontSize, FooterFontColor, FooterAlignment,
                inset: FirstLineOffset is null ? 0f : 1f);
        }

        // Render footer image (e.g., SVG logo) in the bottom-left corner
        if (FooterImage is { } svgImg)
        {
            float imgWidth = FooterImageWidth;
            float aspectRatio = svgImg.ViewBoxHeight / svgImg.ViewBoxWidth;
            float imgHeight = imgWidth * aspectRatio;
            float imgX = _marginLeft;
            // Align logo TOP with footer area TOP, matching Asciidoctor `position=top left`.
            // imgY is the BOTTOM-LEFT corner; placing top at FooterHeight means imgY = FooterHeight - imgHeight.
            float imgY = FooterHeight > 0
                ? FooterHeight - imgHeight
                : _marginBottom - imgHeight - 5;
            DrawSvg(svgImg, imgX, imgY, imgWidth, imgHeight);
        }

        if (HeaderTemplate is not null)
        {
            // Position header text within the header area (centered, matching Asciidoctor PDF default valign:middle).
            // Baseline = pageTop - headerHeight/2 - fontSize * 0.15 places the text visually centered in the area.
            // Verified against Asciidoctor: header.height=64, font=11pt, page=842 => Y=808.35.
            float headerY = PrawnRunningBaseline(header: true, HeaderFontSize)
                ?? (HeaderHeight > 0
                    ? _pageHeight - HeaderHeight / 2 - HeaderFontSize * 0.15f
                    : _pageHeight - _marginTop / 2);
            AppendHeaderFooterText(HeaderTemplate, headerY, HeaderFontSize, HeaderFontColor, HeaderAlignment);
        }
    }

    private void AppendHeaderFooterText(string template, float y, float fontSize, PdfColor? fontColor, PdfAlignment alignment,
        float inset = 0f)
    {
        string text = template
            .Replace("{page}", DisplayPageNumber)
            .Replace("{pages}", _finalPageCount.ToString(CultureInfo.InvariantCulture))
            .Replace("{page-number}", DisplayPageNumber)
            .Replace("{page-count}", _finalPageCount.ToString(CultureInfo.InvariantCulture))
            .Replace("{section-title}", CurrentSectionTitle ?? "")
            .Replace("{document-title}", DocumentTitle ?? "")
            .Replace("{header-title}", HeaderTitle ?? DocumentTitle ?? "");

        // Use the body font (F1) for headers/footers — embedded TrueType if available
        string font = ResolveFontKey("F1");

        float textWidth = MeasureText(text, font, fontSize);

        float x = alignment switch
        {
            PdfAlignment.Left => _marginLeft + inset,
            PdfAlignment.Right => _marginLeft + _contentWidth - inset - textWidth,
            _ => _marginLeft + (_contentWidth - textWidth) / 2,
        };

        if (fontColor is { } fc)
        {
            _currentStream!.Append($"{FmtColor(fc.R)} {FmtColor(fc.G)} {FmtColor(fc.B)} rg\n");
        }

        RecordText(text, font, fontSize, x, y, 0, fontColor ?? BodyColor ?? new PdfColor(0, 0, 0));
        _currentStream!.Append("BT\n");
        _currentStream.Append($"/{font} {Fmt(fontSize)} Tf\n");
        _currentStream.Append($"{Fmt(x)} {Fmt(y)} Td\n");

        if (_embeddedFonts.TryGetValue(font, out var ttFont))
        {
            TrackCodePoints(font, text);
            AppendGlyphShow(text, ttFont);
        }
        else
        {
            _currentStream.Append('(');
            _currentStream.Append(EscapePdfString(text));
            _currentStream.Append(") Tj\n");
        }

        _currentStream.Append("ET\n");

        if (fontColor is not null)
        {
            _currentStream.Append("0 0 0 rg\n"); // Reset to black
            _fill = new PdfColor(0, 0, 0);
        }
    }

    internal bool NeedsNewPage() => _cursorY < _marginBottom;

    /// <summary>
    /// Forces a new page if there isn't enough vertical space for the next line of text
    /// at the given leading. Used by list items, paragraphs, and code blocks to prevent
    /// content from overflowing into the footer area.
    /// </summary>
    internal void EnsureSpaceForLine(float leading)
    {
        if (_cursorY - leading < _marginBottom)
        {
            FinishPage();
            StartPage();
        }
    }

    internal void EnsurePage()
    {
        if (_currentStream is null || NeedsNewPage())
        {
            // If inside a code block, flush the background on the current page
            // before finishing it, so each page gets its own background rect.
            bool inCodeBlock = _codeBlockBg is not null && _currentStream is not null;
            PdfColor? savedBg = null;
            PdfColor? savedBorder = null;
            if (inCodeBlock)
            {
                savedBg = _codeBlockBg;
                savedBorder = _codeBlockBorderColor;
                FlushCodeBlockBackgroundOnPage();
            }

            if (_currentStream is not null)
                FinishPage();
            StartPage();

            // Resume code block tracking on the new page
            if (inCodeBlock && savedBg is { } bg)
            {
                _codeBlockBg = bg;
                _codeBlockBorderColor = savedBorder;
                float padding = FirstLineOffset is null ? CodeBlockPadding : 0; // asciidoctor-pdf pads only the first page
                _cursorY -= padding;
                _codeBlockStartY = _cursorY + _codeBlockFontSize * 0.75f + padding;
                _codeBlockStartPage = _currentPageNumber;
                _codeBlockStreamInsertPos = _currentStream!.Length;
            }
        }
    }

    // ── Text operations ─────────────────────────────────────────────────

    /// <summary>Font identifiers: F1=Helvetica, F2=Helvetica-Bold, F3=Helvetica-Oblique, F4=Courier.</summary>
    internal void WriteText(string text, string font, float fontSize, float x, float y)
    {
        MarkContent();
        RecordText(text, font, fontSize, x, y, 0, null);
        var runs = SplitFontRuns(text, font);
        _currentStream!.Append("BT\n");

        if (runs is null)
        {
            // Fast path (no fallback glyphs): byte-for-byte the original emission.
            _currentStream.Append($"/{font} {Fmt(fontSize)} Tf\n");
            _currentStream.Append($"{Fmt(x)} {Fmt(y)} Td\n");
            AppendShowText(text, font);
        }
        else
        {
            // Mixed fonts: set the start once, then switch font per run. Consecutive
            // Tj operators advance the text position automatically (#52).
            _currentStream.Append($"{Fmt(x)} {Fmt(y)} Td\n");
            foreach (var (runText, runFont) in runs)
            {
                _currentStream.Append($"/{runFont} {Fmt(fontSize)} Tf\n");
                AppendShowText(runText, runFont);
            }
        }

        _currentStream.Append("ET\n");
    }

    /// <summary>
    /// Appends a single <c>Tj</c> show operator for <paramref name="text"/> in
    /// <paramref name="font"/>: hex glyph-IDs for an embedded TrueType font (and
    /// tracks the code points for subsetting), otherwise an escaped WinAnsi string.
    /// </summary>
    private void AppendShowText(string text, string font)
    {
        if (_embeddedFonts.TryGetValue(font, out var ttFont))
        {
            TrackCodePoints(font, text);
            AppendGlyphShow(text, ttFont);
        }
        else
        {
            _currentStream!.Append('(');
            _currentStream.Append(EscapePdfString(text));
            _currentStream.Append(") Tj\n");
        }
    }

    /// <summary>
    /// Writes a single line of text with extra word spacing for justification.
    /// </summary>
    internal void WriteJustifiedText(string text, string font, float fontSize, float x, float y, float wordSpacing)
    {
        MarkContent();
        RecordText(text, font, fontSize, x, y, wordSpacing * CountSpaces(text), null);
        var runs = SplitFontRuns(text, font);
        _currentStream!.Append("BT\n");

        if (runs is null)
        {
            // Fast path: byte-for-byte the original emission order.
            _currentStream.Append($"/{font} {Fmt(fontSize)} Tf\n");
            _currentStream.Append($"{Fmt(x)} {Fmt(y)} Td\n");
            _currentStream.Append($"{Fmt(wordSpacing)} Tw\n");
            AppendShowText(text, font);
        }
        else
        {
            _currentStream.Append($"{Fmt(x)} {Fmt(y)} Td\n");
            _currentStream.Append($"{Fmt(wordSpacing)} Tw\n");
            // The Tw word-spacing persists across the per-run Tj operators.
            foreach (var (runText, runFont) in runs)
            {
                _currentStream.Append($"/{runFont} {Fmt(fontSize)} Tf\n");
                AppendShowText(runText, runFont);
            }
        }

        _currentStream.Append("0 Tw\n");
        _currentStream.Append("ET\n");
    }

    /// <summary>
    /// Writes a line of mixed-style text segments at the current cursor position.
    /// Each segment has its own font and the text is positioned relative to the previous segment.
    /// </summary>
    internal void WriteTextSegments(List<TextSegment> segments, float x, float y)
    {
        if (segments.Count == 0) return;

        DrawSegmentBackgrounds(segments, x, y); // PDF draws back to front

        float currentX = x;
        // Tagged output: each segment is its own text object, so a link's marked content (its
        // Link element) nests inside it rather than straddling the line's text object.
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

            // Apply explicit color (e.g. codespan red) or link color when set.
            // Explicit Color takes precedence over LinkColor.
            PdfColor? activeColor = seg.Color
                ?? (seg.LinkUri is not null ? LinkColor : null);
            if (activeColor is not null)
            {
                var c = activeColor.Value;
                _currentStream.Append($"{FmtColor(c.R)} {FmtColor(c.G)} {FmtColor(c.B)} rg\n");
            }
            RecordText(seg.Text, seg.Font, seg.FontSize, currentX, y + rise, 0, activeColor);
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
            float rectY = y - 2 + rise;
            if (seg.DestId is not null)
                AddNamedDestination(seg.DestId, y + rise);
            if (Tagged) _currentStream.Append("ET\n");
            if (seg.LinkUri is not null && !(Tagged && linkElem is not { Attached: true }))
            {
                if (PdfLinkTarget.IsInternal(seg.LinkUri) && seg.LinkUri is { } internalUri)
                    _currentInternalLinks.Add(new PdfInternalLink(currentX, rectY, segWidth, seg.FontSize + 4,
                        PdfLinkTarget.DestinationOf(internalUri), linkElem, seg.Text));
                else
                    _currentAnnotations.Add(new PdfAnnotation(currentX, rectY, segWidth, seg.FontSize + 4, seg.LinkUri, linkElem, seg.Text));
            }
            if (linkElem is not null) EndTag(linkElem);
            currentX += segWidth;
        }

        if (!Tagged) _currentStream!.Append("ET\n");
        DrawSegmentLines(segments, x, y);
    }

    /// <summary>The backgrounds of a line's segments, with <paramref name="wordSpacing"/> added to each space.</summary>
    private void DrawSegmentBackgrounds(List<TextSegment> segments, float x, float y, float wordSpacing = 0)
    {
        const float pad = 1.5f;
        foreach (var seg in segments)
        {
            float width = MeasureSegment(seg) + SegmentSpacing(seg, wordSpacing);
            if (seg.Background is { } bg)
                FillRect(x - pad, y - 2f, width + pad * 2, seg.FontSize + 3f, bg);
            x += width;
        }
    }

    /// <summary>The lines under and through a line's segments, in the colour of their text.</summary>
    private void DrawSegmentLines(List<TextSegment> segments, float x, float y, float wordSpacing = 0)
    {
        foreach (var seg in segments)
        {
            float width = MeasureSegment(seg) + SegmentSpacing(seg, wordSpacing), size = seg.FontSize;
            var color = seg.Color ?? (seg.LinkUri is not null ? LinkColor : null) ?? BodyColor ?? new PdfColor(0, 0, 0);
            if (seg.Underline)
                FillRect(x, y + seg.Rise - size * 0.14f, width, size * 0.05f, color);
            if (seg.Strike)
                FillRect(x, y + seg.Rise + size * 0.25f, width, size * 0.05f, color);
            x += width;
        }
    }

    /// <summary>What a justified line adds to a segment: its spaces, but for code and formulas.</summary>
    private float SegmentSpacing(TextSegment seg, float wordSpacing) =>
        wordSpacing == 0 || seg.Graphic is not null || IsMonospaceFont(seg.Font) ? 0 : CountSpaces(seg.Text) * wordSpacing;

    /// <summary>Courier, or an embedded font of fixed width.</summary>
    private bool IsMonospaceFont(string font) =>
        font == "F4" || (_embeddedFonts.ContainsKey(font) && _monospaceFonts.Contains(font));

    private void FillRect(float x, float y, float width, float height, PdfColor color)
    {
        BeginArtifact();
        _currentStream!.Append("q\n");
        _currentStream.Append($"{FmtColor(color.R)} {FmtColor(color.G)} {FmtColor(color.B)} rg\n");
        _currentStream.Append($"{Fmt(x)} {Fmt(y)} {Fmt(width)} {Fmt(height)} re f\n");
        _currentStream.Append("Q\n");
        EndArtifact();
    }

    /// <summary>Width of a segment: its text in its font, or its formula.</summary>
    internal float MeasureSegment(TextSegment seg) =>
        seg.Graphic is { } graphic ? (float)graphic.Width * seg.FontSize : MeasureText(seg.Text, seg.Font, seg.FontSize);

    /// <summary>
    /// Draws a formula segment with its baseline on <paramref name="y"/>, between the text objects of
    /// a line (paths are not allowed inside one), tagged as a Formula with its source as alternative
    /// text. Returns its width.
    /// </summary>
    private float DrawInlineGraphic(StemGraphic graphic, TextSegment seg, float x, float y)
    {
        float size = seg.FontSize;
        float width = (float)graphic.Width * size, height = (float)graphic.Height * size;
        if (!Tagged) _currentStream!.Append("ET\n");
        var formula = BeginTag("Formula", alt: seg.Text);
        bool figure = DrawingFigure;
        DrawingFigure = true;
        try
        {
            var fill = seg.Color ?? BodyColor ?? new PdfColor(0, 0, 0);
            DrawSvg(new SvgParser.SvgDocument((float)graphic.Width, (float)graphic.Height, width, height,
                [new SvgParser.SvgShape(fill, graphic.PathData)]), x, y - (float)graphic.Descent * size, width, height);
        }
        finally
        {
            DrawingFigure = figure;
            EndTag(formula);
        }
        if (!Tagged) _currentStream!.Append($"BT\n{Fmt(x + width)} {Fmt(y)} Td\n");
        return width;
    }
}

/// <summary>
/// An indirect object. <see cref="BinaryStream"/> or <see cref="TextStream"/> holds the data of a
/// stream object: binary data is written after <c>stream</c> by the serializer, while for a text
/// stream <see cref="Content"/> already ends with <c>stream</c> and its line break.
/// </summary>
internal readonly record struct PdfObject(string Content, byte[]? BinaryStream = null, string? TextStream = null);

/// <summary>A link annotation to be added to a PDF page.</summary>
internal record struct PdfAnnotation(float X, float Y, float Width, float Height, string Uri,
    PdfWriter.StructElem? Owner = null, string? Contents = null);

/// <summary>An internal link annotation (GoTo destination within the document).</summary>
internal record struct PdfInternalLink(float X, float Y, float Width, float Height, string DestinationId,
    PdfWriter.StructElem? Owner = null, string? Contents = null);

/// <summary>Deferred internal link — placeholder object ID + link data, resolved in WriteTo.</summary>
internal readonly record struct DeferredInternalLink(int PlaceholderObjId, PdfInternalLink Link, int? StructParent = null);

/// <summary>A text segment with font and size info for mixed-style rendering.</summary>
/// <remarks>
/// <paramref name="Superscript"/> raises the segment above the baseline (its
/// <paramref name="FontSize"/> is expected to already be the reduced superscript
/// size), <paramref name="Subscript"/> lowers it below. <paramref name="DestId"/> registers a named destination at the
/// segment's rendered position — used so a footnote marker can be a GoTo target
/// for the footnote's back-link (issue #64).
/// </remarks>
/// <paramref name="Graphic"/> makes the segment a typeset formula drawn on the baseline: its
/// <paramref name="Text"/> is the formula source (one unbreakable word, also its alternative text)
/// and its <paramref name="Font"/> the surrounding text's, for line metrics. Measure segments with
/// <see cref="PdfWriter.MeasureSegment"/>.
internal readonly record struct TextSegment(string Text, string Font, float FontSize, string? LinkUri = null, PdfColor? Background = null, PdfColor? Color = null, bool Superscript = false, string? DestId = null, StemGraphic? Graphic = null, bool Subscript = false, bool Underline = false, bool Strike = false)
{
    /// <summary>How far above the line's baseline the text stands.</summary>
    public float Rise =>
        Superscript ? FontSize * PdfWriter.SuperscriptRiseFactor : Subscript ? -FontSize * PdfWriter.SubscriptDropFactor : 0f;
}

/// <summary>An outline/bookmark entry for the PDF document outline tree.</summary>
internal sealed class OutlineEntry
{
    public string Title { get; }
    public int Level { get; }
    public int PageIndex { get; }
    public float Y { get; }
    public List<OutlineEntry> Children { get; } = [];

    public OutlineEntry(string title, int level, int pageIndex, float y)
    {
        Title = title;
        Level = level;
        PageIndex = pageIndex;
        Y = y;
    }
}
