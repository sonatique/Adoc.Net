using System.Text.RegularExpressions;
using AdocNet;
using AdocNet.Ast;
using AdocNet.Internal.Compatibility;

namespace AdocNet.Parser;

/// <summary>
/// A minimal block-level parser for AsciiDoc source text.
/// Supports: document title, document attributes, section titles, paragraphs,
/// unordered lists (* markers), ordered lists (. markers), basic nesting,
/// delimited blocks (literal ...., listing/source ----, example ====,
/// quote ____, sidebar ****), block titles (.Title), [source]/[source,lang]
/// attribute lines, basic pipe tables (|=== delimiters, optional [options="header"]),
/// block macros (image::target[alt]), description lists (term:: description),
/// and admonitions (NOTE:, TIP:, IMPORTANT:, WARNING:, CAUTION:).
/// Unsupported constructs are passed through as paragraph text without crashing.
/// </summary>
internal static partial class BlockParser
{
    public static ParseResult Parse(string text)
        => Parse(text, externalAttributes: null);

    public static ParseResult Parse(string text, ParseOptions options)
    {
        Guard.NotNull(options);
        return Parse(text, options.Attributes, options.LockedAttributes);
    }

    /// <summary>
    /// Parses AsciiDoc source text with optional external attributes that are
    /// pre-populated before header parsing. Document-defined attributes override these.
    /// </summary>
    public static ParseResult Parse(string text, IReadOnlyDictionary<string, string>? externalAttributes)
        => Parse(text, externalAttributes, lockedAttributes: null);

    /// <summary>
    /// Maximum nesting depth for recursively-parsed blocks (delimited blocks, AsciiDoc table
    /// cells, markdown blockquotes). Block parsing is recursive descent and each level consumes a
    /// large stack frame, so an adversarial document of deeply nested blocks could otherwise drive
    /// the process to an uncatchable <see cref="StackOverflowException"/> in a few hundred bytes.
    /// Real documents nest only a handful of levels; this limit is far above any legitimate use.
    /// </summary>
    private const int MaxBlockNestingDepth = 32;

    /// <summary>
    /// Per-thread recursion depth for <see cref="Parse(string, IReadOnlyDictionary{string, string}?, IReadOnlySet{string}?)"/>.
    /// Thread-static so concurrent parses on different threads are independent (the parser is
    /// otherwise stateless). Maintained with a try/finally so it self-heals on pooled threads.
    /// </summary>
    [ThreadStatic]
    private static int _parseDepth;

    public static ParseResult Parse(string text, IReadOnlyDictionary<string, string>? externalAttributes, IReadOnlySet<string>? lockedAttributes)
    {
        Guard.NotNull(text);

        // ── Recursion depth guard ──
        // Every nested-block parse re-enters this method, so a single guard here covers all
        // recursion sites (delimited blocks, open blocks, quotes, admonitions, AsciiDoc table
        // cells). Past the limit, emit a diagnostic and keep the over-deep content as a literal
        // paragraph instead of recursing into an uncatchable stack overflow.
        if (_parseDepth >= MaxBlockNestingDepth)
            return DepthExceededResult(text);

        _parseDepth++;
        try
        {
            return ParseCore(text, externalAttributes, lockedAttributes);
        }
        finally
        {
            _parseDepth--;
        }
    }

    /// <summary>
    /// Builds a minimal result for content that exceeded <see cref="MaxBlockNestingDepth"/>:
    /// the raw text is preserved as a single paragraph (no data loss) alongside an error
    /// diagnostic, rather than recursing further.
    /// </summary>
    private static ParseResult DepthExceededResult(string text)
    {
        var document = new DocumentNode();
        PopulateDefaultAttributes(document);
        var trimmed = text.TrimEnd('\n');
        if (trimmed.Length > 0)
        {
            document.AddChild(new ParagraphNode
            {
                Text = trimmed,
                Inlines = InlineParser.Parse(trimmed, EffectiveNormalSubs(document.Attributes), document.Attributes),
            });
        }
        var diagnostics = new List<Diagnostic>
        {
            new(DiagnosticSeverity.Error,
                $"Maximum block nesting depth ({MaxBlockNestingDepth}) exceeded; deeper content was not parsed further.",
                new SourceRange(new(1, 1), new(1, Math.Max(1, trimmed.Length)))),
        };
        return new ParseResult(document, diagnostics);
    }

    private static ParseResult ParseCore(string text, IReadOnlyDictionary<string, string>? externalAttributes, IReadOnlySet<string>? lockedAttributes)
    {
        var lines = TextUtility.SplitLines(text);
        var document = new DocumentNode();
        var diagnostics = new List<Diagnostic>();

        // Populate intrinsic default attributes first (lowest priority).
        PopulateDefaultAttributes(document);

        // Pre-populate external attributes (API consumers can set e.g. backend=html5).
        // Document header/body attributes will override these.
        if (externalAttributes is not null)
        {
            foreach (var kvp in externalAttributes)
                document.SetAttribute(kvp.Key, kvp.Value);
        }

        // Attribute lines above the title belong to the document. Without a title they belong to the first block,
        // so the body starts at the first of them.
        string? titleId = null;
        int bodyStart = -1;

        // Header author/revision line tracking.
        bool headerAuthorParsed = false;
        bool headerRevisionParsed = false;

        int i = 0;
        for (; i < lines.Length; i++)
        {
            var line = lines[i];
            int lineNumber = i + 1;

            if (string.IsNullOrWhiteSpace(line))
            {
                // Blank line ends the header only after a title has been seen.
                if (document.Title is not null)
                    break;
                continue;
            }

            // Block comment in header: skip the entire block comment and stay in header.
            if (IsDelimiterLine(line, '/'))
            {
                for (int j = i + 1; j < lines.Length; j++)
                {
                    if (IsDelimiterLine(lines[j], '/'))
                    {
                        i = j;
                        break;
                    }
                }
                continue;
            }

            // Single-line comment in header: skip and stay in header.
            if (line.Length >= 2 && line[0] == '/' && line[1] == '/' && (line.Length == 2 || line[2] != '/'))
                continue;

            if (document.Title is null && line[0] == '[' && IsBlockAttributeLine(line.TrimEnd()))
            {
                if (bodyStart < 0) bodyStart = i;
                titleId = TryParseBlockAnchor(line.TrimEnd(), out var anchorId, out _) ? anchorId
                    : BlockAttributes.Parse(line.TrimEnd())?.Id ?? titleId;
                continue;
            }

            // Document title: exactly one '=' followed by a space.
            if (document.Title is null && IsDocTitle(line))
            {
                document.Title = line[2..].Trim();
                // Pending [[anchor]] before the title becomes the document id
                // (asciidoctor writes it as the body id attribute and stores it
                // as the :id: document attribute).
                if (titleId is not null && !document.Attributes.ContainsKey("id"))
                    document.SetAttribute("id", titleId);
                bodyStart = -1;
                continue;
            }

            // Author line: first non-attribute line after the title.
            // Skip author parsing if the line looks like a revision line
            // (starts with v/V followed by a digit, or starts with a digit — i.e. a date).
            if (document.Title is not null && !headerAuthorParsed && line[0] != ':')
            {
                headerAuthorParsed = true;
                if (LooksLikeRevisionLine(line))
                {
                    // No author — parse as revision directly.
                    headerRevisionParsed = true;
                    ParseRevisionLine(line, document);
                }
                else
                {
                    ParseAuthorLine(line, document);
                }
                continue;
            }

            // Revision line: second non-attribute line after the title (immediately after author).
            if (document.Title is not null && headerAuthorParsed && !headerRevisionParsed && line[0] != ':')
            {
                headerRevisionParsed = true;
                ParseRevisionLine(line, document);
                continue;
            }

            // Attribute entry: :name: value, :!name:, :name!:, :counter:name:
            if (line[0] == ':')
            {
                // Once an attribute entry follows the title, author/revision lines are no
                // longer possible. Entries above the title (allowed by Asciidoctor) don't count.
                if (document.Title is not null)
                {
                    headerAuthorParsed = true;
                    headerRevisionParsed = true;
                }
                if (TryParseAttributeUnset(line, out var unsetName))
                {
                    if (lockedAttributes?.Contains(unsetName!) == true)
                        continue;
                    UnsetAttribute(document, unsetName!);
                    continue;
                }
                if (TryParseAttribute(line, lineNumber, diagnostics, out var name, out var value, allowFlagStyle: true))
                {
                    if (lockedAttributes?.Contains(name!) == true)
                        continue;
                    value = ApplyLineContinuation(value!, lines, ref i);
                    lineNumber = i + 1;
                    value = ExpandAttributeValue(value, document.Attributes, diagnostics, lineNumber);
                    document.SetAttribute(name!, value);
                    continue;
                }
                // Malformed attribute: diagnostic already added; fall through to body.
            }

            // Anything else ends the header.
            break;
        }

        // References in the title see every header attribute (Asciidoctor applies header substitutions to it).
        if (document.Title is not null)
            document.Title = ExpandAttributeValue(document.Title, document.Attributes);

        var bodyParser = new BodyParser(document, diagnostics, lockedAttributes);
        bodyParser.ParseDocument(LineReader.ForDocument(lines, bodyStart < 0 ? i : bodyStart));

        // Generate TOC node when :toc: attribute is set.
        if (document.Attributes.ContainsKey("toc"))
        {
            // :toc-placement: is the older way to say what :toc: says now; unset it means macro.
            var tocValue = document.Attributes["toc"];
            if (tocValue.Length == 0) tocValue = document.Attributes.GetValueOrDefault("toc-placement", "auto");
            var placement = tocValue switch
            {
                "left" => TocPlacement.Left,
                "right" => TocPlacement.Right,
                "preamble" => TocPlacement.Preamble,
                "macro" or "" => TocPlacement.Macro,
                _ => TocPlacement.Auto,
            };

            int.TryParse(document.Attributes.GetValueOrDefault("toclevels", "2"), out var tocLevels);
            if (tocLevels <= 0) tocLevels = 2;

            var sections = new List<SectionNode>();
            CollectSections(document.Children, sections, tocLevels);

            var entries = BuildTocEntries(sections);

            var tocNode = new TocNode
            {
                Placement = placement,
                Entries = entries,
            };

            // toc::[] shows it where it stands, and only then: with :toc: macro and no macro there is none.
            if (placement == TocPlacement.Macro)
                bodyParser.TocEntries.AddRange(entries);
            else
                document.InsertChild(0, tocNode);
        }

        // Populate IndexNode entries by collecting all index terms from the document.
        PopulateIndexNodes(document);

        return new ParseResult(document, diagnostics);
    }

    /// <summary>
    /// Walks the document AST to collect all <see cref="IndexTermNode"/> and
    /// <see cref="IndexTermHiddenNode"/> terms, then populates any <see cref="IndexNode"/>
    /// with sorted, deduplicated entries grouped by first letter.
    /// </summary>
    private static void PopulateIndexNodes(DocumentNode document)
    {
        // Find all IndexNode blocks in the document tree.
        var indexNodes = new List<IndexNode>();
        CollectNodes(document, indexNodes);
        if (indexNodes.Count == 0) return;

        // Collect all index terms from the entire document tree.
        var terms = new List<IReadOnlyList<string>>();
        CollectIndexTerms(document, terms);

        // Build sorted, deduplicated entries.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<IndexEntry>();
        foreach (var termList in terms)
        {
            if (termList.Count == 0) continue;
            var primary = termList[0];
            if (!seen.Add(primary)) continue;

            var subTerms = termList.Count > 1
                ? termList.Skip(1).ToList()
                : (IReadOnlyList<string>)[];

            entries.Add(new IndexEntry { Term = primary, SubTerms = subTerms });
        }

        entries.Sort((a, b) => string.Compare(a.Term, b.Term, StringComparison.OrdinalIgnoreCase));

        // Assign entries to all IndexNode instances.
        foreach (var indexNode in indexNodes)
            indexNode.Entries = entries;
    }

