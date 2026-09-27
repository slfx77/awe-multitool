using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Canvas;
using System.Runtime.InteropServices;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Tga;
using SixLabors.ImageSharp.PixelFormats;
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
///         ImageSharp reads every format in the corpus except DDS, which <see cref="DdsFile" /> covers, so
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
    /// <exception cref="ImageFormatException">The ordinary image format is unsupported or malformed.</exception>
    public static CanvasImage Decode(string path) => Decode(path, CancellationToken.None);

    /// <summary>Decodes the first ordinary frame or DDS top mip through cancellable shared processing.</summary>
    /// <param name="path">The source file whose signature determines its format.</param>
    /// <param name="cancellationToken">Cancels before opening, during decoding and before returning pixels.</param>
    /// <returns>Owned full-resolution RGBA pixels; DDS preserves its source bit depth.</returns>
    /// <exception cref="OperationCanceledException">The caller canceled the source operation.</exception>
    /// <exception cref="IOException">The source cannot be read.</exception>
    /// <exception cref="ImageFormatException">The ordinary first frame is malformed or unsupported.</exception>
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
    /// <param name="input">A readable seekable input owned by the enclosing decode call, positioned at its first byte.</param>
    /// <param name="name">The source label used only for DDS diagnostics.</param>
    /// <param name="token">Cancels sniffing, decoding and return of obsolete pixels.</param>
    /// <returns>Full-resolution pixels without a second copy of the shared decoder's owned array.</returns>
    /// <remarks>The managed RGBA representation bounds admission. Workflow-specific preview or thumbnail
    /// limits remain at their callers; conversion does not inherit thumbnail dimensions.</remarks>
    private static CanvasImage DecodeStream(Stream input, string name, CancellationToken token)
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
    /// <exception cref="ArgumentNullException">The path is null.</exception>
    public static CanvasInfo? Identify(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[128];
            var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);

            if (DdsFile.IsDds(header[..read]))
            {
                // Reported DDS metadata depends on the fixed header; pixel pitch is used only during decoding.
                var surface = DdsFile.ReadInfo(header[..read], Path.GetFileName(path));
                return new CanvasInfo(
                    surface.Width, surface.Height, surface.Depth,
                    surface.HasAlpha ? TransparencyKind.AlphaChannel : TransparencyKind.None);
            }

            stream.Position = 0;
            var identified = Image.Identify(stream);
            var alpha = identified.PixelType.AlphaRepresentation;
            // Some decoders expose declared alpha only in their format metadata.
            // CanvasInfo records that header mechanism, not whether decoded pixels actually use it.
            var transparency = alpha is not (null or PixelAlphaRepresentation.None)
                ? TransparencyKind.AlphaChannel : TransparencyKind.None;
            if (identified.Metadata.DecodedImageFormat is PngFormat &&
                identified.Metadata.TryGetFormatMetadata(PngFormat.Instance, out var png) && png is not null)
            {
                var declared = ReadPngTransparency(png);
                if (declared != TransparencyKind.None) transparency = declared;
            }
            else if (alpha is null && identified.Metadata.DecodedImageFormat is TgaFormat &&
                identified.Metadata.TryGetFormatMetadata(TgaFormat.Instance, out var tga) &&
                tga is { AlphaChannelBits: > 0 })
            {
                transparency = TransparencyKind.AlphaChannel;
            }
            return new CanvasInfo(
                identified.Width,
                identified.Height,
                identified.PixelType.BitsPerPixel,
                transparency);
        }
        catch (Exception ex) when (IsDecodeFailure(ex))
        {
            return null;
        }
    }

    /// <summary>Reads channel, color-key, and palette transparency from identified PNG metadata without decoding image pixels.</summary>
    /// <param name="metadata">The metadata supplied by the sniffed PNG decoder.</param>
    /// <returns>The declared alpha or color-key mechanism, or none when the metadata supplies no transparent entry.</returns>
    /// <remarks>
    /// Palette inspection is limited to the decoder's color table, at most 256 entries for valid PNG input.
    /// The API does not distinguish an all-opaque tRNS table from an absent tRNS chunk; both supply no transparent entry.
    /// </remarks>
    private static TransparencyKind ReadPngTransparency(PngMetadata metadata)
    {
        if (metadata.ColorType is PngColorType.RgbWithAlpha or PngColorType.GrayscaleWithAlpha)
            return TransparencyKind.AlphaChannel;
        if (metadata.ColorType is PngColorType.Rgb or PngColorType.Grayscale && metadata.TransparentColor is not null)
            return TransparencyKind.ColorKey;
        if (metadata.ColorType != PngColorType.Palette || metadata.ColorTable is not { } palette)
            return TransparencyKind.None;

        var transparency = TransparencyKind.None;
        foreach (var color in palette.Span)
        {
            var alpha = color.ToPixel<Rgba32>().A;
            if (alpha is > 0 and < 255) return TransparencyKind.AlphaChannel;
            if (alpha == 0) transparency = TransparencyKind.ColorKey;
        }
        return transparency;
    }

    /// <summary>PNG bytes, passed through untouched when the file already is one.</summary>
    /// <param name="path">The source image whose exact bytes are decoded.</param>
    /// <param name="content">Optional same-read fingerprint, borrowed without retention.</param>
    public static EncodedTexture Encode(string path, SourceReadFingerprint? content = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var name = Path.GetFileName(path);
        var bytes = SourceFileRead.ReadAllBytes(path, content);

        if (ImageWriter.IsPng(bytes))
        {
            var identified = Image.Identify(bytes);

            // A PNG whose header rules out alpha needs no decode at all, which is every one of the
            // 128 loose textures the first game ships.
            if (!ImageWriter.PngDeclaresAlpha(bytes))
            {
                return new EncodedTexture(bytes, identified.Width, identified.Height, false, false);
            }

            var (any, soft) = MeasureAlpha(bytes);
            return new EncodedTexture(bytes, identified.Width, identified.Height, any, soft);
        }

        if (DdsFile.IsDds(bytes))
        {
            var surface = DdsFile.Parse(bytes, name);

            // Measured on the decoded pixels, which are already in hand — passing them to the
            // encoded-bytes overload would hand raw RGBA to an image decoder.
            var (any, soft) = MeasureDecodedAlpha(surface.Rgba);
            return new EncodedTexture(
                ImageWriter.WritePngToMemory(surface.Width, surface.Height, surface.Rgba),
                surface.Width, surface.Height, any, soft);
        }

        var png = ImageWriter.EnsurePng(bytes);
        var source = Image.Identify(bytes);
        var measured = MeasureAlpha(png);
        return new EncodedTexture(png, source.Width, source.Height, measured.Any, measured.Soft);
    }

    /// <summary>
    ///     Whether an exception means "these bytes are not a readable image" rather than a defect.
    /// </summary>
    /// <remarks>
    ///     ImageSharp's <see cref="UnknownImageFormatException" /> and
    ///     <see cref="InvalidImageContentException" /> derive from <see cref="ImageFormatException" />,
    ///     which derives from <see cref="Exception" /> and from nothing else this codebase catches.
    ///     Spelling that out once, here, is what stops a catch filter elsewhere from silently missing
    ///     them — which is exactly what happened in <c>GameTextureLibrary</c>, where one Paint Shop Pro
    ///     file under a <c>.png</c> name ended every mesh conversion.
    /// </remarks>
    public static bool IsDecodeFailure(Exception exception)
    {
        return exception is not ArgumentNullException &&
               exception is ImageFormatException or InvalidDataException or NotSupportedException
                   or IOException or UnauthorizedAccessException
                   or ArgumentException or OverflowException or IndexOutOfRangeException;
    }

    /// <summary>One pass answering both alpha questions at once.</summary>
    private static (bool Any, bool Soft) MeasureAlpha(byte[] encoded)
    {
        using var image = Image.Load<Rgba32>(encoded);
        var any = false;
        var soft = false;

        image.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < accessor.Height && !soft; y++)
            {
                foreach (ref var pixel in accessor.GetRowSpan(y))
                {
                    if (pixel.A == 255)
                    {
                        continue;
                    }

                    any = true;
                    if (pixel.A != 0)
                    {
                        soft = true;
                        break;
                    }
                }
            }
        });

        return (any, soft);
    }

    /// <summary>The same measurement over decoded pixels already in hand.</summary>
    private static (bool Any, bool Soft) MeasureDecodedAlpha(ReadOnlySpan<byte> rgba)
    {
        var any = false;
        for (var i = 3; i < rgba.Length; i += 4)
        {
            if (rgba[i] == 255)
            {
                continue;
            }

            any = true;
            if (rgba[i] != 0)
            {
                return (true, true);
            }
        }

        return (any, false);
    }
}
