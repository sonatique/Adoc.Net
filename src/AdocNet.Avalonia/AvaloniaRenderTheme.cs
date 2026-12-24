using global::Avalonia.Media;
using AdocNet.Highlighting;
using AdocNet.Layout;

namespace AdocNet.Avalonia;

/// <summary>The colours of an admonition: its left bar, its background and its label (NOTE, TIP, …).</summary>
public readonly record struct AdmonitionPalette(Color Accent, Color Background, Color Label);

/// <summary>
/// Visual styling for <see cref="AvaloniaRenderer"/>: brushes, fonts and sizes.
/// Construct one, tweak the properties (e.g. for a dark theme or to match the
/// host application's palette), and assign it to
/// <see cref="AvaloniaRenderer.Theme"/>. Every renderer starts with its own
/// copy of the defaults, so mutating a renderer's theme never affects others.
/// </summary>
public sealed class AvaloniaRenderTheme
{
    /// <summary>Font family for monospace (code / literal) content.</summary>
    public FontFamily MonospaceFont { get; set; } = new("Cascadia Mono, Consolas, Courier New, monospace");

    /// <summary>Foreground brush for hyperlinks.</summary>
    public IBrush LinkBrush { get; set; } = new SolidColorBrush(Color.FromRgb(0, 102, 204));

    /// <summary>Background brush for code/listing blocks.</summary>
    public IBrush CodeBlockBackground { get; set; } = new SolidColorBrush(Color.FromRgb(245, 245, 245));

    /// <summary>Foreground brush for the language label above a source block.</summary>
    public IBrush CodeLanguageForeground { get; set; } = new SolidColorBrush(Color.FromRgb(136, 136, 136));

    /// <summary>
    /// Colours of the parts of a source block (keywords, strings, comments, …), in the languages
    /// <see cref="SyntaxTokenizer"/> knows. A kind missing here keeps the text's colour, and so
    /// does a block of more than 20,000 characters. Empty by default: code is not coloured.
    /// </summary>
    public IReadOnlyDictionary<TokenKind, IBrush> SyntaxBrushes { get; set; } = new Dictionary<TokenKind, IBrush>();

    /// <summary>Brush for table cell borders.</summary>
    public IBrush TableBorderBrush { get; set; } = new SolidColorBrush(Color.FromRgb(200, 200, 200));

    /// <summary>Background brush for table header cells.</summary>
    public IBrush TableHeaderBackground { get; set; } = new SolidColorBrush(Color.FromRgb(240, 240, 240));

    /// <summary>Brush for thematic-break (horizontal rule) lines.</summary>
    public IBrush ThematicBreakBrush { get; set; } = new SolidColorBrush(Color.FromRgb(200, 200, 200));

    /// <summary>Foreground brush for description-list terms.</summary>
    public IBrush DescriptionTermForeground { get; set; } = new SolidColorBrush(Color.FromRgb(60, 60, 60));

    /// <summary>Bar on the left of a quote or verse block.</summary>
    public IBrush QuoteBorderBrush { get; set; } = new SolidColorBrush(Color.FromRgb(200, 200, 200));

    /// <summary>Foreground of a quote's attribution line.</summary>
    public IBrush QuoteAttributionForeground { get; set; } = new SolidColorBrush(Color.FromRgb(110, 110, 110));

    /// <summary>Background of marked text (<c>#text#</c>).</summary>
    public IBrush HighlightBackground { get; set; } = new SolidColorBrush(Color.FromRgb(255, 240, 140));

    /// <summary>Foreground of marked text, readable on <see cref="HighlightBackground"/> in any theme.</summary>
    public IBrush HighlightForeground { get; set; } = new SolidColorBrush(Colors.Black);

    /// <summary>
    /// Drawn right behind each image, block and inline, with no padding: it shows only through
    /// transparent pixels. A host with a dark page sets a light one, so pictures drawn for paper
    /// (a diagram or a logo in black on a transparent ground) stay visible. Null (the default) draws none.
    /// </summary>
    public IBrush? ImageBackground { get; set; }

    /// <summary>
    /// The left bar, background and label colours of each admonition kind (NOTE, TIP, …).
    /// An admonition's text inherits the host's foreground, so a host with a dark page
    /// gives dark backgrounds here. A kind missing from the map uses its NOTE entry, or
    /// else the default NOTE colours.
    /// </summary>
    public IReadOnlyDictionary<AdmonitionKind, AdmonitionPalette> AdmonitionPalettes { get; set; } = LightAdmonitionPalettes;

    /// <summary>The default admonition colours, for a light page.</summary>
    public static IReadOnlyDictionary<AdmonitionKind, AdmonitionPalette> LightAdmonitionPalettes { get; } =
        new Dictionary<AdmonitionKind, AdmonitionPalette>
        {
            [AdmonitionKind.Note] = new(Color.FromRgb(70, 130, 180), Color.FromRgb(240, 248, 255), Color.FromRgb(50, 100, 150)),
            [AdmonitionKind.Tip] = new(Color.FromRgb(60, 150, 120), Color.FromRgb(240, 255, 245), Color.FromRgb(40, 120, 90)),
            [AdmonitionKind.Warning] = new(Color.FromRgb(210, 160, 50), Color.FromRgb(255, 252, 240), Color.FromRgb(180, 130, 30)),
            [AdmonitionKind.Important] = new(Color.FromRgb(210, 120, 50), Color.FromRgb(255, 248, 240), Color.FromRgb(180, 90, 30)),
            [AdmonitionKind.Caution] = new(Color.FromRgb(200, 60, 60), Color.FromRgb(255, 242, 242), Color.FromRgb(170, 40, 40)),
        }.AsReadOnly();

