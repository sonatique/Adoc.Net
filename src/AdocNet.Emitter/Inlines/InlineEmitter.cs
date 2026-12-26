using AdocNet.Ast;

namespace AdocNet.Emitter;

/// <summary>
/// Dispatch for inline nodes. Each inline node is either:
/// <list type="bullet">
///   <item><description>copied verbatim via the source-anchored fast path
///     when its <see cref="AstNode.Source"/> is populated and an original
///     source is available; or</description></item>
///   <item><description>synthesised from its typed AST properties using the
///     per-type emitter functions in this file.</description></item>
/// </list>
/// </summary>
internal static class InlineEmitter
{
    public static void EmitAll(IReadOnlyList<InlineNode> nodes, EmitContext ctx)
    {
        foreach (var node in nodes)
            Emit(node, ctx);
    }

    public static void Emit(InlineNode node, EmitContext ctx)
    {
        if (ctx.TryEmitOriginal(node)) return;

        int start;
        switch (node)
        {
            case HardBreakInlineNode hardBreak:
                ctx.Output.Append(" +").Append(hardBreak.Value);
                break;

            case TextInlineNode text:
                ctx.Output.Append(ctx.InFootnote ? text.Value.Replace("\\]", "]").Replace("]", "\\]") : text.Value);
                break;

            case StrongInlineNode strong:
                EmitInlineIdRolePrefix(strong.Id, strong.Roles, ctx);
                ctx.Output.Append('*');
                EmitAll(strong.Children, ctx);
                ctx.Output.Append('*');
                break;

            case EmphasisInlineNode em:
                EmitInlineIdRolePrefix(em.Id, em.Roles, ctx);
                ctx.Output.Append('_');
                EmitAll(em.Children, ctx);
                ctx.Output.Append('_');
                break;

            case MonospaceInlineNode mono:
                EmitInlineIdRolePrefix(mono.Id, mono.Roles, ctx);
                ctx.Output.Append('`');
                EmitAll(mono.Children, ctx);
                ctx.Output.Append('`');
                break;

            case HighlightInlineNode hl:
                EmitInlineIdRolePrefix(hl.Id, hl.Roles, ctx);
                ctx.Output.Append('#');
                EmitAll(hl.Children, ctx);
                ctx.Output.Append('#');
                break;

            case SubscriptInlineNode sub:
                ctx.Output.Append('~');
                ctx.Output.Append(sub.Content);
                ctx.Output.Append('~');
                break;

            case SuperscriptInlineNode sup:
                ctx.Output.Append('^');
                ctx.Output.Append(sup.Content);
                ctx.Output.Append('^');
                break;

            case PassthroughInlineNode pass:
                EmitPassthrough(pass, ctx);
                break;

            case LinkInlineNode bareLink:
                ctx.Output.Append(bareLink.Url);
                break;

            case InlineLinkMacroNode link:
                ctx.Output.Append("link:");
                ctx.Output.Append(link.Url);
                ctx.Output.Append('[');
                start = ctx.Output.Length;
                EmitLinkMacroAttributes(link, ctx);
                CloseBracket(start, ctx);
                break;

            case InlineImageNode image:
                ctx.Output.Append("image:");
                ctx.Output.Append(image.Target);
                ctx.Output.Append('[');
                start = ctx.Output.Length;
                EmitInlineImageAttributes(image, ctx);
                CloseBracket(start, ctx);
                break;

            case InlineMacroNode macro:
                ctx.Output.Append(macro.Name);
                ctx.Output.Append(':');
                ctx.Output.Append(macro.Target);
                ctx.Output.Append('[');
                start = ctx.Output.Length;
                ctx.Output.Append(macro.Content);
                CloseBracket(start, ctx);
                break;

            case CrossReferenceInlineNode xref:
                ctx.Output.Append("<<");
                ctx.Output.Append(xref.Target);
                if (xref.Label is not null)
                {
                    ctx.Output.Append(',');
                    ctx.Output.Append(xref.Label);
                }
                ctx.Output.Append(">>");
                break;

            case InterDocumentXrefNode { IsSource: true } source when !source.Path.EndsWith(".adoc", StringComparison.Ordinal):
                // Only this form takes a file with another extension for AsciiDoc.
                ctx.Output.Append("<<").Append(source.Path).Append('#').Append(source.Id);
                if (source.Label is not null) ctx.Output.Append(',').Append(source.Label);
                ctx.Output.Append(">>");
                break;

            case InterDocumentXrefNode interXref:
                ctx.Output.Append("xref:");
                ctx.Output.Append(interXref.Path);
                if (interXref.Id is not null)
                {
                    ctx.Output.Append('#');
                    ctx.Output.Append(interXref.Id);
                }
                ctx.Output.Append('[');
                start = ctx.Output.Length;
                EmitLinkText(interXref.Label, ctx, ("window", interXref.Window), ("role", interXref.Role));
                CloseBracket(start, ctx);
                break;

            case FootnoteInlineNode footnote:
                ctx.Output.Append("footnote:");
                if (footnote.Id is not null)
                    ctx.Output.Append(footnote.Id);
                ctx.Output.Append('[');
                bool nested = ctx.InFootnote;
                ctx.InFootnote = true;
                if (footnote.Inlines.Count > 0)
                    EmitAll(footnote.Inlines, ctx);
                else if (footnote.Text is not null)
                    Emit(new TextInlineNode { Value = footnote.Text }, ctx);
                ctx.InFootnote = nested;
                ctx.Output.Append(']');
                break;

            case InlineAnchorNode anchor:
                ctx.Output.Append("[[");
                ctx.Output.Append(anchor.Id);
                if (anchor.Reftext is not null)
                {
                    ctx.Output.Append(',');
                    ctx.Output.Append(anchor.Reftext);
                }
                ctx.Output.Append("]]");
                break;

            case StemInlineNode stem:
                ctx.Output.Append(stem.StemType);
                ctx.Output.Append(":[");
                start = ctx.Output.Length;
                ctx.Output.Append(stem.Content);
                CloseBracket(start, ctx);
                break;

            case IndexTermNode indexTerm:
                EmitIndexTerm(indexTerm.Terms, "((", "))", ctx);
                break;

            case IndexTermHiddenNode hiddenIndexTerm:
                EmitIndexTerm(hiddenIndexTerm.Terms, "(((", ")))", ctx);
                break;

            default:
                // Unknown inline type: emit a sentinel that round-trip tests
                // will surface as a structural diff.
                ctx.Output.Append("<!emitter:unhandled:");
                ctx.Output.Append(node.Kind);
                ctx.Output.Append('>');
                break;
        }
    }

