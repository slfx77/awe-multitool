using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Core.Formats.Omt;

/// <summary>
///     Writes one extracted asset to disk, in the layout every other path in the tool uses.
/// </summary>
/// <remarks>
///     Both the CLI verbs and the GUI export through here, which is what keeps their output trees
///     interchangeable rather than merely similar. Paths go through
///     <see cref="ArchiveExtractionPath.Resolve" />, so a chunk name carrying separators or traversal
///     cannot escape the output directory.
/// </remarks>
public static class OmtAssetWriter
{
    /// <summary>Decodes a canvas payload and writes it as PNG.</summary>
    /// <returns>The path written.</returns>
    public static string WriteCanvas(ReadOnlySpan<byte> payload, string name, string directory)
    {
        var image = OmCvDecoder.Decode(payload, name);
        var path = ArchiveExtractionPath.Resolve(directory, name + ".png");
        ImageWriter.WritePng(path, image.Width, image.Height, image.Rgba);
        return path;
    }

    /// <summary>Writes an already-decoded canvas as PNG, for a caller that has the pixels in hand.</summary>
    public static string WriteCanvas(CanvasImage image, string name, string directory)
    {
        ArgumentNullException.ThrowIfNull(image);

        var path = ArchiveExtractionPath.Resolve(directory, name + ".png");
        ImageWriter.WritePng(path, image.Width, image.Height, image.Rgba);
        return path;
    }

    /// <summary>
    ///     Writes a sound payload verbatim. An OMT <c>Wave</c> chunk is already a complete RIFF file, so
    ///     there is nothing to encode.
    /// </summary>
    /// <param name="payload">The complete borrowed payload, kept unchanged until writing returns.</param>
    /// <param name="name">The planned relative sound name without the appended .wav extension.</param>
    /// <param name="directory">The output root enforced by the existing extraction-path rules.</param>
    /// <returns>The path written, retaining the existing overwrite behavior.</returns>
    /// <exception cref="IOException">Directory creation or the raw write fails.</exception>
    public static string WriteWave(ReadOnlySpan<byte> payload, string name, string directory)
    {
        var path = ArchiveExtractionPath.Resolve(directory, name + ".wav");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, payload);
        return path;
    }

    /// <summary>
    ///     Writes a carved payload: canvases decoded to PNG so they are viewable, everything else raw.
    /// </summary>
    public static string WriteCarved(ReadOnlySpan<byte> payload, CarvedAsset asset, string directory)
    {
        ArgumentNullException.ThrowIfNull(asset);

        if (asset.Kind == CarvedKind.Canvas)
        {
            return WriteCanvas(payload, asset.SuggestedName, directory);
        }

        var path = ArchiveExtractionPath.Resolve(directory, asset.SuggestedName + asset.Extension);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, payload.ToArray());
        return path;
    }
}
