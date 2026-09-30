// SPDX-License-Identifier: 0BSD
using System.Numerics;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Owns qualified type-one Granny 1 source channels without changing the legacy prepared rig.</summary>
internal static class GrnSrtCurvePreparation
{
    /// <summary>Retains independent source domains and original quaternion amplitudes for Shared's native SRT policy.</summary>
    /// <param name="source">Borrowed original 1204 channels; projected scale lengths are not used.</param>
    /// <param name="bindFrame">Original target 0506 values, before legacy rotation normalization.</param>
    /// <param name="cancellationToken">Cancels validation and bounded copying before publication.</param>
    /// <returns>An owned native source, or null when all three authored channels are absent.</returns>
    /// <exception cref="ArgumentNullException">The source is null.</exception>
    /// <exception cref="InvalidDataException">Counts, finite values, knots, affine borders or a required quadratic span are invalid.</exception>
    /// <exception cref="NotSupportedException">A present source uses an unsupported factory, degree or control count.</exception>
    /// <exception cref="ArithmeticException">The native bind mapping cannot retain finite intermediates.</exception>
    /// <exception cref="OperationCanceledException">Preparation is canceled.</exception>
    /// <remarks>Raw matrices are native column-vector row-packed values. They are transposed exactly once into
    /// Shared's row-vector convention. Repeated knots remain authored; required zero divisors fail explicitly when sampled.
    /// Work and owned storage are O(P + Q + S), bounded by the Shared per-channel control limit.</remarks>
    internal static SceneGranny1SrtCurve? Create(GrnBoneCurves source, GrnRawBindFrame bindFrame,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var hasPosition = HasChannel(source.PositionTimes, source.Positions, "position");
        var hasRotation = HasChannel(source.OrientationTimes, source.Orientations, "rotation");
        var hasScale = HasChannel(source.ScaleTimes, source.ScaleShearMatrices, "scale/shear");
        if (!hasPosition && !hasRotation && !hasScale) return null;
        if (source.CurveType != 1)
            throw new NotSupportedException($"Granny 1 curve factory type {source.CurveType} is unsupported for native SRT preparation.");

        SceneGrannySrt bind;
        try
        {
            bind = new SceneGrannySrt(bindFrame.Position, bindFrame.Orientation, Matrix4x4.Transpose(bindFrame.ScaleShear));
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException("Granny 1 raw bind components must be finite with a pure scale/shear affine border.", exception);
        }
        var translation = hasPosition ? PreparePosition(source, cancellationToken) : null;
        var rotation = hasRotation ? PrepareRotation(source, cancellationToken) : null;
        var scaleRows = hasScale ? PrepareScaleRows(source, cancellationToken) : null;
        cancellationToken.ThrowIfCancellationRequested();
        return new SceneGranny1SrtCurve(bind, translation, rotation, scaleRows, cancellationToken);
    }

    /// <summary>Distinguishes an absent authored channel from incomplete or oversized source data before allocation.</summary>
    /// <typeparam name="T">The original control value type.</typeparam>
    /// <param name="times">Source knots, one per complete control.</param>
    /// <param name="controls">Source controls; no projected replacement channel is accepted.</param>
    /// <param name="channel">The channel name used in diagnostics.</param>
    /// <returns>Whether at least one complete control is present.</returns>
    private static bool HasChannel<T>(IReadOnlyList<float> times, IReadOnlyList<T> controls, string channel)
    {
        if (times is null || controls is null || times.Count != controls.Count)
            throw new InvalidDataException($"Granny 1 {channel} knots require one complete control each.");
        if (times.Count > SceneGrannyCurve.MaximumControlPointCount)
            throw new NotSupportedException($"Granny 1 {channel} exceeds the Shared source-control limit.");
        return times.Count != 0;
    }

    /// <summary>Copies unchanged finite nondecreasing knots and derives only the legacy numeric carrier's required span.</summary>
    /// <param name="degree">The present source channel's authored polynomial degree.</param>
    /// <param name="times">A nonempty domain already bounded by control-count validation.</param>
    /// <param name="channel">The channel name used in diagnostics.</param>
    /// <param name="token">Cancels each copied knot.</param>
    /// <returns>Owned exact knot bits and the positive multi-control quadratic span, otherwise zero.</returns>
    private static (float[] Times, float Duration) PrepareDomain(uint degree, IReadOnlyList<float> times,
        string channel, CancellationToken token)
    {
        if (degree > 2)
            throw new NotSupportedException($"Granny 1 {channel} degree {degree} is unsupported for native SRT preparation.");
        var owned = new float[times.Count];
        for (var index = 0; index < owned.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var value = times[index];
            if (!float.IsFinite(value) || (index > 0 && value < owned[index - 1]))
                throw new InvalidDataException($"Granny 1 {channel} knots must be finite and nondecreasing.");
            owned[index] = value;
        }
        var duration = degree == 2 && owned.Length > 1 ? owned[^1] - owned[0] : 0;
        if (!float.IsFinite(duration) || (degree == 2 && owned.Length > 1 && duration <= 0))
            throw new InvalidDataException($"Granny 1 quadratic {channel} requires a positive representable authored knot span.");
        return (owned, duration);
    }

