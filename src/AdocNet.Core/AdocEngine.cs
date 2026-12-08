using AdocNet.Ast;
using AdocNet.Caching;
using AdocNet.Editor;
using AdocNet.Extensions;

namespace AdocNet;

/// <summary>
/// High-level facade that combines parsing and rendering of AsciiDoc source text.
/// <para>
/// Implements <see cref="IDisposable"/>: an engine that registers extensions owns file watchers
/// and (on .NET 6+) collectible <c>AssemblyLoadContext</c>s, so dispose it (or use a <c>using</c>)
/// when done. <see cref="Shutdown"/> remains as an explicit alias.
/// </para>
/// </summary>
public sealed partial class AdocEngine : IDisposable
{
    /// <summary>
    /// The extension API version supported by this build.
    /// Extensions declare their required API version in the manifest <c>apiVersion</c> field.
    /// Compatible when: extension major == host major and extension minor &lt;= host minor.
    /// </summary>
    public const string ExtensionApiVersion = "1.0";

    private readonly List<IDocumentProcessor> _documentProcessors = new();
    private readonly List<IBlockProcessor> _blockProcessors = new();
    private readonly List<IInlineProcessor> _inlineProcessors = new();
    private readonly List<IOutputProcessor> _outputProcessors = new();
    private readonly List<IExtensionLifecycle> _lifecycleExtensions = new();
    private readonly Dictionary<object, int> _failureCounts = new();
    private readonly HashSet<object> _disabledProcessors = new();
#if NET6_0_OR_GREATER
    private readonly List<Extensions.ExtensionLoadContext> _loadContexts = new();
#endif
    private bool _frozen;
    /// <summary>Gets the renderer used to produce output.</summary>
    public IDocumentRenderer Renderer { get; init; }

    /// <summary>Gets the parser function that converts AsciiDoc source text into a document AST.</summary>
    public Func<string, DocumentNode> Parser { get; init; }

    /// <summary>
    /// Optional warning callback. Invoked when a processor throws an exception
    /// or a non-fatal issue occurs during processing.
    /// When null, warnings are silently discarded.
    /// </summary>
    public Action<string>? OnWarning { get; set; }

    /// <summary>
    /// Maximum consecutive failures before a processor is disabled for this engine's lifetime.
    /// Default: 3. Set to 0 to never disable processors (beta.8 behavior).
    /// </summary>
    public int MaxProcessorFailures { get; set; } = 3;

    /// <summary>
    /// Diagnostics emitted by extensions during the most recent <see cref="Convert"/> call.
    /// Empty if no extensions ran or no diagnostics were emitted.
    /// Cleared and repopulated on each <see cref="Convert"/> call.
    /// </summary>
    public IReadOnlyList<Diagnostic> LastExtensionDiagnostics { get; private set; } = Array.Empty<Diagnostic>();

    /// <summary>
    /// Initializes a new <see cref="AdocEngine"/> with the specified renderer and parser.
    /// </summary>
    /// <param name="renderer">The renderer used to produce output.</param>
    /// <param name="parser">A function that parses AsciiDoc source text into a <see cref="DocumentNode"/>.</param>
    public AdocEngine(IDocumentRenderer renderer, Func<string, DocumentNode> parser)
    {
        Renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        Parser = parser ?? throw new ArgumentNullException(nameof(parser));
    }

    /// <summary>
    /// Registers a document processor. Processors execute in registration order (FIFO).
    /// Must be called before the first <see cref="Convert"/> call.
    /// </summary>
    /// <param name="processor">The document processor to register.</param>
    /// <returns>This engine instance for fluent chaining.</returns>
    public AdocEngine RegisterDocumentProcessor(IDocumentProcessor processor)
    {
        ThrowIfFrozen();
        _documentProcessors.Add(processor ?? throw new ArgumentNullException(nameof(processor)));
        _allProcessorsDeterministic = null;
        ClearCacheInternal();
        return this;
    }

    /// <summary>
    /// Registers a block processor. Processors execute in registration order (FIFO).
    /// Must be called before the first <see cref="Convert"/> call.
    /// </summary>
    /// <param name="processor">The block processor to register.</param>
    /// <returns>This engine instance for fluent chaining.</returns>
    public AdocEngine RegisterBlockProcessor(IBlockProcessor processor)
    {
        ThrowIfFrozen();
        _blockProcessors.Add(processor ?? throw new ArgumentNullException(nameof(processor)));
        _allProcessorsDeterministic = null;
        ClearCacheInternal();
        return this;
    }

