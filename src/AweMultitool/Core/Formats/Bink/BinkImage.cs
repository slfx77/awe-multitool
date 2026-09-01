namespace AweMultitool.Core.Formats.Bink;

/// <summary>A decoded Bink texture in top-left, straight-alpha RGBA8 layout.</summary>
internal sealed class BinkImage
{
    public required int Width { get; init; }

    public required int Height { get; init; }

    public required bool HasAlpha { get; init; }

    public required byte[] Rgba { get; init; }
}
