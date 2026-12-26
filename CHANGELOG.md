# Changelog

All notable changes to this project are documented in this file.
Format follows [Keep a Changelog](https://keepachangelog.com/).

## [Unreleased]

## [1.0.62] - 2026-12-26

Compared with Asciidoctor 2.0.26 on documents outside the conformance corpus.
What still differs is in item 14 of `docs/DEFERRED-PARITY-ITEMS.md`.

### Added

- **AST**: `Title` on `ParagraphNode`, `ListNode`, `DescriptionListNode`,
  `VideoNode`, `AudioNode`, `InlineImageNode` and `InlineLinkMacroNode`;
  `BlockNode.OwnCaption` (`[caption=]`); `DelimitedBlockNode.IsOpen`
  (`%collapsible%open`); `ListNode.IsReversed`; `ListKind.Callout` for a callout
  list apart from a listing; `CalloutEntry.Marker`; `TocEntry.TitleInlines`;
  `Id` on `StrongInlineNode`, `EmphasisInlineNode`, `MonospaceInlineNode` and
  `InlineLinkMacroNode`; `InlineLinkMacroNode.IsBare` and `.Options`; `Role` and
  `Window` on `InterDocumentXrefNode` and `InlineImageNode`;
  `InlineImageNode.Link`; `BlockImageNode.Window`; `TableNode.Width`;
  `TableColumnSpec.IsAutoWidth`; `Options` and `Settings` on `VideoNode` and
  `AudioNode`.
- **Layout**: `Title` on `ParagraphLayout`, `ListLayout` and
  `DescriptionListLayout`; `DescriptionItemLayout.Blocks`, the blocks below a
  description. A renderer of its own has to draw them.
- **Parser**: the attributes `doctitle`, `pp`, `sectids`, `safe-mode-name`,
  `safe-mode-level` and `safe-mode-<name>`; document titles underlined with `=`;
  `footnoteref:[id,text]`; `%noheader`, `separator=` and `3*|` in tables.
- **HTML**: `:sectnums: all`, `:partnums:`, `:sectanchors: after`,
  `:xrefstyle:` for sections further down, `reversed` lists, icon sizes and links.
- **PDF**: SVG images are drawn with their strokes, dashes, lines, ellipses,
  rounded corners, arcs, groups, transforms, markers, `use`, gradients, clip
  paths, opacity and style sheets (element, class and id selectors). Before,
  only filled paths, polygons, rectangles and circles were read, so a diagram
  came out as unlabelled blobs.
- **PDF**: text in an SVG is text in the PDF, which can be selected and
  searched. Sans-serif text is Helvetica, or the embedded font of the document
  in accessible output.

### Changed

- **HTML**: embedded output has `<div id="preamble">` too. The table of contents
  has `class="toc"` there, and `toc::[]` keeps its place inside its section.
  `:toc: macro` without a `toc::[]` shows none (also PDF).
- **Parser**: `:toc:`, `:toc!:` and `:toclevels:` count in the header only.
- **Parser**: a bibliography is a `ListNode` with the style `bibliography`.
  `BibliographyEntryNode` remains for documents made in code.
- **Parser**: `SectionNode.SectnumsEnabled` is false for a special section
  (glossary, preface, …) unless `:sectnums: all`; `Style` holds `float` for a
  `[float]` heading.
- **Parser**: ids of sections come from the text of the title without its links
  and markup, so some ids change. `:!sectids:` leaves them out.
- **Parser**: a table row wider than the table, and an incomplete last row, are
  dropped with a warning. Comment lines in a table are not shown.
- **Parser**: `video::x[autoplay]` names the poster, as in Asciidoctor; write
  `opts=autoplay`. `image:a.png[x = y]` is an attribute, not the alternative
  text. An alternative text no longer stands in for a missing title in `<<id>>`.
- **Parser**: ftp, irc and file addresses become links; an address inside a word
  or in quotes does not.
- **HTML, PDF, Layout, EPUB, Reveal.js**: numbers of sections come from one
  place. Parts have a number only with `:partnums:`, sections of an appendix
  count A.1, and EPUB follows `:sectnumlevels:`.
- **PDF**: an SVG is cut at its `viewBox` and keeps its proportions when `width`
  and `height` have others. A file that is not well-formed XML is drawn up to
  the error.
- **PDF**: a letter that neither its own font nor the fallback fonts have, such
  as Chinese in code or in a diagram, is taken from the body font of the theme.
- **PDF** (`LayoutPages`): the text of an SVG on the title page is listed as
  `PdfPageText`, and moved shapes are listed where they are drawn.

### Fixed

- **Parser**: titles, ids, roles and options of paragraphs and lists were lost;
  attribute lines such as `[,ruby,subs=attributes+]`, `[sidebar#id.role]` and
  `[[id,text]]` were misread, or lost across a blank line.
- **Parser**: a list ended early at an attached block, and a list with `-` after
  a term became a literal block. The body has one recursive reader now, so
  attached and nested blocks follow the same rules as those of the top level.
- **Parser**: in text, ids and roles before a mark, `\` before a mark, macro or
  replacement, passthroughs that hold attributes, marks in the values of
  attributes, and marks next to punctuation follow Asciidoctor's rules.
- **HTML** and the other converters: the value of `+<u>+` was written as markup;
  a quote in a role, a table setting or the address of an image could end the
  HTML attribute.
- **Parser**: tables without `cols`, quoted CSV cells over several lines, and
  cells with several paragraphs. The specifier of a cell counts after any
  separator (item 13).
- **HTML**: autowidth and `width=` tables, `ends` frames, styles of lists, check
  marks, captions, callout numbers, images, icons, videos and sounds.
- **HTML, PDF, Layout**: `<<id>>` shows the title or reference text of every
  kind of block.
- **Layout, Avalonia**: blocks below a description, and all terms but the first
  of several, were not shown.
- **DocBook**: parts, prefaces, glossaries, colophons and dedications have their
  own element; bibliographies are a `bibliodiv`.
- **EPUB, Reveal.js, Layout**: entries of a bibliography were not shown.
- **PDF**: the line beside a note, an example, a quote or a sidebar that goes on over
  several pages is drawn on each of them; it was drawn on the last page only, at a wrong
  height. The rule beside a tall note with an icon no longer reaches the text above it,
  the label or the icon stays with the first line, and a note inside another block keeps
  its text clear of its bar.
- **PDF**: code shows the numbers of its callouts; code that goes on over a page keeps its
  padding there.

## [1.0.61] - 2026-12-24

### Added

- **PDF** (`PdfRenderOptions.SafeMode`, `PdfThemeLoader.Load(…, safeMode)`):
  at `Safe` or higher an image is read only from within `BaseDirectory`. The
  default stays `Unsafe`, because a generated diagram image usually sits in a
  cache folder outside the document's. The CLI passes its `--safe-mode`.
- **Core** (`AssetPath.IsWithin`): the one test for "this file is under that
  folder" that includes, data URIs, EPUB and PDF images and docinfo now share.

### Changed

- **CLI** (`adocnet`): diagram blocks are rendered through the Kroki web
  service only when asked for with `-r asciidoctor-kroki`. Without it they stay
  listings and a note says so. Before, any `[plantuml]`, `[mermaid]`, … block
  sent its source to `https://kroki.io` unless `--safe-mode secure` was given.
- **CLI**: a write that fails (missing folder, no permission) ends with exit
  code 1. It printed the error and returned 0.
- **Extensions** (`ExtensionDirectoryLoader`): an installed extension whose
  `apiVersion` does not match the host is skipped with a warning. It was loaded
  and only `ext status` reported the mismatch. A version with no minor part
  (`"1"`) counts as `1.0`.
- **CLI** (`ext status`): uses the loader's API-version test, so an `apiVersion`
  that is not a version number is reported as incompatible, as loading treats it.
- **CLI** (`adocnet.json`): the keys `allowUriRead` and `includeMaxDepth` are
  gone. Nothing read them; a file that still has them loads as before.

### Fixed

- **CLI** (`ext remove`, `ext install --force`): the extension name must be a
  plain folder name under the extensions directory. A path, `..` or a name
  taken from a manifest could delete a folder anywhere on disk.
- **CLI**: PDF and EPUB carry their images, and `-a data-uri` and docinfo files
  work: the converters now get the folder of the converted file as base
  directory.
- **CLI** (`--watch`): a changed include rebuilds the watched document instead
  of overwriting its output with the include alone; a file named without a
  folder no longer fails to rebuild. Changes that arrive together build one
  after the other.
- **CLI** (`-r asciidoctor-kroki` on a folder): diagram images are cached beside
  each document, not beside the folder, so `--safe-mode safe` and `-a data-uri`
  still find them.
- **Extensions** (`ExtensionRegistry`): installing or removing an extension no
  longer turns the disabled ones back on.
- **Parser** (`IncludeExpander`): in safe mode a nested include is checked
  against the folder of the top document, not the folder of the file that
  contains it, so `chapters/one.adoc` can include `../shared/note.adoc`.
- **Parser** (`IncludeExpander`): an `include::` under `ifdef`/`ifndef` is
  expanded when the condition names several attributes (`a,b`, `a+b`), a
  built-in attribute, or one set in an earlier include. It was left in the
  output as text. An attribute in an include path takes the value set above the
  directive, not the last one in the file.
- **Parser** (`InlineParser`): inline nesting stops at 32 levels; deeper text is
  kept as plain text. Six hundred nested `footnote:[` ended the process with a
  stack overflow.
- **Parser** (`BlockParser`): an attribute whose value passes 65,536 characters
  once its references are expanded keeps the references as written and reports
  a warning; the expansion stops at that length. A chain of definitions that
  each double the previous one used gigabytes of memory.
- **HTML** (`HtmlRenderer`): a footnote inside a footnote renders; it threw
  "Collection was modified".
- **HTML, Reveal.js**: the source of a formula (`stem:[a<b]`, `[stem]` blocks)
  is escaped, as Asciidoctor does. It was copied into the page as markup.
- **Reveal.js**: `:revealjs_width:` and `:revealjs_height:` reach the script
  only as a number or a quoted size (`'100%'`); any other value is left out
  instead of running as code.
- **DocBook** (`DocBookRenderer`): characters XML does not allow, such as the
  ESC of pasted colour terminal output, are dropped. They ended the conversion
  with an exception.
- **HTML** (docinfo): docinfo files are not read in secure mode, as in
  Asciidoctor, and in safe mode the private file (`<docname>-docinfo.html`)
  must be inside the base directory. A document could set `:docname:` to a path
  and pull any `…-docinfo.html` file into the page.
- **PDF**: the spaces that open a line of a verse are kept, as its indentation.
- **PDF**: a no-break space in a standard font is measured as wide as it is
  drawn. It counted double, so a line with `{nbsp}` wrapped early.
- **PDF**: with `:toc:` each footnote is listed once, with the number its
  marker shows. The two layout passes shared one footnote list.
- **PDF**: a code line of emoji longer than the page width wraps instead of
  throwing, and `:sectnumlevels:` above 6 no longer throws on a deep title.
- **EPUB** (book doctype): every chapter keeps its own file. The file name is
  the title slug; a title without ASCII letters or digits takes `chapter-N`, and
  a repeated title takes a counter. Before, `== Введение` and `== Глава` shared
  `_.xhtml`, two `== Same` chapters shared `_same.xhtml`, and only the last one
  was in the book.
- **EPUB** (book doctype): text before the first chapter is written as a first
  chapter. It was left out.
- **EPUB**: footnote text is written at the end of its chapter, with links in
  both directions; a named footnote referenced again reuses its number, in a
  later chapter of a book too (there without a link). The mark was a fixed `[*]`
  and the text was dropped.
- **EPUB**: table `frame` and `grid` values are escaped in the class attribute.
- **Live preview** (`IncrementalHtmlRenderer`, `AdocEngine.ConvertIncrementalHtml`):
  a page with a preamble, `:sectnums:`, `:toc:`, footnotes, a titled block, a
  cross reference, an appendix or the parts of a book is rendered in full after
  an edit. Pasting in the one changed section replaced the wrong section after
  a preamble, restarted section, footnote, caption, appendix and part numbers at
  1, and lost the title a cross reference shows.
- **Importers** (Word, HTML, Markdown, PDF text): a paragraph that opens with a
  dot and a letter (`.NET is required`) is kept; it became a block title and
  vanished. A paragraph that reads `ifdef::…[]`, `endif::[]` or `include::…[]`
  stays text instead of hiding what follows or reading a file. `pass:[…]` is
  neutralised wherever it stands, also inside a word (`xpass:[<script>]`),
  inside a bold or italic pair, after a URL and inside another macro, where it
  used to put live markup in the result. Text where one construct sits inside
  another (a macro, an arrow or `_word_` inside `*…*` or a URL; `**word**`,
  `__init__`) is wrapped in a passthrough instead of getting one backslash,
  which left the inner one live.
- **Word importer**: tables nested more than 16 deep are kept as the text of
  their cells, with a `table.depth` entry in the report. A file with thousands
  of nested tables ended the process with a stack overflow.
- **PDF** (`SvgParser`, `ImageParser`): an SVG shape with an `id` (or another
  attribute ending in `d`, `width`, …) is drawn; path data with a stray
  character and a PNG with a negative chunk length end instead of running
  forever.

## [1.0.60] - 2026-12-21

### Added

- **Parser**: a warning for a row span that runs past the end of its table
  (`.18+` where only 16 rows follow), on the span's own text, so an editor can
  point at it and change it. The rows it counted on do not exist, so the cells
  after it land in the wrong columns.

## [1.0.59] - 2026-12-18

### Added

- **Layout** (`DescriptionListLayout.Style`): the list's style, such as
  "horizontal".

### Fixed

- **Parser**: a description list after an attribute line, a title or a comment
  is a list of its own, as in Asciidoctor. It was joined to the list before
  it, and its id was lost, so a cross-reference to it was not found.
- **Emitter**: two such lists stay two when written.
- **Avalonia**: a table whose words do not fit side by side gets smaller text,
  as in the PDF, down to 60 %; past that its widest columns break their words.
  It ran off the page.
- **Avalonia**: a table cell that starts with a symbol its font lacks (an
  arrow, a check mark) has its first line level with its neighbours'.
- **Avalonia**: a `[horizontal]` description list has each term beside its
  description.
- **Avalonia**, **PDF**: a link or a footnote mark in a table header has the
  header's text colour; the link colour hardly showed on its background.
- **PDF**: a table cell over several rows is drawn as one: no rule crosses it,
  its text uses the height of all its rows, and it goes on at the top of the
  next page. A table that goes on has a rule at the bottom of the page.
- **PDF**: an `h|` cell below the header row looks like a header cell.
- **PDF**: a table's title is above it, numbered ("Table 1. Title", with
  `table-caption` for another word). It was missing.
- **PDF**: a table cell with a footnote keeps its links and its formatting;
  with the standard fonts a cell's links work too.
- **PDF**: a footnote mark that does not fit on the line goes to the next one
  with its word. It ran past the margin or out of its table cell.
- **Importers** (`PdfImporter`): the same line at the end of a page and at the
  start of the next is text, not a running header or footer, and is kept.

## [1.0.58] - 2026-12-18

### Fixed

- **Parser**: in a table without `cols` whose header row has a cell spanning
  columns (`| a 2+| b`), each spanned column counts. The cell counted as one,
  so the rows below were cut at the wrong place and a last one could be
  dropped. A column span is limited to 1000, as the number of columns is.
- **HTML**, **EPUB**, **Reveal.js**: the `<colgroup>` of such a table has a
  `<col>` for each column (in HTML for `%autowidth`; the others were right).
- **Parser**: a table cell spec is read as Asciidoctor reads it: it touches
  its separator and follows whitespace. An alignment is understood, alone or
  with a span and a style (`^|`, `>|`, `.^|`, `2+^.>e|`), and a cell has a
  `VerticalAlignment`; before, `^|` left the cell on the left and the `^`
  could show as text. A single letter that is the whole text of a cell is
  text: in `| e | f`, the `f` is no longer italic. A letter that names no
  style is read and ignored (`| x z| y`).
- **Emitter**: a cell's vertical alignment is written (`.^|`), and text that
  ends in what reads as a spec (`x a`, `x 2+`) gets a space before the next
  separator, so that it stays in its cell.
- **Parser**: a checklist item that starts a list inside an item of another
  kind of list (`. one` then `* [ ] two`) has its box; the `[ ]` showed as
  text.
- **HTML**: the box of an unchecked checklist item is `&#10063;`, as in
  Asciidoctor, not `&#10007;`.

## [1.0.57] - 2026-12-16

### Added

- **Importers** (`MarkdownParser`, `MarkdownImporter`, `HtmlImporter`): GitHub's
  alerts are admonitions: a quote whose first line is only `[!NOTE]`, `[!TIP]`,
  `[!IMPORTANT]`, `[!WARNING]` or `[!CAUTION]`, and the `.markdown-alert` HTML
  GitHub makes of it. The quotes GitHub leaves as quotes stay quotes.
- **Avalonia** (`AvaloniaRenderTheme.SyntaxBrushes`): the colours of keywords,
  strings, comments… in source blocks, with or without callouts. Empty by
  default: code is not coloured. Blocks over 20,000 characters stay plain.
