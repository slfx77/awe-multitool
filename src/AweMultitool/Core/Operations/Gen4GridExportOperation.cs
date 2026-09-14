using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Gen4;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Uses one grid raster and PNG write implementation for GUI jobs and the entity CLI.</summary>
internal sealed class Gen4GridExportOperation : IExecutableOperation<Gen4GridExportRequest, bool>
{
    /// <summary>Moves file reading, grid rendering and writing off the GUI thread.</summary>
    /// <param name="request">The captured source and destination.</param>
    /// <param name="cancellationToken">Cancels admission and rendering at the existing row boundaries.</param>
    /// <returns>True after writing; false for an unmarked grid or an expected GUI source/write failure.</returns>
    public Task<bool> ExecuteAsync(Gen4GridExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => Execute(request, cancellationToken), cancellationToken);
    }

    /// <summary>Renders the original unadorned grid and writes it with the caller's existing naming and failure policy.</summary>
    /// <param name="request">A file-backed GUI request or a prepared CLI document.</param>
    /// <param name="cancellationToken">Checked before input reads and between raster rows; CLI calls retain their existing outer checks.</param>
    /// <returns>True after the PNG write completes; false for a missing grid or the GUI's expected failure categories.</returns>
    /// <exception cref="OperationCanceledException">Cancellation is observed before or during rendering.</exception>
    /// <exception cref="IOException">A prepared-document CLI write fails; file-backed GUI requests return false instead.</exception>
    public static bool Execute(Gen4GridExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var document = request.Document ?? LevelFile.Parse(
                File.ReadAllBytes(request.SourcePath!), Path.GetFileName(request.SourcePath!));
            if (!document.HasWalkGrid) return false;
            var image = Gen4WalkGridRenderer.Render(document, cancellationToken).Image;
            var destination = request.Destination ?? ArchiveExtractionPath.Resolve(
                request.OutputRoot!, Path.ChangeExtension(request.RelativePath!, ".png"));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            ImageWriter.WritePng(destination, image.Width, image.Height, image.Rgba);
            return true;
        }
        catch (Exception error) when (request.SourcePath is not null &&
            error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
