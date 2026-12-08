namespace AdocNet.Converters.Pdf;

/// <summary>
/// The link-target convention shared by <see cref="PdfRenderer"/> and <see cref="PdfWriter"/>.
/// <para>
/// An in-document link carries its named destination behind a prefix in
/// <c>TextSegment.LinkUri</c>, so a segment can be carried through the layout and wrapping
/// code without adding a field. One definition here instead of a literal repeated at every
/// producer and consumer: the prefix and its length must agree.
/// </para>
/// </summary>
internal static class PdfLinkTarget
{
    private const string InternalPrefix = "#internal#";

    /// <summary>Builds the <c>LinkUri</c> value for an in-document destination.</summary>
    internal static string ForDestination(string destinationId) => InternalPrefix + destinationId;

    /// <summary>True when <paramref name="linkUri"/> is an in-document link.</summary>
    internal static bool IsInternal(string? linkUri)
        => linkUri is not null && linkUri.StartsWith(InternalPrefix, StringComparison.Ordinal);

    /// <summary>
    /// Extracts the named destination from an internal link. Only valid when
    /// <see cref="IsInternal"/> is true.
    /// </summary>
    internal static string DestinationOf(string linkUri) => linkUri.Substring(InternalPrefix.Length);
}
