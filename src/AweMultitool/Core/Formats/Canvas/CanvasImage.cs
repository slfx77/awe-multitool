using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Canvas;

/// <summary>A decoded canvas: 8-bit RGBA, top-left origin, <c>Width * Height * 4</c> bytes.</summary>
public sealed record CanvasImage(int Width, int Height, int Depth, byte[] Rgba)
{
    /// <summary>
    ///     Optional owned source color table, independent of pixel alpha and the OMT decoder's legacy
    ///     white/black override. Null means no retained table, including tables exceeding
    ///     <see cref="ScenePalette.MaximumEntries" /> original entries.
    /// </summary>
    public ScenePalette? SourcePalette { get; init; }
}
