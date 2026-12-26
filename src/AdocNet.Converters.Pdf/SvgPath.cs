using System.Globalization;
using System.Text;

namespace AdocNet.Converters.Pdf;

/// <summary>An affine transform as SVG and PDF write it: x' = A·x + C·y + E, y' = B·x + D·y + F.</summary>
internal readonly record struct SvgMatrix(double A, double B, double C, double D, double E, double F)
{
    internal static readonly SvgMatrix Identity = new(1, 0, 0, 1, 0, 0);

    internal static SvgMatrix Translate(double x, double y) => new(1, 0, 0, 1, x, y);

    internal static SvgMatrix Scale(double x, double y) => new(x, 0, 0, y, 0, 0);

    internal static SvgMatrix Rotate(double degrees)
    {
        double cos = Math.Cos(degrees * Math.PI / 180), sin = Math.Sin(degrees * Math.PI / 180);
        return new(cos, sin, -sin, cos, 0, 0);
    }

    /// <summary>The transform that applies <paramref name="inner"/> first.</summary>
    public static SvgMatrix operator *(SvgMatrix outer, SvgMatrix inner) => new(
        outer.A * inner.A + outer.C * inner.B, outer.B * inner.A + outer.D * inner.B,
        outer.A * inner.C + outer.C * inner.D, outer.B * inner.C + outer.D * inner.D,
        outer.A * inner.E + outer.C * inner.F + outer.E, outer.B * inner.E + outer.D * inner.F + outer.F);

    internal (double X, double Y) Apply(double x, double y) => (A * x + C * y + E, B * x + D * y + F);

    internal double Determinant => A * D - B * C;

    /// <summary>How much longer lengths become, on average over the directions.</summary>
    internal double Scaling => Math.Sqrt(Math.Abs(Determinant));

    /// <summary>Reads a <c>transform</c> attribute; a function it does not know changes nothing.</summary>
    internal static SvgMatrix Parse(string? list)
    {
        var result = Identity;
        for (int i = 0, open, close; list is not null; i = close + 1)
        {
            open = list.IndexOf('(', i);
            close = open < 0 ? -1 : list.IndexOf(')', open);
            if (close < 0) break;
            var n = SvgPath.Numbers(list.Substring(open + 1, close - open - 1));
            double At(int k, double missing = 0) => k < n.Count ? n[k] : missing;
            static double Tan(double degrees) => Math.Tan(degrees * Math.PI / 180);
            result *= list.Substring(i, open - i).Trim(' ', ',', '\t', '\r', '\n') switch
            {
                "translate" => Translate(At(0), At(1)),
                "scale" => Scale(At(0, 1), At(1, At(0, 1))),
                "rotate" => Translate(At(1), At(2)) * Rotate(At(0)) * Translate(-At(1), -At(2)),
                "skewX" => new(1, 0, Tan(At(0)), 1, 0, 0),
                "skewY" => new(1, Tan(At(0)), 0, 1, 0, 0),
                "matrix" when n.Count >= 6 => new(n[0], n[1], n[2], n[3], n[4], n[5]),
                _ => Identity,
            };
        }
        return result;
    }
}

/// <summary>SVG path data: every command becomes a move, a line, a cubic curve or a close.</summary>
internal static class SvgPath
{
    /// <summary>
    /// One piece of a path: <c>M</c>, <c>L</c>, <c>C</c> (with its two control points) or <c>Z</c>, to (X, Y).
    /// <paramref name="Inner"/>: a piece of an arc that goes on, whose end is no corner of the path.
    /// </summary>
    internal readonly record struct Segment(char Op, double X1, double Y1, double X2, double Y2, double X, double Y, bool Inner = false);