    /// <summary>
    /// Registers an inline processor. Processors execute in registration order (FIFO).
    /// Must be called before the first <see cref="Convert"/> call.
    /// </summary>
    /// <param name="processor">The inline processor to register.</param>
    /// <returns>This engine instance for fluent chaining.</returns>
    public AdocEngine RegisterInlineProcessor(IInlineProcessor processor)
    {
        ThrowIfFrozen();
        _inlineProcessors.Add(processor ?? throw new ArgumentNullException(nameof(processor)));
        _allProcessorsDeterministic = null;
        ClearCacheInternal();
        return this;
    }

    /// <summary>
    /// Registers an output processor. Processors execute in registration order (FIFO)
    /// after rendering completes. Must be called before the first <see cref="Convert"/> call.
    /// </summary>
    /// <param name="processor">The output processor to register.</param>
    /// <returns>This engine instance for fluent chaining.</returns>
    public AdocEngine RegisterOutputProcessor(IOutputProcessor processor)
    {
        ThrowIfFrozen();
        _outputProcessors.Add(processor ?? throw new ArgumentNullException(nameof(processor)));
        return this;
    }

    /// <summary>
    /// Loads extensions from a single assembly file. Discovers types implementing
    /// <see cref="IDocumentProcessor"/>, <see cref="IBlockProcessor"/>, or <see cref="IInlineProcessor"/>
    /// with parameterless constructors, instantiates them, and registers them.
    /// Must be called before the first <see cref="Convert"/> call.
    /// </summary>
    /// <param name="assemblyPath">Path to the extension assembly DLL.</param>
    /// <returns>This engine instance for fluent chaining.</returns>
    public AdocEngine LoadExtension(string assemblyPath)
    {
        ThrowIfFrozen();
#if NET6_0_OR_GREATER
        var (extensions, ctx) = ExtensionLoader.LoadAssemblyIsolated(assemblyPath, OnWarning);
        if (ctx is not null)
            _loadContexts.Add(ctx);
#else
        var extensions = ExtensionLoader.LoadAssembly(assemblyPath, OnWarning);
#endif
        RegisterExtensions(extensions);
        return this;
    }

    /// <summary>
    /// Loads extensions from all <c>*.dll</c> files in the specified directory.
    /// DLLs are loaded in alphabetical order by filename for deterministic behavior.
    /// Must be called before the first <see cref="Convert"/> call.
    /// </summary>
    /// <param name="directoryPath">Path to the directory containing extension DLLs.</param>
    /// <returns>This engine instance for fluent chaining.</returns>
    public AdocEngine LoadExtensions(string directoryPath)
    {
        ThrowIfFrozen();
#if NET6_0_OR_GREATER
        var (extensions, contexts) = ExtensionLoader.LoadDirectoryIsolated(directoryPath, OnWarning);
        _loadContexts.AddRange(contexts);
        StartWatching(directoryPath);
#else
        var extensions = ExtensionLoader.LoadDirectory(directoryPath, OnWarning);
#endif
        RegisterExtensions(extensions);
        return this;
    }

    /// <summary>
    /// Loads extensions from the default extension directory (<c>~/.adocnet/extensions/</c>).
    /// Each subdirectory must contain an <c>extension.json</c> manifest.
    /// Must be called before the first <see cref="Convert"/> call.
    /// </summary>
    /// <returns>This engine instance for fluent chaining.</returns>
    public AdocEngine LoadInstalledExtensions()
    {
        ThrowIfFrozen();
        var extensions = ExtensionDirectoryLoader.LoadInstalledExtensions(null, OnWarning);
        RegisterExtensions(extensions);
        return this;
    }

    /// <summary>
    /// Loads extensions from a custom extension directory.
    /// Each subdirectory must contain an <c>extension.json</c> manifest.
    /// Must be called before the first <see cref="Convert"/> call.
    /// </summary>
    /// <param name="extensionsRootDir">Path to the directory containing extension subdirectories.</param>
    /// <returns>This engine instance for fluent chaining.</returns>
    public AdocEngine LoadInstalledExtensions(string extensionsRootDir)
    {
        ThrowIfFrozen();
        var extensions = ExtensionDirectoryLoader.LoadInstalledExtensions(extensionsRootDir, OnWarning);
        RegisterExtensions(extensions);
        return this;
    }