    /// <summary>The colours of <paramref name="kind"/>, from <see cref="AdmonitionPalettes"/>.</summary>
    public AdmonitionPalette AdmonitionPaletteFor(AdmonitionKind kind) =>
        AdmonitionPalettes.TryGetValue(kind, out var palette) ? palette
        : AdmonitionPalettes.TryGetValue(AdmonitionKind.Note, out var note) ? note
        : LightAdmonitionPalettes[AdmonitionKind.Note];

    /// <summary>Font size for the document title (the level-0 <c>= Title</c>).</summary>
    public double DocumentTitleFontSize { get; set; } = 28;

    /// <summary>
    /// Font sizes for heading levels 1..N (index 0 = level 1). Levels beyond
    /// the list fall back to <see cref="FallbackHeadingFontSize"/>.
    /// </summary>
    public IReadOnlyList<double> HeadingFontSizes { get; set; } = new double[] { 24, 20, 18, 16, 14 };

    /// <summary>Font size for heading levels beyond <see cref="HeadingFontSizes"/>.</summary>
    public double FallbackHeadingFontSize { get; set; } = 13;

    /// <summary>Returns the font size for the given 1-based heading level.</summary>
    public double HeadingFontSize(int level) =>
        level >= 1 && level <= HeadingFontSizes.Count ? HeadingFontSizes[level - 1] : FallbackHeadingFontSize;

    /// <summary>
    /// Font family for body text. Null (the default) inherits the host's font; on the pages of
    /// <see cref="PagedAvaloniaRenderer"/>, the platform's default font.
    /// </summary>
    public FontFamily? BodyFont { get; set; }

    /// <summary>
    /// Foreground brush for body text. Null (the default) inherits the host's foreground.
    /// Links, code labels, admonition labels and description terms keep their own brushes.
    /// </summary>
    public IBrush? BodyForeground { get; set; }

    /// <summary>
    /// Font family for the document title and section headings. Null (the default)
    /// uses the body font.
    /// </summary>
    public FontFamily? HeadingFont { get; set; }

    /// <summary>
    /// Foreground brushes for heading levels 1..N (index 0 = level 1); a null entry,
    /// or a level beyond the list, falls back to <see cref="FallbackHeadingForeground"/>.
    /// Empty by default.
    /// </summary>
    public IReadOnlyList<IBrush?> HeadingForegrounds { get; set; } = Array.Empty<IBrush?>();

    /// <summary>
    /// Foreground brush for the document title and for heading levels not covered by
    /// <see cref="HeadingForegrounds"/>. Null (the default) uses the body foreground.
    /// </summary>
    public IBrush? FallbackHeadingForeground { get; set; }

    /// <summary>
    /// Returns the foreground brush for the given 1-based heading level (0 = document
    /// title), or null to use the body foreground.
    /// </summary>
    public IBrush? HeadingForeground(int level) =>
        (level >= 1 && level <= HeadingForegrounds.Count ? HeadingForegrounds[level - 1] : null)
        ?? FallbackHeadingForeground;

    /// <summary>
    /// Foreground brush for table header cells. Null (the default) uses the body foreground.
    /// </summary>
    public IBrush? TableHeaderForeground { get; set; }

    /// <summary>
    /// Reference body font size used to size superscript/subscript runs (including
    /// footnote markers). Body text itself inherits its size from the host container
    /// (so the host stays in control); set this to match when the host uses a
    /// non-default body size, so super/subscript stay proportionally smaller.
    /// The pages of <see cref="PagedAvaloniaRenderer"/> set their body text to this size: their
    /// blocks are measured before the pages join the host, so they cannot inherit it.
    /// </summary>
    public double BodyFontSize { get; set; } = 14;

    /// <summary>
    /// Fraction of <see cref="BodyFontSize"/> used for superscript/subscript glyphs.
    /// </summary>
    public double SubSuperscriptFontScale { get; set; } = 0.7;

    /// <summary>Font size for superscript/subscript runs.</summary>
    public double SubSuperscriptFontSize => BodyFontSize * SubSuperscriptFontScale;
}

/// <summary>
/// Event data for <see cref="AvaloniaRenderer.LinkClicked"/>. Set
/// <see cref="Handled"/> to suppress the renderer's default behaviour of
/// opening the URL with the OS shell — e.g. to route <c>xref:</c> targets
/// internally or to sandbox external navigation.
/// </summary>
public sealed class LinkClickedEventArgs : EventArgs
{
    public LinkClickedEventArgs(string url) => Url = url;

    /// <summary>The link target (href) that was clicked.</summary>
    public string Url { get; }

    /// <summary>When set to true, the renderer does not open the URL itself.</summary>
    public bool Handled { get; set; }
}
