using AweMultitool.Core.Formats.Granny;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>All-file acceptance gate for the reflected Granny 2 animation surface.</summary>
public sealed class Gr2AnimationCorpusTests(TestPaths paths)
{
    [CorpusFact]
    public void EveryReadableAnimationUsesTheValidatedCurveSchemas()
    {
        Assert.SkipUnless(paths.Gr2Games.Count == 5, "The five Granny 2 games are not staged.");

        const string nullArray =
            "object array at Gr2Address { Section = 0, Offset = 3816 } has 119 elements but no data";
        const string nonFinite = "has a non-finite control at index 0";
        var expectedMalformed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["BattleForBikiniBottom|Models/People/Patbowling/patbowling_Idlet1.GR2"] = nullArray,
            ["LightsCameraPants|Models/dutchman/dutchman_1sec.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman/dutchman_2sec.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman/dutchman_3sec.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman/dutchman_4sec.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman/dutchman_belly.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman/dutchman_calm.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman/dutchman_idle1.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman/dutchman_idle1Sock.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman/dutchman_idle2.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman/dutchman_idle2Sock.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman/dutchman_idlet1.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman/dutchman_idlet1Sock.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman/dutchman_idlet2.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman/dutchman_idlet2Sock.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman/dutchman_walk.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman_show/dutchman_idle1.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman_show/dutchman_idle2.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman_show/dutchman_idlet1.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman_show/dutchman_idlet2.GR2"] = nonFinite,
            ["LightsCameraPants|Models/dutchman_show/dutchman_walk.GR2"] = nonFinite,
        };
        var readableFiles = 0;
        var rejectedFiles = 0;
        var clips = 0;
        var groups = 0;
        var tracks = 0;
        var positionDegrees = new int[3];
        var orientationDegrees = new int[3];
        var scaleShearDegrees = new int[3];

        foreach (var build in paths.Gr2Games)
        {
            foreach (var path in build.Gr2Files)
            {
                IReadOnlyList<Gr2AnimationClip> animations;
                try
                {
                    var tree = Gr2TypeTree.Parse(Gr2Container.Parse(
                        File.ReadAllBytes(path), Path.GetFileName(path)));
                    animations = Gr2AnimationReader.Read(tree);
                }
                catch (InvalidDataException exception)
                {
                    var relative = Path.GetRelativePath(build.InstalledDir, path)
                        .Replace('\\', '/');
                    var key = $"{build.Game}|{relative}";
                    if (expectedMalformed.TryGetValue(key, out var diagnostic) &&
                        exception.Message.Contains(diagnostic, StringComparison.Ordinal))
                    {
                        expectedMalformed.Remove(key);
                        rejectedFiles++;
                        continue;
                    }

                    throw new InvalidDataException(
                        $"Failed to read animation data from {path}.", exception);
                }

                readableFiles++;
                clips += animations.Count;
                foreach (var clip in animations)
                {
                    groups += clip.TrackGroups.Count;
                    foreach (var group in clip.TrackGroups)
                    {
                        tracks += group.TransformTracks.Count;
                        foreach (var track in group.TransformTracks)
                        {
                            positionDegrees[track.PositionCurve.Degree]++;
                            orientationDegrees[track.OrientationCurve.Degree]++;
                            scaleShearDegrees[track.ScaleShearCurve.Degree]++;
                        }
                    }
                }
            }
        }

        Assert.Empty(expectedMalformed);
        Assert.Equal(3_122, readableFiles);
        Assert.Equal(21, rejectedFiles);
        Assert.Equal(2_198, clips);
        Assert.Equal(2_346, groups);
        Assert.Equal(76_082, tracks);
        Assert.Equal([67_345, 0, 8_737], positionDegrees);
        Assert.Equal([41_845, 0, 34_237], orientationDegrees);
        Assert.Equal([74_800, 1_282, 0], scaleShearDegrees);
    }
}
