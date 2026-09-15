using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.BinaryIO;

/// <summary>Preserves AWE image APIs while sharing PNG encoding and normalization.</summary>
public static class ImageWriter
{
    /// <summary>Writes RGBA pixels as a PNG, replacing output only after encoding succeeds.</summary>
    /// <param name="outputPath">The output path, including its filename.</param>
    /// <param name="width">Positive image width.</param>
    /// <param name="height">Positive image height.</param>
    /// <param name="rgbaPixels">Exactly width times height times four RGBA bytes.</param>
    public static void WritePng(string outputPath, int width, int height, byte[] rgbaPixels) =>
        PngExporter.WritePng(outputPath, width, height, rgbaPixels);

    /// <summary>Encodes RGBA pixels into an owned PNG byte array.</summary>
    /// <param name="width">Positive image width.</param>
    /// <param name="height">Positive image height.</param>
    /// <param name="rgbaPixels">At least width times height times four RGBA bytes.</param>
    /// <returns>The encoded image.</returns>
    public static byte[] WritePngToMemory(int width, int height, byte[] rgbaPixels) =>
        PngExporter.WritePngToMemory(width, height, rgbaPixels);

    /// <summary>Retains PNG input or re-encodes another recognized format without trusting its extension.</summary>
    /// <param name="encoded">The source image bytes.</param>
    /// <returns>The original PNG array or a newly encoded PNG.</returns>
    public static byte[] EnsurePng(byte[] encoded) => PngExporter.EnsurePng(encoded);

    /// <summary>Approximates additive art for interchange export by setting alpha to the largest RGB channel.</summary>
    /// <param name="encoded">The source image, which remains unchanged.</param>
    /// <returns>An RGBA PNG with brightness-derived alpha.</returns>
    public static byte[] BakeBrightnessIntoAlpha(byte[] encoded) => PngExporter.BakeBrightnessIntoAlpha(encoded);

    /// <summary>Recognizes the complete eight-byte PNG signature.</summary>
    /// <param name="data">The source bytes.</param>
    /// <returns>Whether the PNG signature is present.</returns>
    public static bool IsPng(ReadOnlySpan<byte> data) => PngExporter.IsPng(data);

    /// <summary>Checks headers for possible transparency, treating uncertain input conservatively.</summary>
    /// <param name="png">The encoded image.</param>
    /// <returns>Whether decoding is needed to determine pixel transparency.</returns>
    public static bool PngDeclaresAlpha(ReadOnlySpan<byte> png) => PngExporter.PngDeclaresAlpha(png);

    /// <summary>Decodes an image and determines whether any pixel is not fully opaque.</summary>
    /// <param name="encoded">The source image bytes.</param>
    /// <returns>Whether any pixel has alpha below 255.</returns>
    public static bool HasTransparentPixel(byte[] encoded) => PngExporter.HasTransparentPixel(encoded);
}