    private static void EmitIndexTerm(
        IReadOnlyList<string> terms, string open, string close, EmitContext ctx)
    {
        // The parser splits the bracketed text on commas and trims each term, so the
        // ", "-joined form re-parses to the same term list.
        ctx.Output.Append(open);
        ctx.Output.Append(string.Join(", ", terms));
        ctx.Output.Append(close);
    }

    /// <summary>Ends a macro whose text began at <paramref name="start"/>, with the brackets in it escaped.</summary>
    private static void CloseBracket(int start, EmitContext ctx)
    {
        ctx.Output.Replace("]", "\\]", start, ctx.Output.Length - start);
        ctx.Output.Append(']');
    }

    private static void EmitInlineIdRolePrefix(string? id, IReadOnlyList<string>? roles, EmitContext ctx)
    {
        bool hasId = !string.IsNullOrEmpty(id);
        bool hasRoles = roles is not null && roles.Count > 0;
        if (!hasId && !hasRoles) return;
        ctx.Output.Append('[');
        if (hasId)
        {
            ctx.Output.Append('#');
            ctx.Output.Append(id);
        }
        if (hasRoles)
        {
            foreach (var role in roles!)
            {
                ctx.Output.Append('.');
                ctx.Output.Append(role);
            }
        }
        ctx.Output.Append(']');
    }

