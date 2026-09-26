using System.Text.Json.Serialization;
using Slfx77.Multitool.Core.Maps;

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

    /// <summary>Immutable source alpha from the actual drawn image, shared by repeated art placements.</summary>
    /// <remarks>This presentation evidence does not change the existing CLI/export metadata schema.</remarks>
    [JsonIgnore]
    public MapRasterCoverage? Coverage { get; init; }

    /// <summary>Explains an intentionally omitted mask; absence otherwise means the producer supplied bounds only.</summary>
    [JsonIgnore]
    public string? CoverageUnavailableReason { get; init; }
}
