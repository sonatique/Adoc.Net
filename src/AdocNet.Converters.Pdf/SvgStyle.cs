using System.Text;

namespace AdocNet.Converters.Pdf;

/// <summary>
/// What a shape is filled or stroked with. A missing paint (null) is <c>none</c>. For a
/// <paramref name="Gradient"/>, the colour and the opacity are its average.
/// </summary>
internal sealed record SvgPaint(PdfColor Color, double Alpha = 1, SvgGradient? Gradient = null)
{
    /// <summary>The id in <c>url(#id)</c>, until the parser looks it up; then the paint to take when there is none.</summary>
    public string? Reference { get; init; }
    public SvgPaint? Fallback { get; init; }
}

/// <summary>
/// A gradient: linear with 4 coordinates (x1 y1 x2 y2), radial with 6 (focus, its radius 0, centre
/// and radius). They are fractions of the painted shape unless it is <paramref name="userSpace"/>.
/// </summary>
internal sealed class SvgGradient(double[] coordinates, List<(double Offset, PdfColor Color)> stops, SvgMatrix transform, bool userSpace)
{
    public readonly double[] Coordinates = coordinates;
    public readonly List<(double Offset, PdfColor Color)> Stops = stops;
    public readonly SvgMatrix Transform = transform;
    public readonly bool UserSpace = userSpace;
}

/// <summary>The kinds of font a drawing can ask for.</summary>
internal enum SvgFont { Sans, Serif, Monospace }

/// <summary>
/// The properties of an SVG element: what its parent hands down, changed by its attributes, by the
/// style sheet and by its <c>style</c> attribute, in this order. Unknown properties and values that
/// cannot be read change nothing.
/// </summary>
internal sealed record SvgStyle
{
    internal static readonly SvgPaint Black = new(new PdfColor(0, 0, 0));

    // Handed down to the children.
    public SvgPaint? Fill = Black;
    public SvgPaint? Stroke;
    public PdfColor Color = Black.Color;
    public double FillOpacity = 1, StrokeOpacity = 1;
    public bool EvenOdd, StrokeFirst;
    public double StrokeWidth = 1, MiterLimit = 4, DashOffset;
    public int LineCap, LineJoin; // as PDF numbers them
    public IReadOnlyList<double> Dashes = [];
    public bool Visible = true;
    public SvgFont Font;
    public double FontSize = 16, LetterSpacing;
    public bool Bold, Italic, KeepSpace;
    /// <summary>The part of a line of text that stands before its position: 0, a half or 1.</summary>
    public double Anchor;
    /// <summary>How far below its position the baseline of a text stands, in font sizes.</summary>
    public double BaselineDrop;

    public string? MarkerStart, MarkerMid, MarkerEnd;
    public bool ClipEvenOdd;
    private double _groupOpacity = 1;

    // The element's own.
    private double _opacity = 1;
    public bool Display = true, Overflow;
    public string? Transform, ClipPath;
    public SvgPaint? StopColor = Black;
    public double StopOpacity = 1;

    /// <summary>
    /// The opacity of the element and of every group around it.
    /// ponytail: applied to each shape, so shapes that overlap inside a transparent group show
    /// through each other; a PDF transparency group would be needed for that.
    /// </summary>
    internal double Opacity => _groupOpacity * _opacity;

    /// <summary>The style of a child before its own properties.</summary>
    internal SvgStyle ForChild() => this with { _groupOpacity = Opacity, _opacity = 1, Display = true, Overflow = false, Transform = null, ClipPath = null, StopColor = Black, StopOpacity = 1 };

    /// <summary>This style inside a drawn element: a marker has its properties from its own place in the file, but fades with its line.</summary>
    internal SvgStyle DrawnIn(SvgStyle element) => this with { _groupOpacity = element.Opacity };

