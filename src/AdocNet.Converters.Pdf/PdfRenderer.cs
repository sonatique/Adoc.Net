using AdocNet;
using AdocNet.Ast;
namespace AdocNet.Converters.Pdf;

/// <summary>
/// Renders a <see cref="DocumentNode"/> AST to a PDF byte array.
/// Uses only managed code with the 14 standard PDF fonts (Helvetica, Courier).
/// Output is deterministic — fixed metadata, consistent object numbering.
/// </summary>
public sealed partial class PdfRenderer : DocumentRendererBase
{
    // Serializes concurrent renders on the same instance. Instance fields store
    // per-render state (fonts, sizes, counters) that would be clobbered if two
    // threads entered RenderDocument simultaneously.
    private readonly object _renderLock = new();

    // ── Font configuration ──────────────────────────────────────────────
    // These default to the standard PDF font keys, but may be replaced
    // with embedded TrueType font keys when FontPath options are set.
    private string _fontRegular = "F1";        // Helvetica
    private string _fontBold = "F2";            // Helvetica-Bold
    private string _fontItalic = "F3";          // Helvetica-Oblique
    private string _fontMono = "F4";            // Courier
    private string _fontMonoBold = "F5";        // Courier-Bold
    private string _fontMonoItalic = "F6";      // Courier-Oblique
    private string _fontMonoBoldItalic = "F7";  // Courier-BoldOblique
    private string _fontHeading = "F2";         // Heading font (defaults to bold)
    private string? _fontAwesome;                // FontAwesome 5 Solid for admonition / inline icons
    private string? _fontAwesomeRegular;          // FontAwesome 5 Regular (TIP fa-lightbulb etc.)

    // ── Size configuration (initialized from PdfRenderOptions) ─────────
    private float _titleFontSize = 24f;
    private PdfAlignment _titleAlignment = PdfAlignment.Left;
    private float _h2FontSize = 20f;
    private float _h3FontSize = 16f;
    private float _h4FontSize = 14f;
    private float _h5FontSize = 12f;
    private float _bodyFontSize = 11f;
    private float _codeFontSize = 9f;
    private float _smallFontSize = 9f;

    private float _titleLeading = 30f;
    private float _headingLeading = 24f;
    private float _bodyLeading = 15f;
    private float _codeLeading = 12f;

    private float _paragraphSpacingBefore;
    private float _paragraphSpacingAfter = 12f;
    private float _sectionSpacing = 16f;
    private float _titleMarginTop;
    private float _titleMarginBottom = 16f;
    private float _titleFirstPageTop = 36f;
    private float _pageHeight;
    private float _marginTop;
    private float _h2MarginBottom = 4f;
    private float _h3MarginBottom = 4f;
    private float _h4MarginBottom = 4f;
    private float _h5MarginBottom = 4f;
    private const float ListIndent = 18f;
    private float _blockIndent = 24f;

    // ── Visual styling (initialized from PdfRenderOptions) ──────────────
    private PdfColor? _linkColor;
    private PdfColor? _codespanColor;
    private PdfColor? _codeBackground;

    /// <summary>
    /// Resets the writer's fill color to the body color (when configured) so
    /// subsequent text doesn't render in the leftover heading color. Use
    /// instead of SetFillColor(0,0,0) wherever we want to "return to normal".
    /// </summary>
    private void RestoreBodyFill(PdfWriter w)
    {
        if (_bodyColor is { } bc) w.SetFillColor(bc.R, bc.G, bc.B);
        else w.SetFillColor(0, 0, 0);
    }

    private PdfColor? _codespanBackground;
    private float _admonitionBorderWidth = 2f;
    private SyntaxColorScheme? _syntaxColors;
    private PdfColor? _headingColor;  // used for document title and as fallback
    private PdfColor? _h2Color;
    private PdfColor? _h3Color;
    private PdfColor? _h4Color;
    private PdfColor? _h5Color;
    private PdfColor? _bodyColor;
    private PdfColor? _tableHeaderBackground;
    private PdfColor? _tableBorderColor;
    private PdfColor? _tableHeaderFontColor;
    private PdfColor? _codeBorderColor;
    private bool _repeatTableHeader = true;
    private bool _hasTrueTypeBodyFont;
    private string? _runningContentStartAt;

    // ── Section numbering ──────────────────────────────────────────────
    private bool _sectnumsEnabled;
    private bool _useIconAdmonitions;
    private IReadOnlyDictionary<string, string> _documentAttributes = new Dictionary<string, string>();
    private int _sectnumMaxLevel = 3;
    private readonly int[] _sectionCounters = new int[6];
    private int _nextTable;

    /// <summary>
    /// Tracks footnotes collected during PDF rendering.
    /// </summary>
    private sealed class FootnoteState
    {
        public List<(int Number, string? Id, FootnoteInlineNode Node)> Footnotes { get; } = [];
        private readonly Dictionary<FootnoteInlineNode, (int, bool)> _given = [];
        private int _nextNumber = 1;

        /// <summary>
        /// Registers a footnote and returns its display number plus whether this
        /// is the first reference to it (i.e. a newly allocated number rather than
        /// a reuse of a named footnote / back-reference). The first reference owns
        /// the back-link target so the footnote entry can link back to it.
        /// The same node (a table cell's is measured, then drawn) gets the same answer.
        /// </summary>
        public (int Number, bool IsFirstReference) Register(FootnoteInlineNode node) =>
            _given.TryGetValue(node, out var given) ? given : _given[node] = Number(node);

        private (int Number, bool IsFirstReference) Number(FootnoteInlineNode node)
        {
            if (node.Id is not null)
            {
                foreach (var (num, id, _) in Footnotes)
                {
                    if (id == node.Id) return (num, false);
                }
            }

            int number = _nextNumber++;
            Footnotes.Add((number, node.Id, node));
            return (number, true);
        }
    }

    /// <summary>Named-destination id of a footnote entry (the GoTo target of its marker).</summary>
    private static string FootnoteDestId(int number) => $"_footnotedef_{number}";

    /// <summary>Named-destination id of a footnote's first reference (the GoTo target of its back-link).</summary>
    private static string FootnoteRefDestId(int number) => $"_footnoteref_{number}";

    // ── Public API ──────────────────────────────────────────────────────

    public override string Format => "pdf";

    // ── Image resolution state ─────────────────────────────────────────
    private string? _baseDirectory;
    private SafeMode _safeMode;
    private IStemRenderer? _stemRenderer;

    // Set by LayoutPages for the duration of one render; each pass records afresh.
    private PdfPageRecorder? _recorder;
    private PdfPageLayout? _recordedLayout;
    // Nesting depth inside RenderBlock (sections don't count): 0 = a top-level block.
    private int _blockDepth;

    /// <summary>
    /// Lays the document out exactly as <see cref="DocumentRendererBase.Render"/> would and returns
    /// its page structure instead of the PDF bytes: page labels, the page each top-level block
    /// starts on, and the title page, table of contents and running content as positioned items.
    /// A paged preview uses it to match the PDF page for page.
    /// </summary>
    public PdfPageLayout LayoutPages(DocumentNode document, PdfRenderOptions? options = null)
    {
        if (document is null) throw new ArgumentNullException(nameof(document));
        lock (_renderLock)
        {
            _recorder = new PdfPageRecorder();
            try
            {
                Render(document, Stream.Null, options ?? PdfRenderOptions.Default);
                return _recordedLayout!;
            }
            finally
            {
                _recorder = null;
                _recordedLayout = null;
            }
        }
    }

    protected override void RenderDocument(RenderContext context, Stream output)
    {
        lock (_renderLock)
        {
        // Two-pass rendering when a TOC is present: pass 1 captures section
        // page numbers into a discarded MemoryStream, pass 2 renders to the
        // real output stream with destinations pre-seeded so the TOC renderer
        // can emit "Title ............ N" with correct page numbers.
        Dictionary<string, int>? seededPages = null;
        if (FindToc(context.Document) is not null)
            RenderToStreamCore(context, output: null, seedDestinations: null, capturedPages: out seededPages);
        RenderToStreamCore(context, output, seededPages, capturedPages: out _);
        } // lock
    }