    /// <summary>
    /// Parses the AsciiDoc <paramref name="input"/> and writes the rendered output to <paramref name="output"/>.
    /// </summary>
    /// <param name="input">The AsciiDoc source text.</param>
    /// <param name="output">The stream to write the rendered output to.</param>
    /// <param name="options">Optional render options. Uses <see cref="RenderOptions.Default"/> when null.</param>
    public void Convert(string input, Stream output, RenderOptions? options = null)
        => ConvertInternal(input, output, options, sourceFilePath: null);

    /// <summary>
    /// Shared conversion core. <paramref name="sourceFilePath"/> carries the file context that
    /// <see cref="ConvertFile"/> adds (the mtime-derived date attributes) and doubles as a render
    /// cache salt: the same text can render differently once the file's mtime changes, so a cache
    /// entry keyed on the text alone would serve a stale date.
    /// </summary>
    private void ConvertInternal(string input, Stream output, RenderOptions? options, string? sourceFilePath)
    {
        var opts = options ?? RenderOptions.Default;
        var cacheSalt = sourceFilePath is null ? null : BuildFileCacheSalt(sourceFilePath);

        if (!_enableCaching)
        {
            ConvertUncached(input, output, opts, sourceFilePath);
            return;
        }

        EnsureCaches();
        var inputHash = CacheKeyBuilder.ComputeInputHash(input);
        var useRenderCache = CanUseRenderCache();

        // Check render cache first (skips parse + extensions + render)
        if (useRenderCache)
        {
            var renderKey = CacheKeyBuilder.ComputeRenderKey(inputHash, Renderer.Format, opts, cacheSalt);
            if (_renderCache!.TryGet(renderKey, out var cachedBytes))
            {
                var finalCached = RunOutputProcessors(cachedBytes);
                output.Write(finalCached, 0, finalCached.Length);
                LastExtensionDiagnostics = Array.Empty<Diagnostic>();
                return;
            }

            // Check persistent cache (second tier)
            var persistent = GetPersistentCache();
            if (persistent is not null && persistent.TryLoad(renderKey, out var diskBytes))
            {
                _renderCache.Set(renderKey, diskBytes);
                var finalDisk = RunOutputProcessors(diskBytes);
                output.Write(finalDisk, 0, finalDisk.Length);
                LastExtensionDiagnostics = Array.Empty<Diagnostic>();
                return;
            }
        }

        // Parse cache: only safe when no extensions mutate the AST. Extensions mutate the document
        // in place, so a shared cached AST would be double-mutated on a cache hit and corrupted by
        // two threads mutating the same instance concurrently. When extensions are present we always
        // re-parse (the render cache still short-circuits repeated identical renders before this).
        var hasExtensions = _documentProcessors.Count > 0 ||
                            _blockProcessors.Count > 0 ||
                            _inlineProcessors.Count > 0;
        // A file context writes date attributes onto the document itself, so the parse cache
        // must not hand out a shared AST for a file conversion.
        var useParseCache = !hasExtensions && sourceFilePath is null;

        DocumentNode doc;
        if (useParseCache && _parseCache!.TryGet(inputHash, out var cachedDoc))
        {
            doc = cachedDoc;
        }
        else
        {
            doc = Parser(input);
            if (sourceFilePath is not null)
                FileDateAttributes.Apply(doc, sourceFilePath);
            if (useParseCache)
                _parseCache!.Set(inputHash, doc);
        }

        RunExtensions(doc, opts);

        // Render to buffer, optionally cache, run output processors, write
        using var buffer = new MemoryStream();
        Renderer.Render(doc, buffer, opts);

        // Nothing needs an exact-length array here, so write the buffer in place instead of
        // copying the whole document a second time.
        if (!useRenderCache && _outputProcessors.Count == 0 && buffer.TryGetBuffer(out var segment))
        {
            output.Write(segment.Array!, segment.Offset, segment.Count);
            return;
        }

        var bytes = buffer.ToArray();
        if (useRenderCache)
        {
            var rk = CacheKeyBuilder.ComputeRenderKey(inputHash, Renderer.Format, opts, cacheSalt);
            _renderCache!.Set(rk, bytes);
            GetPersistentCache()?.Save(rk, bytes);
        }
        var final = RunOutputProcessors(bytes);
        output.Write(final, 0, final.Length);
    }

