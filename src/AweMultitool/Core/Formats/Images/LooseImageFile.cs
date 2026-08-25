using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Canvas;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.PixelFormats;

namespace AweMultitool.Core.Formats.Images;

/// <summary>
/// An image in the form its store already held it, plus the two facts a material needs.
/// </summary>
/// <param name="Png">
/// PNG bytes. For a loose PNG these are the file's own bytes untouched, so the decode the model
/// pipeline would otherwise pay for never happens.
/// </param>
/// <param name="HasTransparency">
/// Measured, not declared: some pixel is not fully opaque. Assuming it instead costs a texture its
/// anti-aliasing, because alpha testing cannot anti-alias.
/// </param>
/// <param name="HasSoftAlpha">
/// Measured: some pixel's alpha is strictly between 0 and 255. False for every OMT canvas by
/// construction, and that is the difference between a texture that alpha-tests correctly and one
/// that must blend.
/// </param>
public sealed record EncodedTexture(
    byte[] Png, int Width, int Height, bool HasTransparency, bool HasSoftAlpha);

/// <summary>
/// Reads a loose image file in any format the corpus ships.
/// </summary>
/// <remarks>
/// <para>
/// The format is sniffed, never taken from the extension, for two reasons both drawn from real
/// files: <c>png/yokspy.png</c> is a Windows bitmap under a <c>.png</c> name, and generation 3
/// renames ordinary JPEG and Targa to <c>.sbg</c> and <c>.sba</c>.
/// </para>
/// <para>
/// ImageSharp reads every format in the corpus except DDS, which <see cref="DdsFile"/> covers, so
/// this class is a branch and no codec of its own.
/// </para>
/// </remarks>
public static class LooseImageFile
{
    /// <summary>Decodes a file to straight RGBA.</summary>
    public static CanvasImage Decode(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Decode(File.ReadAllBytes(path), Path.GetFileName(path));
    }

    /// <summary>Decodes encoded bytes to straight RGBA.</summary>
    public static CanvasImage Decode(byte[] bytes, string name = "image")
    {
        ArgumentNullException.ThrowIfNull(bytes);

        if (DdsFile.IsDds(bytes))
        {
            return DdsFile.Parse(bytes, name);
        }

        using var image = Image.Load<Rgba32>(bytes);
        var rgba = new byte[image.Width * image.Height * 4];
        image.CopyPixelDataTo(rgba);
        return new CanvasImage(image.Width, image.Height, 32, rgba);
    }

    /// <summary>
    /// Header facts only, or null when nothing will identify the file.
    /// </summary>
    public static CanvasInfo? Identify(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        try
        {
            var bytes = File.ReadAllBytes(path);

            if (DdsFile.IsDds(bytes))
            {
                var surface = DdsFile.ReadInfo(bytes, Path.GetFileName(path));
                return new CanvasInfo(
                    surface.Width, surface.Height, surface.Depth,
                    surface.HasAlpha ? TransparencyKind.AlphaChannel : TransparencyKind.None);
            }

            var identified = Image.Identify(bytes);
            return new CanvasInfo(
                identified.Width,
                identified.Height,
                identified.PixelType.BitsPerPixel,
                identified.PixelType.AlphaRepresentation is null or PixelAlphaRepresentation.None
                    ? TransparencyKind.None
                    : TransparencyKind.AlphaChannel);
        }
        catch (Exception ex) when (IsDecodeFailure(ex))
        {
            return null;
        }
    }

    /// <summary>PNG bytes, passed through untouched when the file already is one.</summary>
    public static EncodedTexture Encode(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var name = Path.GetFileName(path);
        var bytes = File.ReadAllBytes(path);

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
    /// Whether an exception means "these bytes are not a readable image" rather than a defect.
    /// </summary>
    /// <remarks>
    /// ImageSharp's <see cref="UnknownImageFormatException"/> and
    /// <see cref="InvalidImageContentException"/> derive from <see cref="ImageFormatException"/>,
    /// which derives from <see cref="Exception"/> and from nothing else this codebase catches.
    /// Spelling that out once, here, is what stops a catch filter elsewhere from silently missing
    /// them — which is exactly what happened in <c>GameTextureLibrary</c>, where one Paint Shop Pro
    /// file under a <c>.png</c> name ended every mesh conversion.
    /// </remarks>
    public static bool IsDecodeFailure(Exception exception) =>
        exception is not ArgumentNullException &&
        exception is ImageFormatException or InvalidDataException or NotSupportedException
                  or IOException or UnauthorizedAccessException
                  or ArgumentException or OverflowException or IndexOutOfRangeException;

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
