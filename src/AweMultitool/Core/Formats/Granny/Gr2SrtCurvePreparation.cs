// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Copies original Granny 2 controls into the explicitly qualified single-track source policy.</summary>
internal static class Gr2SrtCurvePreparation
{
    /// <summary>Retains all original transform components without honoring flags by erasing inactive values.</summary>
    /// <param name="bytes">The existing reader's complete original 68-byte transform.</param>
    /// <param name="precision">The explicitly selected rest/placement arithmetic policy.</param>
    /// <returns>The original frame with the native scale storage transposed into scene rows.</returns>
    /// <exception cref="ArgumentException">The layout, components or component bits cannot form a qualified frame.</exception>
    internal static SceneGranny2Frame ReadFrame(ReadOnlySpan<byte> bytes, SceneGranny2Precision precision)
    {
        if (bytes.Length != 68) throw new ArgumentException("A Granny 2 transform requires exactly 68 bytes.", nameof(bytes));
        var components = unchecked((SceneGranny2TransformComponents)BinaryPrimitives.ReadUInt32LittleEndian(bytes));
        var position = new Vector3(Scalar(bytes, 4), Scalar(bytes, 8), Scalar(bytes, 12));
        var rotation = new Quaternion(Scalar(bytes, 16), Scalar(bytes, 20), Scalar(bytes, 24), Scalar(bytes, 28));
        var scale = new Matrix4x4(
            Scalar(bytes, 32), Scalar(bytes, 44), Scalar(bytes, 56), 0,
            Scalar(bytes, 36), Scalar(bytes, 48), Scalar(bytes, 60), 0,
            Scalar(bytes, 40), Scalar(bytes, 52), Scalar(bytes, 64), 0,
            0, 0, 0, 1);
        return new SceneGranny2Frame(new SceneGrannySrt(position, rotation, scale), components, precision);
    }

