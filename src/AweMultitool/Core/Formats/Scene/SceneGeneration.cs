namespace AweMultitool.Core.Formats.Scene;

/// <summary>Which engine generation wrote a scene.</summary>
public enum SceneGeneration
{
    /// <summary>
    ///     The pre-rendered isometric games — <c>.scn</c>, <c>.scn3</c> and <c>.stoo</c>. The record
    ///     stream starts at byte zero with the camera, and art is named against a sibling container.
    /// </summary>
    Generation2 = 2,

    /// <summary>
    ///     The container-free games — <c>.sb4</c> and <c>.sb5</c>. A <c>SCEN</c> preamble carries the
    ///     scene's own path, and art is named as a path relative to the install.
    /// </summary>
    Generation3 = 3
}