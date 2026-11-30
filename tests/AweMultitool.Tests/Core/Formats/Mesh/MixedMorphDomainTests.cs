using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks analytical pose and export fidelity for one mesh with static and unequal primitive pose domains.</summary>
public sealed class MixedMorphDomainTests
{
    private static readonly float[] PoseTimes = [0, 1, 2];
    private static readonly float[] PoseWeights = [0, 0, 1, 0, 0, 1];
    private static readonly float[] SampleTimes = [0, 1, 2, .5f, 1.5f, 1, 0];
    private static readonly int[] SourceTargetCounts = [0, 1, 2];
    private static readonly int[] TriangleIndices = [0, 1, 2, 3, 2, 1];
    private static readonly Vector4 MaterialColor = new(1, .5f, .25f, 1);

    /// <summary>Static-first meshes gain the full pose clock, with zero trailing deltas and independent mesh instances.</summary>
    [Fact]
    public void NativeAdaptationCompletesOrdinalDomainsAndEvaluatesAbsolutePoses()
    {
        var document = Fixture();
        var assertUnchanged = Snapshot(document);
        var token = TestContext.Current.CancellationToken;
        Assert.True(NativeModelPreviewAdmission.TryAdapt(document, out var scene, out var reason, token), reason);
        Assert.Equal("ASE", scene.SourceFormat);
        Assert.Equal(document.SourceIdentity, scene.SourceIdentity);
        var mesh = Assert.Single(scene.Meshes);
        Assert.Equal(3, mesh.Primitives.Count);
        AssertTiming(JsonNode.Parse(mesh.ExtrasJson!)!["aweAsePoseTiming"]!);
        for (var primitiveIndex = 0; primitiveIndex < mesh.Primitives.Count; primitiveIndex++)
        {
            var primitive = mesh.Primitives[primitiveIndex];
            var source = document.Meshes[0].Primitives[primitiveIndex];
            Assert.Equal(TriangleIndices, primitive.Indices);
            Assert.Equal(4, primitive.Vertices.Count);
            Assert.Equal(source.Vertices.Select(static vertex => vertex.Position), primitive.Vertices.Select(static vertex => vertex.Position));
            Assert.Equal(source.Vertices.Select(static vertex => vertex.Normal), primitive.Vertices.Select(static vertex => vertex.Normal));
            Assert.Equal(source.Vertices.Select(static vertex => vertex.Color), primitive.Vertices.Select(static vertex => vertex.Color));
            Assert.Equal(source.Vertices.Select(static vertex => vertex.TexCoord), primitive.Vertices.Select(static vertex => vertex.TexCoord));
            Assert.Equal(source.ExtrasJson, primitive.ExtrasJson);
            Assert.Equal(2, primitive.MorphTargets.Count);
            for (var target = 0; target < 2; target++)
                Assert.Equal(ExpectedDeltas(primitiveIndex, target), primitive.MorphTargets[target].PositionDeltas);
        }
        var animation = Assert.Single(scene.Animations);
        Assert.Equal(2f, animation.DurationSeconds);
        Assert.Equal(2, animation.MorphTracks.Count);
        for (var node = 0; node < 2; node++)
        {
            var track = animation.MorphTracks[node];
            Assert.Equal(node, track.NodeIndex);
            Assert.Equal(2, track.TargetCount);
            Assert.Equal(PoseTimes, track.Times);
            Assert.Equal(PoseWeights, track.Weights);
        }
        AssertMaterial(Assert.Single(scene.Materials));
        AssertAnalyticalPoses(scene);
        assertUnchanged();
    }