    /// <summary>
    /// Lays out the document and writes the PDF to <paramref name="output"/>. With a null
    /// output only the layout runs: the pages of the named destinations are captured and
    /// the file is not serialized.
    /// </summary>
    private void RenderToStreamCore(RenderContext context, Stream? output,
        IReadOnlyDictionary<string, int>? seedDestinations,
        out Dictionary<string, int> capturedPages)
    {
        var pdfOptions = context.Options as PdfRenderOptions ?? PdfRenderOptions.Default;
        var writer = new PdfWriter(pdfOptions.PageWidth, pdfOptions.PageHeight,
            pdfOptions.MarginLeft, pdfOptions.MarginRight, pdfOptions.MarginTop, pdfOptions.MarginBottom);
        // LayoutPages (a recorder is set) discards the file: it only needs the recorded layout.
        writer.LayoutOnly = output is null || _recorder is not null;
        if (seedDestinations is not null)
            writer.SeedDestinations(seedDestinations);
        writer.Tagged = pdfOptions.Accessibility || context.Document.Attributes.ContainsKey("pdf-ua");
        writer.Lang = context.Document.Attributes.TryGetValue("lang", out var lang) && !string.IsNullOrWhiteSpace(lang) ? lang : "en";
        _docTitleTagged = false;
        _lastHeadingTag = 0;
        _warnings.Clear();
        if (_recorder is not null)
            writer.Recorder = _recorder = new PdfPageRecorder(); // the last pass is the one returned
        _blockDepth = 0;
        _nextTable = 1;

        writer.ShowPageNumbers = pdfOptions.ShowPageNumbers;
        writer.HeaderTemplate = pdfOptions.HeaderText;
        writer.FooterTemplate = pdfOptions.FooterText ?? (pdfOptions.ShowPageNumbers ? "Page {page}" : null);
        writer.HeaderFontSize = pdfOptions.HeaderFontSize;
        writer.FooterFontSize = pdfOptions.FooterFontSize;
        writer.HeaderFontColor = pdfOptions.HeaderFontColor;
        writer.FooterFontColor = pdfOptions.FooterFontColor;
        writer.HeaderAlignment = pdfOptions.HeaderAlignment;
        // Load footer SVG image if specified
        if (pdfOptions.FooterImagePath is not null && File.Exists(pdfOptions.FooterImagePath))
        {
            try
            {
                var svgData = File.ReadAllBytes(pdfOptions.FooterImagePath);
                writer.FooterImage = SvgParser.Parse(svgData);
                writer.FooterImageWidth = pdfOptions.FooterImageWidth;
            }
            catch { /* Ignore SVG load errors */ }
        }
        writer.FooterAlignment = pdfOptions.FooterAlignment;
        writer.HeaderHeight = pdfOptions.HeaderHeight;
        writer.FooterHeight = pdfOptions.FooterHeight;
        writer.DocumentTitle = context.Document.Title is { } docTitle ? PlainTitle(docTitle) : null;
        writer.MetadataTitle = pdfOptions.MetadataTitle;
        if (context.Document.Attributes.TryGetValue("header-title", out var ht))
            writer.HeaderTitle = ht;

        _baseDirectory = pdfOptions.BaseDirectory;
        _safeMode = pdfOptions.SafeMode;
        _stemRenderer = pdfOptions.StemRenderer;
        _titlePage = pdfOptions.TitlePage;
        _baseLineHeight = pdfOptions.LineSpacing;
        _fontKeysByPath.Clear(); // font keys belong to this pass's writer
        _xrefTitles = CollectXrefTitles(context.Document);
        _hasTrueTypeBodyFont = false;
        _runningContentStartAt = pdfOptions.RunningContentStartAt;

        // Initialize typography from options
        _titleFontSize = pdfOptions.TitleFontSize;
        _titleAlignment = pdfOptions.TitleAlignment;
        _bodyFontSize = pdfOptions.FontSize;
        _codeFontSize = pdfOptions.CodeFontSize;
        _smallFontSize = pdfOptions.CodeFontSize;

        // Per-heading sizes: explicit overrides take priority over HeadingScale calculation
        float scaledH2 = _titleFontSize * pdfOptions.HeadingScale;
        float scaledH3 = scaledH2 * pdfOptions.HeadingScale;
        float scaledH4 = scaledH3 * pdfOptions.HeadingScale;
        float scaledH5 = scaledH4 * pdfOptions.HeadingScale;
        _h2FontSize = pdfOptions.Heading2FontSize ?? scaledH2;
        _h3FontSize = pdfOptions.Heading3FontSize ?? scaledH3;
        _h4FontSize = pdfOptions.Heading4FontSize ?? scaledH4;
        _h5FontSize = pdfOptions.Heading5FontSize ?? scaledH5;

        // Asciidoctor-pdf multiplies the theme's line_height by the font's
        // natural built-in leading factor (NotoSerif's is 1.36). AdocNet's
        // writer skips that addition for built-in fonts (Helvetica/Courier
        // metrics differ), so only apply the factor when an embedded body
        // font is in play. Detected up front by checking the font path —
        // RegisterEmbeddedFont happens later but the option is known now.
        // Accessible output may only use embedded fonts: without theme fonts, the bundled ones.
        bool bundledFonts = writer.Tagged && !(pdfOptions.FontPath is not null && File.Exists(pdfOptions.FontPath));
        bool willEmbedBodyFont = bundledFonts || pdfOptions.FontPath is not null && File.Exists(pdfOptions.FontPath);
        if (willEmbedBodyFont)
        {
            // Asciidoctor-pdf parity: empirically calibrated against asciidoctor-pdf
            // user-manual output (NotoSerif 10.5pt). REF baseline-to-baseline of
            // 15.78pt for body and 22pt heading bbox = font_size × 1.0 (heading.line_height=1).
            // Body factor ~1.503: 1.143 (theme) × 1.315.
            const float BodyLeadingFactor = 1.315f;
            _titleLeading = _titleFontSize * (pdfOptions.TitleLineHeight ?? 1f) * 1.36f;
            _headingLeading = _h2FontSize * 1.0f; // line_height: 1 (compact)
            _bodyLeading = _bodyFontSize * pdfOptions.LineSpacing * BodyLeadingFactor;
        }
        else
        {
            // Built-in fonts (Helvetica/Courier): keep the legacy multiplier
            // chain so default-theme regression tests stay locked.
            _titleLeading = _titleFontSize * (pdfOptions.TitleLineHeight ?? pdfOptions.LineSpacing);
            _headingLeading = _h2FontSize * pdfOptions.LineSpacing;
            _bodyLeading = _bodyFontSize * pdfOptions.LineSpacing;
        }
        _codeLeading = _codeFontSize * pdfOptions.LineSpacing;
        // Set BodyLeading on writer AFTER it's computed for this render (writer uses it
        // in StartPage to position the first text baseline below the top margin).
        writer.BodyLeading = _bodyLeading;

        // Visual styling from options
        _linkColor = pdfOptions.LinkColor;
        writer.LinkColor = pdfOptions.LinkColor;
        _codespanColor = pdfOptions.CodespanColor;
        writer.BodyColor = pdfOptions.BodyColor;
        _codeBackground = pdfOptions.CodeBackground;
        _codespanBackground = pdfOptions.CodespanBackground;
        _codeBorderColor = pdfOptions.CodeBorderColor;
        _admonitionBorderWidth = pdfOptions.AdmonitionBorderWidth;
        _repeatTableHeader = pdfOptions.RepeatTableHeader;

        // Syntax highlighting and styling
        _syntaxColors = pdfOptions.SyntaxColors;
        _headingColor = pdfOptions.HeadingColor;
        _h2Color = pdfOptions.Heading2Color ?? pdfOptions.HeadingColor;
        _h3Color = pdfOptions.Heading3Color ?? pdfOptions.HeadingColor;
        _h4Color = pdfOptions.Heading4Color ?? pdfOptions.HeadingColor;
        _h5Color = pdfOptions.Heading5Color ?? pdfOptions.HeadingColor;
        _bodyColor = pdfOptions.BodyColor;
        _tableHeaderBackground = pdfOptions.TableHeaderBackground;
        _tableBorderColor = pdfOptions.TableBorderColor;
        _tableHeaderFontColor = pdfOptions.TableHeaderFontColor;
        _sectionSpacing = pdfOptions.SectionSpacing;
        _titleMarginTop = pdfOptions.TitleMarginTop;
        _titleMarginBottom = pdfOptions.TitleMarginBottom;
        _titleFirstPageTop = pdfOptions.TitleFirstPageTop;
        _pageHeight = pdfOptions.PageHeight;
        _marginTop = pdfOptions.MarginTop;
        _blockIndent = pdfOptions.BlockIndent;

        // Typography options
        writer.HyphenationEnabled = pdfOptions.EnableHyphenation;
        writer.JustifyText = pdfOptions.JustifyText ?? true;
        _paragraphSpacingBefore = pdfOptions.ParagraphSpacingBefore;
        _paragraphSpacingAfter = pdfOptions.ParagraphSpacingAfter;
        float defaultHeadingMarginBottom = _paragraphSpacingAfter / 2;
        _h2MarginBottom = pdfOptions.Heading2MarginBottom ?? defaultHeadingMarginBottom;
        _h3MarginBottom = pdfOptions.Heading3MarginBottom ?? defaultHeadingMarginBottom;
        _h4MarginBottom = pdfOptions.Heading4MarginBottom ?? defaultHeadingMarginBottom;
        _h5MarginBottom = pdfOptions.Heading5MarginBottom ?? defaultHeadingMarginBottom;

        // Register embedded TrueType fonts if configured
        _fontRegular = "F1";
        _fontBold = "F2";
        _fontItalic = "F3";
        _fontMono = "F4";
        _fontMonoBold = "F5";
        _fontMonoItalic = "F6";
        _fontMonoBoldItalic = "F7";

        if (pdfOptions.FontPath is not null && File.Exists(pdfOptions.FontPath))
        {
            var font = TrueTypeFont.Parse(File.ReadAllBytes(pdfOptions.FontPath));
            _fontRegular = writer.RegisterEmbeddedFont("F1", font);
            _hasTrueTypeBodyFont = true;
        }

        if (pdfOptions.BoldFontPath is not null && File.Exists(pdfOptions.BoldFontPath))
        {
            var font = TrueTypeFont.Parse(File.ReadAllBytes(pdfOptions.BoldFontPath));
            _fontBold = writer.RegisterEmbeddedFont("F2", font);
        }

        if (pdfOptions.ItalicFontPath is not null && File.Exists(pdfOptions.ItalicFontPath))
        {
            var font = TrueTypeFont.Parse(File.ReadAllBytes(pdfOptions.ItalicFontPath));
            _fontItalic = writer.RegisterEmbeddedFont("F3", font);
        }

        if (pdfOptions.MonoFontPath is not null && File.Exists(pdfOptions.MonoFontPath))
        {
            var font = TrueTypeFont.Parse(File.ReadAllBytes(pdfOptions.MonoFontPath));
            _fontMono = writer.RegisterEmbeddedFont("F4", font);
        }

        if (pdfOptions.MonoBoldFontPath is not null && File.Exists(pdfOptions.MonoBoldFontPath))
        {
            var font = TrueTypeFont.Parse(File.ReadAllBytes(pdfOptions.MonoBoldFontPath));
            _fontMonoBold = writer.RegisterEmbeddedFont("F5", font);
        }

        if (pdfOptions.MonoItalicFontPath is not null && File.Exists(pdfOptions.MonoItalicFontPath))
        {
            var font = TrueTypeFont.Parse(File.ReadAllBytes(pdfOptions.MonoItalicFontPath));
            _fontMonoItalic = writer.RegisterEmbeddedFont("F6", font);
        }

        if (pdfOptions.MonoBoldItalicFontPath is not null && File.Exists(pdfOptions.MonoBoldItalicFontPath))
        {
            var font = TrueTypeFont.Parse(File.ReadAllBytes(pdfOptions.MonoBoldItalicFontPath));
            _fontMonoBoldItalic = writer.RegisterEmbeddedFont("F7", font);
        }

        // Every face the theme leaves on a standard font gets its bundled counterpart (a theme with
        // a body font but no code font would otherwise show code in non-embedded Courier).
        if (writer.Tagged) RegisterBundledFonts(writer);

        // Heading font — separate from body bold, used for section titles
        _fontHeading = _fontBold; // default: same as bold
        if (pdfOptions.HeadingFontPath is not null && File.Exists(pdfOptions.HeadingFontPath))
        {
            var font = TrueTypeFont.Parse(File.ReadAllBytes(pdfOptions.HeadingFontPath));
            _fontHeading = writer.RegisterEmbeddedFont("FH", font);
        }

        ApplyPrawnLineMetrics(writer, pdfOptions);

        // :icons: any non-empty value enables icon-style admonitions (asciidoctor
        // treats `:icons: font` as the canonical opt-in but the legacy `:icons:`
        // bare attribute also activates them).
        _useIconAdmonitions = context.Document.Attributes.ContainsKey("icons");
        _documentAttributes = context.Document.Attributes;

        // FontAwesome 5 Solid + Regular embedded as resources — used to draw
        // admonition icons (fa-info-circle, fa-warning, etc.) and inline icon:
        // macros with the exact same glyphs asciidoctor-pdf ships. Loaded only
        // when icons are actually used; null if loading fails or icons aren't
        // enabled (drawn-glyph fallback then kicks in).
        // TIP admonition uses far-lightbulb (FA Regular variant) — different
        // outline-style design than the solid version.
        _fontAwesome = _useIconAdmonitions
            ? TryLoadEmbeddedFont(writer, "AdocNet.Converters.Pdf.Resources.fa-solid.ttf", "FA")
            : null;
        _fontAwesomeRegular = _useIconAdmonitions
            ? TryLoadEmbeddedFont(writer, "AdocNet.Converters.Pdf.Resources.fa-regular.ttf", "FAR")
            : null;

        // Section numbering
        _sectnumsEnabled = context.Document.Attributes.ContainsKey("sectnums");
        _sectnumMaxLevel = 3;
        if (context.Document.Attributes.TryGetValue("sectnumlevels", out var snl)
            && int.TryParse(snl, out var snlv) && snlv >= 0)
            _sectnumMaxLevel = Math.Min(snlv, _sectionCounters.Length); // one counter per level
        Array.Clear(_sectionCounters, 0, _sectionCounters.Length);

        // New for each pass: with a table of contents the document is laid out twice, and a
        // state kept on the context gave the second pass the footnotes of the first.
        var footnotes = new FootnoteState();

        writer.StartPage();
        // Set the document-wide body fill color ONCE up front so default text
        // (lists, paragraphs, TOC entries) renders in the configured body color
        // instead of falling back to pure black after a heading reset.
        RestoreBodyFill(writer);
        RenderDocumentContent(writer, context.Document, footnotes);
        writer.Recorder?.EndBlocks();
        RenderFootnotesSection(writer, footnotes);

        capturedPages = writer.CaptureDestinationPages();
        if (output is null) return;
        if (_recorder is null)
        {
            writer.WriteTo(output);
            return;
        }
        writer.FinishLayout();
        _recordedLayout = _recorder.Build(pdfOptions.PageWidth, pdfOptions.PageHeight, writer.PageCount, writer.PageNumberOffset);
    }

