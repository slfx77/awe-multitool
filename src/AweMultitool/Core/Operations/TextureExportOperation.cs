using System.Globalization;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Operations;

/// <summary>Adapts captured AWE image occurrences to the shared PNG publisher and existing output layout.</summary>
/// <remarks>GUI jobs retain Shared ordering and lifetime; CLI loops retain their borrowed ranges and lazy discovery.
/// This adapter preserves each endpoint's decode-failure and collision policy.</remarks>
internal sealed class TextureExportOperation : IExecutableOperation<TextureExportRequest, bool>,
    IExecutableOperation<PreparedImageExportRequest, bool>,
    IExecutableOperation<(Stream Payload, string Name, string Directory), (int Width, int Height, int Depth)>,
    IExecutableOperation<(string File, string Name, string Directory), (int Width, int Height, int Depth)>
{
    /// <summary>Composes borrowed canvas exports with the command's narrow malformed-data and name failure policy.</summary>
    /// <returns>A per-item shared adapter that retains original failures or metadata without retaining decoded pixels.</returns>
    /// <remarks>The caller still owns range admission, disposal and lazy iteration. I/O faults and cancellation propagate.</remarks>
    internal static RecoverableOperation<(Stream Payload, string Name, string Directory), (int Width, int Height, int Depth)>
        CreatePayloadRecovery() => new(new TextureExportOperation(), IsPayloadFailure);

    /// <summary>Retains the canvas command's narrow failure policy for both publication and caller-side reporting.</summary>
    /// <param name="error">The original operation or console failure.</param>
    /// <returns>Whether the command historically counts this failure as an item failure instead of propagating it.</returns>
    internal static bool IsPayloadFailure(Exception error) =>
        error is InvalidDataException or ArgumentException or OverflowException;

    /// <summary>Composes loose exports with the existing broader image failure classifier, independently of canvas ranges.</summary>
    /// <returns>A per-item shared adapter preserving normal returns, original failures and cancellation provenance.</returns>
    /// <remarks>Discovery, collision reservations and source opening remain in their original order; no batch snapshot is made.</remarks>
    internal static RecoverableOperation<(string File, string Name, string Directory), (int Width, int Height, int Depth)>
        CreateLooseRecovery() => new(new TextureExportOperation(), LooseImageFile.IsDecodeFailure);

    /// <summary>Publishes one borrowed payload using the existing synchronous endpoint and returns only its metadata.</summary>
    /// <param name="request">The already admitted range, original output name and planned directory.</param>
    /// <param name="cancellationToken">The unchanged endpoint token; no cancellation check follows publication.</param>
    /// <returns>Dimensions and depth after a complete PNG write; the payload remains open at its original position.</returns>
    Task<(int Width, int Height, int Depth)>
        IExecutableOperation<(Stream Payload, string Name, string Directory), (int Width, int Height, int Depth)>.ExecuteAsync(
            (Stream Payload, string Name, string Directory) request, CancellationToken cancellationToken)
    {
        var image = ExecutePayload(request.Payload, request.Name, request.Directory, cancellationToken);
        return Task.FromResult((image.Width, image.Height, image.Depth));
    }

    /// <summary>Publishes one original loose occurrence using the existing decoder and returns only its metadata.</summary>
    /// <param name="request">The original source path, collision-reserved name and planned directory.</param>
    /// <param name="cancellationToken">The unchanged endpoint token; no cancellation check follows publication.</param>
    /// <returns>Dimensions and depth after a complete PNG write, without keeping decoded pixel buffers in results.</returns>
    Task<(int Width, int Height, int Depth)>
        IExecutableOperation<(string File, string Name, string Directory), (int Width, int Height, int Depth)>.ExecuteAsync(
            (string File, string Name, string Directory) request, CancellationToken cancellationToken)
    {
        var image = ExecuteLoose(request.File, request.Name, request.Directory, cancellationToken);
        return Task.FromResult((image.Width, image.Height, image.Depth));
    }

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

    /// <summary>Publishes captured authored pixels with the same safe paths, PNG encoder and atomic replacement as texture exports.</summary>
    /// <param name="request">The successful image and occurrence-safe relative output name captured before destination selection.</param>
    /// <param name="cancellationToken">Cancels encoding and publication; completed outputs remain intact.</param>
    /// <returns>True after the PNG is committed, without reopening or inspecting any source.</returns>
    /// <exception cref="ArgumentNullException">The request or image is null.</exception>
    /// <remarks>Pixels remain borrowed and unchanged. No cancellation check follows successful publication.</remarks>
    public Task<bool> ExecuteAsync(PreparedImageExportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Image);
        return Task.Run(async () =>
        {
            await WriteImageAsync(request.Image, request.RelativeName, request.OutputRoot, cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken);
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

    /// <summary>Exports an explicitly selected stored frame or authored mip through the same decoder and PNG publisher as the texture pane.</summary>
    /// <param name="file">One loose image file; containers and raw canvases are rejected.</param>
    /// <param name="name">The captured original stem, before the shared subresource suffix.</param>
    /// <param name="directory">The endpoint's planned output directory.</param>
    /// <param name="frameIndex">The zero-based stored frame; zero for DDS textures.</param>
    /// <param name="mipLevel">The zero-based authored mip; zero for ordinary images.</param>
    /// <param name="cancellationToken">Cancels before opening, during decoding and before PNG publication.</param>
    /// <returns>The exact selected pixels after publication, for endpoint metadata reporting.</returns>
    /// <exception cref="NotSupportedException">The source is a container or does not expose the requested kind of subresource.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A requested index is negative or absent.</exception>
    /// <remarks>No fallback to base pixels or generated mips is permitted. The same handle supplies the format probe, selected pixels and metadata.</remarks>
    public static CanvasImage ExecuteLooseSubresource(string file, string name, string directory,
        int frameIndex, int mipLevel, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var outputName = SubresourceName(name, frameIndex, mipLevel);
        using var source = File.OpenRead(file);
        Span<byte> header = stackalloc byte[8];
        var count = source.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        cancellationToken.ThrowIfCancellationRequested();
        if (OmtFile.IsOmt(header[..count]) || OmCvDecoder.IsCanvas(header[..count]))
            throw new NotSupportedException("Frame and mip selection requires one loose image file, not an OMT container or raw canvas.");
        source.Position = 0;
        var prepared = TexturePreviewPreparation.ReadLoose(source, Path.GetFileName(file), mipLevel, frameIndex, cancellationToken);
        return WriteImage(prepared.Image, outputName, directory, cancellationToken);
    }

    /// <summary>Names explicit frame and mip exports identically across the GUI and CLI without changing the source occurrence.</summary>
    /// <param name="name">The original source name or endpoint-planned stem.</param>
    /// <param name="frameIndex">The nonnegative zero-based frame index.</param>
    /// <param name="mipLevel">The nonnegative zero-based authored mip.</param>
    /// <returns>An invariant suffixed stem, without the final PNG extension.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An index is negative.</exception>
    public static string SubresourceName(string name, int frameIndex, int mipLevel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        ArgumentOutOfRangeException.ThrowIfNegative(mipLevel);
        return string.Create(CultureInfo.InvariantCulture, $"{name}.frame-{frameIndex}.mip-{mipLevel}");
    }

    /// <summary>Reserves the original name and retains the source extension on an admitted loose-file collision.</summary>
    /// <param name="name">The endpoint's original display or file stem.</param>
    /// <param name="sourcePath">The original source path supplying a collision suffix.</param>
    /// <param name="directory">The planned destination; equal names in other folders remain independent.</param>
    /// <param name="taken">The endpoint's ordered batch-local name set.</param>
    /// <param name="appendExtensionOnCollision">Whether this occurrence uses the loose-file suffix policy.</param>
    /// <returns>The unchanged first name, its original extension on a later loose collision, or an ordinal suffix when that fallback is already reserved.</returns>
    /// <remarks>Every returned loose name is reserved before decoding, including failed decodes. Reservations
    /// use the caller's comparer and remain independent across destination directories. Prepared GUI captures
    /// bypass this reservation, and container duplicates retain their overwrite behavior.</remarks>
    public static string PlanName(string name, string sourcePath, string directory,
        HashSet<string> taken, bool appendExtensionOnCollision)
    {
        if (taken.Add(Path.Combine(directory, name)) || !appendExtensionOnCollision) return name;

        var fallback = name + Path.GetExtension(sourcePath);
        var candidate = fallback;
        long ordinal = 2;
        while (!taken.Add(Path.Combine(directory, candidate)))
        {
            candidate = string.Create(CultureInfo.InvariantCulture, $"{fallback}-{ordinal}");
            ordinal++;
        }
        return candidate;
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
            preparedName = SubresourceName(item.Name, subresource.FrameIndex, subresource.MipLevel);
            if (request.PreparedImage is null)
                throw new ArgumentException("A displayed frame or mip export requires its captured pixels.", nameof(request));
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
