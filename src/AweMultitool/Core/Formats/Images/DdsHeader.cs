namespace AweMultitool.Core.Formats.Images;

/// <summary>Validated uncompressed DDS header fields, including the source-length-aware effective row pitch.</summary>
internal sealed class DdsHeader
{
    /// <summary>Gets the admitted top-level width in pixels.</summary>
    public required int Width { get; init; }

    /// <summary>Gets the admitted top-level height in pixels.</summary>
    public required int Height { get; init; }

    /// <summary>Gets the declared uncompressed source pixel depth.</summary>
    public required int BitsPerPixel { get; init; }

    /// <summary>Gets the validated number of source bytes per row, including applicable padding.</summary>
    public required int Pitch { get; init; }

    /// <summary>Gets the declared mip count; strict shared chain inspection establishes lower-level extents.</summary>
    public required int MipMapCount { get; init; }

    /// <summary>Gets the declared format code, empty for supported mask-described surfaces.</summary>
    public required string FourCc { get; init; }

    /// <summary>Gets the source red channel mask, preserving sparse and overlapping declarations.</summary>
    public required uint RedMask { get; init; }

    /// <summary>Gets the source green channel mask.</summary>
    public required uint GreenMask { get; init; }

    /// <summary>Gets the source blue channel mask.</summary>
    public required uint BlueMask { get; init; }

    /// <summary>Gets the source alpha channel mask; zero denotes an opaque default.</summary>
    public required uint AlphaMask { get; init; }
}