    /// <summary>Reads path data. What is not a command or a number is stepped over, an incomplete command is left out.</summary>
    internal static List<Segment> Parse(string data)
    {
        var path = new List<Segment>();
        var n = new double[7];
        double x = 0, y = 0, startX = 0, startY = 0, controlX = 0, controlY = 0;
        char command = 'L', previous = ' ';
        int i = 0;

        void Line(char op, double toX, double toY) => path.Add(new Segment(op, 0, 0, 0, 0, x = toX, y = toY));
        void Curve(double x1, double y1, double x2, double y2, double toX, double toY) =>
            path.Add(new Segment('C', x1, y1, x2, y2, x = toX, y = toY));

        while (true)
        {
            SkipSeparators(data, ref i);
            if (i >= data.Length) return path;
            if (char.IsLetter(data[i])) command = data[i++];
            else if (!StartsNumber(data[i])) { i++; continue; }
            else if (command is 'M' or 'Z' or 'z') command = 'L'; // more numbers after a move are lines
            else if (command == 'm') command = 'l';

            char op = char.ToUpperInvariant(command);
            int count = op switch { 'Z' => 0, 'H' or 'V' => 1, 'M' or 'L' or 'T' => 2, 'S' or 'Q' => 4, 'C' => 6, 'A' => 7, _ => -1 };
            if (count < 0)
            {
                while (i < data.Length && !char.IsLetter(data[i])) i++;
                continue;
            }
            int read = 0;
            while (read < count && (op == 'A' && read is 3 or 4 ? TryReadFlag(data, ref i, out n[read]) : TryReadNumber(data, ref i, out n[read]))) read++;
            if (read < count || (path.Count == 0 && op != 'M')) continue;

            double fromX = char.IsLower(command) ? x : 0, fromY = char.IsLower(command) ? y : 0;
            switch (op)
            {
                case 'M':
                    Line('M', startX = fromX + n[0], startY = fromY + n[1]);
                    break;
                case 'L': Line('L', fromX + n[0], fromY + n[1]); break;
                case 'H': Line('L', fromX + n[0], y); break;
                case 'V': Line('L', x, fromY + n[0]); break;
                case 'Z': Line('Z', startX, startY); break;
                case 'C':
                    (controlX, controlY) = (fromX + n[2], fromY + n[3]);
                    Curve(fromX + n[0], fromY + n[1], controlX, controlY, fromX + n[4], fromY + n[5]);
                    break;
                case 'S':
                    var (mirrorX, mirrorY) = previous is 'C' or 'S' ? (2 * x - controlX, 2 * y - controlY) : (x, y);
                    (controlX, controlY) = (fromX + n[0], fromY + n[1]);
                    Curve(mirrorX, mirrorY, controlX, controlY, fromX + n[2], fromY + n[3]);
                    break;
                case 'Q' or 'T':
                    (controlX, controlY) = op == 'Q' ? (fromX + n[0], fromY + n[1])
                        : previous is 'Q' or 'T' ? (2 * x - controlX, 2 * y - controlY) : (x, y);
                    double toX = fromX + n[count - 2], toY = fromY + n[count - 1];
                    Curve(x + (controlX - x) * 2 / 3, y + (controlY - y) * 2 / 3, toX + (controlX - toX) * 2 / 3, toY + (controlY - toY) * 2 / 3, toX, toY);
                    break;
                case 'A':
                    foreach (var piece in Arc(x, y, Math.Abs(n[0]), Math.Abs(n[1]), n[2], n[3] != 0, n[4] != 0, fromX + n[5], fromY + n[6])) path.Add(piece);
                    (x, y) = (fromX + n[5], fromY + n[6]);
                    break;
            }
            previous = op;
        }
    }

