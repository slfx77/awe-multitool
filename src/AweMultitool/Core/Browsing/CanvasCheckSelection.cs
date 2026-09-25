using System.Globalization;
using AweMultitool.Core.Formats.Canvas;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Adapts OMT and loose-image occurrences to Shared's recursive export checks.</summary>
/// <remarks>
/// Use on the owning presentation thread. The caller retains source ownership; this adapter supplies
/// provenance and exact identities. Shared owns selection rules, deduplication and immutable captures.
/// Prepared metadata replaces all handles because opening an OMT refreshes its live directory entries.
/// </remarks>
internal sealed class CanvasCheckSelection
{
    private readonly AssetSelectionCatalog<CanvasSource, CanvasRef> _catalog;
    private readonly Dictionary<string, string> _sourcePaths;
    private readonly Dictionary<CanvasSource, string> _paths = new(ReferenceEqualityComparer.Instance);

    /// <summary>Registers a source generation's scanned live image handles without opening or decoding payloads.</summary>
    /// <param name="snapshot">The borrowed window source generation.</param>
    /// <param name="sources">Exact container or loose-file group handles with their initial live entries.</param>
    /// <exception cref="ArgumentException">A group repeats or a live occurrence has foreign or recovered provenance.</exception>
    /// <exception cref="OperationCanceledException">The source has already retired.</exception>
    internal CanvasCheckSelection(BrowserSnapshot snapshot, IReadOnlyList<CanvasSource> sources)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(sources);
        Snapshot = snapshot;
        snapshot.CancellationToken.ThrowIfCancellationRequested();
        _sourcePaths = new Dictionary<string, string>(snapshot.Source.PathComparer);
        var containerPaths = new Dictionary<string, string>(snapshot.Source.PathComparer);
        foreach (var source in sources)
        {
            snapshot.CancellationToken.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(source);
            var containerIdentity = source.IsLooseFiles ? "loose:" : "container:" + source.Path;
            if (!containerPaths.TryGetValue(containerIdentity, out var path))
            {
                path = string.Create(CultureInfo.InvariantCulture, $"containers/{containerPaths.Count:D8}");
                containerPaths.Add(containerIdentity, path);
            }
            if (!_paths.TryAdd(source, path))
                throw new ArgumentException("An image source handle cannot be registered twice.", nameof(sources));
        }
        _catalog = new AssetSelectionCatalog<CanvasSource, CanvasRef>(snapshot, sources, SourcePath,
            source => Register(source, source.Live, false));
    }

    /// <summary>The borrowed source generation; export owners acquire their own leases.</summary>
    internal BrowserSnapshot Snapshot { get; }

    /// <summary>The deduplicated checked count, including registered images hidden by filters.</summary>
    internal int SelectedCount => _catalog.SelectedCount;

    /// <summary>Publishes the complete prepared live and recovered catalog while preserving occurrence rules.</summary>
    /// <param name="source">An exact source handle registered at construction.</param>
    /// <param name="items">The complete replacement; an empty list retires all current handles.</param>
    /// <exception cref="ArgumentException">The source is foreign or an occurrence has incompatible provenance; membership is unchanged.</exception>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal void SetItems(CanvasSource source, IReadOnlyList<CanvasRef> items)
    {
        Snapshot.CancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(items);
        _ = SourcePath(source);
        _catalog.ReplaceItems(source, Register(source, items, true));
    }

    /// <summary>Tests exact handle membership without accepting retired or record-equal replacement handles.</summary>
    /// <param name="source">The registered source handle.</param>
    /// <param name="reference">The current prepared or scanned image handle.</param>
    /// <returns>Whether the handles belong to the current unretired catalog.</returns>
    internal bool Contains(CanvasSource source, CanvasRef reference) => _catalog.Contains(source, reference);

    /// <summary>Reads one occurrence's inclusion independently of its label or preview focus.</summary>
    /// <param name="source">The exact registered source handle.</param>
    /// <param name="reference">The exact currently registered image handle.</param>
    /// <returns>Whether the occurrence is checked.</returns>
    /// <exception cref="ArgumentException">A handle is foreign or retired.</exception>
    internal bool IsChecked(CanvasSource source, CanvasRef reference) => _catalog.IsChecked(source, reference);

    /// <summary>Aggregates current images, or reports an empty source's rule for future discoveries.</summary>
    /// <param name="source">The exact registered source handle.</param>
    /// <returns>True for all checked, false for none, or null for mixed checks.</returns>
    /// <exception cref="ArgumentException">The source is not registered.</exception>
    internal bool? GetState(CanvasSource source) => _catalog.GetState(source);

    /// <summary>Checks a complete source, replacing descendant overrides and covering later recovered entries.</summary>
    /// <param name="source">The registered source handle.</param>
    /// <param name="isChecked">The recursive inclusion rule.</param>
    /// <exception cref="ArgumentException">The source is not registered.</exception>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal void SetChecked(CanvasSource source, bool isChecked) => _catalog.SetChecked(source, isChecked);

    /// <summary>Overrides one image occurrence without changing its source or neighboring images.</summary>
    /// <param name="source">The registered source handle.</param>
    /// <param name="reference">The exact current image handle.</param>
    /// <param name="isChecked">The occurrence inclusion rule.</param>
    /// <exception cref="ArgumentException">A handle is foreign or retired.</exception>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal void SetChecked(CanvasSource source, CanvasRef reference, bool isChecked) =>
        _catalog.SetChecked(source, reference, isChecked);

    /// <summary>Checks a captured projection atomically after validating all handles, leaving hidden images alone.</summary>
    /// <param name="items">The exact source and image handles in the projection.</param>
    /// <param name="isChecked">The occurrence inclusion rule.</param>
    /// <exception cref="ArgumentException">A handle is invalid; no inclusion rule changes.</exception>
    /// <exception cref="OperationCanceledException">The source has retired before validation finishes.</exception>
    internal void SetChecked(IEnumerable<(CanvasSource Source, CanvasRef Reference)> items, bool isChecked) =>
        _catalog.SetChecked(items, isChecked);

    /// <summary>Removes every group rule and exact override, including temporarily absent recovered images.</summary>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal void Clear() => _catalog.Clear();

    /// <summary>Captures registered checked occurrences once each, independently of subsequent discovery.</summary>
    /// <returns>An immutable snapshot; the job owner separately retains input ownership.</returns>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal IReadOnlyList<CanvasRef> CaptureSelected() => _catalog.CaptureSelected();

    /// <summary>Validates image provenance and builds stable identities before publishing new handle membership.</summary>
    /// <param name="source">The registered container or loose-file group.</param>
    /// <param name="items">The initial or prepared metadata handles.</param>
    /// <param name="allowRecovered">Whether the caller supplies prepared recovery results rather than scanned live entries.</param>
    /// <returns>Reference-keyed membership whose identity excludes display names and cached image facts.</returns>
    private Dictionary<CanvasRef, AssetReference> Register(CanvasSource source, IReadOnlyList<CanvasRef> items,
        bool allowRecovered)
    {
        var registered = new Dictionary<CanvasRef, AssetReference>(ReferenceEqualityComparer.Instance);
        foreach (var reference in items)
        {
            Snapshot.CancellationToken.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(reference);
            if (reference.Origin is not (CanvasOrigin.LiveChunk or CanvasOrigin.Recovered or CanvasOrigin.LooseFile) ||
                !allowRecovered && reference.Origin == CanvasOrigin.Recovered ||
                source.IsLooseFiles != (reference.Origin == CanvasOrigin.LooseFile) ||
                !source.IsLooseFiles && !Snapshot.Source.PathComparer.Equals(source.Path, reference.SourcePath))
                throw new ArgumentException("The image occurrence does not belong to the registered source.", nameof(items));

            if (!_sourcePaths.TryGetValue(reference.SourcePath, out var sourcePath))
            {
                sourcePath = reference.SourcePath;
                _sourcePaths.Add(sourcePath, sourcePath);
            }
            // Canonical source spelling follows source equality; the prefix keeps embedded delimiters unambiguous.
            var occurrence = string.Create(CultureInfo.InvariantCulture,
                $"{sourcePath.Length}:{sourcePath}|{(int)reference.Origin}|{reference.Offset}|{reference.Length}|{reference.ChunkId}");
            registered.TryAdd(reference, new AssetReference(Snapshot.Source.Id, _paths[source] + "/image", occurrence));
        }
        return registered;
    }

    /// <summary>Looks up the synthetic recursive path without accepting record-equal replacement source objects.</summary>
    /// <param name="source">The exact registered group handle.</param>
    /// <returns>The stable synthetic path shared by aliases of the same container.</returns>
    private string SourcePath(CanvasSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return _paths.TryGetValue(source, out var path) ? path :
            throw new ArgumentException("The image source is not registered in this catalog.", nameof(source));
    }
}