    /// <summary>Reads one unchanged little-endian source scalar without evaluating or normalizing it.</summary>
    /// <param name="bytes">The validated complete transform layout.</param>
    /// <param name="offset">The scalar's byte offset.</param>
    /// <returns>The exact original Float32 bit pattern.</returns>
    private static float Scalar(ReadOnlySpan<byte> bytes, int offset) =>
        BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]));

    /// <summary>Retains independent knots, degrees and raw controls without timestep resampling or bind remapping.</summary>
    /// <param name="source">One exactly bound source track, including a valid all-empty track.</param>
    /// <param name="bindFrame">Original target bone components in scene row-vector convention.</param>
    /// <param name="duration">Original clip duration, retained only as the generic quadratic payload's carrier value.</param>
    /// <param name="bindingPrecision">The explicit endpoint/rest binding precision.</param>
    /// <param name="samplingPrecision">The explicit curve, contribution and finalization precision.</param>
    /// <param name="cancellationToken">Cancellation during bounded control copying and before publication.</param>
    /// <returns>An immutable typed source; absent channels remain absent and an empty track remains present.</returns>
    /// <remarks>The Granny 2 sampler ignores the generic carrier's terminal duration and knot-selection policy.
    /// It admits only original noncycling domains. Source scale controls are native row-packed column matrices,
    /// transposed exactly once into three synchronized scene rows. Work and storage are O(P + Q + S).</remarks>
    internal static SceneGranny2SrtCurve Create(Gr2TransformTrack source, SceneGrannySrt bindFrame, float duration,
        SceneGranny2Precision bindingPrecision, SceneGranny2Precision samplingPrecision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        if (!float.IsFinite(duration) || duration < 0)
            throw new InvalidDataException("Granny 2 source duration must be finite and nonnegative.");
        var position = Numeric(source.PositionCurve, 3, duration, cancellationToken);
        var rotation = Numeric(source.OrientationCurve, 4, duration, cancellationToken);
        var scale = ScaleRows(source.ScaleShearCurve, duration, cancellationToken);
        return new SceneGranny2SrtCurve(bindFrame, position, rotation, scale, bindingPrecision, samplingPrecision,
            cancellationToken);
    }

    /// <summary>Copies a nonempty position or quaternion payload without adjusting any scalar or knot bits.</summary>
    /// <param name="source">The already parsed source curve.</param>
    /// <param name="width">The required complete control width.</param>
    /// <param name="duration">The original clip duration.</param>
    /// <param name="token">Cancellation throughout copying.</param>
    /// <returns>The owned original curve, or null for an absent channel.</returns>
    private static SceneGrannyCurve? Numeric(Gr2AnimationCurve source, int width, float duration, CancellationToken token)
    {
        Validate(source, width, token);
        if (source.IsEmpty) return null;
        var times = Copy(source.Knots, token);
        var controls = Copy(source.Controls, token);
        return Publish(source.Degree, width, times, controls, duration, token);
    }

    /// <summary>Partitions the complete nine-lane source into transposed scene rows without diagonal projection.</summary>
    /// <param name="source">The original scale/shear curve.</param>
    /// <param name="duration">The original clip duration.</param>
    /// <param name="token">Cancellation before allocation and at every original control.</param>
    /// <returns>Three synchronized immutable rows, or null for an absent scale channel.</returns>
    private static SceneGrannyCurve[]? ScaleRows(Gr2AnimationCurve source, float duration, CancellationToken token)
    {
        Validate(source, 9, token);
        if (source.IsEmpty) return null;
        var times = Copy(source.Knots, token);
        var rows = new SceneGrannyCurve[3];
        for (var row = 0; row < rows.Length; row++)
        {
            var values = new float[checked(source.KnotCount * 3)];
            for (var control = 0; control < source.KnotCount; control++)
            {
                token.ThrowIfCancellationRequested();
                for (var lane = 0; lane < 3; lane++)
                    values[control * 3 + lane] = source.Controls[control * 9 + lane * 3 + row];
            }
            rows[row] = Publish(source.Degree, 3, times, values, duration, token);
        }
        return rows;
    }

    /// <summary>Bounds complete source controls before derived allocation without imposing generic spline semantics.</summary>
    /// <param name="source">The parsed source payload.</param>
    /// <param name="width">The required original dimension.</param>
    /// <param name="token">Cancellation before inspecting counts.</param>
    private static void Validate(Gr2AnimationCurve source, int width, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        token.ThrowIfCancellationRequested();
        if (source.Dimension != width || source.Controls.Length != (long)source.KnotCount * width)
            throw new InvalidDataException($"{source.Source}: incomplete Granny 2 width-{width} controls.");
        if (source.Degree is < 0 or > 2 || source.KnotCount > SceneGrannyCurve.MaximumControlPointCount)
            throw new NotSupportedException($"{source.Source}: Granny 2 degree or source control count is unsupported.");
    }

    /// <summary>Copies original finite scalar encodings under cancellation before immutable ownership is established.</summary>
    /// <param name="source">The bounded original scalar span.</param>
    /// <param name="token">Cancellation at each copied scalar.</param>
    /// <returns>An independent temporary copy with unchanged scalar bits.</returns>
    private static float[] Copy(ReadOnlySpan<float> source, CancellationToken token)
    {
        var result = new float[source.Length];
        for (var index = 0; index < result.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            result[index] = source[index];
        }
        return result;
    }

    /// <summary>Publishes the generic immutable numeric carrier for use only by the distinct Granny 2 controller.</summary>
    /// <param name="degree">The unchanged original degree.</param>
    /// <param name="width">The complete control width.</param>
    /// <param name="times">Original knot bits.</param>
    /// <param name="controls">Original control bits in the required scene layout.</param>
    /// <param name="duration">The authored clip duration.</param>
    /// <param name="token">Cancellation before and after immutable copying.</param>
    /// <returns>An immutable source payload whose generic sampler must not replace the Granny 2 policy.</returns>
    private static SceneGrannyCurve Publish(int degree, int width, float[] times, float[] controls, float duration,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // The carrier requires a positive quadratic duration even though the qualified Granny 2 window never reads it.
        var carrierDuration = 0f;
        if (degree == 2 && times.Length > 1) carrierDuration = duration > 0 ? duration : 1f;
        var result = new SceneGrannyCurve(degree, width, times, controls, carrierDuration);
        token.ThrowIfCancellationRequested();
        return result;
    }
}
