namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>How a matrix animation selects or interpolates its authored controls.</summary>
public enum ModelKeyframeInterpolation
{
    /// <summary>
    ///     Uses the control belonging to the first knot strictly after the sample time, falling back
    ///     to the final control after the final knot. This is Granny's degree-zero convention, not the
    ///     previous-key discrete interpolation used by glTF.
    /// </summary>
    StepNext,

    /// <summary>
    ///     Interpolates every matrix element between the controls surrounding Granny's next-knot
    ///     lookup. It holds the first control before the first knot and extrapolates the final pair
    ///     after the final knot, matching a degree-one Granny curve.
    /// </summary>
    Linear,

    /// <summary>
    ///     Evaluates retained degree-two controls with Shared's next-knot and terminal-knot convention.
    ///     The existing identifier also serves qualified Granny 1 curves, whose terminal interval is
    ///     the authored knot span. This curve duration remains separate from the playback clock.
    /// </summary>
    QuadraticGranny2
}
