using System.Globalization;
using System.Numerics;
using AweMultitool.Core.Formats.Level;
using Slfx77.Multitool.Core.Maps;

namespace AweMultitool.Core.Presentation.Maps;

/// <summary>Identifies one assembled OMT/GAM world and its normalized horizontal map plane.</summary>
internal static class LevelMapCoordinates
{
    /// <summary>Uses both source paths so scenarios sharing geometry retain distinct world identities.</summary>
    /// <remarks>OMT preparation already converts source coordinates to a right-handed Y-up scene.
    /// The overview uses X/Z without another source-axis flip or an unverified physical-unit conversion.
    /// Request generations and exact node occurrences remain owned by shared native inspection.</remarks>
    /// <param name="scenario">The exact geometry and entity files selected by the existing level loader.</param>
    /// <returns>A zero-origin plane whose horizontal and vertical axes are normalized scene X and Z.</returns>
    /// <exception cref="ArgumentNullException">The scenario is null.</exception>
    /// <exception cref="ArgumentException">A source path is empty or invalid.</exception>
    internal static MapCoordinateSpace Create(LevelScenario scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        var container = Path.GetFullPath(scenario.ContainerPath);
        var entities = Path.GetFullPath(scenario.EntityFilePath);
        var worldId = string.Create(CultureInfo.InvariantCulture,
            $"omt:{container.Length}:{container};gam:{entities.Length}:{entities}");
        return new MapCoordinateSpace(worldId, null, "scene units", Vector3.Zero, Vector3.UnitX, Vector3.UnitZ);
    }
}
