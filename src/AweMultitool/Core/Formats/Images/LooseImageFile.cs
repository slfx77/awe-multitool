using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Canvas;
using System.Runtime.InteropServices;
using Slfx77.Multitool.Media.IO;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Formats.Images;

/// <summary>
///     Reads a loose image file in any format the corpus ships.
/// </summary>
/// <remarks>
///     <para>
///         The format is sniffed, never taken from the extension, for two reasons both drawn from real
///         files: <c>png/yokspy.png</c> is a Windows bitmap under a <c>.png</c> name, and generation 3
///         renames ordinary JPEG and Targa to <c>.sbg</c> and <c>.sba</c>.
///     </para>
///     <para>
///         Shared reads every ordinary format in the corpus; DDS, is covered by <see cref="DdsFile" />, so
///         this class is a branch and no codec of its own.
///     </para>
/// </remarks>
public static class LooseImageFile
{
    /// <summary>Decodes a file to straight RGBA without staging its complete encoded payload.</summary>
    /// <param name="path">The source file; its contents determine the format regardless of its extension.</param>
    /// <returns>Owned decoded pixels; DDS retains its declared source bit depth.</returns>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="InvalidDataException">The ordinary image format is unsupported or malformed.</exception>
    public static CanvasImage Decode(string path) => Decode(path, CancellationToken.None);

    /// <summary>Decodes the first ordinary frame or DDS top mip through cancellable shared processing.</summary>
    /// <param name="path">The source file whose signature determines its format.</param>
    /// <param name="cancellationToken">Cancels before opening, during decoding and before returning pixels.</param>
    /// <returns>Owned full-resolution RGBA pixels; DDS preserves its source bit depth.</returns>
    /// <exception cref="OperationCanceledException">The caller canceled the source operation.</exception>
    /// <exception cref="IOException">The source cannot be read.</exception>
    /// <exception cref="InvalidDataException">The ordinary first frame is malformed or unsupported.</exception>
    public static CanvasImage Decode(string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = File.OpenRead(path);
        return DecodeStream(stream, Path.GetFileName(path), cancellationToken);
    }

    /// <summary>Decodes encoded bytes to straight RGBA.</summary>
    public static CanvasImage Decode(byte[] bytes, string name = "image") => Decode(bytes, name, CancellationToken.None);

    /// <summary>Borrows encoded bytes while decoding one ordinary frame or DDS top mip.</summary>
    /// <param name="bytes">Unchanged encoded input, borrowed until decoding returns.</param>
    /// <param name="name">The source label used only in DDS diagnostics.</param>
    /// <param name="cancellationToken">Cancels metadata, decoder reads and pixel conversion.</param>
    /// <returns>Independent full-resolution straight RGBA pixels.</returns>
    /// <exception cref="ArgumentNullException">The encoded buffer is null.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled decoding.</exception>
    public static CanvasImage Decode(byte[] bytes, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = new MemoryStream(bytes, writable: false);
        return DecodeStream(stream, name, cancellationToken);
    }

    /// <summary>Retains DDS interpretation while ordinary pixels come from the shared first-frame decoder.</summary>
    /// <param name="input">A borrowed readable seekable input positioned at its first byte and left open.</param>
    /// <param name="name">The source label used only for DDS diagnostics.</param>
    /// <param name="token">Cancels sniffing, decoding and return of obsolete pixels.</param>
    /// <returns>Full-resolution pixels without a second copy of the shared decoder's owned array.</returns>
    /// <remarks>The managed RGBA representation bounds admission. Workflow-specific preview or thumbnail
    /// limits remain at their callers; conversion does not inherit thumbnail dimensions.</remarks>
    internal static CanvasImage DecodeStream(Stream input, string name, CancellationToken token)
    {
        Span<byte> magic = stackalloc byte[4];
        token.ThrowIfCancellationRequested();
        var read = input.ReadAtLeast(magic, magic.Length, throwOnEndOfStream: false);
        token.ThrowIfCancellationRequested();
        input.Position = 0;
        if (DdsFile.IsDds(magic[..read])) return DdsFile.Parse(input, name, token);

        var image = ImageFrameDecoder.Decode(input, Array.MaxLength / 4, int.MaxValue, token);
        var rgba = MemoryMarshal.TryGetArray(image.Pixels, out var buffer) &&
            buffer.Offset == 0 && buffer.Count == buffer.Array!.Length ? buffer.Array : image.Pixels.ToArray();
        token.ThrowIfCancellationRequested();
        return new CanvasImage(image.Width, image.Height, 32, rgba);
    }

    /// <summary>
    ///     Reads header facts without staging the complete encoded file, or returns null when it cannot be identified.
    /// </summary>
    /// <param name="path">The source file, identified by its contents.</param>
    /// <returns>Declared dimensions, source bit depth and transparency mechanism, without decoded pixels.</returns>
    /// <remarks>Only the first frame is identified. Format metadata remains enabled for declared bit depth,
    /// PNG transparency keys and palettes, and TGA alpha bits. This probe does not determine an animation's
    /// total frame count or require later frames to be traversable.</remarks>
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    public static CanvasInfo? Identify(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[148];
            var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);