- **Avalonia** (`AvaloniaRenderer`): a list item's bullet, number or checkbox is
  a `TextBlock` of its own beside the one with the text. Wrapped lines start
  under the text instead of under the marker, and the texts of a numbered list
  start at the same place.
- **AST**: `AdmonitionNode.ContentStart`, the position of the text past the
  `NOTE: ` marker, and `DelimitedBlockNode.Inlines`, the parsed text of a verse
  and of a quote written as a paragraph.
- **Layout**, **Avalonia**: the `underline` role underlines (`UnderlineRun`),
  alone or with `line-through`. It showed as bold.
- **Importers** (`MarkdownParser`): `<u>`, `<ins>`, `<mark>`, `<s>`, `<del>`,
  `<strike>`, `<sub>` and `<sup>` pairs in a Markdown text are the nodes
  AsciiDoc has for them, as `MarkdownImporter` already wrote them, so the
  layout, the PDF and the EPUB show the look. They were raw tags.
- **Importers** (`MarkdownParser`, `MarkdownImporter`): an `<img>` tag by itself
  in a Markdown text is an image, with its `width` and `height`. It was raw
  HTML, which only the HTML output showed.
- **AST**, **Layout**: `BlockImageNode.Alignment` and `ImageLayout.Alignment`,
  where `align=` or `float=` puts an image across the page. The page and the PDF
  put it there; it was always on the left.

### Fixed

- **PDF** (`PdfRenderer`): images have the `width` and `height` they are given,
  in pixels or percent, instead of always their own size. An image that does not
  fit on the rest of the page goes to the next one with its caption, and one
  taller than a page is made smaller; both ran off the bottom.
- **Avalonia** (`AvaloniaRenderer`): an image with a size larger than its own is
  enlarged to it, as in the HTML.
- **Parser** (`BlockParser`), **Emitter**, **Importers**: a quoted attribute of
  an image keeps its commas (`image::a.png["A cat, asleep",300]`), and is
  written so. `image::a.png[width=300]` is a width; it was the alternative text.
- **PDF**, **HTML**: coloured source blocks (`PdfRenderOptions.SyntaxColors`,
  `HtmlRenderOptions.EnableSyntaxHighlighting`) keep what plain ones have. In
  the PDF, long lines wrap instead of running off the page, a comment over
  several lines keeps its colour, and the text after the block has the body
  colour instead of black. In the HTML, callout numbers, `highlight="…"` lines
  and expanded attributes are no longer dropped.
- **PDF**, **Layout**: a `[source]` block without a language takes the one of
  `:source-language:`, as in the HTML.
- **Core** (`SyntaxTokenizer`): SQL is recognised in lower case too; a string
  left open ends with its line instead of at the next quote, and a long line of
  escaped quotes, or of spaces in XML, no longer takes minutes; C# and Java strings in `"""` span
  lines; quotes in the text of XML and HTML are text; a C# indexer (`a[i]`) is
  not an attribute.
- **Parser** (`BlockParser`): the source range of a list and of its items ends
  with the last line that belongs to them: further lines of the text, blocks
  attached with `+`, nested lists. It ended on the first line of the last item.
  The same holds for description lists, and a list nested in a description now
  has a range. Each cell of a CSV, DSV or TSV table has the range of its own
  text instead of its whole row's; a cell with escaped quotes, and those after
  it on the row, keep the row's.
- **Layout** (`LayoutBuilder`): the text of a one-line admonition (`NOTE: text`)
  is placed past its marker instead of at the start of the line. A quote
  written as a paragraph (`[quote, Author]` without `____`) keeps its text.
- **PDF** (`PdfRenderer`): verses, open blocks and the text of a quote written
  as a paragraph are drawn instead of left out, and quotes and verses end with
  their author and source.
- **PDF** (`PdfRenderer`): marked words (`#word#`), words with a role
  (`[.line-through]#word#`), index terms (`((term))`) and links to other
  documents are drawn instead of left out, in headings and table cells too.
  Marked words have a yellow background, the `line-through` and `underline`
  roles their lines, superscript and subscript their size and place.
- **EPUB**: index terms are no longer left out, and words with a role are
  written with it instead of as marked.
- **Parser** (`InlineParser`), **Emitter**: `\]` in the text of a formula, a
  link, a cross-reference or another macro is a bracket of that text, as in
  Asciidoctor, and is written back so. It ended the macro.
- **Parser** (`InlineParser`): plain text with an escaped mark (`\*`) or curly
  quotes (`` "`text`" ``) has the range it was written in. It started one
  column late for each character that is not part of the text.
- **Layout** (`LayoutBuilder`): an index term with a comma shows all its text.
- **HTML**, **EPUB**: the style sheets show the `underline`, `overline` and
  `line-through` roles.

## [1.0.56] - 2026-12-09

### Fixed

- **Layout** (`LayoutBuilder`): with `:sectnums:`, headings and table of
  contents entries carry their section number ("1.2. "), as the PDF converter
  numbers them: `:sectnumlevels:` (3 by default) and a section's own
  `:sectnums:` state are honoured, discrete headings get none. Numbers run
  across the whole document, so `Build(document, children)` numbers a section
  as the full build does.
- **Avalonia** (`AvaloniaRenderer`): a long line in a listing or source block
  wraps, as in the PDF, instead of running off the edge. A page break (`<<<`)
  shows as a dashed rule in the flow preview; the paged renderers still start a
  new page. `IncrementalAvaloniaRenderer` re-renders the whole document when an
  edit changes a section's level or numbering, so later sections keep the right
  numbers.

## [1.0.55] - 2026-12-09

### Added

- **Importers** (`AdocNet.Importers.Editing`): the Markdown editing helpers an
  editor needs, moved here from the Ascolotl editor so the Markdown grammar has
  one home:
  - `MarkdownSyntax` colours one line of Markdown (`Heading`, `Delimiter`,
    `Comment`, `ListMarker`, `Admonition`, `Macro`, `Monospace` spans), with no
    block state, so a miss only costs a colour.
  - `MarkdownBlocks` answers the line-level questions: fences (and the fence
    that closes one), headings, pipe table delimiter rows and cell splitting,
    and reference link labels.
  - `MarkdownTableEditing` applies row and column edits to the pipe table around
    a caret (insert, delete, move, sort) and writes it back aligned, keeping the
    header first and the indentation of the table's first row.

- **Parser** (`AdocNet.Parser`): `AsciiDocBlocks` exposes the verbatim-block
  detection an editor needs (listing, literal, passthrough and fenced code
  blocks: `IsInsideVerbatim`, `IsVerbatimFence`), moved here from the Ascolotl
  editor so AsciiDoc's block grammar has one home.

## [1.0.54] - 2026-12-08

### Fixed

- **Core** (`AdocEngine.ConvertFile`): the file's date attributes are set on the
  parsed document instead of being prepended to the source text. Diagnostic line
  numbers now match the file, `:skip-front-matter:` works through this entry
  point, and `:doctime:` / `:docdatetime:` are populated exactly as
  `AdocParser.Parse` populates them. A file conversion also salts its render
  cache key with the file's identity and last-write time, so a cached render
  cannot outlive a change to the file's timestamp.
- **Caching**: an unwritable persistent cache (read-only or redirected profile
  directory, entries held by another process) degrades to a cache miss instead
  of failing a conversion that has already succeeded. Cache writes now use a
  uniquely named temp file and an atomic replace on .NET 5+. A temp file left by
  a write that was cut short is deleted by a later write once it is ten minutes
  old.
- **Emitter**: `toc::[]`, `index::[]`, bibliography entries, list and description
  items, table rows and cells, and every inline kind (index terms included) are
  emitted as their source form instead of an `// [emitter: unhandled …]` marker,
  so editing a document through the emitter no longer corrupts those nodes. A
  section holding bibliography entries keeps its `[bibliography]` line, so the
  entries parse back as bibliography entries.
  `Emit(AstNode)` is now complete for every concrete AST node type, and a
  reflection-driven test fails if a new node type is added without an emitter.
- **Extensions**: hot-reload serialises its debounce timer against disposal, so a
  concurrent watcher event can no longer drop or leak a reload.

### Changed

- Literal `StartsWith` / `EndsWith` comparisons in the parser and the HTML,
  DocBook and man renderers use `StringComparison.Ordinal` instead of the current
  culture.
- The PDF writer's in-document link prefix has a single definition instead of a
  literal repeated across the renderer and the writer.
- Uncached rendering and render-to-string no longer copy the whole document
  buffer, and cache-key building caches the options property list per type.

## [1.0.53] - 2026-12-08

### Fixed

- Paged Avalonia preview (`PagedAvaloniaRenderer`): a block after a picture
  shown for the first time starts below it. The picture was still decoding
  when its block was measured, so the next blocks were placed over it, and
  its caption below them. Pages now wait for each picture before measuring
  its block.

## [1.0.52] - 2026-12-07

### Added

- **Layout** (`AdocNet.Layout`): `ExampleLayout` and `SidebarLayout` (content
  blocks and title), `KeyboardRun` (the keys of `kbd:`), `CalloutLayout` and
  `CodeBlockLayout.Callouts`, `ImageRun.Width`/`Height`,
  `TableCellLayout.Alignment`.
- `AdocNet.Avalonia` depends on `Svg.Controls.Skia.Avalonia` (and names
  `Avalonia.Skia` at Avalonia's version) to draw SVG images.

### Fixed

- Avalonia preview: SVG images are drawn, block and inline. They showed their
  alternative text. An SVG that links to another file or a web address
  (`href`, `url()`, `@import`) still shows its alternative text, so a preview
  never makes a network request.
- Avalonia preview: an inline image honours its width and height
  (`image:a.png[alt,48]`, `width=48`). It was drawn at full size.
- Avalonia preview: table cells are aligned as their column (`cols="<,^,>"`,
  Markdown `:---:`). Every cell was left-aligned.
- Avalonia preview: source callouts show their circled number at the end of
  the line they mark, and the callout list after the block shows each
  explanation after its number. The number and the list were dropped.
- Parser: `mailto:address[text]` is a link to the address showing the text;
  `mailto:address[text,subject,body]` adds the subject and body, as
  Asciidoctor does. It was shown as written, with only the address linked.
  This fixes every converter.
- Avalonia preview: `menu:File[Save As]` shows the bold menu path
  `File › Save As`, `btn:[OK]` a bold `[OK]`, and `kbd:[Ctrl+S]` each key on
  a key patch. They showed the last item, or plain text.
- Layout: example blocks (`====`) and sidebars (`****`) keep their title and
  are framed in the Avalonia preview. A titled example is numbered across
  the document ("Example 2. Title", `:example-caption:` honoured), also when
  its children are laid out alone. Their content was spread into the page,
  without the title.
- Markdown (`MarkdownParser`): headings get GitHub's ids (`## Tables` is
  `tables`, then `tables-1`), so a link written for GitHub (`[x](#tables)`)
  lands. They got AsciiDoc ids (`_tables`).

## [1.0.51] - 2026-12-07

### Added

- **`PdfPageText.Href`** (`AdocNet.Converters.Pdf`): where a page item links
  to. Every piece of a TOC line (title, dot leader, page number) has its
  section's `#id`.
- **`LayoutBuilder.Build(document, children)`** (`AdocNet.Layout`): lays out
  some top-level children in the whole document's context (attributes, cross
  reference titles). `IncrementalAvaloniaRenderer` uses it.

### Fixed

- Layout: cross references (`<<id>>`, `<<id,text>>`, `xref:id[text]`) are
  `LinkRun`s to `#id`, so `AvaloniaRenderer` raises `LinkClicked` with `#id`.
  They were plain text. A reference to another document stays text.
- Layout: a cross reference without text shows its target's reftext or title,
  as Asciidoctor does, else `[id]`. It showed the id. A reference that names a
  title (`<<Section Title>>`) links to that section's id.
- Layout: the entries of a table of contents, at every level, are `LinkRun`s
  to their sections. They were plain text.
- Page preview (`PagedAvaloniaRenderer.RenderPages` with a PDF layout): a TOC
  line raises `LinkClicked` with its section's `#id` when clicked anywhere on
  its title, dot leader or page number.
- `IncrementalAvaloniaRenderer`: each child is laid out with the document's
  attributes, so admonition captions such as `:note-caption:` apply there too.

## [1.0.50] - 2026-12-04

### Added

- **`AvaloniaRenderTheme.ImageBackground`** (`AdocNet.Avalonia`): a brush drawn
  right behind each image, block and inline, with no padding, so it shows only
  through transparent pixels. A host with a dark page sets a light one, and
  diagrams or logos drawn in black on a transparent ground stay visible. Null
  (the default) draws none, as before.

## [1.0.49] - 2026-12-03

### Fixed

- Page preview (`PagedAvaloniaRenderer.RenderPages` with a PDF layout): with
  a table of contents under the document title (no title page), the body
  starts below the TOC, where the PDF starts it. It started right under the
  title, and the TOC's entries were drawn over the first section.

## [1.0.48] - 2026-12-01

### Added

- **`AdmonitionNode.Caption(documentAttributes)`** (`AdocNet.Ast`): an
  admonition's label, the document's `<type>-caption` attribute
  (`:note-caption: Hinweis`), else the type in title case ("Note"). HTML, PDF
  and the layout use it.
- **`AdmonitionLayout.Caption`** (`AdocNet.Layout`): that label, as written.

### Changed

- `PagedAvaloniaRenderer`: pages no longer take text properties from the
  control that hosts them. Body text uses `AvaloniaRenderTheme.BodyFont` (else
  the platform default font) at `AvaloniaRenderTheme.BodyFontSize`, regular and
  upright. Set the theme to choose the pages' text.

### Fixed

- Page preview (`PagedAvaloniaRenderer`): a heading after a paragraph kept its
  top margin. Blocks were measured before the pages joined the host, so at
  Avalonia's default text size (12), then shown at the host's (14 with the
  Fluent theme): every block showed taller than measured and ran into the
  next. Where the larger text added a line, as a paragraph with an inline
  formula often did, the next heading lost its top margin.
- Page preview: a block continuing onto a further page no longer drops its
  last line when the band's text, once its padding is rounded to whole
  pixels, is a fraction of a pixel short of its lines.
- Admonition captions (`:note-caption:`, `:tip-caption:`,
  `:important-caption:`, `:warning-caption:`, `:caution-caption:`) label the
  admonition in the Avalonia preview and in PDF, as in HTML: in capitals,
  as Asciidoctor's stylesheet and Asciidoctor PDF show them ("HINWEIS"). The
  PDF speaks the caption ("Hinweis"). Both showed the type ("NOTE").

## [1.0.47] - 2026-11-27

### Added

- **`AssetPath.Image(target, imagesDir)`** (`AdocNet.Core`): the path an image
  is written with, as Asciidoctor's `image_uri` gives it. A URL or `data:` URI
  stays as written; any other target is joined to `:imagesdir:` unless it
  starts with `/`, its `.` segments dropped, its `..` segments folded and its
  spaces encoded as `%20`. `AssetPath.IsUri` tells URIs from paths the same way,
  and `AssetPath.ImageAlt(alt, target)` gives an image's alt text (see Fixed).
- **`EpubRenderOptions.BaseDirectory`** and **`EpubRenderOptions.SafeMode`**:
  where the document's images are read from, so the EPUB carries them (see
  Fixed).

### Fixed

- HTML and DocBook: images are written under `:imagesdir:`, as Asciidoctor
  writes them: with `:imagesdir: img`, `image::a.png[]` gives `img/a.png`. The
  bare target was written, so a page or book shown away from the images folder
  showed none of them.
- HTML, DocBook and EPUB: an image without alt text, `image::my_pic-1.png[]`,
  is written with Asciidoctor's default alt, its file name without the
  extension and with `_` and `-` as spaces: `alt="my pic 1"`. An empty alt was
  written, and DocBook left out the text object. The AST keeps the alt as
  given, so the accessible PDF still warns of a missing one.
- EPUB: the document's images are carried in the book. With
  `EpubRenderOptions.BaseDirectory` set, each local PNG, JPEG, GIF, SVG or WebP
  image found there is written into the EPUB and listed in its manifest, and
  the chapter refers to the copy; at the default `SafeMode.Safe`, only images
  inside the base directory are read. The chapters referred to files the book
  did not hold, so no image showed. Without a base directory the chapters refer
  to the images under `:imagesdir:`, as written.

## [1.0.46] - 2026-11-26

### Added

- **`AvaloniaRenderTheme.AdmonitionPalettes`** (`AdocNet.Avalonia`): the left
  bar, background and label colours of each admonition kind, as
  `AdmonitionPalette` values. They were fixed light colours, so on a host's
  dark page an admonition's text, which inherits the host's foreground, stood
  on a light background. The defaults, `LightAdmonitionPalettes`, are
  unchanged; a kind missing from the map uses its NOTE colours.

## [1.0.45] - 2026-11-23

### Fixed

- PDF: PNG images were written as raw deflate data under `/FlateDecode`,
  which expects a zlib stream (header and Adler-32 checksum). Strict readers,
  such as the Windows PDF renderer, drew them blank. They are now zlib
  streams, like the content and font streams.

## [1.0.44] - 2026-11-23

### Added

