using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Verifies the serialized capture fixture through the production container and animation readers.</summary>
public sealed class Gr2MultiClipFixtureTests
{
    /// <summary>Both clips survive file parsing with independent names, periods and overlapping bone identity.</summary>
    [Fact]
    public void SerializedFixtureRetainsBothAnimationInputs()
    {
        var bytes = Gr2MultiClipFixture.Create();
        Assert.True(bytes.Length < 8192);
        var container = Gr2Container.Parse(bytes, "two-clips.gr2");
        Assert.Equal(Gr2Compression.None, Assert.Single(container.Sections).Compression);
        var clips = Gr2AnimationReader.Read(Gr2TypeTree.Parse(container));
        Assert.Equal(2, clips.Count);
        Assert.Equal("capture-x", clips[0].Name);
        Assert.Equal("capture-y", clips[1].Name);
        Assert.Equal(2f, clips[0].Duration);
        Assert.Equal(4f, clips[1].Duration);
        for (var index = 0; index < clips.Count; index++)
        {
            var group = Assert.Single(clips[index].TrackGroups);
            Assert.Equal("Bone_00", group.Name);
            var track = Assert.Single(group.TransformTracks);
            Assert.Equal("Bone_28", track.Name);
            Assert.Equal(1, track.PositionCurve.Degree);
            Assert.Equal([0f, clips[index].Duration], track.PositionCurve.Knots.ToArray());
            Assert.True(track.OrientationCurve.IsEmpty);
            Assert.True(track.ScaleShearCurve.IsEmpty);
            var position = new float[3];
            Assert.True(track.PositionCurve.TryEvaluate(1f, position));
            Assert.Equal(index == 0 ? 20f : 0f, position[0]);
            Assert.Equal(index == 1 ? 20f : 0f, position[1]);
            Assert.Equal(0f, position[2]);
        }
        var wrapped = new float[3];
        var longClip = new float[3];
        Assert.True(clips[0].TrackGroups[0].TransformTracks[0].PositionCurve.TryEvaluate(1f, wrapped));
        Assert.True(clips[1].TrackGroups[0].TransformTracks[0].PositionCurve.TryEvaluate(3f, longClip));
        Assert.Equal(20f, wrapped[0]);
        Assert.Equal(60f, longClip[1]);
    }
}
