using System.Globalization;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Operations;

/// <summary>Adapts captured AWE image occurrences to the shared PNG publisher and existing output layout.</summary>
/// <remarks>Shared owns the ordered job and lifetime. This adapter retains AWE's decode-failure and collision policy.</remarks>
internal sealed class TextureExportOperation : IExecutableOperation<TextureExportRequest, bool>
{
    /// <summary>Writes one captured image off the caller's UI thread, without reacquiring the browser source.</summary>
    /// <param name="request">The occurrence, destination and independent batch state retained through completion.</param>
    /// <param name="cancellationToken">Cancels worker admission, container decoding, PNG encoding, and publication.</param>
    /// <returns>True for a completed write; false for an expected decode/write failure only when the request retains legacy skip behavior.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="ArgumentException">An explicit subresource has no captured pixels.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An explicit frame or mip index is negative.</exception>
    /// <exception cref="OperationCanceledException">Cancellation wins before the final output is published.</exception>
    /// <remarks>Prepared-image failures and unexpected decoder failures propagate unchanged. Requests disabling legacy skips let the shared recoverable adapter retain the original error. Once PNG publication succeeds, the operation returns success even if cancellation arrives afterward.</remarks>
    public Task<bool> ExecuteAsync(TextureExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => WriteAsync(request, cancellationToken), cancellationToken);
    }

    /// <summary>Decodes a borrowed canvas payload and writes it to the caller's already planned directory.</summary>
    /// <param name="payload">The exact OmCv leaf, valid until this synchronous call returns.</param>
    /// <param name="name">The captured output name, without the appended PNG extension.</param>
    /// <param name="directory">The destination enforced by the existing extraction-path rules.</param>
    /// <returns>The decoded pixels and metadata after a successful write.</returns>
    /// <remarks>Decode and write failures propagate so each endpoint retains its existing failure classification.</remarks>
    public static CanvasImage ExecutePayload(ReadOnlySpan<byte> payload, string name, string directory) =>
        WriteImage(OmCvDecoder.Decode(payload, name), name, directory);

    /// <summary>Decodes a bounded borrowed canvas stream and publishes PNG through the shared cancellable writer.</summary>
    /// <param name="payload">A readable, seekable range positioned at the canvas signature; it remains caller-owned.</param>
    /// <param name="name">The planned output name without the appended PNG extension.</param>
    /// <param name="directory">The destination enforced by the existing extraction-path rules.</param>
    /// <param name="cancellationToken">Cancels canvas reads, scanline decoding, PNG encoding and publication.</param>
    /// <returns>The decoded pixels and metadata after the PNG is completely published.</returns>
    /// <exception cref="OperationCanceledException">Cancellation wins before publication.</exception>
    /// <remarks>The decoder restores the incoming stream position on success, failure or cancellation and does not
    /// close the stream. Decode and write failures propagate unchanged for endpoint-specific reporting; committed
    /// output remains a success if cancellation arrives after publication.</remarks>
    public static CanvasImage ExecutePayload(Stream payload, string name, string directory,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var image = OmCvDecoder.Decode(payload, name, out _, cancellationToken);
        return WriteImage(image, name, directory, cancellationToken);
    }

    /// <summary>Decodes one loose source and writes it using the caller's captured name and directory.</summary>
    /// <param name="file">The original loose source path.</param>
    /// <param name="name">The collision-planned name without the appended PNG extension.</param>
    /// <param name="directory">The already planned relative output directory.</param>
    /// <returns>The decoded pixels and metadata after a successful write.</returns>
    /// <remarks>Source, decode and write failures propagate unchanged.</remarks>
    public static CanvasImage ExecuteLoose(string file, string name, string directory) =>
        ExecuteLoose(file, name, directory, CancellationToken.None);

    /// <summary>Retains loose-image decoding while adding cancellation before decoding and during shared PNG publication.</summary>
    /// <param name="file">The original loose source path, decoded by the existing format-sniffing policy.</param>
    /// <param name="name">The collision-planned name without the appended PNG extension.</param>
    /// <param name="directory">The already planned relative output directory.</param>
    /// <param name="cancellationToken">Cancels source decoding, PNG encoding and staged publication.</param>
    /// <returns>The decoded pixels and metadata after a successful write.</returns>
    /// <remarks>Source, decode and write failures propagate unchanged. No cancellation check follows publication.</remarks>
    public static CanvasImage ExecuteLoose(string file, string name, string directory,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return WriteImage(LooseImageFile.Decode(file, cancellationToken), name, directory, cancellationToken);
    }

    /// <summary>Reserves the original name and retains the source extension on an admitted loose-file collision.</summary>
    /// <param name="name">The endpoint's original display or file stem.</param>
    /// <param name="sourcePath">The original source path supplying a collision suffix.</param>
    /// <param name="directory">The planned destination; equal names in other folders remain independent.</param>
    /// <param name="taken">The endpoint's ordered batch-local name set.</param>
    /// <param name="appendExtensionOnCollision">Whether this occurrence uses the loose-file suffix policy.</param>
    /// <returns>The unchanged first name, or its original extension on a later loose collision.</returns>
    /// <remarks>Prepared GUI captures bypass this reservation, and container duplicates retain their overwrite behavior.</remarks>
    public static string PlanName(string name, string sourcePath, string directory,
        HashSet<string> taken, bool appendExtensionOnCollision)
    {
        return !taken.Add(Path.Combine(directory, name)) && appendExtensionOnCollision
            ? name + Path.GetExtension(sourcePath)
            : name;
    }

    /// <summary>Completes synchronous endpoint calls through the same staged PNG publisher used by GUI exports.</summary>
    /// <param name="image">The decoded or captured pixels.</param>
    /// <param name="name">The output name without the appended extension.</param>
    /// <param name="directory">The captured destination directory.</param>
    /// <param name="cancellationToken">Cancels encoding and publication without replacing an existing completed output.</param>
    /// <returns>The same image after the writer completes, for endpoint metadata reporting.</returns>
    private static CanvasImage WriteImage(CanvasImage image, string name, string directory,
        CancellationToken cancellationToken = default)
    {
        WriteImageAsync(image, name, directory, cancellationToken).GetAwaiter().GetResult();
        return image;
    }

    /// <summary>Encodes retained pixels through the shared cancellable publisher using AWE's extraction-path rules.</summary>
    /// <param name="image">The decoded or captured RGBA pixels, borrowed until publication completes.</param>
    /// <param name="name">The planned output name without its appended PNG extension.</param>
    /// <param name="directory">The captured destination directory.</param>
    /// <param name="cancellationToken">Cancels encoding and protects the existing output until publication.</param>
    /// <returns>Completion after the complete PNG replaces its destination.</returns>
    /// <remarks>No cancellation check follows publication, so a successfully committed image remains a success.</remarks>
    private static Task WriteImageAsync(CanvasImage image, string name, string directory,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image.Rgba);
        var path = ArchiveExtractionPath.Resolve(directory, name + ".png");
        return PngExporter.SavePngAsync(new DecodedImage(image.Width, image.Height, image.Rgba), path,
            overwrite: true, cancellationToken: cancellationToken);
    }

    /// <summary>Uses captured pixels or the batch cache, suffixing explicit subresources while preserving legacy names and collision order.</summary>
    /// <param name="request">The borrowed request; only its batch-local name set and source cache are mutated.</param>
    /// <param name="cancellationToken">Cancels decoding and staged output before publication.</param>
    /// <returns>Whether the shared publisher committed the output normally.</returns>
    private static async Task<bool> WriteAsync(TextureExportRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var item = request.Reference;
        var preparedName = item.Name;
        if (request.Subresource is { } subresource)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(subresource.FrameIndex);
            ArgumentOutOfRangeException.ThrowIfNegative(subresource.MipLevel);
            if (request.PreparedImage is null)
                throw new ArgumentException("A displayed frame or mip export requires its captured pixels.", nameof(request));
            preparedName = string.Create(CultureInfo.InvariantCulture,
                $"{item.Name}.frame-{subresource.FrameIndex}.mip-{subresource.MipLevel}");
        }
        var directory = DirectoryFor(request.OutputRoot, item);
        if (request.PreparedImage is { } image)
        {
            await WriteImageAsync(image, preparedName, directory, cancellationToken).ConfigureAwait(false);
            return true;
        }

        var name = PlanName(item.Name, item.SourcePath, directory, request.TakenNames,
            appendExtensionOnCollision: item.Origin == CanvasOrigin.LooseFile);
        try
        {
            var decoded = request.Sources.Decode(item, cancellationToken);
            await WriteImageAsync(decoded, name, directory, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (request.SkipExpectedFailures && LooseImageFile.IsDecodeFailure(ex))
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
