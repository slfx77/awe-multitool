// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Operations;

/// <summary>Identifies the authored scene record representation published as a PNG.</summary>
internal enum SceneGridExportKind
{
    /// <summary>A nondefault authored walk grid.</summary>
    WalkGrid,

    /// <summary>A tile map accepted by the existing camera-record parser.</summary>
    TileMap
}
