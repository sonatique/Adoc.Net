using AdocNet.Ast;

namespace AdocNet.Emitter;

internal static class MediaBlockEmitter
{
    public static void EmitImage(BlockImageNode node, EmitContext ctx)
    {
        if (!string.IsNullOrEmpty(node.Title))
        {
            ctx.Output.Append('.');
            ctx.Output.Append(node.Title);
            ctx.Output.Append('\n');
        }
        BlockAttributesEmitter.Emit(node, ctx);

        ctx.Output.Append("image::");
        ctx.Output.Append(node.Target);
        ctx.Output.Append('[');
        InlineEmitter.EmitImageAttributes(node.Alt, node.Width, node.Height, ctx, ("link", node.Link), ("window", node.Window));
        ctx.Output.Append("]\n");
    }

    public static void EmitAudio(AudioNode node, EmitContext ctx)
        => EmitPlayer(node, "audio::" + node.Target, node.Title, "", null, null, node.Settings.Prepend(new("width", node.Width!)),
            [.. node.Options, node.Autoplay ? "autoplay" : "", node.Loop ? "loop" : "", node.Controls ? "" : "nocontrols"], ctx);

    public static void EmitVideo(VideoNode node, EmitContext ctx)
        => EmitPlayer(node, "video::" + node.Target, node.Title, node.Provider ?? node.Poster ?? "", node.Width, node.Height, node.Settings,
            [.. node.Options, node.Autoplay ? "autoplay" : "", node.Loop ? "loop" : "", node.Controls ? "" : "nocontrols"], ctx);

    private static void EmitPlayer(BlockNode node, string macro, string? title, string poster, string? width, string? height,
        IEnumerable<KeyValuePair<string, string>> settings, IEnumerable<string> options, EmitContext ctx)
    {
        if (!string.IsNullOrEmpty(title))
            ctx.Output.Append('.').Append(title).Append('\n');
        BlockAttributesEmitter.Emit(node, ctx);
        ctx.Output.Append(macro).Append('[');
        InlineEmitter.EmitImageAttributes(poster, width, height, ctx,
            [.. settings.Select(s => (s.Key, (string?)s.Value)), ("opts", string.Join(",", options.Where(o => o.Length > 0).Distinct()))]);
        ctx.Output.Append("]\n");
    }

    public static void EmitStem(StemBlockNode node, EmitContext ctx)
    {
        if (!string.IsNullOrEmpty(node.Title))
        {
            ctx.Output.Append('.');
            ctx.Output.Append(node.Title);
            ctx.Output.Append('\n');
        }
        BlockAttributesEmitter.Emit(node, ctx);
        // Use the [latexmath]/[asciimath] block-style attribute + a literal
        // delimiter so the parser re-recognises the block as a stem block.
        ctx.Output.Append('[');
        ctx.Output.Append(node.StemType);
        ctx.Output.Append("]\n");
        ctx.Output.Append("++++\n");
        ctx.Output.Append(node.Content);
        if (node.Content.Length == 0 || node.Content[^1] != '\n')
            ctx.Output.Append('\n');
        ctx.Output.Append("++++\n");
    }
}
