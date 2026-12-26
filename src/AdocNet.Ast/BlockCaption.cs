namespace AdocNet.Ast;

/// <summary>The captions in front of block titles ("Table 1. ", "Figure 2. "), as Asciidoctor numbers them.</summary>
internal static class BlockCaption
{
    /// <summary>
    /// The caption of a titled block: its own, else the one of the <c>:caption:</c> attribute, else the text of
    /// <paramref name="attribute"/> and the next number. Empty when that attribute is empty or unset in the document.
    /// </summary>
    /// <param name="block">The block, which has a title.</param>
    /// <param name="attributes">The document attributes.</param>
    /// <param name="attribute">The attribute that holds the word, such as <c>table-caption</c>.</param>
    /// <param name="word">The word where the document does not speak of the attribute; null for none.</param>
    /// <param name="number">The number of the next such block; one that is numbered raises it.</param>
    public static string For(BlockNode block, IReadOnlyDictionary<string, string> attributes, string attribute, string? word, ref int number)
    {
        if (block.OwnCaption is not null) return block.OwnCaption;
        if (attributes.TryGetValue("caption", out var caption)) return caption;
        if (attributes.TryGetValue(attribute, out var own)) word = own;
        return string.IsNullOrEmpty(word) ? "" : word + " " + number++ + ". ";
    }
}