    internal void Apply(string name, string value)
    {
        if (value == "inherit") return; // it starts with what its parent has
        switch (name)
        {
            case "fill": Fill = Paint(value, Fill); break;
            case "stroke": Stroke = Paint(value, Stroke); break;
            case "fill-opacity": FillOpacity = Fraction(value, FillOpacity); break;
            case "stroke-opacity": StrokeOpacity = Fraction(value, StrokeOpacity); break;
            case "opacity": _opacity = Fraction(value, _opacity); break;
            case "fill-rule": EvenOdd = value == "evenodd"; break;
            case "paint-order": StrokeFirst = value.StartsWith("stroke", StringComparison.Ordinal); break;
            case "stroke-width": StrokeWidth = Math.Max(0, Length(value, FontSize, 0, StrokeWidth)); break;
            case "stroke-miterlimit": MiterLimit = Math.Max(1, Length(value, FontSize, 0, MiterLimit)); break;
            case "stroke-dashoffset": DashOffset = Length(value, FontSize, 0, DashOffset); break;
            case "stroke-dasharray":
                var dashes = SvgPath.Numbers(value);
                // A pattern without length, or with a negative one, is a solid line.
                Dashes = dashes.Exists(d => d < 0) || dashes.TrueForAll(d => d == 0) ? [] : dashes.GetRange(0, Math.Min(dashes.Count, 64));
                break;
            case "stroke-linecap": LineCap = value switch { "round" => 1, "square" => 2, _ => 0 }; break;
            case "stroke-linejoin": LineJoin = value switch { "round" => 1, "bevel" => 2, _ => 0 }; break;
            case "visibility": Visible = value == "visible" || (value is not ("hidden" or "collapse") && Visible); break;
            case "display": Display = value != "none"; break;
            case "transform": Transform = value; break;
            case "overflow": Overflow = value is "visible" or "auto"; break;
            case "clip-path": ClipPath = Reference(value); break;
            case "clip-rule": ClipEvenOdd = value == "evenodd"; break;
            case "marker": MarkerStart = MarkerMid = MarkerEnd = Reference(value); break;
            case "marker-start": MarkerStart = Reference(value); break;
            case "marker-mid": MarkerMid = Reference(value); break;
            case "marker-end": MarkerEnd = Reference(value); break;
            case "stop-color": StopColor = Paint(value, StopColor); break;
            case "stop-opacity": StopOpacity = Fraction(value, StopOpacity); break;
            case "font-family": Font = Family(value); break;
            case "font-weight": Bold = IsBold(value); break;
            case "font-style": Italic = IsItalic(value); break;
            case "font" when FontParts(value, out var parts) is >= 0 and var size:
                (Bold, Italic) = (parts.Take(size).Any(IsBold), parts.Take(size).Any(IsItalic));
                Font = Family(string.Join(" ", parts.Skip(size + 1)));
                break;
            case "letter-spacing": LetterSpacing = Length(value, FontSize, 0); break;
            case "text-anchor": Anchor = value switch { "middle" => 0.5, "end" => 1, _ => 0 }; break;
            case "xml:space": KeepSpace = value == "preserve"; break;
            case "dominant-baseline" or "alignment-baseline":
                // Of the shape of Arial, whatever font is drawn: the drawing was made for one like it.
                BaselineDrop = value switch
                {
                    "middle" => 0.26,
                    "central" => 0.35,
                    "mathematical" => 0.45,
                    "hanging" => 0.72,
                    "text-before-edge" or "before-edge" or "text-top" => 0.91,
                    "text-after-edge" or "after-edge" or "text-bottom" or "ideographic" => -0.21,
                    _ => 0,
                };
                break;
        }
    }

    /// <summary>The properties the others depend on (<c>em</c>, <c>currentColor</c>): applied before them.</summary>
    internal void ApplyFirst(string name, string value, double parentFontSize)
    {
        if (name == "font-size") FontSize = Math.Max(0, Length(value, parentFontSize, parentFontSize, FontSize));
        else if (name == "font" && FontParts(value, out var parts) is >= 0 and var size) ApplyFirst("font-size", parts[size], parentFontSize);
        else if (name == "color") Color = Paint(value, null)?.Color ?? Color;
    }

    private static bool IsBold(string weight) => weight is "bold" or "bolder" || SvgPath.Numbers(weight).FirstOrDefault() >= 600;

    private static bool IsItalic(string style) => style == "italic" || style.StartsWith("oblique", StringComparison.Ordinal);

