using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace JimmyPCTool.Core.BinaryIO;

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
    /// Returns an encoded image as PNG bytes, re-encoding it if it is in some other format.
    /// </summary>
    /// <remarks>
    /// The game ships one texture, <c>png/yokspy.png</c>, that is a Windows bitmap under a <c>.png</c>
    /// name. glTF accepts only a handful of formats, so trusting the extension produces a file that
    /// fails to load rather than one that looks wrong.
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

    public static bool IsPng(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
        return data.Length >= signature.Length && data[..signature.Length].SequenceEqual(signature);
    }

    /// <summary>
    /// Whether an encoded image contains a pixel that is not fully opaque.
    /// </summary>
    /// <remarks>
    /// This decides whether a material needs alpha testing. Assuming transparency instead is not a
    /// safe default: alpha testing cannot anti-alias, so an opaque texture drawn through it gains
    /// jagged edges everywhere the mesh crosses itself.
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