    /// <summary>
    /// Reads an AsciiDoc file from disk, parses it, and writes the rendered output to <paramref name="output"/>.
    /// </summary>
    /// <remarks>
    /// File-context behaviour (Asciidoctor parity): when the source does not set <c>:docdate:</c>
    /// or <c>:revdate:</c>, the file's last-write timestamp is used to seed <c>:docdate:</c> /
    /// <c>:docyear:</c> so renderers (DocBook <c>&lt;date&gt;</c>, EPUB <c>dc:date</c>, HTML footer)
    /// emit a meaningful date. Honours <c>:reproducible:</c> to suppress the override for
    /// reproducible-build pipelines.
    /// </remarks>
    /// <param name="inputPath">The path to the AsciiDoc source file.</param>
    /// <param name="output">The stream to write the rendered output to.</param>
    /// <param name="options">Optional render options. Uses <see cref="RenderOptions.Default"/> when null.</param>
    public void ConvertFile(string inputPath, Stream output, RenderOptions? options = null)
    {
        // The date attributes are set on the parsed document (FileDateAttributes), not injected
        // into the text: injection shifted every diagnostic by the injected line count, defeated
        // :skip-front-matter: detection, and produced a different attribute set from
        // AdocParser.Parse with SourceFilePath.
        ConvertInternal(File.ReadAllText(inputPath), output, options, inputPath);
    }

    /// <summary>
    /// Render-cache salt for a file conversion: its identity plus last-write time.
    /// </summary>
    private static string BuildFileCacheSalt(string inputPath)
    {
        // A salt that cannot be built still has to be stable for identical input, and
        // ConvertFile has already read the file, so the path itself is a safe fallback.
        try
        {
            return $"{Path.GetFullPath(inputPath)}|{File.GetLastWriteTimeUtc(inputPath).Ticks}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return inputPath;
        }
    }

    /// <summary>
    /// Returns metadata for all installed extensions from the registry.
    /// Does not load or register any extensions — read-only query.
    /// </summary>
    /// <param name="extensionsDir">Custom registry directory, or null for default (~/.adocnet/).</param>
    /// <param name="onWarning">Optional callback for non-fatal warnings.</param>
    /// <returns>List of installed extension metadata, sorted by name.</returns>
    public static IReadOnlyList<ExtensionInfo> GetInstalledExtensions(
        string? extensionsDir = null,
        Action<string>? onWarning = null)
    {
        var registry = ExtensionRegistry.Load(extensionsDir, onWarning);
        return registry.GetAll();
    }

    /// <summary>
    /// Finds a specific installed extension by name from the registry.
    /// Does not load or register the extension — read-only query.
    /// </summary>
    /// <param name="name">Extension name to find.</param>
    /// <param name="extensionsDir">Custom registry directory, or null for default (~/.adocnet/).</param>
    /// <param name="onWarning">Optional callback for non-fatal warnings.</param>
    /// <returns>Extension info if found, null otherwise.</returns>
    public static ExtensionInfo? FindExtension(
        string name,
        string? extensionsDir = null,
        Action<string>? onWarning = null)
    {
        var registry = ExtensionRegistry.Load(extensionsDir, onWarning);
        return registry.Find(name);
    }

    /// <summary>
    /// Loads extensions from a single assembly file, returning structured results.
    /// Successfully loaded processors are still registered into the engine.
    /// Must be called before the first <see cref="Convert"/> call.
    /// </summary>
    /// <param name="assemblyPath">Path to the extension assembly DLL.</param>
    /// <returns>Structured load results for each extension found.</returns>
    public IReadOnlyList<ExtensionLoadResult> LoadExtensionSafe(string assemblyPath)
    {
        ThrowIfFrozen();
        var warnings = new List<string>();
#if NET6_0_OR_GREATER
        var (extensions, ctx) = ExtensionLoader.LoadAssemblyIsolated(assemblyPath, msg => warnings.Add(msg));
        if (ctx is not null)
            _loadContexts.Add(ctx);
#else
        var extensions = ExtensionLoader.LoadAssembly(assemblyPath, msg => warnings.Add(msg));
#endif
        var results = BuildLoadResults(assemblyPath, extensions, warnings);
        RegisterExtensions(extensions);
        return results;
    }

