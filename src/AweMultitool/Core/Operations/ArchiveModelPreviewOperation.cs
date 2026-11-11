// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Processing.Models;

namespace AweMultitool.Core.Operations;

/// <summary>Prepares models through existing application readers and appearance builders over exact catalog reads.</summary>
internal sealed class ArchiveModelPreviewOperation : IExecutableOperation<ArchiveModelPreviewRequest, ModelPreviewPreparation>
{
    private readonly ModelMemoryGate? _memoryGate;

    /// <summary>Uses the existing platform gate for explicit outfit preparation, or a supplied observer for focused admission checks.</summary>
    /// <param name="memoryGate">Optional existing Shared gate; null creates the platform observer only when an outfit is selected.</param>
    internal ArchiveModelPreviewOperation(ModelMemoryGate? memoryGate = null) => _memoryGate = memoryGate;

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
        var gate = request.ReaderOptions.ContainsKey(GrannyModelSourceOptions.BfbbOutfitSourceOption)
            ? _memoryGate ?? ModelProcessMemoryObserver.CreateGate() : null;
        return Task.Run(() => PrepareAsync(request, cancellationToken, memoryGate: gate), cancellationToken);
    }

    /// <summary>Probes the exact selected bytes and keeps all companion resolution inside one borrowed catalog projection.</summary>
    /// <param name="request">Captured original identity and format choices.</param>
    /// <param name="token">The caller's source and selected-preview lifetime.</param>
    /// <param name="observeRead">Optional stream ownership wrapper recording the exact primary and companion reads.</param>
    /// <param name="memoryGate">Optional admission/monitoring gate spanning payload preparation; the existing outer lifetime retains all input retirement and it is not a transferable reservation.</param>
    /// <returns>Owned scene preparation with original record identity and explicit source interpretation diagnostics.</returns>
    internal static async Task<ModelPreviewPreparation> PrepareAsync(ArchiveModelPreviewRequest request, CancellationToken token,
        Func<AssetReference, Stream, Stream>? observeRead = null, ModelMemoryGate? memoryGate = null)
    {
        token.ThrowIfCancellationRequested();
        if (request.ReaderOptions.ContainsKey(GrannyModelSourceOptions.BfbbOutfitSourceOption))
        {
            memoryGate ??= ModelProcessMemoryObserver.CreateGate();
        }
        var selected = request.Source.GetEntry(request.Reference);
        if (request.Source.Source is OmtAssetSource omt)
        {
            if (request.ReaderOptions.Count != 0)
                throw new ArgumentException("OMT shape previews do not accept external model reader options.", nameof(request));
            return PrepareOmt(request, omt, observeRead, token);
        }
        ArchiveModelShapeDiscovery.Admit(selected);
        await using var source = new ArchiveModelAssetSource(request.Source, token, observeRead);
        var item = source.GetItem(request.Reference);
        var candidate = await ModelSourceCandidate.CreateAsync(item, token).ConfigureAwait(false);
        var selection = ModelWorkflow.CreateReaders().Probe(candidate, token);
        if (!selection.Matches.Any(static match => match.FormatId == "awt.omt") &&
            (request.IncludeCollision || request.OmtDirectoryOrdinal is not null || request.ExpectedOmtDirectoryFingerprint is not null))
            throw new ArgumentException("OMT shape selection and collision options require an OMT container.", nameof(request));
        if (selection.Reader is not { } reader)
            throw new NotSupportedException(selection.Kind == ModelSourceSelectionKind.Unsupported
                ? selection.Matches[0].Result.Reason ?? "This model revision is unsupported."
                : "The selected bytes do not identify one supported ASE, Granny or OMT model.");

        if (reader is OmtModelSourceReader)
        {
            if (request.ReaderOptions.Count != 0)
                throw new ArgumentException("OMT shape previews do not accept external model reader options.", nameof(request));
            await using var input = await item.OpenReadAsync(token).ConfigureAwait(false);
            return OmtSourceAccess.Read(input, selected.Length,
                stream => PrepareEmbeddedOmt(request, stream, selected.Length, token), token);
        }

        ModelDocument scene;
        if (reader is AseModelSourceReader)
        {
            if (request.ReaderOptions.Count != 0)
                throw new ArgumentException("ASE preview does not accept Granny animation options.", nameof(request));
            scene = await AseModelSourceAppearance.PrepareAsync(item, token).ConfigureAwait(false);
        }
        else if (reader is GrnModelSourceReader or Gr2ModelSourceReader)
        {
            if (memoryGate is null)
            {
                scene = await ReadGrannyAsync(request, item, reader, token).ConfigureAwait(false);
            }
            else
            {
                var mapped = (request.Source.IsFolder
                    ? ModelInputItem.DirectoryFile(item, request.Source.SourcePath, selected.OriginalPath, true)
                    : ModelInputItem.ContainerEntry(item, request.Source.SourcePath, selected.OriginalPath, true))
                    .WithReaderOptions(request.ReaderOptions);
                var estimate = ModelWorkflow.EstimateMemory(mapped);
                if (reader is Gr2ModelSourceReader && request.ReadLifetime is not null)
                {
                    // The lifetime owns the cache before preflight opens any bounded header cursor.
                    scene = await ReadGrannyAsync(request, item,
                        new GrannyPreviewMemoryReader(reader, memoryGate, estimate), token).ConfigureAwait(false);
                }
                else
                {
                    var run = await memoryGate.RunAsync(estimate,
                        readToken => ReadGrannyAsync(request, item, reader, readToken), token).ConfigureAwait(false);
                    if (run.Failure is { } failure) { ExceptionDispatchInfo.Capture(failure).Throw(); }
                    token.ThrowIfCancellationRequested();
                    if (run.MemoryPressure || !run.Admitted)
                        throw new IOException("The selected model appearance could not retain the existing memory admission reserve.");
                    scene = run.Result ?? throw new OperationCanceledException("Model appearance preparation stopped before completion.", token);
                }
            }
        }
        else throw new NotSupportedException("The selected model reader does not provide Files appearance preparation.");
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

    /// <summary>Reads the exact model and explicit companions while retaining any failed cleanup on the captured request.</summary>
    /// <param name="request">The immutable choices and caller-reachable lifetime; callers retain the source until its remaining handles retire.</param>
    /// <param name="item">The exact retained catalog projection.</param>
    /// <param name="reader">The already probed Granny reader.</param>
    /// <param name="token">Selection, source and optional memory-monitor cancellation.</param>
    /// <returns>Owned normalized data after the initial ordered input/cache retirement succeeds.</returns>
    /// <remarks>A read failure is never replaced by an ordinary cleanup failure. The request exposes pending handles for explicit retry.</remarks>
    private static async Task<ModelDocument> ReadGrannyAsync(ArchiveModelPreviewRequest request, ModelSourceItem item,
        IModelSourceReader reader, CancellationToken token)
    {
        var lifetime = request.ReadLifetime ?? new ModelReadLifetime();
        ModelReadResult read;
        try
        {
            read = await lifetime.ReadAsync(item, reader, () => new AseModelReadCache
                { InitialAppearanceBinding = request.InitialAppearanceBinding, UseInitialIdle = request.UseInitialIdle },
                static _ => true, ModelNativeDetail.Metadata, request.ReaderOptions, null, ModelReadPurpose.Preview, token)
                .ConfigureAwait(false);
        }
        finally
        {
            await lifetime.RetireAsync().ConfigureAwait(false);
        }
        if (lifetime.UnretiredInput is not null || lifetime.UnretiredCache is not null)
        {
            throw new IOException("Model preview input retirement failed: " + lifetime.CleanupFailure);
        }
        return read.Document;
    }

    /// <summary>Prepares one exact embedded shape with the same appearance rules as a standalone OMT source.</summary>
    /// <param name="request">The original outer record, optional raw shape ordinal and captured directory identity.</param>
    /// <param name="input">The observed original cursor or its bounded sequential preparation, borrowed until all leaves close.</param>
    /// <param name="length">The complete outer record extent, checked against its catalog.</param>
    /// <param name="token">Cancellation throughout metadata, appearance preparation and result publication.</param>
    /// <returns>Owned Shared scene data with both outer record and inner shape identity.</returns>
    /// <exception cref="IOException">The original directory differs from the captured selection.</exception>
    /// <exception cref="NotSupportedException">Several shapes exist and no exact ordinal was selected.</exception>
    /// <exception cref="InvalidDataException">No shape exists or the selected ordinal is not a shape occurrence.</exception>
    private static ModelPreviewPreparation PrepareEmbeddedOmt(ArchiveModelPreviewRequest request, Stream input,
        long length, CancellationToken token)
    {
        var (directory, fingerprint) = ArchiveModelShapeDiscovery.ReadDirectory(input, length, token);
        VerifyDirectoryFingerprint(request, fingerprint);
        var ordinal = SelectEmbeddedShape(directory, request.OmtDirectoryOrdinal, token);
        var original = request.Reference;
        var shapeToken = "omt-shape:" + ordinal.ToString(CultureInfo.InvariantCulture) + "/directory-sha256:" + fingerprint;
        var reference = new AssetReference(original.SourceId, original.Path,
            original.OccurrenceId is null ? shapeToken : original.OccurrenceId + "/" + shapeToken);
        var identity = JsonSerializer.Serialize(reference, ArchiveModelIdentityContext.Default.AssetReference);
        // Appearance preparation is synchronous and serial: independent leaf positions never race the borrowed cursor.
        using var borrowed = OmSceneSource.Borrow(identity, length, directory.Entries,
            (entry, readToken) => new BorrowedReadOnlyRangeStream(input, entry.Offset, entry.Size, readToken), token);
        var scene = OmtModelAppearanceBuilder.BuildShape(borrowed, directory.Entries[ordinal],
            directory.SourceEntries[ordinal].Name, request.IncludeCollision, identity, token);
        token.ThrowIfCancellationRequested();
        return ModelPreviewPreparation.FromScene(scene, 0, token);
    }

    /// <summary>Selects an original all-entry ordinal, permitting automatic choice only when the directory has one shape.</summary>
    /// <param name="directory">The validated original directory, including nonshape entries.</param>
    /// <param name="requested">The exact all-entry ordinal, or null for unambiguous automatic selection.</param>
    /// <param name="token">Cancels the bounded original-order scan.</param>
    /// <returns>The original shape ordinal.</returns>
    private static int SelectEmbeddedShape(OmtDirectory directory, int? requested, CancellationToken token)
    {
        if (requested is { } ordinal)
        {
            if ((uint)ordinal >= (uint)directory.SourceEntries.Count || directory.SourceEntries[ordinal].Type != OmtFile.ShapeType)
                throw new InvalidDataException("The selected OMT directory ordinal is not an original shape occurrence.");
            return ordinal;
        }
        int? selected = null;
        foreach (var entry in directory.SourceEntries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.Type != OmtFile.ShapeType) continue;
            if (selected is not null) throw new NotSupportedException("Select an exact OMT shape directory ordinal before previewing this container.");
            selected = entry.Ordinal;
        }
        return selected ?? throw new InvalidDataException("The OMT container has no shape occurrences.");
    }

    /// <summary>Rejects stale metadata before any selected shape or companion payload is parsed.</summary>
    /// <param name="request">The caller's optional captured directory identity.</param>
    /// <param name="fingerprint">The directory identity read from the retained original occurrence.</param>
    private static void VerifyDirectoryFingerprint(ArchiveModelPreviewRequest request, string fingerprint)
    {
        if (request.ExpectedOmtDirectoryFingerprint is { } expected && !StringComparer.OrdinalIgnoreCase.Equals(expected, fingerprint))
            throw new IOException("The OMT directory changed after shape selection. Refresh the shape list before previewing.");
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
        if (request.OmtDirectoryOrdinal is { } ordinal && ordinal != selected.OmtEntry.Ordinal)
            throw new InvalidDataException("The requested OMT directory ordinal differs from the selected original shape.");
        VerifyDirectoryFingerprint(request, source.CatalogFingerprint);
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
