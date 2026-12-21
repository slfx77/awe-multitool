using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>A composited room.</summary>
public sealed record SceneComposite
{
    public required CanvasImage Image { get; init; }

    /// <summary>Every body, in the order it was drawn.</summary>
    public required IReadOnlyList<ScenePlacement> Placements { get; init; }

    /// <summary>Whether a backdrop was found and drawn beneath the layers.</summary>
    public required bool HasBackground { get; init; }

    /// <summary>Whether the original art supplies one decoded, unambiguous primary backdrop.</summary>
    internal bool HasUniquePrimaryBackground { get; init; }

    /// <summary>Number of alternate backdrop occurrences in the original art directory.</summary>
    internal int AlternateBackgroundCount { get; init; }

    public int Drawn => Placements.Count(placement => placement.Resolved);

    public int MissingArt => Placements.Count(placement => !placement.Resolved);
}
