using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Pins the native capture cameras to the bundled viewer's conventions, so replayed poses keep their composition.</summary>
public sealed class CaptureCameraPolicyTests
{
    private static readonly Bounds3 Box = new(new Vector3(-2, 0, -2), new Vector3(2, 4, 2));

    [Theory]
    [InlineData(0, 0, 0, 0, -1)]
    [InlineData(90, 0, -1, 0, 0)]
    [InlineData(180, 0, 0, 0, 1)]
    [InlineData(0, 90, 0, 1, 0)]
    [InlineData(0, -45, 0, -0.70710678, -0.70710678)]
    public void ExplicitYawAndPitchFollowTheViewersYxzEuler(double yaw, double pitch, double x, double y, double z)
    {
        // three.js cameras look along -Z; yaw turns toward -X, positive pitch looks up.
        var frame = CaptureCameraPolicy.Explicit(1, 2, 3, yaw, pitch, 50, Box, 1.6f);

        Assert.Equal(new Vector3(1, 2, 3), frame.Pose.Position);
        Assert.Equal(x, frame.Pose.Forward.X, 5);
        Assert.Equal(y, frame.Pose.Forward.Y, 5);
        Assert.Equal(z, frame.Pose.Forward.Z, 5);
        Assert.True(frame.Lens.IsPerspective);
        Assert.Equal(50 * MathF.PI / 180, frame.Lens.VerticalExtent, 5);
    }

    [Fact]
    public void StraightDownPitchStillHasAUsableRoll()
    {
        var frame = CaptureCameraPolicy.Explicit(0, 10, 0, 30, -90, 60, Box, 1);

        Assert.Equal(-1, frame.Pose.Forward.Y, 5);
        Assert.Equal(0, frame.Pose.Up.Y, 5);
    }

    [Fact]
    public void ModelsAreFramedFromTheFrontThreeQuarterAtTheViewersDistance()
    {
        var frame = CaptureCameraPolicy.Framed(Box, isLevel: false, aspect: 1.6f);
        var radius = Box.Radius;
        var distance = radius / Math.Tan(25 * Math.PI / 180) * 1.15;
        var expected = Box.Center + new Vector3(0.45f, 0.28f, -0.85f) * (float)distance;

        Assert.Equal(expected.X, frame.Pose.Position.X, 3);
        Assert.Equal(expected.Y, frame.Pose.Position.Y, 3);
        Assert.Equal(expected.Z, frame.Pose.Position.Z, 3);
        Assert.Equal((float)(radius / 500), frame.Lens.Near, 5);
        Assert.Equal((float)(radius * 100), frame.Lens.Far, 3);
        // Looking at the bounds center.
        var toCenter = Vector3.Normalize(Box.Center - frame.Pose.Position);
        Assert.Equal(1, Vector3.Dot(toCenter, frame.Pose.Forward), 4);
    }

    [Fact]
    public void LevelsUseTheHighThreeQuarterView()
    {
        var model = CaptureCameraPolicy.Framed(Box, isLevel: false, aspect: 1);
        var level = CaptureCameraPolicy.Framed(Box, isLevel: true, aspect: 1);

        Assert.True(level.Pose.Position.Z > Box.Center.Z);
        Assert.True(model.Pose.Position.Z < Box.Center.Z);
        Assert.True(level.Pose.Forward.Y < 0);
    }

    [Fact]
    public void EmptyScenesStillProduceAValidCamera()
    {
        var frame = CaptureCameraPolicy.Framed(null, isLevel: false, aspect: 1);

        Assert.True(frame.Lens.Near > 0);
        Assert.True(frame.Lens.Far > frame.Lens.Near);
    }
}