- **`DiagramPass`** (`AdocNet.Core`, namespace `AdocNet.Extensions`): diagram
  blocks for applications that call the parser and converters directly.
  `Apply(document)` swaps each diagram block whose image is made for an image
  block with the same source range, id, roles and title, and returns the
  number still pending; `GenerateAsync(document)` makes the missing images on
  a worker thread, one at a time, cached by language and source.
  `Apply(document, embed: true)` writes the images as `data:` URIs for HTML
  and EPUB exports. Nothing runs without a runner the application chooses:
  Kroki for every diagram type, or one runner per language.
- **`IStemRenderer`** and **`RenderOptions.StemRenderer`** (`AdocNet.Core`):
  STEM blocks and inline formulas drawn as outlines. HTML and EPUB write
  inline SVG (no MathJax script, so HTML works offline; EPUB declares the
  `svg` property), PDF draws vector paths on the text baseline, tagged as
  `Formula`, and `AvaloniaRenderer.StemRenderer` draws them in the preview.
- **`AdocNet.Stem`** (new package): `StemRenderer`, an `IStemRenderer` that
  typesets LaTeX and AsciiMath offline in managed code (CSharpMath with the
  Latin Modern Math font; AsciiMath is translated to LaTeX first).
  Thread-safe and cached; overly nested formulas are refused rather than
  risking the stack. Depends on CSharpMath.Rendering 1.0.0-pre.2 (MIT; fonts
  under the GUST Font License and OFL 1.1, see NOTICES.md).
- **`StemLayout`** and **`StemRun`** (`AdocNet.Layout`): STEM content in the
  layout tree.
- **DocBook equations**: `[stem]` blocks and `stem:[]` become `equation`,
  `informalequation` and `inlineequation`, as in Asciidoctor.
- **Markdown math**: `$...$`, `$$...$$` and ` ```math ` fences become LaTeX
  STEM nodes.

### Fixed

- A block attribute line with a style the parser did not know (`[mermaid]`,
  `[plantuml,name,svg]`, `[loweralpha]`, `[foo]`) showed as a paragraph and
  the block lost its style. It is now consumed, and a listing or literal
  block keeps the style.
- STEM content: dropped by the layout, PDF and DocBook; EPUB wrote it
  unescaped, so `a < b` broke the chapter's XHTML.
- Diagram runners: the cached image was named after the source only, so the
  same text in two diagram languages shared a file. `ProcessDiagramToolRunner`
  reuses an image it made, checks availability once, kills a tool that
  outlives its timeout and drains its output.

## [1.0.43] - 2026-11-21

### Added

- **`LinkSpan`** (`AdocNet.Avalonia`): a link in the preview is now an
  underlined span of the text, carrying its `Href`, and
  `AvaloniaRenderer.LinkAt(textBlock, point)` returns the link under a point.

### Changed

- **Preview links wrap and select with the text.** They were embedded
  controls, so a long URL could not break across lines and overflowed a
  narrow column. A left click on any part of a link still raises
  `LinkClicked`; the hand cursor shows only over links, and the press still
  bubbles to the host.

## [1.0.42] - 2026-11-20

### Added

- **`HardBreakInlineNode`**: a line ending in ` +` is now a hard-break node in
  paragraphs, list items, table cells, description lists and admonition
  paragraphs, and `%hardbreaks` makes every line break one. It derives from
  `TextInlineNode` with the line feed as its value, so code that only knows
  text nodes still sees the line break. HTML, PDF, DocBook
  (`<?asciidoc-br?>`), man (`.br`), EPUB, reveal.js, the emitter and the
  layout break the line there, as Asciidoctor does. Markdown hard breaks use
  the same node, so they also break inside list items and table cells.
  `DocumentRendererBase.RenderHardBreakInline` renders it as its text by
  default.
- **Marked text in the live preview**: `#text#` with no role is a
  `HighlightRun`, drawn with the new `AvaloniaRenderTheme.HighlightBackground`
  and `HighlightForeground`. It showed as bold before.

### Changed

- **Preview images** decode on a worker thread, so an image appears once it is
  decoded; files wider than 2048 pixels are scaled down, and decoded images
  are reused until the file changes.
- **`ParagraphNode.Text`** keeps the source's ` +` markers, and
  `HasHardbreaks` is set only by `%hardbreaks` and `:hardbreaks-option:`, as
  documented. Before, the markers were removed from `Text` and set
  `HasHardbreaks`, which made every line of the paragraph break.
- **`TextInlineNode`** is no longer sealed.

### Fixed

- A paragraph with one ` +` line broke at every line in HTML and PDF; it now
  breaks only after the marked lines.
- ` +` at the end of a line in a list item, table cell or description showed
  literally in every output.
- Lines after `term:: description` continue the description, as in
  Asciidoctor, instead of starting a new paragraph.
- **Preview links** sat about 4 pixels above the surrounding text; they now
  share its baseline.
- **`MarkdownParser.Parse`** returned empty `LineOrigins`; it now maps every
  line to itself, front matter included, as `AdocParser` does for a file
  without includes, so `ToSourceLine` and `TryGetLineOrigin` work.
- **Preview checklist boxes** are drawn, sized to the text and in its colour.
  The ☑ glyph fell back to a colour emoji on Windows, unlike ☐.

## [1.0.41] - 2026-11-20

### Added

- **Markdown parser**: `AdocNet.Importers.MarkdownParser.Parse(string)` turns
  Markdown into the same `ParseResult` and `DocumentNode` as
  `AdocParser.Parse`, so layout, live preview and every converter work on
  Markdown source directly. It reads the syntax `MarkdownImporter` reads
  (CommonMark, GFM tables, task lists, strikethrough, autolinks, footnotes,
  grid tables, definition lists, YAML front matter) and maps headings to the
  title and sections the same way. Every block and inline carries a source
  range in Markdown coordinates, nested blocks included, with the AsciiDoc
  parser's conventions. Text stays literal; raw HTML passes through, except
  comments, scripts and styles.
- **`SectionNode.TitleStart`**: the position of a heading's title text, used by
  the layout when the title does not follow an AsciiDoc `==` marker.
- **Layout and live preview**: block and inline images (`ImageLayout`,
  `ImageRun`), quote and verse blocks with their attribution (`QuoteLayout`),
  strikethrough (`StrikethroughRun`, from the `line-through` role and Markdown
  `~~text~~`), checklist state (`ListItemLayout.Checked`, drawn as a box) and
  hard line breaks. The Avalonia renderer loads images from local files
  relative to the new `AvaloniaRenderer.BaseDirectory`; URLs and network paths
  show the alternative text and are never fetched.

### Changed

- **Live preview line breaks**: a newline inside a paragraph is now a soft
  break and wraps like a space, as in the HTML and PDF output. Only hard breaks
  (a trailing ` +`, `%hardbreaks`, Markdown hard breaks, literal and verse
  text) start a new line. Before, every source newline started a new line.
- **Quote blocks** are one `QuoteLayout` in the layout tree, holding their
  blocks, instead of their blocks flattened into the surrounding content.

## [1.0.40] - 2026-11-20

### Fixed

- **Source ranges of nested blocks**: blocks inside example, sidebar, quote,
  open and admonition blocks now carry absolute source ranges instead of
  ranges relative to the enclosing block, and paragraphs attached to a list
  item with `+` now have a source range. Inline ranges in the layout tree
  follow, so click-to-source lands on the right line.
- **Columns of list and description text**: new `ListItemNode.ContentStart`
  and `DescriptionItemNode.DescriptionStart` locate the text past the list
  marker or the `::` delimiter, so inline columns are exact.

## [1.0.39] - 2026-11-19

### Performance

Output is unchanged byte for byte. Times are for a generated 640 KB document
with a table of contents, on .NET 10, against 1.0.38.

- **PDF**: 2.3x faster with the standard fonts (179 ms to 79 ms, 166 MB to
  53 MB allocated), 2.7x with theme fonts (300 ms to 109 ms) and 3x with
  PDF/UA (520 ms to 175 ms). The first pass of a two-pass (TOC) render only
  lays out the pages; the file is written straight to the output stream;
  glyph ids, glyph widths and Helvetica metrics come from flat tables;
  formatted numbers are cached; wrapping and text output reuse their buffers.
- **`PdfRenderer.LayoutPages`** (paged preview) stops once the layout is
  complete instead of also embedding fonts and serializing the file: 197 ms
  to 78 ms, and 347 ms to 113 ms with theme fonts.
- **EPUB**: the bundled fonts, stylesheets and images are compressed once per
  process instead of on every render, which removed about 35 ms from every
  EPUB (a small document now takes about 1 ms instead of 38 ms).
- **Paged Avalonia preview following a PDF layout**
  (`PagedAvaloniaRenderer.RenderPages` with a `PdfPageLayout`): a block that
  continues across pages is no longer laid out in full for every page. Each
  page's copy holds only what that page shows, so the cost grows linearly with
  the block's length instead of quadratically: a 1600-line code listing went
  from 498 ms to 97 ms, a 1600-item list from 1.75 s to 0.21 s and a 1600-row
  table from 5.0 s to 0.28 s per render (headless).

## [1.0.38] - 2026-11-19

### Fixed

- **PDF font subsets**: the subsetter writes the `post` table as version 3.0
  (no glyph names). The copied version 2.0 table still counted the full font's
  glyphs, which veraPDF reported as an incorrect embedded font program.

## [1.0.37] - 2026-11-17

### Added

- **Accessible PDF (PDF/UA-1, ISO 14289-1)**: `PdfRenderOptions.Accessibility`
  (or the `:pdf-ua:` document attribute) produces a tagged PDF: a structure
  tree with headings that never skip a level, paragraphs, lists (`L`/`LI`/
  `Lbl`/`LBody`), tables (`THead`/`TBody`, `TH` with column scope, column and
  row spans), figures with alternative text, links owning their annotations,
  code, admonitions with spoken labels, footnotes as notes and the table of
  contents as `TOC`/`TOCI`; running content, backgrounds, rules, repeated
  table headers and icons as artifacts; `/Lang` from `:lang:`, XMP with
  `pdfuaid:part` and `dc:title`, and structure tab order. Only embedded fonts
  are used: without theme fonts, the bundled asciidoctor-pdf default fonts
  (Noto Serif, M+ 1mn). `PdfRenderer.Warnings` reports images without alt text.
  CI validates the `spec/pdf-ua` fixtures with veraPDF.

### Fixed

- **PDF**: with themed (embedded-font) layout, wrapping a table cell whose text
  contains an empty word no longer throws `ArgumentOutOfRangeException`.

## [1.0.36] - 2026-11-16

### Fixed

- **`PdfImporter`**: no longer joins separate code lines that were never
  wrapped (a long line followed by an indented one came back as one line in
  1.0.35). A continuation must start exactly at the listing's left edge, or
  one character in when it carries the space it broke at; with a fixed-width
  producer such as AdocNet, the wrapped line must also reach the wrap width.
- **PDF**: tabs in listing, literal and source blocks expand to spaces at the
  next tab stop (`:tabsize:`, default 4). A raw tab drew as a narrow glyph,
  misaligning indented code.

## [1.0.35] - 2026-11-16

### Fixed

- **`PdfImporter`**: code blocks come back as they were written. A code line
  the PDF wrapped at the code box edge is rejoined (without a space for a
  break inside a word, with one for a break at a space), for asciidoctor-pdf's
  and AdocNet's wrapping alike; a listing continued on the next page stays one
  listing; and code lines near a page's top or bottom margin are no longer
  dropped as running headers or footers.

## [1.0.34] - 2026-11-16

### Fixed

- **PDF**: with the standard fonts, a section heading that wraps onto two
  lines is kept on one page (its outline entry follows it); it could start at
  the bottom of one page and end on the next.
- **`PdfImporter`**: a cover page's subtitle (the lines right under the
  title) is appended to the title as `Title: Subtitle`, and its version line
  (`Version 1.0`, `Revision 2.1, March 2026`) becomes `:revnumber:` (and
  `:revdate:`).

## [1.0.33] - 2026-11-16

### Fixed

- **Tables**: cells written on separate lines that make exactly one row (for
  example `|Outer` then `a|...` in a two-column table) form one row again,
  and the column's style (such as `a`) applies to them. They used to become
  one row per line, losing the column style.
- **PDF**: an AsciiDoc (`a`) table cell prints its content (paragraphs, list
  items, code lines, nested-table rows as `cell | cell`) instead of its
  source text; `` `+text+` `` in a table cell is no longer blank; and with the
  standard fonts a bold or italic run is no longer followed by a space before
  the text glued to it (`*Name*- x` printed `Name - x`).
- **AST**: `Content` of strong, emphasis, monospace and highlight nodes
  includes passthrough text.
- **`PdfImporter`**: an admonition label in its own column, centred beside a
  paragraph of several lines, marks that paragraph instead of splitting it
  with a heading; a cover title keeps the spaces a metadata title lost
  (`FormatUser Manual`); and fonts with lowercase subset tags
  (`4fd136+Calibri-Bold`) are recognised as the body family, so bold body
  text is no longer taken for a heading.

## [1.0.32] - 2026-11-15

### Fixed

- **`PdfImporter`**: importing PDFs whose tables have a line wrapped into an
  empty cell no longer throws `ArgumentOutOfRangeException`. This affected
  most real-world PDFs with tables.
- **`PdfImporter`**: tables drawn with rules are rebuilt from those rules:
  narrow columns no longer merge, cells take their column and row spans, a
  table continued on the next page stays one table (its repeated header row
  dropped), and a header row near the top of many pages is no longer taken
  for a running header. Tables with column rules only split rows by spacing.
  On a corpus of 20 real documents exported by AdocNet, tables recovered went
  from 78 of 153 to 151 of 153 (the other two are nested tables the PDF shows
  as text).
- **`PdfImporter`**: a list or paragraph no longer absorbs the table rows that
  follow it, and a bold heading slightly larger than the body (a 12pt level-5
  heading on a 10.5pt body) is a heading again.
- **`HtmlImporter`**: HTML in Asciidoctor's layout (AdocNet's own HTML export
  included) comes back as AsciiDoc structure: section numbers become
  `:sectnums:`, the generated table of contents `:toc:`, the header details
  line `:author:`, `:email:`, `:revnumber:` and `:revdate:`, admonition tables
  admonition blocks, `#footnotes` real `footnote:[]` macros, horizontal
  description lists `[horizontal]` lists, and "Table 1." caption labels are
  dropped from block titles.
- **`DocxImporter`**: numbered headings (a heading style with Word numbering)
  are sections again, not one-item ordered lists, and set `:sectnums:`;
  Word's table of contents (`TOC Heading` and `toc 1`-`toc 9` paragraphs with
  their page numbers) is dropped for `:toc:`; a title with a line break stays
  on one line (its second line was read as the author line); and a
  password-protected document is reported as such.
- **`MarkdownImporter`, `HtmlImporter`, `PdfImporter`**: an apostrophe inside
  a word is written plainly (`Don't`), not as a passthrough.

## [1.0.31] - 2026-11-15

### Added

- **`AdocNet.Importers`**: Markdown, HTML and PDF importers with one shared
  result shape: `ImportResult` holds the `AsciiDoc` text, the parsed
  `Document`, the extracted `Media`, and a `Report` with fidelity and issues.
  Each importer has `Import(stream)`, `ImportFile(path)` and
  `ConvertFile(input, adoc)`; the Markdown and HTML importers also have
  `ImportString(text)`.
  - `MarkdownImporter`: CommonMark plus GFM.
    - Pipe tables with alignment, task lists, strikethrough, autolinks and
      footnotes.
    - YAML front matter becomes header attributes; a front matter `title`
      becomes the document title.
    - Raw HTML blocks become `++++` passthrough; `<script>` and `<style>`
      blocks are dropped.
    - A lone `#` heading becomes the document title.
  - `HtmlImporter`: the semantic subset of HTML.
    - Headings, inline formatting, code with a `language-xx` class, quotes,
      nested and task lists, description lists, and tables with spans,
      alignment and captions.
    - Links (`#id` links become cross references), images, and Markdig- or
      pandoc-style footnotes.
    - `<title>` and `<meta>` become header attributes; data-URI images become
      media files.
    - Scripts, styles and form controls are dropped and reported.
  - `PdfImporter`: approximate recovery from the text layer.
    - Paragraphs are rebuilt by joining lines (undoing hyphenation and
      continuing across pages); headings come from font size and heading
      fonts, with section numbers turned into `:sectnums:`.
    - Lists come from bullets and numbering; code from monospaced lines;
      tables from aligned columns, including wrapped cells; admonitions from
      their labels; links from link annotations.
    - Embedded images become media files.
    - The title page becomes the document title and the table of contents
      becomes `:toc:`; running headers and footers are dropped.
  - Dependencies: Markdig (BSD-2-Clause), AngleSharp (MIT) and PdfPig
    (Apache-2.0).

## [1.0.30] - 2026-11-13

### Added

- **`PdfRenderer.LayoutPages(document, options)`**: the page structure of a PDF
  render without the bytes. It returns `PdfPageLayout` with:
  - page labels (`i` for a title page, then `1`, `2`…);
  - the page and top offset where each top-level block starts;
  - the title page, table of contents and running content as positioned text
    and image items (PNG/JPEG paths, SVG as filled paths).
