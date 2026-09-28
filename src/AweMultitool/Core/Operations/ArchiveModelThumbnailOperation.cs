// SPDX-License-Identifier: 0BSD
using System.Text.Json;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.IO;
using Slfx77.Multitool.Media.Models.Import;

namespace AweMultitool.Core.Operations;

/// <summary>Prepares Files model artwork from exact borrowed source reads without materializing an isolated model file.</summary>
internal sealed class ArchiveModelThumbnailOperation : IExecutableOperation<ArchiveModelPreviewRequest, ModelThumbnailPreparation>
{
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
    /// <param name="request">Exact source occurrence and existing Files appearance choices; its lease remains caller-owned.</param>
    /// <param name="cancellationToken">Source and artwork lifetime, checked through reads and before publication.</param>
    /// <returns>Owned model content, its retained timeline or first authored clip at zero or rest pose, and a bounded same-read fingerprint.</returns>
    /// <exception cref="IOException">The source changed length or cannot supply the retained occurrence.</exception>
    /// <exception cref="InvalidDataException">A model or its required companion is malformed or exceeds import limits.</exception>
    /// <exception cref="NotSupportedException">A source revision or required model interpretation is unsupported.</exception>
    /// <exception cref="OperationCanceledException">Source replacement or artwork retirement canceled preparation.</exception>
    public Task<ModelThumbnailPreparation> ExecuteAsync(ArchiveModelPreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => PrepareAsync(request, cancellationToken), cancellationToken);
    }

    /// <summary>Serializes decoder access while retaining stream ownership only until existing preparation finishes.</summary>
    /// <param name="request">The retained source and exact requested occurrence.</param>
    /// <param name="token">The complete source and artwork lifetime.</param>
    /// <returns>Prepared pixels/geometry and a fingerprint of the same consumed bytes, with no retained source cursors.</returns>
    private static async Task<ModelThumbnailPreparation> PrepareAsync(ArchiveModelPreviewRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var entry = request.Source.GetEntry(request.Reference);
        if (!entry.CanRead || entry.Length > ArchiveCatalogEntry.MaximumEntryBytes)
            throw new NotSupportedException("The model exceeds the 256 MiB Files preview input limit.");
        using var fingerprint = new SourceReadFingerprint(token);
        var canPersist = true;

        ModelPreviewPreparation model;
        if (entry.OmtEntry is null && Path.GetExtension(entry.OriginalPath).Equals(".glb", StringComparison.OrdinalIgnoreCase))
            model = await PrepareGlbAsync(request, entry, fingerprint, token).ConfigureAwait(false);
        else
            model = await ArchiveModelPreviewOperation.PrepareAsync(request, token,
                (reference, input) => Observe(fingerprint, ref canPersist, reference, input)).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var hash = fingerprint.Complete();
        return ModelThumbnailPreparation.Create(model, canPersist ? hash : null, null, null,
            explicitAnimation: model.SharedScene?.Animations.Count > 0);
    }

    /// <summary>Transfers each seekable cursor to the same-read observer; forward-only decoding remains usable without persistence.</summary>
    /// <param name="fingerprint">Serialized observation of all decoder input streams for this preparation.</param>
    /// <param name="canPersist">Cleared when an input cannot support exact stream-read observation.</param>
    /// <param name="reference">Exact original identity, including duplicate occurrence and resource language.</param>
    /// <param name="input">Caller-owned opened stream, transferred to the returned wrapper.</param>
    /// <returns>The owning observed stream, or the unchanged forward-only cursor.</returns>
    private static Stream Observe(SourceReadFingerprint fingerprint, ref bool canPersist, AssetReference reference, Stream input)
    {
        if (!input.CanSeek) { canPersist = false; return input; }
        return fingerprint.ObserveReads(JsonSerializer.Serialize(reference), input);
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
        if (request.IncludeCollision || request.ReaderOptions.Count != 0)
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
        var identity = JsonSerializer.Serialize(entry.Reference);
        fingerprint.Record(identity, bytes);
        var prepared = ModelPreviewPreparation.FromGlb(bytes, entry.Descriptor.Name, identity, token);
        token.ThrowIfCancellationRequested();
        return prepared;
    }
}
