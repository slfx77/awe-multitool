using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Images;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>Serves the <c>Canv</c> chunks of one container, from bytes read once.</summary>
public sealed class OmtTextureSource : ITextureSource
{
    private readonly byte[] _container;

    public OmtTextureSource(string omtPath, byte[] container)
    {
        ArgumentNullException.ThrowIfNull(omtPath);
        ArgumentNullException.ThrowIfNull(container);
        Path = omtPath;
        _container = container;
    }

    /// <summary>The container this source serves.</summary>
    public string Path { get; }

    /// <summary>The container's bytes, for a caller that still needs the directory.</summary>
    public ReadOnlySpan<byte> Container => _container;

    public bool Owns(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return reference.Origin != CanvasOrigin.LooseFile &&
               string.Equals(reference.SourcePath, Path, StringComparison.OrdinalIgnoreCase);
    }

    public CanvasImage Decode(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return OmCvDecoder.Decode(
            _container.AsSpan(reference.Offset, reference.Length), reference.Name);
    }

    public EncodedTexture Encode(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return Encode(_container.AsSpan(reference.Offset, reference.Length), reference.Name);
    }

    /// <summary>Reads a container from disk.</summary>
    public static OmtTextureSource Open(string omtPath)
    {
        return new OmtTextureSource(omtPath, File.ReadAllBytes(omtPath));
    }

    /// <summary>
    ///     Encodes one canvas payload.
    /// </summary>
    /// <remarks>
    ///     Static because the model pipeline holds a span over a container it has already read and must
    ///     not copy it.
    /// </remarks>
    public static EncodedTexture Encode(ReadOnlySpan<byte> payload, string name = "canvas")
    {
        var image = OmCvDecoder.Decode(payload, name);
        return new EncodedTexture(
            ImageWriter.WritePngToMemory(image.Width, image.Height, image.Rgba),
            image.Width,
            image.Height,
            HasZeroAlpha(image.Rgba),
            // Never a gradient by construction: OmCvDecoder writes 0x00 or 0xFF and nothing between,
            // because the container stores a colour key rather than an alpha channel.
            false);
    }

    private static bool HasZeroAlpha(ReadOnlySpan<byte> rgba)
    {
        for (var i = 3; i < rgba.Length; i += 4)
        {
            if (rgba[i] != 255)
            {
                return true;
            }
        }

        return false;
    }
}