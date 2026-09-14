using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Core.Operations;

/// <summary>Adapts captured AWE image occurrences to the existing PNG writer and output layout.</summary>
/// <remarks>Shared owns the ordered job and lifetime. This adapter retains AWE's decode-failure and collision policy.</remarks>
internal sealed class TextureExportOperation : IExecutableOperation<TextureExportRequest, bool>
{
    /// <summary>Writes one captured image off the caller's UI thread, without reacquiring the browser source.</summary>
    /// <param name="request">The occurrence, destination and independent batch state retained through completion.</param>
    /// <param name="cancellationToken">Cancels worker admission; decoding and writing retain their existing synchronous boundaries.</param>
    /// <returns>True for a normally completed write; false for an existing expected decode/write failure.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is observed before worker admission.</exception>
    /// <remarks>Prepared-image failures and unexpected decoder failures propagate unchanged. Cancellation after a returned write is accounted for by the owning shared job.</remarks>
    public Task<bool> ExecuteAsync(TextureExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => Write(request), cancellationToken);
    }

    /// <summary>Uses captured preview pixels or the batch cache, preserving the original loose-file collision order.</summary>
    /// <param name="request">The borrowed request; only its batch-local name set and source cache are mutated.</param>
    /// <returns>Whether the existing writer returned normally.</returns>
    private static bool Write(TextureExportRequest request)
    {
        var item = request.Reference;
        var directory = DirectoryFor(request.OutputRoot, item);
        if (request.PreparedImage is { } image)
        {
            OmtAssetWriter.WriteCanvas(image, item.Name, directory);
            return true;
        }

        var name = item.Name;
        if (!request.TakenNames.Add(Path.Combine(directory, name)) && item.Origin == CanvasOrigin.LooseFile)
            name += Path.GetExtension(item.SourcePath);
        try
        {
            OmtAssetWriter.WriteCanvas(request.Sources.Decode(item), name, directory);
            return true;
        }
        catch (Exception ex) when (LooseImageFile.IsDecodeFailure(ex))
        {
            return false;
        }
    }

    /// <summary>Preserves container/recovered folders and the relative directory of each loose image.</summary>
    /// <param name="folder">The captured output root.</param>
    /// <param name="item">The original source occurrence and relative directory.</param>
    /// <returns>The same image destination used by the former Textures export adapter.</returns>
    private static string DirectoryFor(string folder, CanvasRef item)
    {
        if (item.Origin == CanvasOrigin.LooseFile)
        {
            var loose = Path.Combine(folder, "loose");
            return item.RelativeDirectory.Length > 0 ? Path.Combine(loose, item.RelativeDirectory) : loose;
        }
        var directory = Path.Combine(folder, Path.GetFileNameWithoutExtension(item.SourcePath));
        return item.Origin == CanvasOrigin.Recovered ? Path.Combine(directory, "recovered") : directory;
    }
}