    /// <summary>The words of <c>font: bold 12px/1.2 Arial</c> and which of them is the size: the number that is no weight. −1 when there is none.</summary>
    private static int FontParts(string font, out string[] parts)
    {
        parts = font.Split([' '], StringSplitOptions.RemoveEmptyEntries);
        return Array.FindIndex(parts, p => p[0] is (>= '0' and <= '9') or '.' && (!char.IsDigit(p[p.Length - 1]) || p.IndexOf('/') > 0));
    }

    /// <summary>The kind of the first family in the list whose name tells.</summary>
    private static SvgFont Family(string families)
    {
        foreach (var family in families.ToLowerInvariant().Split(','))
        {
            bool Has(params string[] parts) => Array.Exists(parts, p => family.IndexOf(p, StringComparison.Ordinal) >= 0);
            if (Has("mono", "courier", "consol", "menlo", "typewriter", " code")) return SvgFont.Monospace;
            if (Has("sans", "arial", "helvetica", "verdana", "tahoma", "segoe", "system-ui")) return SvgFont.Sans;
            if (Has("serif", "times", "georgia", "garamond", "cambria", "palatino")) return SvgFont.Serif;
        }
        return SvgFont.Sans;
    }

    // ── Values ──────────────────────────────────────────────────────────

    /// <summary>A length in user units (96 to the inch); <paramref name="whole"/> is what 100% stands for.</summary>
    internal static double Length(string? text, double fontSize, double whole, double missing = 0)
    {
        int i = 0;
        if (text is null || !SvgPath.TryReadNumber(text, ref i, out double value)) return missing;
        int end = i;
        while (end < text.Length && (char.IsLetter(text[end]) || text[end] == '%')) end++;
        return value * text.Substring(i, end - i) switch
        {
            "pt" => 4 / 3.0,
            "pc" => 16,
            "mm" => 96 / 25.4,
            "cm" => 96 / 2.54,
            "in" => 96,
            "em" => fontSize,
            "ex" => fontSize / 2,
            "rem" => 16,
            "%" => whole / 100,
            _ => 1,
        };
    }

    private static double Fraction(string value, double current) => Math.Max(0, Math.Min(1, Length(value, 0, 1, current)));

    /// <summary>The id in <c>url(#id)</c>; null for a reference to another file, which is never read.</summary>
    private static string? Reference(string value)
    {
        int end = value.IndexOf(')');
        if (end < 0 || !value.StartsWith("url(", StringComparison.OrdinalIgnoreCase)) return null;
        string target = value.Substring(4, end - 4).Trim(' ', '"', '\'');
        return target.StartsWith("#", StringComparison.Ordinal) ? target.Substring(1) : null;
    }

    private SvgPaint? Paint(string value, SvgPaint? current)
    {
        if (value is "none" or "transparent") return null;
        if (value.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            string fallback = value.Substring(value.IndexOf(')') + 1).Trim();
            return new SvgPaint(Black.Color)
            {
                Reference = Reference(value) ?? "",
                Fallback = fallback.StartsWith("url(", StringComparison.OrdinalIgnoreCase) ? null : Paint(fallback, null),
            };
        }
        if (value.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) return new SvgPaint(Color);
        if (PdfThemeLoader.ParseColor(value) is { } color) return new SvgPaint(color);
        if (value.StartsWith("#", StringComparison.Ordinal))
        {
            // #rgb, #rgba and #rrggbbaa
            string hex = value.Length is 4 or 5 ? string.Concat(value.Skip(1).Select(c => new string(c, 2))) : value.Substring(1);
            if (hex.Length is not (6 or 8) || PdfThemeLoader.ParseColor(hex.Substring(0, 6)) is not { } rgb) return current;
            return hex.Length == 6 ? new SvgPaint(rgb)
                : PdfThemeLoader.ParseColor("0000" + hex.Substring(6)) is { } alpha ? new SvgPaint(rgb, alpha.B) : current;
        }
        if (value.StartsWith("rgb", StringComparison.OrdinalIgnoreCase))
        {
            var parts = value.Substring(value.IndexOf('(') + 1).Split([',', ' ', '/', ')'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) return current;
            float Part(int i) => (float)Math.Max(0, Math.Min(1, Length(parts[i], 0, 255) / 255));
            return new SvgPaint(new PdfColor(Part(0), Part(1), Part(2)), parts.Length > 3 ? Fraction(parts[3], 1) : 1);
        }
        // The CSS names; one it does not know is transparent.
        var named = System.Drawing.Color.FromName(value.Replace("grey", "gray"));
        return named.A != 0 ? new SvgPaint(new PdfColor(named.R / 255f, named.G / 255f, named.B / 255f)) : current;
    }
}

/// <summary>
/// A rule of an SVG style sheet with one simple selector: a type, classes and an id (<c>rect.a#b</c>).
/// ponytail: rules for descendants (<c>g .a</c>), states and media are left out.
/// </summary>
internal sealed record SvgCssRule(string? Type, string? Id, string[] Classes, List<KeyValuePair<string, string>> Declarations)
{
    /// <summary>Characters in its declarations: what applying it costs.</summary>
    internal readonly int Size = Declarations.Sum(d => d.Key.Length + d.Value.Length);

