// SPDX-License-Identifier: 0BSD
using System.Text.Json;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.IO;
using Slfx77.Multitool.Media.Models.Import;

namespace AweMultitool.Core.Operations;

/// <summary>Prepares Files model artwork from exact borrowed source reads without materializing an isolated model file.</summary>
internal sealed class ArchiveModelThumbnailOperation : IExecutableOperation<ArchiveModelPreviewRequest, ModelThumbnailPreparation>
{
    private readonly ModelMemoryGate? _memoryGate;

    /// <summary>Reuses the existing model memory gate for explicit outfit preparation without changing source-default admission.</summary>
    /// <param name="memoryGate">Optional existing gate; null preserves platform observation for an explicit outfit.</param>
    internal ArchiveModelThumbnailOperation(ModelMemoryGate? memoryGate = null) => _memoryGate = memoryGate;

    /// <summary>Offers bounded model candidates; filenames are scheduling hints, never decoder admission.</summary>
    /// <param name="entry">The exact catalog occurrence being considered for visible artwork.</param>
    /// <returns>Whether the existing Files model or GLB reader should inspect this entry.</returns>
    internal static bool CanRequestThumbnail(ArchiveCatalogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.CanRead && entry.Length is > 0 and <= ArchiveCatalogEntry.MaximumEntryBytes &&
            entry.StoredLength is >= 0 and <= ArchiveCatalogEntry.MaximumEntryBytes &&
            (ArchiveAssetTypeHints.RequiresModelCompanions(entry) ||
             entry.OmtEntry is null && Path.GetExtension(entry.OriginalPath).Equals(".glb", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Runs existing model preparation and observes its actual primary and companion reads on one worker.</summary>
    /// <param name="request">Exact source occurrence and captured appearance choices; its lease and any explicit-outfit read lifetime remain caller-owned.</param>
    /// <param name="cancellationToken">Source and artwork lifetime, checked through reads and before publication.</param>
    /// <returns>Owned content with a verified idle, explicit timeline or rest pose and a bounded same-read fingerprint.</returns>
    /// <exception cref="IOException">The source changed length or cannot supply the retained occurrence.</exception>
    /// <exception cref="InvalidDataException">A model or its required companion is malformed or exceeds import limits.</exception>
    /// <exception cref="NotSupportedException">A source revision or required model interpretation is unsupported.</exception>
    /// <exception cref="OperationCanceledException">Source replacement or artwork retirement canceled preparation.</exception>
    public Task<ModelThumbnailPreparation> ExecuteAsync(ArchiveModelPreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(() => PrepareAsync(request, _memoryGate, cancellationToken), cancellationToken);
    }

    /// <summary>Serializes decoder access while retaining stream ownership only until existing preparation finishes.</summary>
    /// <param name="request">The retained source and exact requested occurrence.</param>
    /// <param name="memoryGate">Optional existing gate forwarded to the registered preview; null retains its default outfit admission.</param>
    /// <param name="token">The complete source and artwork lifetime.</param>
    /// <returns>Owned geometry and its same-read fingerprint after successful reader retirement; failures leave any unfinished handles on the request lifetime.</returns>
    private static async Task<ModelThumbnailPreparation> PrepareAsync(ArchiveModelPreviewRequest request,
        ModelMemoryGate? memoryGate, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var entry = request.Source.GetEntry(request.Reference);
        if (!entry.CanRead || entry.Length > ArchiveCatalogEntry.MaximumEntryBytes)
            throw new NotSupportedException("The model exceeds the 256 MiB Files preview input limit.");
        using var fingerprint = new SourceReadFingerprint(token);
        Func<AssetReference, Stream, Stream> observeRead =
            (reference, input) => Observe(fingerprint, request.Source, reference, input);
        var idle = await ArchiveModelIdleResolver.ResolveAsync(request, observeRead, token).ConfigureAwait(false);
        string? unavailableIdle = null;
        ModelIdleBinding? initialAppearance = null;

        ModelPreviewPreparation model;
        if (entry.OmtEntry is null && Path.GetExtension(entry.OriginalPath).Equals(".glb", StringComparison.OrdinalIgnoreCase))
            model = await PrepareGlbAsync(request, entry, fingerprint, token).ConfigureAwait(false);
        else if (idle is { } bfbb && Gr2ModelIdleBinding.OwnsInitialAppearance(bfbb))
        {
            var options = new Dictionary<string, string>(request.ReaderOptions, StringComparer.Ordinal);
            var automaticIdle = !options.ContainsKey(GrannyModelSourceOptions.OwnAnimationOption) &&
                !options.ContainsKey(GrannyModelSourceOptions.AnimationSourceOption) &&
                !options.ContainsKey(GrannyModelSourceOptions.AnimationOccurrenceOption);
            var automaticOutfit = bfbb.InitialOutfitPath is not null &&
                !options.ContainsKey(GrannyModelSourceOptions.BfbbOutfitSourceOption) &&
                !options.ContainsKey(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption);
            if (automaticIdle) options.Add(GrannyModelSourceOptions.AnimationSourceOption, "./" + bfbb.AnimationPath);
            if (automaticOutfit) options.Add(GrannyModelSourceOptions.BfbbOutfitSourceOption, "./" + bfbb.InitialOutfitPath);
            initialAppearance = automaticIdle || automaticOutfit ? bfbb : null;
            var selected = initialAppearance is null ? request : new ArchiveModelPreviewRequest(request.Source, request.Reference,
                request.IncludeCollision, options, request.OmtDirectoryOrdinal, request.ExpectedOmtDirectoryFingerprint,
                request.ReadLifetime, initialAppearance, automaticIdle);
            // The registered reader owns optional-idle fallback inside this one read. Required outfit failures escape.
            model = await ArchiveModelPreviewOperation.PrepareAsync(selected, token, observeRead, memoryGate).ConfigureAwait(false);
            idle = automaticIdle && model.SharedScene?.Animations.Count == 1 ? bfbb : null;
            if (automaticIdle && idle is null) unavailableIdle = bfbb.AnimationPath;
        }
        else
        {
            var selected = idle is null ? request : new ArchiveModelPreviewRequest(request.Source, request.Reference,
                request.IncludeCollision, GrannyConversionSelection.CaptureOptions(false, "./" + idle.AnimationPath, null),
                request.OmtDirectoryOrdinal, request.ExpectedOmtDirectoryFingerprint);
            try
            {
                model = await ArchiveModelPreviewOperation.PrepareAsync(selected, token, observeRead, memoryGate).ConfigureAwait(false);
                if (idle is not null)
                {
                    if (model.SharedScene is not { } actor || actor.Animations.Count != 1)
                        throw new InvalidDataException("A registered Granny idle must prepare one exact clip.");
                    if (ModelPortraitBinding.GetSourceKind(actor) == ModelSourceKind.Granny2 &&
                        !Gr2ModelIdleBinding.AdmitsPreparedModel(idle, actor, token))
                        throw new InvalidDataException("The model does not retain the measured Granny 2 actor identity for its initial idle.");
                }
            }
            catch (Exception failure) when (idle is not null && failure is IOException or InvalidDataException or
                UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                token.ThrowIfCancellationRequested();
                unavailableIdle = idle.AnimationPath;
                idle = null;
                model = await ArchiveModelPreviewOperation.PrepareAsync(request, token, observeRead, memoryGate).ConfigureAwait(false);
            }
        }
        token.ThrowIfCancellationRequested();
        var hash = fingerprint.Complete();
        return ModelThumbnailPreparation.Create(model, hash, idle, unavailableIdle,
            explicitAnimation: model.SharedScene?.Animations.Count > 0, isCharacter: initialAppearance is not null)
            with
        { InitialAppearanceBinding = initialAppearance };
    }

    /// <summary>Transfers each cursor to exact-read observation, using the captured occurrence extent for forward-only inputs.</summary>
    /// <param name="fingerprint">Serialized observation of all decoder input streams for this preparation.</param>
    /// <param name="catalog">Original retained metadata supplying each independently bounded decoder stream's extent.</param>
    /// <param name="reference">Exact original identity, including duplicate occurrence and resource language.</param>
    /// <param name="input">Caller-owned opened stream, transferred to the returned wrapper.</param>
    /// <returns>The owning observed stream, preserving the original source's seek capability.</returns>
    private static Stream Observe(SourceReadFingerprint fingerprint, AssetBrowserCatalog catalog, AssetReference reference, Stream input)
    {
        return fingerprint.ObserveReads(JsonSerializer.Serialize(reference, ArchiveModelIdentityContext.Default.AssetReference),
            input, catalog.GetEntry(reference).Length);
    }

    /// <summary>Reads one exact self-contained GLB once within the same Files and Shared import budgets as preview.</summary>
    /// <param name="request">The source owner and original selected reference.</param>
    /// <param name="entry">Captured original metadata, checked against the opened cursor before allocation.</param>
    /// <param name="fingerprint">Records the exact complete bytes supplied to the importer.</param>
    /// <param name="token">Cancels bounded read requests, hashing and scene import.</param>
    /// <returns>The unchanged GLB preparation, preserving native capability diagnostics and original identity.</returns>
    private static async Task<ModelPreviewPreparation> PrepareGlbAsync(ArchiveModelPreviewRequest request,
        ArchiveCatalogEntry entry, SourceReadFingerprint fingerprint, CancellationToken token)
    {
        if (request.IncludeCollision || request.ReaderOptions.Count != 0 ||
            request.OmtDirectoryOrdinal is not null || request.ExpectedOmtDirectoryFingerprint is not null)
            throw new ArgumentException("Self-contained GLB artwork does not accept OMT or Granny options.", nameof(request));
        var maximum = Math.Min(ArchiveCatalogEntry.MaximumEntryBytes, new SceneGlbImportLimits().MaximumInputBytes);
        if (entry.Length < 12 || entry.Length > maximum)
            throw new InvalidDataException("GLB preview exceeds its encoded byte limits.");
        await using var input = await request.Source.OpenReadAsync(entry.Reference, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (input.CanSeek && input.Length != entry.Length)
            throw new IOException("The model length changed after catalog enumeration.");
        var header = new byte[12];
        await input.ReadExactlyAsync(header, token).ConfigureAwait(false);
        GlbSourceRead.ValidateHeader(header, entry.Length, entry.OriginalPath);
        var bytes = new byte[checked((int)entry.Length)];
        header.CopyTo(bytes, 0);
        for (var offset = header.Length; offset < bytes.Length;)
        {
            var count = Math.Min(64 * 1024, bytes.Length - offset);
            await input.ReadExactlyAsync(bytes.AsMemory(offset, count), token).ConfigureAwait(false);
            offset += count;
        }
        if (await input.ReadAsync(header.AsMemory(0, 1), token).ConfigureAwait(false) != 0)
            throw new IOException("The model length changed while its original occurrence was read.");
        token.ThrowIfCancellationRequested();
        var identity = JsonSerializer.Serialize(entry.Reference, ArchiveModelIdentityContext.Default.AssetReference);
        fingerprint.Record(identity, bytes);
        var prepared = ModelPreviewPreparation.FromGlb(bytes, entry.Descriptor.Name, identity, token);
        token.ThrowIfCancellationRequested();
        return prepared;
    }
}