    // ── Document rendering ──────────────────────────────────────────────

    private void RenderDocumentContent(PdfWriter w, DocumentNode document, FootnoteState footnotes)
    {
        _outlineLevels = int.TryParse(document.Attributes.TryGetValue("outlinelevels", out var ol) ? ol
                : document.Attributes.TryGetValue("toclevels", out var tl) ? tl : "2", out var levels) ? levels : 2;
        _tabSize = document.Attributes.TryGetValue("tabsize", out var ts) && int.TryParse(ts, out var size) && size > 0 ? size : 4;
        if (WantsTitlePage(document))
        {
            w.AddOutlineEntry(PlainTitle(_prawnMetrics ? PartitionTitle(document, document.Title!).Main : document.Title!), 1, "_document_title");
            if (w.Recorder is { } r) { r.HasTitlePage = true; r.Capturing = true; }
            _docTitleTagged = true;
            _lastHeadingTag = 1;
            RenderTitlePage(w, document);
            if (w.Recorder is { } r2) r2.Capturing = false;
            w.FinishPage();
            w.StartPage();
        }
        else if (document.Title is not null)
        {
            w.EnsurePage();
            // Position the document title at TitleFirstPageTop from the top of
            // page 1 (matches asciidoctor-pdf's 0.5in title offset). The cursor
            // is currently at MarginTop after EnsurePage; move it so the title
            // top lands at the requested offset. Subsequent pages still use the
            // standard MarginTop for body content. TitleMarginTop is skipped on
            // page 1 — TitleFirstPageTop fully specifies the position.
            float deltaToFirstPageTop = _titleFirstPageTop - _marginTop;
            if (deltaToFirstPageTop != 0)
                w.MoveCursor(deltaToFirstPageTop);
            // Compensate for ReserveFirstLineLeading inside WriteWrappedText: it adds
            // (titleLeading - BodyLeading) to push the ascender below the top margin,
            // but for an explicit-position title we want bbox top = titleFirstPageTop,
            // i.e. baseline = titleFirstPageTop + ascender. Cancel the reservation
            // overshoot (titleLeading - ascender ≈ 0.291 × fontSize for NotoSerif).
            float ascenderApprox = _titleFontSize * 1.069f;
            float overshoot = _titleLeading - ascenderApprox;
            if (overshoot > 0)
                w.MoveCursor(-overshoot);
            // Register document title as outline entry. Use level 1 so it appears
            // as a sibling of top-level sections (matches Asciidoctor's flat outline).
            w.AddOutlineEntry(PlainTitle(document.Title), 1, "_document_title");
            w.Recorder?.BeginBlock(SourceRange.None);
            if (_headingColor is { } hc) w.SetFillColor(hc.R, hc.G, hc.B);
            var titleTag = w.BeginTag("H1");
            _docTitleTagged = true;
            _lastHeadingTag = 1;
            w.WriteWrappedText(PlainTitle(document.Title), _fontHeading, _titleFontSize, _titleLeading, _titleAlignment);
            w.EndTag(titleTag);
            if (_headingColor is not null) RestoreBodyFill(w);
            w.MoveCursor(_titleMarginBottom);
        }

        // Find TocNode if present — render it after content to get page numbers
        var tocNode = FindToc(document);

        // Render TOC placeholder or actual TOC
        if (tocNode is not null)
        {
            if (w.Recorder is { } r) { r.TocSource = tocNode.Source; r.BeginBlock(tocNode.Source); r.Capturing = true; }
            RenderToc(w, tocNode, footnotes);
            if (w.Recorder is { } r2) r2.Capturing = false;
        }

        // If running-content starts after-toc, suppress headers/footers until now
        // (on the page after the TOC: asciidoctor-pdf never puts running content on a TOC page)
        if (_runningContentStartAt == "after-toc")
            w.RunningContentStartPage = tocNode is not null
                ? w.CurrentPageNumber + 1
                : w.CurrentPageNumber;

        foreach (var child in document.Children)
        {
            if (child is TocNode) continue; // already rendered above
            RenderBlock(w, child, indentLevel: 0, footnotes);
        }
    }