    /// <summary>An elliptical arc as curves of at most a quarter turn (SVG 1.1, F.6.5).</summary>
    private static IEnumerable<Segment> Arc(double x1, double y1, double rx, double ry, double degrees, bool large, bool sweep, double x2, double y2)
    {
        if (x1 == x2 && y1 == y2) yield break;
        if (rx < 1e-9 || ry < 1e-9)
        {
            yield return new Segment('L', 0, 0, 0, 0, x2, y2);
            yield break;
        }
        var turn = SvgMatrix.Rotate(degrees);
        double dx = (x1 - x2) / 2, dy = (y1 - y2) / 2;
        double px = turn.A * dx + turn.B * dy, py = turn.C * dx + turn.D * dy;
        double reach = px * px / (rx * rx) + py * py / (ry * ry);
        if (reach > 1)
        {
            rx *= Math.Sqrt(reach);
            ry *= Math.Sqrt(reach);
            reach = 1;
        }
        double k = Math.Sqrt(Math.Max(0, 1 / reach - 1)) * (large == sweep ? -1 : 1);
        double cx = k * rx * py / ry, cy = -k * ry * px / rx;
        double from = Math.Atan2((py - cy) / ry, (px - cx) / rx), angle = Math.Atan2((-py - cy) / ry, (-px - cx) / rx) - from;
        if (sweep && angle < 0) angle += 2 * Math.PI;
        if (!sweep && angle > 0) angle -= 2 * Math.PI;

        int pieces = Math.Max(1, (int)Math.Ceiling(Math.Abs(angle) / (Math.PI / 2) - 1e-6));
        double step = angle / pieces, t = 4 / 3.0 * Math.Tan(step / 4);
        // From the unit circle to the ellipse.
        var ellipse = SvgMatrix.Translate((x1 + x2) / 2, (y1 + y2) / 2) * turn * SvgMatrix.Translate(cx, cy) * SvgMatrix.Scale(rx, ry);
        for (int i = 1; i <= pieces; i++, from += step)
        {
            double cos1 = Math.Cos(from), sin1 = Math.Sin(from), cos2 = Math.Cos(from + step), sin2 = Math.Sin(from + step);
            var a = ellipse.Apply(cos1 - t * sin1, sin1 + t * cos1);
            var b = ellipse.Apply(cos2 + t * sin2, sin2 - t * cos2);
            var end = i == pieces ? (x2, y2) : ellipse.Apply(cos2, sin2);
            yield return new Segment('C', a.X, a.Y, b.X, b.Y, end.Item1, end.Item2, Inner: i < pieces);
        }
    }

    /// <summary>Appends the path, moved by <paramref name="m"/>, as PDF path operators.</summary>
    internal static void AppendPdf(StringBuilder sb, List<Segment> path, SvgMatrix m)
    {
        foreach (var s in path)
        {
            if (s.Op == 'Z') { sb.Append("h\n"); continue; }
            if (s.Op == 'C')
            {
                AppendPoint(sb, m, s.X1, s.Y1);
                AppendPoint(sb, m, s.X2, s.Y2);
            }
            AppendPoint(sb, m, s.X, s.Y);
            sb.Append(s.Op == 'M' ? "m\n" : s.Op == 'L' ? "l\n" : "c\n");
        }
    }

    private static void AppendPoint(StringBuilder sb, SvgMatrix m, double x, double y)
    {
        var p = m.Apply(x, y);
        sb.Append(PdfWriter.Coordinate(p.X)).Append(' ').Append(PdfWriter.Coordinate(p.Y)).Append(' ');
    }

    /// <summary>The path, moved by <paramref name="m"/>, as SVG path data again.</summary>
    internal static string ToData(List<Segment> path, SvgMatrix m)
    {
        var sb = new StringBuilder();
        void Point(double x, double y, char before)
        {
            var p = m.Apply(x, y);
            sb.Append(before).Append(Number(p.X)).Append(' ').Append(Number(p.Y));
        }
        foreach (var s in path)
        {
            if (s.Op == 'Z') { sb.Append('Z'); continue; }
            if (s.Op == 'C')
            {
                Point(s.X1, s.Y1, 'C');
                Point(s.X2, s.Y2, ' ');
            }
            Point(s.X, s.Y, s.Op == 'C' ? ' ' : s.Op);
        }
        return sb.ToString();
    }

    /// <summary>
    /// The box around a path. ponytail: around the control points of its curves too, so it is too
    /// large for some; the exact box needs the turning points of each curve.
    /// </summary>
    internal static (double X, double Y, double Width, double Height) Bounds(List<Segment> path)
    {
        if (path.Count == 0) return default;
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        void Add(double x, double y)
        {
            (left, right) = (Math.Min(left, x), Math.Max(right, x));
            (top, bottom) = (Math.Min(top, y), Math.Max(bottom, y));
        }
        foreach (var s in path)
        {
            Add(s.X, s.Y);
            if (s.Op != 'C') continue;
            Add(s.X1, s.Y1);
            Add(s.X2, s.Y2);
        }
        return (left, top, right - left, bottom - top);
    }

