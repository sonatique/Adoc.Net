using System.Text;
using System.Xml;

namespace AdocNet.Converters.Pdf;

/// <summary>
/// Reads an SVG file into a list of shapes to draw, in paint order, with their style and transform.
/// The file can come from anyone: nothing outside it is read, its document type is skipped, scripts
/// are ignored, and its depth, its elements and what they expand to are bounded.
/// </summary>
internal sealed class SvgParser
{
    private const int MaxDepth = 100;
    private const int MaxElements = 100_000;

    /// <summary>
    /// Parsed SVG document with viewBox dimensions and a list of shapes. The size keeps the
    /// proportions of the viewBox. <paramref name="Clip"/>: nothing is drawn outside the viewBox.
    /// </summary>
    internal readonly record struct SvgDocument(
        float ViewBoxWidth, float ViewBoxHeight,
        float Width, float Height,
        IReadOnlyList<SvgShape> Shapes, bool Clip = false);

    /// <summary>A shape: its SVG path data, where it goes in the viewBox (from 0,0) and how it is painted.</summary>
    internal sealed record SvgShape(SvgStyle Style, string PathData)
    {
        /// <summary>A plain filled path.</summary>
        internal SvgShape(PdfColor fill, string pathData) : this(new SvgStyle { Fill = new SvgPaint(fill) }, pathData) { }

        public SvgMatrix Transform { get; init; } = SvgMatrix.Identity;

        /// <summary>For a text element: its pieces. The path data is then empty.</summary>
        public IReadOnlyList<SvgText>? Text { get; init; }
    }

    /// <summary>
    /// Text in one style: at (<paramref name="X"/>, <paramref name="Y"/>), or where the text before
    /// it ended, moved by (<paramref name="Dx"/>, <paramref name="Dy"/>).
    /// </summary>
    internal sealed record SvgText(string Text, SvgStyle Style, double? X, double? Y, double Dx, double Dy);

    /// <summary>An element, or a piece of text (named <c>#text</c>).</summary>
    private sealed class Node(string name, Node? parent, string text = "")
    {
        public readonly string Name = name;
        public readonly Node? Parent = parent;
        public readonly string Text = text;
        public readonly int Depth = parent is null ? 0 : parent.Depth + 1;
        public readonly Dictionary<string, string> Attributes = [];
        public readonly List<Node> Children = [];
        public string[] Classes = [];

        /// <summary>Characters in its attributes or text: what drawing it once more costs.</summary>
        public int Size = text.Length;

        /// <summary>Its text counts, spaces between the elements included.</summary>
        public readonly bool HoldsText = name is "text" or "tspan" || (name == "a" && parent is { HoldsText: true });

        public string? this[string attribute] => Attributes.GetValueOrDefault(attribute);
    }

    private List<SvgCssRule> _rules = [];
    private readonly List<SvgShape> _shapes = [];
    private double _width, _height; // of the viewBox
    private long _budget;
    private long _matches = 100_000_000; // of a style rule and a class

    private SvgParser() { }

    /// <summary>
    /// Parses an SVG file's bytes into an <see cref="SvgDocument"/>; null when it is not one or has
    /// no size. A malformed file gives what came before the error.
    /// </summary>
    internal static SvgDocument? Parse(byte[] data) => new SvgParser().Read(DetectAndDecode(data));