    /// <summary>Application GLB boundaries retain every source vertex, target slot, mesh instance and source metadata.</summary>
    /// <param name="route">The viewer, generated file or saved interchange entry point.</param>
    [Theory]
    [InlineData("viewer")]
    [InlineData("generated")]
    [InlineData("saved")]
    public void SharedExportRetainsCompletedTargetsAndSampledGeometry(string route)
    {
        var document = Fixture();
        var assertUnchanged = Snapshot(document);
        var bytes = Export(document, route);
        var graph = ModelRoot.ParseGLB(bytes);
        var sourceMarker = graph.Extras!["multitoolSceneSource"]!;
        Assert.Equal("ASE", sourceMarker["format"]!.GetValue<string>());
        Assert.Equal(document.Name, sourceMarker["name"]!.GetValue<string>());
        Assert.Equal(document.SourceIdentity, sourceMarker["identity"]!.GetValue<string>());
        Assert.Equal("mixed-domain-source", graph.Extras["fixtureProvenance"]!.GetValue<string>());
        Assert.Equal(document.AnimationSourceIdentity, graph.Extras["aweAnimationSource"]!.GetValue<string>());
        var mesh = Assert.Single(graph.LogicalMeshes);
        Assert.Equal(3, mesh.Primitives.Count);
        AssertTiming(mesh.Extras!["aweAsePoseTiming"]!);
        for (var primitiveIndex = 0; primitiveIndex < mesh.Primitives.Count; primitiveIndex++)
        {
            var primitive = mesh.Primitives[primitiveIndex];
            var source = document.Meshes[0].Primitives[primitiveIndex];
            Assert.Equal(primitiveIndex, primitive.Extras!["sourcePrimitive"]!.GetValue<int>());
            Assert.Equal(source.Vertices.Select(static vertex => vertex.Position), primitive.GetVertexAccessor("POSITION").AsVector3Array());
            Assert.Equal(source.Vertices.Select(static vertex => vertex.Normal), primitive.GetVertexAccessor("NORMAL").AsVector3Array());
            Assert.Equal(source.Vertices.Select(static vertex => vertex.TexCoord), primitive.GetVertexAccessor("TEXCOORD_0").AsVector2Array());
            Assert.Equal(source.Vertices.Select(static vertex => vertex.Color), primitive.GetVertexAccessor("COLOR_0").AsVector4Array());
            Assert.Equal(EncodingType.UNSIGNED_BYTE, primitive.GetVertexAccessor("COLOR_0").Encoding);
            Assert.Equal(TriangleIndices.Select(static index => (uint)index), primitive.IndexAccessor.AsIndicesArray());
            Assert.Equal(2, primitive.MorphTargetsCount);
            for (var target = 0; target < 2; target++)
                Assert.Equal(ExpectedDeltas(primitiveIndex, target), primitive.GetMorphTargetAccessors(target)["POSITION"].AsVector3Array());
        }
        Assert.Equal(2, graph.LogicalNodes.Count);
        var animation = Assert.Single(graph.LogicalAnimations);
        Assert.Equal(2, animation.Channels.Count);
        for (var node = 0; node < graph.LogicalNodes.Count; node++)
        {
            Assert.Same(mesh, graph.LogicalNodes[node].Mesh);
            Assert.Equal(document.Nodes[node].Transform, graph.LogicalNodes[node].LocalMatrix);
            var sampler = animation.FindMorphChannel(graph.LogicalNodes[node]).GetMorphSampler();
            Assert.Equal(PoseTimes, sampler.GetLinearKeys().Select(static key => key.Key));
            foreach (var time in SampleTimes)
            {
                var weights = sampler.CreateCurveSampler().GetPoint(time);
                Assert.Equal(FirstWeight(time), weights[0]);
                Assert.Equal(SecondWeight(time), weights[1]);
            }
        }
        var material = Assert.Single(graph.LogicalMaterials);
        Assert.Equal(AlphaMode.MASK, material.Alpha);
        Assert.Equal(.25f, material.AlphaCutoff);
        Assert.True(material.DoubleSided);
        var prepared = ModelPreviewPreparation.FromGlb(bytes, document.Name, document.SourceIdentity,
            TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        var restored = Assert.IsType<ModelDocument>(prepared.SharedScene);
        foreach (var primitive in Assert.Single(restored.Meshes).Primitives)
        {
            var materialIndex = Assert.IsType<int>(primitive.MaterialIndex);
            Assert.InRange(materialIndex, 0, restored.Materials.Count - 1);
            AssertMaterial(restored.Materials[materialIndex]);
        }
        AssertAnalyticalPoses(restored);
        assertUnchanged();
    }

    /// <summary>The max primitive target count requires one exact time per mesh pose, including the base pose.</summary>
    /// <param name="timing">A missing, incorrectly sized, unordered or nonfinite source clock.</param>
    [Theory]
    [InlineData("missing")]
    [InlineData("too-short")]
    [InlineData("too-long")]
    [InlineData("descending")]
    [InlineData("nan")]
    [InlineData("infinity")]
    [InlineData("negative")]
    public void InvalidTimingIsStillRejected(string timing)
    {
        var document = Fixture();
        document.Meshes[0].FrameTimes = timing switch
        {
            "missing" => null,
            "too-short" => [0, 1],
            "too-long" => [0, 1, 2, 3],
            "descending" => [0, 2, 1],
            "nan" => [0, float.NaN, 2],
            "infinity" => [0, 1, float.PositiveInfinity],
            _ => [-1, 1, 2]
        };
        var assertUnchanged = Snapshot(document);
        Assert.False(ModelNeutralSceneAdapter.TryAdaptForNative(document, out var scene, out var reason,
            TestContext.Current.CancellationToken));
        Assert.Null(scene);
        Assert.False(string.IsNullOrWhiteSpace(reason));
        assertUnchanged();
    }

    /// <summary>Completing absent target slots does not repair invalid authored vertex-delta arrays during native admission.</summary>
    /// <param name="defect">An invalid length or nonfinite delta in an existing authored target.</param>
    [Theory]
    [InlineData("short")]
    [InlineData("long")]
    [InlineData("nan")]
    [InlineData("infinity")]
    public void MalformedAuthoredTargetsAreStillRejected(string defect)
    {
        var document = Fixture();
        var original = document.Meshes[0].Primitives[1];
        var deltas = defect switch
        {
            "short" => new Vector3[3],
            "long" => new Vector3[5],
            "nan" => new[] { new Vector3(float.NaN, 0, 0), Vector3.Zero, Vector3.Zero, Vector3.Zero },
            _ => new[] { new Vector3(0, float.PositiveInfinity, 0), Vector3.Zero, Vector3.Zero, Vector3.Zero }
        };
        document.Meshes[0].Primitives[1] = new ModelPrimitive
        {
            Name = original.Name,
            MaterialIndex = original.MaterialIndex,
            Vertices = original.Vertices,
            Indices = original.Indices,
            ExtrasJson = original.ExtrasJson,
            MorphTargets = [deltas]
        };
        var assertUnchanged = Snapshot(document);
        Assert.Throws<InvalidDataException>(() => ModelNeutralSceneAdapter.TryAdaptForNative(document, out _, out _,
            TestContext.Current.CancellationToken));
        assertUnchanged();
    }

    /// <summary>Completed scenes own all source buffers and retain their original poses after parser arrays change.</summary>
    [Fact]
    public void AdaptedSceneOwnsAuthoredAndCompletedBuffers()
    {
        var document = Fixture();
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(document, out var scene, out var reason,
            TestContext.Current.CancellationToken), reason);
        var primitive = document.Meshes[0].Primitives[1];
        primitive.Vertices[0] = new ModelVertex(new Vector3(99), Vector3.UnitZ, Vector4.One, Vector2.Zero);
        primitive.Indices[0] = 3;
        primitive.MorphTargets[0][0] = new Vector3(999);
        Assert.IsType<float[]>(document.Meshes[0].FrameTimes)[1] = .25f;
        document.Materials[0].BaseColor = Vector4.Zero;
        document.ExtrasJson = "{}";
        Assert.Equal(TriangleIndices, scene.Meshes[0].Primitives[1].Indices);
        Assert.Equal(PoseTimes, scene.Animations[0].MorphTracks[0].Times);
        Assert.Equal("mixed-domain-source", JsonNode.Parse(scene.ExtrasJson!)!["fixtureProvenance"]!.GetValue<string>());
        AssertMaterial(Assert.Single(scene.Materials));
        AssertAnalyticalPoses(scene);
    }