    private void RenderFootnotesSection(PdfWriter w, FootnoteState footnotes)
    {
        if (footnotes.Footnotes.Count == 0) return;

        w.MoveCursor(_sectionSpacing);
        w.EnsurePage();

        // Draw a horizontal rule
        w.SetStrokeColor(0.5f, 0.5f, 0.5f);
        w.DrawLine(w.MarginLeftValue, w.CursorY, w.MarginLeftValue + w.ContentWidth, w.CursorY, 0.5f);
        w.SetStrokeColor(0, 0, 0);
        w.MoveCursor(_paragraphSpacingAfter);

        foreach (var (number, _, node) in footnotes.Footnotes)
        {
            w.EnsurePage();
            // Anchor the forward target so a body marker's link lands on this entry.
            w.AddNamedDestination(FootnoteDestId(number));
            var text = GetPlainText(node.Inlines, node.Text ?? string.Empty);
            // The leading number links back to the (first) reference marker (#64).
            var segments = new List<TextSegment>
            {
                new($"{number}.", _fontRegular, _smallFontSize,
                    LinkUri: PdfLinkTarget.ForDestination(FootnoteRefDestId(number))),
                new($" {text}", _fontRegular, _smallFontSize),
            };
            var note = w.BeginTag("Note");
            note.Id = $"footnote-{number}";
            w.WriteWrappedSegments(segments, _codeLeading, justify: false);
            w.EndTag(note);
        }
    }

    // ── TOC rendering ──────────────────────────────────────────────────

    /// <summary>
    /// The first table of contents with entries, wherever a <c>toc::[]</c> stands.
    /// ponytail: it is written in front of the content, not in place; asciidoctor-pdf puts it where the macro is.
    /// </summary>
    private static TocNode? FindToc(AstNode node)
    {
        foreach (var child in node.Children)
        {
            if (child is TocNode { Entries.Count: > 0 } toc) return toc;
            if (FindToc(child) is { } nested) return nested;
        }
        return null;
    }

    private void RenderToc(PdfWriter w, TocNode toc, FootnoteState footnotes)
    {
        // TOC title
        w.EnsurePage();
        if (_prawnMetrics)
        {
            // Styled and placed like a level-1 section title (asciidoctor-pdf toc title = h2).
            if ((_h2Color ?? _headingColor) is { } tc) w.SetFillColor(tc.R, tc.G, tc.B);
            WritePrawnHeading(w, new List<TextSegment> { new("Table of Contents", HeadingFont(1), _h2FontSize) },
                _h2FontSize, 1, () => w.AddOutlineEntry("Table of Contents", 1, "_toc"));
            RestoreBodyFill(w);
        }
        else
        {
            if (_headingColor is { } hc) w.SetFillColor(hc.R, hc.G, hc.B);
            w.WriteWrappedText("Table of Contents", _fontHeading, _h2FontSize, _headingLeading);
            if (_headingColor is not null) RestoreBodyFill(w);
            // Asciidoctor-pdf uses tighter spacing here than after a body paragraph:
            // ref baseline-to-baseline (TOC heading→first entry) ≈ 30.5pt.
            // With heading_leading 22pt + this MoveCursor, total ≈ 30.5 ⇒ 8.5pt move.
            w.MoveCursor(_paragraphSpacingAfter / 2f);
        }

        // Asciidoctor-pdf renders TOC entries in body text color (not link
        // blue). Suppress link coloring for the TOC and restore afterwards.
        // Also set fill color to the body color so the TOC renders in #333333
        // rather than the default black left over from prior heading rendering.
        var savedLinkColor = w.LinkColor;
        w.LinkColor = null;
        RestoreBodyFill(w);
        if (_prawnMetrics)
        {
            // Entries use the TOC line height (default theme 1.4) from the title's bottom.
            var toc1 = MetricsFor(w, _fontRegular, _bodyFontSize, _tocLineHeight);
            w.SetCursor(NextBlockTop(w) - toc1.FirstOffset);
        }
        w.Tag("TOC", () => RenderTocEntries(w, toc.Entries, 0, parentNumber: ""));
        w.LinkColor = savedLinkColor;
        if (_prawnMetrics)
        {
            var toc1 = MetricsFor(w, _fontRegular, _bodyFontSize, _tocLineHeight);
            SetNextBlockTop(w, w.CursorY + toc1.Advance - toc1.Bottom - _paragraphSpacingAfter);
        }
        else
        {
            // Trailing space matches asciidoctor-pdf TOC→first-section gap (~19pt).
            // Combined with RenderSection's _sectionSpacing prefix, this lands near
            // the REF measurement.
            w.MoveCursor(_paragraphSpacingAfter);
        }
    }

