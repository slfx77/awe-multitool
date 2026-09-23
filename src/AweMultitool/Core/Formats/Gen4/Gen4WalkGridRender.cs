using System.Collections.ObjectModel;
using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Core.Formats.Gen4;

/// <summary>A rendered generation-4 walk grid and the measurements made during the same pass.</summary>
public sealed record Gen4WalkGridRender
{
    public required CanvasImage Image { get; init; }

    /// <summary>One count for each possible byte value, indexed by that value.</summary>
    public required ReadOnlyCollection<int> CellCounts { get; init; }

    /// <summary>The bounds of all nonzero cells, or <see langword="null" /> for an empty grid.</summary>
    public Gen4WalkGridBounds? MarkedBounds { get; init; }

    public int MarkedCells { get; init; }

    /// <summary>Nonzero cells outside the corpus's known values 1 through 4.</summary>
    public int UnknownCells { get; init; }

    /// <summary>The projected 3D objects drawn over this image, empty for a raw grid render.</summary>
    public required ReadOnlyCollection<Gen4ObjectMarker> ObjectMarkers { get; init; }
}