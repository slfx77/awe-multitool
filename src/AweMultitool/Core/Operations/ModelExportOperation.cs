using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Core.Operations;

/// <summary>Executes AWE's existing model encoding policies through the shared atomic GLB publisher.</summary>
internal sealed class ModelExportOperation : IExecutableOperation<ModelExportRequest, ModelExportResult>
{
    /// <summary>Runs model encoding or bounded raw-source copying on a worker and returns only the committed result.</summary>
    /// <param name="request">The captured model or preview preparation, output plan and encoding intent.</param>
    /// <param name="cancellationToken">The independent export job token, checked around preparation and before publication.</param>
    /// <returns>The committed path and existing triangle count, or the existing no-geometry result.</returns>
    /// <remarks>Failures propagate for each caller's existing selected/batch policy. No post-commit cancellation
    /// check hides a successful file, and this operation does not retire the caller's prepared input.</remarks>
    public Task<ModelExportResult> ExecuteAsync(ModelExportRequest request, CancellationToken cancellationToken = default) =>
        Task.Run(() => ExecuteCoreAsync(request, cancellationToken), cancellationToken);

    /// <summary>Chooses the preserved input policy and delegates all output writes to the shared exporter.</summary>
    /// <param name="request">The immutable plan with exactly one prepared input.</param>
    /// <param name="cancellationToken">Cancellation observed before encoding and before the shared atomic commit.</param>
    /// <returns>The original writer's path/count semantics.</returns>
    private static async Task<ModelExportResult> ExecuteCoreAsync(ModelExportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Source is { Source: ModelSource.Glb, PrepareNativeGlb: false } rawSource)
            return await ExportOriginalGlbAsync(request, rawSource.Path, cancellationToken).ConfigureAwait(false);

        var preparation = request.Source is { } source
            ? request.SourceContext!.Prepare(source, cancellationToken) : request.Prepared;
        if (preparation is { } prepared)
        {
            // Original imported bytes stay authoritative. Ordinary ASE and nonnative timelines retain
            // their existing metadata-aware path; typed native arithmetic uses the certified writer.
            if (prepared.SourceGlbSha256.IsEmpty && prepared.SharedScene is { } native &&
                RequiresCertifiedExport(native, cancellationToken))
                return await ExportNativeAsync(request, prepared, native, cancellationToken).ConfigureAwait(false);
            var (bytes, triangles) = prepared.GetExportGlb(cancellationToken);
            if (bytes is null) return new ModelExportResult(null, triangles);
            var path = GltfExporter.SaveEncoded(bytes, request.OutputDirectory, request.Stem,
                request.Overwrite, cancellationToken);
            return new ModelExportResult(path, triangles);
        }

