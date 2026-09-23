namespace AweMultitool.Core.Formats.Gen4;

/// <summary>The smallest row-major rectangle containing every marked walk-grid cell.</summary>
public readonly record struct Gen4WalkGridBounds(int X, int Y, int Width, int Height)
{
    public int Right => X + Width - 1;

    public int Bottom => Y + Height - 1;
}