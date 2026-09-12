namespace AweMultitool.Core.Formats.Canvas;

/// <summary>
///     The storage facts that belong to an OMT <c>Canv</c> chunk and to nothing else.
/// </summary>
/// <param name="PackUnitSize">RLE unit width in bytes: 1, 2 or 4.</param>
/// <param name="PaletteKind"><c>OmPa</c>, <c>OPa2</c>, or <c>none</c> for the 1602 unpalettised canvases.</param>
public sealed record OmtCanvasInfo(
    int RowBytes,
    int Version,
    int PackUnitSize,
    string PaletteKind,
    int PaletteEntries);