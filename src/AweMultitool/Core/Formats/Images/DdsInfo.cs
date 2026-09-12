namespace AweMultitool.Core.Formats.Images;

/// <summary>What a DirectDraw Surface declares, read without touching its pixels.</summary>
/// <param name="FourCc">
///     The pixel-format four-character code, or <c>""</c> when the format is described by channel masks
///     instead — which is every file in this corpus.
/// </param>
public sealed record DdsInfo(
    int Width,
    int Height,
    int Depth,
    int MipMapCount,
    string FourCc,
    bool HasAlpha);