    /// <summary>
    /// Loads extensions from all DLLs in a directory, returning structured results.
    /// Successfully loaded processors are still registered into the engine.
    /// Must be called before the first <see cref="Convert"/> call.
    /// </summary>
    /// <param name="directoryPath">Path to the directory containing extension DLLs.</param>
    /// <returns>Structured load results for each extension found.</returns>
    public IReadOnlyList<ExtensionLoadResult> LoadExtensionsSafe(string directoryPath)
    {
        ThrowIfFrozen();
        var warnings = new List<string>();
#if NET6_0_OR_GREATER
        var (extensions, contexts) = ExtensionLoader.LoadDirectoryIsolated(directoryPath, msg => warnings.Add(msg));
        _loadContexts.AddRange(contexts);
#else
        var extensions = ExtensionLoader.LoadDirectory(directoryPath, msg => warnings.Add(msg));
#endif
        var results = BuildLoadResults(directoryPath, extensions, warnings);
        RegisterExtensions(extensions);
        return results;
    }

    private static List<ExtensionLoadResult> BuildLoadResults(
        string source, List<object> extensions, List<string> warnings)
    {
        var results = new List<ExtensionLoadResult>();

        if (extensions.Count > 0)
        {
            // Group processors by name (IExtension.Name or type assembly)
            var name = ResolveExtensionName(extensions, source);
            results.Add(new ExtensionLoadResult(name, ExtensionState.Loaded, null, extensions));
        }

        if (warnings.Count > 0 && extensions.Count == 0)
        {
            // All warnings, no processors — treat as a single failed load
            var name = Path.GetFileNameWithoutExtension(source);
            var reason = string.Join("; ", warnings);
            results.Add(new ExtensionLoadResult(name, ExtensionState.Failed, reason, null));
        }

        return results;
    }

    private static string ResolveExtensionName(List<object> extensions, string source)
    {
        foreach (var ext in extensions)
        {
            if (ext is IExtension meta && !string.IsNullOrWhiteSpace(meta.Name))
                return meta.Name;
        }
        return Path.GetFileNameWithoutExtension(source);
    }

    /// <summary>
    /// Parses a snapshot's text using the cache-assisted incremental approach.
    /// If caching is enabled and the text matches a cached parse, returns the cached result.
    /// Otherwise performs a full re-parse. Returns a new snapshot with the parse result populated.
    /// </summary>
    /// <param name="snapshot">The snapshot containing the text to parse.</param>
    /// <returns>A new snapshot with <see cref="DocumentSnapshot.Document"/> populated.</returns>
    public DocumentSnapshot ParseIncremental(DocumentSnapshot snapshot)
    {
        if (snapshot is null) throw new ArgumentNullException(nameof(snapshot));

        if (_enableCaching)
        {
            EnsureCaches();
            var inputHash = CacheKeyBuilder.ComputeInputHash(snapshot.Text);

            if (_parseCache!.TryGet(inputHash, out var cachedDoc))
                return new DocumentSnapshot(snapshot.Version, snapshot.Text, cachedDoc);

            var doc = Parser(snapshot.Text);
            _parseCache.Set(inputHash, doc);
            return new DocumentSnapshot(snapshot.Version, snapshot.Text, doc);
        }

        var parsed = Parser(snapshot.Text);
        return new DocumentSnapshot(snapshot.Version, snapshot.Text, parsed);
    }

    /// <summary>
    /// Performs an incremental HTML render by comparing two document snapshots,
    /// identifying changed sections, and splicing only the modified sections into
    /// the previous HTML output. Falls back to full render when incremental is not
    /// possible (no markers, metadata changed, sections added/removed).
    /// </summary>
    /// <param name="oldSnapshot">The previous document snapshot (must have Document populated).</param>
    /// <param name="newSnapshot">The new document snapshot (must have Document populated).</param>
    /// <param name="previousHtml">The HTML from the previous render (with section markers).</param>
    /// <param name="options">Render options. Should have EnableIncrementalMarkers = true.</param>
    /// <returns>Updated HTML string.</returns>
    public string ConvertIncrementalHtml(
        DocumentSnapshot oldSnapshot,
        DocumentSnapshot newSnapshot,
        string previousHtml,
        RenderOptions? options = null)
    {
        if (oldSnapshot is null) throw new ArgumentNullException(nameof(oldSnapshot));
        if (newSnapshot is null) throw new ArgumentNullException(nameof(newSnapshot));
        if (oldSnapshot.Document is null) throw new ArgumentException("Old snapshot must have a parsed document.", nameof(oldSnapshot));
        if (newSnapshot.Document is null) throw new ArgumentException("New snapshot must have a parsed document.", nameof(newSnapshot));

        var incremental = new IncrementalHtmlRenderer(Renderer, Parser);
        return incremental.Render(oldSnapshot.Document, newSnapshot.Document, previousHtml, options);
    }

