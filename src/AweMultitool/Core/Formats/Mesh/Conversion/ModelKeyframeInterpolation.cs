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
    ///     Evaluates Granny 2 degree-two controls with its next-knot selection and terminal-knot
    ///     extension. The matrix track retains the curve duration separately from the playback clock.
    /// </summary>
    QuadraticGranny2
}
