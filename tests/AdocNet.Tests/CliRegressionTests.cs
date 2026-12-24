using System.IO.Compression;
using System.Text;
using AdocNet.Cli;
using AdocNet.Extensions;

namespace AdocNet.Tests;

/// <summary>
/// End-to-end CLI behaviours. Arguments go through <c>Program.ParseArguments</c> so the
/// tests see the same <see cref="CliArgs.Run"/> a real invocation produces.
/// </summary>
[TestFixture]
public class CliRegressionTests
{
    private const string OnePixelPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    private string _tempDir = null!;
    private ConsoleLogger _logger = null!;
    private ConvertCommand _command = null!;
    private TextWriter _stderr = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "adocnet-cli-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempDir);
        _logger = new ConsoleLogger(TextWriter.Null, TextWriter.Null, verbose: false, quiet: true);
        _command = new ConvertCommand(_logger);
        _stderr = Console.Error;
        Console.SetError(TextWriter.Null);
    }

    [TearDown]
    public void TearDown()
    {
        Console.SetError(_stderr);
        try { Directory.Delete(_tempDir, recursive: true); }
        catch { /* best-effort */ }
    }

    private static CliArgs.Run Parse(params string[] args) => (CliArgs.Run)Program.ParseArguments(args);

    private string Write(string name, string content)
    {
        var path = Path.Combine(_tempDir, name);
        File.WriteAllText(path, content);
        return path;
    }

    // ── Extension commands ───────────────────────────────────────────────

    [TestCase("..")]
    [TestCase(".")]
    [TestCase("")]
    [TestCase("a/b")]
    [TestCase("../other")]
    public void Extension_name_with_a_path_part_is_rejected(string name)
    {
        Assert.That(ExtensionCommands.IsSafeExtensionName(name), Is.False);
    }

    [TestCase("my-ext")]
    [TestCase("My.Ext_2")]
    public void Plain_extension_name_is_accepted(string name)
    {
        Assert.That(ExtensionCommands.IsSafeExtensionName(name), Is.True);
    }

    [Test]
    public void Ext_remove_given_a_folder_path_deletes_nothing()
    {
        var victim = Path.Combine(_tempDir, "project");
        Directory.CreateDirectory(victim);
        File.WriteAllText(Path.Combine(victim, "keep.txt"), "data");

        int exit = new ExtensionCommands().Execute(new CliArgs.Ext.ExtRemove(victim));

        Assert.That(exit, Is.Not.EqualTo(0));
        Assert.That(File.Exists(Path.Combine(victim, "keep.txt")), Is.True);
    }

    [Test]
    public void Ext_install_force_with_a_path_as_manifest_name_deletes_nothing()
    {
        var victim = Path.Combine(_tempDir, "project");
        Directory.CreateDirectory(victim);
        File.WriteAllText(Path.Combine(victim, "keep.txt"), "data");

        var source = Path.Combine(_tempDir, "src-ext");
        Directory.CreateDirectory(source);
        var name = victim.Replace("\\", "\\\\");
        File.WriteAllText(Path.Combine(source, "extension.json"),
            $"{{ \"name\": \"{name}\", \"version\": \"1.0.0\", \"description\": \"x\", \"entry\": \"X.dll\" }}");

        int exit = new ExtensionCommands().Execute(new CliArgs.Ext.ExtInstall(source, Force: true));

        Assert.That(exit, Is.Not.EqualTo(0));
        Assert.That(File.Exists(Path.Combine(victim, "keep.txt")), Is.True);
    }

    private static void AddExtension(string extensionsDir, string name, string extraJson = "")
    {
        var dir = Path.Combine(extensionsDir, name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "extension.json"),
            $"{{ \"name\": \"{name}\", \"version\": \"1.0.0\", \"description\": \"Test\", \"entry\": \"Test.dll\"{extraJson} }}");
        File.WriteAllBytes(Path.Combine(dir, "Test.dll"), Array.Empty<byte>());
    }

    [Test]
    public void Registry_keeps_disabled_state_when_another_extension_is_added_or_removed()
    {
        var extensionsDir = Path.Combine(_tempDir, "extensions");
        AddExtension(extensionsDir, "alpha");
        AddExtension(extensionsDir, "beta");

        var registry = ExtensionRegistry.Rebuild(_tempDir, null);
        registry.SetEnabled("alpha", false);
        registry.Save();

        // What "ext install" does: the folder appears first, the registry is loaded after.
        AddExtension(extensionsDir, "gamma");
        Assert.That(ExtensionRegistry.Load(_tempDir, null).Find("alpha")!.Enabled, Is.False);

        // What "ext remove" does.
        Directory.Delete(Path.Combine(extensionsDir, "beta"), recursive: true);
        var afterRemove = ExtensionRegistry.Load(_tempDir, null);
        Assert.That(afterRemove.Find("alpha")!.Enabled, Is.False);
        Assert.That(afterRemove.Find("gamma")!.Enabled, Is.True);
        Assert.That(afterRemove.Find("beta"), Is.Null);
    }

    [Test]
    public void Extension_with_incompatible_api_version_is_not_loaded()
    {
        var extensionsDir = Path.Combine(_tempDir, "extensions");
        AddExtension(extensionsDir, "future", ", \"apiVersion\": \"99.0\"");

        var warnings = new List<string>();
        var loaded = ExtensionDirectoryLoader.LoadInstalledExtensions(extensionsDir, warnings.Add);

        Assert.That(loaded, Is.Empty);
        Assert.That(warnings, Has.Some.Contains("API version"));
    }

    // A manifest that names only the major version loaded before the version was checked.
    [TestCase("1", true)]
    [TestCase("1.0", true)]
    [TestCase("2", false)]
    [TestCase("1.9", false)]
    [TestCase("one", false)]
    public void Api_version_without_a_minor_part_counts_as_minor_zero(string extensionVersion, bool compatible)
        => Assert.That(ExtensionDirectoryLoader.IsApiVersionCompatible("1.0", extensionVersion), Is.EqualTo(compatible));

    // ── Images resolve next to the input file ────────────────────────────

    [Test]
    public void Epub_from_cli_carries_the_image_file()
    {
        File.WriteAllBytes(Path.Combine(_tempDir, "dot.png"), Convert.FromBase64String(OnePixelPng));
        var input = Write("doc.adoc", "= Doc\n\nimage::dot.png[A dot]\n");
        var output = Path.Combine(_tempDir, "doc.epub");

        int exit = _command.ConvertFile(input, output, Parse(input, "-b", "epub", "--no-auto-extensions"));

        Assert.That(exit, Is.EqualTo(0));
        using var zip = ZipFile.OpenRead(output);
        Assert.That(zip.Entries.Select(e => e.FullName), Has.Some.EndsWith("dot.png"));
    }

    [Test]
    public void Pdf_from_cli_embeds_the_image_without_a_theme()
    {
        File.WriteAllBytes(Path.Combine(_tempDir, "dot.png"), Convert.FromBase64String(OnePixelPng));
        var input = Write("doc.adoc", "= Doc\n\nimage::dot.png[A dot]\n");
        var output = Path.Combine(_tempDir, "doc.pdf");

        int exit = _command.ConvertFile(input, output, Parse(input, "-b", "pdf", "--no-auto-extensions"));

        Assert.That(exit, Is.EqualTo(0));
        Assert.That(Encoding.Latin1.GetString(File.ReadAllBytes(output)), Does.Contain("/Subtype /Image"));
    }

    [Test]
    public void Html_from_cli_honours_data_uri()
    {
        File.WriteAllBytes(Path.Combine(_tempDir, "dot.png"), Convert.FromBase64String(OnePixelPng));
        var input = Write("doc.adoc", "= Doc\n:data-uri:\n\nimage::dot.png[A dot]\n");
        var output = Path.Combine(_tempDir, "doc.html");

        int exit = _command.ConvertFile(input, output, Parse(input, "--no-auto-extensions"));

        Assert.That(exit, Is.EqualTo(0));
        Assert.That(File.ReadAllText(output), Does.Contain("src=\"data:image/png;base64,"));
    }

    // ── Watch mode ───────────────────────────────────────────────────────

    [Test]
    public void Watch_single_file_rebuilds_the_main_document_when_an_include_changes()
    {
        var book = Write("book.adoc", "= Book\n\nBOOK-BODY\n\ninclude::chapter1.adoc[]\n");
        var chapter = Write("chapter1.adoc", "CHAPTER-OLD\n");
        var run = Parse(book, "--watch", "--no-auto-extensions", "-q");
        var watch = new WatchCommand(_command, _logger);

        Assert.That(watch.RunInitialBuild(run), Is.EqualTo(0));
        File.WriteAllText(chapter, "CHAPTER-NEW\n");
        watch.RebuildFile(chapter, run);

        var html = File.ReadAllText(Path.Combine(_tempDir, "book.html"));
        Assert.That(html, Does.Contain("BOOK-BODY"));
        Assert.That(html, Does.Contain("CHAPTER-NEW"));
    }

    [Test]
    public void Watch_rebuild_of_a_file_named_without_a_folder_does_not_throw()
    {
        // "adocnet book.adoc --watch" from the document's own folder: the output has no directory part.
        var run = Parse("no-such-file-here.adoc", "--watch", "--no-auto-extensions", "-q");
        var watch = new WatchCommand(_command, _logger);

        Assert.DoesNotThrow(() => watch.RebuildFile("no-such-file-here.adoc", run));
    }

    // ── Exit code ────────────────────────────────────────────────────────

    [Test]
    public void Failed_write_gives_a_non_zero_exit_code()
    {
        var input = Write("doc.adoc", "= Doc\n\nHello.\n");
        var output = Path.Combine(_tempDir, "missing-folder", "out.html");

        int exit = _command.ConvertFile(input, output, Parse(input, "--no-auto-extensions", "-o", output));

        Assert.That(exit, Is.Not.EqualTo(0));
    }

    // ── Diagram upload is opt-in ─────────────────────────────────────────

    [Test]
    public void Diagram_service_is_used_only_when_asked_for()
    {
        Assert.That(ConvertCommand.UsesDiagramService(Parse("doc.adoc")), Is.False);
        Assert.That(ConvertCommand.UsesDiagramService(Parse("doc.adoc", "-r", "asciidoctor-kroki")), Is.True);
        Assert.That(ConvertCommand.UsesDiagramService(
            Parse("doc.adoc", "-r", "asciidoctor-kroki", "--safe-mode", "secure")), Is.False);
    }

    [Test]
    public void Diagram_block_stays_a_listing_and_nothing_is_fetched_by_default()
    {
        var input = Write("doc.adoc", "= Doc\n\n[source,plantuml]\n----\nAlice -> Bob\n----\n");
        var output = Path.Combine(_tempDir, "doc.html");

        int exit = _command.ConvertFile(input, output, Parse(input, "--no-auto-extensions"));

        Assert.That(exit, Is.EqualTo(0));
        Assert.That(File.ReadAllText(output), Does.Contain("Alice -&gt; Bob"));
        Assert.That(Directory.Exists(Path.Combine(_tempDir, ".adocnet-diagrams")), Is.False);
    }
}
