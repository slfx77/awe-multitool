// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks raw Granny SRT preparation independently of application animation admission.</summary>
public sealed class GrnSrtCurvePreparationTests
{
    private static readonly float[] ExpectedRotationTimes = [2.5f];
    private static readonly float[] ExpectedScaleTimes = [-1, .25f, 2];

    /// <summary>Raw amplitude, signs, asymmetric shear and separate domains remain owned without changing legacy arrays.</summary>
    [Fact]
    public void RawControlsAndBindTransposeOnceWithoutChangingSource()
    {
        var negativeZero = BitConverter.Int32BitsToSingle(int.MinValue);
        float[] positionTimes = [negativeZero, .75f];
        Vector3[] positions = [new(negativeZero, 2, 3), new(-4, 5, 6)];
        float[] rotationTimes = [2.5f];
        Quaternion[] rotations = [new(-2, 3, negativeZero, .5f)];
        float[] scaleTimes = [-1, .25f, 2];
        var rawScale = new Matrix4x4(-2, .25f, negativeZero, 0, .5f, 3, -.125f, 0, .75f, .375f, -4, 0, 0, 0, 0, 1);
        Matrix4x4[] scales = [rawScale, Matrix4x4.Identity, rawScale with { M23 = -.5f }];
        var originalPositions = positions.ToArray();
        var originalRotations = rotations.ToArray();
        var originalScales = scales.ToArray();
        var bind = new GrnRawBindFrame(7, new Vector3(1, negativeZero, 3), new Quaternion(0, 0, .5f, .5f), rawScale);
        var source = Source(position: (1, positionTimes, positions), rotation: (2, rotationTimes, rotations),
            scale: (2, scaleTimes, scales));
        var curve = Assert.IsType<SceneGranny1SrtCurve>(GrnSrtCurvePreparation.Create(source, bind, TestContext.Current.CancellationToken));
        var translation = Assert.IsType<SceneGrannyCurve>(curve.Translation);
        var rotation = Assert.IsType<SceneGrannyCurve>(curve.Rotation);
        Assert.Equal(bind.Position, curve.BindFrame.Translation);
        Assert.Equal(bind.Orientation, curve.BindFrame.Rotation);
        Assert.Equal(Matrix4x4.Transpose(rawScale), curve.BindFrame.ScaleShear);
        Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(curve.BindFrame.Translation.Y));
        Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(curve.BindFrame.ScaleShear.M31));
        AssertBits([negativeZero, .75f], translation.Times);
        AssertBits([negativeZero, 2, 3, -4, 5, 6], translation.ControlPoints);
        AssertBits([-2, 3, negativeZero, .5f], rotation.ControlPoints);
        Assert.Equal(2, rotation.Degree);
        Assert.Equal(0f, rotation.CurveDurationSeconds);
        Assert.Equal(ExpectedRotationTimes, rotation.Times);
        Assert.Equal(-1f, curve.StartSeconds);
        Assert.Equal(2.5f, curve.StopSeconds);
        Assert.Equal(3, curve.ScaleRows.Count);
        AssertBits([-2, .5f, .75f, 1, 0, 0, -2, .5f, .75f], curve.ScaleRows[0].ControlPoints);
        AssertBits([.25f, 3, .375f, 0, 1, 0, .25f, 3, .375f], curve.ScaleRows[1].ControlPoints);
        AssertBits([negativeZero, -.125f, -4, 0, 0, 1, negativeZero, -.5f, -4], curve.ScaleRows[2].ControlPoints);
        Assert.All(curve.ScaleRows, row =>
        {
            Assert.Equal(2, row.Degree);
            Assert.Equal(3f, row.CurveDurationSeconds);
            Assert.Equal(ExpectedScaleTimes, row.Times);
        });
        Assert.Equal(originalPositions, positions);
        Assert.Equal(originalRotations, rotations);
        Assert.Equal(originalScales, scales);

        positionTimes[0] = 99;
        positions[0] = Vector3.One;
        rotationTimes[0] = 0;
        rotations[0] = Quaternion.Identity;
        scaleTimes[0] = -99;
        scales[0] = Matrix4x4.Identity;
        AssertBits([negativeZero, .75f], translation.Times);
        AssertBits([negativeZero, 2, 3, -4, 5, 6], translation.ControlPoints);
        AssertBits([-2, 3, negativeZero, .5f], rotation.ControlPoints);
        Assert.Equal(ExpectedRotationTimes, rotation.Times);
        AssertBits([-2, .5f, .75f, 1, 0, 0, -2, .5f, .75f], curve.ScaleRows[0].ControlPoints);
        Assert.Equal(ExpectedScaleTimes, curve.ScaleRows[0].Times);
    }

    /// <summary>Present partial tracks use native identity defaults rather than substituting target rest components.</summary>
    /// <param name="channel">The only present channel: position, orientation, or full scale/shear.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void PartialTracksUseIdentityDefaults(int channel)
    {
        var scale = Matrix4x4.CreateScale(2, -3, 4) with { M12 = .5f };
        var source = channel switch
        {
            0 => Source(position: (0, [.5f], [new Vector3(2, 3, 4)])),
            1 => Source(rotation: (0, [.5f], [Quaternion.Identity])),
            _ => Source(scale: (0, [.5f], [scale]))
        };
        var bind = IdentityBind with { Position = new Vector3(10, 20, 30) };
        var curve = Assert.IsType<SceneGranny1SrtCurve>(GrnSrtCurvePreparation.Create(source, bind, TestContext.Current.CancellationToken));
        var sample = curve.SampleFrame(.5, TestContext.Current.CancellationToken);
        Assert.Equal(channel == 0 ? new Vector3(2, 3, 4) : Vector3.Zero, sample.Translation);
        Assert.Equal(Quaternion.Identity, sample.Rotation);
        Assert.Equal(channel == 2 ? Matrix4x4.Transpose(scale) : Matrix4x4.Identity, sample.ScaleShear);
        Assert.Equal(channel == 0, curve.Translation is not null);
        Assert.Equal(channel == 1, curve.Rotation is not null);
        Assert.Equal(channel == 2 ? 3 : 0, curve.ScaleRows.Count);
    }

    /// <summary>Legacy projected scale lengths cannot turn an entirely absent authored track into identity animation.</summary>
    [Fact]
    public void EntirelyAbsentChannelsDoNotCreateTrack()
    {
        var source = Source();
        Assert.NotEmpty(source.Scales);
        Assert.Null(GrnSrtCurvePreparation.Create(source, IdentityBind, TestContext.Current.CancellationToken));
    }

    /// <summary>Inclusive exact-knot ownership retains duplicates and original signed-zero source knots.</summary>
    [Fact]
    public void DegreeZeroKeepsRepeatedKnotsAndInclusiveSelection()
    {
        var negativeZero = BitConverter.Int32BitsToSingle(int.MinValue);
        var source = Source(position: (0, [negativeZero, .5f, .5f, 1],
            [new Vector3(10, 0, 0), new Vector3(20, 0, 0), new Vector3(30, 0, 0), new Vector3(40, 0, 0)]));
        var curve = Assert.IsType<SceneGranny1SrtCurve>(GrnSrtCurvePreparation.Create(source, IdentityBind, TestContext.Current.CancellationToken));
        var translation = Assert.IsType<SceneGrannyCurve>(curve.Translation);
        AssertBits([negativeZero, .5f, .5f, 1], translation.Times);
        Assert.Equal(SceneGrannyKnotSelection.FirstAtOrAfter, translation.KnotSelection);
        Assert.Equal(20f, curve.SampleFrame(.5, TestContext.Current.CancellationToken).Translation.X);
        Assert.Equal(40f, curve.SampleFrame(MathF.BitIncrement(.5f), TestContext.Current.CancellationToken).Translation.X);
    }

    /// <summary>Repeated terminal knots are retained and native invalid divisors remain explicit instead of holding a key.</summary>
    /// <param name="degree">The linear or quadratic native source policy.</param>
    [Theory]
    [InlineData(1u)]
    [InlineData(2u)]
    public void RepeatedDomainFailureRemainsExplicitAtSampling(uint degree)
    {
        var source = Source(position: (degree, [0, 1, 1], [Vector3.Zero, Vector3.One, Vector3.UnitX]));
        var curve = Assert.IsType<SceneGranny1SrtCurve>(GrnSrtCurvePreparation.Create(source, IdentityBind, TestContext.Current.CancellationToken));
        Assert.Equal(new float[] { 0, 1, 1 }, Assert.IsType<SceneGrannyCurve>(curve.Translation).Times);
        Assert.Throws<ArithmeticException>(() => curve.Sample(1.25, TestContext.Current.CancellationToken));
    }

    /// <summary>Malformed arrays and domains fail during preparation without substituting projected or normalized controls.</summary>
    [Fact]
    public void MalformedChannelsAreRejected()
    {
        var cases = new[]
        {
            Source(position: (1, [0, 1], [Vector3.Zero])),
            Source(position: (1, [1, 0], [Vector3.Zero, Vector3.One])),
            Source(rotation: (2, [0, float.PositiveInfinity], [Quaternion.Identity, Quaternion.Identity])),
            Source(rotation: (1, [0], [new Quaternion(float.NaN, 0, 0, 1)])),
            Source(scale: (1, [0], [Matrix4x4.Identity with { M12 = float.NaN }])),
            Source(scale: (1, [0], [Matrix4x4.Identity with { M41 = 1 }])),
            Source(position: (2, [1, 1], [Vector3.Zero, Vector3.One])),
            Source(position: (2, [-float.MaxValue, float.MaxValue], [Vector3.Zero, Vector3.One]))
        };
        foreach (var source in cases)
            Assert.Throws<InvalidDataException>(() => GrnSrtCurvePreparation.Create(source, IdentityBind, TestContext.Current.CancellationToken));
    }

    /// <summary>Unsupported factories or degrees fail explicitly even if their single control could be treated as constant.</summary>
    [Fact]
    public void UnsupportedPoliciesAreNotDowngraded()
    {
        var cases = new[]
        {
            Source(position: (0, [0], [Vector3.Zero]), curveType: 0),
            Source(position: (3, [0], [Vector3.Zero])),
            Source(rotation: (3, [0], [Quaternion.Identity])),
            Source(scale: (3, [0], [Matrix4x4.Identity]))
        };
        foreach (var source in cases)
            Assert.Throws<NotSupportedException>(() => GrnSrtCurvePreparation.Create(source, IdentityBind, TestContext.Current.CancellationToken));
    }

    /// <summary>Invalid raw binds and canceled preparation cannot publish a partially owned native source.</summary>
    [Fact]
    public void InvalidBindAndCancellationPreventPublication()
    {
        var source = Source(position: (0, [0], [Vector3.One]));
        var invalidBinds = new[]
        {
            IdentityBind with { Position = new Vector3(float.NaN, 0, 0) },
            IdentityBind with { Orientation = new Quaternion(0, float.PositiveInfinity, 0, 1) },
            IdentityBind with { ScaleShear = Matrix4x4.Identity with { M14 = 1 } }
        };
        foreach (var bind in invalidBinds)
            Assert.Throws<InvalidDataException>(() => GrnSrtCurvePreparation.Create(source, bind, TestContext.Current.CancellationToken));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() => GrnSrtCurvePreparation.Create(source, IdentityBind, canceled.Token));
        Assert.Equal(Vector3.One, Assert.Single(source.Positions));
    }

    /// <summary>The unmodified identity target rest frame used by arithmetic-isolation fixtures.</summary>
    private static GrnRawBindFrame IdentityBind => new(0, Vector3.Zero, Quaternion.Identity, Matrix4x4.Identity);

    /// <summary>Creates independent authored channel arrays with deliberately unusable legacy projected scale vectors.</summary>
    /// <param name="position">Optional degree, source knots, and absolute positions.</param>
    /// <param name="rotation">Optional degree, source knots, and raw quaternion controls.</param>
    /// <param name="scale">Optional degree, source knots, and full raw matrix controls.</param>
    /// <param name="curveType">The original curve factory identifier.</param>
    /// <returns>A source preserving each caller-owned array for mutation and admission tests.</returns>
    private static GrnBoneCurves Source(
        (uint Degree, float[] Times, Vector3[] Values)? position = null,
        (uint Degree, float[] Times, Quaternion[] Values)? rotation = null,
        (uint Degree, float[] Times, Matrix4x4[] Values)? scale = null, uint curveType = 1) => new()
        {
            CurveType = curveType,
            PositionDegree = position?.Degree ?? 0,
            PositionTimes = position?.Times ?? [],
            Positions = position?.Values ?? [],
            OrientationDegree = rotation?.Degree ?? 0,
            OrientationTimes = rotation?.Times ?? [],
            Orientations = rotation?.Values ?? [],
            ScaleShearDegree = scale?.Degree ?? 0,
            ScaleTimes = scale?.Times ?? [],
            ScaleShearMatrices = scale?.Values ?? [],
            Scales = [new Vector3(999, float.NaN, -10)]
        };

    /// <summary>Checks Float32 ownership without numeric equality hiding a changed signed zero.</summary>
    /// <param name="expected">The original source lane bits.</param>
    /// <param name="actual">The independently retained immutable sequence.</param>
    private static void AssertBits(float[] expected, IReadOnlyList<float> actual) =>
        Assert.Equal(expected.Select(BitConverter.SingleToInt32Bits), actual.Select(BitConverter.SingleToInt32Bits));
}
