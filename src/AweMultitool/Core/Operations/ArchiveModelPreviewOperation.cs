// SPDX-License-Identifier: 0BSD
using System.Text.Json;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Prepares original archive shapes through the existing Models appearance builder and exact catalog reads.</summary>
internal sealed class ArchiveModelPreviewOperation : IExecutableOperation<ArchiveModelPreviewRequest, ModelPreviewPreparation>
{
    /// <summary>Reads the selected shape and required material/canvas occurrences on a worker without copying its container.</summary>
    /// <param name="request">The borrowed source, occurrence and existing collision-visibility policy.</param>
    /// <param name="cancellationToken">The caller's source and selection lifetime, checked throughout companion reads.</param>
    /// <returns>Owned Shared geometry, images and original metadata ready for explicit native capability admission.</returns>
    /// <exception cref="ArgumentException">The reference is foreign or does not identify a shape.</exception>
    /// <exception cref="NotSupportedException">A linked occurrence is ambiguous or exceeds existing preparation limits.</exception>
    /// <exception cref="InvalidDataException">A selected shape or companion is malformed.</exception>
    /// <exception cref="IOException">The catalog's source has changed or cannot be read.</exception>
    /// <exception cref="OperationCanceledException">Source replacement or preview cancellation stopped preparation.</exception>
    public Task<ModelPreviewPreparation> ExecuteAsync(ArchiveModelPreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Source);
        ArgumentNullException.ThrowIfNull(request.Reference);
        return Task.Run(() => Prepare(request, cancellationToken), cancellationToken);
    }

    /// <summary>Maps original descriptor instances to source references while keeping all reads under the caller's lease.</summary>
    /// <param name="request">The borrowed catalog and exact selected shape with the caller's visibility option.</param>
    /// <param name="token">The source and preview lifetime passed through every bounded parser.</param>
    /// <returns>A source-independent preparation retaining the original occurrence identity and parsed metadata.</returns>
    private static ModelPreviewPreparation Prepare(ArchiveModelPreviewRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var source = request.Source;
        var selected = source.GetEntry(request.Reference);
        if (selected.OmtEntry?.Type != OmtFile.ShapeType)
            throw new ArgumentException("The selected OMT occurrence is not a shape.", nameof(request));
        if (source.Catalog.Count > ModelDocument.MaximumNativeStates)
            throw new NotSupportedException("OMT presentation exceeds its 65,536 directory-entry admission limit.");

        var entries = new ArchiveEntry[source.Catalog.Count];
        var references = new Dictionary<ArchiveEntry, AssetReference>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < entries.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var record = source.Catalog[index];
            entries[index] = record.Descriptor;
            references.Add(record.Descriptor, record.Reference);
        }

        // The synchronous parser runs only on this worker. OmtAssetSource performs asynchronous
        // admission without a UI context; each returned range owns its handle and closes after parsing.
        using var borrowed = OmSceneSource.Borrow(source.Id, source.Length, entries,
            (entry, readToken) => source.OpenReadAsync(references[entry], readToken).AsTask().GetAwaiter().GetResult(), token);
        var scene = OmtModelAppearanceBuilder.BuildShape(borrowed, selected.Descriptor,
            selected.OmtEntry.Name, request.IncludeCollision, JsonSerializer.Serialize(request.Reference), token);
        token.ThrowIfCancellationRequested();
        return ModelPreviewPreparation.FromScene(scene, 0, token);
    }
}