    private SvgDocument? Read(string svg)
    {
        if (ReadTree(svg) is not { } root) return null;

        var viewBox = SvgPath.Numbers(root["viewBox"]);
        double width = Size(root["width"]), height = Size(root["height"]);
        double x = 0, y = 0;
        if (viewBox.Count >= 4) (x, y, _width, _height) = (viewBox[0], viewBox[1], viewBox[2], viewBox[3]);
        if (_width == 0) _width = width;
        if (_height == 0) _height = height;
        if (!(_width > 0) || !(_height > 0)) return null;

        // The drawing keeps the proportions of its view box: as large as fits in its size.
        double scale = Math.Min(Scale(root["width"], width, _width), Scale(root["height"], height, _height));
        if (double.IsPositiveInfinity(scale)) scale = 1;

        // What the elements themselves say always fits; the rest is for what is drawn more than once.
        _budget = 2L * svg.Length + 100L * MaxElements + 10_000_000;
        var style = StyleOf(root, new SvgStyle());
        foreach (var child in root.Children) Draw(child, style, SvgMatrix.Translate(-x, -y));
        return new SvgDocument((float)_width, (float)_height, (float)(_width * scale), (float)(_height * scale), _shapes, Clip: true);

        // ponytail: the number alone, whatever its unit; reading "10cm" as 378 would change the size of images in existing documents.
        static double Size(string? value) => Math.Max(0, SvgPath.Numbers(value).FirstOrDefault());
        // A percentage says nothing here, like a size that is not given.
        static double Scale(string? value, double size, double viewBoxSize) =>
            size > 0 && value?.IndexOf('%') < 0 ? size / viewBoxSize : double.PositiveInfinity;
    }

    // ── Reading ─────────────────────────────────────────────────────────

