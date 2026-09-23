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
            ["LightsCameraPants|Models/dutchman_show/dutchman_walk.GR2"] = nonFinite
        };
        var readableFiles = 0;
        var rejectedFiles = 0;
        var clips = 0;
        var groups = 0;
        var tracks = 0;
        var positionDegrees = new int[3];
        var orientationDegrees = new int[3];
        var scaleShearDegrees = new int[3];
        var nonemptyScaleShearDegrees = new int[3];
        var unexpectedScaleShearKeyShapes = 0;
        var emptyScaleShearCurves = 0;
        var scaleShearMatrices = 0;
        var diagonalScaleShearCurves = 0;
        var offDiagonalScaleShearCurves = 0;
        var varyingScaleShearCurves = 0;
        var varyingDiagonalScaleShearCurves = 0;
        var varyingCurvesContainingOffDiagonalScaleShear = 0;
        var curvesWithVaryingOffDiagonalEntries = 0;
        var constantOffDiagonalScaleShearCurves = 0;
        var filesWithNonemptyScaleShear = 0;
        var filesWithOffDiagonalScaleShear = 0;
        var filesWithVaryingScaleShear = 0;
        var maximumOffDiagonal = 0f;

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
                var fileHasNonemptyScaleShear = false;
                var fileHasOffDiagonalScaleShear = false;
                var fileHasVaryingScaleShear = false;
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

                            var curve = track.ScaleShearCurve;
                            if (curve.IsEmpty)
                            {
                                emptyScaleShearCurves++;
                                continue;
                            }

                            fileHasNonemptyScaleShear = true;
                            nonemptyScaleShearDegrees[curve.Degree]++;
                            if ((curve.Degree == 0 && curve.KnotCount != 1) ||
                                (curve.Degree == 1 && curve.KnotCount <= 1))
                            {
                                unexpectedScaleShearKeyShapes++;
                            }

                            var controls = curve.Controls;
                            scaleShearMatrices += controls.Length / 9;

                            var first = controls[..9];
                            var isDiagonal = true;
                            var isVarying = false;
                            var offDiagonalIsVarying = false;
                            for (var control = 0; control < controls.Length; control += 9)
                            {
                                var matrix = controls.Slice(control, 9);
                                var offDiagonal = MaximumAbsolute(
                                    matrix[1], matrix[2], matrix[3],
                                    matrix[5], matrix[6], matrix[7]);
                                maximumOffDiagonal = MathF.Max(maximumOffDiagonal, offDiagonal);
                                isDiagonal &= offDiagonal <= 1e-6f;
                                isVarying |= MaximumDifference(first, matrix) > 1e-6f;
                                offDiagonalIsVarying |= MaximumAbsolute(
                                    matrix[1] - first[1], matrix[2] - first[2],
                                    matrix[3] - first[3], matrix[5] - first[5],
                                    matrix[6] - first[6], matrix[7] - first[7]) > 1e-6f;
                            }

                            if (isDiagonal)
                            {
                                diagonalScaleShearCurves++;
                            }
                            else
                            {
                                offDiagonalScaleShearCurves++;
                                fileHasOffDiagonalScaleShear = true;
                            }

                            if (isVarying)
                            {
                                varyingScaleShearCurves++;
                                fileHasVaryingScaleShear = true;
                                if (isDiagonal)
                                {
                                    varyingDiagonalScaleShearCurves++;
                                }
                                else
                                {
                                    varyingCurvesContainingOffDiagonalScaleShear++;
                                }

                                curvesWithVaryingOffDiagonalEntries +=
                                    offDiagonalIsVarying ? 1 : 0;
                            }
                            else if (!isDiagonal)
                            {
                                constantOffDiagonalScaleShearCurves++;
                            }
                        }
                    }
                }

                filesWithNonemptyScaleShear += fileHasNonemptyScaleShear ? 1 : 0;
                filesWithOffDiagonalScaleShear += fileHasOffDiagonalScaleShear ? 1 : 0;
                filesWithVaryingScaleShear += fileHasVaryingScaleShear ? 1 : 0;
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
        Assert.Equal([4_276, 1_282, 0], nonemptyScaleShearDegrees);
        Assert.Equal(0, unexpectedScaleShearKeyShapes);
        Assert.Equal(70_524, emptyScaleShearCurves);
        Assert.Equal(37_932, scaleShearMatrices);
        Assert.Equal(4_135, diagonalScaleShearCurves);
        Assert.Equal(1_423, offDiagonalScaleShearCurves);
        Assert.Equal(664, varyingScaleShearCurves);
        Assert.Equal(413, varyingDiagonalScaleShearCurves);
        Assert.Equal(251, varyingCurvesContainingOffDiagonalScaleShear);
        Assert.Equal(249, curvesWithVaryingOffDiagonalEntries);
        Assert.Equal(1_172, constantOffDiagonalScaleShearCurves);
        Assert.Equal(1_120, filesWithNonemptyScaleShear);
        Assert.Equal(391, filesWithOffDiagonalScaleShear);
        Assert.Equal(243, filesWithVaryingScaleShear);
        Assert.InRange(maximumOffDiagonal, 1.6979f, 1.6980f);
    }

    private static float MaximumDifference(
        ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        var maximum = 0f;
        for (var index = 0; index < left.Length; index++)
        {
            maximum = MathF.Max(maximum, MathF.Abs(left[index] - right[index]));
        }

        return maximum;
    }

    private static float MaximumAbsolute(
        float first, float second, float third, float fourth, float fifth, float sixth)
    {
        return MathF.Max(
            MathF.Max(MathF.Max(MathF.Abs(first), MathF.Abs(second)), MathF.Abs(third)),
            MathF.Max(MathF.Max(MathF.Abs(fourth), MathF.Abs(fifth)), MathF.Abs(sixth)));
    }
}