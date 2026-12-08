using System.Reflection;
using AdocNet.Ast;
using AdocNet.Emitter;

namespace AdocNet.Emitter.Tests;

/// <summary>
/// Guards the whole surface of <see cref="AsciidocEmitter.Emit(AstNode, EmitOptions?)"/>: every
/// concrete <see cref="AstNode"/> type in the AST assembly is constructed and emitted, and none
/// may produce an unhandled marker.
/// <para>
/// The type list comes from reflection rather than a hand-written list. A hand-written list is
/// what let <c>IndexTermNode</c>, <c>ListItemNode</c>, <c>DescriptionItemNode</c>,
/// <c>TableRowNode</c> and <c>TableCellNode</c> go unnoticed: the coverage tests only exercised
/// the shapes their author remembered. Adding a node type now fails here until the emitter
/// knows how to write it.
/// </para>
/// </summary>
[TestFixture]
public class EmitterNodeCompletenessTests
{
    private const string BlockSentinel = "[emitter: unhandled";
    private const string InlineSentinel = "<!emitter:unhandled:";

    private static readonly AsciidocEmitter Emitter = new();

    private static readonly Type[] NodeTypes = typeof(AstNode).Assembly
        .GetTypes()
        .Where(t => !t.IsAbstract && typeof(AstNode).IsAssignableFrom(t))
        .OrderBy(t => t.Name, StringComparer.Ordinal)
        .ToArray();

    [Test]
    public void The_node_type_set_is_discovered()
    {
        // Guards the reflection query itself: an empty or partial result would make the
        // completeness assertion below pass without testing anything.
        Assert.That(NodeTypes.Select(t => t.Name), Is.SupersetOf(new[]
        {
            nameof(ParagraphNode),
            nameof(TextInlineNode),
            nameof(IndexTermNode),
            nameof(ListItemNode),
            nameof(DescriptionItemNode),
            nameof(TableRowNode),
            nameof(TableCellNode),
        }));
    }

    [Test]
    public void No_concrete_AstNode_type_reaches_an_unhandled_marker()
    {
        var failures = new List<string>();

        foreach (var type in NodeTypes)
        {
            string emitted;
            try
            {
                emitted = Emitter.Emit(CreateNode(type));
            }
            catch (Exception ex)
            {
                failures.Add($"{type.Name} threw {ex.GetType().Name}: {ex.Message}");
                continue;
            }

            if (emitted.Contains(BlockSentinel, StringComparison.Ordinal) ||
                emitted.Contains(InlineSentinel, StringComparison.Ordinal))
            {
                failures.Add($"{type.Name} -> {emitted.Replace("\n", "\\n")}");
            }
        }

        Assert.That(failures, Is.Empty,
            "unhandled markers emitted for:" + Environment.NewLine +
            string.Join(Environment.NewLine, failures));
    }

    /// <summary>
    /// Builds a minimally valid instance: the constructor runs (so field initialisers apply),
    /// then every settable property gets a type-appropriate value. <c>required</c> members are a
    /// compile-time constraint only, which is why they have to be filled here.
    /// </summary>
    private static AstNode CreateNode(Type type)
    {
        var node = (AstNode)Activator.CreateInstance(type)!;

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanWrite) continue;
            var value = SampleValue(property.PropertyType);
            if (value is not null)
                property.SetValue(node, value);
        }

        // A TOC node whose placement is not Macro is carried by the :toc: attribute and
        // deliberately emits nothing, so exercise the source-authored form instead.
        return node is TocNode ? new TocNode { Placement = TocPlacement.Macro } : node;
    }

    private static object? SampleValue(Type type)
    {
        if (type == typeof(string)) return "sample";
        if (type == typeof(bool)) return true;
        if (type == typeof(int)) return 1;
        if (type == typeof(bool?) || type == typeof(int?)) return null;
        if (type.IsEnum) return Activator.CreateInstance(type);
        if (type == typeof(IReadOnlyList<InlineNode>))
            return new InlineNode[] { new TextInlineNode { Value = "sample" } };
        if (type == typeof(IReadOnlyList<string>)) return new[] { "sample" };
        if (type == typeof(IReadOnlyList<IReadOnlyList<InlineNode>>))
            return new InlineNode[][] { new InlineNode[] { new TextInlineNode { Value = "sample" } } };
        return null;
    }
}