    /// <summary>The <c>svg</c> element with everything in it; null when the file has another root or none.</summary>
    private Node? ReadTree(string svg)
    {
        Node? root = null, current = null;
        int count = 0;
        // Without namespaces, a prefix that is not declared is no error; the document type is
        // skipped, so an entity it declares stays a reference that draws nothing.
        using var reader = new XmlTextReader(new StringReader(svg)) { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, Namespaces = false };
        try
        {
            while ((root is null || current is not null) && reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        string name = reader.Name.StartsWith("svg:", StringComparison.Ordinal) ? reader.Name.Substring(4) : reader.Name;
                        if (++count > MaxElements || (root is null && name != "svg")) return root;
                        var element = new Node(name, current);
                        if (!reader.IsEmptyElement) current = element;
                        while (reader.MoveToNextAttribute())
                        {
                            element.Attributes[reader.Name] = reader.Value.Trim();
                            element.Size += reader.Value.Length;
                        }
                        element.Classes = element["class"]?.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries) ?? [];
                        root ??= element;
                        if (element.Depth <= MaxDepth) element.Parent?.Children.Add(element);
                        break;
                    case XmlNodeType.EndElement:
                        current = current!.Parent;
                        break;
                    case XmlNodeType.Text or XmlNodeType.CDATA when current?.Name == "style":
                        SvgCssRule.Read(reader.Value, _rules);
                        break;
                    case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace when current is { HoldsText: true }:
                        if (++count > MaxElements) return root;
                        current.Children.Add(new Node("#text", current, reader.Value));
                        break;
                }
            }
        }
        catch (XmlException)
        {
            // What came before the error is drawn.
        }
        _rules = _rules.OrderBy(r => r.Specificity).ToList(); // the later one of two equals stays later
        return root;
    }

    private static string DetectAndDecode(byte[] data)
    {
        // A byte-order mark, else sniff: if every other byte is 0x00, likely UTF-16
        var encoding = data.Length < 4 ? Encoding.UTF8
            : data[0] == 0xFF && data[1] == 0xFE || data[1] == 0 && data[3] == 0 ? Encoding.Unicode
            : data[0] == 0xFE && data[1] == 0xFF || data[0] == 0 && data[2] == 0 ? Encoding.BigEndianUnicode
            : Encoding.UTF8;
        return encoding.GetString(data).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
    }

    // ── Style ───────────────────────────────────────────────────────────

    private SvgStyle StyleOf(Node node, SvgStyle parent)
    {
        var style = parent.ForChild();
        var properties = new List<KeyValuePair<string, string>>(node.Attributes);
        _matches -= (long)_rules.Count * (node.Classes.Length + 1);
        if (_matches > 0)
            foreach (var rule in _rules)
                if ((rule.Type is null || rule.Type == node.Name) && (rule.Id is null || rule.Id == node["id"])
                    && Array.TrueForAll(rule.Classes, c => Array.IndexOf(node.Classes, c) >= 0))
                    properties.AddRange(rule.Declarations);
        if (node["style"] is { } own) properties.AddRange(SvgCssRule.ReadDeclarations(own));

        foreach (var (name, value) in properties) style.ApplyFirst(name, value, parent.FontSize);
        foreach (var (name, value) in properties) style.Apply(name, value);
        return style;
    }

    /// <summary>Pays for drawing something; false when the drawing has become too large.</summary>
    private bool Spend(long cost) => (_budget -= cost) >= 0;

    // ── Drawing ─────────────────────────────────────────────────────────

    private void Draw(Node node, SvgStyle parent, SvgMatrix m)
    {
        if (!Spend(100 + node.Size)) return;
        var style = StyleOf(node, parent);
        if (!style.Display) return;
        m *= SvgMatrix.Parse(style.Transform);

        switch (node.Name)
        {
            case "g" or "a" or "switch":
                foreach (var child in node.Children) Draw(child, style, m);
                break;
            case "svg":
                m *= SvgMatrix.Translate(X(node, "x", style), Y(node, "y", style));
                m *= ViewBox(node, X(node, "width", style, _width), Y(node, "height", style, _height));
                foreach (var child in node.Children) Draw(child, style, m);
                break;
            case "text":
                var text = new List<SvgText>();
                _at = default;
                CollectText(node, style, text);
                TrimEnd(text);
                if (text.Count > 0) _shapes.Add(new SvgShape(style, "") { Transform = m, Text = text });
                break;
            default:
                if (PathData(node, style) is not { } data) break;
                if (node.Name == "line") style.Fill = null;
                if (style.Visible && (style.Fill is not null || style is { Stroke: not null, StrokeWidth: > 0 }))
                    _shapes.Add(new SvgShape(style, data) { Transform = m });
                break;
        }
    }

    // ── Text ────────────────────────────────────────────────────────────

    /// <summary>Where the next piece of text goes.</summary>
    private (double? X, double? Y, double Dx, double Dy) _at;

    // ponytail: the first number of x, y, dx and dy counts; positions for single letters, rotate and
    // textPath are not read.
    private void CollectText(Node node, SvgStyle style, List<SvgText> text)
    {
        var before = _at;
        int count = text.Count;
        if (node["x"] is not null) _at.X = X(node, "x", style);
        if (node["y"] is not null) _at.Y = Y(node, "y", style);
        if (node["dx"] is not null) _at.Dx = X(node, "dx", style);
        if (node["dy"] is not null) _at.Dy = Y(node, "dy", style);
        foreach (var child in node.Children)
        {
            if (!Spend(100 + child.Size)) return;
            if (child.Name == "#text")
            {
                if (_at.X is not null || _at.Y is not null) TrimEnd(text);
                string letters = Letters(child.Text, style.KeepSpace, text.Count == 0 || _at.X is not null || text[text.Count - 1].Text.EndsWith(" ", StringComparison.Ordinal));
                if (letters.Length == 0) continue;
                text.Add(new SvgText(letters, style, _at.X, _at.Y, _at.Dx, _at.Dy));
                _at = default;
            }
            else if (child.HoldsText && StyleOf(child, style) is { Display: true } childStyle) CollectText(child, childStyle, text);
        }
        if (text.Count == count) _at = before; // an empty piece moves nothing
    }

    /// <summary>Drops the space that ends a line.</summary>
    private static void TrimEnd(List<SvgText> text)
    {
        if (text.Count == 0 || text[text.Count - 1] is not { Style.KeepSpace: false } last) return;
        text[text.Count - 1] = last with { Text = last.Text.TrimEnd(' ') };
    }

    /// <summary>The letters of a text node: white space as one space each run, without control characters and halves of a pair.</summary>
    private static string Letters(string text, bool keepSpace, bool afterSpace)
    {
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is ' ' or '\t' or '\r' or '\n')
            {
                if (keepSpace || !afterSpace) sb.Append(' ');
                afterSpace = true;
                continue;
            }
            if (char.IsControl(c)) continue;
            afterSpace = false;
            if (char.IsSurrogatePair(text, i)) sb.Append(c).Append(text[++i]);
            else sb.Append(char.IsSurrogate(c) ? '\uFFFD' : c);
        }
        return sb.ToString();
    }

    // ── Geometry ────────────────────────────────────────────────────────

    private double X(Node node, string name, SvgStyle style, double missing = 0) => SvgStyle.Length(node[name], style.FontSize, _width, missing);

    private double Y(Node node, string name, SvgStyle style, double missing = 0) => SvgStyle.Length(node[name], style.FontSize, _height, missing);

    /// <summary>
    /// From an element's own view box to its place of this size: as large as fits, in the middle.
    /// ponytail: the default <c>preserveAspectRatio</c> and <c>none</c>; other alignments are read as the default.
    /// </summary>
    private static SvgMatrix ViewBox(Node node, double width, double height)
    {
        var box = SvgPath.Numbers(node["viewBox"]);
        if (box.Count < 4 || !(box[2] > 0) || !(box[3] > 0)) return SvgMatrix.Identity;
        double x = width / box[2], y = height / box[3];
        if (node["preserveAspectRatio"] != "none") x = y = Math.Min(x, y);
        return SvgMatrix.Translate((width - box[2] * x) / 2, (height - box[3] * y) / 2) * SvgMatrix.Scale(x, y) * SvgMatrix.Translate(-box[0], -box[1]);
    }

    /// <summary>The outline of a shape element as path data; null for any other element or a shape without size.</summary>
    private string? PathData(Node node, SvgStyle style)
    {
        static string N(double value) => SvgPath.Number(value);
        switch (node.Name)
        {
            case "path": return node["d"];
            case "polyline": return node["points"] is { } line ? $"M{line}" : null;
            case "polygon": return node["points"] is { } polygon ? $"M{polygon}Z" : null;
            case "line":
                return $"M{N(X(node, "x1", style))} {N(Y(node, "y1", style))}L{N(X(node, "x2", style))} {N(Y(node, "y2", style))}";
            case "rect":
            {
                double x = X(node, "x", style), y = Y(node, "y", style), w = X(node, "width", style), h = Y(node, "height", style);
                if (!(w > 0) || !(h > 0)) return null;
                double rx = X(node, "rx", style, -1), ry = Y(node, "ry", style, rx);
                if (rx < 0) rx = ry;
                if (!(rx > 0) || !(ry > 0)) return $"M{N(x)} {N(y)}H{N(x + w)}V{N(y + h)}H{N(x)}Z";
                rx = Math.Min(rx, w / 2);
                ry = Math.Min(ry, h / 2);
                string corner = $"A{N(rx)} {N(ry)} 0 0 1 ";
                return $"M{N(x + rx)} {N(y)}H{N(x + w - rx)}{corner}{N(x + w)} {N(y + ry)}V{N(y + h - ry)}{corner}{N(x + w - rx)} {N(y + h)}" +
                       $"H{N(x + rx)}{corner}{N(x)} {N(y + h - ry)}V{N(y + ry)}{corner}{N(x + rx)} {N(y)}Z";
            }
            case "circle" or "ellipse":
            {
                double x = X(node, "cx", style), y = Y(node, "cy", style);
                double diagonal = Math.Sqrt((_width * _width + _height * _height) / 2);
                double rx = node.Name == "ellipse" ? X(node, "rx", style, -1) : SvgStyle.Length(node["r"], style.FontSize, diagonal);
                double ry = node.Name == "ellipse" ? Y(node, "ry", style, rx) : rx;
                if (rx < 0) rx = ry;
                if (!(rx > 0) || !(ry > 0)) return null;
                string half = $"A{N(rx)} {N(ry)} 0 0 1 ";
                return $"M{N(x + rx)} {N(y)}{half}{N(x - rx)} {N(y)}{half}{N(x + rx)} {N(y)}Z";
            }
            default: return null;
        }
    }
}
