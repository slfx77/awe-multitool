using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Images;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>
/// Produces the pixels behind a <see cref="CanvasRef"/>, whatever holds them.
/// </summary>
/// <remarks>
/// <para>
/// Two stores exist. Generations 1 and 2 keep images as <c>Canv</c> chunks inside an <c>.omt</c>
/// container; generations 3 and 4 ship no container at all and every image is a loose file. Both
/// answer the same two questions, so every browse, preview, thumbnail, export and glTF path above
/// this line is written once.
/// </para>
/// <para>
/// <see cref="Encode"/> sits beside <see cref="Decode"/> rather than on top of it, so that a loose
/// PNG is never decoded and re-encoded on its way into a glTF. Neither is expressed in terms of the
/// other: each store takes its own cheapest route to each answer.
/// </para>
/// </remarks>
public interface ITextureSource
{
    /// <summary>Decodes one image to straight RGBA, top-left origin, exactly W*H*4 bytes.</summary>
    CanvasImage Decode(CanvasRef reference);

    /// <summary>Produces PNG bytes, re-encoding only when the store does not already hold one.</summary>
    EncodedTexture Encode(CanvasRef reference);

    /// <summary>Whether this source can answer for <paramref name="reference"/>.</summary>
    bool Owns(CanvasRef reference);
}

/// <summary>Serves the <c>Canv</c> chunks of one container, from bytes read once.</summary>
public sealed class OmtTextureSource : ITextureSource
{
    private readonly string _path;
    private readonly byte[] _container;

    public OmtTextureSource(string omtPath, byte[] container)
    {
        ArgumentNullException.ThrowIfNull(omtPath);
        ArgumentNullException.ThrowIfNull(container);
        _path = omtPath;
        _container = container;
    }

    /// <summary>The container this source serves.</summary>
    public string Path => _path;

    /// <summary>The container's bytes, for a caller that still needs the directory.</summary>
    public ReadOnlySpan<byte> Container => _container;

    /// <summary>Reads a container from disk.</summary>
    public static OmtTextureSource Open(string omtPath) =>
        new(omtPath, File.ReadAllBytes(omtPath));

    /// <summary>
    /// Encodes one canvas payload.
    /// </summary>
    /// <remarks>
    /// Static because the model pipeline holds a span over a container it has already read and must
    /// not copy it.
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
            HasSoftAlpha: false);
    }

    public bool Owns(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return reference.Origin != CanvasOrigin.LooseFile &&
               string.Equals(reference.SourcePath, _path, StringComparison.OrdinalIgnoreCase);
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

/// <summary>
/// Serves loose image files, sniffing the format rather than trusting the extension.
/// </summary>
/// <remarks>
/// Stateless, and deliberately so: generations 3 and 4 have no container, their listings run to
/// thousands of entries, and holding any of them would mean holding all of them.
/// </remarks>
public sealed class LooseTextureSource : ITextureSource
{
    private LooseTextureSource()
    {
    }

    /// <summary>The one instance; it has no state to keep apart.</summary>
    public static LooseTextureSource Instance { get; } = new();

    public bool Owns(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return reference.Origin == CanvasOrigin.LooseFile;
    }

    public CanvasImage Decode(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return LooseImageFile.Decode(reference.SourcePath);
    }

    public EncodedTexture Encode(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return LooseImageFile.Encode(reference.SourcePath);
    }
}

/// <summary>
/// Answers for any reference in an install, holding at most one container's bytes.
/// </summary>
/// <remarks>
/// <para>
/// This is the one place in the tool that asks what kind of store a reference came from. Everything
/// above it — the gallery after a filter, an export of "everything shown", a mixed listing from a
/// generation-3 install — works a list it did not sort by store, and never threads a container
/// <c>byte[]</c> through its own API to do it.
/// </para>
/// <para>
/// Order work by <see cref="CanvasRef.SourcePath"/> and the cache holds; a run that does not is
/// still correct, it just re-reads. Not thread-safe — give each worker its own.
/// </para>
/// </remarks>
public sealed class TextureSourceCache : ITextureSource
{
    private OmtTextureSource? _container;

    public bool Owns(CanvasRef reference) => true;

    public CanvasImage Decode(CanvasRef reference) => SourceFor(reference).Decode(reference);

    public EncodedTexture Encode(CanvasRef reference) => SourceFor(reference).Encode(reference);

    private ITextureSource SourceFor(CanvasRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);

        if (reference.Origin == CanvasOrigin.LooseFile)
        {
            return LooseTextureSource.Instance;
        }

        if (_container?.Owns(reference) != true)
        {
            _container = OmtTextureSource.Open(reference.SourcePath);
        }

        return _container;
    }
}
