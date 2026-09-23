using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks the existing capture command's simultaneous clip clocks against explicit source identities.</summary>
public sealed class CaptureAnimationPolicyTests
{
    /// <summary>Duplicate names remain distinct and each clip loops at its own duration.</summary>
    [Fact]
    public void AllClipsLoopIndependentlyAtTheRequestedTime()
    {
        var scene = Fixture(2, 3);
        var layers = CaptureAnimationPolicy.CreateLayers(scene, 7.25, TestContext.Current.CancellationToken);
        Assert.Equal(new SceneAnimationLayer(0, 1.25f), layers[0]);
        Assert.Equal(new SceneAnimationLayer(1, 1.25f), layers[1]);
        layers = CaptureAnimationPolicy.CreateLayers(scene, 3.5, TestContext.Current.CancellationToken);
        Assert.Equal(new SceneAnimationLayer(0, 1.5f), layers[0]);
        Assert.Equal(new SceneAnimationLayer(1, 0.5f), layers[1]);
    }

    /// <summary>When no duration is authored, the final key supplies the existing mixer's loop boundary.</summary>
    [Fact]
    public void MissingDurationUsesTheLastChannelKey()
    {
        var layers = CaptureAnimationPolicy.CreateLayers(Fixture(null, 0), 3.5, TestContext.Current.CancellationToken);
        Assert.Equal(new SceneAnimationLayer(0, 0.5f), layers[0]);
        Assert.Equal(new SceneAnimationLayer(1, 3.5f), layers[1]);
        Assert.Throws<OperationCanceledException>(() => CaptureAnimationPolicy.CreateLayers(Fixture(2, 3), 1,
            new CancellationToken(canceled: true)));
    }

    /// <summary>Creates two duplicate-named matrix clips with independent durations and a one-second key domain.</summary>
    /// <param name="firstDuration">The first authored duration, or null for key-derived timing.</param>
    /// <param name="secondDuration">The second authored duration.</param>
    /// <returns>A validated sampling domain without image or native dependencies.</returns>
    private static SceneDocument Fixture(float? firstDuration, float secondDuration) => new("fixture", "capture",
        [new SceneDefinition("scene", [0])], [new SceneNode("node", Matrix4x4.Identity)], [], animations:
        [new SceneAnimation("same", [], matrixTracks:
            [new SceneMatrixTrack(0, [0, 1], [Matrix4x4.Identity, Matrix4x4.CreateTranslation(1, 0, 0)], SceneMatrixInterpolation.LinearClamped)], durationSeconds: firstDuration),
         new SceneAnimation("same", [], matrixTracks:
            [new SceneMatrixTrack(0, [0, 1], [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, 1, 0)], SceneMatrixInterpolation.LinearClamped)], durationSeconds: secondDuration)]);
}
