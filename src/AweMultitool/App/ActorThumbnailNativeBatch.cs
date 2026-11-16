// SPDX-License-Identifier: 0BSD
using AweMultitool.CLI;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool;

/// <summary>Owns one installed source and the existing offscreen gallery producer for a serial CLI batch.</summary>
internal static class ActorThumbnailNativeBatch
{
    /// <summary>Discovers Granny models in the explicit install and captures only supported authored actor portraits.</summary>
    internal static async Task<int> RunAsync(string install, string output, int size, string? filter, int limit,
        bool force, CancellationToken token)
    {
        var source = new FolderAssetSource(install);
        var owner = new MediaInputOwner(source);
        Exception? executionFailure = null;
        try
        {
            var catalog = await AssetBrowserCatalog.CreateFolderAsync(source, token).ConfigureAwait(false);
            var candidates = catalog.Catalog.Where(entry =>
                Path.GetExtension(entry.OriginalPath).ToLowerInvariant() is ".grn" or ".gr2")
                .Where(entry => string.IsNullOrEmpty(filter) || entry.OriginalPath.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .OrderBy(entry => entry.OriginalPath, StringComparer.Ordinal).Take(limit)
                .Select(entry => entry.Reference).ToArray();
            var discovery = await ModelArchiveSource.OpenAsync(catalog, candidates, null, token).ConfigureAwait(false);
            owner = new MediaInputOwner(discovery, source);
            var producer = new ArchiveModelThumbnailSource(catalog, new ApplicationThumbnailCache("AweMultitool"), null);
            owner = new MediaInputOwner(producer, discovery, source);
            var entries = catalog.Catalog.ToDictionary(entry => entry.OriginalPath, StringComparer.Ordinal);
            return await ActorThumbnailBatch.RunAsync(discovery.Inputs.Select(item => item.RelativePath), output,
                size, filter, limit, force, async (identity, path, pixels, overwrite, cancellationToken) =>
                {
                    var (content, cacheHit) = await producer.ProduceWithCacheResultAsync(entries[identity].Reference, pixels,
                        requireActor: true, token: cancellationToken).ConfigureAwait(false);
                    if (content.Image is null) throw new NotSupportedException("This source has no supported native actor portrait.");
                    await PngExporter.SavePngAsync(content.Image, path, overwrite, cancellationToken).ConfigureAwait(false);
                    return cacheHit;
                }, Console.Out, token, source.Id).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            executionFailure = failure;
            throw;
        }
        finally
        {
            try { await owner.DisposeAsync().ConfigureAwait(false); }
            catch (Exception failure)
            {
                throw new ModelSourceRetirementException("Actor thumbnail resources could not be retired.", owner, failure,
                    executionFailure);
            }
        }
    }
}
