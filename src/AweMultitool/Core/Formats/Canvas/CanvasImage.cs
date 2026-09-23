namespace AweMultitool.Core.Formats.Canvas;

/// <summary>A decoded canvas: 8-bit RGBA, top-left origin, <c>Width * Height * 4</c> bytes.</summary>
public sealed record CanvasImage(int Width, int Height, int Depth, byte[] Rgba);