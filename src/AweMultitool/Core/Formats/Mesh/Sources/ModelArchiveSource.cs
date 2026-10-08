// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Owns bounded model-discovery projections over a borrowed folder, archive or disc catalog.</summary>
/// <remarks>The caller retains its original browser lease through execution and returned-resource retirement.
/// This owner never disposes the original source, changes its selection or retains discovery staging files.</remarks>
internal sealed class ModelArchiveSource : IAsyncDisposable
{
    private readonly ArchiveModelAssetSource _projection;
    private readonly CheckedModelConversionSource _source;
    private readonly OmtContainerModelSource? _omtContainer;
    private readonly CheckedModelConversionSource? _omtShapes;

    /// <summary>Creates borrowed metadata projections, retaining original archive occurrences for every read.</summary>
    private ModelArchiveSource(AssetBrowserCatalog catalog, CancellationToken cancellationToken)
    {
        _projection = new ArchiveModelAssetSource(catalog, cancellationToken);
        _source = new CheckedModelConversionSource(_projection, allowOriginalOccurrences: true);
        if (catalog.Source is OmtAssetSource omt)
        {
            _omtContainer = new OmtContainerModelSource(omt);
            _omtShapes = new CheckedModelConversionSource(_omtContainer);
        }
    }

    /// <summary>The completed immutable input snapshot; exact occurrences remain independent of output names.</summary>
    internal IReadOnlyList<ModelInputItem> Inputs { get; private set; } = Array.Empty<ModelInputItem>();

    /// <summary>Captures a complete catalog or exact checked subset before any writer reserves output paths.</summary>
    /// <param name="catalog">The source catalog retained by the caller's existing browser lease.</param>
    /// <param name="selection">Exact original references, or null for whole-catalog discovery; overlaps are deduplicated.</param>
    /// <param name="readerOptions">Bounded Granny-only options, copied before the first asynchronous read.</param>
    /// <param name="cancellationToken">Cancels source admission, probing, per-record staging and snapshot construction.</param>
    /// <returns>An owner of projections only, with no publication or persistent payload copies.</returns>
    /// <exception cref="ArgumentException">Selection identities are foreign, options are invalid or metadata budgets are exceeded.</exception>
    /// <remarks>Confirmed nonmodels never reserve destinations. Unsupported model formats and per-record read
    /// failures remain execution inputs. Checked records retain explicit failure policy. OMT shapes borrow the
    /// full original container so materials, textures and directory identity remain available to their reader.</remarks>
    internal static async ValueTask<ModelArchiveSource> OpenAsync(AssetBrowserCatalog catalog,
        IReadOnlyList<AssetReference>? selection, IReadOnlyDictionary<string, string>? readerOptions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        cancellationToken.ThrowIfCancellationRequested();
        var discovery = new ModelInputDiscovery(ModelInputDiscovery.CaptureOptions(readerOptions));
        var entries = CaptureSelection(catalog, selection, cancellationToken);
        var owner = new ModelArchiveSource(catalog, cancellationToken);
        try
        {
            foreach (var original in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (owner._omtContainer is not null && original.OmtEntry is { Type: OmtFile.ShapeType } shape)
                {
                    var complete = owner._omtContainer.Entry with
                    {
                        Provenance = original.Reference + " | " + original.OriginalPath
                    };
                    var item = new ModelSourceItem(owner._omtShapes!, complete);
                    var mapping = ModelInputItem.ContainerEntry(item, catalog.SourcePath, original.ExportPath,
                            explicitlyNamed: selection is not null)
                        .WithOutputRelativePath(AssetPath.Normalize(Path.Combine(
                            Path.GetFileNameWithoutExtension(catalog.SourcePath), original.ExportPath + ".omt")));
                    discovery.AddShape(mapping, owner._omtShapes!, shape.Ordinal);
                    continue;
                }
                var primary = owner._projection.GetConversionItem(original.Reference);
                var projected = new ModelSourceItem(owner._source, primary.Entry);
                var input = catalog.IsFolder
                    ? ModelInputItem.DirectoryFile(projected, catalog.SourcePath, original.OriginalPath, selection is not null)
                    : ModelInputItem.ContainerEntry(projected, catalog.SourcePath, original.ExportPath, selection is not null);
                await discovery.CaptureAsync(input, owner._source, cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            owner.Inputs = discovery.Complete();
            return owner;
        }
        catch
        {
            await owner.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Validates and copies every explicit identity before reading payloads or yielding to the caller.</summary>
    private static IReadOnlyList<ArchiveCatalogEntry> CaptureSelection(AssetBrowserCatalog catalog,
        IReadOnlyList<AssetReference>? selection, CancellationToken cancellationToken)
    {
        if (selection is null) return catalog.Catalog;
        if (selection.Count > ModelOutputRequest.MaximumItems)
            throw new ArgumentException("The selected model records exceed the item budget.", nameof(selection));
        var seen = new HashSet<AssetReference>();
        var result = new List<ArchiveCatalogEntry>();
        foreach (var reference in selection)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var original = catalog.GetEntry(reference);
            if (seen.Add(original.Reference)) result.Add(original);
        }
        return result.AsReadOnly();
    }

    /// <summary>Closes all projection admissions after dependent work drains, leaving the original source caller-owned.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_omtShapes is not null) await _omtShapes.DisposeAsync().ConfigureAwait(false);
        if (_omtContainer is not null) await _omtContainer.DisposeAsync().ConfigureAwait(false);
        await _source.DisposeAsync().ConfigureAwait(false);
        await _projection.DisposeAsync().ConfigureAwait(false);
    }
}
