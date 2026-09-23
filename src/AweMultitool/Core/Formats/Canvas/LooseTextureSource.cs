using AweMultitool.Core.Formats.Images;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>
///     Serves loose image files, sniffing the format rather than trusting the extension.
/// </summary>
/// <remarks>
///     Stateless, and deliberately so: generations 3 and 4 have no container, their listings run to
///     thousands of entries, and holding any of them would mean holding all of them.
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