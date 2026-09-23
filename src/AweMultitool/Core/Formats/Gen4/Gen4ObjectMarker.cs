using System.Numerics;

namespace AweMultitool.Core.Formats.Gen4;

/// <summary>One 3D level object projected onto the walk-grid raster.</summary>
public sealed record Gen4ObjectMarker(
    LevelObject Entity,
    Vector3 WorldPosition,
    Vector2 GridPosition,
    Gen4GridCell Cell);