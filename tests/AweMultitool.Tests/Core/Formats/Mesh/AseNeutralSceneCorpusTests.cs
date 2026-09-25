using System.Diagnostics.CodeAnalysis;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using SharpGLTF.Schema2;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Validates shared ASE output directly against every available parser fixture and authored pose domain.</summary>
public sealed class AseNeutralSceneCorpusTests(TestPaths paths)
{
    /// <summary>Checks all 254 real files, including every animated pose domain, without inferring names or timing.</summary>
    [CorpusFact]
    public void EveryAseFileRetainsTrianglesTargetsAndAuthoredTiming()
    {
        Assert.SkipUnless(paths.HasCorpus, "Sample corpus not present.");
        var count = 0;
        var animated = 0;
        var triangles = 0;
        foreach (var path in paths.AseFiles)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            var document = AseSceneBuilder.Build(AseParser.ParseFile(path));
            Assert.True(AseNeutralSceneAdapter.TryAdapt(document, out var neutral, out var reason,
                TestContext.Current.CancellationToken), $"{path}: {reason}");
            Assert.Equal(new Uri(Path.GetFullPath(path)).AbsoluteUri, neutral.SourceIdentity);
            var (bytes, drawn) = GltfModelExporter.BuildGlbBytes(document);
            Assert.NotNull(bytes);
            var restored = ModelRoot.ParseGLB(bytes);
            Assert.Equal(document.TriangleCount, drawn);
            Assert.Equal(document.Nodes.Count, restored.LogicalNodes.Count);
            Assert.Equal(document.Meshes.Count, restored.LogicalMeshes.Count);
            for (var mesh = 0; mesh < document.Meshes.Count; mesh++)
            {
                for (var primitive = 0; primitive < document.Meshes[mesh].Primitives.Count; primitive++)
                {
                    var source = document.Meshes[mesh].Primitives[primitive];
                    var output = restored.LogicalMeshes[mesh].Primitives[primitive];
                    Assert.Equal(source.Vertices.Select(static vertex => vertex.Position), output.GetVertexAccessor("POSITION").AsVector3Array());
                    Assert.Equal(source.Indices.Select(static index => (uint)index), output.GetIndices());
                    Assert.Equal(source.MorphTargets.Count, output.MorphTargetsCount);
                    for (var target = 0; target < source.MorphTargets.Count; target++)
                        Assert.Equal(source.MorphTargets[target], output.GetMorphTargetAccessors(target)["POSITION"].AsVector3Array());
                }
            }
            foreach (var track in neutral.Animations.SelectMany(static clip => clip.MorphTracks))
            {
                var sampler = restored.LogicalAnimations[0].FindMorphChannel(restored.LogicalNodes[track.NodeIndex])
                    .GetMorphSampler();
                Assert.Equal(track.Times, sampler.GetLinearKeys().Select(static key => key.Key));
                var sourceMesh = document.Meshes[document.Nodes[track.NodeIndex].MeshIndex!.Value];
                var sourceTimes = sourceMesh.FrameTimes ?? document.Animation!.FrameTimes;
                Assert.Equal(sourceTimes.Distinct(), track.Times);
                Assert.Equal(sourceTimes, restored.LogicalMeshes[document.Nodes[track.NodeIndex].MeshIndex!.Value]
                    .Extras!["aweAsePoseTiming"]!["sourcePoseTimes"]!.AsArray()
                    .Select(static value => value!.GetValue<float>()));
                var targetCount = sourceMesh.Primitives.Max(static primitive => primitive.MorphTargets.Count);
                var curve = sampler.CreateCurveSampler();
                for (var key = 0; key < track.Times.Count; key++)
                {
                    var time = track.Times[key];
                    var expected = SourcePoseWeights(sourceTimes, time, targetCount);
                    Assert.Equal(expected, curve.GetPoint(time));
                    if (key > 0)
                    {
                        var middle = (time + track.Times[key - 1]) * 0.5f;
                        var preceding = SourcePoseWeights(sourceTimes, track.Times[key - 1], targetCount);
                        var amount = (middle - track.Times[key - 1]) / (time - track.Times[key - 1]);
                        var interpolated = expected.Select((weight, target) =>
                            preceding[target] * (1 - amount) + weight * amount).ToArray();
                        var actual = curve.GetPoint(middle);
                        // Independent interpolation may differ by float operation order; weights remain in [0, 1].
                        for (var target = 0; target < targetCount; target++)
                            Assert.Equal(interpolated[target], actual[target], tolerance: 0.000001f);
                    }
                }
            }
            count++;
            triangles += drawn;
            if (document.Animation is not null) animated++;
        }
        Assert.Equal(254, count);
        Assert.Equal(171, animated);
        Assert.Equal(73_447, triangles);
    }

    /// <summary>Derives the exact one-hot pose from authored source order, including the last pose at coincident times.</summary>
    /// <param name="times">The original base-pose and target timestamps.</param>
    /// <param name="time">An exact authored timestamp being checked.</param>
    /// <param name="targetCount">The source target-slot count.</param>
    /// <returns>Zero base-pose weights or a single unit weight at the last matching source pose.</returns>
    [SuppressMessage("Major Code Smell", "S1244", Justification = "Exact authored timestamp lookup must not merge neighboring keys using a tolerance.")]
    private static float[] SourcePoseWeights(IReadOnlyList<float> times, float time, int targetCount)
    {
        var pose = -1;
        for (var index = 0; index < times.Count; index++)
            if (times[index].Equals(time)) pose = index;
        Assert.InRange(pose, 0, targetCount);
        var weights = new float[targetCount];
        if (pose > 0) weights[pose - 1] = 1;
        return weights;
    }
}