    /// <summary>Canceled adaptation and both generated-file boundaries leave source domains and disk publication untouched.</summary>
    [Fact]
    public void CancellationLeavesSourceAndOutputUnchanged()
    {
        var document = Fixture();
        var assertUnchanged = Snapshot(document);
        using var output = new ModelExportTestDirectory();
        var token = new CancellationToken(canceled: true);
        Assert.Throws<OperationCanceledException>(() => ModelNeutralSceneAdapter.TryAdaptForNative(document, out _, out _, token));
        Assert.Throws<OperationCanceledException>(() => GltfModelExporter.BuildExportGlbBytes(document, token));
        Assert.Throws<OperationCanceledException>(() => GltfModelExporter.Save(document, output.Root, "mixed", token));
        Assert.False(Directory.Exists(output.Root));
        assertUnchanged();
    }

    /// <summary>Checks analytically specified key, intermediate and backwards-seek poses for every original vertex and placement.</summary>
    private static void AssertAnalyticalPoses(ModelDocument scene)
    {
        var token = TestContext.Current.CancellationToken;
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(0, token);
        Assert.Equal(6, pose.Instances.Count);
        evaluator.EvaluateRest(pose, token);
        AssertPositions(pose, 0);
        foreach (var time in SampleTimes)
        {
            evaluator.EvaluateClip(pose, 0, time, token);
            AssertPositions(pose, time);
        }
        evaluator.EvaluateRest(pose, token);
        AssertPositions(pose, 0);
    }

