using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Compares the production scale/shear binding and shared pose sampler with the established Granny 2 curve reader.</summary>
public sealed class Gr2QuadraticMatrixTests
{
    private static readonly float[] Samples = [-3, -1, -.5f, 0, .25f, .5f, .75f, 1, 1.5f, 2, 2.5f, 3, 4, .25f];

    /// <summary>Every retained affine component agrees at boundaries, repeated knots and before/after the nominal interval.</summary>
    /// <param name="shape">The independent source knot pattern.</param>
    /// <param name="duration">The source endpoint interval, distinct from the final knot and playback sampling time.</param>
    [Theory]
    [InlineData("regular", 0)]
    [InlineData("regular", 3)]
    [InlineData("regular", 10)]
    [InlineData("repeated", 0)]
    [InlineData("repeated", 3)]
    [InlineData("first-repeated", 3)]
    [InlineData("last-repeated", 3)]
    [InlineData("negative", 0)]
    [InlineData("negative", 3)]
    [InlineData("negative-final", 0)]
    [InlineData("negative-final", 3)]
    [InlineData("single", 0)]
    [InlineData("single", 3)]
    [InlineData("equal", 0)]
    [InlineData("equal", 3)]
    public void BoundSharedSamplerMatchesOriginalCurve(string shape, float duration)
    {
        float[] knots = shape switch
        {
            "regular" => [0, 1, 2],
            "repeated" => [0, .5f, .5f, 2],
            "first-repeated" => [0, 0, 1, 2],
            "last-repeated" => [0, 1, 2, 2],
            "negative" => [-1, 0, 1, 2],
            "negative-final" => [-3, -2, -1],
            "single" => [-1],
            "equal" => [.5f, .5f, .5f],
            _ => throw new ArgumentOutOfRangeException(nameof(shape))
        };
        var oracle = Gr2QuadraticMatrixFixture.Curve(knots);
        var binding = Gr2QuadraticMatrixFixture.Bind(oracle, duration, 1);
        Assert.Equal(ModelKeyframeInterpolation.QuadraticGranny2, binding.Interpolation);
        Assert.Equal(duration, binding.CurveDurationSeconds);
        Assert.Equal(knots, binding.Times);
        Assert.Equal(knots.Length, binding.Matrices.Count);
        var model = Gr2QuadraticMatrixFixture.Create();
        model.SkeletalAnimations.Clear();
        var sourceClip = new ModelSkeletalAnimation { Name = "quadratic", Duration = Math.Max(duration, 1) };
        sourceClip.MatrixTracks.Add(binding);
        model.SkeletalAnimations.Add(sourceClip);
        var token = TestContext.Current.CancellationToken;
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(model, out var normalized, out var reason, token), reason);
        var scene = Assert.IsType<ModelDocument>(normalized);
        var clip = Assert.Single(scene.Animations);
        var track = Assert.Single(clip.MatrixTracks);
        Assert.Equal(SceneMatrixInterpolation.QuadraticGranny2, track.Interpolation);
        Assert.Equal(duration, track.CurveDurationSeconds);
        Assert.Equal(sourceClip.Duration, clip.DurationSeconds);
        Assert.Equal(binding.Times, track.Times);
        Assert.Equal(binding.Matrices, track.Matrices);
        var sampler = new SceneMatrixCurve(track);
        var expected = new float[9];
        foreach (var time in Samples.Concat(knots))
        {
            Assert.True(oracle.TryEvaluate(time, expected, cycle: false, duration: duration));
            Assert.Equal(Matrix(expected), sampler.Sample(time, token));
        }
    }

    /// <summary>Changing the endpoint interval changes the final curve segment without altering its control arrays.</summary>
    [Fact]
    public void EndpointIntervalCannotBeReplacedByLastKnot()
    {
        var oracle = Gr2QuadraticMatrixFixture.Curve([0, 1, 2]);
        var fallback = Gr2QuadraticMatrixFixture.Bind(oracle, 0, 1);
        var retained = Gr2QuadraticMatrixFixture.Bind(oracle, 3, 1);
        Assert.Equal(fallback.Times, retained.Times);
        Assert.Equal(fallback.Matrices, retained.Matrices);
        var first = new float[9];
        var second = new float[9];
        Assert.True(oracle.TryEvaluate(1.5f, first, duration: fallback.CurveDurationSeconds));
        Assert.True(oracle.TryEvaluate(1.5f, second, duration: retained.CurveDurationSeconds));
        Assert.NotEqual(Matrix(first), Matrix(second));
    }

    /// <summary>Creates the exact affine embedding of all nine independently evaluated source components.</summary>
    /// <param name="components">The oracle's row-major scale/shear controls.</param>
    /// <returns>The expected raw local matrix with an exact affine row and no TRS decomposition.</returns>
    private static Matrix4x4 Matrix(ReadOnlySpan<float> components) => new(
        components[0], components[1], components[2], 0,
        components[3], components[4], components[5], 0,
        components[6], components[7], components[8], 0,
        0, 0, 0, 1);
}
