using AdocNet.Ast;

namespace AdocNet.Parser;

internal static partial class BlockParser
{
    /// <summary>
    /// Parses the blocks below the document header by recursive descent, following Asciidoctor's own reading order
    /// (its <c>Parser.next_block</c> and <c>read_lines_for_list_item</c>): attribute, title and comment lines gather
    /// above a block, a paragraph ends only at a blank line, a delimiter or an attribute line, and the lines of a
    /// list item are collected first, then parsed as blocks of their own.
    /// </summary>
    private sealed class BodyParser(DocumentNode document, List<Diagnostic> diagnostics, IReadOnlySet<string>? lockedAttributes)
    {
        private readonly HashSet<string> _seenIds = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _idNumbers = new(); // the last number given to a repeated section id
        private readonly List<SectionNode> _openSections = [];
        private readonly List<AstNode> _sectionBlocks = []; // of the section that is open
        private bool _inBibliography; // the section that is open is one
        private int _specialLevel = int.MaxValue; // of the special section (appendix, glossary) around the sections that are open
        private int _orderedDepth;

        /// <summary>The entries every <c>toc::[]</c> of the document shows; filled once all sections are known.</summary>
        public List<TocEntry> TocEntries { get; } = [];

        private IReadOnlyDictionary<string, string> Attributes => document.Attributes;

        private SubstitutionKind Normal => EffectiveNormalSubs(document.Attributes);

        private IReadOnlyList<InlineNode> Inlines(string text) => InlineParser.Parse(text, Normal, Attributes);

        // ── Document and sections ──────────────────────────────────────────────

        public void ParseDocument(LineReader reader)
        {
            var meta = new BlockAttributes();
            var blocks = _sectionBlocks;
            while (ParseMetadata(reader, meta))
            {
                if (meta.Style is not ("discrete" or "float") && ParseSection(reader, meta, discrete: false) is { } section)
                {
                    OpenSection(section);
                    blocks.Clear();
                    // A title above a section belongs to its first block.
                    meta = new BlockAttributes { Title = meta.Title };
                    continue;
                }
                int added = blocks.Count;
                ParseBlock(reader, blocks, meta, metadataRead: true);
                AstNode container = _openSections.Count > 0 ? _openSections[^1] : document;
                for (; added < blocks.Count; added++)
                    container.AddChild(blocks[added]);
                meta = new BlockAttributes();
            }
        }

        private void OpenSection(SectionNode section)
        {
            while (_openSections.Count > 0 && _openSections[^1].Level >= section.Level)
                _openSections.RemoveAt(_openSections.Count - 1);
            AstNode parent = _openSections.Count > 0 ? _openSections[^1] : document;
            parent.AddChild(section);
            _openSections.Add(section);
        }

        private SectionNode? ParseSection(LineReader reader, BlockAttributes meta, bool discrete)
        {
            int first = reader.Position;
            int level = MatchSectionTitle(reader.Line, out var title);
            if (level < 0 && first + 1 < reader.End)
            {
                level = MatchUnderlinedTitle(reader.Line, reader.Lines[first + 1]);
                if (level < 0) return null;
                title = reader.Line;
                reader.Position++;
            }
            if (level < 0) return null;
            reader.Position++;

            // == Title [[id]] and == Title [[id,text]]
            if (meta.Id is null && title.EndsWith("]]", StringComparison.Ordinal)
                && title.LastIndexOf(" [[", StringComparison.Ordinal) is > 0 and var anchor
                && title[anchor - 1] != '\\'
                && TryParseBlockAnchor(title[(anchor + 1)..], out var anchorId, out var anchorText))
            {
                meta.Id = anchorId;
                meta.Reftext = anchorText ?? meta.Reftext;
                title = title[..anchor].TrimEnd();
            }
            if (Attributes.TryGetValue("leveloffset", out var offsetText) && int.TryParse(offsetText, out var offset))
                level = Math.Min(Math.Max(level + Math.Min(offset, 10), 0), 10);

            var inlines = Inlines(title);
            var source = reader.Range(first, reader.Position - 1);
            string? id = meta.Id;
            if (id is not null)
            {
                RegisterId(id, source);
            }
            else if (Attributes.ContainsKey("sectids"))
            {
                id = GenerateSectionId(PlainText(inlines), Attributes);
                if (!_seenIds.Add(id))
                {
                    var separator = Attributes.TryGetValue("idseparator", out var value) ? value : "_";
                    int n = _idNumbers.TryGetValue(id, out var last) ? last + 1 : 2;
                    while (!_seenIds.Add($"{id}{separator}{n}")) n++;
                    _idNumbers[id] = n;
                    id = $"{id}{separator}{n}";
                }
            }

            bool isNumbered = Attributes.TryGetValue("sectnums", out var sectnums);
            if (!discrete)
            {
                _inBibliography = meta.Style == "bibliography";
                bool isSpecial = meta.Style is not null && !IsLevelStyle(meta.Style);
                if (isSpecial && level == 0) level = 1;
                if (level <= _specialLevel) _specialLevel = int.MaxValue;
                if (isSpecial && meta.Style != "appendix")
                    isNumbered = sectnums == "all";
                else if (_specialLevel < level && !isSpecial)
                    isNumbered &= _openSections.FindLast(section => section.Level < level) is { Style: "appendix" } or { SectnumsEnabled: true };
                if (isSpecial) _specialLevel = Math.Min(_specialLevel, level);
            }
            return new SectionNode
            {
                Level = level,
                Title = title,
                TitleInlines = inlines,
                Source = source,
                Id = id,
                Reftext = meta.Reftext,
                Roles = meta.Roles,
                IsDiscrete = discrete,
                SectnumsEnabled = isNumbered,
                Style = discrete ? meta.Style == "float" ? "float" : null
                    : meta.Style is { } style && IsSectionStyleName(style) ? style.ToLowerInvariant() : null,
            };
        }

        /// <summary>The styles sect1 to sect5, which make no special section.</summary>
        private static bool IsLevelStyle(string style)
            => style.Length == 5 && style.StartsWith("sect", StringComparison.Ordinal) && char.IsDigit(style[4]);

        /// <summary>Records an id, with a warning when another block has it already.</summary>
        private void RegisterId(string id, SourceRange where)
        {
            if (!_seenIds.Add(id))
                Warn($"Duplicate anchor ID '{id}'", where);
        }