    private static void EmitPassthrough(PassthroughInlineNode pass, EmitContext ctx)
    {
        // No substitutions → triple-plus preserves the content as-is regardless
        // of what's inside. With substitutions, pass:<subs>[content] is needed
        // to round-trip the substitution flags.
        if (pass.Substitutions == SubstitutionKind.None)
        {
            ctx.Output.Append("+++");
            ctx.Output.Append(pass.Content);
            ctx.Output.Append("+++");
        }
        else if (pass.Substitutions == SubstitutionKind.SpecialCharacters && !pass.Content.Contains('+'))
        {
            ctx.Output.Append("++").Append(pass.Content).Append("++");
        }
        else
        {
            ctx.Output.Append("pass:");
            ctx.Output.Append(SubstitutionKindToCsv(pass.Substitutions));
            ctx.Output.Append('[');
            ctx.Output.Append(pass.Content);
            ctx.Output.Append(']');
        }
    }

    private static void EmitLinkMacroAttributes(InlineLinkMacroNode link, EmitContext ctx)
    {
        EmitLinkText(link.IsBare ? null : link.Label, ctx, ("window", link.Window), ("role", link.Role), ("id", link.Id), ("title", link.Title),
            ("opts", link.Options is null ? null : string.Join(",", link.Options)));
    }

    /// <summary>The text of a link and its attributes, between the brackets of its macro.</summary>
    private static void EmitLinkText(string? label, EmitContext ctx, params (string Name, string? Value)[] attributes)
    {
        var entries = new List<string>();
        foreach (var (name, value) in attributes)
        {
            if (!string.IsNullOrEmpty(value))
                entries.Add(name + "=" + (value!.IndexOfAny(ListCharacters) >= 0 ? Quote(value) : value));
        }
        if (!string.IsNullOrEmpty(label))
        {
            // With an equals sign between them the brackets hold an attribute list: quotes keep the text whole.
            bool isList = entries.Count > 0 || label!.Contains('=');
            entries.Insert(0, isList && label!.IndexOfAny(ListCharacters) >= 0 ? Quote(label) : label!);
        }
        ctx.Output.Append(string.Join(", ", entries));
    }

    private static readonly char[] ListCharacters = [',', '=', '"', ' '];

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

    private static void EmitInlineImageAttributes(InlineImageNode image, EmitContext ctx) =>
        EmitImageAttributes(image.Alt, image.Width, image.Height, ctx,
            ("role", image.Role), ("title", image.Title), ("link", image.Link), ("window", image.Window));

    /// <summary>The positional attributes of an image, alt, width and height, then the named ones. A text that would not stay whole is quoted.</summary>
    internal static void EmitImageAttributes(string alt, string? width, string? height, EmitContext ctx, params (string Name, string? Value)[] named)
    {
        ctx.Output.Append(alt.IndexOfAny([',', '=']) >= 0 || alt.Length > 0 && alt[0] is '"' or '\'' ? Quote(alt) : alt);
        bool hasHeight = !string.IsNullOrEmpty(height);
        if (hasHeight || !string.IsNullOrEmpty(width))
        {
            ctx.Output.Append(',');
            ctx.Output.Append(width);
        }
        if (hasHeight)
        {
            ctx.Output.Append(',');
            ctx.Output.Append(height);
        }
        foreach (var (name, value) in named)
        {
            if (!string.IsNullOrEmpty(value))
                ctx.Output.Append(',').Append(name).Append('=').Append(value!.IndexOfAny(ListCharacters) >= 0 ? Quote(value) : value);
        }
    }

    private static string SubstitutionKindToCsv(SubstitutionKind kind)
    {
        // Asciidoctor accepts symbolic names for the substitution categories.
        // The mapping mirrors AdocNet.Parser/InlineParser.ParseSubstitutionNames
        // so that emitting then re-parsing yields the same flags.
        var parts = new List<string>();
        if (kind.HasFlag(SubstitutionKind.SpecialCharacters)) parts.Add("specialcharacters");
        if (kind.HasFlag(SubstitutionKind.Quotes)) parts.Add("quotes");
        if (kind.HasFlag(SubstitutionKind.Attributes)) parts.Add("attributes");
        if (kind.HasFlag(SubstitutionKind.Replacements)) parts.Add("replacements");
        if (kind.HasFlag(SubstitutionKind.Macros)) parts.Add("macros");
        if (kind.HasFlag(SubstitutionKind.PostReplacements)) parts.Add("post_replacements");
        return parts.Count == 0 ? "none" : string.Join(",", parts);
    }
}