    private void RunExtensions(DocumentNode doc, RenderOptions opts)
    {
        if (_documentProcessors.Count > 0 || _blockProcessors.Count > 0 || _inlineProcessors.Count > 0)
        {
            // Serialize extension execution under the same lock that guards hot-reload, so the
            // freeze/sort, the shared _failureCounts/_disabledProcessors tracking, and the
            // processor lists are not raced by a concurrent Convert or a reload swapping them out.
            lock (_reloadLock)
            {
                if (!_frozen)
                {
                    _frozen = true;
                    SortByPriority(_documentProcessors);
                    SortByPriority(_blockProcessors);
                    SortByPriority(_inlineProcessors);
                }
                var context = new RenderContext(doc, opts);
                ProcessingPipeline.Run(doc, context, _documentProcessors, _blockProcessors, _inlineProcessors,
                    OnWarning, _failureCounts, _disabledProcessors, MaxProcessorFailures);
                LastExtensionDiagnostics = context.Diagnostics;
            }
        }
        else
        {
            LastExtensionDiagnostics = Array.Empty<Diagnostic>();
        }
    }

    /// <summary>
    /// Calls <see cref="IExtensionLifecycle.Dispose"/> on all loaded extensions that
    /// implement the lifecycle interface. Call when the engine is no longer needed.
    /// </summary>
    public void Shutdown()
    {
        foreach (var lifecycle in _lifecycleExtensions)
        {
            try
            {
                lifecycle.Dispose();
            }
            catch (Exception ex)
            {
                OnWarning?.Invoke($"Extension lifecycle Dispose failed: {ex.Message}");
            }
        }

#if NET6_0_OR_GREATER
        StopAllWatchers();
        UnloadAllExtensionContexts();
#endif
    }

    private bool _disposed;

    /// <summary>
    /// Releases resources owned by the engine (extension lifecycles, file watchers, and
    /// collectible assembly load contexts) by calling <see cref="Shutdown"/>. Idempotent.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Shutdown();
    }

#if NET6_0_OR_GREATER
    /// <summary>
    /// Unloads all extension AssemblyLoadContexts. Called during Shutdown and hot-reload.
    /// </summary>
    internal void UnloadAllExtensionContexts()
    {
        foreach (var ctx in _loadContexts)
        {
            try
            {
                ctx.Unload();
            }
            catch (Exception ex)
            {
                OnWarning?.Invoke($"Failed to unload extension context: {ex.Message}");
            }
        }
        _loadContexts.Clear();
    }
#endif

    private void RegisterExtensions(List<object> extensions)
    {
        foreach (var instance in extensions)
        {
            if (instance is IDocumentProcessor dp)
                _documentProcessors.Add(dp);
            if (instance is IBlockProcessor bp)
                _blockProcessors.Add(bp);
            if (instance is IInlineProcessor ip)
                _inlineProcessors.Add(ip);
            if (instance is IOutputProcessor op)
                _outputProcessors.Add(op);

            if (instance is IExtensionLifecycle lifecycle)
            {
                try
                {
                    lifecycle.Initialize();
                    _lifecycleExtensions.Add(lifecycle);
                }
                catch (Exception ex)
                {
                    OnWarning?.Invoke($"Extension lifecycle Initialize failed: {ex.Message}");
                }
            }
        }
    }

    private static void SortByPriority<T>(List<T> processors) where T : class
    {
        if (processors.Count <= 1)
            return;

        // Stable sort: OrderBy priority, ThenBy registration index (preserves FIFO for same priority)
        var sorted = processors
            .Select((p, i) => (processor: p, index: i))
            .OrderBy(x => x.processor is IExtensionPriority ep ? ep.Priority : 1000)
            .ThenBy(x => x.index)
            .Select(x => x.processor)
            .ToList();

        processors.Clear();
        processors.AddRange(sorted);
    }

    private void ThrowIfFrozen()
    {
        if (_frozen)
            throw new InvalidOperationException("Cannot register processors after the first Convert() call.");
    }
}
