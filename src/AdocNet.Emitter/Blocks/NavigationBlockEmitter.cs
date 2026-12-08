using AdocNet.Ast;

namespace AdocNet.Emitter;

/// <summary>
/// Emits the block kinds that are navigation or reference markers rather than content:
/// the table-of-contents macro, the index macro, and bibliography entries.
/// </summary>
internal static class NavigationBlockEmitter
{
    public static void EmitToc(TocNode node, EmitContext ctx)
    {
        // Only the macro placement is written in the source. The other placements are
        // selected by the :toc: attribute, which DocumentEmitter re-emits, so writing them
        // here as well would duplicate the TOC on the next parse.
        if (node.Placement != TocPlacement.Macro)
            return;

        BlockAttributesEmitter.Emit(node, ctx);
        ctx.Output.Append("toc::[]\n");
    }

    public static void EmitIndex(IndexNode node, EmitContext ctx)
    {
        // The entries are collected from the document's index terms on every parse and
        // render, so the macro alone round-trips; writing them would duplicate the source.
        BlockAttributesEmitter.Emit(node, ctx);
        ctx.Output.Append("index::[]\n");
    }

    public static void EmitBibliographyEntry(BibliographyEntryNode node, EmitContext ctx)
    {
        ctx.Output.Append("- [[[");
        ctx.Output.Append(node.RefId);
        if (!string.IsNullOrEmpty(node.Label))
        {
            ctx.Output.Append(',');
            ctx.Output.Append(node.Label);
        }
        ctx.Output.Append("]]]");

        if (!string.IsNullOrEmpty(node.Text))
        {
            ctx.Output.Append(' ');
            ctx.Output.Append(node.Text);
        }

        ctx.Output.Append('\n');
    }
}
