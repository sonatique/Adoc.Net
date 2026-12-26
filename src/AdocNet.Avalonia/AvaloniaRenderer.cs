using System.Diagnostics;
using System.Text;
using global::Avalonia;
using global::Avalonia.Controls;
using global::Avalonia.Controls.Documents;
using global::Avalonia.Controls.Primitives;
using global::Avalonia.Input;
using global::Avalonia.Layout;
using global::Avalonia.Media;
using global::Avalonia.Media.Imaging;
using global::Avalonia.Svg.Skia;
using global::Avalonia.Threading;
using AdocNet;
using AdocNet.Highlighting;
using AdocNet.Layout;
using AvInline = global::Avalonia.Controls.Documents.Inline;

namespace AdocNet.Avalonia;

/// <summary>
/// Renders a <see cref="DocumentLayout"/> tree into Avalonia controls.
/// </summary>
public class AvaloniaRenderer
{
    private const string Bullet = "\u2022";

    /// <summary>
    /// Visual styling (brushes, fonts, sizes). Defaults to a fresh
    /// <see cref="AvaloniaRenderTheme"/>; assign a new one or mutate its
    /// properties to re-theme the preview (e.g. dark mode, host palette).
    /// </summary>
    public AvaloniaRenderTheme Theme { get; set; } = new();

    /// <summary>
    /// Raised when a rendered hyperlink is clicked. Handle it to intercept
    /// navigation (route <c>xref:</c> internally, sandbox external URLs, \u2026);
    /// if no handler sets <see cref="LinkClickedEventArgs.Handled"/>, the
    /// renderer opens the URL with the OS shell.
    /// </summary>
    public event EventHandler<LinkClickedEventArgs>? LinkClicked;

    /// <summary>
    /// Attached property recording the AsciiDoc <see cref="SourceRange"/> of the
    /// inline that produced each rendered <see cref="AvInline"/>. An editor can
    /// read it from the inline under the pointer (e.g. via a hit-test) to map a
    /// click to a source offset at inline granularity.
    /// </summary>
    public static readonly AttachedProperty<SourceRange> SourceRangeProperty =
        AvaloniaProperty.RegisterAttached<AvaloniaRenderer, AvInline, SourceRange>(
            "SourceRange", SourceRange.None);

    /// <summary>Reads the <see cref="SourceRangeProperty"/> of a rendered inline.</summary>
    public static SourceRange GetSourceRange(AvInline inline) => inline.GetValue(SourceRangeProperty);

    /// <summary>Sets the <see cref="SourceRangeProperty"/> of a rendered inline.</summary>
    public static void SetSourceRange(AvInline inline, SourceRange value) => inline.SetValue(SourceRangeProperty, value);

    /// <summary>
    /// When true (the default), <see cref="Render(DocumentLayout)"/> wraps
    /// the produced content panel in a <see cref="ScrollViewer"/> with
    /// horizontal scrolling disabled. Set to false to receive the bare
    /// content control instead — the natural choice when the consumer
    /// already hosts the result inside its own scrolling container
    /// (e.g. an editor preview pane).
    /// </summary>
    public bool WrapInScrollViewer { get; set; } = true;

    /// <summary>
    /// Directory that relative image paths resolve against, usually the document's folder.
    /// When null, only absolute paths load. Images load from local files only: URLs and
    /// network (UNC) paths show their alternative text instead, so opening a document
    /// never makes a network request.
    /// </summary>
    public string? BaseDirectory { get; set; }

    /// <summary>
    /// Typesets STEM (math) blocks and inline formulas, drawn in the text's colour and size. When
    /// null, or when a formula cannot be typeset, its source is shown in the monospace font.
    /// </summary>
    public IStemRenderer? StemRenderer { get; set; }