    private static void CollectNodes<T>(AstNode node, List<T> results) where T : AstNode
    {
        if (node is T match)
            results.Add(match);
        foreach (var child in node.Children)
            CollectNodes(child, results);
    }

    private static void CollectIndexTerms(AstNode node, List<IReadOnlyList<string>> terms)
    {
        switch (node)
        {
            case IndexTermNode indexTerm:
                terms.Add(indexTerm.Terms);
                break;
            case IndexTermHiddenNode indexTermHidden:
                terms.Add(indexTermHidden.Terms);
                break;
        }

        // For inline nodes that are inside paragraphs/cells, we need to check inline children too.
        foreach (var child in node.Children)
            CollectIndexTerms(child, terms);

        // Also check inline content in paragraphs and table cells.
        if (node is ParagraphNode paragraph)
        {
            foreach (var inline in paragraph.Inlines)
                CollectIndexTerms(inline, terms);
        }
        else if (node is TableCellNode cell)
        {
            foreach (var inline in cell.Inlines)
                CollectIndexTerms(inline, terms);
        }
        else if (node is ListItemNode listItem)
        {
            foreach (var inline in listItem.Inlines)
                CollectIndexTerms(inline, terms);
        }
    }

    // ── TOC helpers ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Recursively collects non-discrete sections from a nested tree into a flat
    /// list in document order, suitable for <see cref="BuildTocEntries"/>.
    /// </summary>
    private static void CollectSections(IReadOnlyList<AstNode> children, List<SectionNode> result, int maxLevel)
    {
        foreach (var child in children)
        {
            if (child is SectionNode section && !section.IsDiscrete && section.Level <= maxLevel)
            {
                result.Add(section);
                CollectSections(section.Children, result, maxLevel);
            }
        }
    }

    /// <summary>
    /// Builds a nested list of <see cref="TocEntry"/> from a flat list of non-discrete
    /// sections, respecting level hierarchy.
    /// </summary>
    private static List<TocEntry> BuildTocEntries(List<SectionNode> sections)
    {
        var root = new List<TocEntry>();
        // Stack tracks (level, children-list-of-that-level's-entry) so we can nest.
        var stack = new Stack<(int Level, List<TocEntry> ChildrenList)>();
        stack.Push((0, root));

        foreach (var section in sections)
        {
            var children = new List<TocEntry>();
            var entry = new TocEntry
            {
                Level = section.Level,
                Id = section.Id ?? "",
                Title = section.Title,
                TitleInlines = section.TitleInlines,
                Children = children,
            };

            // Pop stack until we find a parent level that is strictly less than the current section level.
            while (stack.Count > 1 && stack.Peek().Level >= section.Level)
                stack.Pop();

            stack.Peek().ChildrenList.Add(entry);
            stack.Push((section.Level, children));
        }

        return root;
    }

    // ── Delimited-block helpers ────────────────────────────────────────────────

    private static bool IsDelimiterLine(string line, char ch)
    {
        int len = TextUtility.TrimmedEndLength(line);
        if (len < 4) return false;
        for (int i = 0; i < len; i++)
            if (line[i] != ch) return false;
        return true;
    }

    /// <summary>
    /// Returns true when <paramref name="line"/> consists of 3 or more
    /// repetitions of <paramref name="ch"/> (ignoring trailing whitespace).
    /// Used for page breaks (<c>&lt;&lt;&lt;</c>) and thematic breaks (<c>'''</c>).
    /// </summary>
    private static bool IsBreakLine(string line, char ch)
    {
        int len = TextUtility.TrimmedEndLength(line);
        if (len < 3) return false;
        for (int i = 0; i < len; i++)
            if (line[i] != ch) return false;
        return true;
    }

    private static readonly string[] SectionStyleNames =
        ["appendix", "glossary", "colophon", "dedication", "preface"];

    private static bool IsStyleName(string style)
    {
        if (style.Length == 0 || !char.IsLetter(style[0])) return false;
        foreach (var c in style)
            if (!char.IsLetterOrDigit(c) && c is not '-' and not '_') return false;
        return true;
    }

    private static bool IsSectionStyleName(string style)
        => Array.Exists(SectionStyleNames, s => string.Equals(s, style, StringComparison.OrdinalIgnoreCase));

    private static bool TryParseBlockTitle(string line, out string title)
    {
        // .Title or ..title (a file name with a dot), not a list marker (". item", ".. item") or a delimiter ("....").
        if (line.Length >= 2 && line[0] == '.' && (line[1] is not (' ' or '\t' or '.')
            || line[1] == '.' && line.Length > 2 && line[2] is not (' ' or '\t' or '.')))
        {
            title = line[1..];
            return true;
        }
        title = string.Empty;
        return false;
    }

    // ── List helpers ───────────────────────────────────────────────────────────

    private static void EndAt(AstNode node, SourcePosition end) => node.Source = new SourceRange(node.Source.Start, end);

    // ── Paragraph helpers ──────────────────────────────────────────────────────

    /// <summary>
    /// Returns the effective "normal" substitutions for static helper methods.
    /// Smart punctuation (PostReplacements) is enabled by default and can be disabled via :!smartquotes:.
    /// </summary>
    private static SubstitutionKind EffectiveNormalSubs(IReadOnlyDictionary<string, string> attributes) =>
        attributes.ContainsKey("smartquotes")
            ? SubstitutionKind.Normal
            : SubstitutionKind.Normal & ~SubstitutionKind.PostReplacements;

    private static bool IsDocTitle(string line) =>
        (line.Length > 2 && line[0] == '=' && line[1] == ' ') ||
        (line.Length > 2 && line[0] == '#' && line[1] == ' ' && (line.Length < 3 || line[2] != '#'));

    private static bool TryParseAttribute(
        string line,
        int lineNumber,
        List<Diagnostic> diagnostics,
        out string? name,
        out string? value,
        bool allowFlagStyle = false)
    {
        // Expected: :name: value  (line[0] == ':' guaranteed by caller)
        var closeColon = line.IndexOf(':', 1);

        if (closeColon <= 1)  // no closing colon, or empty name "::"
        {
            // Flag-style attribute: :name (no trailing colon).
            // Asciidoctor accepts this in the header as a boolean flag (sets to empty string).
            if (allowFlagStyle && closeColon == -1 && line.Length > 1)
            {
                var potentialName = line[1..].TrimEnd();
                if (potentialName.Length > 0 && IsValidAttributeName(potentialName))
                {
                    name = potentialName;
                    value = string.Empty;
                    return true;
                }
            }
            name = null;
            value = null;
            diagnostics.Add(new Diagnostic(
                DiagnosticSeverity.Warning,
                $"Malformed attribute entry: '{line}'",
                new SourceRange(new(lineNumber, 1), new(lineNumber, line.Length))));
            return false;
        }

        // Asciidoctor requires a space after the closing colon if there is a value.
        // ":name: value" is valid, ":name:" (empty) is valid, ":name:value" is NOT.
        var afterColon = closeColon + 1;
        if (afterColon < line.Length && line[afterColon] != ' ')
        {
            name = null;
            value = null;
            return false;
        }

        name = line[1..closeColon];
        value = afterColon < line.Length
            ? line[afterColon..].Trim()
            : string.Empty;
        return true;
    }

    private static bool IsValidAttributeName(string name)
    {
        if (name.Length == 0 || (!char.IsLetter(name[0]) && name[0] != '_'))
            return false;
        foreach (var c in name)
        {
            if (!char.IsLetterOrDigit(c) && c != '-' && c != '_')
                return false;
        }
        return true;
    }

    // ── Table helpers ──────────────────────────────────────────────────────────