    /// <summary>The corners of a path with the direction, in degrees, of the path there: between the one it comes from and the one it leaves in.</summary>
    internal static List<(double X, double Y, double Angle)> Corners(List<Segment> path)
    {
        var corners = new List<(double X, double Y, double InX, double InY, double OutX, double OutY)>();
        double x = 0, y = 0;
        int first = 0; // corner of the subpath
        void Leave(int corner, double toX, double toY)
        {
            var (length, c) = (Length(toX, toY), corners[corner]);
            if (length > 0) corners[corner] = c with { OutX = toX / length, OutY = toY / length };
        }
        for (int i = 0; i < path.Count; i++)
        {
            var s = path[i];
            if (s.Op == 'M')
            {
                first = corners.Count;
                corners.Add((s.X, s.Y, 0, 0, 0, 0));
            }
            else
            {
                // The control points give the direction of a curve, unless they lie on its ends.
                var (outX, outY) = s.Op != 'C' ? (s.X - x, s.Y - y) : Length(s.X1 - x, s.Y1 - y) > 0 ? (s.X1 - x, s.Y1 - y) : (s.X2 - x, s.Y2 - y);
                var (inX, inY) = s.Op != 'C' ? (outX, outY) : Length(s.X - s.X2, s.Y - s.Y2) > 0 ? (s.X - s.X2, s.Y - s.Y2) : (s.X - s.X1, s.Y - s.Y1);
                if (i == 0 || !path[i - 1].Inner) Leave(corners.Count - 1, outX, outY);
                if (!s.Inner)
                {
                    double length = Length(inX, inY);
                    corners.Add(length > 0 ? (s.X, s.Y, inX / length, inY / length, 0, 0) : (s.X, s.Y, 0, 0, 0, 0));
                }
                if (s.Op == 'Z')
                {
                    // Where a closed path ends it also starts.
                    var (start, end) = (corners[first], corners[corners.Count - 1]);
                    corners[first] = start with { InX = end.InX, InY = end.InY };
                    corners[corners.Count - 1] = end with { OutX = start.OutX, OutY = start.OutY };
                }
            }
            (x, y) = (s.X, s.Y);
        }
        return corners.ConvertAll(c => (c.X, c.Y, Math.Atan2(c.InY + c.OutY, c.InX + c.OutX) * 180 / Math.PI));

        static double Length(double x, double y) => Math.Sqrt(x * x + y * y) is > 1e-9 and var length ? length : 0;
    }

    // ── Numbers ─────────────────────────────────────────────────────────

    /// <summary>Every number in <paramref name="text"/>, whatever stands between them.</summary>
    internal static List<double> Numbers(string? text)
    {
        var result = new List<double>();
        for (int i = 0; text is not null && i < text.Length;)
        {
            if (!StartsNumber(text[i])) i++;
            else if (TryReadNumber(text, ref i, out double value)) result.Add(value);
        }
        return result;
    }

    private static bool StartsNumber(char c) => c is >= '0' and <= '9' or '-' or '+' or '.';

    private static void SkipSeparators(string s, ref int i)
    {
        while (i < s.Length && s[i] is ' ' or ',' or '\t' or '\n' or '\r') i++;
    }

    /// <summary>An arc flag: one digit, which the next number may follow without a space.</summary>
    private static bool TryReadFlag(string s, ref int i, out double value)
    {
        SkipSeparators(s, ref i);
        value = i < s.Length && s[i] == '1' ? 1 : 0;
        if (i >= s.Length || s[i] is not ('0' or '1')) return false;
        i++;
        return true;
    }

    /// <summary>Reads a number after separators; when it returns false at a <c>-</c>, <c>+</c> or <c>.</c>, that is stepped over.</summary>
    internal static bool TryReadNumber(string s, ref int i, out double value)
    {
        SkipSeparators(s, ref i);
        value = 0;
        if (i >= s.Length || !StartsNumber(s[i])) return false;

        int start = i;
        static bool Digit(string s, int at) => at < s.Length && s[at] is >= '0' and <= '9';
        if (s[i] is '-' or '+') i++;
        while (Digit(s, i)) i++;
        if (i < s.Length && s[i] == '.')
        {
            i++;
            while (Digit(s, i)) i++;
        }
        // An exponent, not the unit in "2em".
        if (i < s.Length && s[i] is 'e' or 'E' && Digit(s, i + 1 < s.Length && s[i + 1] is '-' or '+' ? i + 2 : i + 1))
        {
            i += 2;
            while (Digit(s, i)) i++;
        }
        // Bounded, so that arithmetic on it stays finite.
        if (!double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value) || double.IsNaN(value)) return false;
        value = Math.Max(-1e9, Math.Min(1e9, value));
        return true;
    }

    internal static string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}