    /// <summary>
    /// Renders a document layout into an Avalonia control tree.
    /// </summary>
    /// <param name="document">The layout tree to render.</param>
    /// <returns>
    /// When <see cref="WrapInScrollViewer"/> is true, a <see cref="ScrollViewer"/>
    /// containing the rendered document. When false, the bare content panel
    /// itself, leaving scroll handling to the caller.
    /// </returns>
    public Control Render(DocumentLayout document)
    {
        var panel = new StackPanel { Margin = new Thickness(16) };

        if (!string.IsNullOrEmpty(document.Title))
            panel.Children.Add(CreateTitleBlock(document.Title!));

        foreach (var block in document.Children)
        {
            var control = Render(block);
            if (control != null)
            {
                panel.Children.Add(control);
            }
        }

        if (!WrapInScrollViewer)
            return panel;

        return new ScrollViewer
        {
            Content = panel,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
    }

    /// <summary>
    /// Renders a single <see cref="BlockLayout"/> into an Avalonia control.
    /// Public entry point used by the incremental renderer to rebuild
    /// individual top-level blocks without re-rendering the whole document.
    /// Returns null when the block kind is not recognised.
    /// </summary>
    public Control? Render(BlockLayout block) => ApplyBodyStyle(RenderBlock(block));

    /// <summary>
    /// <see cref="Render(BlockLayout)"/> of a list with only the items from <paramref name="first"/> to
    /// <paramref name="last"/> built, after and before empty space as tall as the other items.
    /// </summary>
    internal Control? RenderListPart(ListLayout list, int first, int last, double heightBefore, double heightAfter) =>
        first >= 0 && last < list.Items.Count && first <= last
            ? ApplyBodyStyle(RenderList(list, (first, last, heightBefore, heightAfter)))
            : null;

    /// <summary>
    /// <see cref="Render(BlockLayout)"/> of a table with only the cells within the grid rows of
    /// <paramref name="part"/> built. Null when the grid does not have the part's rows and columns.
    /// </summary>
    internal Control? RenderTablePart(TableLayout table, TablePart part) =>
        RenderTable(table, part) is { } control ? ApplyBodyStyle(control) : null;

    /// <summary>
    /// The part of a table's grid to build: its columns, the height of every grid row, and the rows
    /// <see cref="FirstRow"/> to <see cref="LastRow"/> whose cells are built. The rows before and after
    /// become one empty row each, as tall as they are together. <see cref="FontSize"/> is that of the laid out table.
    /// </summary>
    internal readonly record struct TablePart(
        IReadOnlyList<(GridLength Width, double MinWidth)> Columns, IReadOnlyList<double> RowHeights, int FirstRow, int LastRow, double FontSize);

    /// <summary>True when <see cref="RenderBlock"/> is not overridden, so list and table parts render as the whole blocks do.</summary>
    internal bool RendersBlocksItself => _rendersBlocksItself ??=
        GetType().GetMethod(nameof(RenderBlock), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null, [typeof(BlockLayout)], null)?.DeclaringType == typeof(AvaloniaRenderer);

    private bool? _rendersBlocksItself;

    /// <summary>
    /// Builds the document-title block (shared by the full, paged and incremental renderers).
    /// </summary>
    internal TextBlock CreateTitleBlock(string title)
    {
        var textBlock = new TextBlock
        {
            Text = title,
            FontSize = Theme.DocumentTitleFontSize,
            FontWeight = FontWeight.Bold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
        };
        ApplyBodyStyle(textBlock);
        ApplyHeadingStyle(textBlock, 0);
        return textBlock;
    }

    // Set on each top-level block (not the page/panel) so blocks measured before
    // they join the visual tree (paged rendering) already carry the body style.
    private Control? ApplyBodyStyle(Control? control)
    {
        if (control is null) return null;
        // A block that sets its own value (a heading is its own root) keeps it.
        if (Theme.BodyFont is { } font && !control.IsSet(TextElement.FontFamilyProperty))
            TextElement.SetFontFamily(control, font);
        if (Theme.BodyForeground is { } fg && !control.IsSet(TextElement.ForegroundProperty))
            TextElement.SetForeground(control, fg);
        return control;
    }

    private void ApplyHeadingStyle(TextBlock textBlock, int level)
    {
        if (Theme.HeadingFont is { } font) textBlock.FontFamily = font;
        if (Theme.HeadingForeground(level) is { } fg) textBlock.Foreground = fg;
    }

    /// <summary>
    /// Dispatches a block layout to its renderer. Override to render custom
    /// block kinds: handle your own and call <c>base.RenderBlock</c> for the
    /// rest. Returning null drops the block.
    /// </summary>
    protected virtual Control? RenderBlock(BlockLayout block)
    {
        switch (block)
        {
            case ParagraphLayout paragraph:
                return Titled(paragraph.Title, RenderParagraph(paragraph));
            case HeadingLayout heading:
                return RenderHeading(heading);
            case ListLayout list:
                return Titled(list.Title, RenderList(list));
            case CodeBlockLayout codeBlock:
                return RenderCodeBlock(codeBlock);
            case AdmonitionLayout admonition:
                return RenderAdmonition(admonition);
            case TableLayout table:
                return RenderTable(table);
            case DescriptionListLayout descList:
                return Titled(descList.Title, RenderDescriptionList(descList));
            case ThematicBreakLayout:
                return RenderThematicBreak();
            case PageBreakLayout:
                return RenderPageBreak();
            case ImageLayout image:
                return RenderImage(image);
            case QuoteLayout quote:
                return RenderQuote(quote);
            case ExampleLayout example:
                return RenderExample(example);
            case SidebarLayout sidebar:
                return RenderSidebar(sidebar);
            case StemLayout stem:
                return RenderStem(stem);
            default:
                return null;
        }
    }

    // ── Block rendering ─────────────────────────────────────────────

    /// <summary>The block under its title, or the block itself when it has none.</summary>
    private static Control Titled(string? title, Control block) => title is null ? block : new StackPanel
    {
        Children =
        {
            new TextBlock { Text = title, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) },
            block,
        },
    };