- **Themed page preview in AdocNet.Avalonia**:
  `PagedAvaloniaRenderer.RenderPages(layout, pdfPages, PageLayoutOptions.FromPdf(pdfOptions))`
  draws the PDF's pages, page for page:
  - title page, TOC with leaders and page numbers, and header/footer come from
    the PDF layout, text fitted to the PDF's widths;
  - each body block starts on the page where the PDF starts it;
  - a block that doesn't fit continues on the next page, cut between text lines.

  AdocNet.Avalonia now depends on AdocNet.Converters.Pdf (pure managed). SVG
  images need no extra package.

## [1.0.29] - 2026-11-12

### Added

- **`PdfRenderOptions.MetadataTitle`**: the PDF document information `/Title`
  (viewer title bar, file properties), set independently of the document title.
  The title page, outline and `{document-title}` / `{header-title}` in running
  content keep the document title. Null keeps the previous behaviour.
- **`new PdfRenderOptions(source)`**: copies every option so an instance (for
  example from `PdfThemeLoader.Load`) can be adjusted with an object initializer,
  e.g. `new PdfRenderOptions(theme) { PageWidth = theme.PageHeight, PageHeight =
  theme.PageWidth }`, leaving the source and shared statics unchanged.

### Fixed

- **Non-ASCII PDF titles**: document information and outline titles are written
  as UTF-16BE text strings with a byte-order mark; accented and non-BMP
  characters were octal-escaped or replaced before.

## [1.0.28] - 2026-11-12

### Fixed

- **PDF footers printed "N of ___TOTAL__"** with kerned themed output (1.0.27).
  The page count was a placeholder patched into the finished file by searching
  for its glyphs as one run; kerning split the run. Running content is now a
  second content stream per page, written once the page count is known.
- **Themed PDF**, found by comparing the text layer with asciidoctor-pdf:
  lines break after a hyphen inside a word; a separator was counted twice
  before a segment following one that ends in a space (lines wrapped early);
  admonitions split across pages draw their rule per page and the label on the
  first part; table header text keeps its colour after a leading codespan;
  heading levels without a colour use `heading.font-color` (else #333333), links
  default to #428BCA, code blocks to F5F5F5 with a 0.75pt border; TOC dot
  leaders are counted from the title's end and page numbers are links; the
  outline shows the main title, a Table of Contents entry and sections up to
  `toclevels`; list markers get the 0.5pt correction.
- **PDF page labels**: a title page is labelled i, numbering starts at 1 after it.

### Changed

- `tools/pdf-parity.py` compares words, positions, fonts, sizes and colours,
  page labels, outline, links, images, title metadata and graphics colours; any
  mismatch fails the run. The pixel score is a secondary signal.

## [1.0.27] - 2026-11-11

Themed PDF output now matches asciidoctor-pdf. A made-up manual and theme in
`spec/pdf-parity/themed-manual`, scored by `tools/pdf-parity.py` (page count and
per-page pixel difference against asciidoctor-pdf), went from 30.6 % differing
pixels with a missing page to identical pages at 60 dpi.

### Added

- **PDF title page** from the theme's `title-page` keys (`:title-page:` or the
  book doctype): background image, logo, title and subtitle split at the last
  ": ", authors and revision (`PdfRenderOptions.TitlePage`).
- **`PdfThemeLoader.Load(theme, fontsDir, baseDirectory)`**: sets the image base
  directory without copying the options.
- Theme-mapped options: `HeadingLineHeight`, `CodeLineHeight`, `CodePadding`,
  `HeadingMarginTop/Bottom`, `Heading2..5MarginTop`, `Heading2..5FontPath`,
  `TocLineHeight`, `TocIndent`, `TocDotLeaderColor`, `TableLineHeight`,
  `TableCellPadding`, `TableGridWidth`, `TableHeadBorderBottomWidth`,
  `ListIndent`, `JustifyText`.
- `tools/pdf-parity.py` and the `spec/pdf-parity` fixture.

### Changed

- **PDF with an embedded body font** follows asciidoctor-pdf (Prawn): font
  metrics and glyph widths in whole 1/1000 em, kerning from the `kern` table,
  the default theme's fallbacks (base line height 12/10.5, prose margin 12,
  bold headings), heading margin-top dropped at a page top, running content
  placement and numbering, TOC layout, prawn-table rows, text-label
  admonitions, list indent, code padding and wrapping at spaces,
  `base.text-align`.

### Fixed

- **Sections with the same title** got the same id, so their TOC entries and
  cross-references pointed at the last one; generated ids are now unique
  (`_title`, `_title_2`).
- **`cols="20%,10%,70%"`** was read as equal widths.
- **PDF: TOC pages carried running content** with `start-at: after-toc`, and
  page numbers counted the title page.
- **PDF: hard line breaks** (`" +"`) in paragraphs were flattened to spaces.
- **PDF: table header band** was drawn several points below its row.
- **PDF: a doubled space** after a segment that opens with one.
- Attribute values continued with `" + \"` keep their line break.

## [1.0.26] - 2026-11-11

Styling hooks so a host can apply one theme (for example an asciidoctor-pdf
YAML theme read with `PdfThemeLoader`) to the Avalonia preview and to EPUB
export, as it already could for PDF and HTML.

### Added

- **Avalonia: heading, body and table-header styling.** `AvaloniaRenderTheme`
  gains `BodyFont`, `BodyForeground`, `HeadingFont`, `HeadingForegrounds`
  (per level, index 0 = level 1) with `FallbackHeadingForeground` and the
  `HeadingForeground(level)` resolver (level 0 = document title), and
  `TableHeaderForeground`. All are null or empty by default, so the host's
  font and foreground still apply. `AvaloniaRenderer`, `PagedAvaloniaRenderer`
  and `IncrementalAvaloniaRenderer` honour them.
- **EPUB: `EpubRenderOptions.CustomCss`.** Appended to the end of
  `styles/epub3.css`, mirroring `HtmlRenderOptions.CustomCss`.
- **PDF: `TrueTypeFontInfo.ReadFamilyName(path)`.** Returns a font file's
  family name (name ID 1, English when available), the name CSS and Avalonia
  font references need; null for missing or malformed files.

### Fixed

- **Avalonia: the incremental renderer's document title ignored the theme.**
  It used a hard-coded 28 instead of `DocumentTitleFontSize`.
- **Tests: two paged-preview tests ran off the Avalonia UI thread** and failed
  intermittently with "Call from invalid thread".

## [1.0.25] - 2026-11-11

### Fixed

- **Avalonia: live preview re-rendered everything when a second ticked over.**
  Every parse stamps `docyear`, `docdate`, `doctime`, `docdatetime` and their
  `local*` counterparts from the clock. `IncrementalAvaloniaRenderer` compared
  them as header attributes, so two parses in different seconds forced a full
  re-render instead of an incremental update. Those attributes are now ignored
  in that check; adding or removing one still counts as a change.

### Changed

- **Releases publish through NuGet trusted publishing** (GitHub OIDC) instead of
  a long-lived API key.

## [1.0.24] - 2026-11-10

### Fixed

- **Parser: attribute entries above the document title broke the header.** An
  entry before `= Title` marked the author and revision lines as already
  consumed, so those lines and every later header entry became a paragraph
  (losing `sectnums`, `toc`, `author`, `revnumber`). Entries above the title are
  allowed by Asciidoctor and no longer close those slots.
- **Parser: attribute references in the document title are resolved.**
  `= {product}: {subtitle}` kept the references verbatim in every output. They
  are expanded when the header ends, so attributes set above or below the title
  both apply.
- **PDF: a page break discarded the page in progress.** `<<<` started a new page
  without finishing the current one, dropping its content. A break on a page
  with no content yet is now ignored, as in asciidoctor-pdf, instead of adding
  a blank page.
- **PDF: line breaks inside table cells render as a space.** Words on either
  side were glued together, or a missing-glyph box appeared with embedded fonts.
- **PDF: cross-references without a label show the target's title.** `<<id>>`
  printed the raw id; it now uses the target's reftext or section/block title,
  like the HTML converter.

## [1.0.23] - 2026-08-05

A Word-import release: `.docx` files convert to AsciiDoc through the existing
AST and emitter, with a per-document report of everything that could not be
represented. Two new packages ship with it — `AdocNet.Importers.Docx` and the
`AdocNet.Docx` tool — and no existing API changes.

### Added

- **Word import: `AdocNet.Importers.Docx` and the `docx2adoc` tool.** Reads a
  `.docx` package into the Adoc.Net AST, which the emitter turns into AsciiDoc
  source. Pure managed code — an OPC reader over `ZipArchive`/`XDocument`, no
  Open XML SDK and no `System.IO.Packaging`, so `netstandard2.0` keeps working.
  Mapped: sections from heading styles (with `basedOn`/`outlineLvl` resolution),
  paragraphs, lists with nesting/numbering style/continuations, tables with grid
  widths, header rows and `gridSpan`/`vMerge` spans, images with captions and
  sizes, text boxes as sidebars, hyperlinks, bookmarks and cross references,
  footnotes and endnotes, fields (`HYPERLINK`, `REF`, `TOC`, result-text
  fallback), quote and listing blocks, admonitions, page and thematic breaks,
  tracked changes, and core properties. Character formatting maps to AsciiDoc
  markup, with underline/strikethrough/caps/colour kept as roles;
  formatting inherited from a *paragraph* style is deliberately not turned into
  inline markup. `DocxImportReport` records every unit that was mapped,
  approximated or lost, with a content-mapping fidelity ratio and a
  `--min-fidelity` gate in the CLI. See `docs/DOCX_IMPORT.md`.

  Literal text is protected by a match-driven escaper: backslash escapes where
  the parser honours them, inline passthroughs for replacements and macro-shaped
  text where it does not, block-marker neutralisation at line starts, and
  unconstrained delimiters (`**`, `##`) when Word formats part of a word.
  Verified by a round-trip harness — import → emit → parse → render — over a
  corpus of 69 real Word documents: every word survives, weighted content
  fidelity 99.8 %, 62 documents at 100 %.

### Fixed

- **Emitter: nested lists lost their numbering style.** `ListEmitter` emitted
  the `[loweralpha]`/`start=` attribute line only for the outermost list, so a
  nested list re-parsed as a plain arabic one.
- **Emitter: a cell specifier after an empty spanned cell was read as content.**
  `4+|2+|Total` emitted for an empty 4-column cell followed by a 2-column cell
  left the second specifier glued to the first separator, and the row came out
  short — the parser then dropped it as incomplete. The separator space is now
  also inserted after a bare `|`.

## [1.0.22] - 2026-06-21

A paged preview release: the Avalonia path gains a print-like paged rendering
mode, and the layout model no longer drops explicit page breaks.

### Added