        var (output, count) = GltfModelExporter.Save(request.Document!, request.OutputDirectory, request.Stem,
            request.Overwrite, cancellationToken);
        return new ModelExportResult(output, count);
    }

    /// <summary>Finds typed arithmetic that Shared refuses to encode without its certified model-writer lowering.</summary>
    /// <param name="scene">The borrowed retained scene; format names and application flags do not select the route.</param>
    /// <param name="cancellationToken">Cancels traversal of node, primitive and animation declarations.</param>
    /// <returns>True for a native Granny 2 frame, ordered skin bytes, rigid palette binding or native animation track.</returns>
    private static bool RequiresCertifiedExport(ModelDocument scene, CancellationToken cancellationToken)
    {
        foreach (var node in scene.Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (node.Granny2Transform is not null || node.RigidSkinBinding is not null) return true;
        }
        foreach (var mesh in scene.Meshes)
        {
            foreach (var primitive in mesh.Primitives)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (primitive.SkinInfluences?.Granny2FourWeightBytes is not null) return true;
            }
        }
        foreach (var clip in scene.Animations)
        {
            foreach (var track in clip.MatrixTracks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (track.Granny2Srt is not null || track.Interpolation == SceneMatrixInterpolation.Granny2Srt) return true;
            }
        }
        return false;
    }

    /// <summary>Publishes retained native arithmetic through Shared's certified writer and keeps its complete fidelity result.</summary>
    /// <param name="request">The captured destination and replacement policy.</param>
    /// <param name="prepared">The source-independent native preparation, still owned by the caller.</param>
    /// <param name="scene">The exact retained scene; no parser, compatibility projection or source file is reopened.</param>
    /// <param name="cancellationToken">Cancels planning, bounded lowering and staging before publication.</param>
    /// <returns>Committed path/count or a skip, together with the writer's resolved or skipped admission report.</returns>
    /// <exception cref="NotSupportedException">The certified writer cannot qualify the retained timeline or native arithmetic.</exception>
    /// <remarks>Lowering runs only inside WriteAsync; no preliminary fidelity resolution duplicates it. The
    /// exact document-bound timeline is passed to Shared for combined playback qualification and final output
    /// animation mapping. Unsupported selections remain explicit refusals without dropping timeline policy.</remarks>
    private static async Task<ModelExportResult> ExportNativeAsync(ModelExportRequest request,
        ModelPreviewPreparation prepared, ModelDocument scene, CancellationToken cancellationToken)
    {
        var triangles = SceneValidation.CountSceneTriangles(scene, cancellationToken);
        if (triangles == 0) return new ModelExportResult(null, 0);
        var target = GltfExporter.PlanOutputPath(request.OutputDirectory, request.Stem);
        var writer = new ModelGlbWriter();
        var options = new ModelConvertOptions(overwrite: request.Overwrite);
        var environment = await writer.PreflightAsync(options.WriterOptions, cancellationToken).ConfigureAwait(false);
        var plan = writer.Plan(scene, environment, options, cancellationToken);
        var writeRequest = new ModelWriteRequest(plan, target);
        var written = prepared.AnimationTimeline is { } timeline
            ? await writer.WriteAsync(writeRequest, timeline, cancellationToken).ConfigureAwait(false)
            : await writer.WriteAsync(writeRequest, cancellationToken).ConfigureAwait(false);
        return new ModelExportResult(written.Outcome == ModelItemOutcome.Converted ? written.OutputPath : null, triangles)
        {
            WriteResult = written
        };
    }

    /// <summary>Streams one retained raw GLB through Shared without native import or a complete input buffer.</summary>
    /// <param name="request">The captured output plan and explicit replacement policy.</param>
    /// <param name="sourcePath">The deferred source selected by the retained export job.</param>
    /// <param name="cancellationToken">Cancels header reads, bounded copying and publication.</param>
    /// <returns>The exact committed path and the existing zero triangle count for uninterpreted raw sources.</returns>
    /// <exception cref="InvalidDataException">The header is invalid or the source grows during the copy.</exception>
    /// <exception cref="IOException">Input, output or cleanup fails, including a truncated source.</exception>
    /// <exception cref="OperationCanceledException">The job is canceled before publication.</exception>
    /// <remarks>Delete sharing permits atomic replacement when source and destination are the same file.
    /// The handle retains the opened input until Shared completes; it is never reopened by path during the copy.
    /// Header-only validation, opaque payload bytes and existing per-item error handling are preserved.</remarks>
    private static async Task<ModelExportResult> ExportOriginalGlbAsync(ModelExportRequest request, string sourcePath,
        CancellationToken cancellationToken)
    {
        await using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete, bufferSize: 1, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var length = input.Length;
        var header = new byte[(int)Math.Min(12, length)];
        await input.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
        GlbSourceRead.ValidateHeader(header, length, sourcePath);
        input.Position = 0;
        var output = await GltfExporter.SaveEncodedAsync(input, length, request.OutputDirectory, request.Stem,
            request.Overwrite, cancellationToken).ConfigureAwait(false);
        return new ModelExportResult(output, 0);
    }
}
