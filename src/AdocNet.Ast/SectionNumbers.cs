using System.Text;

namespace AdocNet.Ast;

/// <summary>
/// What stands before the titles of the sections of a document, as Asciidoctor has it: the number
/// (<c>1.2. </c>), the caption of an appendix (<c>Appendix A: </c>) or the number of a part (<c>I: </c>).
/// </summary>
internal sealed class SectionNumbers
{
    private readonly Dictionary<SectionNode, (string Number, bool IsShown)> _numbers = [];
    private readonly Dictionary<string, SectionNode> _sections = new(StringComparer.Ordinal);
    private readonly IReadOnlyDictionary<string, string> _attributes;
    private readonly bool _isBook;
    private readonly bool _isNumbered;
    private readonly int _levels = 3;
    private int _parts;
    private int _chapters;
    private int _appendixes;

    // The sections around the one at hand, each with the last number it gave to one below it.
    // By level and not by parent, for documents made in code whose sections stand side by side.
    private readonly List<(int Level, string Number, int Last)> _open = [(-1, "", 0)];

    public SectionNumbers(DocumentNode document)
    {
        _attributes = document.Attributes;
        _isBook = _attributes.TryGetValue("doctype", out var doctype) && string.Equals(doctype, "book", StringComparison.OrdinalIgnoreCase);
        _isNumbered = _attributes.ContainsKey("sectnums");
        if (_attributes.TryGetValue("sectnumlevels", out var text) && int.TryParse(text, out var levels) && levels >= 0) _levels = levels;
        Number(document);
        _open.Clear();
    }

    /// <summary>What to show before the title, or null for nothing.</summary>
    public string? Before(SectionNode section)
    {
        if (!_numbers.TryGetValue(section, out var found) || !found.IsShown) return null;
        var number = found.Number;
        if (IsAppendix(section))
            return Word("appendix-caption", "Appendix") is { } caption ? $"{caption} {number}: " : number + ". ";
        var signifier = !_isBook || section.Level > 1 || section.Style is not null ? null
            : Word(section.Level == 0 ? "part-signifier" : "chapter-signifier", null);
        return (signifier is null ? "" : signifier + " ") + number + (section.Level == 0 ? ": " : ". ");
    }

    /// <summary>What to show before the title in a table of contents, or null for nothing.</summary>
    public string? Before(TocEntry entry)
    {
        if (!_sections.TryGetValue(entry.Id, out var section)) section = entry.Section;
        return section is null ? null : Before(section);
    }

    /// <summary>The word and the number a reference to the section shows with <c>:xrefstyle:</c>, or null when it has none.</summary>
    public string? Reference(string id)
    {
        if (!_sections.TryGetValue(id, out var section) || !_numbers.TryGetValue(section, out var found)) return null;
        var word = IsAppendix(section) ? Word("appendix-refsig", "Appendix")
            : _isBook && section.Level == 0 ? Word("part-refsig", "Part")
            : _isBook && section.Level == 1 ? Word("chapter-refsig", "Chapter")
            : Word("section-refsig", "Section");
        return word is null ? found.Number : word + " " + found.Number;
    }

    /// <summary>Whether the id is that of a chapter or an appendix, whose title is emphasized in references with <c>:xrefstyle:</c>.</summary>
    public bool IsChapter(string id)
        => _sections.TryGetValue(id, out var section) && (IsAppendix(section) || _isBook && section is { Level: 1, Style: null });

    private void Number(AstNode parent)
    {
        foreach (var child in parent.Children)
        {
            if (child is not SectionNode section) continue;
            if (!section.IsDiscrete) Number(section);
            Number((AstNode)section);
        }
    }

    private void Number(SectionNode section)
    {
        if (section.Id is { } id && !_sections.ContainsKey(id)) _sections.Add(id, section);

        while (_open.Count > 1 && _open[^1].Level >= section.Level) _open.RemoveAt(_open.Count - 1);
        var parent = _open[^1];
        string numeral = "";
        if (IsAppendix(section))
        {
            numeral = Letters(++_appendixes);
        }
        else if (section.Level == 0)
        {
            if (_isBook && _attributes.ContainsKey("partnums")) numeral = Roman(++_parts);
        }
        else if (section.SectnumsEnabled ?? _isNumbered)
        {
            // The chapters of a book are counted through all its parts.
            if (_isBook && section.Level == 1)
            {
                numeral = (++_chapters).ToString();
            }
            else
            {
                numeral = (++parent.Last).ToString();
                _open[^1] = parent;
            }
        }

        var number = section.Level > 1 && parent.Level >= 0 ? parent.Number + "." + numeral : numeral;
        _open.Add((section.Level, number, 0));
        if (numeral.Length > 0) _numbers[section] = (number, section.Level <= _levels || IsAppendix(section));
    }

    private string? Word(string attribute, string? word)
        => _attributes.TryGetValue(attribute, out var own) ? own.Length > 0 ? own : null : word;

    private static bool IsAppendix(SectionNode section) => string.Equals(section.Style, "appendix", StringComparison.OrdinalIgnoreCase);

    /// <summary>A to Z, then AA, AB and so on.</summary>
    private static string Letters(int number)
    {
        var letters = "";
        for (; number > 0; number = (number - 1) / 26)
            letters = (char)('A' + (number - 1) % 26) + letters;
        return letters;
    }

    private static readonly int[] RomanValues = [1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1];
    private static readonly string[] RomanNumerals = ["M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I"];

    private static string Roman(int number)
    {
        var text = new StringBuilder();
        for (int i = 0; i < RomanValues.Length; i++)
        {
            for (; number >= RomanValues[i]; number -= RomanValues[i])
                text.Append(RomanNumerals[i]);
        }
        return text.ToString();
    }
}
