using AdocNet;
using AdocNet.Converters.DocBook;
using AdocNet.Parser;

namespace AdocNet.Tests;

[TestFixture]
public class ConvertFileMtimeTests
{
    private static AdocEngine NewEngine() =>
        new(new DocBookRenderer(), src => AdocParser.Parse(src).Document);

    [Test]
    public void ConvertFile_injects_docdate_from_file_mtime()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "= Title\n\nText\n");
            File.SetLastWriteTime(path, new DateTime(2026, 3, 9, 12, 0, 0));

            using var ms = new MemoryStream();
            NewEngine().ConvertFile(path, ms);
            var xml = System.Text.Encoding.UTF8.GetString(ms.ToArray());

            Assert.That(xml, Does.Contain("<date>2026-03-09</date>"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void ConvertFile_populates_doctime_and_docdatetime()
    {
        // File-context renders must expose the same four date attributes as
        // AdocParser.Parse with SourceFilePath; the HTML footer and EPUB dc:date read them.
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "= Title\n\nText\n");
            File.SetLastWriteTime(path, new DateTime(2026, 3, 9, 12, 0, 0));

            AdocNet.Ast.DocumentNode? captured = null;
            var engine = new AdocEngine(new DocBookRenderer(), src =>
            {
                captured = AdocParser.Parse(src).Document;
                return captured;
            });

            using var ms = new MemoryStream();
            engine.ConvertFile(path, ms);

            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.Attributes["docdate"], Is.EqualTo("2026-03-09"));
            Assert.That(captured.Attributes["doctime"], Does.Contain("12:00:00"));
            Assert.That(captured.Attributes["docdatetime"], Does.StartWith("2026-03-09 12:00:00"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void ConvertFile_does_not_shift_line_coordinates()
    {
        // The engine used to prepend the date attributes to the source text, moving every
        // line (and therefore every diagnostic) down by two.
        const string source = "= Title\n\nA paragraph.\n\nAnother paragraph.\n";
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, source);

            AdocNet.Parser.ParseResult? captured = null;
            var engine = new AdocEngine(new DocBookRenderer(), src =>
            {
                captured = AdocParser.Parse(src);
                return captured.Document;
            });

            using var ms = new MemoryStream();
            engine.ConvertFile(path, ms);

            var direct = AdocParser.Parse(source, new ParseOptions { SourceFilePath = path });
            Assert.That(captured!.LineOrigins.Count, Is.EqualTo(direct.LineOrigins.Count),
                "ConvertFile must parse the file's text unchanged");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void ConvertFile_strips_front_matter_when_skip_front_matter_is_set()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "---\ntitle: hidden-title\n---\n\n= Doc\n\nBody text\n");

            var attributes = new Dictionary<string, string> { ["skip-front-matter"] = "" };
            var engine = new AdocEngine(new DocBookRenderer(),
                src => AdocParser.Parse(src, new ParseOptions { Attributes = attributes }).Document);

            using var ms = new MemoryStream();
            engine.ConvertFile(path, ms);
            var xml = System.Text.Encoding.UTF8.GetString(ms.ToArray());

            Assert.That(xml, Does.Not.Contain("hidden-title"),
                "front matter must be stripped; prepended lines used to defeat the detection");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void ConvertFile_does_not_override_explicit_revdate()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "= Title\n:revdate: 2026-04-01\n\nText\n");
            File.SetLastWriteTime(path, new DateTime(2026, 3, 9, 12, 0, 0));

            using var ms = new MemoryStream();
            NewEngine().ConvertFile(path, ms);
            var xml = System.Text.Encoding.UTF8.GetString(ms.ToArray());

            Assert.That(xml, Does.Contain("<date>2026-04-01</date>"));
            Assert.That(xml, Does.Not.Contain("<date>2026-03-09</date>"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void ConvertFile_does_not_override_explicit_docdate()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "= Title\n:docdate: 2026-04-01\n\nText\n");
            File.SetLastWriteTime(path, new DateTime(2026, 3, 9, 12, 0, 0));

            using var ms = new MemoryStream();
            NewEngine().ConvertFile(path, ms);
            var xml = System.Text.Encoding.UTF8.GetString(ms.ToArray());

            Assert.That(xml, Does.Contain("<date>2026-04-01</date>"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void ConvertFile_skips_mtime_injection_when_reproducible_set()
    {
        // :reproducible: opts out of file-mtime injection AND of date emission entirely.
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "= Title\n:reproducible:\n\nText\n");
            File.SetLastWriteTime(path, new DateTime(2026, 3, 9, 12, 0, 0));

            using var ms = new MemoryStream();
            NewEngine().ConvertFile(path, ms);
            var xml = System.Text.Encoding.UTF8.GetString(ms.ToArray());

            Assert.That(xml, Does.Not.Contain("<date>"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void Convert_string_does_not_inject_mtime()
    {
        // The string-path Convert() has no file context, so docdate falls back to
        // the parser's default (DateTime.Now) — which will not equal a fixed mtime.
        // This test locks the contract: ConvertFile is the only entry point that
        // performs file-mtime injection.
        using var ms = new MemoryStream();
        NewEngine().Convert("= Title\n\nText\n", ms);
        var xml = System.Text.Encoding.UTF8.GetString(ms.ToArray());

        // <date> is emitted (from parser's docdate default = today), but it must NOT
        // be the fixed test mtime — proving that string Convert doesn't inject.
        Assert.That(xml, Does.Not.Contain("<date>2026-03-09</date>"));
    }
}
