namespace AdocNet.Parser;

/// <summary>
/// Removes the backslash escaping a preprocessor directive inside a verbatim block
/// (<c>\include::</c> → <c>include::</c>), so the block's content shows the directive
/// literally instead of executing it. Called from both verbatim-block paths; one
/// implementation so the recognised directive set cannot drift between them.
/// </summary>
internal static class PreprocessorDirectiveEscapes
{
    private static readonly string[] DirectivePrefixes =
    {
        "ifdef::", "ifndef::", "endif::", "ifeval::", "include::",
    };

    /// <summary>Strips the escape from every line in <paramref name="lines"/> that needs it.</summary>
    internal static void Strip(string[] lines)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.Length < 2 || line[0] != '\\')
                continue;

            var rest = line.AsSpan(1);
            foreach (var prefix in DirectivePrefixes)
            {
                if (rest.StartsWith(prefix, StringComparison.Ordinal))
                {
                    lines[i] = line[1..];
                    break;
                }
            }
        }
    }
}