    /// <summary>Computes expected deformation directly from the fixture's authored poses without sampling another implementation.</summary>
    private static void AssertPositions(ScenePoseWorkspace pose, float time)
    {
        for (var instance = 0; instance < pose.Instances.Count; instance++)
        {
            var identity = pose.Instances[instance];
            Assert.Equal(0, identity.MeshIndex);
            Assert.InRange(identity.NodeIndex, 0, 1);
            Assert.InRange(identity.PrimitiveIndex, 0, 2);
            var positions = pose.GetWorldPositions(instance).Span;
            Assert.Equal(4, positions.Length);
            for (var vertex = 0; vertex < positions.Length; vertex++)
            {
                var delta = identity.PrimitiveIndex switch
                {
                    1 => new Vector3(0, 0, 2 * (vertex + 1) * FirstWeight(time)),
                    2 => new Vector3(2 * (vertex + 1) * FirstWeight(time), 4 * (vertex + 1) * SecondWeight(time), 0),
                    _ => Vector3.Zero
                };
                var expected = RestPosition(identity.PrimitiveIndex, vertex) + Placement(identity.NodeIndex) + delta;
                Assert.True(Vector3.Distance(expected, positions[vertex]) < .0001f,
                    $"Node {identity.NodeIndex}, primitive {identity.PrimitiveIndex}, vertex {vertex}, time {time}: expected {expected}, got {positions[vertex]}.");
            }
        }
    }

    /// <summary>Checks the original per-primitive domains alongside the complete mesh-wide pose clock.</summary>
    private static void AssertTiming(JsonNode timing)
    {
        Assert.Equal(1, timing["version"]!.GetValue<int>());
        Assert.Equal("last-authored-pose", timing["coincidentKeyPolicy"]!.GetValue<string>());
        Assert.Equal(PoseTimes, timing["sourcePoseTimes"]!.AsArray().Select(static value => value!.GetValue<float>()));
        Assert.Equal(SourceTargetCounts, timing["sourceTargetCounts"]!.AsArray().Select(static value => value!.GetValue<int>()));
    }

    /// <summary>Checks source material choices independently of geometry normalization.</summary>
    private static void AssertMaterial(SceneMaterial material)
    {
        Assert.Equal("authored surface", material.Name);
        Assert.Equal(MaterialColor, material.BaseColor);
        Assert.Equal(SceneAlphaMode.Mask, material.AlphaMode);
        Assert.Equal(.25f, material.AlphaCutoff);
        Assert.True(material.DoubleSided);
        Assert.True(material.Unlit);
    }

    /// <summary>Uses actual application entry points, including committed interchange output.</summary>
    private static byte[] Export(LegacyModelDocument document, string route)
    {
        var token = TestContext.Current.CancellationToken;
        if (route == "saved")
        {
            using var output = new ModelExportTestDirectory();
            var saved = GltfModelExporter.Save(document, output.Root, "mixed", token);
            Assert.Equal(12, saved.Triangles);
            return File.ReadAllBytes(Assert.IsType<string>(saved.OutputPath));
        }
        var generated = route == "viewer"
            ? GltfModelExporter.BuildGlbBytes(document)
            : GltfModelExporter.BuildExportGlbBytes(document, token);
        Assert.Equal(12, generated.Triangles);
        return Assert.IsType<byte[]>(generated.GlbBytes);
    }

    /// <summary>Retains source array values, target counts, material settings and provenance across each operation.</summary>
    private static Action Snapshot(LegacyModelDocument document)
    {
        var mesh = document.Meshes[0];
        var times = mesh.FrameTimes?.ToArray();
        var vertices = mesh.Primitives.Select(static primitive => primitive.Vertices.ToArray()).ToArray();
        var indices = mesh.Primitives.Select(static primitive => primitive.Indices.ToArray()).ToArray();
        var targets = mesh.Primitives.Select(static primitive => primitive.MorphTargets.Select(static target => target.ToArray()).ToArray()).ToArray();
        var extras = document.ExtrasJson;
        return () =>
        {
            Assert.Equal(times, mesh.FrameTimes);
            Assert.Equal(3, mesh.Primitives.Count);
            for (var primitive = 0; primitive < mesh.Primitives.Count; primitive++)
            {
                Assert.Equal(vertices[primitive], mesh.Primitives[primitive].Vertices);
                Assert.Equal(indices[primitive], mesh.Primitives[primitive].Indices);
                Assert.Equal(targets[primitive].Length, mesh.Primitives[primitive].MorphTargets.Count);
                for (var target = 0; target < targets[primitive].Length; target++)
                    Assert.Equal(targets[primitive][target], mesh.Primitives[primitive].MorphTargets[target]);
            }
            Assert.Equal(extras, document.ExtrasJson);
            Assert.Equal(MaterialColor, document.Materials[0].BaseColor);
            Assert.Equal(ModelAlphaMode.Mask, document.Materials[0].AlphaMode);
            Assert.Equal(.25f, document.Materials[0].AlphaCutoff);
            Assert.True(document.Materials[0].DoubleSided);
            Assert.True(document.Materials[0].Unlit);
            Assert.Equal(12, document.TriangleCount);
        };
    }

