using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using SharpGLTF.Schema2;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Validates the pilot against every available ASE parser fixture and the previous native GLB path.</summary>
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
            var native = NativeCopy(document);
            var (nativeBytes, nativeTriangles) = GltfModelExporter.BuildGlbBytes(native);
            Assert.NotNull(nativeBytes);
            var nativeModel = ModelRoot.ParseGLB(nativeBytes);
            Assert.Equal(nativeTriangles, drawn);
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
                var nativeNode = Assert.Single(nativeModel.LogicalNodes, node => node.Mesh?.Name == sourceMesh.Name);
                var sourceTimes = sourceMesh.FrameTimes ?? document.Animation!.FrameTimes;
                Assert.Equal(sourceTimes.Distinct(), track.Times);
                Assert.Equal(sourceTimes, restored.LogicalMeshes[document.Nodes[track.NodeIndex].MeshIndex!.Value]
                    .Extras!["aweAsePoseTiming"]!["sourcePoseTimes"]!.AsArray()
                    .Select(static value => value!.GetValue<float>()));
                if (nativeModel.LogicalAnimations.Count == 0)
                {
                    Assert.True(sourceMesh.Primitives.SelectMany(static primitive => primitive.MorphTargets)
                        .SelectMany(static target => target).All(static delta => delta == Vector3.Zero),
                        $"{path}: the native writer omitted nonzero deformation.");
                    continue;
                }
                var nativeSampler = nativeModel.LogicalAnimations[0].FindMorphChannel(nativeNode).GetMorphSampler();
                for (var key = 0; key < track.Times.Count; key++)
                {
                    var time = track.Times[key];
                    Assert.Equal(nativeSampler.CreateCurveSampler().GetPoint(time), sampler.CreateCurveSampler().GetPoint(time));
                    if (key > 0)
                    {
                        var middle = (time + track.Times[key - 1]) * 0.5f;
                        Assert.Equal(nativeSampler.CreateCurveSampler().GetPoint(middle), sampler.CreateCurveSampler().GetPoint(middle));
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

    /// <summary>Creates a native-path comparison document sharing stable source objects without modifying them.</summary>
    private static LegacyModelDocument NativeCopy(LegacyModelDocument source)
    {
        var copy = new LegacyModelDocument { Name = source.Name, Animation = source.Animation, TriangleCount = source.TriangleCount };
        copy.Scenes.AddRange(source.Scenes);
        copy.Nodes.AddRange(source.Nodes);
        copy.Meshes.AddRange(source.Meshes);
        copy.Materials.AddRange(source.Materials);
        copy.Textures.AddRange(source.Textures);
        return copy;
    }
}
