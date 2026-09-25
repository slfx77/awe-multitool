// SPDX-License-Identifier: 0BSD
using System.Globalization;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Adapts complete model catalogs to Shared's recursive export checks without opening payloads.</summary>
/// <remarks>
/// Use on the owning presentation thread. Shared owns inclusion rules, deduplication and immutable captures;
/// this adapter supplies source grouping and exact directory identities. Browser expansion and filtering never
/// replace membership. Callers retain input ownership and cancel this catalog when its scan generation retires.
/// </remarks>
internal sealed class ModelCheckSelection
{
    private readonly AssetSelectionCatalog<ModelCheckSource, ModelPreviewRequest> _catalog;

    /// <summary>Registers every scanned model, including children of containers that have never been expanded.</summary>
    /// <param name="sourceId">The stable identity of the caller-owned model source generation.</param>
    /// <param name="pathComparer">The source's equality policy for container and loose-file paths.</param>
    /// <param name="sources">Exact group handles and their complete scan-time model requests.</param>
    /// <param name="cancellationToken">Retires this catalog when the owning scan is replaced or closed.</param>
    /// <exception cref="ArgumentException">A group repeats, provenance is inconsistent, or an OMT ordinal is missing or conflicting.</exception>
    /// <exception cref="OperationCanceledException">The generation retires before registration finishes.</exception>
    internal ModelCheckSelection(string sourceId, StringComparer pathComparer,
        IReadOnlyList<ModelCheckSource> sources, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(pathComparer);
        ArgumentNullException.ThrowIfNull(sources);
        cancellationToken.ThrowIfCancellationRequested();
        var groups = sources.ToArray();
        var sourcePaths = new Dictionary<string, string>(pathComparer);
        var paths = new Dictionary<ModelCheckSource, string>(ReferenceEqualityComparer.Instance);
        foreach (var source in groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(source);
            ArgumentException.ThrowIfNullOrWhiteSpace(source.SourcePath);
            if (!sourcePaths.TryGetValue(source.SourcePath, out var path))
            {
                path = string.Create(CultureInfo.InvariantCulture, $"models/{sourcePaths.Count:D8}");
                sourcePaths.Add(source.SourcePath, path);
            }
            if (!paths.TryAdd(source, path))
                throw new ArgumentException("A model source handle cannot be registered twice.", nameof(sources));
        }

        var shapeIds = new Dictionary<(string Path, int Ordinal), int>();
        _catalog = new AssetSelectionCatalog<ModelCheckSource, ModelPreviewRequest>(sourceId, pathComparer,
            groups, source => paths[source],
            source => Register(sourceId, paths[source], source, pathComparer, shapeIds, cancellationToken),
            cancellationToken);
    }

    /// <summary>The deduplicated checked count, including models hidden by collapsed groups or filters.</summary>
    internal int SelectedCount => _catalog.SelectedCount;

    /// <summary>Tests exact handles, returning false for foreign, value-equal replacement or retired handles.</summary>
    /// <param name="source">The source handle carried by a browser event.</param>
    /// <param name="request">The original scan-time request handle.</param>
    /// <returns>Whether both handles belong to this unretired catalog.</returns>
    internal bool Contains(ModelCheckSource source, ModelPreviewRequest request) => _catalog.Contains(source, request);

    /// <summary>Reads one model occurrence's inclusion independently of its name and preview focus.</summary>
    /// <param name="source">The exact registered source handle.</param>
    /// <param name="request">The exact registered request handle.</param>
    /// <returns>Whether this occurrence is checked.</returns>
    /// <exception cref="ArgumentException">A handle is foreign.</exception>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal bool IsChecked(ModelCheckSource source, ModelPreviewRequest request) => _catalog.IsChecked(source, request);

    /// <summary>Aggregates the complete source membership without consulting its visible browser rows.</summary>
    /// <param name="source">The exact registered source handle.</param>
    /// <returns>True for all checked, false for none, or null for mixed checks.</returns>
    /// <exception cref="ArgumentException">The source handle is foreign.</exception>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal bool? GetState(ModelCheckSource source) => _catalog.GetState(source);

    /// <summary>Checks an entire source recursively, replacing individual exclusions for that source.</summary>
    /// <param name="source">The exact registered source handle.</param>
    /// <param name="isChecked">The recursive inclusion rule.</param>
    /// <exception cref="ArgumentException">The source handle is foreign.</exception>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal void SetChecked(ModelCheckSource source, bool isChecked) => _catalog.SetChecked(source, isChecked);

