using AdocNet.Highlighting;

namespace AdocNet.Tests;

[TestFixture]
public class SyntaxTokenizerTests
{
    // ── Round-trip: concatenated tokens = original source ────────────────

    [TestCase("csharp", "public class Foo { }")]
    [TestCase("java", "public class Foo { }")]
    [TestCase("javascript", "const x = 42;")]
    [TestCase("python", "def foo():\n    pass")]
    [TestCase("json", """{"key": "value", "num": 42}""")]
    [TestCase("xml", """<root attr="val">text</root>""")]
    [TestCase("sql", "SELECT * FROM users WHERE id = 1")]
    public void Tokens_concatenate_to_original_source(string lang, string source)
    {
        var tokens = SyntaxTokenizer.Tokenize(source, lang);
        var reconstructed = string.Concat(tokens.Select(t => t.Text));
        Assert.That(reconstructed, Is.EqualTo(source));
    }

    // ── C# ──────────────────────────────────────────────────────────────

    [Test]
    public void CSharp_class_keyword_is_tokenized()
    {
        var tokens = SyntaxTokenizer.Tokenize("public class Foo { }", "csharp");
        Assert.That(tokens.Any(t => t.Kind == TokenKind.Keyword && t.Text == "public"));
        Assert.That(tokens.Any(t => t.Kind == TokenKind.Keyword && t.Text == "class"));
    }

    [Test]
    public void CSharp_string_literal_is_tokenized()
    {
        var tokens = SyntaxTokenizer.Tokenize("var s = \"hello\";", "csharp");
        Assert.That(tokens.Any(t => t.Kind == TokenKind.String && t.Text.Contains("hello")));
    }

    [Test]
    public void CSharp_comment_is_tokenized()
    {
        var tokens = SyntaxTokenizer.Tokenize("// a comment\nint x;", "csharp");
        Assert.That(tokens.Any(t => t.Kind == TokenKind.Comment && t.Text.Contains("comment")));
    }

    [Test]
    public void CSharp_number_is_tokenized()
    {
        var tokens = SyntaxTokenizer.Tokenize("int x = 42;", "csharp");
        Assert.That(tokens.Any(t => t.Kind == TokenKind.Number && t.Text == "42"));
    }

    [Test]
    public void CSharp_preprocessor_is_tokenized()
    {
        var tokens = SyntaxTokenizer.Tokenize("#if DEBUG\n#endif", "csharp");
        Assert.That(tokens.Any(t => t.Kind == TokenKind.Preprocessor));
    }

    // ── JavaScript ──────────────────────────────────────────────────────

    [Test]
    public void JavaScript_keywords_are_tokenized()
    {
        var tokens = SyntaxTokenizer.Tokenize("const x = 42;", "js");
        Assert.That(tokens.Any(t => t.Kind == TokenKind.Keyword && t.Text == "const"));
    }

    // ── Python ──────────────────────────────────────────────────────────

    [Test]
    public void Python_keywords_are_tokenized()
    {
        var tokens = SyntaxTokenizer.Tokenize("def foo():\n    return True", "python");
        Assert.That(tokens.Any(t => t.Kind == TokenKind.Keyword && t.Text == "def"));
        Assert.That(tokens.Any(t => t.Kind == TokenKind.Keyword && t.Text == "return"));
    }

    // ── JSON ────────────────────────────────────────────────────────────

    [Test]
    public void JSON_string_and_number_are_tokenized()
    {
        var tokens = SyntaxTokenizer.Tokenize("{\"key\": 42}", "json");
        Assert.That(tokens.Any(t => t.Kind == TokenKind.String));
        Assert.That(tokens.Any(t => t.Kind == TokenKind.Number && t.Text == "42"));
    }

    // ── XML ─────────────────────────────────────────────────────────────

    [Test]
    public void XML_tag_is_tokenized()
    {
        var tokens = SyntaxTokenizer.Tokenize("<root>text</root>", "xml");
        Assert.That(tokens.Any(t => t.Kind == TokenKind.Keyword && t.Text.Contains("root")));
    }

    // ── SQL ─────────────────────────────────────────────────────────────

    [Test]
    public void SQL_keywords_are_tokenized()
    {
        var tokens = SyntaxTokenizer.Tokenize("SELECT * FROM users", "sql");
        Assert.That(tokens.Any(t => t.Kind == TokenKind.Keyword && t.Text == "SELECT"));
        Assert.That(tokens.Any(t => t.Kind == TokenKind.Keyword && t.Text == "FROM"));
    }

