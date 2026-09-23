using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Gen4;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Operations;

/// <summary>Uses one grid raster and PNG write implementation for GUI jobs and the entity CLI.</summary>
internal sealed class Gen4GridExportOperation : IExecutableOperation<Gen4GridExportRequest, bool>
{
    /// <summary>Moves file reading, grid rendering and writing off the GUI thread.</summary>
    /// <param name="request">The captured source and destination.</param>
    /// <param name="cancellationToken">Cancels admission, bounded source reads, raster rows, PNG encoding and publication.</param>
    /// <returns>True after writing; false for an unmarked grid or an expected GUI source/write failure.</returns>
    public Task<bool> ExecuteAsync(Gen4GridExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => Execute(request, cancellationToken), cancellationToken);
    }

    /// <summary>Renders the original unadorned grid and writes it with the caller's existing naming and failure policy.</summary>
    /// <param name="request">A file-backed GUI request or a prepared CLI document.</param>
    /// <param name="cancellationToken">Cancels bounded reads, raster rows, encoding and the final publication boundary.</param>
    /// <returns>True after the PNG write completes; false for a missing grid or the GUI's expected failure categories.</returns>
    /// <exception cref="OperationCanceledException">Cancellation wins before the complete PNG is published.</exception>
    /// <exception cref="IOException">A prepared-document CLI write fails; file-backed GUI requests return false instead.</exception>
    /// <remarks>Publication retains any previous destination until encoding succeeds. No cancellation check follows a committed write.</remarks>
    public static bool Execute(Gen4GridExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var document = request.Document ?? ReadDocument(request.SourcePath!, cancellationToken);
            if (!document.HasWalkGrid) return false;
            var image = Gen4WalkGridRenderer.Render(document, cancellationToken).Image;
            var destination = request.Destination ?? ArchiveExtractionPath.Resolve(
                request.OutputRoot!, Path.ChangeExtension(request.RelativePath!, ".png"));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            PngExporter.SavePngAsync(new DecodedImage(image.Width, image.Height, image.Rgba),
                destination, cancellationToken: cancellationToken).GetAwaiter().GetResult();
            return true;
        }
        catch (Exception error) when (request.SourcePath is not null &&
            error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Reads a file-backed request through one source handle that closes before raster allocation or output publication.</summary>
    /// <param name="path">The original captured level path.</param>
    /// <param name="cancellationToken">The export job's existing lifetime.</param>
    /// <returns>The same prepared document as the byte-array parser, with an independently owned decoded grid.</returns>
    private static LevelDocument ReadDocument(string path, CancellationToken cancellationToken)
    {
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 4096, FileOptions.RandomAccess);
        return LevelFile.Parse(source, Path.GetFileName(path), cancellationToken);
    }
}
