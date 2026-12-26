using AdocNet;

namespace AdocNet.Parser;

/// <summary>
/// Parsed block attribute list from <c>[...]</c> lines.
/// Supports positional values, named key=value pairs, and shorthand notation (#id, .role, %option).
/// </summary>
internal sealed class BlockAttributes
{
    /// <summary>First positional value — the block style (source, quote, verse, listing, etc.).</summary>
    public string? Style { get; set; }

    /// <summary>All positional values in order.</summary>
    public List<string> Positional { get; } = [];

    /// <summary>Named key=value pairs.</summary>
    public Dictionary<string, string> Named { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Block ID from #id shorthand.</summary>
    public string? Id { get; set; }

    /// <summary>Roles from .role shorthand or role="..." named attribute.</summary>
    public List<string> Roles { get; } = [];

    /// <summary>Options from %option shorthand or options="..." named attribute.</summary>
    public List<string> Options { get; } = [];

    /// <summary>Substitution override from subs="..." attribute.</summary>
    public SubstitutionKind? Subs { get; set; }

    /// <summary>When true, <see cref="Subs"/> is ignored and incremental add/remove fields are used instead.</summary>
    public bool SubsIsIncremental { get; set; }

    /// <summary>Substitutions to add to the block's default set (incremental mode only).</summary>
    public SubstitutionKind SubsToAdd { get; set; }

    /// <summary>Substitutions to remove from the block's default set (incremental mode only).</summary>
    public SubstitutionKind SubsToRemove { get; set; }

    /// <summary>The <c>.Title</c> line above the block, or its <c>title="..."</c> attribute.</summary>
    public string? Title { get; set; }

    /// <summary>The text references to the block show, from <c>[[id,text]]</c> or <c>reftext="..."</c>.</summary>
    public string? Reftext { get; set; }

    /// <summary>
    /// Parses a block attribute line. Returns null if the line is not a valid attribute list.
    /// Without <paramref name="shorthands"/> the first value is a text, where <c>#</c>, <c>.</c> and <c>%</c> mean nothing.
    /// </summary>
    public static BlockAttributes? Parse(string line, bool shorthands = true)
    {
        if (line.Length < 2 || line[0] != '[' || line[^1] != ']')
            return null;

        var result = new BlockAttributes();
        var shorthand = "";
        var text = line[1..^1];
        int position = 0;
        for (int i = 0; ScanEntry(text, ref i, out var name, out var value); position++)
        {
            if (name is not null)
            {
                result.Named[name] = value;
                continue;
            }
            if (shorthands && position == 0 && !value.Contains(' ') && value.IndexOfAny(ShorthandMarkers) is >= 0 and var marker)
            {
                shorthand = value[marker..];
                value = value[..marker];
                if (value.Length == 0) continue;
            }
            // Named entries take a place too: in [source,subs=normal,ruby] the third value is not the language.
            while (result.Positional.Count < position)
                result.Positional.Add("");
            result.Positional.Add(value);
        }

        if (result.Positional.Count > 0 && result.Positional[0].Length > 0)
            result.Style = result.Positional[0];
        if (result.Named.TryGetValue("id", out var id) && id.Length > 0)
            result.Id = id;
        if (result.Named.TryGetValue("title", out var title))
            result.Title = title;
        if (result.Named.TryGetValue("reftext", out var reftext))
            result.Reftext = reftext;
        if (result.Named.TryGetValue("role", out var roles))
            result.Roles.AddRange(roles.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (result.Named.TryGetValue("options", out var options) || result.Named.TryGetValue("opts", out options))
        {
            foreach (var option in options.Split(',', StringSplitOptions.RemoveEmptyEntries))
                result.Options.Add(option.Trim());
        }
        if (result.Named.TryGetValue("subs", out var subs))
            ParseSubs(subs, result);
        ParseShorthands(shorthand, result);
        return result;
    }

    /// <summary>
    /// Adds a further attribute line above the same block: its values replace the earlier ones, its shorthand
    /// roles and its options add to them, and a line without a style keeps the earlier style.
    /// </summary>
    public void Merge(BlockAttributes next)
    {
        Style = next.Style ?? Style;
        for (int i = 0; i < next.Positional.Count; i++)
        {
            if (i >= Positional.Count) Positional.Add(next.Positional[i]);
            else if (i > 0 || next.Positional[i].Length > 0) Positional[i] = next.Positional[i];
        }
        foreach (var pair in next.Named)
            Named[pair.Key] = pair.Value;
        Id = next.Id ?? Id;
        Title = next.Title ?? Title;
        Reftext = next.Reftext ?? Reftext;
        if (next.Named.ContainsKey("role")) Roles.Clear();
        Roles.AddRange(next.Roles);
        foreach (var option in next.Options)
            if (!HasOption(option)) Options.Add(option);
        if (next.SubsIsIncremental || next.Subs is not null)
        {
            Subs = next.Subs;
            SubsIsIncremental = next.SubsIsIncremental;
            SubsToAdd = next.SubsToAdd;
            SubsToRemove = next.SubsToRemove;
        }
    }

    public bool HasOption(string name) => Options.Exists(o => o.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The value at 1-based <paramref name="position"/> of the list, or the named one, which wins.</summary>
    public string? Value(string name, int position)
        => Named.TryGetValue(name, out var named) ? named
            : Positional.Count >= position && Positional[position - 1].Length > 0 ? Positional[position - 1]
            : null;

    /// <summary>The substitutions of the block, or null when its attribute list does not set any.</summary>
    public SubstitutionKind? ResolveSubs(SubstitutionKind blockDefault)
        => SubsIsIncremental ? (blockDefault | SubsToAdd) & ~SubsToRemove : Subs;

    private static readonly char[] ShorthandMarkers = ['#', '.', '%'];

    /// <summary>Reads the next entry, <c>value</c> or <c>name=value</c>; quotes keep commas in a value.</summary>
    private static bool ScanEntry(string text, ref int i, out string? name, out string value)
    {
        name = null;
        value = "";
        if (i > text.Length || text.Length == 0) return false;

        SkipBlanks(text, ref i);
        int start = i;
        if (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_'))
        {
            while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '-' or '.')) i++;
            int nameEnd = i;
            SkipBlanks(text, ref i);
            if (i < text.Length && text[i] == '=')
            {
                name = text[start..nameEnd];
                i++;
                SkipBlanks(text, ref i);
                start = i;
            }
            else
            {
                i = start;
            }
        }

        if (i < text.Length && text[i] is '"' or '\'' && ClosingQuote(text, i) is > 0 and var close)
        {
            char quote = text[i];
            value = text[(i + 1)..close].Replace("\\" + quote, quote.ToString());
            i = close + 1;
        }
        int comma = text.IndexOf(',', Math.Min(i, text.Length));
        if (comma < 0) comma = text.Length;
        if (value.Length == 0 && i == start) value = text[start..comma].Trim();
        i = comma + 1;
        return true;
    }

    private static int ClosingQuote(string text, int open)
    {
        for (int i = open + 1; i < text.Length; i++)
            if (text[i] == text[open] && text[i - 1] != '\\') return i;
        return -1;
    }

    private static void SkipBlanks(string text, ref int i)
    {
        while (i < text.Length && text[i] is ' ' or '\t') i++;
    }

    private static void ParseShorthands(string entry, BlockAttributes result)
    {
        for (int i = 0; i < entry.Length;)
        {
            char marker = entry[i++];
            int end = entry.IndexOfAny(ShorthandMarkers, i);
            if (end < 0) end = entry.Length;
            var value = entry[i..end];
            i = end;
            if (value.Length == 0) continue;
            switch (marker)
            {
                case '#': result.Id = value; break;
                case '.': result.Roles.Add(value); break;
                case '%': result.Options.Add(value); break;
            }
        }
    }

    /// <summary>
    /// A list whose first name has a modifier (<c>+quotes</c>, <c>attributes+</c>, <c>-macros</c>) changes the
    /// block's own substitutions; any other replaces them.
    /// </summary>
    private static void ParseSubs(string spec, BlockAttributes result)
    {
        SubstitutionKind add = SubstitutionKind.None, remove = SubstitutionKind.None;
        bool first = true;
        foreach (var part in spec.Split(','))
        {
            var name = part.Trim();
            if (name.Length == 0) continue;
            bool removes = name[0] == '-';
            bool modifies = removes || name[0] == '+' || name[^1] == '+';
            if (first) result.SubsIsIncremental = modifies;
            first = false;
            var kind = ParseSubstitutions(name.Trim('+', '-'));
            if (removes) { remove |= kind; add &= ~kind; }
            else { add |= kind; remove &= ~kind; }
        }
        if (result.SubsIsIncremental)
        {
            result.SubsToAdd = add;
            result.SubsToRemove = remove;
        }
        else
        {
            result.Subs = add;
        }
    }

    internal static SubstitutionKind ParseSubstitutions(string spec)
    {
        var trimmed = spec.Trim();
        return trimmed switch
        {
            "normal" => SubstitutionKind.Normal,
            "none" => SubstitutionKind.None,
            "verbatim" => SubstitutionKind.Verbatim,
            _ => ParseSubstitutionList(trimmed),
        };
    }

    private static SubstitutionKind ParseSubstitutionList(string spec)
    {
        var result = SubstitutionKind.None;
        foreach (var part in spec.Split(','))
            result |= ResolveSingleSub(part.Trim());
        return result;
    }

    private static SubstitutionKind ResolveSingleSub(string name) =>
        name switch
        {
            "specialcharacters" or "specialchars" => SubstitutionKind.SpecialCharacters,
            "quotes" => SubstitutionKind.Quotes,
            "attributes" => SubstitutionKind.Attributes,
            "replacements" => SubstitutionKind.Replacements,
            "macros" => SubstitutionKind.Macros,
            "post_replacements" => SubstitutionKind.PostReplacements,
            _ => SubstitutionKind.None,
        };
}