    // ── Where a kind starts and ends ────────────────────────────────────

    private static string[] Of(TokenKind kind, string source, string language) =>
        SyntaxTokenizer.Tokenize(source, language).Where(t => t.Kind == kind).Select(t => t.Text).ToArray();

    [Test]
    public void SQL_keywords_and_types_are_found_in_any_case()
    {
        Assert.That(Of(TokenKind.Keyword, "select a from t", "sql"), Is.EqualTo(new[] { "select", "from" }));
        Assert.That(Of(TokenKind.Type, "a varchar(9)", "sql"), Is.EqualTo(new[] { "varchar" }));
    }

    [TestCase("csharp")]
    [TestCase("java")]
    [TestCase("js")]
    [TestCase("py")]
    [TestCase("json")]
    public void A_string_left_open_ends_with_its_line(string language)
    {
        Assert.That(Of(TokenKind.String, "a = \"open\nb = \"c\"\n", language), Is.EqualTo(new[] { "\"open", "\"c\"" }));
    }

    [TestCase("csharp", "\\\"")]
    [TestCase("json", "\"\\")]
    [TestCase("js", "\\'")]
    [TestCase("js", "\\`")]
    [TestCase("xml", "  ")]
    [TestCase("xml", "a-")]
    [CancelAfter(20_000)]
    public void A_long_line_is_read_once(string language, string part, CancellationToken token)
    {
        var source = string.Concat(Enumerable.Repeat(part, 150_000));
        var task = Task.Run(() => SyntaxTokenizer.Tokenize(source, language), CancellationToken.None);
        Assert.That(task.Wait(10_000, token), Is.True);
        Assert.That(string.Concat(task.Result.Select(t => t.Text)), Is.EqualTo(source));
    }

    [TestCase("csharp")]
    [TestCase("java")]
    [TestCase("py")]
    public void A_string_in_three_quotes_spans_lines(string language)
    {
        const string text = "\"\"\"\n one \"two\"\n\"\"\"";
        Assert.That(Of(TokenKind.String, "a = " + text + "\n", language), Is.EqualTo(new[] { text }));
    }

    [Test]
    public void Quotes_in_the_text_of_XML_are_text()
    {
        Assert.That(Of(TokenKind.String, "<p class=\"a\" id = 'b'>Don't say \"it's\"</p>", "html"), Is.EqualTo(new[] { "\"a\"", "'b'" }));
    }

    [Test]
    public void CSharp_indexers_are_not_attributes()
    {
        Assert.That(Of(TokenKind.Attribute, "[Test]\nvar x = a[i] + f()[0] + b[0][j];", "cs"), Is.EqualTo(new[] { "[Test]" }));
    }

    // ── Unsupported language ────────────────────────────────────────────

    [Test]
    public void Unsupported_language_returns_single_plain_token()
    {
        var tokens = SyntaxTokenizer.Tokenize("hello world", "rust");
        Assert.That(tokens, Has.Count.EqualTo(1));
        Assert.That(tokens[0].Kind, Is.EqualTo(TokenKind.Plain));
    }

    [Test]
    public void Null_language_returns_single_plain_token()
    {
        var tokens = SyntaxTokenizer.Tokenize("hello world", null);
        Assert.That(tokens, Has.Count.EqualTo(1));
        Assert.That(tokens[0].Kind, Is.EqualTo(TokenKind.Plain));
    }

    // ── Language support ────────────────────────────────────────────────

    [TestCase("csharp")]
    [TestCase("cs")]
    [TestCase("java")]
    [TestCase("javascript")]
    [TestCase("js")]
    [TestCase("python")]
    [TestCase("py")]
    [TestCase("json")]
    [TestCase("xml")]
    [TestCase("html")]
    [TestCase("sql")]
    public void Language_is_supported(string lang)
    {
        Assert.That(SyntaxTokenizer.IsLanguageSupported(lang), Is.True);
    }

    [Test]
    public void Tokenization_is_deterministic()
    {
        var source = "public class Foo { int x = 42; }";
        var tokens1 = SyntaxTokenizer.Tokenize(source, "csharp");
        var tokens2 = SyntaxTokenizer.Tokenize(source, "csharp");
        Assert.That(tokens1, Is.EqualTo(tokens2));
    }
}