    private void RenderTocEntries(PdfWriter w, IReadOnlyList<TocEntry> entries, int depth, string parentNumber)
    {
        // Asciidoctor-pdf TOC line spacing measured at ~18.5pt baseline-to-baseline
        // for 10.5pt body (factor ~1.76). Theme says toc.line-height: 1.4 but the
        // observed visual leading is wider; matches REF measurement.
        float tocLeading = _prawnMetrics
            ? MetricsFor(w, _fontRegular, _bodyFontSize, _tocLineHeight).Advance
            : _bodyFontSize * 1.76f;

        int counter = 0;
        foreach (var entry in entries)
        {
            counter++;
            var tocItem = w.BeginTag("TOCI");
            // Compute the section number prefix when :sectnums: is enabled.
            // Concatenates parent + counter, e.g. "1.", "1.1.", "1.1.1.".
            string numberPrefix = "";
            if (_sectnumsEnabled && entry.Level <= _sectnumMaxLevel)
                numberPrefix = parentNumber.Length > 0
                    ? $"{parentNumber}{counter}. "
                    : $"{counter}. ";

            w.EnsurePage();
            w.RecordedHref = string.IsNullOrEmpty(entry.Id) ? null : "#" + entry.Id;

            float indent = depth * (_prawnMetrics ? _tocIndent : ListIndent);
            float savedIndent = w.PushIndent(indent);

            // Asciidoctor-pdf renders TOC entries in regular weight at the body
            // font size for all levels — indentation is the only differentiator.
            float fontSize = _bodyFontSize;
            string font = _fontRegular;

            // Look up the page number for this section's id. Populated by the
            // first pass of two-pass rendering (see RenderToStreamCore). When
            // present, emit "Title ............ N" with dot-leader filling the
            // line — matches asciidoctor-pdf.
            int? page = entry.Id is not null ? w.GetDestinationPage(entry.Id) : null;
            var displayTitle = numberPrefix + entry.Title;
            if (page is int pageNum)
            {
                // Displayed numbers count from the page after the title page, like the footer.
                var pageText = (pageNum - w.PageNumberOffset).ToString(System.Globalization.CultureInfo.InvariantCulture);
                float titleWidth = w.MeasureText(displayTitle, font, fontSize);
                float pageWidth = w.MeasureText(pageText, _fontRegular, fontSize);
                float spaceWidth = w.MeasureText(" ", _fontRegular, fontSize);
                // ". " (dot+space) leader unit, matching asciidoctor-pdf.
                float unitWidth = w.MeasureText(". ", _fontRegular, fontSize);

                // Pin the page number's right edge to the content right margin so it
                // aligns across ALL entries regardless of nesting depth. MarginLeftValue
                // + ContentWidth is constant under indentation (the indent shifts the
                // left edge in and narrows ContentWidth by the same amount), so the
                // right edge does not move. Previously the page number floated after a
                // dot leader whose integer-dot rounding left a per-entry remainder, so
                // nested entries' numbers sat a few points left of the top-level ones (#51).
                float leftX = w.MarginLeftValue;            // indented title start
                float rightEdge = w.MarginLeftValue + w.ContentWidth; // fixed content right margin
                float pageX = rightEdge - pageWidth;        // page number, right-aligned
                float titleEnd = leftX + titleWidth;
                string? titleLink = entry.Id is not null ? PdfLinkTarget.ForDestination(entry.Id) : null;

                if (titleEnd + 2 * spaceWidth >= pageX)
                {
                    // Title (with number) is too wide to share the line — let it wrap;
                    // append the page number rather than risk an overlap.
                    var segments = new List<TextSegment>
                    {
                        new(displayTitle, font, fontSize, titleLink),
                        new(" " + pageText, _fontRegular, fontSize, null),
                    };
                    w.WriteWrappedSegments(segments, tocLeading, justify: false);
                }
                else
                {
                    w.EnsurePage();
                    w.ReserveFirstLineLeading(tocLeading);
                    float y = w.CursorY;

                    // Title (carries the clickable internal link).
                    w.WriteTextSegments(
                        new List<TextSegment> { new(displayTitle, font, fontSize, titleLink) }, leftX, y);

                    // Dot leader ending just before the page number (so the dots lead
                    // up to it and any rounding remainder sits next to the title).
                    // asciidoctor-pdf counts leader units from the title's end (no extra space).
                    float gapStart = _prawnMetrics ? titleEnd : titleEnd + spaceWidth;
                    // asciidoctor-pdf ends the leader at a quarter-size no-break space before the number.
                    float gapEnd = _prawnMetrics
                        ? pageX - w.MeasureText(" ", _fontRegular, fontSize * 0.25f)
                        : pageX - spaceWidth;
                    if (gapEnd > gapStart && unitWidth > 0)
                    {
                        int dots = (int)((gapEnd - gapStart) / unitWidth);
                        if (dots > 0)
                        {
                            var leader = string.Concat(System.Linq.Enumerable.Repeat(". ", dots));
                            float leaderWidth = w.MeasureText(leader, _fontRegular, fontSize);
                            if (_prawnMetrics) w.SetFillColor(_tocDotLeaderColor.R, _tocDotLeaderColor.G, _tocDotLeaderColor.B);
                            w.Artifact(() => w.WriteText(leader, _fontRegular, fontSize, gapEnd - leaderWidth, y));
                            if (_prawnMetrics) RestoreBodyFill(w);
                        }
                    }

                    // Page number, right-aligned at the fixed content margin.
                    if (_prawnMetrics && titleLink is not null)
                        w.WriteTextSegments(new List<TextSegment> { new(pageText, _fontRegular, fontSize, titleLink) }, pageX, y);
                    else
                        w.WriteText(pageText, _fontRegular, fontSize, pageX, y);
                    w.MoveCursor(tocLeading);
                }
            }
            else
            {
                // No registered page (e.g. for entries that aren't section anchors).
                var segments = new List<TextSegment>
                {
                    new(displayTitle, font, fontSize, entry.Id is not null ? PdfLinkTarget.ForDestination(entry.Id) : null)
                };
                w.WriteWrappedSegments(segments, tocLeading, justify: false);
            }
            w.PopIndent(savedIndent);
            w.RecordedHref = null;

            // Recurse into children with this entry's accumulated number as the
            // parent for nested numbering ("1." → "1.1", "1.1.1", ...).
            if (entry.Children.Count > 0)
            {
                var childParent = _sectnumsEnabled && entry.Level <= _sectnumMaxLevel
                    ? (parentNumber.Length > 0 ? $"{parentNumber}{counter}." : $"{counter}.")
                    : "";
                w.Tag("TOC", () => RenderTocEntries(w, entry.Children, depth + 1, childParent));
            }
            w.EndTag(tocItem);
        }
    }

    // ── Block rendering ─────────────────────────────────────────────────

    private void RenderBlock(PdfWriter w, AstNode node, int indentLevel, FootnoteState footnotes)
    {
        if (_blockDepth == 0 && w.Recorder is { } recorder && node is not (TocNode or PageBreakNode))
            recorder.BeginBlock(node.Source);
        // A section's children are top-level blocks too, and so are those of example, quote, sidebar
        // and open blocks: the layout model flattens all of them.
        bool nests = node is not (SectionNode or DelimitedBlockNode { BlockKind: DelimitedBlockKind.Example
            or DelimitedBlockKind.Quote or DelimitedBlockKind.Sidebar or DelimitedBlockKind.Open });
        if (nests) _blockDepth++;
        try { RenderBlockCore(w, node, indentLevel, footnotes); }
        finally { if (nests) _blockDepth--; }
    }

    private void RenderBlockCore(PdfWriter w, AstNode node, int indentLevel, FootnoteState footnotes)
    {
        switch (node)
        {
            case SectionNode section:
                w.Tag("Sect", () => RenderSection(w, section, indentLevel, footnotes));
                break;
            case ParagraphNode paragraph:
                RenderTitle(w, paragraph.Title);
                w.Tag("P", () => RenderParagraph(w, paragraph, indentLevel, footnotes));
                break;
            case ListNode list:
                RenderTitle(w, list.Title);
                w.Tag("L", () => RenderList(w, list, indentLevel, footnotes));
                break;
            case DelimitedBlockNode block:
                w.Tag(BlockTag(block), () => RenderDelimitedBlock(w, block, indentLevel, footnotes));
                break;
            case TableNode table:
                RenderTable(w, table, footnotes);
                break;
            case BlockImageNode blockImage:
                RenderBlockImage(w, blockImage, indentLevel);
                break;
            case StemBlockNode stem:
                RenderStemBlock(w, stem, indentLevel, footnotes);
                break;
            case DescriptionListNode descList:
                RenderTitle(w, descList.Title);
                w.Tag("L", () => RenderDescriptionList(w, descList, indentLevel, footnotes));
                break;
            case AdmonitionNode admonition:
                w.Tag("Div", () => RenderAdmonition(w, admonition, indentLevel, footnotes));
                break;
            case BibliographyEntryNode bibEntry:
                w.Tag("P", () => RenderBibliographyEntry(w, bibEntry, footnotes));
                break;
            case TocNode:
                // TOC is rendered in RenderDocumentContent, skip here
                break;
            case PageBreakNode:
                // Close the page in progress (StartPage alone discards its stream).
                // Like asciidoctor-pdf, a break on a page with no content yet is a no-op.
                if (w.PageHasContent)
                {
                    w.FinishPage();
                    w.StartPage();
                }
                break;
            case ThematicBreakNode:
                w.EnsurePage();
                w.SetStrokeColor(0.5f, 0.5f, 0.5f);
                w.DrawLine(w.MarginLeftValue, w.CursorY, w.MarginLeftValue + w.ContentWidth, w.CursorY, 0.5f);
                w.SetStrokeColor(0, 0, 0);
                w.MoveCursor(_paragraphSpacingAfter);
                break;
        }
    }

    // id -> display text for <<id>> cross-references without an explicit label.
    private Dictionary<string, string> _xrefTitles = new(StringComparer.Ordinal);

    private string XrefText(CrossReferenceInlineNode xref) =>
        xref.Label ?? (_xrefTitles.TryGetValue(xref.Target, out var title) ? title : xref.Target);