    /// <summary>Bounds the work of matching every element against every rule.</summary>
    private const int MaxRules = 1000;

    internal int Specificity => (Id is null ? 0 : 1_000_000) + Classes.Length * 1000 + (Type is null ? 0 : 1);

    /// <summary>Appends the rules of a style sheet.</summary>
    internal static void Read(string css, List<SvgCssRule> rules)
    {
        css = WithoutComments(css);
        int at = 0;
        while (rules.Count < MaxRules && css.IndexOf('{', at) is >= 0 and var open)
        {
            // What stands before the selector up to a semicolon is a statement: @import url(x);
            string selectors = css.Substring(at, open - at);
            selectors = selectors.Substring(selectors.LastIndexOf(';') + 1).Trim();
            int close = css.IndexOf('}', open);
            if (selectors.StartsWith("@", StringComparison.Ordinal))
            {
                int depth = 1;
                for (close = open + 1; close < css.Length; close++)
                    if (css[close] == '{') depth++;
                    else if (css[close] == '}' && --depth == 0) break;
                at = close + 1;
                if (at > css.Length) return;
                continue;
            }
            if (close < 0) return;
            var declarations = ReadDeclarations(css.Substring(open + 1, close - open - 1));
            foreach (var selector in selectors.Split(','))
                if (rules.Count < MaxRules && Parse(selector.Trim(), declarations) is { } rule) rules.Add(rule);
            at = close + 1;
        }
    }

    private static SvgCssRule? Parse(string selector, List<KeyValuePair<string, string>> declarations)
    {
        if (selector.Length == 0) return null;
        string? type = null, id = null;
        var classes = new List<string>();
        for (int i = 0; i < selector.Length;)
        {
            char kind = selector[i];
            int start = kind is '.' or '#' ? i + 1 : i, end = start;
            while (end < selector.Length && (char.IsLetterOrDigit(selector[end]) || selector[end] is '-' or '_')) end++;
            string name = selector.Substring(start, end - start);
            if (kind == '*' && i == 0) end = 1;
            else if (name.Length == 0) return null;
            else if (kind == '.') classes.Add(name);
            else if (kind == '#') id = name;
            else type = name;
            i = end;
        }
        return new SvgCssRule(type, id, classes.ToArray(), declarations);
    }

    /// <summary>The <c>name: value</c> pairs of a rule or a <c>style</c> attribute.</summary>
    internal static List<KeyValuePair<string, string>> ReadDeclarations(string text)
    {
        var result = new List<KeyValuePair<string, string>>();
        foreach (var declaration in text.Split(';'))
        {
            int colon = declaration.IndexOf(':');
            if (colon <= 0) continue;
            string value = declaration.Substring(colon + 1);
            int important = value.IndexOf("!important", StringComparison.OrdinalIgnoreCase);
            if (important >= 0) value = value.Substring(0, important);
            result.Add(new(declaration.Substring(0, colon).Trim().ToLowerInvariant(), value.Trim()));
        }
        return result;
    }

    private static string WithoutComments(string css)
    {
        var sb = new StringBuilder(css.Length);
        int at = 0;
        while (css.IndexOf("/*", at, StringComparison.Ordinal) is >= 0 and var open)
        {
            sb.Append(css, at, open - at);
            int close = css.IndexOf("*/", open + 2, StringComparison.Ordinal);
            if (close < 0) return sb.ToString();
            at = close + 2;
        }
        return sb.Append(css, at, css.Length - at).ToString();
    }
}
