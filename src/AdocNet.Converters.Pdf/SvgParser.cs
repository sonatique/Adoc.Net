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
    /// <summary>Of elements inside each other, in the file and in the drawing, where <c>use</c> puts elements inside others.</summary>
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

        public SvgClip? Clip { get; init; }

        /// <summary>For a text element: its pieces. The path data is then empty.</summary>
        public IReadOnlyList<SvgText>? Text { get; init; }
    }

    /// <summary>
    /// The shapes in which something is drawn, inside of <paramref name="outer"/>.
    /// ponytail: one path in PDF, so where two of them run in opposite directions and overlap is a hole.
    /// </summary>
    internal sealed class SvgClip(IReadOnlyList<SvgShape> shapes, SvgClip? outer)
    {
        public readonly IReadOnlyList<SvgShape> Shapes = shapes;
        public readonly SvgClip? Outer = outer;
        /// <summary>Characters in its paths and in those around it: what setting it once more costs.</summary>
        public readonly long Size = shapes.Sum(s => 100L + s.PathData.Length) + (outer?.Size ?? 0);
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
    private readonly Dictionary<string, Node> _ids = [];
    private readonly Dictionary<string, SvgPaint?> _gradients = [];
    private readonly Dictionary<Node, SvgStyle> _markerStyles = [];
    private readonly HashSet<Node> _using = [];
    private List<SvgShape> _shapes = [];
    private int _depth;
    private bool _inClipPath;
    private double _width, _height; // of the viewBox
    private long _budget;
    private long _matches = 50_000_000; // of a style rule and a class, and characters of the rules that apply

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
        if (!(_width > 1e-6) || !(_height > 1e-6)) return null; // too small to divide by

        // The drawing keeps the proportions of its view box: as large as fits in its size.
        double scale = Math.Min(Scale(root["width"], width, _width), Scale(root["height"], height, _height));
        if (double.IsPositiveInfinity(scale)) scale = 1;

        // What the elements themselves say always fits; the rest is for what is drawn more than once.
        _budget = 2L * svg.Length + 100L * MaxElements + 10_000_000;
        var style = StyleOf(root, new SvgStyle());
        foreach (var child in root.Children) Draw(child, style, SvgMatrix.Translate(-x, -y), null);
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
                        if (element.Depth > MaxDepth) break;
                        element.Parent?.Children.Add(element);
                        if (element["id"] is { } id && !_ids.ContainsKey(id)) _ids[id] = element;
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

    /// <summary>
    /// True when the XML declaration names ISO-8859-1, or Windows-1252, which differs from it in
    /// quotation marks and dashes and is not on every platform.
    /// </summary>
    private static bool DeclaresSingleByte(byte[] data)
    {
        string start = Encoding.ASCII.GetString(data, 0, Math.Min(data.Length, 200)).ToLowerInvariant();
        int end = start.IndexOf("?>", StringComparison.Ordinal);
        return end > 0 && (start.IndexOf("iso-8859-1\"", 0, end, StringComparison.Ordinal) > 0 || start.IndexOf("iso-8859-1'", 0, end, StringComparison.Ordinal) > 0
            || start.IndexOf("windows-1252", 0, end, StringComparison.Ordinal) > 0);
    }

    private static string DetectAndDecode(byte[] data)
    {
        // A byte-order mark, else sniff: if every other byte is 0x00, likely UTF-16
        var encoding = data.Length < 4 ? Encoding.UTF8
            : data[0] == 0xFF && data[1] == 0xFE || data[1] == 0 && data[3] == 0 ? Encoding.Unicode
            : data[0] == 0xFE && data[1] == 0xFF || data[0] == 0 && data[2] == 0 ? Encoding.BigEndianUnicode
            : DeclaresSingleByte(data) ? Encoding.GetEncoding(28591)
            : Encoding.UTF8;
        return encoding.GetString(data).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
    }

    // ── Style ───────────────────────────────────────────────────────────

    private SvgStyle StyleOf(Node node, SvgStyle parent)
    {
        var style = parent.ForChild();
        var properties = new List<KeyValuePair<string, string>>(node.Attributes);
        foreach (var rule in _rules)
        {
            if ((_matches -= 1 + (long)rule.Classes.Length * node.Classes.Length) < 0) break;
            if ((rule.Type is not null && rule.Type != node.Name) || (rule.Id is not null && rule.Id != node["id"])
                || !Array.TrueForAll(rule.Classes, c => Array.IndexOf(node.Classes, c) >= 0)) continue;
            properties.AddRange(rule.Declarations);
            _matches -= rule.Size;
        }
        if (node["style"] is { } own) properties.AddRange(SvgCssRule.ReadDeclarations(own));

        foreach (var (name, value) in properties) style.ApplyFirst(name, value, parent.FontSize);
        foreach (var (name, value) in properties) style.Apply(name, value);
        return style;
    }

    /// <summary>Pays for drawing something; false when the drawing has become too large.</summary>
    private bool Spend(long cost) => (_budget -= cost) >= 0;

    // ── References ──────────────────────────────────────────────────────

    private Node? Find(string? id) => id is not null && _ids.TryGetValue(id, out var node) ? node : null;

    /// <summary>The element that <c>href</c> names in this file; other files are never read.</summary>
    private Node? Referenced(Node node) =>
        (node["href"] ?? node["xlink:href"]) is { Length: > 1 } href && href[0] == '#' ? Find(href.Substring(1)) : null;

    /// <summary>The paint itself, or what its reference stands for.</summary>
    private SvgPaint? Resolve(SvgPaint? paint) => paint?.Reference is { } id ? Gradient(id) ?? paint.Fallback : paint;

    /// <summary>
    /// A gradient as paint. ponytail: its opacity is the average of its stops, because PDF needs a
    /// soft mask for one that changes; and it goes on in its last colours (<c>spreadMethod="pad"</c>).
    /// </summary>
    private SvgPaint? Gradient(string id)
    {
        if (_gradients.TryGetValue(id, out var known)) return known;
        _gradients[id] = null;

        // What the gradient lacks comes from the one it names.
        var chain = new List<Node>();
        for (var node = Find(id); node is { Name: "linearGradient" or "radialGradient" } && chain.Count < 8; node = Referenced(node)) chain.Add(node);
        if (!Spend(chain.Sum(n => 100L + n.Size + n.Children.Count))) return null;
        string? Attribute(string name) => chain.Select(n => n[name]).FirstOrDefault(v => v is not null);

        var stops = new List<(double Offset, PdfColor Color)>();
        double alpha = 0;
        foreach (var stop in chain.Select(n => n.Children.FindAll(c => c.Name == "stop")).FirstOrDefault(s => s.Count > 0) ?? [])
        {
            if (stops.Count == 256 || !Spend(100 + stop.Size)) break;
            var style = StyleOf(stop, new SvgStyle());
            double offset = Math.Min(1, SvgStyle.Length(stop["offset"], 0, 1));
            stops.Add((Math.Max(stops.Count == 0 ? 0 : stops[stops.Count - 1].Offset, offset), (style.StopColor ?? SvgStyle.Black).Color));
            alpha += style.StopOpacity * (style.StopColor?.Alpha ?? 0);
        }
        if (stops.Count == 0) return null;
        alpha /= stops.Count;

        bool userSpace = Attribute("gradientUnits") == "userSpaceOnUse";
        double At(string name, double whole, double missing) => SvgStyle.Length(Attribute(name), 16, userSpace ? whole : 1, missing * (userSpace ? whole : 1));
        double[] coordinates;
        if (chain[0].Name == "linearGradient")
            coordinates = [At("x1", _width, 0), At("y1", _height, 0), At("x2", _width, 1), At("y2", _height, 0)];
        else
        {
            double x = At("cx", _width, 0.5), y = At("cy", _height, 0.5), r = At("r", Math.Sqrt((_width * _width + _height * _height) / 2), 0.5);
            double fx = Attribute("fx") is null ? x : At("fx", _width, 0), fy = Attribute("fy") is null ? y : At("fy", _height, 0);
            // A focus outside the circle moves to its edge.
            double distance = Math.Sqrt((fx - x) * (fx - x) + (fy - y) * (fy - y)), inside = distance > 0.99 * r ? 0.99 * r / distance : 1;
            coordinates = r > 0 ? [x + (fx - x) * inside, y + (fy - y) * inside, 0, x, y, r] : [x, y, x, y];
        }
        if (stops.Count == 1 || (coordinates.Length == 4 && coordinates[0] == coordinates[2] && coordinates[1] == coordinates[3]))
            return _gradients[id] = new SvgPaint(stops[stops.Count - 1].Color, alpha);

        var average = new PdfColor(stops.Average(s => s.Color.R), stops.Average(s => s.Color.G), stops.Average(s => s.Color.B));
        return _gradients[id] = new SvgPaint(average, alpha, new SvgGradient(coordinates, stops, SvgMatrix.Parse(Attribute("gradientTransform")), userSpace));
    }

    /// <summary>What a clip path leaves of an element with this outline; <paramref name="clip"/> itself when there is no such clip path.</summary>
    private SvgClip? ClipTo(string? id, string? outline, SvgMatrix m, SvgClip? clip)
    {
        if (_inClipPath || Find(id) is not { Name: "clipPath" } node || !Spend(100 + node.Size)) return clip;
        if (node["clipPathUnits"] == "objectBoundingBox")
        {
            // ponytail: the box of a shape only; a group or a text is not cut.
            if (outline is null) return clip;
            var box = SvgPath.Bounds(SvgPath.Parse(outline));
            m *= SvgMatrix.Translate(box.X, box.Y) * SvgMatrix.Scale(box.Width, box.Height);
        }
        var shapes = _shapes;
        _shapes = [];
        _inClipPath = true;
        var style = StyleOf(node, new SvgStyle());
        foreach (var child in node.Children) Draw(child, style, m * SvgMatrix.Parse(style.Transform), null);
        _inClipPath = false;
        (shapes, _shapes) = (_shapes, shapes);
        // ponytail: letters cannot be a clip path here; everything is shown then.
        return shapes.Exists(s => s.Text is not null) ? clip : new SvgClip(shapes, clip);
    }

    // ── Drawing ─────────────────────────────────────────────────────────

    private void Draw(Node node, SvgStyle parent, SvgMatrix m, SvgClip? clip)
    {
        if (_depth >= MaxDepth || !Spend(100 + node.Size)) return;
        _depth++;
        DrawElement(node, StyleOf(node, parent), m, clip);
        _depth--;
    }

    private void DrawElement(Node node, SvgStyle style, SvgMatrix m, SvgClip? clip)
    {
        if (!style.Display) return;
        m *= SvgMatrix.Parse(style.Transform);
        string? data = PathData(node, style);
        clip = ClipTo(style.ClipPath, data, m, clip);

        switch (node.Name)
        {
            case "g" or "a":
                foreach (var child in node.Children) Draw(child, style, m, clip);
                break;
            case "switch":
                // The first language is taken; HTML inside a drawing has a text beside it for readers that cannot show it.
                if (node.Children.Find(c => c.Name != "foreignObject") is { } choice) Draw(choice, style, m, clip);
                break;
            case "svg":
                m *= SvgMatrix.Translate(X(node, "x", style), Y(node, "y", style));
                DrawViewport(node, style, m, X(node, "width", style, _width), Y(node, "height", style, _height), clip);
                break;
            case "use":
                if (Referenced(node) is not { } used || !_using.Add(used)) break;
                m *= SvgMatrix.Translate(X(node, "x", style), Y(node, "y", style));
                if (used.Name is "symbol" or "svg")
                {
                    var own = StyleOf(used, style);
                    // The size of the use, else that of what it uses.
                    double Side(string name, double whole) => SvgStyle.Length(node[name] ?? used[name], style.FontSize, whole, whole);
                    if (own.Display && Spend(100 + used.Size)) DrawViewport(used, own, m, Side("width", _width), Side("height", _height), clip);
                }
                else Draw(used, style, m, clip);
                _using.Remove(used);
                break;
            case "text":
                var text = new List<SvgText>();
                _at = default;
                CollectText(node, style, text);
                TrimEnd(text);
                if (text.Count > 0) Add(new SvgShape(style, "") { Transform = m, Text = text, Clip = clip });
                break;
            default:
                if (data is null) break;
                (style.Fill, style.Stroke) = (node.Name == "line" ? null : Resolve(style.Fill), Resolve(style.Stroke));
                if (style.Visible && (_inClipPath || style.Fill is not null || style is { Stroke: not null, StrokeWidth: > 0 }))
                    Add(new SvgShape(style, data) { Transform = m, Clip = clip });
                if (node.Name is "path" or "line" or "polyline" or "polygon" && (style.MarkerStart ?? style.MarkerMid ?? style.MarkerEnd) is not null)
                    DrawMarkers(SvgPath.Corners(SvgPath.Parse(data)), style, m, clip);
                break;
        }
    }

    private void Add(SvgShape shape)
    {
        // Shapes in the same clip path set it once.
        var before = _shapes.Count == 0 ? null : _shapes[_shapes.Count - 1].Clip;
        if (shape.Clip is null || ReferenceEquals(shape.Clip, before) || Spend(shape.Clip.Size)) _shapes.Add(shape);
    }

    /// <summary>Draws the children of an element that has a view box of its own, cut at its size.</summary>
    private void DrawViewport(Node node, SvgStyle style, SvgMatrix m, double width, double height, SvgClip? clip)
    {
        if (!(width > 0) || !(height > 0)) return;
        if (!style.Overflow && !_inClipPath)
            clip = new SvgClip([new SvgShape(style, $"M0 0H{SvgPath.Number(width)}V{SvgPath.Number(height)}H0Z") { Transform = m }], clip);
        m *= ViewBox(node, width, height);
        foreach (var child in node.Children) Draw(child, style, m, clip);
    }

    private void DrawMarkers(List<(double X, double Y, double Angle)> corners, SvgStyle style, SvgMatrix m, SvgClip? clip)
    {
        if (_inClipPath || !style.Visible) return;
        for (int i = 0; i < corners.Count; i++)
        {
            if (i == 0) DrawMarker(style.MarkerStart, start: true);
            if (i > 0 && i < corners.Count - 1) DrawMarker(style.MarkerMid);
            if (i == corners.Count - 1) DrawMarker(style.MarkerEnd);

            void DrawMarker(string? id, bool start = false)
            {
                if (Find(id) is not { Name: "marker" } marker || !Spend(100 + marker.Size) || !_using.Add(marker)) return;
                var own = StyleInPlace(marker).DrawnIn(style);
                double width = X(marker, "markerWidth", own, 3), height = Y(marker, "markerHeight", own, 3);
                double angle = marker["orient"] is "auto" or "auto-start-reverse"
                    ? corners[i].Angle + (start && marker["orient"] == "auto-start-reverse" ? 180 : 0)
                    : SvgPath.Numbers(marker["orient"]).FirstOrDefault();
                double scale = marker["markerUnits"] == "userSpaceOnUse" ? 1 : style.StrokeWidth;
                var origin = ViewBox(marker, width, height).Apply(X(marker, "refX", own), Y(marker, "refY", own));
                DrawViewport(marker, own, m * SvgMatrix.Translate(corners[i].X, corners[i].Y) * SvgMatrix.Rotate(angle) * SvgMatrix.Scale(scale, scale)
                    * SvgMatrix.Translate(-origin.X, -origin.Y), width, height, clip);
                _using.Remove(marker);
            }
        }
    }

    /// <summary>The style an element has where it stands in the file.</summary>
    private SvgStyle StyleInPlace(Node node) =>
        _markerStyles.TryGetValue(node, out var known) ? known
            : _markerStyles[node] = StyleOf(node, node.Parent is null ? new SvgStyle() : StyleInPlace(node.Parent));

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
                (style.Fill, style.Stroke) = (Resolve(style.Fill), Resolve(style.Stroke));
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