    private static Dictionary<string, string> CollectXrefTitles(DocumentNode document)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        void Walk(AstNode node)
        {
            if (node is BlockNode { Id: { } id } block)
            {
                string? text = block.Reftext ?? node switch
                {
                    SectionNode s => s.Title,
                    DelimitedBlockNode d => d.Title,
                    _ => null,
                };
                if (text is not null) map.TryAdd(id, text);
            }
            foreach (var child in node.Children) Walk(child);
        }
        Walk(document);
        return map;
    }

    // ── Accessibility (tagged PDF) ──────────────────────────────────────

    private bool _docTitleTagged;
    private int _lastHeadingTag;
    private readonly List<string> _warnings = [];

    /// <summary>
    /// Warnings from the last render, such as images without alternative text in accessible
    /// (<see cref="PdfRenderOptions.Accessibility"/>) output.
    /// </summary>
    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>
    /// The heading tag for a section level: H1 for the first level below the document title (H2 when
    /// the title is itself the H1), never more than one level deeper than the previous heading.
    /// </summary>
    private string HeadingTag(int level)
    {
        int n = Math.Max(1, Math.Min(6, level + (_docTitleTagged ? 1 : 0)));
        n = Math.Min(n, _lastHeadingTag + 1);
        _lastHeadingTag = n;
        return "H" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The structure type of a delimited block (verbatim blocks hold a Code element).</summary>
    private static string BlockTag(DelimitedBlockNode block) => block.BlockKind switch
    {
        DelimitedBlockKind.Quote or DelimitedBlockKind.Verse => "BlockQuote",
        DelimitedBlockKind.Listing or DelimitedBlockKind.Literal or DelimitedBlockKind.Source => "P",
        _ => "Div",
    };

    /// <summary>
    /// Accessible output: every face still on a standard PDF font (all of them without theme fonts)
    /// gets the bundled asciidoctor-pdf default theme font, as PDF/UA forbids non-embedded fonts.
    /// </summary>
    private void RegisterBundledFonts(PdfWriter writer)
    {
        const string prefix = "AdocNet.Converters.Pdf.Resources.";
        string Load(string current, string standardKey, string file) =>
            current == standardKey ? TryLoadEmbeddedFont(writer, prefix + file, standardKey) ?? current : current;
        _fontRegular = Load(_fontRegular, "F1", "notoserif-regular-latin.ttf");
        _fontBold = Load(_fontBold, "F2", "notoserif-bold-latin.ttf");
        _fontItalic = Load(_fontItalic, "F3", "notoserif-italic-latin.ttf");
        _fontMono = Load(_fontMono, "F4", "mplus1mn-regular-ascii-conums.ttf");
        _fontMonoBold = Load(_fontMonoBold, "F5", "mplus1mn-bold-ascii.ttf");
        _fontMonoItalic = Load(_fontMonoItalic, "F6", "mplus1mn-italic-ascii.ttf");
        _fontMonoBoldItalic = Load(_fontMonoBoldItalic, "F7", "mplus1mn-bolditalic-ascii.ttf");
        _hasTrueTypeBodyFont |= _fontRegular != "F1";
    }

    /// <summary>Replaces each tab with spaces up to the next tab stop, column by column on each line.</summary>
    internal static string ExpandTabs(string text, int tabSize)
    {
        if (text.IndexOf('\t') < 0) return text;
        var sb = new System.Text.StringBuilder(text.Length + 16);
        int column = 0;
        foreach (char c in text)
        {
            if (c == '\t')
            {
                int spaces = tabSize - column % tabSize;
                sb.Append(' ', spaces);
                column += spaces;
            }
            else
            {
                sb.Append(c);
                column = c == '\n' ? 0 : column + 1;
            }
        }
        return sb.ToString();
    }

    private void RenderSection(PdfWriter w, SectionNode section, int indentLevel, FootnoteState footnotes)
    {
        if (!_prawnMetrics)
            w.MoveCursor(_sectionSpacing);
        w.EnsurePage();

        // Per-level leading and margin-bottom calibrated against asciidoctor-pdf:
        // heading uses tight leading (font_size × 1.0, matching theme heading.line_height=1).
        // Per-level margin-bottom is set so total advance (leading + margin_bottom)
        // matches REF baseline-to-baseline (29.20pt for h1 22pt, 27.98pt for h2 18pt).
        float headingFactor = _headingLeading > 0 && _h2FontSize > 0
            ? _headingLeading / _h2FontSize : 1.0f;
        var (fontSize, leading, marginBottom, color) = section.Level switch
        {
            1 => (_h2FontSize, _h2FontSize * headingFactor, _h2MarginBottom, _h2Color),
            2 => (_h3FontSize, _h3FontSize * headingFactor, _h3MarginBottom, _h3Color),
            3 => (_h4FontSize, _h4FontSize * headingFactor, _h4MarginBottom, _h4Color),
            _ => (_h5FontSize, _h5FontSize * headingFactor, _h5MarginBottom, _h5Color),
        };

        // Build section number prefix (e.g. "1. ", "1.2. ")
        string? secNumPrefix = null;
        var numbering = section.SectnumsEnabled ?? _sectnumsEnabled;
        if (numbering && !section.IsDiscrete && section.Level >= 1 && section.Level <= _sectnumMaxLevel)
        {
            int idx = section.Level - 1;
            _sectionCounters[idx]++;
            for (int i = idx + 1; i < _sectionCounters.Length; i++)
                _sectionCounters[i] = 0;

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i <= idx; i++)
            {
                sb.Append(_sectionCounters[i]);
                sb.Append('.');
            }
            sb.Append(' ');
            secNumPrefix = sb.ToString();
        }

        // Register as outline entry and named destination for bookmarks/cross-refs.
        // Include section number prefix in outline title when sectnums is enabled.
        string outlineTitle = secNumPrefix is not null ? $"{secNumPrefix}{section.Title}" : section.Title;

        // Track section title for header/footer {section-title} placeholder.
        // Include the section number prefix when sectnums is enabled.
        // SetSectionTitleForPage only takes effect on the FIRST section per page;
        // subsequent sections on the same page don't override (matches Asciidoctor).
        // The legacy layout tracks level-1 sections only; themed (Prawn) output tracks
        // every level, as asciidoctor-pdf does.
        void RegisterHeading()
        {
            // asciidoctor-pdf lists sections up to outlinelevels (default toclevels, 2) in the outline.
            if (!_prawnMetrics || section.Level <= _outlineLevels)
                w.AddOutlineEntry(outlineTitle, section.Level, section.Id);
            else if (section.Id is not null)
                w.AddNamedDestination(section.Id);
            if (_prawnMetrics ? section.Level <= 2 : section.Level == 1)
                w.SetSectionTitleForPage(outlineTitle);
        }
        // Render section title with heading font, per-level color
        if (color is { } hc) w.SetFillColor(hc.R, hc.G, hc.B);
        var headingFont = HeadingFont(section.Level);
        var segments = BuildInlineSegments(section.TitleInlines, section.Title, headingFont, fontSize, footnotes);
        if (secNumPrefix is not null)
            segments.Insert(0, new TextSegment(secNumPrefix, headingFont, fontSize));

        // The themed path registers after its keep-with-next page break so the outline,
        // cross-reference destination and running section title land on the heading's page.
        // The legacy path keeps a wrapped heading's lines on one page, then registers.
        if (!_prawnMetrics)
        {
            int headingLines = w.WrapSegments(w.ExpandSegmentsForFallback(segments), w.ContentWidth).Count;
            if (headingLines > 1) w.EnsureSpaceForLine(headingLines * leading);
            RegisterHeading();
        }
        var headingTag = w.BeginTag(HeadingTag(section.Level));
        if (_prawnMetrics)
        {
            WritePrawnHeading(w, segments, fontSize, section.Level, RegisterHeading);
        }
        else
        {
            w.WriteWrappedSegments(segments, leading);
            w.MoveCursor(marginBottom);
        }
        w.EndTag(headingTag);
        if (color is not null) RestoreBodyFill(w);

        foreach (var child in section.Children)
            RenderBlock(w, child, indentLevel, footnotes);
    }

    private void RenderTitle(PdfWriter w, string? title)
    {
        if (title is null) return;
        w.EnsurePage();
        w.Tag("P", () => w.WriteWrappedText(title, _fontBold, _smallFontSize, _codeLeading));
    }

    private void RenderParagraph(PdfWriter w, ParagraphNode paragraph, int indentLevel, FootnoteState footnotes)
    {
        if (_paragraphSpacingBefore > 0)
            w.MoveCursor(_paragraphSpacingBefore);
        w.EnsurePage();
        w.EnsureSpaceForLine(_bodyLeading);

        // Body color is set globally at start of document; no per-paragraph
        // override needed unless we change colors mid-paragraph.
        // Under %hardbreaks every line break of the text is hard, also in an AST built without
        // HardBreakInlineNodes; the writer starts a new line at each.
        _keepHardBreaks = paragraph.HasHardbreaks;
        var segments = BuildInlineSegments(paragraph.Inlines, paragraph.HasHardbreaks ? paragraph.Text.Replace('\n', ' ') : paragraph.Text, _fontRegular, _bodyFontSize, footnotes);
        _keepHardBreaks = false;
        w.WriteWrappedSegments(segments, _bodyLeading);
        w.MoveCursor(_paragraphSpacingAfter);
    }

    private bool _keepHardBreaks;

    private void RenderList(PdfWriter w, ListNode list, int indentLevel, FootnoteState footnotes)
    {
        // Indent nested lists from their parent (additive to current indent)
        float savedIndent = indentLevel > 0
            ? w.PushIndent(w.MarginLeftValue - w.MarginLeftBase + ListIndent)
            : -1;

        int itemNumber = 1;
        foreach (var child in list.Children)
        {
            if (child is ListItemNode item)
            {
                w.EnsurePage();
                // Reserve space for the line we're about to draw — prevents the line
                // from rendering with descender intruding into the footer area
                // (or the line clipping below the page bottom margin).
                w.EnsureSpaceForLine(_bodyLeading);
                var listItem = w.BeginTag("LI");
                PdfWriter.StructElem itemBody;

                // Bullet or number prefix
                // Standard PDF fonts lack the bullet glyph; use it only when a TrueType body font is embedded.
                // Asciidoctor-pdf uses different bullets per nesting level:
                // level 0: filled disc (•), level 1: hollow circle (◦), level 2+: filled square (▪)
                string prefix;
                if (list.ListKind == ListKind.Unordered)
                {
                    if (_hasTrueTypeBodyFont)
                    {
                        // Checklist items: use Unicode ballot boxes (matches asciidoctor-pdf
                        // exactly — same characters in NotoSerif).
                        if (item.Checked == true)
                            prefix = "\u2611 "; // ☑ ballot box with check
                        else if (item.Checked == false)
                            prefix = "\u2610 "; // ☐ ballot box
                        else
                            prefix = indentLevel switch
                            {
                                0 => "\u2022 ",  // • filled disc
                                1 => "\u25E6 ",  // ◦ hollow circle (white bullet)
                                _ => "\u25AA ",  // ▪ filled small square
                            };
                    }
                    else
                    {
                        prefix = item.Checked == true ? "[x] "
                              : item.Checked == false ? "[ ] "
                              : "- ";
                    }
                }
                else
                {
                    prefix = $"{itemNumber}. ";
                }

                var segments = BuildInlineSegments(item.Inlines, item.Text, _fontRegular, _bodyFontSize, footnotes);
                if (_prawnMetrics)
                {
                    // asciidoctor-pdf: item text indented by list.indent; the marker sits to the
                    // left of the text, separated by the width of an "x".
                    float itemIndent = w.PushIndent(w.MarginLeftValue - w.MarginLeftBase + _listIndent);
                    var marker = prefix.TrimEnd();
                    // + 0.5: asciidoctor-pdf's character-spacing correction for the marker.
                    float markerX = w.MarginLeftValue + 0.5f - w.MeasureText(marker, _fontRegular, _bodyFontSize)
                        - w.MeasureText("x", _fontRegular, _bodyFontSize);
                    w.EnsurePage();
                    w.Tag("Lbl", () => w.WriteText(marker, _fontRegular, _bodyFontSize, markerX, w.CursorY));
                    itemBody = w.BeginTag("LBody");
                    w.WriteWrappedSegments(segments, _bodyLeading);
                    w.PopIndent(itemIndent);
                }
                else
                {
                    if (segments.Count > 0)
                    {
                        segments.Insert(0, new TextSegment(prefix, _fontRegular, _bodyFontSize));
                    }

                    itemBody = w.BeginTag("LBody");
                    w.WriteWrappedSegments(segments, _bodyLeading);
                }
                // Asciidoctor-pdf adds vertical breathing room between list
                // items (matches its block.margin_bottom = vertical_rhythm).
                // Without this each bullet runs straight into the next.
                w.MoveCursor(_paragraphSpacingAfter / 2);

                // Render child blocks (list continuation: code blocks, paragraphs, etc.)
                // and nested lists with additional indentation
                foreach (var nested in item.Children)
                {
                    if (nested is ListNode nestedList)
                    {
                        w.Tag("L", () => RenderList(w, nestedList, indentLevel + 1, footnotes));
                    }
                    else
                    {
                        // Asciidoctor-pdf adds extra breathing room above continuation
                        // delimited blocks (code/listing/example) within list items —
                        // the visible gap is about half a vertical_rhythm wider than
                        // a plain paragraph continuation. Match the REF measurement.
                        if (nested is DelimitedBlockNode db &&
                            (db.BlockKind == DelimitedBlockKind.Listing
                             || db.BlockKind == DelimitedBlockKind.Source
                             || db.BlockKind == DelimitedBlockKind.Literal))
                        {
                            w.MoveCursor(_paragraphSpacingAfter / 2);
                        }
                        // Push indent so continuation blocks (code, paragraphs) render
                        // at the same indentation as their parent list item's text
                        float contSaved = w.PushIndent(w.MarginLeftValue - w.MarginLeftBase + ListIndent);
                        RenderBlock(w, nested, indentLevel + 1, footnotes);
                        w.PopIndent(contSaved);
                    }
                }
                w.EndTag(itemBody);
                w.EndTag(listItem);

                itemNumber++;
            }
        }
        if (savedIndent >= 0)
            w.PopIndent(savedIndent);
        // Last item already added paragraphSpacingAfter/2 inside the loop; add
        // the other half here so total trailing space matches asciidoctor-pdf
        // (a list ends with a tighter gap than a paragraph because list items
        // already self-space).
        w.MoveCursor(_paragraphSpacingAfter / 2);
    }

    /// <summary>
    /// A STEM block: the typeset formula centred (shrunk to the content width if wider), tagged as a
    /// Formula; without a STEM renderer, or when the formula cannot be typeset, its source as a
    /// literal block, as asciidoctor-pdf shows it without a math extension.
    /// </summary>
    private void RenderStemBlock(PdfWriter w, StemBlockNode stem, int indentLevel, FootnoteState footnotes)
    {
        if (_stemRenderer?.Render(stem.Content, stem.StemType, display: true) is not { } graphic)
        {
            var literal = new DelimitedBlockNode
            {
                BlockKind = DelimitedBlockKind.Literal,
                Content = stem.Content,
                Title = stem.Title,
                Source = stem.Source,
            };
            w.Tag(BlockTag(literal), () => RenderDelimitedBlock(w, literal, indentLevel, footnotes));
            return;
        }

        w.EnsurePage();
        if (stem.Title is not null)
            w.WriteWrappedText(stem.Title, _fontBold, _smallFontSize, _codeLeading);
        float width = (float)graphic.Width * _bodyFontSize, height = (float)graphic.Height * _bodyFontSize;
        float scale = Math.Min(1f, w.ContentWidth / width);
        width *= scale;
        height *= scale;
        if (w.CursorY - height < w.MarginBottomValue && w.PageHasContent)
        {
            w.FinishPage();
            w.StartPage();
        }
        var formula = w.BeginTag("Formula", alt: stem.Content);
        w.DrawingFigure = true;
        try
        {
            w.MoveCursor(height);
            var fill = _bodyColor ?? new PdfColor(0, 0, 0);
            w.DrawSvg(new SvgParser.SvgDocument((float)graphic.Width, (float)graphic.Height, width, height,
                    [new SvgParser.SvgShape(fill, graphic.PathData)]),
                w.MarginLeftValue + (w.ContentWidth - width) / 2, w.CursorY, width, height);
        }
        finally
        {
            w.DrawingFigure = false;
            w.EndTag(formula);
        }
        w.MoveCursor(_paragraphSpacingAfter);
    }

    private void RenderDelimitedBlock(PdfWriter w, DelimitedBlockNode block, int indentLevel, FootnoteState footnotes)
    {
        // Render optional title
        if (block.Title is not null)
        {
            w.EnsurePage();
            w.WriteWrappedText(block.Title, _fontBold, _smallFontSize, _codeLeading);
        }

        switch (block.BlockKind)
        {
            case DelimitedBlockKind.Literal:
            case DelimitedBlockKind.Listing:
            case DelimitedBlockKind.Source:
            case DelimitedBlockKind.Passthrough:
                RenderVerbatimBlock(w, block);
                break;

            case DelimitedBlockKind.Example:
            case DelimitedBlockKind.Quote:
            case DelimitedBlockKind.Verse:
            case DelimitedBlockKind.Sidebar:
                RenderStructuralBlock(w, block, indentLevel, footnotes);
                break;

            case DelimitedBlockKind.Open:
                foreach (var child in block.Children)
                    RenderBlock(w, child, indentLevel, footnotes);
                break;
        }
    }

    private static string KeepIndent(string text, ref bool lineStart)
    {
        var chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (lineStart && chars[i] == ' ') chars[i] = '\u00A0';
            else lineStart = chars[i] == '\n';
        }
        return new string(chars);
    }

    private void RenderVerbatimBlock(PdfWriter w, DelimitedBlockNode block) =>
        w.Tag("Code", () => RenderVerbatimBlockCore(w, block));

    private void RenderVerbatimBlockCore(PdfWriter w, DelimitedBlockNode block)
    {
        // A PDF has no tab stops: a raw tab drew as a narrow glyph and broke the column alignment.
        var content = ExpandTabs(block.Content ?? string.Empty, _tabSize);
        w.EnsurePage();

        LineMetrics code = default;
        if (_prawnMetrics)
        {
            code = MetricsFor(w, _fontMono, _codeFontSize, _codeLineHeight);
            w.CodeBlockPadding = _codePadding;
            // Begin* steps down by the padding; the first baseline lands padding + first offset below the top.
            w.SetCursor(NextBlockTop(w) - code.FirstOffset);
        }

        // Enable per-line background drawing (handles page breaks correctly)
        if (_codeBackground is { } bg)
        {
            if (_prawnMetrics)
                w.BeginCodeBlockBackground(bg, _codeFontSize, _codeLeading, _codeBorderColor, code.FirstOffset, code.Bottom);
            else
                w.BeginCodeBlockBackground(bg, _codeFontSize, _codeLeading, _codeBorderColor);
        }
        else if (_prawnMetrics)
        {
            w.MoveCursor(_codePadding);
        }

        // Asciidoctor-pdf doesn't print the language label inside the code
        // block — the syntax highlighter's color cues are the only visual
        // language hint. Emitting the label takes a line of vertical space
        // and adds visual noise that doesn't appear in the asciidoctor PDF.

        // Themed output: the code box is padded on the right too.
        float savedRightIndent = w.ContentRightIndent;
        if (_prawnMetrics) w.ContentRightIndent = savedRightIndent + _codePadding;

        // Render content: highlighted if supported, plain monospace otherwise
        var language = block.Language;
        if (language is null) _documentAttributes.TryGetValue("source-language", out language);
        if (_syntaxColors is not null && block.BlockKind == DelimitedBlockKind.Source
            && language is not null
            && Highlighting.SyntaxTokenizer.IsLanguageSupported(language))
        {
            RenderHighlightedVerbatim(w, content, language);
        }
        else
        {
            foreach (var line in content.Split('\n'))
                w.WriteWrappedVerbatimText(line, _fontMono, _codeFontSize, _codeLeading);
        }

        float lastCodeBaseline = w.CursorY + _codeLeading; // before End*, which steps down by the padding
        w.ContentRightIndent = savedRightIndent;
        w.EndCodeBlockBackground();
        if (_prawnMetrics)
        {
            SetNextBlockTop(w, lastCodeBaseline - code.Bottom - _codePadding - _paragraphSpacingAfter);
        }
        else
        {
            w.MoveCursor(_bodyLeading);
        }

        // Render callout list — asciidoctor-pdf renders the conum (callout
        // number) as a circled-number glyph (U+2460 ① for 1, U+2461 ② for 2,
        // etc.) in the codespan (mono) font with the codespan accent color
        // (#B12146). Numbers >20 fall back to "(N)".
        if (block.Callouts is { Count: > 0 })
        {
            int num = 1;
            foreach (var entry in block.Callouts)
            {
                if (entry.Text.Length == 0) continue; // a marker without an explanation
                w.EnsurePage();
                var conumGlyph = num <= 20
                    ? char.ConvertFromUtf32(0x245F + num) // U+2460 = ①, +1 each
                    : $"({num})";
                var conumColor = _codespanColor ?? new PdfColor(0.694f, 0.129f, 0.275f); // #B12146
                var segments = new List<TextSegment>
                {
                    new(conumGlyph, _fontMono, _bodyFontSize, Color: conumColor),
                    new(" " + entry.Text, _fontRegular, _bodyFontSize),
                };
                w.WriteWrappedSegments(segments, _bodyLeading, justify: false);
                num++;
            }
            w.MoveCursor(_paragraphSpacingAfter);
        }
    }

    private void RenderStructuralBlock(PdfWriter w, DelimitedBlockNode block, int indentLevel, FootnoteState footnotes)
    {
        w.EnsurePage();

        // Border line at the current left margin, text indented past it
        float borderX = w.MarginLeftValue;
        float indent = _admonitionBorderWidth + 6; // border width + gap
        float savedIndent = w.PushIndent(w.MarginLeftValue - w.MarginLeftBase + indent);

        float ascent = _bodyFontSize * 0.75f;
        float descent = _bodyFontSize * 0.25f;
        float lineTop = w.CursorY + ascent;
        w.SetStrokeColor(0.7f, 0.7f, 0.7f);

        // A verse, and a quote written as a paragraph, hold their text themselves.
        if (block is { Content: { Length: > 0 } text, Children.Count: 0 })
        {
            bool verse = block.BlockKind == DelimitedBlockKind.Verse;
            var inlines = block.Inlines.Count > 0 ? block.Inlines : new InlineNode[] { new TextInlineNode { Value = text } };
            if (verse)
            {
                // The spaces that open a verse line are its indentation: no-break spaces, which
                // the word wrap leaves alone.
                // ponytail: not inside a span, such as a bold run that goes over two lines.
                var kept = new InlineNode[inlines.Count];
                bool lineStart = true;
                for (int i = 0; i < kept.Length; i++)
                {
                    kept[i] = inlines[i] is TextInlineNode plain
                        ? new TextInlineNode { Value = KeepIndent(plain.Value, ref lineStart), Source = plain.Source }
                        : inlines[i];
                    if (inlines[i] is not TextInlineNode) lineStart = false;
                }
                inlines = kept;
            }
            RenderOwnText(new ParagraphNode { Text = text, Inlines = inlines, HasHardbreaks = verse });
        }

        foreach (var child in block.Children)
            RenderBlock(w, child, indentLevel + 1, footnotes);

        if (block.Attribution is { Length: > 0 } author)
        {
            RenderOwnText(new ParagraphNode
            {
                Text = "\u2014 " + author + (block.CitationSource is { Length: > 0 } work ? ", " + work : ""),
            });
        }

        // Not through RenderBlock, which would record it as a block of its own.
        void RenderOwnText(ParagraphNode paragraph) =>
            w.Tag("P", () => RenderParagraph(w, paragraph, indentLevel + 1, footnotes));

        // Cursor is _bodyLeading + ParagraphSpacing below the last text baseline.
        // Line bottom = last baseline - descent.
        float lineBottom = w.CursorY + _bodyLeading + _paragraphSpacingAfter - descent;
        w.DrawLine(borderX, lineTop, borderX, lineBottom, _admonitionBorderWidth);
        w.SetStrokeColor(0, 0, 0);

        w.PopIndent(savedIndent);
        w.MoveCursor(_paragraphSpacingAfter);
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    /// <summary>Extracts plain text from inline nodes or falls back to raw text.</summary>
    private string GetPlainText(IReadOnlyList<InlineNode> inlines, string fallback,
        FootnoteState? footnotes = null)
    {
        if (inlines.Count == 0) return fallback;

        var sb = new System.Text.StringBuilder();
        Append(inlines);
        return sb.ToString();

        void Append(IReadOnlyList<InlineNode> nodes)
        {
            foreach (var inline in nodes)
            {
                switch (inline)
                {
                    case TextInlineNode t: sb.Append(t.Value); break;
                    case StrongInlineNode s: Append(s.Children); break;
                    case EmphasisInlineNode e: Append(e.Children); break;
                    case MonospaceInlineNode m: Append(m.Children); break;
                    case HighlightInlineNode h: Append(h.Children); break;
                    case IndexTermNode term: sb.Append(string.Join(", ", term.Terms)); break;
                    case InterDocumentXrefNode other: sb.Append(InterDocumentText(other)); break;
                    case LinkInlineNode l: sb.Append(l.Url); break;
                    case InlineLinkMacroNode lm: sb.Append(lm.Label); break;
                    case InlineImageNode img: sb.Append(img.Alt); break;
                    case SuperscriptInlineNode sup: sb.Append(sup.Content); break;
                    case SubscriptInlineNode sub: sb.Append(sub.Content); break;
                    case PassthroughInlineNode pt: sb.Append(pt.Content); break;
                    case StemInlineNode st: sb.Append(st.Content); break;
                    case CrossReferenceInlineNode xref: sb.Append(XrefText(xref)); break;
                    case FootnoteInlineNode fn:
                        // When a footnote registry is supplied (table cells, #57), register
                        // the footnote and emit its [n] marker — matching paragraph rendering
                        // — instead of inlining the body text and dropping it from the list.
                        if (footnotes is not null)
                            sb.Append($"[{footnotes.Register(fn).Number}]");
                        else
                            sb.Append(fn.Text ?? string.Empty);
                        break;
                    case InlineMacroNode macro: sb.Append(macro.Content); break;
                }
            }
        }
    }

    /// <summary>
    /// Loads an embedded TTF resource and registers it as a PDF font.
    /// Returns the font reference name on success, or null if the resource is
    /// missing or fails to parse (caller's drawn-glyph fallback then kicks in).
    /// </summary>
    private static string? TryLoadEmbeddedFont(PdfWriter writer, string resourceName, string pdfRefName)
    {
        try
        {
            var asm = typeof(PdfRenderer).Assembly;
            using var stream = asm.GetManifestResourceStream(resourceName);
            if (stream is null) return null;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            var font = TrueTypeFont.Parse(ms.ToArray());
            return writer.RegisterEmbeddedFont(pdfRefName, font);
        }
        catch
        {
            return null;
        }
    }
}
