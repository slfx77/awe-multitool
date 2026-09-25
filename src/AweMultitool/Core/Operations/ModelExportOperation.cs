using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Core.Operations;

/// <summary>Executes AWE's existing model encoding policies through the shared atomic GLB publisher.</summary>
internal sealed class ModelExportOperation : IExecutableOperation<ModelExportRequest, ModelExportResult>
{
    /// <summary>Runs synchronous model encoding on a worker and returns only the committed result.</summary>
    /// <param name="request">The captured model or preview preparation, output plan and encoding intent.</param>
    /// <param name="cancellationToken">The independent export job token, checked around preparation and before publication.</param>
    /// <returns>The committed path and existing triangle count, or the existing no-geometry result.</returns>
    /// <remarks>Failures propagate for each caller's existing selected/batch policy. No post-commit cancellation
    /// check hides a successful file, and this operation does not retire the caller's prepared input.</remarks>
    public Task<ModelExportResult> ExecuteAsync(ModelExportRequest request, CancellationToken cancellationToken = default) =>
        Task.Run(() => Execute(request, cancellationToken), cancellationToken);

    /// <summary>Chooses the preserved input policy and delegates all output writes to the shared exporter.</summary>
    /// <param name="request">The immutable plan with exactly one prepared input.</param>
    /// <param name="cancellationToken">Cancellation observed before encoding and before the shared atomic commit.</param>
    /// <returns>The original writer's path/count semantics.</returns>
    private static ModelExportResult Execute(ModelExportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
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

}