- **Avalonia: `PagedAvaloniaRenderer` and `PageLayoutOptions` — a print-like paged
  preview (#79).** Editors building on `AdocNet.Avalonia` can now show content
  flowed into fixed-size pages that approximate the PDF output, without taking a
  PDF-rasterizer dependency. `PagedAvaloniaRenderer` wraps an `AvaloniaRenderer`
  (the same pattern as `IncrementalAvaloniaRenderer`), measures each block with
  Avalonia's Measure pass at the page content width, and greedily fills pages:
  `RenderPages(...)` returns one `Border` per page (a `PageBreakLayout` forces a
  new page; an over-tall block gets its own page and clips), and `Render(...)`
  stacks them. `PageLayoutOptions` carries page size, margins, gap, and paper
  chrome in device-independent pixels, with `A4`/`Letter` presets and
  `FromPdfPoints(...)` to mirror a `PdfRenderOptions` geometry exactly. Inline
  `SourceRange` stamps are preserved, so click-to-source keeps working inside
  pages. Note: pagination is at block granularity using on-screen measurement — a
  print-like preview, not a promise of PDF-identical page breaks.
- **Layout: `PageBreakLayout` block (#79).** `LayoutBuilder` silently dropped
  `PageBreakNode` (`<<<`), so the Avalonia path ignored explicit page breaks. It
  now maps to a `PageBreakLayout` marker (mirroring `ThematicBreakLayout`).
  `AvaloniaRenderer` still renders it as nothing in the continuous preview — the
  same effect as HTML's invisible `page-break-after` — so existing consumers are
  unaffected; paged renderers start a new page.

## [1.0.21] - 2026-06-21

A PDF text-layer fix: supplementary-plane symbols now carry the correct ToUnicode
mapping, so they're selectable, searchable, and extractable as the right character.

### Fixed

- **PDF: ToUnicode for non-BMP glyphs is now a UTF-16BE surrogate pair (#77).**
  After #75, supplementary-plane symbols (via the Symbola fallback) rendered
  correctly but their ToUnicode `bfchar` destination was written as a raw
  `>U+FFFF` value (e.g. `<1F6C7>`), which extractors truncate to the first 16-bit
  unit — so copy/paste, search, and text extraction returned the wrong character
  (U+1F6C7 → U+1F6C). The destination is now emitted as the codepoint's UTF-16BE
  surrogate pair (e.g. `<D83DDEC7>`), so non-BMP glyphs are selectable, searchable,
  and extractable as the correct character. BMP glyphs are unaffected.

## [1.0.20] - 2026-06-21

A PDF symbol-coverage release: the Unicode fallback is now an ordered font chain
with a bundled symbol font, so symbols outside DejaVu Sans's coverage render in
the PDF instead of `?`.

### Added

- **PDF: Unicode fallback is now an ordered font chain with a symbol fallback (#75).**
  The single DejaVu Sans fallback (#52) became a chain — `primary embedded → DejaVu
  Sans → Symbola` — and Symbola (public domain, George Douros) is bundled as the
  secondary slot. Each codepoint routes to the first font in the chain that has a
  glyph, so symbols outside DejaVu's coverage (e.g. SMP blocks like U+1F6C7 🛇,
  U+1F6AB, U+26D4, U+29B8) now render in the PDF instead of `?`, matching the
  Avalonia preview. DejaVu remains the general/text fallback; Symbola is consulted
  only for glyphs DejaVu lacks and is subset + embedded only when actually used, so
  documents without such symbols are unchanged. (A truly uncovered codepoint still
  collapses to a single missing-glyph indicator, per #72.)

## [1.0.19] - 2026-06-21

A live-preview and PDF symbol release: the layout/Avalonia path now renders
superscript, subscript, and footnote markers correctly, and PDF symbol fallback
handles non-BMP characters and footnote-bearing table cells.

### Added

- **Layout: `SuperscriptRun` and `SubscriptRun` inline run types (#71).** The layout
  inline model previously had no super/subscript run, so the Avalonia live preview
  flattened `^sup^`, `~sub~`, and footnote markers to plain, full-size, baseline text.

### Fixed

- **Layout/Avalonia: superscript, subscript, and footnote markers now render correctly (#71).**
  `LayoutBuilder` maps `^…^`/`~…~` to the new `SuperscriptRun`/`SubscriptRun`, and a
  footnote reference to a superscript marker that is also a link to its definition
  (`SuperscriptRun > LinkRun > TextRun("[n]")`, using the `_footnotedef_N` anchor
  convention). `AvaloniaRenderer` draws super/subscript runs smaller and shifted off
  the baseline (`BaselineAlignment.Superscript`/`Subscript`), so `H₂O`, `E=mc²`, and
  footnote markers match the exported HTML/PDF instead of showing as ordinary inline
  text. Footnote markers are clickable via the existing `LinkClicked` event. The new
  `AvaloniaRenderTheme.BodyFontSize` is the reference size for sizing super/subscript.
- **PDF: symbol font-fallback now handles non-BMP characters and footnote-bearing cells (#72).**
  Two cases still emitted `?` despite the #52 fallback: (A) a non-BMP character
  (e.g. `&#x1F6C7;`) came out as `??` because the fallback iterated UTF-16 code
  units instead of Unicode codepoints, so each surrogate half became a `?`; and
  (B) a `footnote:[…]` in a table cell disabled symbol fallback for the rest of
  that cell (a regression from #69's segment-based cell rendering), so `⇒`/`✓`
  next to a footnote dropped back to `?`. The fallback, glyph encoder, and WinAnsi
  escaping now iterate by codepoint (a non-BMP glyph routes to the fallback font,
  or collapses to a single missing-glyph indicator — never `??`), and the
  footnote-bearing cell path runs the same fallback expansion as body text.

## [1.0.18] - 2026-06-19

A PDF footnote follow-up: footnote markers referenced inside table cells now get
the same superscript, clickable treatment as body-text markers.

### Fixed

- **PDF: footnote markers inside table cells are now superscript and clickable (#69).**
  The #64 fix only reached body text — a footnote referenced inside a table cell
  still rendered as a full-size, non-superscript, non-clickable `[n]` merged into
  the cell's text run. Table cells now render footnote markers the same way as
  body text: a smaller, raised superscript that is a clickable internal link to
  the footnote entry, with the entry back-linking to the first reference. Column
  widths and row heights are still measured from the cell's plain text, so only
  cells that actually contain a footnote take the styled-run rendering path.

## [1.0.17] - 2026-06-19

A footnotes-and-diagnostics release: footnotes render correctly in the
layout/Avalonia live preview and as superscript clickable links in PDF, and
diagnostics now report original-source line numbers across `include::` boundaries.

### Fixed

- **Diagnostics now report original-source line numbers, not post-include coordinates (#67).**
  `ParseResult.Diagnostics` ranges (and therefore the `adocnet` CLI's `file:line`
  and the LSP's squiggle position) were expressed in post-`include::`-expansion
  (AST) line numbers, so every diagnostic after an include was shifted by the
  expanded size of that include. Ranges are now translated to original-source
  coordinates (matching asciidoctor), and `Diagnostic.FilePath` names the
  included file when a diagnostic originates inside one — so `file:line` is
  directly usable. Added `ParseResult.ToSourceLine(int)` to translate AST node
  positions the same way, and documented the coordinate space on `Diagnostic`.
- **Layout/Avalonia: footnotes now render as a marker, not inlined body text (#63).**
  The layout path that drives the live preview (`LayoutBuilder` + the Avalonia
  renderer) rendered a `footnote:[…]` as its literal body text inline — e.g. a
  table cell showed `Title[the body…]`. Footnote references now render as a
  numbered `[n]` marker (matching the HTML and PDF converters), with the bodies
  collected into a trailing footnotes area (a separator rule followed by one
  numbered entry per footnote). Numbering is document-wide and named footnotes
  plus their `footnote:id[]` back-references share a single number and entry.
- **PDF: footnote markers are now superscript, clickable internal links (#64).**
  A footnote reference rendered as a full-size, inline `[n]` that wasn't a
  hyperlink, with a stray space before any following punctuation (`a [1] .`).
  Markers now render as a smaller, raised superscript that hugs the preceding
  word (no space before a following `.`/`,`/etc.) and is a clickable internal
  link (`/Link` → `/GoTo`) to the footnote entry; the footnote entry's number
  links back to the (first) reference. Matches asciidoctor-pdf's navigable
  footnotes. (Footnote markers inside table cells remain plain text.)

## [1.0.16] - 2026-06-19

A PDF-tables release plus a parser diagnostic: footnotes inside table cells now
produce markers and footnote-list entries, tables render full cell borders by
default (honouring `grid=`/`frame=`), and the parser warns on an incomplete
final table row.

### Fixed

- **PDF: footnotes inside table cells now produce a marker and a list entry (#57).**
  A `footnote:[…]` in a table cell was rendered as its body text inline — no `[n]`
  reference marker, no entry in the document footnote list, and the inlined body
  bloated the column width. Cell footnotes are now registered and replaced with
  their `[n]` marker (matching paragraph rendering), and a reused attribute
  footnote (e.g. `{myfn}`) deduplicates to its existing number. Registration
  happens once per cell when the table grid is built, so the repeated
  measure/render passes don't double-count.
- **Parser: an incomplete final table row now emits a diagnostic (#58).** A table
  whose last row supplied fewer cells than the column count (e.g. an early end of
  table or unbalanced spans) was accepted silently — no warning, empty
  `Diagnostics`. AdocNet still drops the incomplete row (matching Asciidoctor's
  recovery) but now also emits a warning with the row's line number, so authors
  are told the table is malformed.
- **PDF: tables now render full cell borders by default and honour `grid=`/`frame=` (#59).**
  PDF tables drew horizontal row rules only — no vertical column borders — diverging
  from AsciiDoc's default `grid=all` and from asciidoctor-pdf. Tables now draw the
  full grid (vertical **and** horizontal cell borders) plus an outer frame by
  default, and honour the table's `grid=` (`all`/`rows`/`cols`/`none`) and `frame=`
  (`all`/`topbot`/`sides`/`none`) attributes. Borders are span-aware (verticals fall
  on real cell edges, so colspans aren't split) and drawn per row so they stay
  correct across page breaks.

## [1.0.15] - 2026-06-18

A PDF rendering release: span-aware table column widths, aligned TOC page
numbers, and portable special/Unicode characters.

### Fixed

- **PDF: tables with row/column spans now get correct column widths (#50).** The
  renderer took the column count from the number of cell *nodes* in the first row,
  so a header using colspans (e.g. `h| X 12+| Y` = 13 columns) under-counted and
  starved the trailing columns; and it attributed cell content to columns without
  accounting for rowspans, so rowspan-heavy tables mis-sized columns and
  over-shrank to illegible micro-text. Column layout is now span-aware: the column
  count is the sum of the first row's colspans, cells are placed on a grid that
  tracks rowspan occupancy (so each cell is attributed to its true column), a
  spanning cell's width requirement is spread across the columns it covers rather
  than pinning one, and when the table is genuinely too wide the column *minimum*
  widths (not natural widths) are scaled to fit — so the accompanying font scale
  shrinks text only modestly instead of crushing it.
- **PDF: TOC page numbers now right-align regardless of nesting depth (#51).**
  Nested table-of-contents entries' page numbers sat a few points left of the
  top-level ones because the number floated after a dot leader whose integer-dot
  rounding left a per-entry remainder. The page number is now drawn at a fixed,
  right-aligned position (the content right margin, which is constant under
  indentation), with the dot leader filling up to it — so every page number lines
  up vertically while the entry text keeps its depth indentation on the left.
- **PDF: special/Unicode characters now render portably and stay extractable (#52).**
  Characters outside the WinAnsi set (e.g. `✓`, the arrows `→`/`←`/`⇒`/`⇐` produced
  by `->`/`<-`/`=>`/`<=`, geometric shapes, bullets and math symbols) were emitted
  with the WinAnsi base fonts and so rendered as `?` and could not be selected,
  searched, or extracted. Such glyphs are now drawn with an embedded Unicode fallback
  font (DejaVu Sans, Bitstream Vera / public domain) carrying a ToUnicode CMap. The
  font is subset per document and embedded only when a special character is actually
  used, so ASCII-only output is unchanged. (Color emoji remain out of scope.)

## [1.0.14] - 2026-06-17

A PDF table-layout fix.

### Fixed

- **PDF: wide tables no longer render overlapping columns (#48).** A table whose
  natural width exceeded the page divided the width across columns by weight and
  wrapped each cell to that share, with no handling for content wider than its
  shrunken column — so words spilled into the next column and columns overlapped.
  Column widths are now floored at the width each column's widest unbreakable word
  needs: a starved column borrows the shortfall from columns that have slack
  (ordinary tables that already fit are unchanged). As a final safety net, when a
  table's minimum width still exceeds the page the whole table's font is scaled
  down just enough that no word is wider than its column. Columns never visually
  overlap.

## [1.0.13] - 2026-06-17

A source-provenance release for editor integration: authoritative mappings from
the expanded AST back to the source the author edits. Metadata only — rendered
output (HTML, PDF, DocBook, EPUB, man, reveal.js) is unchanged.

### Added

- **Post-include source provenance (#46).** `ParseResult` now exposes a
  `LineOrigins` table and `TryGetLineOrigin(expandedLine, out LineOrigin)`,
  mapping each line of the fully-expanded document (the coordinate space AST
  `SourcePosition`s count in) back to the file and line the author edits. The
  new `LineOrigin(string? SourceFile, int SourceLine, bool IsSynthetic)` record
  flags content pulled in from an `include::` as synthetic while still locating
  it in its origin file. The mapping is produced authoritatively by the parser
  and stays correct through `tags=`/`lines=`/`leveloffset=` filtering, nested
  includes, conditional (`ifdef`/`ifeval`) stripping, and front-matter removal —
  letting a consuming editor delete its hand-rolled include line-map.

### Fixed

- **Per-cell table source ranges (#45).** `TableCellNode.Source` /
  `TableCellLayout.Source` previously carried the whole *row*'s range — every
  cell in a row reported an identical span — making per-cell source mapping
  (in-place cell editing, per-cell diagnostics) impossible. Each cell now
  carries its own content span. Inline ranges inside cells are promoted to
  absolute document coordinates (consistent with #38) instead of being relative
  to the cell's content, and multi-line `a|` AsciiDoc cells — which previously
  reported `Source = (none)` — now carry an absolute range, with their nested
  block children numbered in absolute document lines.

A broad hardening release: secure-by-default document processing, parser
robustness against hostile input, Asciidoctor parity fixes, thread safety, and
wider framework reach.

### Security

- **`ParseOptions.SafeMode` now defaults to `SafeMode.Safe`** (was `Unsafe`).
  Processing an untrusted document with a base directory set (e.g. via
  `Adoc.ConvertFile` or the language server) previously allowed `include::` to
  read arbitrary local files through `..`, absolute, and UNC paths. The default
  now confines includes to the document's base directory while leaving
  legitimate in-tree includes working. The CLI continues to opt into `Unsafe`
  explicitly (trusted local invocation). Set `SafeMode = SafeMode.Unsafe` to
  restore the previous behaviour for trusted sources.
- **Safe-mode include confinement bypass fixed.** The base-directory check used a
  bare `StartsWith`, so a sibling sharing the base as a string prefix (base
  `.../docs` vs. `.../docs-private/secret.adoc`) slipped through. It now compares
  against the base with a trailing separator. Same fix applied to the CLI preview
  server's traversal guard.
- **`:data-uri:` image embedding is gated by safe mode.** The HTML converter read
  any file the document named — including absolute paths and `..` escapes — and
  base64-embedded it. `HtmlRenderOptions.SafeMode` (default `Safe`) now confines
  data-uri reads to the base directory.
- **Avalonia default link-click restricted to safe schemes.** The `LinkClicked`
  fallback shell-executed any document-controlled href; it now auto-opens only
  `http`/`https`/`mailto`, so a single click can't launch a local executable or
  leak credentials over SMB.
- **`ParseOptions.LockedAttributes` is honoured through `AdocParser.Parse`.** It
  was silently a no-op via the primary public API.

### Added

- **`net8.0` target** on every library and on `AdocNet.Avalonia` (previously
  net10-only). .NET 8/9 consumers now bind to a build that uses the BCL
  `IReadOnlySet<T>` — resolving a `System.Collections.Generic.IReadOnlySet<T>`
  ambiguity (CS0433) — and gain the NET6+ feature set. A `ReadOnlySetAdapter<T>`
  is shipped for netstandard2.0 consumers.
- **`AdocEngine` implements `IDisposable`** (releases file watchers and
  collectible assembly load contexts; `Shutdown()` remains as an alias).
- **Table column-spec style letters** — `cols="1,2a,1l"` now parses per-column
  widths and applies the trailing style letter (e.g. `a` = AsciiDoc, `l` =
  literal) as the column's default cell style.
- **CLI `--theme github`** is now wired up (the `HtmlTheme.Github` theme).
- **Project files**: `global.json` (pins the .NET 10 SDK band), `CONTRIBUTING.md`,
  `.github/SECURITY.md` (private vulnerability reporting), and `.gitattributes`
  (LF normalization for cross-OS-stable fixtures).

### Fixed

- **No more stack overflow or OOM on adversarial documents.** Recursive block
  parsing now has a nesting-depth guard (deeply nested blocks degrade to a
  diagnostic instead of an uncatchable `StackOverflowException`), and the
  `[cols="N*"]` repeat multiplier is clamped so a huge value can't exhaust memory.
- **Callout-number parsing no longer throws** on Unicode digits or oversized
  numbers (`<99999999999>`, `<٣>`); such tokens degrade to plain text.
- **Inline `{counter:}` no longer double-increments** (a speculative block-macro
  probe was advancing counters before the real render).
- **`include::[indent=N]`** now applies Asciidoctor's common-indent semantics
  (removes the block's minimum indentation, then re-indents), preserving nested
  code structure instead of flattening it.
- **`[stem]`/`++++` stem blocks are recognized**, stem defaults to **asciimath**
  (matching Asciidoctor) instead of latexmath, and inline `stem:[...]` honours the
  `:stem:` interpreter attribute.
- **Consecutive styled description lists** no longer merge — a `[qanda]` list
  after a `[horizontal]` list now renders as a separate, correctly-styled list.
- **`HtmlRenderer` is thread-safe** (per-render state no longer leaks across
  concurrent renders on a shared instance). `DocBookRenderer`/`RevealjsRenderer`/
  `ManRenderer` serialize concurrent renders on a shared instance, and
  **`AdocEngine.Convert` is concurrency-safe when extensions are registered**.
- **Render cache key** now distinguishes collection-valued options (custom
  templates, syntax colours), which previously collided and served stale output.
- **URL `include::` fetching** no longer risks a sync-over-async deadlock on
  UI / classic-ASP.NET callers.
- **LanguageServer** resolves includes against the document's filesystem path
  instead of the raw `file://` URI, fixing spurious "include not found"
  diagnostics on every keystroke.
- **CLI**: text stdout is written as UTF-8 (no more mojibake when redirected on
  Windows); `*.adoc` directory globbing is case-insensitive on Linux; diagram-tool
  arguments are passed individually so paths with spaces work.
- Non-compiling README/USAGE "Full API" samples (missing `using AdocNet;`); the
  `examples/CustomIncludeReader` project (wrong namespace) — rewritten to use the
  real `ParseOptions.IncludeReader` API, with all examples now in the solution.

### Changed

- **LangVersion** is `latest` instead of `preview` (no preview language features
  in shipped packages); CI/release `dotnet-quality` is `ga`.
- The repo-wide `NuGetAuditSuppress` of GHSA-xrw6-gwf8-vvr9 is removed; the
  affected transitive `Tmds.DBus.Protocol` is pinned to the patched 0.21.3 in the
  three (non-shipped) projects that used it. The advisory is now actually fixed,
  not masked.
- **`NOTICES.md`** third-party font attributions corrected (Noto Serif is Apache
  2.0; M+ fonts are the M+ FONTS License; the PDF converter's Font Awesome fonts
  are now listed) and the file is packed into the font-bundling packages.
- Documentation: accurate "structurally identical to Asciidoctor" parity wording,
  a package-selection guide, net8.0 TFM tables, and corrected renderer/theme/
  backend inventories.

## [1.0.11] - 2026-06-04

A table-parser correctness fix.

### Fixed

- **Rowspan cells now reserve their column in the rows they span (#41).**
  When a cell had a rowspan (`.N+|`) in a column other than the
  last-filled one, the row-grouping algorithm advanced past *leading*
  columns held by an active rowspan but never skipped *trailing* ones
  before deciding a row was complete. A rowspan in a non-last column
  therefore left the row looking unfilled, so the next source row's
  cells were packed into it — collapsing several source rows into fewer
  AST rows and, with overlapping rowspans across multiple columns,
  dropping trailing cells entirely. The loop now skips trailing columns
  held by active rowspans before closing a row, so each source row
  consumes exactly `numCols − occupiedByActiveSpans − colspansInRow`
  cells, matching Asciidoctor's table-fill behaviour. A rowspan in the
  left column already worked and is unaffected. Because the bug was at
  the AST level (`TableNode.Children`), every backend (HTML, Avalonia,
  PDF) inherits the corrected row structure.

## [1.0.10] - 2026-06-02

A focused follow-up to the 1.0.9 editor-foundation work: inline source
ranges are now usable for click-to-source.

### Fixed

- **Inline source ranges are now absolute document positions (#38).**
  1.0.9 added `InlineLayout.Source` (and the Avalonia
  `SourceRangeProperty` that mirrors it) so an editor could map a
  rendered inline run back to its source span. But the ranges were
  block-RELATIVE — `InlineParser` produces positions relative to each
  block's inline-text buffer (line 1, col 1 at the buffer start), and
  `LayoutBuilder` stamped them onto the layout verbatim. Every inline
  therefore reported line 1, so a live-preview editor hit-testing the
  inline under the pointer resolved every click to the document's first
  line — defeating the feature. `LayoutBuilder` now promotes each
  inline's range to absolute coordinates using the owning block's
  content origin:
  - Lines are absolute for every inline-bearing block kind (heading,
    paragraph, list item, table cell, admonition, description item).
  - Columns are exact for paragraphs and headings (heading origins skip
    the `== ` marker, so a title on line 3 reports its true `3:4`
    start). For list items, table cells, and description items — whose
    content column the AST does not expose — columns are exact when the
    content begins at the block's start column; lines are always exact.

  The Avalonia `SourceRangeProperty` inherits the fix automatically (the
  renderer stamps it from the now-absolute layout inline `Source`).
  `InlineParser`'s ranges remain deliberately slice-relative (its
  contract and unit tests are unchanged); promotion happens in the
  `LayoutBuilder` consumer.

## [1.0.9] - 2026-06-01

A correctness, parity, performance, and editor-foundation release from a
full code review. Every parser and converter fix was verified
byte-for-byte against Asciidoctor 2.0.26; the full test suite stays green
(no regressions). All new public API is additive.

### Added

- **Inline-level source ranges.** `AdocNet.Layout.InlineLayout` now carries
  a `Source` range (populated by `LayoutBuilder` from each inline AST node),
  and `AdocNet.Avalonia.AvaloniaRenderer` stamps every rendered inline with a
  new `SourceRangeProperty` attached property (`GetSourceRange`/
  `SetSourceRange`). An editor can hit-test the inline under the pointer to
  map a click — or a selection — back to a source offset at inline (not just
  block) granularity.
- **Themeable Avalonia renderer.** New `AdocNet.Avalonia.AvaloniaRenderTheme`
  (brushes, monospace font, document-title and per-level heading sizes)
  exposed via `AvaloniaRenderer.Theme`; each renderer starts with its own
  defaults, so re-theming the preview (dark mode, host palette) no longer
  requires forking the renderer.
- **`AvaloniaRenderer.LinkClicked` event** (`LinkClickedEventArgs` with a
  `Handled` flag). The host can intercept link navigation — route `xref:`
  internally, sandbox external URLs — with the OS-shell open as the fallback.
- **Overridable render dispatch.** `AvaloniaRenderer.RenderBlock` and
  `RenderInlineCore` are now `protected virtual`, so a subclass can render
  custom block/inline kinds and defer the rest to `base`.

### Fixed

- **Parser — inline formatting.** Emphasis nested inside monospace
  (`` `_x_` `` → `<code><em>x</em></code>`) is no longer suppressed; the
  single-`+` passthrough now honours the constrained word-boundary rule, so
  ordinary prose/maths (`a + b + c`, `C++`, `1+1`) stays literal instead of
  having its `+` markers swallowed.
- **Parser — delimited blocks.** The closing delimiter must now match the
  opener's length, so a longer rule stays content inside a verbatim block and
  same-type blocks nest correctly. Applied to listing/example/quote/etc.,
  comment blocks, and list-continuation blocks.
- **Parser — tables.** Backslash-escaped pipes (`\|`) are treated as literal
  cell content; the `cols` repeat multiplier (`N*`, including `N*spec` and
  alignment) is honoured inside comma-separated specs.
- **Parser — includes & header.** `include::[lines=...]` accepts
  comma-separated ranges (`"1..2,5..6"`), and a revision line without a `v`
  prefix (`1.0, 2024-01-15: ...`) now extracts the revision number.
- **HTML converter.** Double quotes in image `alt` text are escaped
  (`&quot;`), preventing malformed markup; the `menu:` macro emits
  Asciidoctor's `menu`/`submenu`/`menuitem`/`caret` structure; verbatim-block
  callout numbers use the icon-font form under `:icons: font`; and table
  column widths carry the remainder to the last column and strip trailing
  zeros (e.g. `14.2858`, `9.091`).
- **DocBook converter.** Inline-only content (e.g. a lone `<link>` in a
  `<simpara>`) is emitted on a single line rather than indented, and the
  XLink namespace uses Asciidoctor's `xl:` prefix.
- **Avalonia incremental renderer.** Fixed incorrect element mapping on any
  document containing a section: `LayoutBuilder` flattens a section into a
  heading plus its body blocks, so the previous 1:1 panel-child ↔ AST-child
  assumption mis-targeted incremental edits and dropped section bodies from
  the preview. Each top-level AST child is now rendered as one tagged
  container holding all its blocks, located by tag (robust to a leading
  document-title block). The editor sample's block controller was updated to
  match.
- **Editor in-place edit.** Committing an in-place block edit now verifies the
  captured source slice still matches before splicing, aborting (and
  re-rendering) instead of corrupting unrelated text when the document shifted
  underneath the edit.

### Changed

- **Performance.** Inline source-range computation is now `O(n + k·log n)`
  instead of `O(n·k)` (newline-indexed position lookup); the syntax-highlight
  tokenizer anchors its rules with `\G` to avoid forward rescans; the
  conditional preprocessor skips its three directive regexes for lines that
  can't be directives; and the verbatim-block attribute-reference regex is
  compiled once. All output is unchanged.

## [1.0.8] - 2026-05-22

Lands the rest of the WYSIWYG roadmap (Phases 3–6) onto `main`.

PRs #11–#14 each report as MERGED on GitHub but their base branch
was the previous stacked PR's branch rather than `main` — a
stacked-PR gotcha — so the merge commits actually sat on the stacked
feature branches (`hybrid-editor`, `incremental-render`,
`block-wysiwyg`, `full-wysiwyg`) and never propagated. v1.0.3 through
v1.0.7 silently shipped without
the hybrid editor sample, the incremental Avalonia renderer, the
Block-WYSIWYG controller, or the AST-mutation commands. PR #35
cherry-picked the four phase commits onto current main; this
release packages the result.

### Added

- **`AdocNet.Avalonia.IncrementalAvaloniaRenderer`** (new public
  class in the existing `AdocNet.Avalonia` NuGet package). Mirrors
  `AdocNet.Editor.IncrementalHtmlRenderer`: after an initial full
  render, subsequent renders use `AstDiffer.DiffSections` to find
  the top-level blocks that changed and splice fresh Avalonia
  control subtrees into the existing visual tree in place,
  preserving scroll position and avoiding a full re-render. Added/
  Removed sections and document-metadata changes fall back to a
  full re-render automatically. Each top-level child carries a
  `SectionTag(Index, StructuralHash)` via `Control.Tag` so the diff
  can identify it positionally.

- **`AdocNet.Avalonia.AvaloniaRenderer.Render(BlockLayout)` overload.**
  Renders a single layout block to a control without the wrapping
  `ScrollViewer`. Used by `IncrementalAvaloniaRenderer` to rebuild
  individual sections, also useful to any consumer composing their
  own preview surface from per-block controls.

- **`samples/AdocNet.Avalonia.Editor`** (runnable Avalonia sample).
  Full demonstration of the hybrid + Block-WYSIWYG + Full-WYSIWYG
  flow on top of the AdocNet.Parser / AdocNet.Layout /
  AdocNet.Avalonia / AdocNet.Emitter stack:

  - Source pane (AvaloniaEdit) on the left, live Avalonia preview
    on the right, toolbar of common formatting actions (Bold /
    Italic / Monospace / Heading / Bullet list / Numbered list /
    Link / Image / Table / Quote / Admonition / Code / HR),
    status bar showing version + char count + parse timing +
    diagnostic count + AST node at the caret.
  - Debounced parse-render loop (`EditorViewModel`, 120 ms)
    feeding the incremental renderer above. Cancels in-flight
    parses when newer changes arrive; marshals back to the UI
    thread for the splice.
  - Block-WYSIWYG `BlockEditController`: double-click any rendered
    block in the preview to swap it for an in-place AvaloniaEdit
    prefilled with that block's source slice (resolved via the new
    `SourceRangeOffsets` helper that maps an AST `SourceRange` to
    a `(start, length)` pair of source-string offsets). Commit
    splices back into the source editor; the incremental renderer
    refreshes just that block.
  - Right-click context menu with `Edit block`, `Duplicate block`,
    `Delete block`, and `Toggle role: [.warning] / [.important]
    / [.lead]`. On paragraphs, also `Promote to heading H1 / H2
    / H3`.
  - `WYSIWYG mode` toolbar toggle: collapses the source pane and
    splitter so the preview takes the full editor area.
  - `AstMutationCommands`: AST mutations (toggle role, duplicate
    block, promote to heading) round-trip through
    `AsciidocEmitter` — the typed AST node is mutated, emitted
    fresh, and the resulting slice is spliced back into the
    source. The splice range extends backward over any preceding
    `[…]` attribute / `.Title` lines so role changes overwrite
    existing attribute lines instead of leaving them stale.

- **`tests/AdocNet.Avalonia.Editor.Tests`** (new test project,
  46 cases). Uses `Avalonia.Headless.NUnit` to instantiate
  `TextEditor` instances without a real window. Covers the
  toolbar command primitives (17), the caret-context resolver
  built on the inline source ranges added in v1.0.3 (7), the
  source-range-to-offset helper (6), the incremental renderer's
  diff dispatch (6), and the AST-mutation commands (9).

- **`AdocNet.slnx`** entries for `samples/AdocNet.Avalonia.Editor`
  and `tests/AdocNet.Avalonia.Editor.Tests` — both will now be
  built and the test project's 46 tests run in CI on every push.

### Fixed

- **Doc-comment cref ambiguity in `AvaloniaRenderer.cs`.** Once
  `Render(BlockLayout)` joined `Render(DocumentLayout)`, the
  `<see cref="Render"/>` reference on `WrapInScrollViewer`'s
  XML doc became ambiguous and broke the build. Pinned to
  `Render(DocumentLayout)`, which is the overload the property
  actually affects.

## [1.0.7] - 2026-05-22

First release that actually ships the `AdocNet.Emitter` NuGet package.

The emitter library was merged in v1.0.3 (PR #10, the round-trip
AsciiDoc emitter) but the project was never added to `AdocNet.slnx`.
The release workflow uses `dotnet pack` against the solution, so
v1.0.3..v1.0.6 silently omitted `AdocNet.Emitter` from the artifact
set even though the source was on `main`. This release fixes that
oversight and also lights up CI test coverage for the emitter and
its test project.

### Added

- **`AdocNet.Emitter` NuGet package.** The round-trip emitter is now
  in the build solution and ships as `AdocNet.Emitter.1.0.7.nupkg`.
  Two emit modes:
  - From-AST synthesis: walks the typed AST and produces AsciiDoc
    source from each node's properties. Foundation for AST-mutation
    features (e.g. toggling a `[.role]` and round-tripping the
    edit back to source).
  - Source-anchored fast path
    (`EmitOptions.PreserveOriginalWhenAvailable = true` +
    `OriginalSource`): for any node carrying a populated
    `SourceRange`, the emitter copies the original source slice
    verbatim. Unchanged subtrees round-trip byte-identical;
    only freshly synthesised nodes (those with `SourceRange.None`)
    pay the synthesis cost. The format-preservation mechanism
    for WYSIWYG and live-preview consumers.
- **`tests/AdocNet.Emitter.Tests` is now part of the solution**, so
  CI runs the emitter's 82 tests on every build — including the
  round-trip property test across the full conformance corpus.

### Fixed

- **netstandard2.0 build error in `DelimitedBlockEmitter` (latent
  since v1.0.3).** The verbatim-content emitter used
  `ReadOnlySpan<char>` without a `#if NET10_0_OR_GREATER` gate or a
  `System.Memory` package reference, so the netstandard2.0 TFM
  failed to compile. This had been undetected because the project
  was never in the build solution. Refactored the helper to operate
  on `(string, int start, int end)` indices instead, which compiles
  cleanly on both TFMs without a new package dependency.

### Notes for downstream consumers

If you were referencing the emitter source via a local checkout, no
code changes are required — the public API is unchanged from v1.0.3.
You can now switch to the published NuGet package:

```xml
<PackageReference Include="AdocNet.Emitter" Version="1.0.7" />
```

## [1.0.6] - 2026-05-22

Per-row and per-cell source positions on tables (#31). Completes the
sync-scroll story started in #19 (block-level source positions in
v1.0.3) down to table-cell granularity.

### Fixed

- **`TableRowNode.Source` and `TableCellNode.Source` are now populated
  by the parser (#31).** Previously both reported `Source.IsNone == true`
  on every row and cell, so consumers building a live-preview editor
  could map "source line N falls inside table T" but not "source line N
  falls in row R of T" — forcing dead-zones in editor sync-scroll while
  the cursor traversed long tables. The parser now tracks an effective-
  line buffer where each entry knows its source-line range, tags every
  cell with the range, and unions the cell sources to set the row's
  source on finalisation. Multi-line cells (an `a|` AsciiDoc cell whose
  content spans several physical lines) get a range whose `End` line is
  after `Start`. Works for the column-aware grouping path, the line-as-
  row fallback, and the CSV / DSV / TSV path.

### Added

- **`TableRowLayout.Source` and `TableCellLayout.Source`.** Init-only
  `SourceRange` properties, populated by `LayoutBuilder` from the AST
  nodes. Defaults to `SourceRange.None` for layouts constructed
  directly. Mirrors the `BlockLayout.Source` API added in v1.0.3.

## [1.0.5] - 2026-05-19

Root-cause fix for Avalonia table-column collapse with row-spans (#26),
which v1.0.4's median cap alone did not resolve.

### Fixed

- **`TableColumnWeights.Compute` now tracks row-span occupancy when
  placing cells into columns (#26).** Previous versions walked
  `row.Cells` and incremented `col += span` for each cell without
  checking columns held by row-spans from prior rows, so continuation
  cells were attributed to the wrong column index. In tables where a
  long-prose cell sat in a continuation row, the weight landed on the
  wrong column entirely. The algorithm now mirrors the renderer's
  `occupied[]` placement logic; weights line up with what's actually
  on screen. For the Ellisys-style 8-column repro the long-prose
  column's share went from ~3% (~34 px on a 1200-px viewport) to ~22%
  (~266 px).

### Added

- **`TableColumnWeights.ComputeMinWidthsPixels`** returns a per-column
  pixel floor based on the longest single word in the column. Even
  with correct content-weighted star shares, a header-only column
  flanked by prose columns can compute to a tiny star share. The
  Avalonia renderer now wires this into `ColumnDefinition.MinWidth`
  so narrow columns render their longest word on one line. Tunable
  via the `pixelsPerChar` and `horizontalPaddingPixels` parameters
  for downstream consumers using different font metrics.

## [1.0.4] - 2026-05-19

Follow-up to the v1.0.3 Avalonia table-column work.

### Fixed

- **Avalonia table star columns: cap outliers at 3× the median (#26).**
  v1.0.3 weighted star columns by per-column natural content length so
  wide tables fit their host viewport (#16). In tables with one cell of
  long prose, that cell's raw weight (~150 chars) was an order of
  magnitude greater than the other columns' (~4–15 chars), so the prose
  column took ~half the viewport and every other column collapsed to
  one letter per line — even short headers like "Trace writer parser"
  rendered as a vertical stack of letters. Each column's star weight is
  now capped at `max(1, 3 × median(weights))`. The cap only fires when
  one column is an outlier; uniformly-sized tables keep their raw
  weights unchanged. For the issue's repro the prose column's share
  drops from ~57% to ~26%, leaving the other columns enough room to
  render naturally.

### Changed

- The Avalonia column-weight algorithm moved into
  `AdocNet.Layout.TableColumnWeights` (public static helper). The
  algorithm is layout-shape-aware, not Avalonia-specific, so this also
  lets downstream consumers — custom renderers, alternative preview
  panes — reuse the same heuristic.

## [1.0.3] - 2026-05-19

Five fixes against 1.0.2: four touching the Avalonia / Layout side of
the library (driven by live-preview editor consumers) and one in the
PDF table layout.

### Added

- **`BlockLayout.Source` carries originating AST source range (#19).**
  Every emitted block — `HeadingLayout`, `ParagraphLayout`,
  `ListLayout`, `TableLayout`, `CodeBlockLayout`, `AdmonitionLayout`,
  `DescriptionListLayout`, `ThematicBreakLayout` — now exposes the
  `SourceRange` of the AST node it came from, populated by
  `LayoutBuilder`. Consumers building editor sync-scroll can map a
  layout block back to its source line directly instead of walking the
  AST in parallel and pairing by index. Blocks constructed without an
  originating AST node default to `SourceRange.None`.
- **`AvaloniaRenderer.WrapInScrollViewer` opt-out (#18).** Set to
  `false` to receive the bare content `StackPanel` from `Render(...)`
  instead of a wrapping `ScrollViewer`. The natural choice when the
  consumer already hosts the result inside its own scrolling container
  (editor preview pane, uniform chrome, sync-scroll). Default `true`
  preserves the previous behaviour.

### Fixed

- **AvaloniaRenderer emits the document title (#15).** `Render`
  iterated over `DocumentLayout.Children` but silently dropped
  `DocumentLayout.Title`. The title now renders as a bold 28pt
  `TextBlock` at the top of the panel, matching `HtmlRenderer`'s
  `<h1>` for the document title.
- **Avalonia table columns weighted by content (#16).** Tables built
  every column as `GridLength.Star` with equal weight, so a wide table
  with one prose column and several short-identifier columns gave the
  prose column the same narrow slice as the identifiers. The prose's
  longest unbreakable words then forced their column to natural width,
  pushing the whole Grid past its parent `ScrollViewer`'s viewport.
  Star columns are now weighted by the longest plain-text cell length
  in each column. `TextWrapping = Wrap` was also added to the inner
  `TextBlock` used by `LinkRun`, the one inline cell `TextBlock` that
  was missing it.
- **PDF auto-sized table column widths (#17).** The renderer pinned
  each auto-sized column to its longest-word minimum, then distributed
  the remainder by total character count. In wide tables that mixed
  short identifiers with one prose column, the minimum-word
  allocations soaked up the budget and prose collapsed to
  one-word-per-line. Columns are now weighted by max unwrapped cell
  width with the longest-word floor honoured whenever possible.
  Explicit user-set `cols=` widths still go through the explicit-weight
  path unchanged.

## [1.0.2] - 2026-05-18

Two asciidoctor-parity table-parser fixes reported against 1.0.1.

### Fixed

- **Pipe in list items inside `a|` cells (#6).** A `*`-marked list item
  whose text contained a literal `|` inside an `a|` AsciiDoc-content
  cell used to drop the entire `<li>` silently. The root cause was
  over-eager row detection: any line containing `|` was treated as a
  new row, so `* item beta | extra after pipe` became its own row and
  the pre-pipe `* item beta` ended up as plain text in the wrong cell.
  `ParseTableContent` now uses a new `IsCellLineStart` helper to
  distinguish row-opening lines (the separator itself, or a valid
  span/style prefix immediately before it) from continuation lines.
  Lines that are not row-openers fold into the previous cell — even
  their mid-line `|`s, which still act as cell separators *inside*
  the row. The pre-pipe portion now stays in the AsciiDoc cell's list,
  matching asciidoctor.js's "post-pipe consumed as new cell" semantics.
- **Leading blank line inside `|===` block (#7).** A blank line
  between the opening `|===` and the first row of cells no longer
  promotes that first row to a header. Asciidoctor's rule is that the
  implicit header exists only when row N is *immediately* the first
  content of the table body; a leading blank means no header. The
  header-by-blank-line scan now tracks a `sawLeadingBlank` flag and
  bails out when it encounters content after a leading blank.

## [1.0.1] - 2026-05-18

Three asciidoctor-parity parser fixes reported against 1.0.0.

### Fixed

- **Unordered list `-` marker (#1).** `TryParseListItem` now accepts a single
  `-` followed by a space as a depth-1 unordered marker, mirroring
  Asciidoctor's alternative bullet marker. `--` remains the open-block
  delimiter (the spec does not allow `-` to stack for nesting).
- **Empty entries in `cols=` (#2).** `ParseColumnSpec` no longer drops empty
  comma-separated entries, so `cols="<1,1,1,,1,,>"` yields 7 columns with the
  blank slots defaulting to left/top/width=1. Body cells map to the correct
  row/column slots instead of overflowing into extra rows.
- **Multi-line content in `a|` AsciiDoc cells (#3).** `ParseTableContent`
  joins continuation lines (lines that do not contain the cell separator)
  into the preceding cell's text. Previously, the closing `]` of a
  `footnote:[…]` macro on the next physical line inside an `a|` cell was
  silently dropped — the cell text never reached `InlineParser` with a
  balanced `]`, so the macro disappeared.

## [1.0.0] - 2026-05-17

The 1.0.0 release. Headline achievement: **byte-identical output to
Asciidoctor across the 36-document conformance corpus** for three of the
five output formats — HTML, DocBook, and Reveal.js. EPUB ships the full
asciidoctor-epub3 asset payload with a dedicated chapter renderer that
produces the same semantic HTML5. Man output is cleaner roff than the
reference while remaining structurally equivalent.

### Parity sweep results (`tools/parity-sweep.py` over 36 conformance docs)

| Format | Perfect docs | Sum diff lines | Notes |
|---|---|---|---|
| HTML | 36/36 ✓ | 0 | Byte-identical |
| DocBook | 36/36 ✓ | 0 | Byte-identical |
| Reveal.js | 36/36 ✓ | 0 | Byte-identical (slide DOM) |
| Man | 11/36 | 5510 | Remaining diffs are stylistic roff conventions |
| EPUB-struct | 0/36 | 87 | All 25 EPUB parts present, 23/25 byte-identical per doc; chapter visually indistinguishable |

### Added

#### Reveal.js converter — from 8052 → 0 diff over the corpus
- Full Asciidoctor table structure (`frame-`/`grid-`/`halign-`/`valign-` classes, `<colgroup>`, `<thead>/<tbody>/<tfoot>`, `<p class="tableblock">` cell wrappers)
- Asciidoctor delimited-block wrappers for source/listing/literal/quote/example/sidebar
- Per-slide footnote rendering (`<sup class="footnote">` markers + `<div class="footnotes">` end-of-slide block)
- Description-list variants: standard, `[horizontal]` (table-based), `[qanda]` (numbered ordered list)
- Callout markers (`<b>(N)</b>` inline after marked lines) + colist (`<div class="arabic colist">`)
- Admonition table structure with `:icons: font` support (Font Awesome class+title attribute pairs)
- Checklist items (`<input type="checkbox">` with `checked`/`data-item-complete` attributes)
- Section numbering with appendix prefix (`Appendix A:`)
- Discrete headings (`<hN class="discrete">`)
- Document-title subtitle splitting on `": "` (`<h1>` + `<h2>`)
- Conditional preamble div (only when sections follow; bare siblings otherwise)
- Author email in title-slide byline (`<a href="mailto:…">`)
- Ordered-list `type` attribute (`a`/`A`/`i`/`I`)
- highlight.js source-highlighter classes (`hljs`, `language-X`, `data-noescape`)
- Inline xref / interdoc-xref / footnote / image / kbd / btn / menu rendering
- `:hide-uri-scheme:` strips scheme from displayed URLs

#### DocBook converter
- Root `xml:id` from document `[[anchor]]`
- Link / xref labels parsed as inlines (backticks → `<literal>`)
- Block titles parsed for inline formatting
- Conditional `linenumbering="unnumbered"` on `<screen>`/`<programlisting>`
- Conditional `arearefs` on callouts (empty when no `<co>` markers emitted)

#### EPUB converter
- Standard EPUB 3 paths (`EPUB/package.opf` not `OEBPS/content.opf`)
- Full asciidoctor-epub3 asset bundle embedded as resources:
  - 13 TTF fonts (Noto Serif, M+ 1p, M+ 1mn, FontAwesome 5 Solid, assorted-icons)
  - 3 CSS files (epub3.css, epub3-css3-only.css, epub3-fonts.css)
  - Default avatar + headshot JPEGs
  - `META-INF/com.apple.ibooks.display-options.xml`
- `<dc:date>` and `dcterms:modified` from file mtime
- `<dc:description>` from `:description:` doc attribute
- Always-emitted byline (with bundled avatar default when no `:author:`)
- Calibre/reader-detection JavaScript in chapter `<head>`
- `<small class="subtitle">` wrapping for chapter titles
- **New `EpubChapterRenderer`**: dedicated renderer emitting asciidoctor-epub3's semantic HTML5 chapter structure (`<section class="sect{N}">`, `<aside class="admonition">`, `<figure class="listing">`, etc.) instead of HtmlRenderer's div-wrapped output. Visually indistinguishable from reference.

#### Man converter
- `'\" t` preprocessor directive for tbl
- `.TH` name from `:docname:` (uppercased + escaped hyphens)
- `.TH` source/manual default to `"\ \&"` (nbsp+zwsp idiom)
- `.sp` for paragraphs instead of `.PP`
- Smart-quote escapes (U+2018→`\(cq`, etc.)
- Bold-monospace (`\f(CB`) for backtick text
- Tab expansion to 8 spaces in verbatim blocks
- `\-` escape for ASCII hyphens in body text
- Numbered `Example N.` block titles
- Inline formatting in titles and labels

#### Parser
- Source-block role/id preserved in list-continuation contexts (`[source,role="primary"]` inside `tabs`/`dlist`)
- Paragraph-style admonitions (`[WARNING]\nparagraph`) emit `AdmonitionNode`
- Constrained `#text#` highlight gets word-boundary check (matches `*`/`_`/`` ` ``)
- `:docname:` / `:docfile:` / `:docfilesuffix:` intrinsic attributes populated from `ParseOptions.SourceFilePath`

### Changed
- `Directory.Build.props` version 1.0.0
- 90 new tests added across the parity-sweep arc (3048 pass / 0 fail)

### Documentation
- `docs/DEFERRED-PARITY-ITEMS.md` — known parity gaps tracked for follow-up
- `docs/MIGRATION-FROM-ASCIIDOCTOR.md` — CLI/attribute migration guide
- `NOTICES.md` — third-party attribution for bundled EPUB assets

## [1.0.0-beta.21] - 2026-04-13

### Added
- `:skip-front-matter:` attribute: strips YAML front matter (`---` fences) before parsing and stores extracted content as `:front-matter:` document attribute
- `:stylesheet:` attribute: specifies a custom CSS file to use instead of the built-in theme
- `:linkcss:` attribute: delivers CSS via `<link rel="stylesheet">` instead of inline `<style>` embedding
- `:stylesdir:` attribute: base directory for resolving relative `:stylesheet:` paths
- `$$...$$` stem delimiters: block (`$$` alone on a line) and inline (`$$formula$$`) forms, active only when `:stem:` attribute is set; `$$` remains literal text without `:stem:`
- `:max-include-depth:` document attribute: allows documents to lower the include recursion depth (capped at the API maximum; documents cannot escalate beyond the caller's limit)
- 25 Asciidoctor differential test fixtures covering beta.16–21 features with golden reference files generated by Asciidoctor 2.0.26
- 108 conformance tests via auto-discovered fixture/golden-file pairs
- 48 new unit tests (regression, feature, and conformance coverage)

### Fixed
- CSS attribute precedence: `HtmlRenderOptions.CustomCss` now always takes priority over document `:stylesheet:` attribute

## [1.0.0-beta.20] - 2026-04-13

### Added
- Inline conditional attribute substitution: `{foo?yes}` (if-set) and `{foo!no}` (if-unset)
- Attribute value line continuation with trailing ` \` for multi-line attribute values
- Book doctype part rendering: level-0 sections render as `<h1>` with "Part I", "Part II" Roman numeral prefix
- Level-0 sections now map to `<h1>` tag (previously fell through to `<h6>`)
- 41 new tests covering conditional substitution, line continuation, and part rendering

### Fixed
- Level-0 section heading tag: was `<h6>` (wildcard fallback), now correctly `<h1>`

## [1.0.0-beta.19] - 2026-04-13

### Added — Parser Features
- Markdown fenced code blocks: triple-backtick (```) delimiters with optional language identifier
- Book doctype section styles: `[appendix]`, `[glossary]`, `[colophon]`, `[dedication]`, `[preface]` on sections
- `Style` property on `SectionNode` for section style tracking
- `toc::[]` block macro for manual TOC placement when `:toc: macro` is set
- `RemoveChildAt()` method on `AstNode` for child replacement

### Added — Rendering Attributes
- `:showtitle:` / `:notitle:` attributes for controlling document title display
- `:nofooter:` attribute to suppress the footer div in full-document HTML output
- `:nofootnotes:` attribute to suppress the footnote definitions section
- `:source-language:` attribute for default source block language fallback
- `:linkattrs:` attribute enabling named attribute parsing on `link:` macros (`window=`, `role=`)
- `:sectanchors:` attribute adding anchor links before section headings
- `:sectlinks:` attribute making section titles self-linking
- `:hide-uri-scheme:` attribute stripping `http://`/`https://` from displayed bare URLs
- `:webfonts:` attribute for Google Fonts CSS injection in HTML head
- `:last-update-label:` attribute customizing the footer label text
- `Window` and `Role` properties on `InlineLinkMacroNode` for link attributes
- Footer div (`<div id="footer">`) in full-document HTML output
- Appendix prefix rendering ("Appendix A:", "Appendix B:", etc.) for `[appendix]` sections

## [1.0.0-beta.18] - 2026-04-12

### Added — Asciidoctor Parity
- Markdown-compatible headings: `#` through `######` as alternative to `=` headings
- Markdown-compatible blockquotes: `> ` prefix lines with multi-line support and `-- Author` attribution
- Q&A description list style: `[qanda]` renders as numbered `<ol class="qanda">` list
- Horizontal description list style: `[horizontal]` renders as `<table>` layout within `<div class="hdlist">`
- Include `indent=` attribute: `indent=N` prepends N spaces, `indent=0` strips leading whitespace
- `Style` property on `DescriptionListNode` for qanda/horizontal style tracking
- Trailing `#` stripping on Markdown headings (`## Title ##` → "Title")

### Changed
- `[horizontal]` block attribute now propagated to `DescriptionListNode.Style` (was parsed but lost)

## [1.0.0-beta.17] - 2026-04-11

### Added — Converters and Templates
- Man page converter: new `AdocNet.Converters.Man` project producing roff-format man pages
- Man page rendering: `.TH` header, `.SH`/`.SS` sections, bold/italic font escapes, `.nf`/`.fi` code blocks, lists, tables, admonitions
- Man page CLI: `adocnet -b man` and standalone `adocnet-man` tool
- Reveal.js slides converter: new `AdocNet.Converters.Revealjs` project producing reveal.js HTML presentations
- Reveal.js slide mapping: level-1 sections → horizontal slides, level-2 → vertical (nested) slides
- Reveal.js attributes: `:revealjs_theme:`, `:revealjs_transition:`, `:revealjs_controls:`, `:revealjs_progress:`, `:revealjs_slideNumber:`
- Reveal.js speaker notes: `[.notes]` role on blocks renders `<aside class="notes">`
- Reveal.js CLI: `adocnet -b revealjs` and standalone `adocnet-revealjs` tool
- Converter templates: `INodeTemplate` interface for custom per-node HTML rendering
- Template registration: `HtmlRenderOptions.Templates` property (first match wins)
- Template hooks in both block and inline rendering paths

### Changed
- HtmlRenderer extracted into 8 partial class files for maintainability (< 500 lines per file)

## [1.0.0-beta.16] - 2026-04-10

### Added — Asciidoctor Parity
- Collapsible blocks: `[%collapsible]` option renders `<details>/<summary>` in HTML
- Data URI embedding: `:data-uri:` attribute converts images to inline base64 `data:` URIs
- Font Awesome CSS injection: automatic CDN link when `:icons: font` is set (FA 4.7.0)
- Custom icon font CDN: `:iconfont-cdn:` attribute overrides the default FA URL
- Docinfo injection: `:docinfo:` attribute injects `docinfo.html` / `docinfo-footer.html` content
- Private docinfo: `{docname}-docinfo.html` per-document header/footer injection
- Safe modes: `SafeMode` enum (Unsafe, Safe, Server, Secure) on `ParseOptions`
- Safe mode enforcement: include path restrictions, attribute locking, file I/O controls
- CLI `--safe-mode` / `-S` flag for safe mode selection
- STEM/Math: `StemBlockNode` and `StemInlineNode` AST types for mathematical notation
- Block-level math: `[stem]`, `[latexmath]`, `[asciimath]` on open blocks
- Inline math: `stem:[]`, `latexmath:[]`, `asciimath:[]` macros
- MathJax v3 script injection: automatic `<script>` tag when `:stem:` attribute is set
- AsciiMath support: `:stem: asciimath` configures MathJax for AsciiMath input
- `HtmlRenderOptions.BaseDirectory` property for image and docinfo file resolution

## [1.0.0-beta.15] - 2026-04-10

### Added — Incremental Rendering
- `AstNode.StructuralHash` property: deterministic FNV-1a hash of node structure, properties, and children
- `AstNode.InvalidateStructuralHash()` method for clearing cached hash after AST mutation
- `GetStructuralInlines()` virtual method on AstNode for hashing side-channel inline collections
- `MixAdditionalState()` virtual method for hashing BlockNode.Id/Reftext/Roles and inline Roles
- `AstDiffer.DiffSections()`: two-pass (ID-based + positional) section-level tree diff algorithm
- `AstDiffEntry` struct and `AstDiffChangeType` enum for structured diff results
- `IncrementalHtmlRenderer`: re-renders only changed sections, splices into previous HTML
- `AdocEngine.ConvertIncrementalHtml()` convenience method for incremental HTML rendering
- `HtmlRenderOptions.EnableIncrementalMarkers`: opt-in section comment markers in HTML output
- HTML section markers (`<!-- sect:N -->` / `<!-- /sect:N -->`) for incremental splice points

## [1.0.0-beta.14] - 2026-04-09

### Added — Dependency-Ordered Loading
- `DependencyResolver` topological sort using Kahn's algorithm for extension load ordering
- Extensions now load in dependency order: if A depends on B, B loads before A
- Cycle detection with descriptive error messages; falls back to alphabetical on cycle
- Two-pass loading: all manifests read first, then DLLs loaded in resolved order

### Added — Extension Signing Verification
- `publicKeyToken` field in `extension.json` for strong-name token verification
- Pre-load token check via `AssemblyName.GetAssemblyName()` (DLL not loaded if mismatch)
- `SigningHelper` internal utility for hex conversion and token format validation
- Unsigned DLLs with token expectation are skipped with warning

### Added — Extension Validation Tool
- `adocnet ext validate <path>` CLI command for pre-publish extension checking
- `ExtensionValidator` class with 10 checks: manifest, fields, DLL, processors, API version, min/max version, dependencies, signing
- Supports both directory and zip inputs
- Structured output with `[PASS]`/`[FAIL]`/`[WARN]`/`[SKIP]` per check
- `ValidationResult` and `ValidationStatus` public types for programmatic use

### Compatibility
- Parser and AST unmodified
- Processor interfaces unmodified (stable from beta.13)
- Core maintains zero external NuGet dependencies
- Both netstandard2.0 and net10.0 compile

## [1.0.0-beta.13] - 2026-04-08

### Changed — API Improvement
- `IDocumentProcessor.Process` now returns `bool` and receives `RenderContext` (was `void Process(DocumentNode)`)
- `IBlockProcessor.Process` now returns `bool` (was `void`)
- `IInlineProcessor.Process` now returns `bool` (was `void`)
- `ProcessingPipeline` short-circuits when `Process()` returns `true` — remaining processors of the same type are skipped for that node
- All built-in processors (`DocumentMetadataProcessor`, `AutoIdBlockProcessor`, `DiagramBlockProcessor`, `IconMacroProcessor`) return `false` to preserve existing behavior

### Added — Extension Isolation
- `ExtensionLoadContext` (net6.0+): each extension DLL loads in its own collectible `AssemblyLoadContext`
- Host assemblies (AdocNet.Core, runtime) are never duplicated across contexts
- Extension dependencies resolve from the extension's directory first, then fall back to the host
- On netstandard2.0: `Assembly.LoadFrom()` fallback (no isolation)

### Added — Hot-Reload
- `AdocEngine.EnableHotReload` property watches extension directories for DLL changes
- `ExtensionHotReloader` with 500ms debounce coalesces rapid file system events
- Reload cycle: unfreeze → dispose lifecycle → clear processors → unload contexts → reload → re-freeze
- `ClearCache()` called automatically after reload
- `Shutdown()` stops all watchers and unloads extension contexts
- Hot-reload requires net6.0+ (`NotSupportedException` on netstandard2.0)

### Compatibility
- Parser and AST unmodified
- Core maintains zero external NuGet dependencies
- Both netstandard2.0 and net10.0 compile
- No backward compatibility constraint (no users/extensions/forks exist)

## [1.0.0-beta.12] - 2026-04-07

### Added — Performance II
- `IExtensionCapabilities` interface with `IsDeterministic` property for declaring processor determinism
- Render cache now works with extensions when all processors declare `IsDeterministic = true`
- Persistent (disk-based) render cache via `EnablePersistentCache` for cross-session reuse
- `PersistentCacheDirectory` and `MaxPersistentCacheEntries` configuration properties
- Atomic writes (temp file + rename) for crash-safe persistent cache

### Added — Extension Maturity
- `IExtensionPriority` interface with `int Priority` for controlling processor execution order
- `maxAdocNetVersion` field in `extension.json` for forward-compatibility boundaries
- Priority-based processor sorting: lower priority values execute first, FIFO within same priority

### Changed
- Render cache disabled when any registered processor is non-deterministic (safety fix)
- Parse cache bypassed when non-deterministic extensions are present to prevent AST double-mutation
- `ClearCache()` now also clears persistent cache files on disk
- Processors sorted by priority on first Convert() call (stable sort preserving FIFO)

### Compatibility
- All new API is additive; no existing public API changed
- Zero-extension behavior is byte-identical to beta.11
- Parser and AST unmodified
- Core maintains zero external NuGet dependencies
- Both netstandard2.0 and net10.0 supported

## [1.0.0-beta.11] - 2026-04-06

### Added — Editor Integration
- `DocumentChange` immutable struct for representing text edits (offset, length, newText)
- `DocumentSnapshot` versioned document state with text and optional parsed AST
- `AdocEngine.ParseIncremental()` cache-aware re-parse method for editor scenarios
- Parse cache integration: identical text returns cached AST without re-parsing

### Added — Developer Experience
- `IOutputProcessor` interface for post-render transformations (HTML minification, watermarking)
- `AdocEngine.RegisterOutputProcessor()` with FIFO chaining after renderer output
- `KrokiDiagramToolRunner` HTTP-based diagram generation via Kroki API (opt-in)
- `IExtensionLifecycle` optional interface with Initialize/Dispose for resource-holding extensions
- `AdocEngine.Shutdown()` calls Dispose on all lifecycle extensions
- Extension diagnostics: `RenderContext.AddDiagnostic()` + `AdocEngine.LastExtensionDiagnostics`
- Zip-based extension install: `adocnet ext install myext.zip`
- Extension enable/disable: `adocnet ext enable/disable <name>` with registry persistence
- `ExtensionInfo.Enabled` property with `ExtensionRegistry.SetEnabled()` method

### Changed
- `ext list` now shows `[disabled]` indicator for disabled extensions
- `ext status` shows `Disabled` state for disabled extensions
- `ExtensionDirectoryLoader` skips disabled extensions during loading

### Compatibility
- All new API is additive; no existing public API changed
- Zero-extension behavior is byte-identical to beta.10
- Parser and AST unmodified
- Core maintains zero external NuGet dependencies
- Both netstandard2.0 and net10.0 supported

## [1.0.0-beta.10] - 2026-04-05

### Added
- Parse caching: SHA-256-keyed LRU cache avoids re-parsing identical input strings
- Render caching: composite-keyed LRU cache avoids re-rendering when input and options are unchanged
- `AdocEngine.EnableCaching` property (bool, default false) for opt-in caching
- `AdocEngine.MaxCacheEntries` property (int, default 16) for configurable cache size with LRU eviction
- `AdocEngine.ClearCache()` method for manual cache invalidation
- `CachedRenderBenchmarks` benchmark suite measuring cold vs cached performance
- Thread-safe `LruCache<TKey, TValue>` with O(1) lookup and eviction
- Documentation: PERFORMANCE.md guide covering caching configuration and performance numbers

### Performance
- Cache hit: 15x faster (small docs), 27x faster (medium), 45x faster (large ~500KB)
- Cache hit memory: 14-19x less allocation vs uncached path
- No regression on cold (uncached) path
- Cached output is byte-identical to non-cached output (verified by automated tests)

### Compatibility
- Caching is opt-in (`EnableCaching = false` by default) — zero behavior change for existing users
- All new API is additive; no existing public API changed
- Both caches work correctly with registered extensions
- Core maintains zero external NuGet dependencies
- Parser and AST unmodified
- All existing tests pass without modification

## [1.0.0-beta.9] - 2026-03-31

### Added
- `ExtensionState` enum: `Loaded`, `Failed`, `Disabled`, `Incompatible` for per-extension state tracking
- `ExtensionLoadResult` structured load result with Name, State, FailureReason, and Processors
- Failure-based disabling: processors automatically disabled after consecutive failures (configurable via `MaxProcessorFailures`, default 3)
- `AdocEngine.ExtensionApiVersion` constant ("1.0") for extension API version compatibility
- `apiVersion` field in `extension.json` manifest for declaring required API version
- `AdocEngine.LoadExtensionSafe()` and `LoadExtensionsSafe()` returning `IReadOnlyList<ExtensionLoadResult>`
- CLI `adocnet ext status` command showing per-extension load state, version, and failure reasons
- `IsApiVersionCompatible()` check: extension major must match host, extension minor must be <= host
- Documentation: EXTENSION_SAFETY.md guide

### Compatibility
- Zero extensions loaded = output identical to beta.8 (when `MaxProcessorFailures = 0`)
- Default `MaxProcessorFailures = 3` introduces automatic disabling (new behavior vs. beta.8)
- All new API is additive; no existing public API changed
- Existing `LoadExtension()` / `LoadExtensions()` unchanged
- Core maintains zero external NuGet dependencies
- Parser and AST unmodified
- All existing tests pass without modification

## [1.0.0-beta.8] - 2026-03-30

### Added
- Extension registry system: local `registry.json` index of installed extensions for fast querying
- `ExtensionInfo` model representing installed extension metadata (name, version, description, path, dependencies)
- `ExtensionRegistry` class with Load, Save, Add, Remove, Find, Search, and Rebuild operations
- Atomic registry writes (temp file + rename) to prevent corruption
- Automatic registry rebuild when `registry.json` is missing, corrupt, or out of sync with filesystem
- `DependencySpec` parser for dependency strings (`"name >= version"`)
- `DependencyValidator` for checking extension dependencies against registry (warn-only, never blocks)
- `dependencies` field in `extension.json` manifest (JSON array or comma-separated string)
- `AdocEngine.GetInstalledExtensions()` — static read-only query for installed extension metadata
- `AdocEngine.FindExtension(name)` — static read-only lookup by extension name
- CLI `adocnet ext info <name>` — show detailed info for an installed extension
- CLI `adocnet ext search <keyword>` — search installed extensions by name or description
- CLI `ext list` now reads from registry for faster listing
- CLI `ext install` and `ext remove` now update the registry automatically
- Extended `SimpleJsonParser` with `ParseObjectWithArray` and `ParseStringArray` methods
- `SimpleJsonWriter` for deterministic registry JSON serialization
- Documentation: EXTENSION_REGISTRY.md guide

### Compatibility
- Zero installed extensions = output identical to beta.7
- All new API is additive; no existing public API changed
- Dependency validation is advisory only — warns but never blocks loading
- Core maintains zero external NuGet dependencies
- Parser and AST unmodified
- All existing tests pass without modification

## [1.0.0-beta.7] - 2026-03-30

### Added
- Extension packaging with `extension.json` manifest format (name, version, description, entry, minAdocNetVersion)
- Standard extension directory at `~/.adocnet/extensions/` with automatic loading
- `ExtensionManifest` model for parsing and validating manifest files
- `ExtensionDirectoryLoader` for scanning extension directories and loading entry DLLs
- `AdocEngine.LoadInstalledExtensions()` for manifest-based extension loading (default and custom directories)
- Version compatibility checking: `minAdocNetVersion` validated against running AdocNet version
- CLI `adocnet ext list` — list installed extensions with name, version, and description
- CLI `adocnet ext install <path>` — install extension from directory (`--force` to overwrite)
- CLI `adocnet ext remove <name>` — remove an installed extension
- CLI `--no-auto-extensions` flag to skip automatic loading of installed extensions
- Minimal JSON parser (`SimpleJsonParser`) for manifest files — zero external NuGet dependencies
- Documentation: EXTENSION_PACKAGING.md guide

### Compatibility
- Zero installed extensions = output identical to beta.6
- All new API is additive; no existing public API changed
- Core maintains zero external NuGet dependencies (hand-written JSON parser avoids System.Text.Json transitive conflicts)
- Parser and AST unmodified
- All existing tests pass without modification

## [1.0.0-beta.6] - 2026-03-27

### Added
- Dynamic extension loading from external DLLs via `AdocEngine.LoadExtension(path)` and `AdocEngine.LoadExtensions(directory)`
- `IExtension` optional metadata interface for extension identification (Name, Version)
- `ExtensionLoader` public utility class for scanning assemblies for processor types
- CLI `--extensions <path>` flag for loading extension DLLs (repeatable)
- CLI `--extension-dir <dir>` flag for loading all DLLs from a directory (repeatable)
- Deterministic load ordering: alphabetical by DLL filename, sorted by type name within each assembly
- Error handling for invalid assemblies (`BadImageFormatException`), missing dependencies (`ReflectionTypeLoadException`), and types without parameterless constructors
- Documentation: DYNAMIC_EXTENSIONS.md guide

### Compatibility
- Zero extensions loaded = output identical to beta.5
- All new API is additive; no existing public API changed
- Uses `Assembly.LoadFrom` for netstandard2.0 compatibility (no AssemblyLoadContext)
- Parser and AST unmodified
- All existing tests pass without modification

## [1.0.0-beta.5] - 2026-03-26

### Added
- Processing extension system: `IDocumentProcessor`, `IBlockProcessor`, `IInlineProcessor`
- `AdocEngine.RegisterDocumentProcessor()`, `RegisterBlockProcessor()`, `RegisterInlineProcessor()` with fluent API
- `AdocEngine.OnWarning` callback for non-fatal processor errors
- `NodeReplacements` for AST node replacement and removal during processing
- `ProcessingPipeline` with guaranteed FIFO execution order (document -> block -> inline)
- `IDiagramToolRunner` abstraction for external diagram tool invocation
- `ProcessDiagramToolRunner` implementation using `Process.Start` with deterministic output filenames
- `DiagramBlockProcessor` supporting PlantUML, Mermaid, Ditaa, Graphviz, and DOT languages
- Built-in example extensions: `IconMacroProcessor`, `DocumentMetadataProcessor`, `AutoIdBlockProcessor`
- 46 new extension tests (pipeline invocation, ordering, error handling, diagram, integration)
- Documentation: DIAGRAMS.md, updated EXTENSIONS.md with processor guide

### Compatibility
- Zero extensions registered = output identical to beta.4
- All new API is additive; no existing public API changed
- Registration freezes after first `Convert()` call (throws `InvalidOperationException`)
- Parser and AST unmodified
- All existing tests pass without modification

## [1.0.0-beta.4] - 2026-03-24

### Added
- Syntax highlighting tokenizer in AdocNet.Core with 7 language support (C#, Java, JavaScript, Python, JSON, XML/HTML, SQL)
- 9 token categories: keyword, string, comment, number, type, punctuation, attribute, preprocessor, plain
- Server-side syntax highlighting for HTML source blocks (`EnableSyntaxHighlighting` option)
- Syntax highlighting CSS rules in all 4 built-in HTML themes
- PDF syntax highlighting via `SyntaxColorScheme` with configurable per-token colors
- Github theme (`HtmlTheme.Github`) — GitHub-flavored HTML styling
- Liang/Knuth hyphenation engine with TeX US English patterns (`EnableHyphenation` option)
- Hyphenation-aware line breaking in PDF text layout
- Configurable paragraph spacing: `ParagraphSpacingBefore` and `ParagraphSpacingAfter`
- Configurable section spacing: `SectionSpacing`
- Heading color: `HeadingColor` property for PDF
- Body text color: `BodyColor` property for PDF
- Table header background: `TableHeaderBackground` property for PDF
- Block indent: `BlockIndent` property for PDF
- PDF style presets: `PdfRenderOptions.Compact` and `PdfRenderOptions.Presentation`
- 84 new tests across 8 test files
- Documentation: THEMING.md, SYNTAX_HIGHLIGHTING.md, TYPOGRAPHY.md

### Changed
- Justification max spacing tightened to 1.5x when hyphenation enabled (was 2x)
- PdfWriter word-wrapping code extracted into PdfWriter.WordWrap.cs partial
- Highlighted verbatim rendering moved to PdfRenderer.Blocks.cs partial

### Compatibility
- All new options default to values matching beta.3 output
- Syntax highlighting defaults to disabled (opt-in) in both renderers
- Existing tests pass without modification

## [1.0.0-beta.3] - 2026-03-24

### Added
- TrueType font embedding with Unicode support (cmap format 4 and 12)
- Font subsetting — only used glyphs are embedded, reducing PDF size
- JPEG image embedding via DCTDecode filter
- PNG image embedding with RGBA alpha channel support via SMask
- Clickable hyperlinks via PDF link annotations
- Table header repetition on continuation pages
- Total page count placeholder `{pages}` in headers/footers
- Configurable typography: FontSize, CodeFontSize, TitleFontSize, HeadingScale, LineSpacing
- Visual styling options: LinkColor, CodeBackground, AdmonitionBorderWidth
- RepeatTableHeader option for table page breaks
- PdfColor type for RGB color configuration
- Line-start punctuation prevention (no line starts with `)`, `.`, etc.)
- Justification spacing cap at 2x normal word space
- PDF renderer documentation (`docs/PDF_RENDERER.md`)
- 27 new tests covering fonts, images, links, tables, headers, configuration, determinism

### Changed
- PdfRenderOptions: 10 new properties (backward compatible — all have defaults matching beta.2)
- Renderer constants (font sizes, leading) now configurable via PdfRenderOptions
- PdfWriter and PdfRenderer split into partial classes for maintainability

## [1.0.0-beta.2] - 2026-03-20

### Added
- Zero-config API: `Adoc.ToHtml()`, `Adoc.ToPdf()`, `Adoc.ToStyledHtml()` one-liners
- Stream overloads: `Adoc.ToHtml(input, stream)`, `Adoc.ToPdf(input, stream)`, `Adoc.ConvertFile(path, stream)`
- Specialized CLI tools: `adocnet-pdf`, `adocnet-epub`, `adocnet-docbook`
- Asciidoctor-compatible CLI flags: `-b`, `-D`, `-a`, `-n`, `-e`
- Default output to file (matching Asciidoctor behavior), `-o -` for stdout
- Built-in document attributes: `{docyear}`, `{docdate}`, `{nbsp}`, `{cpp}`, etc.
- PDF text justification (paragraphs and table cells)
- Real per-character Helvetica AFM font metrics for accurate PDF text measurement
- Allocation guard tests for CI regression detection
- Asciidoctor compatibility documentation
- Comprehensive test fixtures (special characters, long paragraphs, anchors)
- **AdocNet.Layout** — UI-agnostic layout model (netstandard2.0 + net10.0) with LayoutBuilder for AST-to-layout conversion; supports paragraphs, headings, lists, code blocks, admonitions, tables, description lists, TOC, and all inline formatting
- **AdocNet.Avalonia** — Avalonia renderer (net10.0) that converts layout trees to stock Avalonia controls with rich inline formatting, clickable links, table grid rendering, and colored admonitions
- **Sample Avalonia Viewer** — minimal desktop app (`samples/AdocNet.Avalonia.Viewer`) for opening and rendering `.adoc` files with Fluent theme
- Parser: non-indented description list continuation (`Term::\nDescription`), `[horizontal]` attribute consumption, `[#id,reftext]` block anchors before description list items

### Fixed
- PDF paragraphs and code blocks running off right margin (text wrapping)
- Non-ASCII characters (copyright, accented) rendering as `?` in PDF
- `{docyear}` and other built-in attributes not substituted
- `[[id,reftext]]` anchor syntax putting comma+reftext in the ID
- Block anchors `[[id,reftext]]` dropped when preceding definition lists
- Cross-reference link text showing `[id]` instead of reftext
- PDF table column auto-sizing (equal-weight columns treated as auto-sized)

### Changed
- CLI default output changed from stdout to file
- Removed legacy CLI flags (`--styled`, `-f`, `--out-dir`)

## [1.0.0-beta.1] - 2026-03-19

Initial public beta.

### Features
- Full AsciiDoc parser with 94% Asciidoctor conformance (202/215 test cases)
- Four output renderers: HTML5, PDF 1.4, DocBook 5.0, EPUB 3.0
- CLI tools: `adocnet`, `adocnet-pdf`, `adocnet-epub`, `adocnet-docbook` with Asciidoctor-compatible flags
- Watch mode, live preview server, and project configuration
- LSP server with diagnostics, symbols, hover, go-to-definition, completion
- Extension architecture: custom renderers and include readers
- Multi-targeting: netstandard2.0 (.NET Framework 4.6.1+, .NET Core 2.0+) and net10.0 (optimized)
- Symbol packages (.snupkg) for all NuGet packages
- CI/CD with GitHub Actions (3-platform matrix, automated NuGet publishing)