    /// <summary>Creates distinct source identities even for vertices whose complete rest attributes coincide.</summary>
    private static LegacyModelDocument Fixture()
    {
        var document = new LegacyModelDocument
        {
            Name = "same",
            SourceKind = ModelSourceKind.Ase,
            SourceIdentity = "fixture:mixed-ase",
            AnimationSourceIdentity = "fixture:mixed-poses",
            ExtrasJson = "{\"fixtureProvenance\":\"mixed-domain-source\"}"
        };
        document.Materials.Add(new RenderMaterial
        {
            Name = "authored surface",
            BaseColor = MaterialColor,
            AlphaMode = ModelAlphaMode.Mask,
            AlphaCutoff = .25f,
            DoubleSided = true,
            Unlit = true
        });
        var mesh = new ModelMesh { Name = "same", FrameTimes = PoseTimes.ToArray() };
        for (var primitive = 0; primitive < 3; primitive++)
        {
            mesh.Primitives.Add(new ModelPrimitive
            {
                Name = "same",
                MaterialIndex = 0,
                Indices = TriangleIndices.ToArray(),
                ExtrasJson = new JsonObject { ["sourcePrimitive"] = primitive }.ToJsonString(),
                Vertices = Enumerable.Range(0, 4).Select(vertex => new ModelVertex(
                    RestPosition(primitive, vertex), Vector3.UnitZ,
                    vertex == 1 ? new Vector4(0, 1, 0, 1) : new Vector4(1, 0, 0, 1),
                    vertex switch { 1 => Vector2.UnitX, 2 => Vector2.UnitY, _ => Vector2.Zero })).ToArray(),
                MorphTargets = Enumerable.Range(0, primitive).Select(target => ExpectedDeltas(primitive, target)).ToArray()
            });
        }
        document.Meshes.Add(mesh);
        for (var node = 0; node < 2; node++)
            document.Nodes.Add(new ModelNode { Name = "same", MeshIndex = 0, Transform = Matrix4x4.CreateTranslation(Placement(node)) });
        var scene = new ModelScene { Name = "same" };
        scene.RootNodeIndices.AddRange([0, 1]);
        document.Scenes.Add(scene);
        document.RecomputeTriangleCount();
        return document;
    }

    /// <summary>Returns a complete authored delta array, or zero for a trailing pose outside this primitive's source domain.</summary>
    private static Vector3[] ExpectedDeltas(int primitive, int target) => Enumerable.Range(1, 4).Select(vertex => (primitive, target) switch
    {
        (1, 0) => new Vector3(0, 0, 2 * vertex),
        (2, 0) => new Vector3(2 * vertex, 0, 0),
        (2, 1) => new Vector3(0, 4 * vertex, 0),
        _ => Vector3.Zero
    }).ToArray();

    /// <summary>Separates primitives spatially while vertices zero and three deliberately coincide.</summary>
    private static Vector3 RestPosition(int primitive, int vertex) => new Vector3(5 * primitive, 0, 0) + (vertex switch
    {
        1 => new Vector3(2, 0, 0),
        2 => new Vector3(0, 2, 0),
        _ => Vector3.Zero
    });

    /// <summary>Gives repeated mesh instances independent world transforms.</summary>
    private static Vector3 Placement(int node) => node == 0 ? new Vector3(-3, 0, 0) : new Vector3(0, 10, 0);

    /// <summary>The first target rises from rest at zero, peaks at one and returns to zero at the final key.</summary>
    private static float FirstWeight(float time) => 1 - Math.Abs(time - 1);

    /// <summary>The second target starts at the middle key and reaches its complete delta at the final key.</summary>
    private static float SecondWeight(float time) => Math.Max(0, time - 1);
}
