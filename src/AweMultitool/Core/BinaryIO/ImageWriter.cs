using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;

namespace AweMultitool.Core.BinaryIO;

/// <summary>The single PNG writer. Every image path in the tool funnels through here.</summary>
public static class ImageWriter
{
    public static void WritePng(string outputPath, int width, int height, byte[] rgbaPixels)
    {
        ArgumentNullException.ThrowIfNull(rgbaPixels);

        var expected = (long)width * height * 4;
        if (rgbaPixels.Length != expected)
        {
            throw new ArgumentException(
                $"Expected {expected} bytes of RGBA for a {width}x{height} image, got {rgbaPixels.Length}.",
                nameof(rgbaPixels));
        }

        using var image = Image.LoadPixelData<Rgba32>(rgbaPixels, width, height);
        var directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        image.SaveAsPng(outputPath);
    }

    public static byte[] WritePngToMemory(int width, int height, byte[] rgbaPixels)
    {
        ArgumentNullException.ThrowIfNull(rgbaPixels);
        using var image = Image.LoadPixelData<Rgba32>(rgbaPixels, width, height);
        using var buffer = new MemoryStream();
        image.SaveAsPng(buffer);
        return buffer.ToArray();
    }

    /// <summary>
    ///     Returns an encoded image as PNG bytes, re-encoding it if it is in some other format.
    /// </summary>
    /// <remarks>
    ///     The game ships one texture, <c>png/yokspy.png</c>, that is a Windows bitmap under a <c>.png</c>
    ///     name. glTF accepts only a handful of formats, so trusting the extension produces a file that
    ///     fails to load rather than one that looks wrong.
    /// </remarks>
    public static byte[] EnsurePng(byte[] encoded)
    {
        ArgumentNullException.ThrowIfNull(encoded);

        if (IsPng(encoded))
        {
            return encoded;
        }

        using var image = Image.Load(encoded);
        using var buffer = new MemoryStream();
        image.SaveAsPng(buffer);
        return buffer.ToArray();
    }

    /// <summary>
    ///     Re-encodes an image with its alpha replaced by its own brightness, so a black background
    ///     becomes transparent.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The game blends its effect art additively, where a black texel adds nothing and so
    ///         disappears. glTF has no additive mode, so a file exported for other tools has to carry that
    ///         transparency in the image instead. Alpha is taken as the largest of the three channels
    ///         rather than a luminance average, which keeps saturated colours at full strength — a pure
    ///         green texel is fully lit, not 59% of one.
    ///     </para>
    ///     <para>
    ///         The result is exact where the art is black and an approximation where it is bright, since
    ///         blending mixes with the background where the game would add to it. Only the exported file
    ///         uses this; the tool's own viewer blends additively and matches the game exactly.
    ///     </para>
    /// </remarks>
    public static byte[] BakeBrightnessIntoAlpha(byte[] encoded)
    {
        ArgumentNullException.ThrowIfNull(encoded);

        using var image = Image.Load<Rgba32>(encoded);
        image.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < accessor.Height; y++)
            {
                foreach (ref var pixel in accessor.GetRowSpan(y))
                {
                    pixel.A = Math.Max(pixel.R, Math.Max(pixel.G, pixel.B));
                }
            }
        });

        // Encoded explicitly as RGBA. These textures ship as palette PNGs, and the encoder
        // otherwise preserves that colour type from the source metadata — writing an indexed image
        // with no transparency and silently discarding the alpha just computed.
        using var buffer = new MemoryStream();
        image.SaveAsPng(buffer, new PngEncoder { ColorType = PngColorType.RgbWithAlpha });
        return buffer.ToArray();
    }

    public static bool IsPng(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
        return data.Length >= signature.Length && data[..signature.Length].SequenceEqual(signature);
    }

    /// <summary>
    ///     Whether a PNG's header allows for a pixel that is not fully opaque: colour type 4 or 6, or a
    ///     <c>tRNS</c> chunk on a type 0, 2 or 3 image.
    /// </summary>
    /// <remarks>
    ///     Conservative in the safe direction — false means definitively opaque, true means "decode to
    ///     find out". This is what lets a loose PNG reach the model pipeline without being decoded at
    ///     all: all 128 in the first game are opaque truecolour, so all 128 take the false branch.
    ///     Anything that is not a well-formed PNG is reported as possibly transparent, so the caller
    ///     falls through to a real decode rather than trusting a header this could not read.
    /// </remarks>
    public static bool PngDeclaresAlpha(ReadOnlySpan<byte> png)
    {
        // 8-byte signature, then IHDR: length, tag, width, height, bit depth, colour type.
        if (!IsPng(png) || png.Length < 26 || !BigEndian.TagEquals(png, 12, "IHDR"))
        {
            return true;
        }

        var colourType = png[25];
        if (colourType is 4 or 6)
        {
            return true;
        }

        // Walk the chunk list for tRNS, which makes one palette entry or one colour see-through.
        var p = 8;
        while (BigEndian.IsRangeWithin(p, 8, png.Length))
        {
            var length = BigEndian.U32(png, p);
            var tag = BigEndian.Tag(png, p + 4);
            if (tag == "tRNS")
            {
                return true;
            }

            if (tag == "IDAT" || tag == "IEND")
            {
                return false;
            }

            // Length, tag, payload, CRC. A chunk claiming more than the file holds is malformed, so
            // fall back to the safe answer rather than reading past the end.
            if (length > int.MaxValue - 12 || !BigEndian.IsRangeWithin(p, 12L + length, png.Length))
            {
                return true;
            }

            p += 12 + (int)length;
        }

        return true;
    }

    /// <summary>
    ///     Whether an encoded image contains a pixel that is not fully opaque.
    /// </summary>
    /// <remarks>
    ///     This decides whether a material needs alpha testing. Assuming transparency instead is not a
    ///     safe default: alpha testing cannot anti-alias, so an opaque texture drawn through it gains
    ///     jagged edges everywhere the mesh crosses itself.
    /// </remarks>
    public static bool HasTransparentPixel(byte[] encoded)
    {
        ArgumentNullException.ThrowIfNull(encoded);

        using var image = Image.Load<Rgba32>(encoded);
        var transparent = false;

        image.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < accessor.Height && !transparent; y++)
            {
                foreach (ref var pixel in accessor.GetRowSpan(y))
                {
                    if (pixel.A < 255)
                    {
                        transparent = true;
                        break;
                    }
                }
            }
        });

        return transparent;
    }
}