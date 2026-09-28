// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Operations;

/// <summary>The composed image or decoded metadata representation selected for a scene export.</summary>
internal enum SceneExportFormat
{
    /// <summary>The existing PNG composition, including its layer and art-resolution options.</summary>
    Png,

    /// <summary>The established decoded text representation used by scene and level CLI exports.</summary>
    Text,

    /// <summary>The established JSON metadata representation used by scene and level CLI exports.</summary>
    Json,

    /// <summary>Authored walk grids and camera tile maps as separate PNG files, independent of visible art layers.</summary>
    Grids
}
