using AweMultitool.Core.Formats.Mesh.Conversion;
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