            if (DdsFile.IsDds(header[..read]))
            {
                // DX10 metadata includes its extension; no DDS pixel payload is needed for identification.
                var surface = DdsFile.ReadInfo(header[..read], Path.GetFileName(path));
                return new CanvasInfo(
                    surface.Width, surface.Height, surface.Depth,
                    surface.HasAlpha ? TransparencyKind.AlphaChannel : TransparencyKind.None);
            }

            stream.Position = 0;
            var identified = ImageFrameDecoder.IdentifyHeader(stream);
            var transparency = identified.Transparency switch
            {
                ImageHeaderTransparency.AlphaChannel => TransparencyKind.AlphaChannel,
                ImageHeaderTransparency.ColorKey => TransparencyKind.ColorKey,
                _ => TransparencyKind.None
            };
            return new CanvasInfo(identified.Width, identified.Height, identified.BitsPerPixel, transparency);
        }
        catch (Exception ex) when (IsDecodeFailure(ex))
        {
            return null;
        }
    }

    /// <summary>PNG bytes, passed through untouched when the file already is one.</summary>
    /// <param name="path">The source image whose exact bytes are decoded.</param>
    /// <param name="content">Optional same-read fingerprint, borrowed without retention.</param>
    public static EncodedTexture Encode(string path, SourceReadFingerprint? content = null) =>
        Encode(path, content, CancellationToken.None);

    /// <summary>Prepares model artwork with cancellable reads, PNG normalization and pixel-alpha analysis.</summary>
    /// <param name="path">The source image, sniffed by content and opened once.</param>
    /// <param name="content">Optional same-read fingerprint retained by the caller.</param>
    /// <param name="cancellationToken">Cancels before opening, between reads and during image processing.</param>
    /// <returns>Original PNG bytes or normalized PNG with full dimensions and first-frame alpha facts.</returns>
    /// <remarks>Only the result's complete PNG is retained; other encoded formats are decoded from the opened file.
    /// PNG fingerprints retain the original complete-file transcript. Other formats record actual decoder reads,
    /// including DDS's selected top mip, under Shared's observed-read transcript schema. Existing multi-frame
    /// normalization and PNG metadata passthrough are preserved; thumbnail policy is not applied.</remarks>
    /// <exception cref="OperationCanceledException">The request or fingerprint lifetime is canceled.</exception>
    public static EncodedTexture Encode(string path, SourceReadFingerprint? content,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        cancellationToken.ThrowIfCancellationRequested();
        content?.ThrowIfCancellationRequested();
        var fullPath = Path.GetFullPath(path);
        using var input = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 1, FileOptions.SequentialScan);
        Span<byte> signature = stackalloc byte[8];
        var read = input.ReadAtLeast(signature, signature.Length, throwOnEndOfStream: false);
        cancellationToken.ThrowIfCancellationRequested();
        content?.ThrowIfCancellationRequested();
        input.Position = 0;
        EncodedTexture result;
        if (PngExporter.IsPng(signature[..read]))
        {
            var png = SourceFileRead.ReadRemainingBytes(input, fullPath, Array.MaxLength, content, cancellationToken);
            result = EncodeBytes(png, Path.GetFileName(path), cancellationToken);
        }
        else
        {
            // Observe only the bytes actually consumed by the decoder. Disposal closes the transcript
            // entry before callers can complete it, while the enclosing operation owns the file handle.
            using var observed = content?.ObserveReads(fullPath, input, leaveOpen: true);
            var source = observed ?? input;
            result = DdsFile.IsDds(signature[..read])
                ? EncodeDds(source, Path.GetFileName(path), cancellationToken)
                : DescribePng(PngExporter.EnsurePng(source, cancellationToken), cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        content?.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Normalizes a borrowed retained-source image without copying non-PNG encoded input into memory.</summary>
    /// <param name="source">A readable, seekable, stable complete image, positioned at its first byte.</param>
    /// <param name="name">The source label used in DDS diagnostics.</param>
    /// <param name="token">Cancels signature reads, normalization and pixel-alpha analysis.</param>
    /// <returns>Owned complete PNG bytes and root-frame alpha facts; existing PNG bytes remain exact.</returns>
    /// <remarks>The caller retains the source through completion and admits decoded image storage beforehand.
    /// The cursor is consumed but left open. Complete output PNG bytes and decoded pixels still require memory.</remarks>
    /// <exception cref="ArgumentException">The source cannot be read or sought, or does not begin at zero.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled preparation.</exception>
    internal static EncodedTexture EncodeStream(Stream source, string name, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead || !source.CanSeek || source.Position != 0)
            throw new ArgumentException("Texture normalization requires a readable seekable image at its start.", nameof(source));
        token.ThrowIfCancellationRequested();
        Span<byte> signature = stackalloc byte[8];
        var read = source.ReadAtLeast(signature, signature.Length, throwOnEndOfStream: false);
        token.ThrowIfCancellationRequested();
        source.Position = 0;
        if (PngExporter.IsPng(signature[..read]))
            return EncodeBytes(SourceFileRead.ReadRemainingBytes(source, name, Array.MaxLength,
                cancellationToken: token), name, token);
        return DdsFile.IsDds(signature[..read])
            ? EncodeDds(source, name, token)
            : DescribePng(PngExporter.EnsurePng(source, token), token);
    }

    /// <summary>Retains DDS interpretation and delegates ordinary normalization and alpha facts to Shared.</summary>
    /// <param name="bytes">Encoded source bytes borrowed without mutation.</param>
    /// <param name="name">The source label used in DDS diagnostics.</param>
    /// <param name="token">Cancels metadata, decoding, normalization and alpha analysis.</param>
    /// <returns>PNG artwork with original dimensions and measured root-frame transparency.</returns>
    internal static EncodedTexture EncodeBytes(byte[] bytes, string name, CancellationToken token)
    {
        using var source = new MemoryStream(bytes, writable: false);
        if (DdsFile.IsDds(bytes))
            return EncodeDds(source, name, token);

        var info = IdentifyFirstFrame(source, token);
        token.ThrowIfCancellationRequested();
        if (ImageWriter.IsPng(bytes) && !ImageWriter.PngDeclaresAlpha(bytes))
            return new EncodedTexture(bytes, info.Width, info.Height, false, false);

        var png = PngExporter.EnsurePng(bytes, token);
        var facts = ImageAlphaAnalyzer.AnalyzeEncoded(png, token);
        return new EncodedTexture(png, info.Width, info.Height, facts.HasTransparency, facts.HasSoftAlpha);
    }

    /// <summary>Decodes the selected DDS surface without materializing its encoded source or later mip payloads.</summary>
    /// <param name="source">Borrowed readable, seekable DDS input at its first byte.</param>
    /// <param name="name">The source label used in DDS diagnostics.</param>
    /// <param name="token">Cancels DDS reads, pixel interpretation, alpha analysis and PNG encoding.</param>
    /// <returns>The owned top-mip PNG and measured pixel-alpha facts.</returns>
    private static EncodedTexture EncodeDds(Stream source, string name, CancellationToken token)
    {
        var surface = DdsFile.Parse(source, name, token);
        var alpha = ImageAlphaAnalyzer.Analyze(surface.Rgba, token);
        return new EncodedTexture(
            PngExporter.Encode(new Slfx77.Multitool.Core.Media.DecodedImage(
                surface.Width, surface.Height, surface.Rgba), token),
            surface.Width, surface.Height, alpha.HasTransparency, alpha.HasSoftAlpha);
    }

    /// <summary>Measures the complete normalized PNG's root frame without restricting its stored animation frames.</summary>
    /// <param name="png">Owned complete PNG from Shared's full-frame normalization.</param>
    /// <param name="token">Cancels metadata reads and pixel-alpha analysis.</param>
    /// <returns>The same owned PNG with first-frame dimensions and transparency facts.</returns>
    private static EncodedTexture DescribePng(byte[] png, CancellationToken token)
    {
        using var source = new MemoryStream(png, writable: false);
        var info = IdentifyFirstFrame(source, token);
        var alpha = ImageAlphaAnalyzer.AnalyzeEncoded(png, token);
        return new EncodedTexture(png, info.Width, info.Height, alpha.HasTransparency, alpha.HasSoftAlpha);
    }

    /// <summary>Identifies root-frame dimensions without traversing animation metadata or allocating decoded pixels.</summary>
    /// <param name="source">The caller-owned readable image stream at its first byte; its incoming cursor is restored.</param>
    /// <param name="cancellationToken">Cancels metadata reads and prevents publication after cancellation.</param>
    /// <returns>The same first-frame header facts used by loose-file metadata inspection.</returns>
    /// <exception cref="InvalidDataException">The first image header is malformed or unsupported.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled metadata inspection.</exception>
    internal static ImageHeaderInfo IdentifyFirstFrame(Stream source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var info = ImageFrameDecoder.IdentifyHeader(source, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return info;
    }

    /// <summary>
    ///     Whether an exception means "these bytes are not a readable image" rather than a defect.
    /// </summary>
    /// <remarks>
    ///     Shared reports malformed or unrecognized encoded data as InvalidDataException, and unsupported
    ///     capabilities as NotSupportedException. Keep I/O failures eligible for the existing optional-art
    ///     recovery path; cancellation and caller programming errors still propagate.
    /// </remarks>
    public static bool IsDecodeFailure(Exception exception)
    {
        return exception is not ArgumentNullException &&
               exception is InvalidDataException or NotSupportedException
                   or IOException or UnauthorizedAccessException
                   or ArgumentException or OverflowException or IndexOutOfRangeException;
    }

}