        private void Warn(string message, SourceRange where)
            => diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, message, where));

        // ── Metadata lines ─────────────────────────────────────────────────────

        /// <summary>
        /// Reads the lines that describe the next block, and the blank lines between them. False at the end of the lines.
        /// </summary>
        private bool ParseMetadata(LineReader reader, BlockAttributes meta, bool textOnly = false)
        {
            do
            {
                if (!reader.SkipBlankLines()) return false;
            }
            while (ParseMetadataLine(reader, meta, textOnly));
            return true;
        }

        /// <param name="reader">The reader, at the line.</param>
        /// <param name="meta">Gets what the line says.</param>
        /// <param name="textOnly">Right below the text of a list item, titles and attribute entries are text.</param>
        private bool ParseMetadataLine(LineReader reader, BlockAttributes meta, bool textOnly)
        {
            var line = reader.Line;
            int first = reader.Position;
            switch (line[0])
            {
                case '[' when IsBlockAttributeLine(line):
                    reader.Position++;
                    if (line.StartsWith("[[", StringComparison.Ordinal))
                    {
                        if (TryParseBlockAnchor(line, out var id, out var reftext))
                        {
                            meta.Id = id;
                            if (reftext is not null) meta.Reftext = ExpandAttributeValue(reftext, Attributes);
                        }
                    }
                    else if (BlockAttributes.Parse(ExpandAttributeValue(line, Attributes)) is { } attributes)
                    {
                        meta.Merge(attributes);
                    }
                    return true;

                case '.' when !textOnly && TryParseBlockTitle(line, out var title):
                    reader.Position++;
                    meta.Title = title;
                    return true;

                case '/' when IsLineComment(line):
                    reader.Position++;
                    return true;

                case '/' when !textOnly && TryGetDelimiter(line, out _, out _):
                    ReadDelimited(reader, "block comment");
                    return true;

                case ':' when !textOnly:
                    return ParseAttributeEntry(reader, first);

                default:
                    return false;
            }
        }

        private bool ParseAttributeEntry(LineReader reader, int first)
        {
            var line = reader.Line;
            if (TryParseAttributeUnset(line, out var name))
            {
                reader.Position++;
                if (lockedAttributes?.Contains(name!) != true)
                    UnsetAttribute(document, name!);
                return true;
            }
            // A malformed entry in the body is text, without a warning.
            if (!TryParseAttribute(line, reader.Number(first), [], out name, out var value)) return false;

            int last = first;
            value = ApplyLineContinuation(value!, reader.Lines, ref last);
            reader.Position = Math.Min(last + 1, reader.End);
            if (lockedAttributes?.Contains(name!) == true) return true;
            value = ExpandAttributeValue(value, Attributes, diagnostics, reader.Number(first));
            document.SetAttribute(name!, value);
            return true;
        }

        // ── Blocks ─────────────────────────────────────────────────────────────

        /// <summary>The text of a list item, and the paragraph right below its first line, which joins it.</summary>
        private sealed class ItemText
        {
            public string? Text;
            public SourcePosition Start = SourcePosition.None;
        }

        private void ParseBlocks(LineReader reader, AstNode parent)
        {
            var blocks = new List<AstNode>();
            if (_parseDepth >= MaxBlockNestingDepth)
            {
                AddTooDeep(reader, blocks);
            }
            else
            {
                _parseDepth++;
                int orderedDepth = _orderedDepth;
                _orderedDepth = 0;
                try
                {
                    while (reader.HasMore)
                        ParseBlock(reader, blocks, new BlockAttributes());
                }
                finally
                {
                    _orderedDepth = orderedDepth;
                    _parseDepth--;
                }
            }
            foreach (var block in blocks)
                parent.AddChild(block);
        }

        /// <summary>Keeps lines nested deeper than <see cref="MaxBlockNestingDepth"/> as one paragraph.</summary>
        private void AddTooDeep(LineReader reader, List<AstNode> into)
        {
            if (!reader.SkipBlankLines()) return;
            int first = reader.Position, last = reader.End - 1;
            var text = string.Join("\n", reader.Lines, first, reader.End - first);
            reader.Position = reader.End;
            into.Add(new ParagraphNode { Text = text, Inlines = Inlines(text), Source = reader.Range(first, last) });
            diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error,
                $"Maximum block nesting depth ({MaxBlockNestingDepth}) exceeded; deeper content was not parsed further.",
                reader.Range(first, first)));
        }

        /// <summary>Reads the next block into <paramref name="into"/>, or only metadata lines when none follows them.</summary>
        /// <param name="reader">The lines of the container.</param>
        /// <param name="into">The blocks of the container so far.</param>
        /// <param name="meta">What the lines above the block say.</param>
        /// <param name="list">The list whose item holds the block.</param>
        /// <param name="textOnly">The line continues the text of a list item.</param>
        /// <param name="item">Takes the block when it is a paragraph.</param>
        /// <param name="metadataRead">The reader is past the metadata lines.</param>
        private void ParseBlock(LineReader reader, List<AstNode> into, BlockAttributes meta, ListType list = ListType.None,
            bool textOnly = false, ItemText? item = null, bool metadataRead = false)
        {
            if (!metadataRead)
            {
                int before = reader.Position;
                if (!reader.SkipBlankLines()) return;
                if (reader.Position > before)
                {
                    textOnly = false;
                    list = ListType.None;
                }
                if (!ParseMetadata(reader, meta, textOnly)) return;
            }

            var line = reader.Line;
            var style = meta.Style;
            if (IsStemDelimiter(line))
            {
                var (first, end, source) = ReadDelimited(reader, "$$ stem block", "$$");
                into.Add(Describe(new StemBlockNode
                {
                    Content = string.Join("\n", reader.Lines, first, end - first),
                    StemType = "latexmath",
                    Title = meta.Title,
                    Substitutions = SubstitutionKind.Verbatim,
                    Source = source,
                }, meta));
                return;
            }
            if (TryGetDelimiter(line, out var context, out _))
            {
                if (style is not null && style != context)
                {
                    if (CanMasquerade(context, style)) context = style;
                    else if (context is "example" or "open" && IsAdmonitionStyle(style)) context = "admonition";
                }
                BuildBlock(reader, into, meta, context, delimited: true);
                return;
            }
            if (style is "literal" or "listing" or "source" or "verse")
            {
                BuildBlock(reader, into, meta, style, delimited: false);
                return;
            }
            if (!textOnly && (ParseBreak(reader, into, meta) || ParseMacro(reader, into, meta))) return;

            var marker = MatchListMarker(line);
            switch (marker.Type)
            {
                case ListType.Callout:
                    ParseCalloutList(reader, into, meta);
                    return;
                case ListType.Unordered or ListType.Ordered:
                    ParseList(reader, into, meta, marker);
                    return;
                case ListType.Description:
                    ParseDescriptionList(reader, into, meta, marker);
                    return;
            }

            if (style is "discrete" or "float" && ParseSection(reader, meta, discrete: true) is { } heading)
            {
                into.Add(heading);
                return;
            }
            if (style is "example" or "open" or "pass" or "quote" or "sidebar" or "abstract" or "partintro" or "comment")
                BuildBlock(reader, into, meta, style, delimited: false);
            else if (style is not null && IsAdmonitionStyle(style))
                BuildBlock(reader, into, meta, "admonition", delimited: false);
            else
                ParseParagraph(reader, into, meta, list, textOnly, item);
        }

        /// <summary><c>$$</c>, which Asciidoctor does not have: a LaTeX formula, in a document that sets <c>:stem:</c>.</summary>
        private bool IsStemDelimiter(string line) => line == "$$" && Attributes.ContainsKey("stem");

        private static bool IsAdmonitionStyle(string style) => Array.IndexOf(AdmonitionTypes, style) >= 0;

        /// <summary>Whether <paramref name="style"/> turns a delimited block of kind <paramref name="context"/> into its own kind.</summary>
        private static bool CanMasquerade(string context, string style) => context switch
        {
            "open" => style is "comment" or "example" or "literal" or "listing" or "pass" or "quote" or "sidebar"
                or "source" or "verse" or "abstract" or "partintro"
                // Not in Asciidoctor, but documents written for this library use it.
                or "stem" or "latexmath" or "asciimath",
            "listing" => style is "literal" or "source",
            "literal" => style is "listing" or "source",
            "quote" => style is "verse",
            "pass" => style is "stem" or "latexmath" or "asciimath",
            _ => false,
        };

        private T Describe<T>(T block, BlockAttributes meta) where T : BlockNode
        {
            if (meta.Id is not null)
            {
                RegisterId(meta.Id, new SourceRange(block.Source.Start, block.Source.Start));
                block.Id = meta.Id;
            }
            block.Reftext = meta.Reftext;
            block.OwnCaption = meta.Named.GetValueOrDefault("caption");
            block.Roles = meta.Roles;
            return block;
        }

        private bool ParseBreak(LineReader reader, List<AstNode> into, BlockAttributes meta)
        {
            var line = reader.Line;
            BlockNode? block = IsBreakLine(line, '<') ? new PageBreakNode()
                : IsBreakLine(line, '\'') || IsMarkdownBreak(line) ? new ThematicBreakNode()
                : null;
            if (block is null) return false;
            block.Source = reader.Range(reader.Position, reader.Position);
            reader.Position++;
            into.Add(Describe(block, meta));
            return true;
        }

        /// <summary><c>---</c>, <c>***</c> or <c>- - -</c>, indented by three spaces at most.</summary>
        private static bool IsMarkdownBreak(string line)
        {
            int start = 0;
            while (start < 4 && start < line.Length && line[start] == ' ') start++;
            int length = line.Length - start;
            if (start > 3 || length < 3 || length % 2 == 0 || line[start] is not ('-' or '*' or '_')) return false;
            int step = (length - 1) / 2;
            for (int i = 0; i < length; i++)
                if (line[start + i] != (i % step == 0 ? line[start] : ' ')) return false;
            return true;
        }

        private bool ParseMacro(LineReader reader, List<AstNode> into, BlockAttributes meta)
        {
            var line = reader.Line;
            if (line[^1] is not (']' or '}') || IsIndented(line)) return false;
            // The counters of a line that is no macro advance when its text is parsed, not here.
            line = InlineParser.ExpandAttributes(line, Attributes, incrementCounters: false);
            var source = reader.Range(reader.Position, reader.Position);
            if (!TryParseBlockMacro(line, out var node, out var unknownName, meta, TocEntries))
            {
                if (unknownName is not null)
                    Warn($"Unknown block macro '{unknownName}'", source);
                return false;
            }
            node!.Source = source;
            reader.Position++;
            if (node is BlockNode block)
            {
                var ownRoles = block.Roles;
                Describe(block, meta);
                if (ownRoles.Count > 0)
                    block.Roles = ownRoles.Concat(meta.Roles).Distinct().ToList();
            }
            into.Add(node);
            return true;
        }

        // ── Paragraphs ─────────────────────────────────────────────────────────

        /// <summary>The lines up to a blank one, a <c>+</c>, or one that starts a block; without comment lines when they are text.</summary>
        private string[] ReadParagraph(LineReader reader, bool breakAtList, bool skipComments)
        {
            var lines = new List<string>();
            do
            {
                var line = reader.Line;
                if (!skipComments || !IsLineComment(line)) lines.Add(line);
                reader.Position++;
            }
            while (reader.HasMore && reader.Line is { Length: > 0 } next
                && !(next == "+" && lines.Count > 0)
                && !TryGetDelimiter(next, out _, out _)
                && !IsStemDelimiter(next)
                && !IsBlockAttributeLine(next)
                && !(breakAtList && MatchListMarker(next).Type != ListType.None));
            return lines.ToArray();
        }

        private void ParseParagraph(LineReader reader, List<AstNode> into, BlockAttributes meta, ListType list, bool textOnly, ItemText? item)
        {
            int first = reader.Position;
            var line = reader.Line;
            bool indented = IsIndented(line);
            bool literal = indented && meta.Style != "normal";
            var lines = ReadParagraph(reader, breakAtList: list != ListType.None, skipComments: !literal || textOnly);
            if (lines.Length == 0) return;
            if (indented) AdjustIndentation(lines);
            var source = reader.Range(first, reader.Position - 1);

            if (literal && !textOnly && list != ListType.Description)
            {
                into.Add(Describe(new DelimitedBlockNode
                {
                    BlockKind = DelimitedBlockKind.Literal,
                    Content = string.Join("\n", lines),
                    Title = meta.Title,
                    Substitutions = meta.ResolveSubs(SubstitutionKind.Verbatim) ?? SubstitutionKind.Verbatim,
                    Source = source,
                }, meta));
                return;
            }

            if (!textOnly && TryParseInlineAdmonition(line, out var admonition, out var admonitionText))
            {
                lines[0] = admonitionText;
                var text = string.Join("\n", lines);
                into.Add(Describe(new AdmonitionNode
                {
                    AdmonitionType = admonition,
                    Title = meta.Title,
                    Text = text,
                    Inlines = InlineParser.Parse(text, meta.ResolveSubs(Normal) ?? Normal, Attributes, meta.HasOption("hardbreaks")),
                    Source = source,
                    ContentStart = StartOf(admonitionText, reader, first, admonition.Length),
                }, meta));
                return;
            }

            if (!textOnly && (ParseMarkdownQuote(reader, into, meta, lines, first) || ParseQuotedParagraph(into, meta, lines, source)))
                return;

            if (item is not null)
            {
                item.Text = string.Join("\n", lines);
                item.Start = StartOf(lines[0], reader, first, 0);
                return;
            }
            into.Add(Paragraph(lines, meta, source, style: null));
        }

        private ParagraphNode Paragraph(string[] lines, BlockAttributes meta, SourceRange source, string? style)
        {
            // Lines ending in " +" keep their marker: the inline parser turns it into a HardBreakInlineNode.
            var text = string.Join("\n", lines);
            bool hardbreaks = meta.HasOption("hardbreaks");
            return Describe(new ParagraphNode
            {
                Text = text,
                Style = style,
                Title = meta.Title,
                Inlines = InlineParser.Parse(text, meta.ResolveSubs(Normal) ?? Normal, Attributes, hardbreaks),
                Source = source,
                HasHardbreaks = hardbreaks || Attributes.ContainsKey("hardbreaks-option"),
            }, meta);
        }

        private static SourcePosition StartOf(string text, LineReader reader, int index, int from)
        {
            var start = TextStart(reader.Lines[index], text, reader.Number(index), from);
            return start.IsNone ? start : new SourcePosition(start.Line, start.Column + reader.Column - 1);
        }

        /// <summary>A paragraph whose lines start with <c>&gt; </c>: a quote block, with blocks of its own.</summary>
        private bool ParseMarkdownQuote(LineReader reader, List<AstNode> into, BlockAttributes meta, string[] lines, int first)
        {
            if (!lines[0].StartsWith("> ", StringComparison.Ordinal)) return false;
            var source = reader.Range(first, reader.Position - 1);
            var numbers = new int[lines.Length];
            for (int i = 0; i < lines.Length; i++)
            {
                // ponytail: comment lines were dropped, so the lines below one are numbered too low.
                numbers[i] = reader.Number(first + i);
                if (lines[i] == ">") lines[i] = "";
                else if (lines[i].StartsWith("> ", StringComparison.Ordinal)) lines[i] = lines[i][2..];
            }
            int end = lines.Length;
            string? attribution = null, citation = null;
            if (lines[end - 1].StartsWith("-- ", StringComparison.Ordinal))
            {
                SplitCredit(lines[--end][3..], out attribution, out citation);
                while (end > 0 && lines[end - 1].Length == 0) end--;
            }
            var quote = Describe(new DelimitedBlockNode
            {
                BlockKind = DelimitedBlockKind.Quote,
                Title = meta.Title,
                Attribution = attribution ?? meta.Value("attribution", 2),
                CitationSource = citation ?? meta.Value("citetitle", 3),
                Source = source,
            }, meta);
            ParseBlocks(new LineReader(lines, numbers, 0, end, reader.Column + 2), quote);
            into.Add(quote);
            return true;
        }

        /// <summary>A paragraph in double quotes with a <c>-- Author, Title</c> line under it.</summary>
        private bool ParseQuotedParagraph(List<AstNode> into, BlockAttributes meta, string[] lines, SourceRange source)
        {
            if (lines.Length < 2 || lines[0][0] != '"' || !lines[^1].StartsWith("-- ", StringComparison.Ordinal)
                || !lines[^2].EndsWith("\"", StringComparison.Ordinal)) return false;
            SplitCredit(lines[^1][3..], out var attribution, out var citation);
            var text = string.Join("\n", lines, 0, lines.Length - 1);
            if (text.Length < 2) return false;
            text = text[1..^1];
            into.Add(Describe(new DelimitedBlockNode
            {
                BlockKind = DelimitedBlockKind.Quote,
                Content = text,
                Inlines = Inlines(text),
                Title = meta.Title,
                Attribution = attribution,
                CitationSource = citation,
                Source = source,
            }, meta));
            return true;
        }

        private static void SplitCredit(string credit, out string? attribution, out string? citation)
        {
            int comma = credit.IndexOf(", ", StringComparison.Ordinal);
            attribution = comma < 0 ? credit : credit[..comma];
            citation = comma < 0 ? null : credit[(comma + 2)..];
        }

        // ── Delimited blocks and styled paragraphs ─────────────────────────────

        /// <summary>
        /// Moves past the delimited block at the reader. Its content is the lines from <c>First</c> to before <c>End</c>;
        /// one that is not closed takes all the lines left, with a warning.
        /// </summary>
        private (int First, int End, SourceRange Source) ReadDelimited(LineReader reader, string kind, string? terminator = null)
        {
            int open = reader.Position;
            if (terminator is null) TryGetDelimiter(reader.Line, out _, out terminator);
            for (int i = open + 1; i < reader.End; i++)
            {
                if (reader.Lines[i] != terminator) continue;
                reader.Position = i + 1;
                return (open + 1, i, reader.Range(open, i));
            }
            Warn($"Unclosed {kind} starting at line {reader.Number(open)}", reader.Range(open, open));
            reader.Position = reader.End;
            int end = reader.End;
            while (end > open + 1 && reader.Lines[end - 1].Length == 0) end--;
            return (open + 1, end, reader.Range(open, reader.End - 1));
        }

        private void BuildBlock(LineReader reader, List<AstNode> into, BlockAttributes meta, string context, bool delimited)
        {
            if (context == "table")
            {
                BuildTable(reader, into, meta);
                return;
            }

            string opener = reader.Line;
            int first = reader.Position, end;
            SourceRange source;
            string[] lines = [];
            bool compound = context is "example" or "sidebar" or "quote" or "open" or "admonition" or "abstract" or "partintro";
            if (delimited)
            {
                (first, end, source) = ReadDelimited(reader, context switch
                {
                    "comment" => "block comment",
                    "fenced" => "fenced code block",
                    _ => "delimited block",
                });
                if (!compound) lines = reader.Lines[first..end];
            }
            else
            {
                if (context is "source" or "listing" or "literal" or "verse")
                {
                    end = first + 1;
                    while (end < reader.End && reader.Lines[end].Length > 0 && reader.Lines[end] != "+") end++;
                    lines = reader.Lines[first..end];
                    reader.Position = end;
                }
                else
                {
                    lines = ReadParagraph(reader, breakAtList: false, skipComments: true);
                    end = reader.Position;
                }
                source = reader.Range(first, end - 1);
            }

            switch (context)
            {
                case "comment":
                    return;

                case "source" or "listing" or "literal" or "fenced":
                    BuildVerbatim(reader, into, meta, context, opener, lines, source);
                    return;

                case "stem" or "latexmath" or "asciimath":
                    into.Add(Describe(new StemBlockNode
                    {
                        Content = string.Join("\n", lines),
                        StemType = context == "stem" ? StemType(meta) : context,
                        Title = meta.Title,
                        Substitutions = SubstitutionKind.Verbatim,
                        Source = source,
                    }, meta));
                    return;

                case "admonition":
                {
                    var text = delimited ? null : string.Join("\n", lines);
                    var admonition = Describe(new AdmonitionNode
                    {
                        AdmonitionType = meta.Style!,
                        Title = meta.Title,
                        Text = text,
                        Inlines = text is null ? [] : InlineParser.Parse(text, meta.ResolveSubs(Normal) ?? Normal, Attributes, meta.HasOption("hardbreaks")),
                        Source = source,
                    }, meta);
                    if (delimited) ParseBlocks(reader.Slice(first, end), admonition);
                    into.Add(admonition);
                    return;
                }

                case "abstract" when !delimited:
                    into.Add(Paragraph(lines, meta, source, "abstract"));
                    return;
            }

            var kind = context switch
            {
                "example" => DelimitedBlockKind.Example,
                "sidebar" => DelimitedBlockKind.Sidebar,
                "quote" => DelimitedBlockKind.Quote,
                "verse" => DelimitedBlockKind.Verse,
                "pass" => DelimitedBlockKind.Passthrough,
                _ => DelimitedBlockKind.Open,
            };
            var content = compound && delimited || context == "partintro" ? null : string.Join("\n", lines);
            bool credited = context is "quote" or "verse";
            var block = Describe(new DelimitedBlockNode
            {
                BlockKind = kind,
                Content = content,
                Inlines = content is null || kind == DelimitedBlockKind.Passthrough ? []
                    : InlineParser.Parse(content, meta.ResolveSubs(Normal) ?? Normal, Attributes, meta.HasOption("hardbreaks")),
                Title = meta.Title,
                Style = context == "open" ? meta.Style : context is "abstract" or "partintro" ? context : null,
                Attribution = credited ? meta.Value("attribution", 2) : null,
                CitationSource = credited ? meta.Value("citetitle", 3) : null,
                IsCollapsible = kind == DelimitedBlockKind.Example && meta.HasOption("collapsible"),
                IsOpen = kind == DelimitedBlockKind.Example && meta.HasOption("open"),
                Substitutions = meta.ResolveSubs(kind == DelimitedBlockKind.Passthrough ? SubstitutionKind.None : Normal),
                Source = source,
            }, meta);
            if (compound && delimited) ParseBlocks(reader.Slice(first, end), block);
            else if (content is null) block.AddChild(Paragraph(lines, new BlockAttributes(), source, null));
            into.Add(block);
        }

        private string StemType(BlockAttributes meta)
        {
            // An empty :stem: means asciimath.
            var type = meta.Value("", 2) ?? Attributes.GetValueOrDefault("stem", "");
            return type is "latexmath" or "latex" or "tex" ? "latexmath" : "asciimath";
        }

        private void BuildVerbatim(LineReader reader, List<AstNode> into, BlockAttributes meta, string context, string opener,
            string[] lines, SourceRange source)
        {
            var defaultLanguage = Attributes.TryGetValue("source-language", out var value) && value.Length > 0 ? value : null;
            string? language = null;
            var kind = DelimitedBlockKind.Source;
            if (context == "fenced")
            {
                int comma = opener.IndexOf(',');
                language = (comma < 0 ? opener[3..] : opener[3..Math.Max(3, comma)]).Trim();
                if (language.Length == 0) language = (meta.Style == "source" ? meta.Value("language", 2) : null) ?? defaultLanguage;
            }
            else if (context == "source")
            {
                language = meta.Value("language", 2) ?? defaultLanguage;
            }
            else if (context == "listing" && meta.Style is null && (meta.Value("", 2) ?? defaultLanguage) is { } implied)
            {
                language = implied; // [,ruby] above a listing
            }
            else
            {
                kind = context == "listing" ? DelimitedBlockKind.Listing : DelimitedBlockKind.Literal;
            }

            // [source,java#id]: not in Asciidoctor, which takes all of it as the language. A final # is C# or F#.
            if (language?.IndexOf('#') is { } hash and > 0 && hash < language.Length - 1)
            {
                meta.Id ??= language[(hash + 1)..];
                language = language[..hash];
            }

            int tabSize = meta.Named.TryGetValue("tabsize", out var tabs) || Attributes.TryGetValue("tabsize", out tabs)
                ? ParseCount(tabs) : 0;
            string? indent = meta.Named.TryGetValue("indent", out var own) ? own
                : kind == DelimitedBlockKind.Source && Attributes.TryGetValue("source-indent", out own) ? own : null;
            if (indent is not null || tabSize > 0)
                AdjustIndentation(lines, indent is null ? -1 : ParseCount(indent), tabSize);

            var callouts = HasCalloutSubstitution(meta.Named.GetValueOrDefault("subs")) ? ReadCallouts(lines) : null;
            PreprocessorDirectiveEscapes.Strip(lines);
            into.Add(Describe(new DelimitedBlockNode
            {
                BlockKind = kind,
                Content = string.Join("\n", lines),
                Title = meta.Title,
                // A style no block has ([mermaid], [plantuml]) stays on it: it is how diagram blocks are recognised.
                Style = kind != DelimitedBlockKind.Source && meta.Style is { } style and not ("listing" or "literal") && IsStyleName(style) ? style : null,
                Language = language,
                Highlight = kind == DelimitedBlockKind.Source && meta.Named.TryGetValue("highlight", out var highlight) ? highlight : null,
                Callouts = callouts,
                Substitutions = meta.ResolveSubs(SubstitutionKind.Verbatim),
                Source = source,
            }, meta));
        }

        private static int ParseCount(string text) => int.TryParse(text, out var count) ? Math.Min(Math.Max(count, 0), 1000) : 0;

        // ── Callouts ───────────────────────────────────────────────────────────

        // SubstitutionKind has no value for callouts: subs= without them, or with -callouts, leaves the markers in the text.
        private static bool HasCalloutSubstitution(string? subs)
        {
            if (subs is null) return true;
            var names = subs.Split(',').Select(s => s.Trim()).ToList();
            bool incremental = names.Exists(n => n.Length > 0 && (n[0] is '+' or '-' || n[^1] == '+'));
            return incremental ? !names.Exists(n => n is "-callouts" or "-verbatim") : names.Contains("verbatim")
                // They are looked for in the escaped text.
                || names.Contains("callouts") && names.Exists(n => n is "specialchars" or "specialcharacters");
        }

        /// <summary>
        /// Takes the callout markers off the lines of a listing: one entry without text for each, in the order of the
        /// lines, or null without markers.
        /// </summary>
        private static List<CalloutEntry>? ReadCallouts(string[] lines)
        {
            List<CalloutEntry>? callouts = null;
            var markers = new List<(int Number, string Marker)>();
            int automatic = 1;
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = TakeCallouts(lines[i], markers);
                for (int m = markers.Count - 1; m >= 0; m--)
                {
                    var (number, marker) = markers[m];
                    (callouts ??= []).Add(new CalloutEntry { Number = number == -1 ? automatic++ : number, Text = "", LineNumber = i, Marker = marker, Order = callouts?.Count ?? 0 });
                }
                markers.Clear();
            }
            callouts?.Sort((a, b) => a.Number != b.Number ? a.Number.CompareTo(b.Number) : a.LineNumber.CompareTo(b.LineNumber));
            return callouts;
        }

        /// <summary>
        /// Reads a callout list. Right below a listing its entries take the place of the marker entries of their number
        /// (where a number marks several lines, the others stay as entries without text); elsewhere, or with blocks or
        /// attributes that a <see cref="CalloutEntry"/> cannot hold, it is a list of its own.
        /// </summary>
        private void ParseCalloutList(LineReader reader, List<AstNode> into, BlockAttributes meta)
        {
            int start = reader.Position;
            var items = new List<ListItemNode>();
            var numbers = new List<int>();
            while (reader.HasMore && MatchCallout(reader.Line) is { Type: ListType.Callout } marker)
            {
                items.Add(ParseListItem(reader, marker, isEntry: false));
                numbers.Add(int.TryParse(marker.Term, out var given) ? given : items.Count);
                if (!reader.SkipBlankLines()) break;
            }

            if (into.Count > 0 && into[^1] is DelimitedBlockNode { Callouts: List<CalloutEntry> callouts }
                && !callouts.Exists(c => c.Text.Length > 0) && !items.Exists(i => i.Children.Count > 0)
                && meta is { Id: null, Title: null, Style: null, Roles.Count: 0 })
            {
                for (int i = 0; i < items.Count; i++)
                {
                    int marked = callouts.FindIndex(i, c => c.Number == numbers[i]);
                    var marker = marked < 0 ? null : callouts[marked];
                    if (marker is not null) callouts.RemoveAt(marked);
                    callouts.Insert(i, new CalloutEntry
                    {
                        Number = numbers[i], Text = items[i].Text, Inlines = items[i].Inlines,
                        LineNumber = marker?.LineNumber ?? -1, Marker = marker?.Marker, Order = marker?.Order ?? 0,
                    });
                }
                return;
            }

            var list = Describe(new ListNode
            {
                ListKind = ListKind.Callout,
                Title = meta.Title,
                Source = reader.Range(start, start),
            }, meta);
            foreach (var item in items)
            {
                list.AddChild(item);
                EndAt(list, item.Source.End);
            }
            into.Add(list);
        }

        // ── Lists ──────────────────────────────────────────────────────────────

        private void ParseList(LineReader reader, List<AstNode> into, BlockAttributes meta, ListMarker first)
        {
            var type = first.Type;
            string? listStyle = meta.Style;
            if (type == ListType.Unordered && _inBibliography && into == _sectionBlocks) listStyle ??= "bibliography";
            if (type == ListType.Ordered)
            {
                // The renderers number lists by their depth. Only a marker that asks for another style needs one here.
                var implied = first.Marker switch
                {
                    "a." => "loweralpha",
                    "A." => "upperalpha",
                    "i)" => "lowerroman",
                    "I)" => "upperroman",
                    "1." => "arabic",
                    _ => OrderedStyle(first.Marker.Length - 1),
                };
                listStyle ??= implied == (_orderedDepth > 2 ? "arabic" : OrderedStyle(_orderedDepth)) ? null : implied;
                _orderedDepth++;
            }

            int start = reader.Position;
            var list = new ListNode
            {
                ListKind = type == ListType.Ordered ? ListKind.Ordered : ListKind.Unordered,
                Start = meta.Named.TryGetValue("start", out var from) && int.TryParse(from, out var number) ? number : null,
                IsReversed = type == ListType.Ordered && meta.HasOption("reversed"),
                ListStyle = listStyle,
                Title = meta.Title,
                Source = reader.Range(start, start),
            };
            Describe(list, meta);

            while (reader.HasMore && MatchBullet(reader.Line) is var marker && marker.Type == type)
            {
                var item = ParseListItem(reader, marker, isEntry: listStyle == "bibliography");
                list.AddChild(item);
                EndAt(list, item.Source.End);
                if (!reader.SkipBlankLines()) break;
            }
            if (type == ListType.Ordered) _orderedDepth--;
            into.Add(list);
        }

        private static string OrderedStyle(int depth) => depth switch
        {
            1 => "loweralpha",
            2 => "lowerroman",
            3 => "upperalpha",
            4 => "upperroman",
            _ => "arabic",
        };

        private ListItemNode ParseListItem(LineReader reader, ListMarker marker, bool isEntry)
        {
            int first = reader.Position++;
            var text = marker.Text!;
            bool? isChecked = null;
            if (marker.Type == ListType.Unordered && text.Length > 3 && text[0] == '[' && text[2] == ']' && text[3] == ' '
                && text[1] is ' ' or 'x' or '*' or 'X')
            {
                isChecked = text[1] != ' ';
                text = text[4..];
            }
            var start = StartOf(text, reader, first, 1);
            var body = new ItemText();
            var source = reader.Range(first, first);
            var blocks = ParseItemBody(reader, marker, body, out var end);
            if (body.Text is not null) text += "\n" + body.Text;
            var item = new ListItemNode
            {
                Text = text,
                Inlines = InlineParser.Parse(text, Normal, Attributes, bibliographyEntry: isEntry),
                Checked = isChecked,
                Source = end.IsNone ? source : new SourceRange(source.Start, end),
                ContentStart = start,
            };
            foreach (var block in blocks)
                item.AddChild(block);
            return item;
        }

        private void ParseDescriptionList(LineReader reader, List<AstNode> into, BlockAttributes meta, ListMarker first)
        {
            int start = reader.Position;
            var list = Describe(new DescriptionListNode
            {
                Style = meta.Style,
                Title = meta.Title,
                Source = reader.Range(start, start),
            }, meta);

            var terms = new List<string>();
            int termsStart = start;
            var marker = first;
            do
            {
                int line = reader.Position++;
                if (terms.Count == 0) termsStart = line;
                terms.Add(marker.Term);
                var body = new ItemText { Start = marker.Text is null ? SourcePosition.None : StartOf(marker.Text, reader, line, marker.Term.Length) };
                var blocks = ParseItemBody(reader, marker, body, out var end);
                var text = marker.Text is null ? body.Text ?? ""
                    : body.Text is null ? marker.Text : marker.Text + "\n" + body.Text;
                if (end.IsNone) end = reader.Range(line, line).End;
                marker = reader.HasMore ? MatchDescription(reader.Line, first.Marker) : default;
                // Terms without a description share the one of the next term.
                if (text.Length == 0 && blocks.Count == 0 && marker.Type != ListType.None) continue;

                var item = new DescriptionItemNode
                {
                    Terms = terms,
                    Description = text,
                    TermInlines = Inlines(terms[0]),
                    AllTermInlines = terms.Count > 1 ? terms.Select(Inlines).ToList() : null,
                    DescriptionInlines = Inlines(text),
                    DescriptionStart = body.Start,
                    Source = new SourceRange(reader.Range(termsStart, termsStart).Start, end),
                };
                foreach (var block in blocks)
                    item.AddChild(block);
                list.AddChild(item);
                EndAt(list, end);
                terms = [];
            }
            while (marker.Type != ListType.None);
            into.Add(list);
        }

        /// <summary>
        /// Parses what belongs to the item whose first line was read. A paragraph right below that line goes to
        /// <paramref name="item"/>; <paramref name="end"/> is where the last line ends, or none without further lines.
        /// </summary>
        private List<AstNode> ParseItemBody(LineReader outer, ListMarker marker, ItemText item, out SourcePosition end)
        {
            var blocks = new List<AstNode>();
            var reader = ReadItemLines(outer, marker);
            end = SourcePosition.None;
            if (!reader.HasMore) return blocks;
            end = reader.Range(reader.End - 1, reader.End - 1).End;

            if (_parseDepth >= MaxBlockNestingDepth)
            {
                AddTooDeep(reader, blocks);
                return blocks;
            }
            _parseDepth++;
            int orderedDepth = _orderedDepth;
            if (marker.Type == ListType.Description) _orderedDepth = 0; // as the renderers count
            try
            {
                int text = 0;
                while (text < reader.End && IsLineComment(reader.Lines[text])) text++;
                bool adjacent = text < reader.End && reader.Lines[text].Length > 0;
                bool textOnly = marker.Type == ListType.Description ? marker.Text is null : adjacent;
                ParseBlock(reader, blocks, new BlockAttributes(), marker.Type, textOnly, adjacent ? item : null);
                while (reader.HasMore)
                    ParseBlock(reader, blocks, new BlockAttributes(), marker.Type);
            }
            finally
            {
                _orderedDepth = orderedDepth;
                _parseDepth--;
            }
            return blocks;
        }

        /// <summary>One line of a list item; a continuation is a <c>+</c> line, blank once it did its work.</summary>
        private readonly record struct ItemLine(string Text, int Number, bool IsContinuation);

        /// <summary>
        /// Collects the lines of a list item: up to a sibling, or to a block that no <c>+</c> attaches. A port of
        /// Asciidoctor's <c>read_lines_for_list_item</c>, which decides where a list ends.
        /// </summary>
        private static LineReader ReadItemLines(LineReader reader, ListMarker item)
        {
            var buffer = new List<ItemLine>();
            const int Inactive = 0, Active = 1, Frozen = 2; // Frozen: a second + right below the first
            int continuation = Inactive;
            bool description = item.Type == ListType.Description;
            bool hasText = item.Text is not null;
            bool nested = false; // the + lines after a nested list starts are for its items
            int detached = -1;   // a + below a blank line

            while (reader.HasMore)
            {
                int index = reader.Position++;
                var line = reader.Lines[index];
                if (IsSibling(line)) { reader.Position = index; break; }

                bool isContinuation = line == "+";
                ItemLine? previous = buffer.Count > 0 ? buffer[^1] : null;
                if (previous is { IsContinuation: true })
                {
                    if (continuation == Inactive)
                    {
                        continuation = Active;
                        hasText = true;
                        if (!nested) buffer[^1] = buffer[^1] with { Text = "" };
                    }
                    if (isContinuation)
                    {
                        if (continuation != Frozen)
                        {
                            continuation = Frozen;
                            Add(index);
                        }
                        continue;
                    }
                }

                if (TryGetDelimiter(line, out _, out var terminator))
                {
                    if (continuation != Active) { reader.Position = index; break; }
                    Add(index);
                    while (reader.HasMore)
                    {
                        Add(reader.Position++);
                        if (buffer[^1].Text == terminator) break;
                    }
                    continuation = Inactive;
                }
                else if (description && continuation != Active && IsBlockAttributeLine(line))
                {
                    // Attribute lines end a description list, unless they are above a list nested in it.
                    while (reader.HasMore && (reader.Line.Length == 0 || IsBlockAttributeLine(reader.Line)))
                        reader.Position++;
                    if (reader.HasMore && (TryGetDelimiter(reader.Line, out _, out _)
                        || MatchListMarker(reader.Line).Type == ListType.None || IsSibling(reader.Line)))
                    {
                        reader.Position = index;
                        break;
                    }
                    for (int i = index; i < reader.Position; i++) Add(i);
                }
                else if (continuation == Active && line.Length > 0)
                {
                    if (IsIndented(line))
                    {
                        AddLiteral(index);
                        continuation = Inactive;
                    }
                    else
                    {
                        bool metadata = line[0] == '.' && TryParseBlockTitle(line, out _) || IsBlockAttributeLine(line)
                            || line[0] == ':' && IsAttributeEntry(line);
                        if (!metadata)
                        {
                            CheckNested(line);
                            continuation = Inactive;
                        }
                        Add(index);
                    }
                }
                else if (previous is { Text.Length: 0 })
                {
                    if (line.Length == 0)
                    {
                        if (!reader.SkipBlankLines()) break;
                        index = reader.Position++;
                        line = reader.Lines[index];
                        if (IsSibling(line)) { reader.Position = index; break; }
                    }
                    if (line == "+")
                    {
                        detached = buffer.Count;
                        Add(index);
                    }
                    else if (hasText)
                    {
                        if (MatchNested(line) is { Type: not ListType.None } marker)
                        {
                            Add(index);
                            nested = true;
                            if (marker is { Type: ListType.Description, Text: null }) hasText = false;
                        }
                        else if (IsIndented(line))
                        {
                            AddLiteral(index);
                        }
                        else
                        {
                            reader.Position = index;
                            break;
                        }
                    }
                    else
                    {
                        // The text of a term may follow a blank line.
                        if (!nested) buffer.RemoveAt(buffer.Count - 1);
                        Add(index);
                        hasText = true;
                    }
                }
                else if (isContinuation)
                {
                    hasText = true;
                    Add(index);
                }
                else
                {
                    if (line.Length > 0)
                    {
                        hasText = true;
                        CheckNested(line);
                    }
                    Add(index);
                }
            }

            if (detached >= 0) buffer[detached] = buffer[detached] with { Text = "" };
            while (buffer.Count > 0 && (buffer[^1].IsContinuation || buffer[^1].Text.Length == 0))
            {
                bool wasContinuation = buffer[^1].IsContinuation;
                buffer.RemoveAt(buffer.Count - 1);
                if (wasContinuation) break;
            }

            var lines = new string[buffer.Count];
            var numbers = new int[buffer.Count];
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = buffer[i].Text;
                numbers[i] = buffer[i].Number;
            }
            return new LineReader(lines, numbers, 0, lines.Length, reader.Column);

            void Add(int index) => buffer.Add(new ItemLine(reader.Lines[index], reader.Number(index), reader.Lines[index] == "+"));

            bool IsSibling(string line) => item.Type switch
            {
                ListType.Description => MatchDescription(line, item.Marker).Type != ListType.None,
                ListType.Callout => MatchCallout(line).Type != ListType.None,
                _ => MatchBullet(line) is var marker && marker.Type == item.Type && marker.Marker == item.Marker,
            };

            static ListMarker MatchNested(string line)
                => MatchBullet(line) is { Type: not ListType.None } bullet ? bullet : MatchDescription(line, sibling: null);

            void CheckNested(string line)
            {
                var marker = nested ? MatchDescription(line, sibling: null) : MatchNested(line);
                if (marker.Type == ListType.None) return;
                nested = true;
                if (marker is { Type: ListType.Description, Text: null }) hasText = false;
            }

            // An indented paragraph is taken whole: a line in it that looks like a list item is not one.
            void AddLiteral(int index)
            {
                Add(index);
                while (reader.HasMore && reader.Line.Length > 0 && reader.Line != "+" && !(description && IsSibling(reader.Line)))
                    Add(reader.Position++);
            }
        }

        private static bool IsAttributeEntry(string line)
            => TryParseAttributeUnset(line, out _) || TryParseAttribute(line, 0, [], out _, out _);

        // ── Tables ─────────────────────────────────────────────────────────────

        private void BuildTable(LineReader reader, List<AstNode> into, BlockAttributes meta)
        {
            char hint = reader.Line[0];
            var (first, end, source) = ReadDelimited(reader, "table");
            string name = hint switch { ',' => "csv", ':' => "dsv", _ => meta.Named.GetValueOrDefault("format")?.ToLowerInvariant() ?? "psv" };
            if (name is not ("csv" or "tsv" or "dsv")) name = "psv";
            string? separator = meta.Named.GetValueOrDefault("separator");
            if (separator == "\\t") separator = "\t";
            if (string.IsNullOrEmpty(separator))
                separator = name switch { "csv" => ",", "tsv" => "\t", "dsv" => ":", _ => hint == '!' ? "!" : "|" };
            var format = new TableFormat(name == "tsv" ? "csv" : name, separator!,
                ParseColumnSpecs(meta.Named.GetValueOrDefault("cols")), meta.HasOption("header"), meta.HasOption("noheader"));
            // The table parser counts lines from the start of the array it is given.
            var tableDiagnostics = new List<Diagnostic>();
            var table = ParseTable(reader.Lines, first, end, meta, format, Attributes, tableDiagnostics);

            var origin = new SourcePosition(reader.Number(first - 1) - (first - 1), 1);
            if (origin.Line != 1)
            {
                foreach (var row in table.Children)
                    ShiftNodeSourceToAbsolute(row, origin);
            }
            foreach (var diagnostic in tableDiagnostics)
                diagnostics.Add(diagnostic with { Range = ShiftRangeByOrigin(diagnostic.Range, origin) });
            table.Source = source;
            table.Title = meta.Title;
            Describe(table, meta);
            if (meta.Named.GetValueOrDefault("float") is { Length: > 0 } side)
                table.Roles = [side, .. table.Roles]; // as for images
            into.Add(table);
        }
    }
}