    /// <summary>Copies original position components without rest offsets or clock transformation.</summary>
    /// <param name="source">A present position channel with validated control counts.</param>
    /// <param name="token">Cancels copying before publication.</param>
    /// <returns>The owned numeric position payload.</returns>
    private static SceneGrannyCurve PreparePosition(GrnBoneCurves source, CancellationToken token)
    {
        var domain = PrepareDomain(source.PositionDegree, source.PositionTimes, "position", token);
        var values = new float[checked(domain.Times.Length * 3)];
        for (var index = 0; index < domain.Times.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var value = source.Positions[index];
            if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
                throw new InvalidDataException("Granny 1 position controls must be finite.");
            value.CopyTo(values.AsSpan(index * 3, 3));
        }
        return Numeric(source.PositionDegree, 3, domain, values, token);
    }

    /// <summary>Copies raw XYZW components without normalization, hemisphere adjustment or Slerp conversion.</summary>
    /// <param name="source">A present quaternion channel with validated control counts.</param>
    /// <param name="token">Cancels copying before publication.</param>
    /// <returns>The owned numeric raw quaternion payload.</returns>
    private static SceneGrannyCurve PrepareRotation(GrnBoneCurves source, CancellationToken token)
    {
        var domain = PrepareDomain(source.OrientationDegree, source.OrientationTimes, "rotation", token);
        var values = new float[checked(domain.Times.Length * 4)];
        for (var index = 0; index < domain.Times.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var value = source.Orientations[index];
            if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z) || !float.IsFinite(value.W))
                throw new InvalidDataException("Granny 1 quaternion controls must be finite.");
            values[index * 4] = value.X;
            values[index * 4 + 1] = value.Y;
            values[index * 4 + 2] = value.Z;
            values[index * 4 + 3] = value.W;
        }
        return Numeric(source.OrientationDegree, 4, domain, values, token);
    }

    /// <summary>Transposes each complete signed source matrix once and retains three synchronized row curves.</summary>
    /// <param name="source">A present full scale/shear channel; legacy scale-vector lengths are ignored.</param>
    /// <param name="token">Cancels matrix validation and row copying before publication.</param>
    /// <returns>Three owned width-three curves sharing exact degree and source knot bits.</returns>
    private static SceneGrannyCurve[] PrepareScaleRows(GrnBoneCurves source, CancellationToken token)
    {
        var domain = PrepareDomain(source.ScaleShearDegree, source.ScaleTimes, "scale/shear", token);
        var length = checked(domain.Times.Length * 3);
        var first = new float[length];
        var second = new float[length];
        var third = new float[length];
        for (var index = 0; index < domain.Times.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            Matrix4x4 value;
            try
            {
                value = new SceneGrannySrt(Vector3.Zero, Quaternion.Identity,
                    Matrix4x4.Transpose(source.ScaleShearMatrices[index])).ScaleShear;
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException("Granny 1 scale/shear controls must be finite with a pure affine border.", exception);
            }
            new Vector3(value.M11, value.M12, value.M13).CopyTo(first.AsSpan(index * 3, 3));
            new Vector3(value.M21, value.M22, value.M23).CopyTo(second.AsSpan(index * 3, 3));
            new Vector3(value.M31, value.M32, value.M33).CopyTo(third.AsSpan(index * 3, 3));
        }
        return
        [
            Numeric(source.ScaleShearDegree, 3, domain, first, token),
            Numeric(source.ScaleShearDegree, 3, domain, second, token),
            Numeric(source.ScaleShearDegree, 3, domain, third, token)
        ];
    }

    /// <summary>Publishes a finite immutable payload while leaving native padded evaluation to the explicit SRT policy.</summary>
    /// <param name="degree">The qualified original degree.</param>
    /// <param name="width">Three position/scale components or four raw quaternion components.</param>
    /// <param name="domain">Owned unchanged knots and the legacy numeric carrier's required duration.</param>
    /// <param name="values">Complete finite flattened controls.</param>
    /// <param name="token">Cancels immediately before and after immutable copying.</param>
    /// <returns>An owned source curve, without sampled-key substitution.</returns>
    private static SceneGrannyCurve Numeric(uint degree, int width, (float[] Times, float Duration) domain,
        float[] values, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var result = new SceneGrannyCurve((int)degree, width, domain.Times, values, domain.Duration,
            degree == 0 ? SceneGrannyKnotSelection.FirstAtOrAfter : SceneGrannyKnotSelection.FirstAfter);
        token.ThrowIfCancellationRequested();
        return result;
    }
}
