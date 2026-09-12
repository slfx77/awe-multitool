namespace AweMultitool.Core.Formats.Scene;

/// <summary>How one layer was placed.</summary>
public sealed record ScenePlacement
{
    public required SceneBody Body { get; init; }

    /// <summary>Top-left corner in room pixels, which is what a body's X and Y are.</summary>
    public required int X { get; init; }

    public required int Y { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    /// <summary>False when the art could not be found, in which case nothing was drawn.</summary>
    public required bool Resolved { get; init; }
}