using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Scene;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Operations;

/// <summary>Executes PNG composition or the CLI's metadata serializer through the same source-owned GUI job.</summary>
internal sealed class SceneExportOperation : IExecutableOperation<SceneExportRequest, bool>
{
    /// <summary>Runs an admitted scene export on a worker while preserving its confirmed write result.</summary>
    /// <param name="request">The captured source, layer selection, output plan and failure policy.</param>
    /// <param name="cancellationToken">Cancels source reads, serialization and the final publication boundary.</param>
    /// <returns>True for a written output, false only for the PNG request's explicit batch skip policy.</returns>
    public Task<bool> ExecuteAsync(SceneExportRequest request, CancellationToken cancellationToken = default) =>
        Task.Run(() => Execute(request, cancellationToken), cancellationToken);

    /// <summary>Publishes PNG pixels or independently opened metadata without a post-publication cancellation check.</summary>
    /// <param name="request">The existing GUI/CLI output and skip policy.</param>
    /// <param name="cancellationToken">Cancels preparation, encoding and publication while preserving any previous destination.</param>
    /// <returns>Whether output was written; selected/CLI failures continue to propagate.</returns>
    /// <remarks>Documents opened here are retired. PNG previews remain borrowed; metadata never borrows a mutable preview.</remarks>
    public static bool Execute(SceneExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Format != SceneExportFormat.Png)
        {
            using var document = SceneFile.OpenFile(request.Entry.Path, Path.GetFileName(request.Entry.Path), cancellationToken);
            var destination = request.UseRelativeLayout
                ? GuiDestination(request.Root, request.Destination, request.Entry, request.Format) : request.Destination;
            return SceneRecordExportOperation.Execute(
                new SceneRecordExportRequest(document, destination, request.Format == SceneExportFormat.Json), cancellationToken);
        }

        SceneRender? composed = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var render = request.Prepared;
            if (render is null)
            {
                composed = SceneComposition.Compose(request.Entry, request.Root, request.Options, cancellationToken);
                render = composed;
            }
            var composite = render.Composite;
            if (request.RequireDrawableArt && !HasDrawableArt(composite)) return false;
            cancellationToken.ThrowIfCancellationRequested();
            var destination = request.UseRelativeLayout
                ? GuiDestination(request.Root, request.Destination, request.Entry) : request.Destination;
            PngExporter.SavePngAsync(new DecodedImage(composite.Image.Width, composite.Image.Height, composite.Image.Rgba),
                destination, cancellationToken: cancellationToken).GetAwaiter().GetResult();
            return true;
        }
        catch (Exception exception) when (request.SkipExpectedFailures &&
            exception is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            composed?.Document.Dispose();
        }
    }

    /// <summary>Preserves the batch rule that unresolved or entirely hidden art does not produce a file.</summary>
    /// <param name="composite">The complete scene composition.</param>
    /// <returns>Whether a background or at least one resolved placement was drawn.</returns>
    public static bool HasDrawableArt(SceneComposite composite) => composite.HasBackground || composite.Drawn > 0;

    /// <summary>Retains GUI relative directories and containment when scenes fall outside the captured install root.</summary>
    /// <param name="root">The catalog's install root.</param>
    /// <param name="folder">The chosen output root.</param>
    /// <param name="entry">The captured scene occurrence.</param>
    /// <param name="format">The captured representation; existing callers retain their PNG paths.</param>
    /// <returns>The extraction-path-checked destination with the chosen representation's extension.</returns>
    public static string GuiDestination(string root, string folder, SceneEntry entry, SceneExportFormat format = SceneExportFormat.Png)
    {
        var extension = format switch
        {
            SceneExportFormat.Png => ".png",
            SceneExportFormat.Text => ".txt",
            SceneExportFormat.Json => ".json",
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
        var relative = Path.GetDirectoryName(Path.GetRelativePath(root, entry.Path)) ?? "";
        var directory = relative.Length == 0 || Path.IsPathRooted(relative) ||
            relative.StartsWith("..", StringComparison.Ordinal) ? folder : Path.Combine(folder, relative);
        return ArchiveExtractionPath.Resolve(directory, entry.Stem + extension);
    }
}