    private TextBlock RenderParagraph(ParagraphLayout paragraph)
    {
        var textBlock = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        };
        AddInlines(textBlock, paragraph.Inlines);
        return textBlock;
    }

    private TextBlock RenderHeading(HeadingLayout heading)
    {
        var textBlock = new TextBlock
        {
            FontSize = Theme.HeadingFontSize(heading.Level),
            FontWeight = FontWeight.Bold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 4),
        };
        ApplyHeadingStyle(textBlock, heading.Level);
        AddInlines(textBlock, heading.Inlines);
        return textBlock;
    }

    private StackPanel RenderList(ListLayout list, (int First, int Last, double Before, double After)? part = null)
    {
        var panel = new StackPanel
        {
            Margin = new Thickness(16, 0, 0, 8),
        };

        var (from, to) = part is { } p ? (p.First, p.Last) : (0, list.Items.Count - 1);
        if (part is { Before: > 0 } before)
            panel.Children.Add(new Border { Height = before.Before });
        for (int i = from; i <= to; i++)
        {
            var item = list.Items[i];
            var marker = list.Ordered ? $"{i + 1}." : item.Checked is null ? Bullet : "";
            var itemPanel = RenderListItem(item, marker, list.Ordered ? list.Items.Count.ToString(System.Globalization.CultureInfo.InvariantCulture).Length : 0);
            panel.Children.Add(itemPanel);
        }
        if (part is { After: > 0 } after)
            panel.Children.Add(new Border { Height = after.After });

        return panel;
    }

    private StackPanel RenderListItem(ListItemLayout item, string marker, int digits)
    {
        var panel = new StackPanel();

        var markerBlock = new TextBlock();
        if (marker.Length > 0)
            markerBlock.Inlines!.Add(new Run(marker));
        if (item.Checked is { } isChecked)
        {
            // Drawn rather than a ☑/☐ glyph: font fallback shows ☑ as a colour emoji on Windows.
            if (marker.Length > 0) markerBlock.Inlines!.Add(new Run(" "));
            markerBlock.Inlines!.Add(new InlineUIContainer { Child = CheckBox(isChecked, markerBlock) });
        }
        var textBlock = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AddInlines(textBlock, item.Inlines);
        panel.Children.Add(new ListItemRow(markerBlock, textBlock, digits) { Margin = new Thickness(0, 0, 0, 2) });

        foreach (var nested in item.Blocks)
        {
            var control = RenderBlock(nested);
            if (control != null)
            {
                panel.Children.Add(control);
            }
        }

        return panel;
    }

    /// <summary>
    /// A checklist box about as tall as a capital letter, standing on the baseline, drawn in the
    /// colour and at the font size of <paramref name="text"/>; a checked box holds a tick.
    /// </summary>
    private static Viewbox CheckBox(bool isChecked, TextBlock text)
    {
        var foreground = text.GetObservable(TextBlock.ForegroundProperty);
        // A 12-unit drawing, scaled by the Viewbox to three quarters of the font size.
        var drawing = new Canvas { Width = 12, Height = 12 };
        var frame = new global::Avalonia.Controls.Shapes.Rectangle { Width = 11, Height = 11, RadiusX = 2, RadiusY = 2, StrokeThickness = 1 };
        Canvas.SetLeft(frame, 0.5);
        Canvas.SetTop(frame, 0.5);
        frame.Bind(global::Avalonia.Controls.Shapes.Shape.StrokeProperty, foreground);
        drawing.Children.Add(frame);
        if (isChecked)
        {
            var tick = new global::Avalonia.Controls.Shapes.Path
            {
                Data = new PolylineGeometry(new[] { new Point(3, 6.2), new Point(5.2, 8.6), new Point(9.2, 3.6) }, false),
                StrokeThickness = 1.6,
                StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round,
            };
            tick.Bind(global::Avalonia.Controls.Shapes.Shape.StrokeProperty, foreground);
            drawing.Children.Add(tick);
        }
        var box = new Viewbox { Child = drawing, Stretch = Stretch.Uniform };
        var size = text.GetObservable(TextBlock.FontSizeProperty, fontSize => Math.Round(fontSize * 0.75));
        box.Bind(Layoutable.WidthProperty, size);
        box.Bind(Layoutable.HeightProperty, size);
        return box;
    }

    // ponytail: longer code stays plain. Avalonia finds each run of a TextBlock by walking from the
    // first, so the time to lay one out grows with the square of its colours: a second for 50 KB of
    // JSON. A TextBlock with a text source of its own would lift this.
    private const int MaxColouredCode = 20_000;

    private Control RenderCodeBlock(CodeBlockLayout codeBlock)
    {
        var codeText = new TextBlock
        {
            FontFamily = Theme.MonospaceFont,
            TextWrapping = TextWrapping.Wrap, // a long line goes on below, as in the PDF, not off the edge
        };
        var language = Theme.SyntaxBrushes.Count > 0 && codeBlock.Text.Length <= MaxColouredCode ? codeBlock.Language : null;
        if (codeBlock.Callouts.Count == 0 && (language is null || !SyntaxTokenizer.IsLanguageSupported(language)))
            codeText.Text = codeBlock.Text;
        else
            AddCode(codeText.Inlines!, codeBlock, language);

        Control child;
        if (codeBlock.Language != null)
        {
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = codeBlock.Language,
                FontSize = 11,
                Foreground = Theme.CodeLanguageForeground,
                Margin = new Thickness(0, 0, 0, 4),
            });
            panel.Children.Add(codeText);
            child = panel;
        }
        else
        {
            child = codeText;
        }

        var code = new Border
        {
            Background = Theme.CodeBlockBackground,
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 8),
            CornerRadius = new CornerRadius(4),
            Child = child,
        };
        if (!codeBlock.Callouts.Any(c => c.Inlines.Count > 0))
            return code;

        // The callout list under the code, each explanation after its number.
        var withList = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        code.Margin = new Thickness(0, 0, 0, 4);
        withList.Children.Add(code);
        foreach (var callout in codeBlock.Callouts)
        {
            if (callout.Inlines.Count == 0) continue; // a marker that shares its number
            var item = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) };
            item.Inlines!.Add(new Bold { Inlines = { new Run(Conum(callout.Number)) } });
            item.Inlines.Add(new Run(" "));
            AddInlines(item, callout.Inlines);
            withList.Children.Add(item);
        }
        return withList;
    }

    /// <summary>The code in its colours, each line followed by the numbers of the callouts that mark it.</summary>
    private void AddCode(InlineCollection target, CodeBlockLayout codeBlock, string? language)
    {
        var text = new StringBuilder();
        IBrush? brush = null;
        int line = 0;
        foreach (var token in SyntaxTokenizer.Tokenize(codeBlock.Text, language))
        {
            // Neighbours of one colour share a run: a long block would have thousands of them.
            Theme.SyntaxBrushes.TryGetValue(token.Kind, out var next);
            if (next != brush) Flush();
            brush = next;

            int start = 0;
            for (int end; codeBlock.Callouts.Count > 0 && (end = token.Text.IndexOf('\n', start)) >= 0; start = end + 1)
            {
                text.Append(token.Text, start, end - start);
                EndLine();
                target.Add(new LineBreak());
            }
            text.Append(token.Text, start, token.Text.Length - start);
        }
        EndLine();

        void Flush()
        {
            if (text.Length == 0) return;
            var run = new Run(text.ToString());
            if (brush is not null) run.Foreground = brush;
            target.Add(run);
            text.Clear();
        }

        void EndLine()
        {
            Flush();
            foreach (var callout in codeBlock.Callouts)
            {
                if (callout.Line != line) continue;
                target.Add(new Run(" "));
                target.Add(new Bold { Inlines = { new Run(Conum(callout.Number)) } });
            }
            line++;
        }
    }

    /// <summary>A callout number as a circled digit (① to ⑳), as in the PDF, else in parentheses.</summary>
    private static string Conum(int number) =>
        number is >= 1 and <= 20 ? char.ConvertFromUtf32(0x245F + number) : "(" + number + ")";

    private Border RenderAdmonition(AdmonitionLayout admonition)
    {
        var (accentColor, bgColor, labelColor) = Theme.AdmonitionPaletteFor(admonition.Kind);

        var panel = new StackPanel();

        var label = new TextBlock
        {
            Text = admonition.Caption.ToUpperInvariant(),
            FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(labelColor),
            Margin = new Thickness(0, 0, 0, 4),
        };
        panel.Children.Add(label);

        foreach (var block in admonition.Blocks)
        {
            var control = RenderBlock(block);
            if (control != null)
            {
                panel.Children.Add(control);
            }
        }

        return new Border
        {
            Background = new SolidColorBrush(bgColor),
            BorderBrush = new SolidColorBrush(accentColor),
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 8),
            Child = panel,
        };
    }

    /// <summary>An example: its numbered title above a framed box holding its content, as in Asciidoctor's stylesheet.</summary>
    private Control RenderExample(ExampleLayout example)
    {
        var frame = new Border
        {
            BorderBrush = Theme.TableBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12, 12, 12, 4),
            Child = RenderBlocks(example.Blocks),
        };
        if (example.Title is null)
        {
            frame.Margin = new Thickness(0, 0, 0, 8);
            return frame;
        }
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(new TextBlock
        {
            Text = example.Title,
            FontStyle = FontStyle.Italic,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
        });
        panel.Children.Add(frame);
        return panel;
    }

    /// <summary>A sidebar: a shaded, framed box with its title centred at the top.</summary>
    private Border RenderSidebar(SidebarLayout sidebar)
    {
        var panel = RenderBlocks(sidebar.Blocks);
        if (sidebar.Title is not null)
        {
            panel.Children.Insert(0, new TextBlock
            {
                Text = sidebar.Title,
                FontWeight = FontWeight.Bold,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8),
            });
        }
        return new Border
        {
            Background = Theme.CodeBlockBackground,
            BorderBrush = Theme.TableBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12, 12, 12, 4),
            Margin = new Thickness(0, 0, 0, 8),
            Child = panel,
        };
    }

    private StackPanel RenderBlocks(IReadOnlyList<BlockLayout> blocks)
    {
        var panel = new StackPanel();
        foreach (var block in blocks)
        {
            if (RenderBlock(block) is { } control)
                panel.Children.Add(control);
        }
        return panel;
    }

    // ── Table rendering ─────────────────────────────────────────────

    private Control? RenderTable(TableLayout table, TablePart? part = null)
    {
        var wrapper = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };

        if (table.Title != null)
        {
            wrapper.Children.Add(new TextBlock
            {
                Text = table.Title,
                FontWeight = FontWeight.Bold,
                Margin = new Thickness(0, 0, 0, 4),
            });
        }

        if (table.Rows.Count == 0)
            return wrapper;

        // Determine column count from first row
        int colCount = 0;
        foreach (var row in table.Rows)
        {
            int rowCols = 0;
            foreach (var cell in row.Cells)
                rowCols += cell.ColSpan;
            if (rowCols > colCount)
                colCount = rowCols;
        }

        if (colCount == 0)
            return wrapper;

        var grid = new TableGrid(part is null ? TableColumnWeights.LongestWords(table, colCount) : null,
            CellPadding.Left + CellPadding.Right + CellBorder.Right, Theme.MonospaceFont);
        if (part is { } columns)
        {
            if (columns.Columns.Count != colCount || columns.RowHeights.Count != table.Rows.Count
                || columns.FirstRow < 0 || columns.LastRow >= table.Rows.Count || columns.FirstRow > columns.LastRow)
                return null;
            foreach (var (width, minWidth) in columns.Columns)
                grid.ColumnDefinitions.Add(new ColumnDefinition(width) { MinWidth = minWidth });
            TextElement.SetFontSize(grid, columns.FontSize);
        }
        else
        {
            // Star weights are content-proportional (longest plain-text cell length
            // per column, honouring row-spans) and capped at 3× the median so a
            // single prose cell can't squeeze the rest of the table to one-letter-
            // per-line. The grid keeps each column as wide as its longest single
            // word, so narrow columns never collapse below their content.
            // See issues #16, #26.
            foreach (var weight in TableColumnWeights.Compute(table, colCount))
                grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(weight, GridUnitType.Star)));
        }
        // In a part, the rows before FirstRow share the first grid row.
        int rowShift = part is { } shifted ? (shifted.FirstRow > 0 ? 1 : 0) - shifted.FirstRow : 0;

        int gridRow = 0;
        // Track row-span occupancy: occupied[col] = how many more rows that col is spanned
        var occupied = new int[colCount];

        foreach (var row in table.Rows)
        {
            if (part is null)
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

            int col = 0;
            int cellIdx = 0;

            while (col < colCount && cellIdx < row.Cells.Count)
            {
                // Skip columns occupied by row-spanning cells from prior rows
                while (col < colCount && occupied[col] > 0)
                {
                    occupied[col]--;
                    col++;
                }

                if (col >= colCount)
                    break;

                var cell = row.Cells[cellIdx];
                // A span past the last row is clamped by the grid, as it is here.
                if (part is not { } p || gridRow >= p.FirstRow && Math.Min(gridRow + Math.Max(1, cell.RowSpan), table.Rows.Count) - 1 <= p.LastRow)
                {
                    var cellControl = RenderTableCell(cell);

                    Grid.SetRow(cellControl, gridRow + rowShift);
                    Grid.SetColumn(cellControl, col);
                    if (cell.ColSpan > 1)
                        Grid.SetColumnSpan(cellControl, cell.ColSpan);
                    if (cell.RowSpan > 1)
                        Grid.SetRowSpan(cellControl, cell.RowSpan);

                    grid.Children.Add(cellControl);
                }

                // Mark future rows as occupied for row-spanning cells
                if (cell.RowSpan > 1)
                {
                    for (int sc = col; sc < col + cell.ColSpan && sc < colCount; sc++)
                        occupied[sc] = cell.RowSpan - 1;
                }

                col += cell.ColSpan;
                cellIdx++;
            }

            // Decrement remaining occupied counts for columns we didn't visit
            while (col < colCount)
            {
                if (occupied[col] > 0)
                    occupied[col]--;
                col++;
            }

            gridRow++;
        }

        // Add extra row definitions for row-spanned cells
        while (part is null && grid.RowDefinitions.Count < gridRow)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        if (part is { } rows)
        {
            double before = 0, after = 0;
            for (int r = 0; r < rows.FirstRow; r++) before += rows.RowHeights[r];
            for (int r = rows.LastRow + 1; r < rows.RowHeights.Count; r++) after += rows.RowHeights[r];
            if (rows.FirstRow > 0)
                grid.RowDefinitions.Add(new RowDefinition(new GridLength(before, GridUnitType.Pixel)));
            for (int r = rows.FirstRow; r <= rows.LastRow; r++)
                grid.RowDefinitions.Add(new RowDefinition(new GridLength(rows.RowHeights[r], GridUnitType.Pixel)));
            if (rows.LastRow < rows.RowHeights.Count - 1)
                grid.RowDefinitions.Add(new RowDefinition(new GridLength(after, GridUnitType.Pixel)));
        }

        var tableBorder = new Border
        {
            BorderBrush = Theme.TableBorderBrush,
            BorderThickness = new Thickness(1),
            Child = grid,
        };

        wrapper.Children.Add(tableBorder);
        return wrapper;
    }

    private static readonly Thickness CellPadding = new(6, 4);
    private static readonly Thickness CellBorder = new(0, 0, 1, 1);

    private Border RenderTableCell(TableCellLayout cell)
    {
        var textBlock = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontWeight = cell.IsHeader ? FontWeight.Bold : FontWeight.Normal,
            TextAlignment = cell.Alignment switch
            {
                Ast.TableAlignment.Center => TextAlignment.Center,
                Ast.TableAlignment.Right => TextAlignment.Right,
                _ => TextAlignment.Left,
            },
        };
        if (cell.IsHeader && Theme.TableHeaderForeground is { } headerFg)
            textBlock.Foreground = _linkForeground = headerFg; // a link's own colour may not show on the header's
        AddInlines(textBlock, cell.Inlines);
        _linkForeground = null;

        return new Border
        {
            BorderBrush = Theme.TableBorderBrush,
            BorderThickness = CellBorder,
            Padding = CellPadding,
            Background = cell.IsHeader ? Theme.TableHeaderBackground : null,
            Child = textBlock,
        };
    }

    // ── Description list rendering ──────────────────────────────────

    // A longer term wraps, so that the descriptions beside it keep their room.
    private const double HorizontalTermMaxWidth = 240;

    private Panel RenderDescriptionList(DescriptionListLayout descList)
    {
        var margin = new Thickness(0, 0, 0, 8);
        bool horizontal = string.Equals(descList.Style, "horizontal", StringComparison.OrdinalIgnoreCase);
        var grid = horizontal ? new Grid { Margin = margin, ColumnDefinitions = new ColumnDefinitions("Auto,*") } : null;
        Panel panel = grid ?? (Panel)new StackPanel { Margin = margin };

        foreach (var item in descList.Items)
        {
            var termBlock = new TextBlock
            {
                FontWeight = FontWeight.Bold,
                Foreground = Theme.DescriptionTermForeground,
                TextWrapping = TextWrapping.Wrap,
            };
            AddInlines(termBlock, item.Term);
            panel.Children.Add(termBlock);

            var descBlock = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(16, 0, 0, 6),
            };
            AddInlines(descBlock, item.Description);
            Control description = descBlock;
            if (item.Blocks.Count > 0)
            {
                var blocks = RenderBlocks(item.Blocks);
                blocks.Margin = descBlock.Margin;
                descBlock.Margin = default;
                if (item.Description.Count > 0) blocks.Children.Insert(0, descBlock);
                description = blocks;
            }
            panel.Children.Add(description);

            if (grid is null) continue;
            termBlock.MaxWidth = HorizontalTermMaxWidth;
            Grid.SetRow(termBlock, grid.RowDefinitions.Count);
            Grid.SetRow(description, grid.RowDefinitions.Count);
            Grid.SetColumn(description, 1);
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        }

        return panel;
    }

    // ── Image and quote rendering ───────────────────────────────────

    private StackPanel RenderImage(ImageLayout image)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var host = new Decorator();
        panel.Children.Add(host);
        var across = image.Alignment switch { "center" => HorizontalAlignment.Center, "right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Left };
        var background = Theme.ImageBackground; // this render's theme, not the one current when the image decodes
        ShowImage(LoadImage(image.Target), host,
            picture =>
            {
                var control = new Image
                {
                    Source = picture,
                    Stretch = Stretch.Uniform,
                    StretchDirection = StretchDirection.DownOnly,
                    HorizontalAlignment = across,
                };
                if (PixelSize(image.Width) is { } width) control.MaxWidth = width;
                if (PixelSize(image.Height) is { } height) control.MaxHeight = height;
                // A size it is given can be larger than its own.
                if (!double.IsInfinity(control.MaxWidth) || !double.IsInfinity(control.MaxHeight)) control.StretchDirection = StretchDirection.Both;
                return OnBackground(control, background);
            },
            () => new Border
            {
                Background = Theme.CodeBlockBackground,
                Padding = new Thickness(8),
                HorizontalAlignment = across,
                Child = new TextBlock
                {
                    Text = string.IsNullOrEmpty(image.Alt) ? image.Target : image.Alt,
                    FontStyle = FontStyle.Italic,
                    TextWrapping = TextWrapping.Wrap,
                },
            });
        if (!string.IsNullOrEmpty(image.Title))
        {
            panel.Children.Add(new TextBlock
            {
                Text = image.Title,
                FontStyle = FontStyle.Italic,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = image.Alignment switch { "center" => TextAlignment.Center, "right" => TextAlignment.Right, _ => TextAlignment.Left },
                Margin = new Thickness(0, 4, 0, 0),
            });
        }
        return panel;
    }

    /// <summary>A plain number of pixels (<c>300</c>, <c>300px</c>); null for percentages and other units.</summary>
    private static double? PixelSize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value!.Trim();
        if (text.EndsWith("px", StringComparison.OrdinalIgnoreCase)) text = text.Substring(0, text.Length - 2);
        return double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var size) && size > 0
            ? size
            : null;
    }

    /// <summary><paramref name="image"/> on <see cref="AvaloniaRenderTheme.ImageBackground"/>, flush, when the theme sets one.</summary>
    private static Control OnBackground(Image image, IBrush? background) =>
        background is null ? image : new Border { Background = background, HorizontalAlignment = image.HorizontalAlignment, Child = image };

    /// <summary>Widest decoded image, in pixels: wider files are scaled down to it once, after decoding.</summary>
    internal const int MaxImageWidth = 2048;

    // ponytail: cleared whole when full rather than least-recently-used; enough for one document's images.
    private const int MaxCachedImages = 64;

    /// <summary>Image loads by full path, reused while the file's write time is unchanged.</summary>
    private readonly Dictionary<string, (DateTime Stamp, Task<object?> Load)> _images = new(StringComparer.Ordinal);

    /// <summary>
    /// Starts (or reuses) decoding a local image on a worker thread; null when the target may not or
    /// cannot be loaded. The task's result is a <see cref="Bitmap"/>, an <see cref="SvgSource"/> (made
    /// into an image on the UI thread, see <see cref="ShowImage"/>), or null when the file does not decode.
    /// </summary>
    private Task<object?>? LoadImage(string target)
    {
        var path = ResolveImagePath(target, BaseDirectory);
        if (path is null) return null;
        DateTime stamp;
        try
        {
            stamp = System.IO.File.GetLastWriteTimeUtc(path);
        }
        catch
        {
            return null;
        }
        if (_images.TryGetValue(path, out var cached) && cached.Stamp == stamp) return cached.Load;
        if (_images.Count >= MaxCachedImages) _images.Clear();
        var load = Task.Run(() => DecodeImage(path));
        _images[path] = (stamp, load);
        return load;
    }

    private static object? DecodeImage(string path)
    {
        try
        {
            if (path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                return DecodeSvg(path);
            var bitmap = new Bitmap(path);
            var size = bitmap.PixelSize;
            if (size.Width <= MaxImageWidth) return bitmap;
            using (bitmap)
                return bitmap.CreateScaledBitmap(new PixelSize(MaxImageWidth, Math.Max(1, (int)((long)size.Height * MaxImageWidth / size.Width))));
        }
        catch
        {
            return null; // undecodable: show the alternative text
        }
    }

    /// <summary>
    /// What makes the SVG library fetch another file or a web address: an <c>href</c> or <c>url()</c>
    /// to anything but a part of the file itself (<c>#id</c>) or inline data, or a CSS <c>@import</c>.
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex SvgReachesOut = new(
        @"href\s*=\s*[""']\s*(?!#|data:)|url\(\s*[""']?\s*(?![""'\s]|#|data:)|@import",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>A parsed SVG with a size, or null; null too when it links to other files, which a preview never fetches.</summary>
    private static SvgSource? DecodeSvg(string path)
    {
        var text = System.IO.File.ReadAllText(path);
        if (SvgReachesOut.IsMatch(text))
            return null;
        var source = SvgSource.LoadFromSvg(text);
        return source.Picture is { CullRect: { Width: > 0, Height: > 0 } } ? source : null;
    }

    /// <summary>
    /// Set while <see cref="PagedAvaloniaRenderer"/> lays out pages: an image is shown before its
    /// block is returned, waiting for it to decode, as the page places the block by its measured height.
    /// </summary>
    internal bool WaitForImages { get; set; }

    /// <summary>
    /// Puts the image into <paramref name="host"/> once decoded (at once when already cached or
    /// <see cref="WaitForImages"/>), or the fallback when it cannot be loaded.
    /// </summary>
    private void ShowImage(Task<object?>? load, Decorator host, Func<IImage, Control> image, Func<Control> fallback)
    {
        // An SvgImage is an AvaloniaObject: made here, on the UI thread, around the source decoded on a worker.
        Control Show(object? decoded) => decoded switch
        {
            IImage bitmap => image(bitmap),
            SvgSource svg => image(new SvgImage { Source = svg }),
            _ => fallback(),
        };
        if (load is null)
            host.Child = fallback();
        else if (load.IsCompleted || WaitForImages)
            host.Child = Show(load.Result); // decoded on a worker that never needs this thread: no deadlock
        else
            load.ContinueWith(done => Dispatcher.UIThread.Post(() => host.Child = Show(done.Result)), TaskScheduler.Default);
    }

    /// <summary>
    /// The local file an image target names, or null. URLs, protocol-relative and UNC paths are
    /// refused (no network access from a preview).
    /// </summary>
    internal static string? ResolveImagePath(string? target, string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        var t = target!.Trim();
        if (t.Contains("://") || t.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            || t.StartsWith("//", StringComparison.Ordinal) || t.StartsWith("\\\\", StringComparison.Ordinal))
            return null;
        try
        {
            string path;
            if (System.IO.Path.IsPathRooted(t)) path = t;
            else if (baseDirectory is null) return null;
            else path = System.IO.Path.Combine(baseDirectory, t);
            var full = System.IO.Path.GetFullPath(path);
            if (full.StartsWith("\\\\", StringComparison.Ordinal) || full.StartsWith("//", StringComparison.Ordinal))
                return null;
            return System.IO.File.Exists(full) ? full : null;
        }
        catch
        {
            return null; // invalid path characters
        }
    }

    private StackPanel RenderStem(StemLayout stem)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        if (!string.IsNullOrEmpty(stem.Title))
        {
            panel.Children.Add(new TextBlock
            {
                Text = stem.Title,
                FontStyle = FontStyle.Italic,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 4),
            });
        }
        if (StemRenderer?.Render(stem.Content, stem.StemType, display: true) is { } graphic)
        {
            panel.Children.Add(new StemControl(graphic, stem.Content) { HorizontalAlignment = HorizontalAlignment.Center });
        }
        else
        {
            panel.Children.Add(new TextBlock
            {
                Text = stem.Content,
                FontFamily = Theme.MonospaceFont,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        }
        return panel;
    }

    private Border RenderQuote(QuoteLayout quote)
    {
        var panel = new StackPanel();
        foreach (var block in quote.Blocks)
        {
            var control = RenderBlock(block);
            if (control != null)
                panel.Children.Add(control);
        }

        var credit = string.Join(", ", new[] { quote.Attribution, quote.Citation }.Where(c => !string.IsNullOrEmpty(c)));
        if (credit.Length > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "\u2014 " + credit,
                FontStyle = FontStyle.Italic,
                Foreground = Theme.QuoteAttributionForeground,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Right,
            });
        }

        return new Border
        {
            BorderBrush = Theme.QuoteBorderBrush,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(12, 4, 0, 4),
            Margin = new Thickness(0, 0, 0, 8),
            Child = panel,
        };
    }

    // ── Thematic break rendering ────────────────────────────────────

    private Border RenderThematicBreak()
    {
        return new Border
        {
            Height = 1,
            Background = Theme.ThematicBreakBrush,
            Margin = new Thickness(0, 8, 0, 8),
        };
    }

    /// <summary>
    /// A page break (<c>&lt;&lt;&lt;</c>) in a flow without pages: a dashed rule where the next page
    /// begins. The paged renderers start a new page instead and never ask for it.
    /// </summary>
    private global::Avalonia.Controls.Shapes.Rectangle RenderPageBreak()
    {
        return new global::Avalonia.Controls.Shapes.Rectangle
        {
            Height = 1,
            Stroke = Theme.ThematicBreakBrush,
            StrokeThickness = 1,
            StrokeDashArray = new global::Avalonia.Collections.AvaloniaList<double> { 4, 4 },
            Margin = new Thickness(0, 16, 0, 16),
        };
    }

    // ── Inline rendering ────────────────────────────────────────────

    private void AddInlines(InlineCollection target, IReadOnlyList<InlineLayout> inlines)
    {
        foreach (var inline in inlines)
        {
            var rendered = RenderInline(inline);
            if (rendered != null)
            {
                target.Add(rendered);
            }
        }
    }

    /// <summary>The colour of the links in the text being built, when not the theme's.</summary>
    private IBrush? _linkForeground;

    /// <summary>The lines under and through the text being built: a span with its own loses those around it.</summary>
    private TextDecorationCollection? _decorations;

    /// <summary>Adds the inlines to <paramref name="span"/> with <paramref name="own"/> lines, on top of those around it.</summary>
    private void AddDecorated(Span span, TextDecorationCollection own, IReadOnlyList<InlineLayout> inlines)
    {
        var outer = _decorations;
        _decorations = span.TextDecorations = outer is null || outer == own ? own : new TextDecorationCollection(outer.Union(own));
        AddInlines(span.Inlines, inlines);
        _decorations = outer;
    }

    /// <summary>Adds the inlines to a block's text, making any link in it clickable.</summary>
    private void AddInlines(TextBlock textBlock, IReadOnlyList<InlineLayout> inlines)
    {
        AddInlines(textBlock.Inlines!, inlines);
        if (ContainsLink(textBlock.Inlines!))
            WireLinks(textBlock);
    }

    private static bool ContainsLink(IEnumerable<AvInline> inlines) =>
        inlines.Any(inline => inline is LinkSpan || inline is Span span && ContainsLink(span.Inlines));

    /// <summary>
    /// Shows the hand cursor over the links of <paramref name="textBlock"/> and raises
    /// <see cref="LinkClicked"/> on a left click on one. The press still bubbles on, so a host
    /// can also map the click to its source.
    /// </summary>
    private void WireLinks(TextBlock textBlock)
    {
        textBlock.PointerMoved += (_, e) =>
        {
            if (LinkAt(textBlock, e.GetPosition(textBlock)) is not null)
                textBlock.Cursor = HandCursor;
            else
                textBlock.ClearValue(InputElement.CursorProperty);
        };
        textBlock.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(textBlock).Properties.IsLeftButtonPressed
                && LinkAt(textBlock, e.GetPosition(textBlock)) is { } link)
                OnLinkClicked(link.Href);
        };
    }

    private Cursor? _handCursor;
    internal Cursor HandCursor => _handCursor ??= new Cursor(StandardCursorType.Hand);

    /// <summary>The link under <paramref name="point"/> (in the TextBlock's coordinates), or null.</summary>
    public static LinkSpan? LinkAt(TextBlock textBlock, Point point)
    {
        if (textBlock.Inlines is not { Count: > 0 } inlines)
            return null;
        // The hit's IsInside is false on every line but the first (Avalonia 11.3), so check that
        // the point falls on the hit character itself: past a line's end it does not.
        var layout = textBlock.TextLayout;
        int index = layout.HitTestPoint(point).CharacterHit.FirstCharacterIndex;
        if (!layout.HitTestTextPosition(index).Contains(point))
            return null;
        int pos = 0;
        return FindLink(inlines, index, ref pos, null, out var link) ? link : null;
    }

    /// <summary>
    /// Walks <paramref name="inlines"/> counting text positions as the text layout does (a run
    /// its text, a line break a newline, an embedded control one) until it reaches
    /// <paramref name="target"/>; <paramref name="link"/> is the link holding that position, if any.
    /// </summary>
    private static bool FindLink(IEnumerable<AvInline> inlines, int target, ref int pos, LinkSpan? holder, out LinkSpan? link)
    {
        foreach (var inline in inlines)
        {
            if (inline is Span span)
            {
                if (FindLink(span.Inlines, target, ref pos, span as LinkSpan ?? holder, out link))
                    return true;
                continue;
            }
            pos += inline switch
            {
                Run run => run.Text?.Length ?? 0,
                LineBreak => Environment.NewLine.Length,
                _ => 1,
            };
            if (target < pos)
            {
                link = holder;
                return true;
            }
        }
        link = null;
        return false;
    }

    /// <summary>
    /// Renders an inline layout node, stamping it with its
    /// <see cref="SourceRangeProperty"/>. Override <see cref="RenderInlineCore"/>
    /// to handle custom inline kinds.
    /// </summary>
    protected AvInline? RenderInline(InlineLayout inline)
    {
        // Stamp every rendered inline with its source range so a click in the
        // preview can be hit-tested back to a source offset (see E3).
        var rendered = RenderInlineCore(inline);
        if (rendered is not null && !inline.Source.IsNone)
            rendered.SetValue(SourceRangeProperty, inline.Source);
        return rendered;
    }

    /// <summary>
    /// Dispatches an inline layout to its renderer. Override to render custom
    /// inline kinds: handle your own and call <c>base.RenderInlineCore</c> for
    /// the rest.
    /// </summary>
    protected virtual AvInline? RenderInlineCore(InlineLayout inline)
    {
        switch (inline)
        {
            case TextRun text:
                return new Run(text.Text);

            case BoldRun bold:
            {
                var span = new Bold();
                AddInlines(span.Inlines, bold.Children);
                return span;
            }

            case ItalicRun italic:
            {
                var span = new Italic();
                AddInlines(span.Inlines, italic.Children);
                return span;
            }

            case MonoRun mono:
            {
                var span = new Span { FontFamily = Theme.MonospaceFont };
                AddInlines(span.Inlines, mono.Children);
                return span;
            }

            case SuperscriptRun superscript:
            {
                var span = new Span
                {
                    FontSize = Theme.SubSuperscriptFontSize,
                    BaselineAlignment = BaselineAlignment.Superscript,
                };
                AddInlines(span.Inlines, superscript.Children);
                return span;
            }

            case SubscriptRun subscript:
            {
                var span = new Span
                {
                    FontSize = Theme.SubSuperscriptFontSize,
                    BaselineAlignment = BaselineAlignment.Subscript,
                };
                AddInlines(span.Inlines, subscript.Children);
                return span;
            }

            case LinkRun link:
            {
                // Part of the text, so it wraps and selects with it; the TextBlock holding it
                // finds it under the pointer (see WireLinks).
                var span = new LinkSpan(link.Href) { Foreground = _linkForeground ?? Theme.LinkBrush };
                AddDecorated(span, global::Avalonia.Media.TextDecorations.Underline, link.Children);
                return span;
            }

            case LineBreakRun:
                return new LineBreak();

            case StrikethroughRun strikethrough:
            {
                var span = new Span();
                AddDecorated(span, global::Avalonia.Media.TextDecorations.Strikethrough, strikethrough.Children);
                return span;
            }

            case UnderlineRun underline:
            {
                var span = new Span();
                AddDecorated(span, global::Avalonia.Media.TextDecorations.Underline, underline.Children);
                return span;
            }

            case HighlightRun highlight:
            {
                var span = new Span { Background = Theme.HighlightBackground, Foreground = Theme.HighlightForeground };
                AddInlines(span.Inlines, highlight.Children);
                return span;
            }

            case StemRun stem:
                return StemRenderer?.Render(stem.Content, stem.StemType, display: false) is { } graphic
                    ? new InlineUIContainer { Child = new StemControl(graphic, stem.Content) }
                    : new Span { FontFamily = Theme.MonospaceFont, Inlines = { new Run(stem.Content) } };

            case ImageRun image:
            {
                var fallback = "[image: " + image.Alt + "]";
                if (LoadImage(image.Target) is not { } load)
                    return new Run(fallback);
                var host = new Decorator();
                var background = Theme.ImageBackground;
                ShowImage(load, host,
                    picture =>
                    {
                        var control = new Image { Source = picture, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
                        if (PixelSize(image.Width) is { } width) control.MaxWidth = width;
                        if (PixelSize(image.Height) is { } height) control.MaxHeight = height;
                        return OnBackground(control, background);
                    },
                    () => new TextBlock { Text = fallback });
                return new InlineUIContainer { Child = host };
            }

            case KeyboardRun keyboard:
            {
                // Each key on a key-coloured patch, thin spaces for its edges, joined by "+".
                var keys = new Span();
                for (int k = 0; k < keyboard.Keys.Count; k++)
                {
                    if (k > 0)
                        keys.Inlines.Add(new Run("+"));
                    keys.Inlines.Add(new Span
                    {
                        FontFamily = Theme.MonospaceFont,
                        Background = Theme.CodeBlockBackground,
                        Inlines = { new Run("\u2009" + keyboard.Keys[k] + "\u2009") },
                    });
                }
                return keys;
            }

            default:
                return null;
        }
    }

    /// <summary>
    /// Extracts plain text from a list of inline layout nodes.
    /// </summary>
    internal static string GetPlainText(IReadOnlyList<InlineLayout> inlines)
    {
        var sb = new StringBuilder();
        AppendPlainText(sb, inlines);
        return sb.ToString();
    }

    private static void AppendPlainText(StringBuilder sb, IReadOnlyList<InlineLayout> inlines)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case TextRun text:
                    sb.Append(text.Text);
                    break;
                case BoldRun bold:
                    AppendPlainText(sb, bold.Children);
                    break;
                case ItalicRun italic:
                    AppendPlainText(sb, italic.Children);
                    break;
                case MonoRun mono:
                    AppendPlainText(sb, mono.Children);
                    break;
                case SuperscriptRun superscript:
                    AppendPlainText(sb, superscript.Children);
                    break;
                case SubscriptRun subscript:
                    AppendPlainText(sb, subscript.Children);
                    break;
                case LinkRun link:
                    AppendPlainText(sb, link.Children);
                    break;
                case LineBreakRun:
                    sb.Append('\n');
                    break;
                case StrikethroughRun strikethrough:
                    AppendPlainText(sb, strikethrough.Children);
                    break;
                case UnderlineRun underline:
                    AppendPlainText(sb, underline.Children);
                    break;
                case HighlightRun highlight:
                    AppendPlainText(sb, highlight.Children);
                    break;
                case ImageRun image:
                    sb.Append(image.Alt);
                    break;
                case StemRun stem:
                    sb.Append(stem.Content);
                    break;
                case KeyboardRun keyboard:
                    sb.Append(string.Join("+", keyboard.Keys));
                    break;
            }
        }
    }

    /// <summary>
    /// Raises <see cref="LinkClicked"/> and, unless a handler marks it handled,
    /// opens the URL with the OS shell.
    /// </summary>
    internal void OnLinkClicked(string url)
    {
        var args = new LinkClickedEventArgs(url);
        LinkClicked?.Invoke(this, args);
        if (!args.Handled)
            OpenUrl(url);
    }

    private static void OpenUrl(string url)
    {
        // Only auto-open links with a safe, well-known scheme. A document-controlled link must not
        // be able to shell-execute a local executable (e.g. link:file:///C:/Windows/System32/calc.exe[])
        // or leak NTLM credentials over SMB (UNC path) on a single click. Other schemes are left to
        // the host, which can subscribe to LinkClicked and decide how to handle them.
        if (!IsSafeAutoOpenUrl(url))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Silently ignore failures to open URLs
        }
    }

    /// <summary>
    /// True only for absolute URLs whose scheme is safe to hand to the OS shell without
    /// confirmation (<c>http</c>, <c>https</c>, <c>mailto</c>). Relative links, <c>file:</c>,
    /// UNC paths, <c>javascript:</c>, and custom protocols are rejected.
    /// </summary>
    internal static bool IsSafeAutoOpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        return uri.Scheme is "http" or "https" or "mailto";
    }
}
