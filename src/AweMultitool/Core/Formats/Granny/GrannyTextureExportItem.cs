using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>
///     One export slot. Granny 2 retains the reflected one-based source ordinal even when a slot is
///     skipped; a built Granny 1 document uses its compact decoded-texture order.
/// </summary>
public sealed record GrannyTextureExportItem(
    int Ordinal,
    string? SourceName,
    int? Encoding,
    GrannyTextureExportKind Kind,
    ModelTexture? Texture);