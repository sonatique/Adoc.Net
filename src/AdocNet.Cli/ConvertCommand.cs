using System.Diagnostics;
using System.Text;
using AdocNet.Ast;
using AdocNet.Converters.DocBook;
using AdocNet.Converters.Epub;
using AdocNet.Converters.Html;
using AdocNet.Converters.Man;
using AdocNet.Converters.Pdf;
using AdocNet.Converters.Revealjs;
using AdocNet.Extensions;
using AdocNet.Parser;

namespace AdocNet.Cli;

internal sealed class ConvertCommand(ConsoleLogger logger)
{
    private const int ExitSuccess = 0;
    private const int ExitParseError = 1;
    private const int ExitWriteError = 1;
    private const int ExitUsageError = 2;

    public int ConvertFile(string inputPath, string? outputPath, CliArgs.Run options)
    {
        var sw = Stopwatch.StartNew();

        // ── Read input ───────────────────────────────────────────────────
        string sourceText;
        try
        {
            sourceText = File.ReadAllText(inputPath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            Console.Error.WriteLine($"Error: file not found: {inputPath}");
            return ExitUsageError;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Error: cannot read file: {inputPath} ({ex.Message})");
            return ExitUsageError;
        }

        // ── Parse ────────────────────────────────────────────────────────
        var parseOptions = new ParseOptions
        {
            SourceFilePath = Path.GetFullPath(inputPath),
            Attributes = options.Attributes,
            SafeMode = options.SafeMode,
        };

        var result = AdocParser.Parse(sourceText, parseOptions);

        // ── Diagnostics to stderr ────────────────────────────────────────
        bool hasErrors = false;
        foreach (var diag in result.Diagnostics)
        {
            logger.LogDiagnostic(FormatDiagnostic(diag));
            if (diag.IsError)
                hasErrors = true;
        }

        // ── Output ───────────────────────────────────────────────────────
        bool written = options.DumpAst
            ? WriteTextOutput(outputPath, AstPrettyPrinter.Print(result.Document))
            : RenderOutput(options, result.Document, inputPath, outputPath);

        sw.Stop();
        if (!written)
            return ExitWriteError;

        if (outputPath is not null)
            logger.LogSuccess(inputPath, outputPath, sw.Elapsed);

        return hasErrors ? ExitParseError : ExitSuccess;
    }

    public int ConvertDirectory(CliArgs.Run run)
    {
        // Match the extension case-insensitively so the same command finds INDEX.ADOC / Chapter.Adoc
        // on Linux (case-sensitive by default) exactly as it does on Windows/macOS.
        var files = Directory.GetFiles(run.InputPath, "*.adoc",
            new EnumerationOptions { RecurseSubdirectories = run.Recursive, MatchCasing = MatchCasing.CaseInsensitive });
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        int succeeded = 0, failed = 0;
        foreach (var file in files)
        {
            var outputPath = ResolveOutputPath(file, run.InputPath, run.OutDir, run.Format);
            var dir = Path.GetDirectoryName(outputPath);
            if (dir is not null) Directory.CreateDirectory(dir);

            int result = ConvertFile(file, outputPath, run);
            if (result == 0) succeeded++; else failed++;
        }

        logger.LogSummary(files.Length, succeeded, failed);
        return failed > 0 ? 1 : 0;
    }

    private static string ResolveOutputPath(string inputFile, string inputDir, string? outDir, OutputFormat format)
    {
        var ext = FormatExtension(format);
        if (outDir is null)
            return Path.ChangeExtension(inputFile, ext);
        var relative = Path.GetRelativePath(inputDir, inputFile);
        return Path.Combine(outDir, Path.ChangeExtension(relative, ext));
    }

    private static string FormatExtension(OutputFormat format) => format switch
    {
        OutputFormat.Html => ".html",
        OutputFormat.Pdf => ".pdf",
        OutputFormat.DocBook => ".xml",
        OutputFormat.Epub => ".epub",
        OutputFormat.Man => ".1",
        OutputFormat.Revealjs => ".html",
        _ => ".html",
    };

    internal static string FormatDiagnostic(Diagnostic diag)
    {
        var severity = diag.Severity switch
        {
            DiagnosticSeverity.Error => "Error",
            DiagnosticSeverity.Warning => "Warning",
            _ => "Info",
        };

        string location;
        if (diag.FilePath is not null && !diag.Range.IsNone)
            location = $" at {diag.FilePath}:{diag.Range.Start.Line}";
        else if (diag.FilePath is not null)
            location = $" at {diag.FilePath}";
        else if (!diag.Range.IsNone)
            location = $" at line {diag.Range.Start.Line}";
        else
            location = "";

        return $"{severity}: {diag.Message}{location}";
    }

    /// <summary>
    /// Kroki is a web service: rendering a diagram posts its source to it. Only on request
    /// (<c>-r asciidoctor-kroki</c>), and never in secure mode.
    /// </summary>
    internal static bool UsesDiagramService(CliArgs.Run run) =>
        run.RequireKroki && run.SafeMode < SafeMode.Secure;

    private static bool RenderOutput(CliArgs.Run run, DocumentNode document, string inputPath, string? outputPath)
    {
        var effectiveOutputPath = outputPath ?? run.OutputPath;

        // Images, docinfo files and data-uri targets resolve next to the file being converted.
        var inputDir = Path.GetDirectoryName(Path.GetFullPath(inputPath));

        IDocumentRenderer renderer = run.Format switch
        {
            OutputFormat.Html => new HtmlRenderer(),
            OutputFormat.Pdf => new PdfRenderer(),
            OutputFormat.DocBook => new DocBookRenderer(),
            OutputFormat.Epub => new EpubRenderer(),
            OutputFormat.Man => new ManRenderer(),
            OutputFormat.Revealjs => new RevealjsRenderer(),
            _ => new HtmlRenderer(),
        };

        RenderOptions options = run.Format switch
        {
            OutputFormat.Html => new HtmlRenderOptions
            {
                Theme = run.Styled ? run.Theme : HtmlTheme.None,
                FullDocument = run.Styled,
                BaseDirectory = inputDir,
                SafeMode = run.SafeMode,
            },
            OutputFormat.Pdf when run.PdfThemePath is not null => LoadPdfTheme(run, inputDir),
            OutputFormat.Pdf => new PdfRenderOptions { BaseDirectory = inputDir, SafeMode = run.SafeMode },
            OutputFormat.Epub => new EpubRenderOptions { BaseDirectory = inputDir, SafeMode = run.SafeMode },
            _ => RenderOptions.Default,
        };

        bool hasDiagramBlocks = UsesDiagramService(run);
        if (!hasDiagramBlocks && ContainsDiagramBlocks(document))
        {
            Console.Error.WriteLine(run.RequireKroki
                ? "Warning: diagram blocks are not rendered in secure mode."
                : "Note: diagram blocks are left as listings. Pass '-r asciidoctor-kroki' to render them " +
                  "through https://kroki.io (the diagram source is sent to that service).");
        }

        // Determine if any extensions should be loaded
        bool hasAutoExtensions = !run.NoAutoExtensions;
        bool hasExplicitExtensions = run.ExtensionPaths is { Count: > 0 } || run.ExtensionDirs is { Count: > 0 };
        bool needsEngine = hasAutoExtensions || hasExplicitExtensions || hasDiagramBlocks;

        if (needsEngine)
        {
            var engine = new AdocEngine(renderer, _ => document);
            engine.OnWarning = msg => Console.Error.WriteLine($"Warning: {msg}");

            if (hasAutoExtensions)
                engine.LoadInstalledExtensions();

            if (hasDiagramBlocks)
            {
                var kroki = new KrokiDiagramToolRunner();
                var diagramDir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(run.InputPath)) ?? ".", ".adocnet-diagrams");
                engine.RegisterBlockProcessor(new DiagramBlockProcessor(kroki, diagramDir));
            }

            LoadExtensions(engine, run);

            using var ms = new MemoryStream();
            engine.Convert("", ms, options);
            return WriteOutput(effectiveOutputPath, ms.ToArray(), run.Format);
        }
        else
        {
            using var ms = new MemoryStream();
            renderer.Render(document, ms, options);
            return WriteOutput(effectiveOutputPath, ms.ToArray(), run.Format);
        }
    }

    private static PdfRenderOptions LoadPdfTheme(CliArgs.Run run, string? inputDir)
    {
        try
        {
            // Resolve fontsDir: explicit --pdf-fontsdir flag, or --attribute pdf-fontsdir=... (Asciidoctor compat)
            var fontsDir = run.PdfFontsDir;
            if (fontsDir is null && run.Attributes is not null && run.Attributes.TryGetValue("pdf-fontsdir", out var attrFontsDir) && attrFontsDir.Length > 0)
                fontsDir = attrFontsDir;
            return PdfThemeLoader.Load(run.PdfThemePath!, fontsDir, inputDir, run.SafeMode);
        }
        catch (Exception ex) when (ex is IOException or FormatException)
        {
            Console.Error.WriteLine($"Warning: could not load PDF theme: {ex.Message}");
            return new PdfRenderOptions { BaseDirectory = inputDir, SafeMode = run.SafeMode };
        }
    }

    private static bool ContainsDiagramBlocks(DocumentNode document)
    {
        foreach (var node in document.Children)
        {
            if (HasDiagramBlock(node))
                return true;
        }
        return false;

        static bool HasDiagramBlock(AstNode node)
        {
            if (node is DelimitedBlockNode { BlockKind: DelimitedBlockKind.Source } block
                && block.Language is "plantuml" or "mermaid" or "ditaa" or "graphviz" or "dot")
                return true;
            foreach (var child in node.Children)
            {
                if (HasDiagramBlock(child))
                    return true;
            }
            return false;
        }
    }

    private static void LoadExtensions(AdocEngine engine, CliArgs.Run run)
    {
        if (run.ExtensionPaths is { Count: > 0 })
            foreach (var path in run.ExtensionPaths)
                engine.LoadExtension(path);

        if (run.ExtensionDirs is { Count: > 0 })
            foreach (var dir in run.ExtensionDirs)
                engine.LoadExtensions(dir);
    }

    private static bool WriteOutput(string? outputPath, byte[] content, OutputFormat format)
    {
        bool isText = format is OutputFormat.Html or OutputFormat.DocBook or OutputFormat.Man or OutputFormat.Revealjs;
        return isText
            ? WriteTextOutput(outputPath, Encoding.UTF8.GetString(content))
            : WriteBinaryOutput(outputPath, content);
    }

    /// <summary>Returns false when the file could not be written (the error is already printed).</summary>
    private static bool WriteTextOutput(string? outputPath, string content)
    {
        if (outputPath is not null)
        {
            try
            {
                File.WriteAllText(outputPath, content);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Error: cannot write file: {outputPath} ({ex.Message})");
                return false;
            }
        }
        else
        {
            // Write UTF-8 bytes straight to stdout rather than Console.Write, whose console-codepage
            // encoding mangles the typographic characters AdocNet emits (curly quotes, arrows, em
            // dashes) on Windows when output is redirected. Matches the file/binary output encoding.
            var bytes = new System.Text.UTF8Encoding(false).GetBytes(content);
            using var stdout = Console.OpenStandardOutput();
            stdout.Write(bytes, 0, bytes.Length);
        }
        return true;
    }

    private static bool WriteBinaryOutput(string? outputPath, byte[] content)
    {
        if (outputPath is not null)
        {
            try
            {
                File.WriteAllBytes(outputPath, content);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Error: cannot write file: {outputPath} ({ex.Message})");
                return false;
            }
        }
        else
        {
            using var stdout = Console.OpenStandardOutput();
            stdout.Write(content, 0, content.Length);
        }
        return true;
    }
}
