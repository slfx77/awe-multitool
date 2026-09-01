using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Helpers;

public sealed class SkinnedAnimationAssertTests
{
    [Fact]
    public void MatrixStepUsesGrannyNextKnotBoundaries()
    {
        var track = new ModelMatrixTrack(
            7,
            [0f, 1f, 2f],
            [Matrix4x4.CreateScale(10), Matrix4x4.CreateScale(20), Matrix4x4.CreateScale(30)],
            ModelKeyframeInterpolation.StepNext);

        Assert.Equal(10f, SkinnedAnimationAssert.SampleMatrix(track, -0.1f).M11);
        Assert.Equal(20f, SkinnedAnimationAssert.SampleMatrix(track, 0f).M11);
        Assert.Equal(20f, SkinnedAnimationAssert.SampleMatrix(track, 0.5f).M11);
        Assert.Equal(30f, SkinnedAnimationAssert.SampleMatrix(track, 1f).M11);
        Assert.Equal(30f, SkinnedAnimationAssert.SampleMatrix(track, 1.5f).M11);
        Assert.Equal(30f, SkinnedAnimationAssert.SampleMatrix(track, 2f).M11);
        Assert.Equal(30f, SkinnedAnimationAssert.SampleMatrix(track, 3f).M11);
    }

    [Fact]
    public void MatrixLinearInterpolationOperatesOnEveryElementWithoutDecomposition()
    {
        var before = new Matrix4x4(
            1, 2, 3, 4,
            5, 6, 7, 8,
            9, 10, 11, 12,
            13, 14, 15, 16);
        var after = new Matrix4x4(
            3, 6, 9, 12,
            15, 18, 21, 24,
            27, 30, 33, 36,
            39, 42, 45, 48);
        var track = new ModelMatrixTrack(
            3,
            [1f, 3f],
            [before, after],
            ModelKeyframeInterpolation.Linear);

        var sampled = SkinnedAnimationAssert.SampleMatrix(track, 2f);

        Assert.Equal(new Matrix4x4(
            2, 4, 6, 8,
            10, 12, 14, 16,
            18, 20, 22, 24,
            26, 28, 30, 32), sampled);
        Assert.Equal(before, SkinnedAnimationAssert.SampleMatrix(track, 0f));
        Assert.Equal(after, SkinnedAnimationAssert.SampleMatrix(track, 3f));
        Assert.Equal(new Matrix4x4(
            4, 8, 12, 16,
            20, 24, 28, 32,
            36, 40, 44, 48,
            52, 56, 60, 64), SkinnedAnimationAssert.SampleMatrix(track, 4f));
    }
}
