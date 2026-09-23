using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Scene;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Operations;

/// <summary>Executes scene composition and PNG export for both GUI jobs and the existing CLI render command.</summary>
internal sealed class SceneExportOperation : IExecutableOperation<SceneExportRequest, bool>
{
    /// <summary>Runs an admitted scene export on a worker while preserving its confirmed write result.</summary>
    /// <param name="request">The captured source, layer selection, output plan and failure policy.</param>
    /// <param name="cancellationToken">Cancels composition, PNG encoding and the final publication boundary.</param>
    /// <returns>True for a written PNG, false only for the request's explicit batch skip policy.</returns>
    public Task<bool> ExecuteAsync(SceneExportRequest request, CancellationToken cancellationToken = default) =>
        Task.Run(() => Execute(request, cancellationToken), cancellationToken);

    /// <summary>Composes or reuses the captured scene and publishes a complete PNG without a post-publication cancellation check.</summary>
    /// <param name="request">The existing GUI/CLI output and skip policy.</param>
    /// <param name="cancellationToken">Cancels preparation, encoding and publication while preserving any previous destination.</param>
    /// <returns>Whether output was written; selected/CLI failures continue to propagate.</returns>
    /// <remarks>Only a document composed here is retired. Captured preview documents and pixels remain borrowed until publication settles.</remarks>
    public static bool Execute(SceneExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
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
    /// <returns>The original extraction-path-checked PNG destination.</returns>
    public static string GuiDestination(string root, string folder, SceneEntry entry)
    {
        var relative = Path.GetDirectoryName(Path.GetRelativePath(root, entry.Path)) ?? "";
        var directory = relative.Length == 0 || Path.IsPathRooted(relative) ||
            relative.StartsWith("..", StringComparison.Ordinal) ? folder : Path.Combine(folder, relative);
        return ArchiveExtractionPath.Resolve(directory, entry.Stem + ".png");
    }
}
