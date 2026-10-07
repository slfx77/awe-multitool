// SPDX-License-Identifier: 0BSD
using System.Text.Json;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Prepares models through existing application readers and appearance builders over exact catalog reads.</summary>
internal sealed class ArchiveModelPreviewOperation : IExecutableOperation<ArchiveModelPreviewRequest, ModelPreviewPreparation>
{
    /// <summary>Reads the selected model and required companions on a worker without extracting the containing folder or archive.</summary>
    /// <param name="request">The borrowed source, exact occurrence and applicable model options.</param>
    /// <param name="cancellationToken">The caller's source and selection lifetime, checked throughout companion reads.</param>
    /// <returns>Owned Shared geometry, images and original metadata ready for explicit native capability admission.</returns>
    /// <exception cref="ArgumentException">The reference is foreign or options do not apply to the identified format.</exception>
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
        return Task.Run(() => PrepareAsync(request, cancellationToken), cancellationToken);
    }

    /// <summary>Probes the exact selected bytes and keeps all companion resolution inside one borrowed catalog projection.</summary>
    /// <param name="request">Captured original identity and format choices.</param>
    /// <param name="token">The caller's source and selected-preview lifetime.</param>
    /// <param name="observeRead">Optional stream ownership wrapper recording the exact primary and companion reads.</param>
    /// <returns>Owned scene preparation with original record identity and explicit source interpretation diagnostics.</returns>
    internal static async Task<ModelPreviewPreparation> PrepareAsync(ArchiveModelPreviewRequest request, CancellationToken token,
        Func<AssetReference, Stream, Stream>? observeRead = null)
    {
        token.ThrowIfCancellationRequested();
        var selected = request.Source.GetEntry(request.Reference);
        if (request.Source.Source is OmtAssetSource omt)
        {
            if (request.ReaderOptions.Count != 0)
                throw new ArgumentException("OMT shape previews do not accept external model reader options.", nameof(request));
            return PrepareOmt(request, omt, observeRead, token);
        }
        if (request.IncludeCollision)
            throw new ArgumentException("Collision selection applies only to OMT shape previews.", nameof(request));
        if (!selected.CanRead || selected.Length > ArchiveCatalogEntry.MaximumEntryBytes)
            throw new NotSupportedException("The model exceeds the 256 MiB Files preview input limit.");
        await using var source = new ArchiveModelAssetSource(request.Source, token, observeRead);
        var item = source.GetItem(request.Reference);
        var candidate = await ModelSourceCandidate.CreateAsync(item, token).ConfigureAwait(false);
        var selection = ModelWorkflow.CreateReaders().Probe(candidate, token);
        if (selection.Reader is not { } reader)
            throw new NotSupportedException(selection.Kind == ModelSourceSelectionKind.Unsupported
                ? selection.Matches[0].Result.Reason ?? "This model revision is unsupported."
                : "The selected bytes do not identify one supported ASE or Granny model.");

        ModelDocument scene;
        if (reader is AseModelSourceReader)
        {
            if (request.ReaderOptions.Count != 0)
                throw new ArgumentException("ASE preview does not accept Granny animation options.", nameof(request));
            scene = await AseModelSourceAppearance.PrepareAsync(item, token).ConfigureAwait(false);
        }
        else if (reader is GrnModelSourceReader or Gr2ModelSourceReader)
        {
            await using var cache = new AseModelReadCache();
            await using var input = await item.OpenReadAsync(token).ConfigureAwait(false);
            var context = new ModelReadContext(item, input, cache, appOptions: request.ReaderOptions,
                purpose: ModelReadPurpose.Preview);
            scene = reader.Read(item, context, token).Document;
        }
        else throw new NotSupportedException("Open OMT containers as sources to select an exact shape occurrence.");
        token.ThrowIfCancellationRequested();
        var diagnostics = scene.Diagnostics.AsEnumerable();
        if (source.ExcludedPathCount > 0)
            diagnostics = diagnostics.Append(new SceneDiagnostic("awt.archive.unsafe-companion-paths", DocumentText.Raw(
                $"{source.ExcludedPathCount} authored paths cannot be resolved inside the retained source and were excluded from companion lookup.")));
        var identified = new ModelDocument(scene.SourceFormat, scene.Name, scene.Scenes, scene.Nodes, scene.Meshes,
            scene.Materials, scene.Images, scene.Samplers, scene.Animations, scene.DefaultSceneIndex,
            JsonSerializer.Serialize(request.Reference, ArchiveModelIdentityContext.Default.AssetReference),
            scene.ExtrasJson, scene.Skins, diagnostics, scene.Units,
            scene.SourceBasis, scene.NativeStates, scene.LayerSets, scene.Palettes, scene.Cameras)
        { SourceProvenance = scene.SourceProvenance, ReflectedFaces = scene.ReflectedFaces };
        var frames = 0;
        foreach (var animation in identified.Animations)
        {
            token.ThrowIfCancellationRequested();
            foreach (var track in animation.MorphTracks) frames = Math.Max(frames, track.Times.Count);
            foreach (var track in animation.TransformTracks) frames = Math.Max(frames, track.Times.Count);
            foreach (var track in animation.MatrixTracks) frames = Math.Max(frames, track.Times.Count);
        }
        return ModelPreviewPreparation.FromScene(identified, frames, token);
    }

    /// <summary>Maps original descriptor instances to source references while keeping all reads under the caller's lease.</summary>
    /// <param name="request">The borrowed catalog and exact selected shape with the caller's visibility option.</param>
    /// <param name="source">The original OMT source, borrowed under the caller's lease.</param>
    /// <param name="token">The source and preview lifetime passed through every bounded parser.</param>
    /// <param name="observeRead">Optional stream ownership wrapper recording exact original occurrence reads.</param>
    /// <returns>A source-independent preparation retaining the original occurrence identity and parsed metadata.</returns>
    private static ModelPreviewPreparation PrepareOmt(ArchiveModelPreviewRequest request, OmtAssetSource source,
        Func<AssetReference, Stream, Stream>? observeRead, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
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
            (entry, readToken) =>
            {
                var reference = references[entry];
                var input = source.OpenReadAsync(reference, readToken).AsTask().GetAwaiter().GetResult();
                return observeRead is null ? input : observeRead(reference, input);
            }, token);
        var scene = OmtModelAppearanceBuilder.BuildShape(borrowed, selected.Descriptor,
            selected.OmtEntry.Name, request.IncludeCollision,
            JsonSerializer.Serialize(request.Reference, ArchiveModelIdentityContext.Default.AssetReference), token);
        token.ThrowIfCancellationRequested();
        return ModelPreviewPreparation.FromScene(scene, 0, token);
    }
}
