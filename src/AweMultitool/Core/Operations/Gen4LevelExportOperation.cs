using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Gen4;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Runs the existing grid or metadata exporter from one captured GUI job without duplicating serialization.</summary>
internal sealed class Gen4LevelExportOperation : IExecutableOperation<Gen4LevelExportRequest, bool>
{
    /// <summary>Reads the captured level on a worker and delegates publication to the same operations used by the CLI.</summary>
    /// <param name="request">Immutable source, relative output path and selected format.</param>
    /// <param name="cancellationToken">Cancels source preparation and staged output publication.</param>
    /// <returns>True after publication; PNG returns false for an empty grid.</returns>
    /// <remarks>Item failures propagate to the shared job's recovery policy. The file handle closes before rendering or serialization.</remarks>
    public Task<bool> ExecuteAsync(Gen4LevelExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => Execute(request, cancellationToken), cancellationToken);
    }

    /// <summary>Uses captured options for source preparation and delegates output without a post-publication cancellation check.</summary>
    /// <param name="request">The original level occurrence and destination policy.</param>
    /// <param name="token">Cancellation through parsing and the final publication boundary.</param>
    /// <returns>The delegated operation's confirmed write result.</returns>
    private static bool Execute(Gen4LevelExportRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var asJson = request.Format == SceneExportFormat.Json;
        var extension = asJson ? ".json" : ".txt";
        if (request.Format == SceneExportFormat.Png) extension = ".png";
        var destination = ArchiveExtractionPath.Resolve(request.OutputRoot,
            Path.ChangeExtension(request.RelativePath, extension));
        LevelDocument document;
        using (var source = new FileStream(request.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                   bufferSize: 4096, FileOptions.RandomAccess))
            document = LevelFile.Parse(source, Path.GetFileName(request.SourcePath), token);
        if (request.Format == SceneExportFormat.Png)
            return Gen4GridExportOperation.Execute(new Gen4GridExportRequest(document, destination), token);
        return EntityRecordExportOperation.Execute(new EntityRecordExportRequest(document, destination, asJson), token);
    }
}