    /// <summary>
    /// Splits a string by comma, respecting double- and single-quoted values.
    /// E.g., <c>options="autoplay,loop",width=640</c> splits into
    /// <c>["options=\"autoplay,loop\"", "width=640"]</c>.
    /// </summary>
    private static List<string> SplitQuoteAware(string text)
    {
        var parts = new List<string>();
        int start = 0;
        bool inDouble = false;
        bool inSingle = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"' && !inSingle) inDouble = !inDouble;
            else if (c == '\'' && !inDouble) inSingle = !inSingle;
            else if (c == ',' && !inDouble && !inSingle)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }
        parts.Add(text[start..]);
        return parts;
    }

    /// <summary>
    /// Splits a CSV line into cells, respecting quoted fields.
    /// Commas inside double quotes are not treated as separators.
    /// </summary>
    private static List<string> SplitCsvLine(string line)
    {
        var cells = new List<string>();
        var current = new System.Text.StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++; // skip escaped quote
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"')
            {
                inQuotes = true;
            }
            else if (c == ',')
            {
                cells.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        cells.Add(current.ToString().Trim());
        return cells;
    }

    /// <summary>
    /// Splits a line by a simple delimiter character (colon for DSV, tab for TSV).
    /// </summary>
    private static List<string> SplitDelimitedLine(string line, char delimiter)
    {
        var parts = line.Split(delimiter);
        var cells = new List<string>();
        foreach (var part in parts)
            cells.Add(part.Trim());
        return cells;
    }

    /// <summary>
    /// Parses CSV/DSV/TSV table content into a TableNode.
    /// Each non-blank line is a row. Cells are separated by the format's delimiter.
    /// </summary>
    private static TableNode ParseSeparatedTableContent(string[] lines, int startIdx, int endIdx, string format, bool hasHeader, bool isAutoWidth, bool hasFooter, string? colSpec, string? stripes, string? grid, string? frame, IReadOnlyDictionary<string, string> attributes)
    {
        var columns = colSpec is not null ? ParseColumnSpec(colSpec) : null;

        // Detect header-by-blank-line
        bool headerByBlankLine = false;
        if (!hasHeader)
        {
            bool foundFirstRow = false;
            for (int i = startIdx; i < endIdx; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i]))
                {
                    if (foundFirstRow)
                    {
                        headerByBlankLine = true;
                        break;
                    }
                    continue;
                }
                if (foundFirstRow)
                    break;
                foundFirstRow = true;
            }
        }

        bool effectiveHeader = hasHeader || headerByBlankLine;
        var table = new TableNode { HasHeader = effectiveHeader, IsAutoWidth = isAutoWidth, HasFooter = hasFooter, Columns = columns, Stripes = stripes, Grid = grid, Frame = frame };

        for (int i = startIdx; i < endIdx; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;

            List<string> cellTexts;
            if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
                cellTexts = SplitCsvLine(line);
            else if (string.Equals(format, "tsv", StringComparison.OrdinalIgnoreCase))
                cellTexts = SplitDelimitedLine(line, '\t');
            else // dsv
                cellTexts = SplitDelimitedLine(line, ':');

            if (cellTexts.Count == 0) continue;

            int srcLine = i + 1;
            var lineSource = new SourceRange(new SourcePosition(srcLine, 1), new SourcePosition(srcLine, line.Length));
            var row = new TableRowNode { Source = lineSource };
            int from = 0; // each cell's text is looked for after the one before it
            foreach (var cellText in cellTexts)
            {
                var cellSource = lineSource;
                if (TextStart(line, cellText, srcLine, from) is { IsNone: false } start)
                {
                    from = start.Column - 1 + cellText.Length;
                    cellSource = new SourceRange(start, new SourcePosition(srcLine, from));
                }
                else if (cellText.Length > 0)
                    from = line.Length; // escaped quotes: this cell and the rest keep the whole line
                var cell = new TableCellNode
                {
                    Text = cellText,
                    Inlines = InlineParser.Parse(cellText, EffectiveNormalSubs(attributes), attributes),
                    Source = cellSource,
                };
                row.AddChild(cell);
            }
            table.AddChild(row);
        }

        if (table.Children.Count == 0 && effectiveHeader)
            table = new TableNode { HasHeader = false, IsAutoWidth = isAutoWidth, HasFooter = hasFooter, Columns = columns, Stripes = stripes, Grid = grid, Frame = frame };

        return table;
    }

    /// <summary>
    /// Parses the content lines between opening and closing |=== delimiters into a TableNode.
    /// Each non-blank line that contains | is treated as one table row.
    /// Cell text is split by | and inline-parsed.
    /// Supports cell span prefixes (2+|, .2+|, 2.3+|) and header detection by blank line.
    /// </summary>
    private static TableNode ParseTableContent(string[] lines, int startIdx, int endIdx, bool hasHeader, bool isAutoWidth, bool hasFooter, string? colSpec, string? stripes, string? grid, string? frame, string? format, IReadOnlyDictionary<string, string> attributes, List<Diagnostic> diagnostics, char cellSeparator = '|')
    {
        // Parse column specifications if provided.
        var columns = colSpec is not null ? ParseColumnSpec(colSpec) : null;

        // Join continuation lines into the preceding cell-starting line so
        // multi-line cell content survives. A "cell-starting" line is one
        // whose first non-whitespace characters form a valid cell-opener
        // (the separator itself, or a span/style prefix immediately before
        // the separator). Any other line is continuation of the previous
        // cell — even if it contains a `|` mid-line, because Asciidoctor's
        // grammar treats such a `|` as a separator inside the same row.
        // Intermediate blank lines are folded into the joined content so
        // an `a|` AsciiDoc cell can hold paragraphs and lists separated by
        // blank lines.
        //
        // Each effective line tracks the 1-based source-line range it spans
        // so cells (and rows) can carry SourceRange metadata for downstream
        // consumers — e.g. editor sync-scroll, hover-to-source — see #31.
        var effectiveLines = new List<EffectiveTableLine>();
        for (int i = startIdx; i < endIdx; i++)
        {
            var line = lines[i];
            int srcLine = i + 1;
            bool isBlank = string.IsNullOrWhiteSpace(line);
            bool isCellLineStart = !isBlank && IsCellLineStart(line, cellSeparator);

            if (isBlank || isCellLineStart)
            {
                effectiveLines.Add(new EffectiveTableLine(line, srcLine, srcLine));
                continue;
            }

            // Continuation: find the most recent cell-starting entry.
            int last = effectiveLines.Count - 1;
            while (last >= 0 && string.IsNullOrWhiteSpace(effectiveLines[last].Content))
                last--;

            if (last >= 0)
            {
                // Fold any intermediate (blank) entries into the cell content so
                // the resulting cell text preserves paragraph breaks for a|
                // AsciiDoc cells whose body spans a blank line.
                var sb = new System.Text.StringBuilder(effectiveLines[last].Content);
                for (int j = last + 1; j < effectiveLines.Count; j++)
                    sb.Append('\n').Append(effectiveLines[j].Content);
                sb.Append('\n').Append(line);
                effectiveLines[last] = new EffectiveTableLine(sb.ToString(), effectiveLines[last].StartLine, srcLine);
                if (effectiveLines.Count > last + 1)
                    effectiveLines.RemoveRange(last + 1, effectiveLines.Count - last - 1);
            }
            else
            {
                effectiveLines.Add(new EffectiveTableLine(line, srcLine, srcLine));
            }
        }

        // Detect header-by-blank-line: an implicit header exists only when the
        // very first content of the table body is a row (no leading blanks)
        // immediately followed by a blank line. A blank line *before* the first
        // row means there is no implicit header — Asciidoctor's rule.
        bool headerByBlankLine = false;
        if (!hasHeader)
        {
            bool foundFirstRow = false;
            bool sawLeadingBlank = false;
            for (int i = 0; i < effectiveLines.Count; i++)
            {
                var line = effectiveLines[i].Content;
                if (string.IsNullOrWhiteSpace(line))
                {
                    if (foundFirstRow)
                    {
                        headerByBlankLine = true;
                        break;
                    }
                    sawLeadingBlank = true;
                    continue;
                }
                if (!line.Contains(cellSeparator)) continue;
                if (sawLeadingBlank)
                    break; // leading blank → no implicit header
                if (foundFirstRow)
                    break; // second content row before blank line — no header
                foundFirstRow = true;
            }
        }

        bool effectiveHeader = hasHeader || headerByBlankLine;

        var table = new TableNode { HasHeader = effectiveHeader, IsAutoWidth = isAutoWidth, HasFooter = hasFooter, Columns = columns, Stripes = stripes, Grid = grid, Frame = frame };

        // Determine column count from colSpec if available.
        int colCount = columns?.Count ?? 0;

        // Collect all cells from all lines, tagged with the source range of
        // the effective line they came from.
        var allCells = new List<CellInfo>();
        for (int i = 0; i < effectiveLines.Count; i++)
        {
            var eff = effectiveLines[i];
            if (string.IsNullOrWhiteSpace(eff.Content)) continue;
            if (!eff.Content.Contains(cellSeparator)) continue;

            var cellInfos = ParseTableCellsWithSpans(eff.Content, cellSeparator);
            var cellSource = MakeRowSource(eff, lines);
            for (int j = 0; j < cellInfos.Count; j++)
                cellInfos[j] = cellInfos[j] with
                {
                    // Promote the buffer-relative per-cell span to absolute document
                    // coordinates. The effective-line buffer begins at column 1 of its
                    // first physical line, so only the line component shifts (issue #45).
                    Source = ShiftRangeByLine(cellInfos[j].Source, eff.StartLine),
                    RowSource = cellSource,
                    RowSpanSource = ShiftRangeByLine(cellInfos[j].RowSpanSource, eff.StartLine),
                };
            allCells.AddRange(cellInfos);
        }

        // When no cols attribute but a header row was detected, infer column count
        // from the header row. This matches Asciidoctor behavior where the first row
        // (followed by a blank line) defines the column count.
        if (colCount == 0 && effectiveHeader && allCells.Count > 0)
        {
            // Find how many columns the cells on the first content line (the header) cover.
            int firstLineCount = 0;
            for (int i = 0; i < effectiveLines.Count; i++)
            {
                var line = effectiveLines[i].Content;
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (!line.Contains(cellSeparator)) continue;
                firstLineCount = Math.Min(MaxTableColumns, ParseTableCellsWithSpans(line, cellSeparator).Sum(c => c.ColSpan));
                break;
            }
            if (firstLineCount > 1)
                colCount = firstLineCount;
        }

        // Use column-aware row grouping when column count is known
        // and the cells cover at least one row of them.
        bool useColumnGrouping = colCount > 0 && allCells.Sum(c => (long)c.ColSpan) >= colCount;

        if (useColumnGrouping)
        {
            // Column-aware: distribute cells into rows based on column count,
            // accounting for column spans and row spans.
            // activeRowSpans[col] tracks how many more rows a cell at that column occupies.
            var activeRowSpans = new int[colCount];
            // The cell (index in allCells) whose row span holds each column; the first cell of the row being filled.
            var spanningCell = new int[colCount];
            int rowFirstCell = 0, cellIndex = -1;
            var currentRow = new TableRowNode();
            // The row span is the union of the row-wide source of every effective
            // line that contributed a cell to the row — the cells themselves now
            // carry their own narrower per-cell spans (issue #45), so the row span
            // is composed separately rather than derived from the cells.
            var currentRowSource = SourceRange.None;
            int colsUsed = 0;

            // Account for columns already occupied by rowspans from previous rows.
            for (int c = 0; c < colCount; c++)
            {
                if (activeRowSpans[c] > 0)
                    colsUsed++;
            }

            foreach (var info in allCells)
            {
                cellIndex++;
                // Skip columns occupied by active rowspans.
                while (colsUsed < colCount && activeRowSpans[colsUsed] > 0)
                    colsUsed++;

                var colStyle = columns is not null && colsUsed < columns.Count ? columns[colsUsed].Style : null;
                currentRow.AddChild(CreateTableCell(ApplyColumnStyle(info, colStyle), attributes));
                currentRowSource = UnionRange(currentRowSource, info.RowSource);

                // Record rowspan for this cell's columns.
                if (info.RowSpan > 1)
                {
                    for (int c = colsUsed; c < colsUsed + info.ColSpan && c < colCount; c++)
                    {
                        activeRowSpans[c] = info.RowSpan;
                        spanningCell[c] = cellIndex;
                    }
                }

                colsUsed += info.ColSpan;

                // Skip any trailing columns held by active rowspans from earlier
                // rows: those slots are already filled for this row, so the row
                // is complete once they are the only thing left. Without this, a
                // rowspan in a non-last column (e.g. `.3+|` in column 2 of a
                // 2-column table) leaves `colsUsed < colCount`, the row is never
                // closed, and the next source row's cells get packed into it —
                // collapsing rows and dropping trailing cells (issue #41).
                while (colsUsed < colCount && activeRowSpans[colsUsed] > 0)
                    colsUsed++;

                if (colsUsed >= colCount)
                {
                    currentRow.Source = currentRowSource;
                    table.AddChild(currentRow);
                    currentRow = new TableRowNode();
                    currentRowSource = SourceRange.None;
                    rowFirstCell = cellIndex + 1;
                    // Decrement active rowspans for the next row.
                    // Do NOT pre-count occupied columns — the while loop at
                    // cell placement time handles skipping occupied slots.
                    colsUsed = 0;
                    for (int c = 0; c < colCount; c++)
                    {
                        if (activeRowSpans[c] > 0)
                            activeRowSpans[c]--;
                    }
                    // Pre-skip any leading columns occupied by rowspans.
                    while (colsUsed < colCount && activeRowSpans[colsUsed] > 0)
                        colsUsed++;
                }
            }
            if (currentRow.Children.Count > 0)
            {
                // Count columns not occupied by active rowspans — these must be
                // filled by cells in this row.  If the row has fewer cells than
                // available slots, it is incomplete and is dropped (matching
                // Asciidoctor's "dropping cells from incomplete row" behavior).
                int availableSlots = 0;
                for (int c = 0; c < colCount; c++)
                {
                    if (activeRowSpans[c] <= 0)
                        availableSlots++;
                }
                int actualCells = 0;
                foreach (var c in currentRow.Children)
                {
                    if (c is TableCellNode tc)
                        actualCells += tc.ColSpan;
                }
                if (actualCells >= availableSlots)
                {
                    currentRow.Source = currentRowSource;
                    table.AddChild(currentRow);
                }
                else
                {
                    // The table ended before this row filled all its columns. We drop
                    // the incomplete row (matching Asciidoctor's recovery) but, unlike
                    // before, tell the author their table is malformed (#58).
                    int line = currentRowSource.IsNone ? endIdx + 1 : currentRowSource.Start.Line;
                    diagnostics.Add(new Diagnostic(
                        DiagnosticSeverity.Warning,
                        $"Table ended with an incomplete row: expected {availableSlots} cell(s) but found {actualCells}; dropping the incomplete row",
                        new SourceRange(new SourcePosition(line, 1), new SourcePosition(line, 1))));
                }
            }

            // A row span that still owes rows when the table ends: the rows it counts on do not
            // exist, so the cells after it were placed in the wrong columns. Cells of a row cut
            // short are not in the table, and their spans are not reported.
            var reported = new HashSet<int>();
            for (int c = 0; c < colCount; c++)
            {
                if (activeRowSpans[c] <= 0 || spanningCell[c] >= rowFirstCell && currentRow.Children.Count > 0 || !reported.Add(spanningCell[c]))
                    continue;
                var spanning = allCells[spanningCell[c]];
                if (spanning.RowSpanSource.IsNone) continue;
                int owed = activeRowSpans[c];
                diagnostics.Add(new Diagnostic(
                    DiagnosticSeverity.Warning,
                    $"A cell spans {spanning.RowSpan} rows, but the table has only {spanning.RowSpan - owed} row(s) from it: the span runs {owed} row(s) past the end",
                    spanning.RowSpanSource));
            }
        }
        else
        {
            // Original behavior: each line is a row.
            for (int i = 0; i < effectiveLines.Count; i++)
            {
                var eff = effectiveLines[i];
                if (string.IsNullOrWhiteSpace(eff.Content)) continue;
                if (!eff.Content.Contains(cellSeparator)) continue;

                var cellInfos = ParseTableCellsWithSpans(eff.Content, cellSeparator);
                if (cellInfos.Count == 0) continue;

                var cellSource = MakeRowSource(eff, lines);
                var row = new TableRowNode();
                int colIdx = 0;
                foreach (var info in cellInfos)
                {
                    var colStyle = columns is not null && colIdx < columns.Count ? columns[colIdx].Style : null;
                    // Each cell carries its own absolute content span (issue #45);
                    // the row keeps the full row-wide span below.
                    var tagged = info with { Source = ShiftRangeByLine(info.Source, eff.StartLine) };
                    row.AddChild(CreateTableCell(ApplyColumnStyle(tagged, colStyle), attributes));
                    colIdx += info.ColSpan;
                }
                row.Source = cellSource;
                table.AddChild(row);
            }
        }

        // HasHeader only meaningful when there is at least one row.
        if (table.Children.Count == 0 && effectiveHeader)
            table = new TableNode { HasHeader = false, IsAutoWidth = isAutoWidth, HasFooter = hasFooter, Columns = columns, Stripes = stripes, Grid = grid, Frame = frame };

        return table;
    }

    /// <summary>
    /// Creates a <see cref="TableCellNode"/> from a <see cref="CellInfo"/>.
    /// When the cell style is <see cref="TableCellStyle.AsciiDoc"/>, the cell text is parsed
    /// as block-level AsciiDoc and the resulting blocks are added as children.
    /// </summary>
    /// <summary>
    /// Returns <paramref name="info"/> with the column's default style applied when the cell has no
    /// style of its own (a cell's own <c>a|</c>/<c>l|</c>/… prefix always wins).
    /// </summary>
    private static CellInfo ApplyColumnStyle(CellInfo info, TableCellStyle? columnStyle)
        => columnStyle is not null && info.ContentStyle == TableCellStyle.Default
            ? info with { ContentStyle = columnStyle.Value }
            : info;

    private static TableCellNode CreateTableCell(CellInfo info, IReadOnlyDictionary<string, string> attributes)
    {
        if (info.ContentStyle == TableCellStyle.AsciiDoc)
        {
            var innerResult = BlockParser.Parse(info.Text.Trim(), attributes);
            var cellNode = new TableCellNode
            {
                Text = info.Text,
                Inlines = [],
                ColSpan = info.ColSpan,
                RowSpan = info.RowSpan,
                Alignment = info.Alignment,
                VerticalAlignment = info.VerticalAlignment,
                ContentStyle = TableCellStyle.AsciiDoc,
                Source = info.Source,
            };
            // The nested parse numbers its blocks from the cell text's own (1,1).
            // Promote them to absolute document coordinates so an a| cell's child
            // blocks carry real provenance instead of cell-relative lines (issue #45).
            // The cell's content begins at info.Source.Start (its first content char).
            var origin = info.Source.Start;
            foreach (var child in innerResult.Document.Children)
            {
                ShiftNodeSourceToAbsolute(child, origin);
                cellNode.AddChild(child);
            }
            return cellNode;
        }

        return new TableCellNode
        {
            Text    = info.Text,
            Inlines = InlineParser.Parse(info.Text, EffectiveNormalSubs(attributes), attributes),
            ColSpan = info.ColSpan,
            RowSpan = info.RowSpan,
            Alignment = info.Alignment,
            VerticalAlignment = info.VerticalAlignment,
            ContentStyle = info.ContentStyle,
            Source  = info.Source,
        };
    }

    /// <summary>
    /// One entry in the table-content "effective lines" buffer:
    /// the joined string (after folding continuation lines) plus the
    /// 1-based source-line range from which it was built.
    /// </summary>
    private readonly record struct EffectiveTableLine(string Content, int StartLine, int EndLine);

    /// <summary>
    /// Builds a <see cref="SourceRange"/> spanning the given effective line's
    /// source-line range. Columns 1..lastLineLength so the range covers the
    /// full content of the original lines.
    /// </summary>
    private static SourceRange MakeRowSource(EffectiveTableLine eff, string[] lines)
    {
        int endCol = eff.EndLine - 1 < lines.Length && eff.EndLine - 1 >= 0
            ? lines[eff.EndLine - 1].Length
            : 1;
        return new SourceRange(new SourcePosition(eff.StartLine, 1), new SourcePosition(eff.EndLine, endCol));
    }

    /// <summary>
    /// Maps a 0-based character <paramref name="offset"/> within
    /// <paramref name="content"/> to a 1-based <see cref="SourcePosition"/>
    /// RELATIVE to that buffer (line 1, column 1 at the start), counting the
    /// embedded newlines that fold multi-line table cells into one buffer.
    /// </summary>
    private static SourcePosition RelativePositionAt(string content, int offset)
    {
        if (offset < 0) offset = 0;
        if (offset > content.Length) offset = content.Length;
        int line = 1;
        int lineStart = 0;
        for (int k = 0; k < offset; k++)
        {
            if (content[k] == '\n')
            {
                line++;
                lineStart = k + 1;
            }
        }
        return new SourcePosition(line, offset - lineStart + 1);
    }

    /// <summary>
    /// Shifts a buffer-relative <see cref="SourceRange"/> to absolute document
    /// coordinates when the buffer begins at column 1 of <paramref name="startLine"/>
    /// — the case for a table effective-line buffer, whose first physical line
    /// starts at the document's column 1. Only the line component shifts; columns
    /// are already absolute. <see cref="SourceRange.None"/> passes through.
    /// </summary>
    private static SourceRange ShiftRangeByLine(SourceRange relative, int startLine)
    {
        if (relative.IsNone) return relative;
        int delta = startLine - 1;
        return new SourceRange(
            new SourcePosition(relative.Start.Line + delta, relative.Start.Column),
            new SourcePosition(relative.End.Line + delta, relative.End.Column));
    }

    /// <summary>Returns the smallest range covering both inputs; ignores <see cref="SourceRange.None"/>.</summary>
    private static SourceRange UnionRange(SourceRange a, SourceRange b)
    {
        if (a.IsNone) return b;
        if (b.IsNone) return a;
        var start = a.Start <= b.Start ? a.Start : b.Start;
        var end = a.End >= b.End ? a.End : b.End;
        return new SourceRange(start, end);
    }

    /// <summary>
    /// Recursively promotes a node's (and its block children's) <see cref="AstNode.Source"/>
    /// from a cell-text-relative position to absolute document coordinates, given the
    /// absolute position of the cell text's relative <c>(1,1)</c>. Inline source ranges are
    /// intentionally left buffer-relative — that is the parser's contract, and downstream
    /// layout promotes them per block (issue #38). Used for AsciiDoc (<c>a|</c>) cells.
    /// </summary>
    private static void ShiftNodeSourceToAbsolute(AstNode node, SourcePosition origin)
    {
        node.Source = ShiftRangeByOrigin(node.Source, origin);
        if (node is ListItemNode listItem)
            listItem.ContentStart = ShiftPositionByOrigin(listItem.ContentStart, origin);
        else if (node is AdmonitionNode admonition)
            admonition.ContentStart = ShiftPositionByOrigin(admonition.ContentStart, origin);
        else if (node is DescriptionItemNode descItem)
            descItem.DescriptionStart = ShiftPositionByOrigin(descItem.DescriptionStart, origin);
        foreach (var child in node.Children)
            ShiftNodeSourceToAbsolute(child, origin);
    }

    /// <summary>
    /// Position of <paramref name="text"/> in <paramref name="line"/>, searching from
    /// <paramref name="from"/> (0-based, past any marker). None when empty or not found.
    /// </summary>
    private static SourcePosition TextStart(string line, string text, int lineNumber, int from)
    {
        if (text.Length == 0 || from > line.Length) return SourcePosition.None;
        int idx = line.IndexOf(text, from, StringComparison.Ordinal);
        return idx < 0 ? SourcePosition.None : new SourcePosition(lineNumber, idx + 1);
    }

    /// <summary>
    /// Shifts a buffer-relative <see cref="SourceRange"/> to absolute coordinates given the
    /// absolute position of the buffer's relative <c>(1,1)</c>. The origin column composes
    /// only on the buffer's first line; continuation lines start at the document's column 1,
    /// so their relative column is already absolute. Mirrors the layout's <c>ToAbsolute</c>.
    /// </summary>
    private static SourceRange ShiftRangeByOrigin(SourceRange relative, SourcePosition origin)
    {
        if (relative.IsNone || origin.IsNone) return relative;
        return new SourceRange(ShiftPositionByOrigin(relative.Start, origin), ShiftPositionByOrigin(relative.End, origin));
    }

    private static SourcePosition ShiftPositionByOrigin(SourcePosition p, SourcePosition origin)
    {
        if (p.IsNone) return p;
        int line = origin.Line + (p.Line - 1);
        int column = p.Line == 1 ? origin.Column + (p.Column - 1) : p.Column;
        return new SourcePosition(line, column);
    }

    /// <summary>
    /// Parses a [cols="..."] attribute value into a list of column specs.
    /// Supports: "3*" (3 equal columns), "1,2,3" (proportional), "&lt;1,&gt;2,^3" (with alignment).
    /// </summary>
    private static List<TableColumnSpec> ParseColumnSpec(string spec)
    {
        var columns = new List<TableColumnSpec>();

        if (string.IsNullOrWhiteSpace(spec))
            return columns;

        // A number alone is that many equal columns.
        if (int.TryParse(spec.Trim(), out var equal) && equal > 0)
            spec = equal + "*";

        // Comma-separated: each entry is an optional repeat-multiplier (N*)
        // followed by an optional alignment + optional width. "N*<spec>" expands
        // to N copies of <spec> (the default spec when <spec> is omitted):
        // "3*" -> three default columns, "2*2" -> two width-2 columns,
        // "2*^1" -> two centre-aligned width-1 columns. An empty entry
        // (e.g. "1,,1") is one column with the default spec.
        var parts = spec.Split(spec.Contains(',') ? ',' : ';');
        foreach (var part in parts)
        {
            var p = part.Trim();

            int repeat = 1;
            int star = p.IndexOf('*');
            if (star > 0 && int.TryParse(p.Substring(0, star), out int rep) && rep > 0)
            {
                repeat = rep;
                p = p.Substring(star + 1);
            }

            // Cap the total column count. An unbounded "N*" repeat (e.g. cols="200000000*")
            // would otherwise allocate columns — and a matching int[colCount] downstream —
            // until the process runs out of memory. Real tables never approach this limit.
            for (int r = 0; r < repeat && columns.Count < MaxTableColumns; r++)
                columns.Add(ParseSingleColumnSpec(p));
        }

        return columns;
    }

    /// <summary>
    /// Upper bound on the number of table columns. Guards against an adversarial
    /// <c>[cols="N*"]</c> repeat multiplier or <c>N+|</c> span driving unbounded allocation (OOM).
    /// </summary>
    private const int MaxTableColumns = 1000;

    /// <summary>
    /// Parses a single column spec part ("optional-alignment + optional-width",
    /// e.g. "^2", ".&gt;1", "3") into a <see cref="TableColumnSpec"/>. An empty or
    /// width-less part yields the default width of 1.
    /// </summary>
    private static TableColumnSpec ParseSingleColumnSpec(string p)
    {
        var horizAlign = TableAlignment.Left;
        var vertAlign = TableVerticalAlignment.Top;
        int parseIdx = 0;

        // Horizontal alignment prefix
        if (parseIdx < p.Length && p[parseIdx] is '<' or '>' or '^')
        {
            horizAlign = p[parseIdx] switch
            {
                '>' => TableAlignment.Right,
                '^' => TableAlignment.Center,
                _ => TableAlignment.Left,
            };
            parseIdx++;
        }

        // Vertical alignment prefix: .< .> .^
        if (parseIdx + 1 < p.Length && p[parseIdx] == '.' && p[parseIdx + 1] is '<' or '>' or '^')
        {
            vertAlign = p[parseIdx + 1] switch
            {
                '>' => TableVerticalAlignment.Bottom,
                '^' => TableVerticalAlignment.Middle,
                _ => TableVerticalAlignment.Top,
            };
            parseIdx += 2;
        }

        var widthStr = p.Substring(parseIdx);

        // Trailing style letter (a/e/h/l/m/s, or 'd' for default), e.g. "2a" → width 2, AsciiDoc.
        TableCellStyle? columnStyle = null;
        if (widthStr.Length > 0)
        {
            char last = widthStr[^1];
            if (CellStyleLetters.TryGetValue(last, out var cs))
            {
                columnStyle = cs;
                widthStr = widthStr[..^1];
            }
            else if (last == 'd')
            {
                widthStr = widthStr[..^1]; // explicit default style: recognised, no styling
            }
        }

        int width = 1;
        // "20%" is a percentage width; Asciidoctor uses the number as the column's weight.
        if (widthStr.EndsWith("%", StringComparison.Ordinal)) widthStr = widthStr[..^1];
        if (widthStr.Length > 0 && int.TryParse(widthStr, out int parsed) && parsed > 0)
            width = parsed;

        return new TableColumnSpec { Width = width, Alignment = horizAlign, VerticalAlignment = vertAlign, Style = columnStyle };
    }

    /// <summary>
    /// Extracts the value of a named quoted attribute from an attribute list string.
    /// For example, from <c>cols="1,2,1", options="header"</c> with name <c>cols</c>,
    /// returns <c>1,2,1</c>.
    /// </summary>
    private static string? ExtractQuotedAttribute(string attributeList, string name)
    {
        var searchFor = name + "=\"";
        int idx = 0;
        while (idx < attributeList.Length)
        {
            int pos = attributeList.IndexOf(searchFor, idx, StringComparison.Ordinal);
            if (pos < 0)
                return null;

            // Ensure it's at start or preceded by whitespace/comma (not part of another attribute name)
            if (pos > 0)
            {
                char before = attributeList[pos - 1];
                if (before != ' ' && before != ',' && before != '\t')
                {
                    idx = pos + 1;
                    continue;
                }
            }

            int valueStart = pos + searchFor.Length;
            int closeQuote = attributeList.IndexOf('"', valueStart);
            if (closeQuote < 0)
                return null;

            return attributeList[valueStart..closeQuote];
        }

        return null;
    }

    // ── Block macro helpers ─────────────────────────────────────────────────

    /// <summary>
    /// Tries to parse a block macro from a line: <c>name::target[content]</c>.
    /// Currently supports only <c>image::target[alt]</c>.
    /// Returns true and sets <paramref name="node"/> for known macros.
    /// When the line matches the macro pattern but the name is unrecognized,
    /// returns false and sets <paramref name="unknownMacroName"/>.
    /// </summary>
    private static bool TryParseBlockMacro(string line, out AstNode? node, out string? unknownMacroName, BlockAttributes meta, IReadOnlyList<TocEntry> tocEntries)
    {
        node = null;
        unknownMacroName = null;

        // Must contain :: and []
        int doubleColon = line.IndexOf("::", StringComparison.Ordinal);
        if (doubleColon < 1) return false; // need at least one char for name

        int openBracket = line.IndexOf('[', doubleColon + 2);
        if (openBracket < 0) return false;

        // Closing bracket must be last char on line (trimmed).
        int trimmedLen = TextUtility.TrimmedEndLength(line);
        if (trimmedLen == 0 || line[trimmedLen - 1] != ']') return false;

        int closeBracket = trimmedLen - 1;
        if (closeBracket <= openBracket) return false;

        var macroName = line[..doubleColon];
        var target = line[(doubleColon + 2)..openBracket];
        var bracketContent = line[(openBracket + 1)..closeBracket];

        if (macroName == "toc")
        {
            // toc::[] is a placement marker for the TOC when :toc: macro is set.
            node = new TocNode { Placement = TocPlacement.Macro, Entries = tocEntries };
            return true;
        }

        if (macroName == "image")
        {
            var imgAttrs = ParseImageAttributes(bracketContent);
            // Asciidoctor maps align=center → text-center role and float=left → left role.
            var imgRoles = BuildImageAlignmentRoles(imgAttrs.Align ?? meta.Named.GetValueOrDefault("align"),
                imgAttrs.Float ?? meta.Named.GetValueOrDefault("float"));
            node = new BlockImageNode
            {
                Target = target,
                Alt = imgAttrs.Alt.Length > 0 ? imgAttrs.Alt : meta.Named.GetValueOrDefault("alt") ?? meta.Style ?? "",
                Title = imgAttrs.Title ?? meta.Title,
                Width = imgAttrs.Width ?? meta.Named.GetValueOrDefault("width"),
                Height = imgAttrs.Height ?? meta.Named.GetValueOrDefault("height"),
                Link = imgAttrs.Link ?? meta.Named.GetValueOrDefault("link"),
                Roles = imgRoles,
            };
            return true;
        }

        if (macroName is "video" or "audio")
        {
            // Parse named attributes from bracket content using simple key=value splitting.
            // We don't use BlockAttributes.Parse here because it has shorthand parsing
            // (e.g., treating '.' in values like 'poster=thumb.png' as role markers).
            var namedAttrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var positionalArgs = new List<string>();
            var inlineOptions = new List<string>();
            if (bracketContent.Length > 0)
            {
                // Split by comma but respect quoted values (e.g., options="autoplay,loop")
                foreach (var part in SplitQuoteAware(bracketContent))
                {
                    var trimmed = part.Trim();
                    var eqIdx = trimmed.IndexOf('=');
                    if (eqIdx > 0)
                    {
                        var key = trimmed[..eqIdx].Trim();
                        var val = trimmed[(eqIdx + 1)..].Trim();
                        // Strip surrounding quotes if present.
                        if (val.Length >= 2 && ((val[0] == '"' && val[^1] == '"') || (val[0] == '\'' && val[^1] == '\'')))
                            val = val[1..^1];
                        namedAttrs[key] = val;
                    }
                    else if (trimmed.Length > 0 && trimmed[0] == '%')
                    {
                        // Inline options: %autoplay%loop%controls
                        for (int oi = 0; oi < trimmed.Length; )
                        {
                            if (trimmed[oi] == '%')
                            {
                                oi++;
                                int start = oi;
                                while (oi < trimmed.Length && trimmed[oi] != '%') oi++;
                                if (oi > start)
                                    inlineOptions.Add(trimmed[start..oi]);
                            }
                            else oi++;
                        }
                    }
                    else if (trimmed.Length > 0)
                    {
                        positionalArgs.Add(trimmed);
                    }
                }
            }

            // Handle options="autoplay,loop" named attribute → split into inlineOptions
            if (namedAttrs.TryGetValue("options", out var optionsVal))
            {
                foreach (var opt in optionsVal.Split(','))
                {
                    var trimmedOpt = opt.Trim();
                    if (trimmedOpt.Length > 0)
                        inlineOptions.Add(trimmedOpt);
                }
            }

            bool HasOption(string name) =>
                meta.HasOption(name) ||
                inlineOptions.Contains(name) ||
                positionalArgs.Exists(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));

            if (macroName == "video")
            {
                // Detect youtube/vimeo as positional arg: video::id[youtube]
                string? provider = HasOption("youtube") ? "youtube"
                    : HasOption("vimeo") ? "vimeo" : null;
                node = new VideoNode
                {
                    Target = target,
                    Provider = provider,
                    Width = namedAttrs.GetValueOrDefault("width"),
                    Height = namedAttrs.GetValueOrDefault("height"),
                    Poster = namedAttrs.GetValueOrDefault("poster"),
                    Autoplay = HasOption("autoplay"),
                    Loop = HasOption("loop"),
                    Controls = !HasOption("nocontrols"),
                };
            }
            else
            {
                node = new AudioNode
                {
                    Target = target,
                    Width = namedAttrs.GetValueOrDefault("width"),
                    Autoplay = HasOption("autoplay"),
                    Loop = HasOption("loop"),
                    Controls = !HasOption("nocontrols"),
                };
            }

            return true;
        }

        if (macroName == "index")
        {
            node = new IndexNode();
            return true;
        }

        // include:: is a preprocessor directive, not a block macro.
        // Don't flag it as unknown — it's handled by IncludeExpander.
        if (macroName == "include")
            return false;

        // Pattern matched but macro name is unrecognized.
        unknownMacroName = macroName;
        return false;
    }

    /// <summary>
    /// Parses image macro bracket content into structured attributes.
    /// Supports positional (<c>image::target[alt,width,height]</c>) and named
    /// (<c>image::target[alt=text,width=200,link=url]</c>) forms.
    /// </summary>
    internal static ImageAttributes ParseImageAttributes(string bracketContent)
    {
        if (bracketContent.Length == 0)
            return new ImageAttributes { Alt = "" };

        if (bracketContent.IndexOf(',') < 0 && !ImageAttributeName.IsMatch(bracketContent))
            return new ImageAttributes { Alt = bracketContent };

        string? alt = null, width = null, height = null, link = null, align = null, floatVal = null, title = null;
        var positional = new List<string>();

        foreach (var part in SplitQuotedParts(bracketContent))
        {
            var trimmed = part.Trim();
            var eqIdx = trimmed.IndexOf('=');
            if (eqIdx > 0 && trimmed[0] != '"')
            {
                var key = trimmed[..eqIdx].Trim().ToLowerInvariant();
                var value = trimmed[(eqIdx + 1)..].Trim().Trim('"');
                switch (key)
                {
                    case "alt": alt = value; break;
                    case "width": width = value; break;
                    case "height": height = value; break;
                    case "link": link = value; break;
                    case "align": align = value; break;
                    case "float": floatVal = value; break;
                    case "title": title = value; break;
                }
            }
            else
            {
                positional.Add(trimmed.Length > 1 && trimmed[0] == '"' && trimmed[^1] == '"' ? trimmed[1..^1] : trimmed);
            }
        }

        // Positional order: alt (1st), width (2nd), height (3rd)
        alt ??= positional.Count > 0 ? positional[0] : "";
        width ??= positional.Count > 1 ? positional[1] : null;
        height ??= positional.Count > 2 ? positional[2] : null;

        return new ImageAttributes { Alt = alt, Width = width, Height = height, Link = link, Align = align, Float = floatVal, Title = title };
    }

    /// <summary>One attribute alone, as <c>width=200</c>; other words with an equals sign in them are the alternative text.</summary>
    private static readonly Regex ImageAttributeName = new(@"^\s*(alt|width|height|link|align|float|title)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// The parts between the commas of <paramref name="text"/>. A quote that opens a part or a value keeps the
    /// commas up to the one that closes it; any other is a character like the rest (<c>3" pipe, 200</c>).
    /// </summary>
    private static List<string> SplitQuotedParts(string text)
    {
        var parts = new List<string>();
        int start = 0;
        char before = ','; // the last one that is not a space
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == ',')
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
            else if (text[i] == '"' && before is (',' or '=') && text.IndexOf('"', i + 1) is > 0 and var close)
            {
                i = close;
            }
            if (text[i] != ' ') before = text[i];
        }
        parts.Add(text[start..]);
        return parts;
    }

    /// <summary>Parsed image macro attributes.</summary>
    internal readonly struct ImageAttributes
    {
        public string Alt { get; init; }
        public string? Width { get; init; }
        public string? Height { get; init; }
        public string? Link { get; init; }
        public string? Align { get; init; }
        public string? Float { get; init; }
        public string? Title { get; init; }
    }

    /// <summary>
    /// Builds the role list for an image's alignment/float attributes, matching
    /// Asciidoctor's mapping: <c>align=center</c> → <c>text-center</c>; <c>float=left</c> → <c>left</c>.
    /// </summary>
    internal static IReadOnlyList<string> BuildImageAlignmentRoles(string? align, string? floatVal)
    {
        if (string.IsNullOrEmpty(align) && string.IsNullOrEmpty(floatVal))
            return Array.Empty<string>();
        var roles = new List<string>(2);
        if (!string.IsNullOrEmpty(align))
            roles.Add("text-" + align!.Trim().ToLowerInvariant());
        if (!string.IsNullOrEmpty(floatVal))
            roles.Add(floatVal!.Trim().ToLowerInvariant());
        return roles;
    }

    /// <summary>
    /// Holds parsed cell info including span and alignment metadata.
    /// <c>Source</c> is the per-cell source range covering the cell's own content
    /// span — from its first content character to its last — rather than the whole
    /// row (issue #45). <see cref="ParseTableCellsWithSpans"/> populates it RELATIVE
    /// to the line buffer it was given; <see cref="ParseTableContent"/> shifts it to
    /// absolute document coordinates. <c>RowSource</c> carries the row-wide span
    /// (used to compose the owning row's <see cref="AstNode.Source"/>). Both default
    /// to <see cref="SourceRange.None"/> for callers that don't track line numbers.
    /// </summary>
    private readonly record struct CellInfo(string Text, int ColSpan, int RowSpan, TableAlignment? Alignment, TableCellStyle ContentStyle = TableCellStyle.Default, SourceRange Source = default, SourceRange RowSource = default, SourceRange RowSpanSource = default)
    {
        public TableVerticalAlignment? VerticalAlignment { get; init; }
    }

    private static readonly Dictionary<char, TableCellStyle> CellStyleLetters = new()
    {
        ['a'] = TableCellStyle.AsciiDoc,
        ['e'] = TableCellStyle.Emphasis,
        ['h'] = TableCellStyle.Header,
        ['l'] = TableCellStyle.Literal,
        ['m'] = TableCellStyle.Monospace,
        ['s'] = TableCellStyle.Strong,
    };

    /// <summary>
    /// Splits a table row line by the cell separator into cell info values with span support.
    /// In AsciiDoc, span prefixes appear immediately before the separator:
    /// <c>2+|content</c> (colspan), <c>.2+|content</c> (rowspan), <c>2.3+|content</c> (both).
    /// For the first cell, the prefix is before the first separator.
    /// For subsequent cells, the prefix is between the previous cell content (whitespace) and the separator.
    /// </summary>
    private static List<CellInfo> ParseTableCellsWithSpans(string line, char separator = '|')
    {
        var cells = new List<CellInfo>();

        // Find all separator positions. A backslash-escaped separator (\|) is
        // literal cell content, not a cell boundary.
        var pipePositions = new List<int>();
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == separator && !(i > 0 && line[i - 1] == '\\'))
                pipePositions.Add(i);
        }

        if (pipePositions.Count == 0) return cells;

        // For each pipe: the spec right before it, and where that spec starts
        // (the pipe itself when there is none): the cell before ends there.
        var specs = new CellSpec[pipePositions.Count];
        var specStarts = new int[pipePositions.Count];
        for (int p = 0; p < pipePositions.Count; p++)
        {
            int pipe = pipePositions[p];
            int from = p == 0 ? 0 : pipePositions[p - 1] + 1;
            if (TryFindCellSpec(line, from, pipe, atLineStart: p == 0, out specs[p], out specStarts[p])) continue;
            specs[p] = new CellSpec(1, 1, null, null, TableCellStyle.Default);
            specStarts[p] = pipe;
        }

        // Build cells
        for (int p = 0; p < pipePositions.Count; p++)
        {
            var spec = specs[p];

            // Cell content: from this pipe+1 to end-of-line or start of next cell's spec
            int contentStart = pipePositions[p] + 1;
            int contentEnd = p + 1 < pipePositions.Count ? specStarts[p + 1] : line.Length;

            if (contentEnd < contentStart)
                contentEnd = contentStart;

            var content = line.AsSpan(contentStart, contentEnd - contentStart).Trim();
            var contentStr = content.ToString();
            // Unescape literal separators (\| -> |) now that splitting is done.
            if (contentStr.IndexOf('\\') >= 0)
                contentStr = contentStr.Replace("\\" + separator, separator.ToString());

            // Per-cell source span (issue #45): the trimmed content's own range
            // within this line buffer, so each cell reports a distinct range
            // instead of the whole row. Offsets are buffer-relative here; the
            // caller shifts them to absolute document coordinates. An empty cell
            // collapses to a point right after its opening separator.
            int trimStart = contentStart;
            while (trimStart < contentEnd && char.IsWhiteSpace(line[trimStart]))
                trimStart++;
            int trimEnd = contentEnd;
            while (trimEnd > trimStart && char.IsWhiteSpace(line[trimEnd - 1]))
                trimEnd--;
            SourceRange cellRange;
            if (trimEnd > trimStart)
            {
                cellRange = new SourceRange(RelativePositionAt(line, trimStart), RelativePositionAt(line, trimEnd - 1));
            }
            else
            {
                var pt = RelativePositionAt(line, contentStart);
                cellRange = new SourceRange(pt, pt);
            }

            // The row span's own text (".N+"), which comes first in the spec, for an editor to change.
            var rowSpanRange = SourceRange.None;
            if (spec.RowSpan > 1 && line.IndexOf('.', specStarts[p], pipePositions[p] - specStarts[p]) is >= 0 and var dot)
                rowSpanRange = new SourceRange(RelativePositionAt(line, dot), RelativePositionAt(line, line.IndexOf('+', dot)));

            cells.Add(new CellInfo(contentStr, spec.ColSpan, spec.RowSpan, spec.Alignment, spec.Style, cellRange, RowSpanSource: rowSpanRange) { VerticalAlignment = spec.VerticalAlignment });
        }

        return cells;
    }

    /// <summary>What stands right before a cell's separator: a span, an alignment, a style; each optional.</summary>
    private readonly record struct CellSpec(int ColSpan, int RowSpan, TableAlignment? Alignment, TableVerticalAlignment? VerticalAlignment, TableCellStyle Style);

    /// <summary>
    /// Finds the spec of the cell whose separator is at <paramref name="pipe"/>, in the text from
    /// <paramref name="from"/>. As in Asciidoctor, a spec touches its separator and follows whitespace:
    /// in <c>| e | f</c>, <c>|e|f</c> and <c>| 2+ | f</c> the text before the second separator is
    /// content. At the start of a line the spec is all there is before the separator.
    /// </summary>
    private static bool TryFindCellSpec(string line, int from, int pipe, bool atLineStart, out CellSpec spec, out int start)
    {
        start = pipe;
        while (start > from && !char.IsWhiteSpace(line[start - 1]))
            start--;
        spec = default;
        if (start == pipe) return false;
        if (atLineStart ? !string.IsNullOrWhiteSpace(line.Substring(from, start - from)) : start == from) return false;
        return TryParseCellSpec(line, start, pipe, out spec);
    }

    /// <summary>
    /// Parses <c>[colspan][.rowspan]+</c>, then <c>[&lt;^&gt;][.&lt;^&gt;]</c>, then a style letter.
    /// False when the text is something else. A letter that names no style is read and ignored.
    /// </summary>
    private static bool TryParseCellSpec(string s, int start, int end, out CellSpec spec)
    {
        int colSpan = 1, rowSpan = 1;
        TableAlignment? align = null;
        TableVerticalAlignment? valign = null;
        var style = TableCellStyle.Default;
        int pos = start;

        // Span: digits, a dot and digits, or both, then '+'. Not a span without the '+' or without a number.
        int p = pos;
        int cols = ReadSpan(s, ref p, end);
        int rows = -1;
        bool dot = p < end && s[p] == '.';
        if (dot)
        {
            p++;
            rows = ReadSpan(s, ref p, end);
        }
        if (p < end && s[p] == '+' && (cols >= 0 || rows >= 0))
        {
            if (cols > 0) colSpan = Math.Min(cols, MaxTableColumns); // the columns a row spans are allocated
            if (rows > 0) rowSpan = rows;
            pos = p + 1;
        }

        if (pos < end && HorizontalMark(s[pos]) is { } h)
        {
            align = h;
            pos++;
            if (pos < end && s[pos] == '.')
            {
                pos++;
                if (pos < end && VerticalMark(s[pos]) is { } v)
                {
                    valign = v;
                    pos++;
                }
            }
        }
        else if (pos + 1 < end && s[pos] == '.' && VerticalMark(s[pos + 1]) is { } v)
        {
            valign = v;
            pos += 2;
        }

        if (pos < end && s[pos] is >= 'a' and <= 'z')
        {
            CellStyleLetters.TryGetValue(s[pos], out style);
            pos++;
        }

        spec = new CellSpec(colSpan, rowSpan, align, valign, style);
        return pos == end && end > start;
    }

    // The digits at pos as a number, -1 when there are none. A number too long to hold stops growing.
    private static int ReadSpan(string s, ref int pos, int end)
    {
        if (pos >= end || s[pos] is < '0' or > '9') return -1;
        int value = 0;
        for (; pos < end && s[pos] is >= '0' and <= '9'; pos++)
            value = value > 100_000_000 ? value : value * 10 + (s[pos] - '0');
        return value;
    }

    private static TableAlignment? HorizontalMark(char c) => c switch
    {
        '<' => TableAlignment.Left,
        '^' => TableAlignment.Center,
        '>' => TableAlignment.Right,
        _ => null,
    };

    private static TableVerticalAlignment? VerticalMark(char c) => c switch
    {
        '<' => TableVerticalAlignment.Top,
        '^' => TableVerticalAlignment.Middle,
        '>' => TableVerticalAlignment.Bottom,
        _ => null,
    };

    /// <summary>
    /// Returns true when <paramref name="line"/> opens a new table row — i.e.
    /// its first non-whitespace characters are the cell separator itself or a
    /// valid span/style prefix (e.g. <c>|</c>, <c>a|</c>, <c>2+|</c>, <c>.3+|</c>,
    /// <c>2.3+a|</c>) immediately followed by the separator. Continuation lines
    /// (whose first non-whitespace content is anything else) start with body
    /// content of the previous cell — any <c>|</c> later on the same line is
    /// still treated as a cell separator inside the row.
    /// </summary>
    private static bool IsCellLineStart(string line, char separator)
    {
        int sepIdx = line.IndexOf(separator);
        if (sepIdx < 0) return false;

        // Leading whitespace before the spec is allowed; whitespace after it is not.
        return string.IsNullOrWhiteSpace(line.Substring(0, sepIdx)) || TryFindCellSpec(line, 0, sepIdx, atLineStart: true, out _, out _);
    }

    // ── Admonition helpers    // ── Admonition helpers ────────────────────────────────────────────────

    private static readonly string[] AdmonitionTypes =
        ["NOTE", "TIP", "IMPORTANT", "WARNING", "CAUTION"];

    /// <summary>
    /// Tries to parse an inline admonition: NOTE: text, TIP: text, etc.
    /// </summary>
    private static bool TryParseInlineAdmonition(string line, out string type, out string text)
    {
        type = string.Empty;
        text = string.Empty;
        foreach (var t in AdmonitionTypes)
        {
            if (line.Length > t.Length + 2 && line.StartsWith(t) && line[t.Length] == ':' && line[t.Length + 1] == ' ')
            {
                type = t;
                text = line[(t.Length + 2)..].Trim();
                return true;
            }
        }
        return false;
    }

    // ── Attribute unset / counter helpers ───────────────────────────────────

    /// <summary>
    /// Tries to parse an attribute unset line: <c>:!name:</c> or <c>:name!:</c>.
    /// </summary>
    private static bool TryParseAttributeUnset(string line, out string? name)
    {
        name = null;
        if (line.Length < 4 || line[0] != ':') return false;

        // :!name: form
        if (line[1] == '!')
        {
            int closeColon = line.IndexOf(':', 2);
            if (closeColon <= 2) return false;
            // Must end at the closing colon (with optional trailing whitespace).
            var afterClose = line[(closeColon + 1)..].Trim();
            if (afterClose.Length > 0) return false;
            name = line[2..closeColon];
            return true;
        }

        // :name!: form
        int bangIdx = line.IndexOf('!', 1);
        if (bangIdx < 2) return false;
        if (bangIdx + 1 >= line.Length || line[bangIdx + 1] != ':') return false;
        // Must end at the closing colon (with optional trailing whitespace).
        var afterClose2 = line[(bangIdx + 2)..].Trim();
        if (afterClose2.Length > 0) return false;
        name = line[1..bangIdx];
        return true;
    }

    /// <summary>
    /// Expands <c>{name}</c> references in an attribute value using existing document attributes.
    /// This enables nested attribute expansion like <c>:full: {first} {last}</c>.
    /// </summary>
    private static string ExpandAttributeValue(string value, IReadOnlyDictionary<string, string> attributes,
        List<Diagnostic>? diagnostics = null, int lineNumber = 0)
    {
        if (attributes.Count == 0 || !value.Contains('{'))
            return value;
        var expanded = InlineParser.ExpandAttributes(value, attributes, maxLength: MaxExpandedAttributeLength);
        if (expanded.Length <= MaxExpandedAttributeLength)
            return expanded;

        diagnostics?.Add(new Diagnostic(
            DiagnosticSeverity.Warning,
            $"Attribute value is longer than {MaxExpandedAttributeLength} characters once its references are expanded; the references are kept as written",
            new SourceRange(new(lineNumber, 1), new(lineNumber, 1))));
        return value;
    }

    // A value built from other attributes can double with every definition
    // (:b: {a}{a}, :c: {b}{b}, …), so a few hundred bytes of source reach gigabytes.
    // ponytail: caps one stored value only. Many references to a capped value still
    // multiply; add a per-document budget if that matters.
    private const int MaxExpandedAttributeLength = 65536;

    /// <summary>
    /// Applies Asciidoctor-style attribute value line continuation.
    /// When a value ends with <c> \</c> (space + backslash) or is exactly <c>\</c>,
    /// the next line is appended with a space separator.
    /// </summary>
    private static string ApplyLineContinuation(string value, string[] lines, ref int i)
    {
        while (value.EndsWith(" \\", StringComparison.Ordinal) || value == "\\")
        {
            value = value.EndsWith(" \\", StringComparison.Ordinal) ? value[..^2] : "";
            if (i + 1 >= lines.Length)
                break;
            var nextLine = lines[i + 1].Trim();
            if (nextLine.Length == 0)
                break;
            // Stop if the next line looks like an attribute entry (:name: ...)
            if (nextLine[0] == ':')
                break;
            i++;
            // " + \" keeps a hard line break (Asciidoctor joins with LF after a trailing " +").
            value = value.Length == 0 ? nextLine
                : value.EndsWith(" +", StringComparison.Ordinal) ? value + "\n" + nextLine
                : value + " " + nextLine;
        }
        return value;
    }

    // ── Block anchor / section ID helpers ──────────────────────────────────

    /// <summary>Tries to parse a block anchor, <c>[[id]]</c> or <c>[[id,text]]</c>, on a line by itself.</summary>
    private static bool TryParseBlockAnchor(string line, out string id, out string? reftext)
    {
        id = string.Empty;
        reftext = null;
        if (line.Length < 5 || !line.StartsWith("[[", StringComparison.Ordinal) || !line.EndsWith("]]", StringComparison.Ordinal)) return false;
        int end = 2;
        while (end < line.Length && (IsWord(line[end]) || end > 2 && line[end] is '-' or '.' || line[end] == ':')) end++;
        if (end == 2 || char.IsDigit(line[2])) return false;
        if (end < line.Length - 2)
        {
            if (line[end] != ',') return false;
            reftext = line[(end + 1)..^2].TrimStart();
            if (reftext.Length == 0) return false;
        }
        id = line[2..end];
        return true;
    }

    /// <summary>
    /// Generates a section ID from its title text as Asciidoctor does: the title in lower case, without what is not a
    /// letter, digit, space, dot or hyphen, and with a separator for each run of spaces, dots and hyphens.
    /// <c>:idprefix:</c> and <c>:idseparator:</c> (both <c>_</c> by default) change the result.
    /// </summary>
    internal static string GenerateSectionId(string title, IReadOnlyDictionary<string, string>? attributes = null)
    {
        var prefix = "_";
        var separator = "_";
        if (attributes is not null)
        {
            if (attributes.TryGetValue("idprefix", out var pfx))
                prefix = pfx;
            if (attributes.TryGetValue("idseparator", out var sep))
                separator = sep.Length > 1 ? sep[..1] : sep;
        }

        var text = prefix + title.ToLowerInvariant();
        var sb = new System.Text.StringBuilder(text.Length);
        bool inSeparator = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            bool separates = ch is ' ' or '.' or '-' || separator.Length > 0 && ch == separator[0];
            if (separates && separator.Length > 0)
            {
                if (!inSeparator) sb.Append(separator);
                inSeparator = true;
                continue;
            }
            if (i < prefix.Length || IsWord(ch) || ch is '.' or '-' || char.IsSurrogate(ch) && char.IsLetter(text, i - (char.IsLowSurrogate(ch) && i > 0 ? 1 : 0))
                || char.GetUnicodeCategory(ch) is System.Globalization.UnicodeCategory.NonSpacingMark
                    or System.Globalization.UnicodeCategory.SpacingCombiningMark or System.Globalization.UnicodeCategory.EnclosingMark)
            {
                sb.Append(ch);
                inSeparator = false;
            }
        }
        if (separator.Length > 0 && sb.Length > 0 && sb[^1] == separator[0]) sb.Length--;
        if (separator.Length > 0 && prefix.Length == 0 && sb.Length > 0 && sb[0] == separator[0]) sb.Remove(0, 1);
        return sb.ToString();
    }

    /// <summary>The text of a section title that its id is made of, without marks and character references.</summary>
    private static string PlainText(IReadOnlyList<InlineNode> inlines)
    {
        if (inlines is [TextInlineNode only]) return only.Value;
        var sb = new System.Text.StringBuilder();
        Append(inlines);
        return sb.ToString();

        void Append(IReadOnlyList<InlineNode> nodes)
        {
            foreach (var node in nodes)
            {
                switch (node)
                {
                    case TextInlineNode text: sb.Append(text.Value); break;
                    case StrongInlineNode strong: Append(strong.Children); break;
                    case EmphasisInlineNode emphasis: Append(emphasis.Children); break;
                    case MonospaceInlineNode monospace: Append(monospace.Children); break;
                    case HighlightInlineNode highlight: Append(highlight.Children); break;
                    case SubscriptInlineNode subscript: sb.Append(subscript.Content); break;
                    case SuperscriptInlineNode superscript: sb.Append(superscript.Content); break;
                    case PassthroughInlineNode passthrough: sb.Append(passthrough.Content); break;
                    case InlineLinkMacroNode link: sb.Append(link.Label.Length > 0 ? link.Label : link.Url); break;
                    case LinkInlineNode url: sb.Append(url.Url); break;
                    case CrossReferenceInlineNode { Label: { } label }: sb.Append(label); break;
                    case IndexTermNode { Terms.Count: > 0 } term: sb.Append(term.Terms[0]); break;
                }
            }
        }
    }

    // ── Description list helpers ──────────────────────────────────────────

    /// <summary>A single-line comment: <c>//</c>, but not <c>///</c> or a <c>////</c> block delimiter.</summary>
    private static bool IsLineComment(string line) =>
        line.Length >= 2 && line[0] == '/' && line[1] == '/' && (line.Length == 2 || line[2] != '/');

    // ── Callout helpers ───────────────────────────────────────────────────────

    /// <summary>
    /// Strips a callout marker from the end of a source line.
    /// Recognizes: <c>// &lt;N&gt;</c>, <c># &lt;N&gt;</c>, <c>&lt;!-- &lt;N&gt; --&gt;</c>.
    /// Returns the line unchanged if no marker is found.
    /// </summary>
    private static string StripCalloutMarker(string line)
        => StripCalloutMarker(line, out _);

    /// <summary>
    /// Strips a callout marker from the end of a source line and outputs the callout numbers found.
    /// </summary>
    private static string StripCalloutMarker(string line, out List<int>? calloutNumbers)
    {
        calloutNumbers = null;

        // Try XML-style: <!-- <N> -->
        int xmlEnd = line.LastIndexOf("-->", StringComparison.Ordinal);
        if (xmlEnd >= 0)
        {
            int xmlStart = line.LastIndexOf("<!--", xmlEnd, StringComparison.Ordinal);
            if (xmlStart >= 0)
            {
                var inner = line[(xmlStart + 4)..xmlEnd].Trim();
                if (TryParseCalloutNumber(inner, out int num))
                {
                    calloutNumbers = [num];
                    return line[..xmlStart].TrimEnd();
                }
            }
        }

        // Try C-style: // <N>  — preserve the "//" comment prefix
        int cIdx = line.LastIndexOf("// <", StringComparison.Ordinal);
        if (cIdx >= 0 && line.Length > cIdx + 4)
        {
            var tail = line[(cIdx + 3)..].TrimEnd();
            if (TryParseCalloutNumber(tail, out int num))
            {
                calloutNumbers = [num];
                return line[..(cIdx + 2)].TrimEnd();  // keep "//"
            }
        }

        // Try hash-style: # <N>  — preserve the "#" comment prefix
        int hIdx = line.LastIndexOf("# <", StringComparison.Ordinal);
        if (hIdx >= 0 && line.Length > hIdx + 3)
        {
            var tail = line[(hIdx + 2)..].TrimEnd();
            if (TryParseCalloutNumber(tail, out int num))
            {
                calloutNumbers = [num];
                return line[..(hIdx + 1)].TrimEnd();  // keep "#"
            }
        }

        // Try bare callout markers at end of line: text <N> or text <.>
        var trimmed = line.TrimEnd();
        bool stripped = false;
        while (trimmed.EndsWith('>'))
        {
            int openAngle = trimmed.LastIndexOf('<');
            if (openAngle < 0) break;
            var candidate = trimmed[openAngle..];
            if (!TryParseCalloutNumber(candidate, out int num)) break;
            calloutNumbers ??= [];
            calloutNumbers.Add(num);
            trimmed = trimmed[..openAngle].TrimEnd();
            stripped = true;
        }
        if (stripped) return trimmed;

        return line;
    }

    /// <summary>
    /// Tries to parse a callout number reference like <c>&lt;1&gt;</c>.
    /// Returns -1 for auto-numbering (<c>&lt;.&gt;</c>).
    /// </summary>
    private static bool TryParseCalloutNumber(string s, out int number)
    {
        number = 0;
        if (s.Length < 3 || s[0] != '<' || s[^1] != '>') return false;
        var inner = s[1..^1];
        if (inner == ".")
        {
            number = -1; // auto-numbering sentinel
            return true;
        }
        // Restrict to ASCII digits: char.IsDigit accepts Unicode digits (e.g. Arabic-Indic or
        // fullwidth) that int.Parse rejects with FormatException, and a long run of ASCII digits
        // overflows int. Use a range check plus TryParse so neither can throw out of the parser.
        for (int i = 0; i < inner.Length; i++)
            if (inner[i] is < '0' or > '9') return false;
        if (!int.TryParse(inner, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out number))
            return false;
        return true;
    }

    // ── Bibliography helpers ──────────────────────────────────────────────

    /// <summary>
    /// Tries to parse a bibliography entry line: <c>- [[[id]]] text</c> or <c>- [[[id,label]]] text</c>.
    /// </summary>
    private static bool TryParseBibliographyEntry(string line, out string refId, out string? label, out string text)
    {
        refId = string.Empty;
        label = null;
        text = string.Empty;

        // Must start with "- [[["
        if (!line.StartsWith("- [[[", StringComparison.Ordinal))
            return false;

        // Find closing ]]]
        int closeIdx = line.IndexOf("]]]", 5);
        if (closeIdx < 0)
            return false;

        var inner = line[5..closeIdx];
        if (inner.Length == 0)
            return false;

        // Check for comma-separated label: id,label
        int commaIdx = inner.IndexOf(',');
        if (commaIdx >= 0)
        {
            refId = inner[..commaIdx].Trim();
            label = inner[(commaIdx + 1)..].Trim();
        }
        else
        {
            refId = inner.Trim();
        }

        // Text after ]]] (with optional leading space)
        int textStart = closeIdx + 3;
        text = textStart < line.Length ? line[textStart..].TrimStart() : string.Empty;
        return true;
    }

    /// <summary>
    /// Returns a dictionary of intrinsic default attributes (backend, special chars, etc.).
    /// Used by both BlockParser and ConditionalPreprocessor to ensure consistent defaults.
    /// </summary>
    internal static Dictionary<string, string> GetDefaultAttributes()
    {
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["backend"] = "html5",
            ["doctype"] = "article",
            ["filetype"] = "html",
            ["outfilesuffix"] = ".html",
            ["empty"] = "",
            ["sp"] = " ",
            ["blank"] = "",
            ["zwsp"] = "\u200B",
            ["wj"] = "\u2060",
            ["apos"] = "'",
            ["quot"] = "\"",
            ["lsquo"] = "\u2018",
            ["rsquo"] = "\u2019",
            ["ldquo"] = "\u201C",
            ["rdquo"] = "\u201D",
            ["deg"] = "\u00B0",
            ["plus"] = "+",
            ["brvbar"] = "\u00A6",
            ["nbsp"] = "\u00A0",
            ["startsb"] = "[",
            ["endsb"] = "]",
            ["caret"] = "^",
            ["tilde"] = "~",
            ["backslash"] = "\\",
            ["backtick"] = "`",
            ["vbar"] = "|",
            ["amp"] = "&",
            ["lt"] = "<",
            ["gt"] = ">",
            ["asterisk"] = "*",
            ["two-colons"] = "::",
            ["two-semicolons"] = ";;",
            ["pp"] = "++",
            ["cpp"] = "C++",
            ["sectids"] = "",
            ["asciidoc-version"] = "", // empty — we're not Asciidoctor
            // Smart quotes are enabled by default (matching Asciidoctor).
            // Users can disable via :!smartquotes: in their document.
            ["smartquotes"] = "",
        };
    }

    private static void UnsetAttribute(DocumentNode document, string name)
    {
        // These have a value that no one sets, so unset they stay, empty: a caption without text is none.
        if (name is "toc-placement" or "table-caption" or "figure-caption" or "example-caption")
            document.SetAttribute(name, "");
        else
            document.RemoveAttribute(name);
    }

    private static void PopulateDefaultAttributes(DocumentNode document)
    {
        foreach (var kvp in GetDefaultAttributes())
            document.SetAttribute(kvp.Key, kvp.Value);

        // Date/time built-in attributes (Asciidoctor compatibility).
        // doc* defaults to current time but is overridden by ConvertFile / AdocParser
        // to file mtime when parsing from file. local* always reflects current time.
        // Asciidoctor uses Ruby strftime %z which formats UTC offset as "+0100"
        // (no colon). .NET's "zzz" formats as "+01:00" — strip the colon to match.
        var now = DateTime.Now;
        var tzOffsetNoColon = now.ToString("zzz").Replace(":", "");
        var time = now.ToString("HH:mm:ss") + " " + tzOffsetNoColon;
        var datetime = now.ToString("yyyy-MM-dd HH:mm:ss") + " " + tzOffsetNoColon;
        document.SetAttribute("docyear", now.Year.ToString());
        document.SetAttribute("docdate", now.ToString("yyyy-MM-dd"));
        document.SetAttribute("doctime", time);
        document.SetAttribute("docdatetime", datetime);
        document.SetAttribute("localyear", now.Year.ToString());
        document.SetAttribute("localdate", now.ToString("yyyy-MM-dd"));
        document.SetAttribute("localtime", time);
        document.SetAttribute("localdatetime", datetime);
    }

    /// <summary>
    /// Parses an AsciiDoc author line and populates intrinsic author attributes.
    /// Supports multiple authors separated by semicolons.
    /// Format: <c>Firstname [Middlename] Lastname [&lt;email&gt;]</c>
    /// </summary>
    private static void ParseAuthorLine(string line, DocumentNode document)
    {
        var authors = line.Split(';');
        for (int idx = 0; idx < authors.Length; idx++)
        {
            var raw = authors[idx].Trim();
            if (raw.Length == 0) continue;

            string? email = null;
            string namePart = raw;

            // Extract email from <email> suffix.
            int emailStart = raw.IndexOf('<');
            int emailEnd = raw.IndexOf('>');
            if (emailStart >= 0 && emailEnd > emailStart)
            {
                email = raw[(emailStart + 1)..emailEnd].Trim();
                namePart = raw[..emailStart].Trim();
            }

            if (namePart.Length == 0) continue;

            var parts = namePart.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string? firstName = parts.Length > 0 ? parts[0] : null;
            string? middleName = parts.Length > 2 ? string.Join(" ", parts[1..^1]) : null;
            string? lastName = parts.Length > 1 ? parts[^1] : null;

            // Build initials.
            string initials = "";
            if (firstName is not null) initials += firstName[0];
            if (middleName is not null)
            {
                foreach (var part in middleName.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    initials += part[0];
            }
            if (lastName is not null) initials += lastName[0];
            initials = initials.ToUpperInvariant();

            // Attribute suffix: first author has no suffix, subsequent authors get _2, _3, etc.
            string suffix = idx == 0 ? "" : $"_{idx + 1}";

            document.SetAttribute($"author{suffix}", namePart);
            if (firstName is not null) document.SetAttribute($"firstname{suffix}", firstName);
            if (middleName is not null) document.SetAttribute($"middlename{suffix}", middleName);
            if (lastName is not null) document.SetAttribute($"lastname{suffix}", lastName);
            if (email is not null) document.SetAttribute($"email{suffix}", email);
            if (initials.Length > 0) document.SetAttribute($"authorinitials{suffix}", initials);
        }
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="line"/> looks like a revision line
    /// rather than an author line. A revision line starts with <c>v</c>/<c>V</c>
    /// followed by a digit, or starts with a digit (bare date such as <c>2024-01-15</c>).
    /// </summary>
    private static bool LooksLikeRevisionLine(string line)
    {
        if (line.Length == 0)
            return false;
#if !NETSTANDARD2_0
        if (char.IsAsciiDigit(line[0]))
#else
        if (CharCompat.IsAsciiDigit(line[0]))
#endif
            return true;
#if !NETSTANDARD2_0
        if ((line[0] == 'v' || line[0] == 'V') && line.Length > 1 && char.IsAsciiDigit(line[1]))
#else
        if ((line[0] == 'v' || line[0] == 'V') && line.Length > 1 && CharCompat.IsAsciiDigit(line[1]))
#endif
            return true;
        return false;
    }

    /// <summary>
    /// Parses an AsciiDoc revision line and populates intrinsic revision attributes.
    /// Format: <c>[vN.N][, date][: remark]</c>
    /// </summary>
    private static void ParseRevisionLine(string line, DocumentNode document)
    {
        var remaining = line.AsSpan().Trim();

        // Extract revnumber. When a comma is present, the part before the first
        // comma is the revision number — the leading 'v' is OPTIONAL, so both
        // "v1.0, <date>" and "1.0, <date>" yield revnumber 1.0. Without a comma,
        // only a leading 'v<number>' is treated as a revnumber (a bare number or
        // date with no comma is the revdate, matching Asciidoctor).
        int commaIdx = remaining.IndexOf(',');
        if (commaIdx >= 0)
        {
            var revNumber = remaining[..commaIdx].Trim();
            if (revNumber.Length > 0 && (revNumber[0] == 'v' || revNumber[0] == 'V'))
                revNumber = revNumber[1..].Trim();
            if (revNumber.Length > 0)
                document.SetAttribute("revnumber", revNumber.ToString());
            remaining = remaining[(commaIdx + 1)..].Trim();
        }
        else if (remaining.Length > 0 && (remaining[0] == 'v' || remaining[0] == 'V'))
        {
            int end = 1;
            while (end < remaining.Length && remaining[end] != ':')
                end++;
            var revNumber = remaining[1..end].Trim();
            if (revNumber.Length > 0)
                document.SetAttribute("revnumber", revNumber.ToString());
            remaining = remaining[end..];
        }

        // Extract revdate: everything up to ':' or end of line.
        int colonIdx = remaining.IndexOf(':');
        if (colonIdx >= 0)
        {
            var date = remaining[..colonIdx].Trim();
            if (date.Length > 0)
                document.SetAttribute("revdate", date.ToString());
            // Extract revremark: everything after ':'.
            var remark = remaining[(colonIdx + 1)..].Trim();
            if (remark.Length > 0)
                document.SetAttribute("revremark", remark.ToString());
        }
        else
        {
            // No colon — entire remaining is revdate.
            if (remaining.Length > 0)
                document.SetAttribute("revdate", remaining.ToString());
        }
    }
}
