namespace AweMultitool.Core.Formats.Scene;

/// <summary>Which way the <c>2DOB</c> depth key runs.</summary>
public enum SceneDepthOrder
{
    /// <summary>
    ///     A larger depth is nearer the camera, so the compositor draws from the most negative up.
    ///     This is how the corpus reads, and the default.
    /// </summary>
    LargestInFront = 0,

    /// <summary>
    ///     The reverse. Kept so the reading can be re-checked against the data rather than taken on
    ///     trust, because it is not self-evident from the key alone.
    /// </summary>
    SmallestInFront = 1
}