    /// <summary>Overrides one exact model occurrence without changing neighboring models or preview focus.</summary>
    /// <param name="source">The exact registered source handle.</param>
    /// <param name="request">The exact registered request handle.</param>
    /// <param name="isChecked">The occurrence inclusion rule.</param>
    /// <exception cref="ArgumentException">A handle is foreign.</exception>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal void SetChecked(ModelCheckSource source, ModelPreviewRequest request, bool isChecked) =>
        _catalog.SetChecked(source, request, isChecked);

    /// <summary>Checks a captured leaf projection after validating every handle, leaving hidden occurrences alone.</summary>
    /// <param name="items">Exact source/request handles, with repeated handles permitted.</param>
    /// <param name="isChecked">The inclusion rule applied only to those occurrences.</param>
    /// <exception cref="ArgumentException">A handle is invalid; no inclusion rule changes.</exception>
    /// <exception cref="OperationCanceledException">The generation retires before validation finishes.</exception>
    internal void SetChecked(IEnumerable<(ModelCheckSource Source, ModelPreviewRequest Request)> items, bool isChecked) =>
        _catalog.SetChecked(items, isChecked);

    /// <summary>Removes all source rules and exact exclusions without changing browser focus.</summary>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal void Clear() => _catalog.Clear();

    /// <summary>Captures every checked occurrence once, independently of later checks or presentation changes.</summary>
    /// <returns>An immutable request snapshot; export callers separately retain the input lifetime.</returns>
    /// <exception cref="OperationCanceledException">The source generation has retired.</exception>
    internal IReadOnlyList<ModelPreviewRequest> CaptureSelected() => _catalog.CaptureSelected();

    /// <summary>Validates reader provenance and assigns identities that exclude labels and preparation options.</summary>
    /// <param name="sourceId">The caller-owned generation identity.</param>
    /// <param name="path">The canonical synthetic group path shared by source-path aliases.</param>
    /// <param name="source">The source group whose scan-time requests are being registered.</param>
    /// <param name="pathComparer">The source path equality policy.</param>
    /// <param name="shapeIds">Expected chunk IDs already seen at canonical container/directory positions.</param>
    /// <param name="cancellationToken">Cancels registration before an incomplete catalog can be exposed.</param>
    /// <returns>Validated exact handle mappings consumed immediately by Shared's catalog constructor.</returns>
    /// <exception cref="ArgumentException">A request has foreign provenance or conflicts with a known directory occurrence.</exception>
    private static List<KeyValuePair<ModelPreviewRequest, AssetReference>> Register(string sourceId, string path,
        ModelCheckSource source, StringComparer pathComparer, Dictionary<(string Path, int Ordinal), int> shapeIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source.Items);
        var mappings = new List<KeyValuePair<ModelPreviewRequest, AssetReference>>(source.Items.Count);
        foreach (var request in source.Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(request);
            if (!Enum.IsDefined(request.Source) || !pathComparer.Equals(source.SourcePath, request.Path))
                throw new ArgumentException("The model request does not belong to the registered source.", nameof(source));

            string occurrence;
            if (request.Source == ModelSource.Shape)
            {
                if (request.OmtDirectoryOrdinal is not { } ordinal || ordinal < 0)
                    throw new ArgumentException("A checked OMT model requires its exact directory ordinal.", nameof(source));
                var key = (path, ordinal);
                if (!shapeIds.TryAdd(key, request.ChunkId) && shapeIds[key] != request.ChunkId)
                    throw new ArgumentException("Aliases of one OMT directory occurrence must agree on its chunk ID.", nameof(source));
                occurrence = string.Create(CultureInfo.InvariantCulture, $"shape:{ordinal}");
            }
            else
            {
                if (request.OmtDirectoryOrdinal is not null || request.ChunkId != -1)
                    throw new ArgumentException("A loose model cannot carry OMT directory provenance.", nameof(source));
                occurrence = string.Create(CultureInfo.InvariantCulture, $"loose:{(int)request.Source}");
            }
            mappings.Add(new KeyValuePair<ModelPreviewRequest, AssetReference>(request,
                new AssetReference(sourceId, path + "/model", occurrence)));
        }
        return mappings;
    }
}
