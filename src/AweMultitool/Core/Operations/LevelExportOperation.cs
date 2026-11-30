using System.Globalization;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Assembles captured level inputs and publishes the selected static-interchange or complete-scene representation.</summary>
internal sealed class LevelExportOperation : IExecutableOperation<LevelExportRequest, LevelExportResult>
{
    /// <summary>Runs source interpretation on a worker and delegates GLB publication to the existing model operation.</summary>
    /// <param name="request">The immutable source, scenario or prop selection, options and output plan.</param>
    /// <param name="cancellationToken">Cancels source preparation and encoding before atomic publication.</param>
    /// <returns>Source counts and diagnostics plus a committed path, or the existing empty-geometry outcome.</returns>
    /// <exception cref="ArgumentException">The input is empty, a borrowed source differs, or a prop also selects a scenario.</exception>
    /// <exception cref="InvalidDataException">The source or exact prop selection is invalid.</exception>
    /// <exception cref="InvalidOperationException">A source ID is ambiguous or a scenario cannot be resolved.</exception>
    /// <exception cref="IOException">An input or output cannot be read or published.</exception>
    /// <exception cref="OperationCanceledException">Preparation or pre-publication work is canceled.</exception>
    /// <remarks>Observers and unexpected failures propagate. Borrowed readers remain usable after completion;
    /// the caller retains their source lifetime. This route never serializes the browser's preview payload.</remarks>
    public Task<LevelExportResult> ExecuteAsync(LevelExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Options);
        return Task.Run(() => ExecuteCoreAsync(request, cancellationToken), cancellationToken);
    }

    /// <summary>Retains an exact OMT reader through assembly and publication, closing only an internally opened reader.</summary>
    /// <param name="request">The captured operation input; selection is never reread from a UI.</param>
    /// <param name="cancellationToken">Cancellation checked before assembly and propagated to the shared publisher.</param>
    /// <returns>A summary and publication result that retain no prepared model or source handles.</returns>
    private static async Task<LevelExportResult> ExecuteCoreAsync(LevelExportRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SourcePath);
        if ((request.ShapeId is not null || request.ShapeOrdinal is not null) && request.Scenario is not null)
            throw new ArgumentException("A prop cannot also select a level scenario.", nameof(request));
        var path = Path.GetFullPath(request.SourcePath);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (request.BorrowedSource is { } borrowed && !string.Equals(path, borrowed.Path, comparison))
            throw new ArgumentException("The borrowed OMT reader belongs to another source path.", nameof(request));
        using var owned = request.BorrowedSource is null
            ? OmSceneSource.Open(path, cancellationToken: cancellationToken) : null;
        var source = request.BorrowedSource ?? owned!;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, source.SourceCancellationToken);
        cancellationToken = lifetime.Token;
        cancellationToken.ThrowIfCancellationRequested();
        if (request.PreserveScene)
            return await ExportComposedAsync(request, source, cancellationToken).ConfigureAwait(false);
        LevelAssemblyResult assembled;
        int shapes;
        if (request.ShapeId is not null || request.ShapeOrdinal is not null)
        {
            var shape = LevelPreviewBuilder.SelectShape(source, request.ShapeId, request.ShapeOrdinal);
            var identity = string.Create(CultureInfo.InvariantCulture,
                $"{source.Path}/omt-shape:{source.GetOrdinal(shape)}");
            assembled = new LevelAssemblyResult
            {
                Document = OmSceneBuilder.BuildShape(source, shape, shape.Name, request.Options.IncludeCollision,
                    identity, cancellationToken),
                MeshCount = 1
            };
            shapes = 1;
        }
        else
        {
            shapes = source.Entries.Count(static entry => entry.Directory == OmtFile.ShapeType);
            assembled = LevelAssembler.Build(source, request.Scenario, request.Options, cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var document = assembled.Document;
        var summary = new LevelExportSummary(shapes, document.Materials.Count, document.Textures.Count,
            document.TriangleCount, assembled.EntityCount, assembled.SpriteCount, assembled.MeshCount,
            assembled.SkyContainer, Array.AsReadOnly(assembled.Warnings.ToArray()));
        request.Assembled?.Invoke(summary);
        var exported = await AweOperations.ExportModelAsync(
            new ModelExportRequest(document, request.OutputDirectory, request.Stem) { Overwrite = request.Overwrite },
            cancellationToken).ConfigureAwait(false);
        return new LevelExportResult(summary, exported);
    }

    /// <summary>Exports the same complete source composition as native Levels without invoking the legacy flattening path.</summary>
    /// <param name="request">The captured source occurrence, layer choices and output policy.</param>
    /// <param name="source">The serialized OMT reader, borrowed through final publication.</param>
    /// <param name="cancellationToken">Cancels preparation, encoding and pre-commit publication.</param>
    /// <returns>Actual composed-scene counts and the existing model publication result.</returns>
    /// <remarks>Every placed actor retains its own rebased rig and clips. The existing prepared writer retains
    /// complete skin influences and explicit matrix/presentation metadata; this is not a baked native timeline.</remarks>
    private static async Task<LevelExportResult> ExportComposedAsync(LevelExportRequest request,
        OmSceneSource source, CancellationToken cancellationToken)
    {
        LevelPreviewResult prepared;
        int shapes;
        if (request.ShapeId is not null || request.ShapeOrdinal is not null)
        {
            var shape = LevelPreviewBuilder.SelectShape(source, request.ShapeId, request.ShapeOrdinal);
            var identity = string.Create(CultureInfo.InvariantCulture, $"{source.Path}/omt-shape:{source.GetOrdinal(shape)}");
            var prop = OmtModelAppearanceBuilder.BuildShape(source, shape, shape.Name, request.Options.IncludeCollision,
                identity, cancellationToken);
            prepared = new LevelPreviewResult(ModelPreviewPreparation.FromScene(prop, 1, cancellationToken),
                0, 0, 1, prop.Images.Count, []);
            shapes = 1;
        }
        else
        {
            shapes = source.Entries.Count(static entry => entry.Directory == OmtFile.ShapeType);
            prepared = LevelAssembler.Prepare(source, request.Scenario, request.Options, cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var scene = prepared.Preparation.SharedScene ?? throw new InvalidDataException("Composed level preparation has no shared scene.");
        var summary = new LevelExportSummary(shapes, scene.Materials.Count, scene.Images.Count,
            prepared.Preparation.Triangles, prepared.EntityCount, prepared.SpriteCount, prepared.MeshCount,
            prepared.SkyContainer, prepared.Warnings)
        { AnimationCount = scene.Animations.Count };
        request.Assembled?.Invoke(summary);
        var exported = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared.Preparation,
            request.OutputDirectory, request.Stem)
        { Overwrite = request.Overwrite }, cancellationToken).ConfigureAwait(false);
        return new LevelExportResult(summary, exported);
    }
}
