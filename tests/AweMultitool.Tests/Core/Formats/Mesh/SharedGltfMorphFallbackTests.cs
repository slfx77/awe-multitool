using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Compares prepared morph clocks with actual retained legacy output and preserves strict source admission.</summary>
public sealed class SharedGltfMorphFallbackTests
{
    private static readonly float[] FastClock = [0, .25f, .75f];
    private static readonly float[] SlowClock = [0, 2, 4];
    private static readonly float[] DocumentFallbackClock = [2, 1 / 30f, 2 / 30f];

    /// <summary>Browser and staged file exports retain the legacy keys, weights and sampled poses for irregular clocks.</summary>
    /// <param name="clock">The independently authored clock case.</param>
    /// <param name="disk">Whether to exercise staged Save instead of browser preparation.</param>
    [Theory]
    [InlineData("missing", false)]
    [InlineData("missing", true)]
    [InlineData("empty", false)]
    [InlineData("empty", true)]
    [InlineData("short", false)]
    [InlineData("short", true)]
    [InlineData("long", false)]
    [InlineData("long", true)]
    [InlineData("descending", false)]
    [InlineData("descending", true)]
    [InlineData("base-last", false)]
    [InlineData("base-last", true)]
    [InlineData("coincident", false)]
    [InlineData("coincident", true)]
    public void IrregularClocksKeepLegacyOutput(string clock, bool disk)
    {
        var source = Fixture(ModelSourceKind.Ase, Clock(clock));
        var unchanged = Snapshot(source);
        var token = TestContext.Current.CancellationToken;
        var coincident = clock == "coincident";
        Assert.Equal(coincident, ModelNeutralSceneAdapter.TryAdapt(source, out _, out _, token));
        Assert.Equal(coincident, ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out _, token));

        var graph = AssertLegacyEquivalent(source, Fixture(ModelSourceKind.Generic, Clock(clock)), disk);
        if (coincident)
        {
            Assert.Null(graph.Extras?["aweMorphTimingFallback"]);
            Assert.Same(source, AweExportMorphTiming.Prepare(source, token));
        }
        else
        {
            var metadata = Fallback(graph);
            Assert.Null(metadata["sourceDocumentFrameTimes"]);
            var mesh = Assert.Single(metadata["meshes"]!.AsArray())!;
            Assert.Equal(0, mesh["preparedMesh"]!.GetValue<int>());
            AssertClock(source.Meshes[0].FrameTimes, mesh["sourceFrameTimes"]);
            AssertClock(EffectiveClock(clock), mesh["poseTimes"]);
            Assert.Equal(clock is "missing" or "empty" ? "30fps" : "mesh-name", mesh["clockOrigin"]!.GetValue<string>());
            Assert.Equal(Math.Min(source.Meshes[0].FrameTimes?.Count ?? 0, 3), mesh["fallbackStartPose"]!.GetValue<int>());
            var prepared = AweExportMorphTiming.Prepare(source, token);
            Assert.Same(source.Meshes[0].Primitives[0], prepared.Meshes[0].Primitives[0]);
            Assert.Same(source.Meshes[0].Primitives[0].MorphTargets, prepared.Meshes[0].Primitives[0].MorphTargets);
        }
        unchanged();
        Assert.Equal(coincident, ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out _, token));
    }

    /// <summary>One irregular clock activates the old first-nonempty ordinal name lookup for every matching mesh.</summary>
    /// <param name="disk">Whether to compare staged files rather than browser output.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FallbackUsesFirstNonemptyMatchingMeshClock(bool disk)
    {
        var source = Fixture(ModelSourceKind.Ase, [], FastClock.ToArray(), SlowClock.ToArray());
        var unchanged = Snapshot(source);
        var graph = AssertLegacyEquivalent(source,
            Fixture(ModelSourceKind.Generic, [], FastClock.ToArray(), SlowClock.ToArray()), disk);
        var metadata = Fallback(graph);
        var provider = Assert.Single(metadata["sourceMeshClocks"]!.AsArray())!;
        Assert.Equal(1, provider["sourceMesh"]!.GetValue<int>());
        Assert.Equal("same", provider["name"]!.GetValue<string>());
        AssertClock(FastClock, provider["frameTimes"]);
        var meshes = metadata["meshes"]!.AsArray();
        Assert.Equal(3, meshes.Count);
        for (var index = 0; index < meshes.Count; index++)
        {
            var mesh = meshes[index]!;
            Assert.Equal(index, mesh["preparedMesh"]!.GetValue<int>());
            Assert.Equal("mesh-name", mesh["clockOrigin"]!.GetValue<string>());
            Assert.Equal(1, mesh["clockSourceMesh"]!.GetValue<int>());
            AssertClock(source.Meshes[index].FrameTimes, mesh["sourceFrameTimes"]);
            AssertClock(FastClock, mesh["poseTimes"]);
            Assert.Equal(FastClock, graph.LogicalAnimations[0].FindMorphChannel(graph.LogicalNodes[index])
                .GetMorphSampler().GetLinearKeys().Select(static key => key.Key));
        }
        unchanged();
    }

    /// <summary>An earlier empty mesh remains the authoritative same-name clock provider after geometry recovery removes it.</summary>
    /// <param name="disk">Whether to compare staged files rather than browser output.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RemovedEmptyMeshStillSuppliesItsOriginalClock(bool disk)
    {
        var source = Fixture(ModelSourceKind.Ase, FastClock.ToArray(), null, SlowClock.ToArray());
        var legacy = Fixture(ModelSourceKind.Generic, FastClock.ToArray(), null, SlowClock.ToArray());
        source.Meshes[0].Primitives.Clear();
        legacy.Meshes[0].Primitives.Clear();
        source.RecomputeTriangleCount();
        legacy.RecomputeTriangleCount();
        var metadata = Fallback(AssertLegacyEquivalent(source, legacy, disk));
        var provider = Assert.Single(metadata["sourceMeshClocks"]!.AsArray())!;
        Assert.Equal(0, provider["sourceMesh"]!.GetValue<int>());
        AssertClock(FastClock, provider["frameTimes"]);
        var meshes = metadata["meshes"]!.AsArray();
        Assert.Equal(2, meshes.Count);
        for (var index = 0; index < meshes.Count; index++)
        {
            Assert.Equal(index, meshes[index]!["preparedMesh"]!.GetValue<int>());
            Assert.Equal(0, meshes[index]!["clockSourceMesh"]!.GetValue<int>());
            AssertClock(FastClock, meshes[index]!["poseTimes"]);
        }
        Assert.Empty(source.Meshes[0].Primitives);
        Assert.Null(source.Meshes[1].FrameTimes);
        Assert.Equal(SlowClock, source.Meshes[2].FrameTimes);
    }

    /// <summary>Newly admitted OMT material fallback retains the legacy name clock even when each local clock is regular.</summary>
    /// <param name="disk">Whether to compare staged files rather than browser output.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnresolvedOmtMaterialKeepsItsFormerLegacyClockLookup(bool disk)
    {
        var source = Fixture(ModelSourceKind.Omt, FastClock.ToArray(), SlowClock.ToArray());
        var legacy = Fixture(ModelSourceKind.Generic, FastClock.ToArray(), SlowClock.ToArray());
        SetUnresolvedMaterial(source);
        SetUnresolvedMaterial(legacy);
        var unchanged = Snapshot(source);
        var metadata = Fallback(AssertLegacyEquivalent(source, legacy, disk));
        Assert.All(metadata["meshes"]!.AsArray(), mesh =>
        {
            Assert.Equal(0, mesh!["clockSourceMesh"]!.GetValue<int>());
            AssertClock(FastClock, mesh["poseTimes"]);
        });
        unchanged();
    }

    /// <summary>A short document clock supplies its authored prefix and fills only missing poses at thirty frames per second.</summary>
    /// <param name="disk">Whether to test staged file output.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DocumentClockFallbackRetainsItsPrefixAndMissingPosePolicy(bool disk)
    {
        var source = Fixture(ModelSourceKind.Ase, (float[]?)null);
        source.Animation = new ModelMorphAnimation("document", [2]);
        var legacy = Fixture(ModelSourceKind.Generic, (float[]?)null);
        legacy.Animation = new ModelMorphAnimation("document", [2]);
        var unchanged = Snapshot(source);
        var metadata = Fallback(AssertLegacyEquivalent(source, legacy, disk));
        AssertClock(source.Animation.FrameTimes, metadata["sourceDocumentFrameTimes"]);
        Assert.Empty(metadata["sourceMeshClocks"]!.AsArray());
        var mesh = Assert.Single(metadata["meshes"]!.AsArray())!;
        Assert.Equal("document", mesh["clockOrigin"]!.GetValue<string>());
        Assert.Null(mesh["clockSourceMesh"]);
        Assert.Equal(1, mesh["fallbackStartPose"]!.GetValue<int>());
        AssertClock(DocumentFallbackClock, mesh["poseTimes"]);
        unchanged();
    }

    /// <summary>Valid equal-name meshes preserve the shared indexed clocks instead of entering the old name lookup.</summary>
    /// <param name="disk">Whether to test staged file output.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidClocksRetainIndependentMeshIdentity(bool disk)
    {
        var source = Fixture(ModelSourceKind.Ase, FastClock.ToArray(), SlowClock.ToArray());
        Assert.Same(source, AweExportMorphTiming.Prepare(source, TestContext.Current.CancellationToken));
        var graph = ModelRoot.ParseGLB(Export(source, disk));
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        Assert.Null(graph.Extras?["aweMorphTimingFallback"]);
        Assert.Equal(FastClock, graph.LogicalAnimations[0].FindMorphChannel(graph.LogicalNodes[0])
            .GetMorphSampler().GetLinearKeys().Select(static key => key.Key));
        Assert.Equal(SlowClock, graph.LogicalAnimations[0].FindMorphChannel(graph.LogicalNodes[1])
            .GetMorphSampler().GetLinearKeys().Select(static key => key.Key));
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(source, out _, out _, TestContext.Current.CancellationToken));
    }

    /// <summary>Negative and nonfinite clocks cannot publish invented timing through either production output route.</summary>
    /// <param name="time">The inadmissible authored timestamp.</param>
    [Theory]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void MalformedClocksRemainExplicitFailures(float time)
    {
        var source = Fixture(ModelSourceKind.Ase, [0, time, 1]);
        var unchanged = Snapshot(source);
        var token = TestContext.Current.CancellationToken;
        Assert.Throws<InvalidDataException>(() => AweExportMorphTiming.Prepare(source, token));
        Assert.Throws<InvalidDataException>(() => GltfModelExporter.BuildBrowserGlbBytes(source, token));
        using var output = new ModelExportTestDirectory();
        Assert.Throws<InvalidDataException>(() => GltfModelExporter.Save(source, output.Root, "invalid", token));
        Assert.False(Directory.Exists(output.Root));
        Assert.False(ModelNeutralSceneAdapter.TryAdapt(source, out _, out _, token));
        unchanged();
    }

    /// <summary>Surplus nonfinite source entries remain absent from playback and retain their exact original bit patterns.</summary>
    /// <param name="disk">Whether to compare staged files rather than browser output.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SurplusNonfiniteClockEntriesPreserveLegacyOutputAndExactProvenance(bool disk)
    {
        float[] clock = [0, .25f, .75f, BitConverter.UInt32BitsToSingle(0xFFC12345),
            float.PositiveInfinity, float.NegativeInfinity];
        var source = Fixture(ModelSourceKind.Ase, clock);
        var unchanged = Snapshot(source);
        var graph = AssertLegacyEquivalent(source, Fixture(ModelSourceKind.Generic, clock.ToArray()), disk);
        var metadata = Fallback(graph);
        var mesh = Assert.Single(metadata["meshes"]!.AsArray())!;
        var provider = Assert.Single(metadata["sourceMeshClocks"]!.AsArray())!;
        AssertClock(FastClock, mesh["poseTimes"]);
        Assert.Equal(3, mesh["fallbackStartPose"]!.GetValue<int>());
        JsonArray[] originals = [mesh["sourceFrameTimes"]!.AsArray(), provider["frameTimes"]!.AsArray()];
        string[] expectedBits = ["FFC12345", "7F800000", "FF800000"];
        foreach (var original in originals)
        {
            Assert.Equal(6, original.Count);
            Assert.Equal(FastClock, original.Take(3).Select(static value => value!.GetValue<float>()));
            for (var index = 0; index < expectedBits.Length; index++)
            {
                var encoded = original[index + 3]!.AsObject();
                Assert.Single(encoded);
                Assert.Equal(expectedBits[index], encoded["float32Bits"]!.GetValue<string>());
            }
        }
        unchanged();
        Assert.Equal(0xFFC12345u, BitConverter.SingleToUInt32Bits(source.Meshes[0].FrameTimes![3]));
    }

    /// <summary>Existing provenance is protected and canceled work cannot mutate clocks or create staged output.</summary>
    [Fact]
    public void CollisionAndCancellationPreserveOriginalInput()
    {
        var source = Fixture(ModelSourceKind.Ase, (float[]?)null);
        source.ExtrasJson = "{\"aweMorphTimingFallback\":{\"source\":true}}";
        var unchanged = Snapshot(source);
        Assert.Throws<InvalidDataException>(() => AweExportMorphTiming.Prepare(source, TestContext.Current.CancellationToken));
        var canceled = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => AweExportMorphTiming.Prepare(source, canceled));
        Assert.Throws<OperationCanceledException>(() => GltfModelExporter.BuildBrowserGlbBytes(source, canceled));
        using var output = new ModelExportTestDirectory();
        Assert.Throws<OperationCanceledException>(() => GltfModelExporter.Save(source, output.Root, "canceled", canceled));
        Assert.False(Directory.Exists(output.Root));
        unchanged();
    }

    /// <summary>Returns authored irregular clocks without deriving their values from production timing code.</summary>
    /// <param name="clock">The named source fixture.</param>
    /// <returns>A fresh source array, or a missing clock.</returns>
    private static float[]? Clock(string clock) => clock switch
    {
        "missing" => null,
        "empty" => [],
        "short" => [.5f],
        "long" => [0, .5f, 1, 7],
        "descending" => [1, .5f, 0],
        "base-last" => [2, 0, 1],
        "coincident" => [0, 0, .5f],
        _ => throw new ArgumentOutOfRangeException(nameof(clock))
    };

    /// <summary>Specifies the independent legacy pose-domain expectations before sorted duplicate-key lowering.</summary>
    /// <param name="clock">The named source fixture.</param>
    /// <returns>The literal expected clock for the base and two targets.</returns>
    private static float[] EffectiveClock(string clock) => clock switch
    {
        "missing" or "empty" => [0, 1 / 30f, 2 / 30f],
        "short" => [.5f, 1 / 30f, 2 / 30f],
        "long" => [0, .5f, 1],
        _ => Clock(clock)!
    };

    /// <summary>Creates distinct triangle geometry with two retained target slots and deliberately repeated mesh names.</summary>
    /// <param name="kind">The source family, with Generic identifying the frozen legacy fixture.</param>
    /// <param name="clocks">Borrowed source clocks, one per distinct mesh.</param>
    /// <returns>A complete prepared source with unique node names and stable source provenance.</returns>
    private static LegacyModelDocument Fixture(ModelSourceKind kind, params float[]?[] clocks)
    {
        var source = new LegacyModelDocument
        {
            Name = "morph clocks",
            SourceKind = kind,
            SourceIdentity = "fixture:morph-clocks",
            ExtrasJson = "{\"sourceMarker\":37}"
        };
        source.Materials.Add(new RenderMaterial { Name = "plain", Unlit = true });
        for (var index = 0; index < clocks.Length; index++)
        {
            var shift = new Vector3(index * 3, 0, 0);
            var mesh = new ModelMesh { Name = "same", FrameTimes = clocks[index] };
            mesh.Primitives.Add(new ModelPrimitive
            {
                Name = "triangle",
                MaterialIndex = 0,
                Indices = [0, 1, 2],
                Vertices = [new(shift, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                    new(shift + Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                    new(shift + Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)],
                MorphTargets = [new[] { Vector3.UnitZ, 2 * Vector3.UnitZ, 3 * Vector3.UnitZ },
                    new[] { 2 * Vector3.UnitY, 3 * Vector3.UnitY, 4 * Vector3.UnitY }]
            });
            source.Meshes.Add(mesh);
            source.Nodes.Add(new ModelNode { Name = "node-" + index, MeshIndex = index });
        }
        source.RecomputeTriangleCount();
        return source;
    }

    /// <summary>Reads the frozen Generic baseline or exercises the current production output route.</summary>
    /// <param name="source">The unchanged fixture identifying the baseline or current export.</param>
    /// <param name="disk">Whether to publish through Save.</param>
    /// <returns>Frozen legacy or current encoded GLB bytes.</returns>
    private static byte[] Export(LegacyModelDocument source, bool disk) => source.SourceKind == ModelSourceKind.Generic
        ? LegacyGltfBaseline.Read(source, disk)
        : ExportActual(source, disk);

    /// <summary>Runs actual browser or staged disk publication.</summary>
    /// <param name="source">The unchanged prepared fixture.</param>
    /// <param name="disk">Whether to publish through Save.</param>
    /// <returns>The actual encoded GLB after checking its triangle count.</returns>
    private static byte[] ExportActual(LegacyModelDocument source, bool disk)
    {
        var token = TestContext.Current.CancellationToken;
        if (!disk)
        {
            var result = GltfModelExporter.BuildBrowserGlbBytes(source, token);
            Assert.Equal(source.TriangleCount, result.Triangles);
            return Assert.IsType<byte[]>(result.GlbBytes);
        }
        using var output = new ModelExportTestDirectory();
        var saved = GltfModelExporter.Save(source, output.Root, "morph", token);
        Assert.Equal(source.TriangleCount, saved.Triangles);
        return File.ReadAllBytes(Assert.IsType<string>(saved.OutputPath));
    }

    /// <summary>Changes one fixture's binding without changing geometry, target identity or timing.</summary>
    /// <param name="source">The otherwise regular fixture that must enter OMT's material fallback.</param>
    private static void SetUnresolvedMaterial(LegacyModelDocument source)
    {
        var primitive = source.Meshes[0].Primitives[0];
        source.Meshes[0].Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = 999,
            Vertices = primitive.Vertices,
            Indices = primitive.Indices,
            MorphTargets = primitive.MorphTargets
        };
    }

    /// <summary>Checks actual timestamps, complete weight vectors and native sampled poses against frozen legacy output.</summary>
    /// <param name="source">The supported family sent through Shared.</param>
    /// <param name="legacy">The otherwise identical Generic fixture identifying the frozen legacy baseline.</param>
    /// <param name="disk">The common production output route.</param>
    /// <returns>The actual shared graph for provenance assertions.</returns>
    private static ModelRoot AssertLegacyEquivalent(LegacyModelDocument source, LegacyModelDocument legacy, bool disk)
    {
        var actualBytes = Export(source, disk);
        var expectedBytes = Export(legacy, disk);
        var actual = ModelRoot.ParseGLB(actualBytes);
        var expected = ModelRoot.ParseGLB(expectedBytes);
        Assert.NotNull(actual.Extras?["multitoolSceneSource"]);
        Assert.Null(expected.Extras?["multitoolSceneSource"]);
        Assert.Equal(37, actual.Extras!["sourceMarker"]!.GetValue<int>());
        var actualAnimation = Assert.Single(actual.LogicalAnimations);
        var expectedAnimation = Assert.Single(expected.LogicalAnimations);
        Assert.Equal(expectedAnimation.Name, actualAnimation.Name);
        var samples = new SortedSet<float> { 0 };
        foreach (var expectedNode in expected.LogicalNodes.Where(static node => node.Mesh is not null))
        {
            var actualNode = Assert.Single(actual.LogicalNodes, node => node.Name == expectedNode.Name && node.Mesh is not null);
            var expectedKeys = expectedAnimation.FindMorphChannel(expectedNode).GetMorphSampler().GetLinearKeys().ToArray();
            var actualKeys = actualAnimation.FindMorphChannel(actualNode).GetMorphSampler().GetLinearKeys().ToArray();
            Assert.Equal(expectedKeys.Select(static key => key.Key), actualKeys.Select(static key => key.Key));
            for (var key = 0; key < expectedKeys.Length; key++)
            {
                Assert.Equal(expectedKeys[key].Value.ToArray(), actualKeys[key].Value.ToArray());
                samples.Add(expectedKeys[key].Key);
                if (key > 0) samples.Add((expectedKeys[key - 1].Key + expectedKeys[key].Key) / 2);
            }
            Assert.Equal(2, Assert.Single(actualNode.Mesh!.Primitives).MorphTargetsCount);
        }
        AssertSampledPoses(expectedBytes, actualBytes, samples);
        return actual;
    }

    /// <summary>Reopens real GLBs and compares every world-space vertex at authored keys and intervening samples.</summary>
    /// <param name="expectedBytes">The frozen legacy GLB baseline.</param>
    /// <param name="actualBytes">Output from Shared.</param>
    /// <param name="times">The union of exact and midpoint sample times.</param>
    private static void AssertSampledPoses(byte[] expectedBytes, byte[] actualBytes, IEnumerable<float> times)
    {
        var token = TestContext.Current.CancellationToken;
        var expected = Assert.IsType<ModelDocument>(ModelPreviewPreparation.FromGlb(expectedBytes, "legacy", null, token).SharedScene);
        var actual = Assert.IsType<ModelDocument>(ModelPreviewPreparation.FromGlb(actualBytes, "shared", null, token).SharedScene);
        var before = new ScenePoseEvaluator(expected, token);
        var after = new ScenePoseEvaluator(actual, token);
        var expectedPose = before.CreateWorkspace(expected.DefaultSceneIndex, token);
        var actualPose = after.CreateWorkspace(actual.DefaultSceneIndex, token);
        Assert.Equal(expected.Animations[0].DurationSeconds, actual.Animations[0].DurationSeconds);
        Assert.Equal(expectedPose.Instances.Count, actualPose.Instances.Count);
        foreach (var time in times)
        {
            before.EvaluateClip(expectedPose, 0, time, token);
            after.EvaluateClip(actualPose, 0, time, token);
            for (var instance = 0; instance < expectedPose.Instances.Count; instance++)
            {
                var left = expectedPose.GetWorldPositions(instance).Span;
                var right = actualPose.GetWorldPositions(instance).Span;
                Assert.Equal(left.Length, right.Length);
                for (var vertex = 0; vertex < left.Length; vertex++)
                    Assert.True(Vector3.Distance(left[vertex], right[vertex]) < .0001f);
            }
        }
    }

    /// <summary>Requires the documented fallback schema before any detailed clock assertions.</summary>
    /// <param name="graph">The real Shared output.</param>
    /// <returns>The provenance object.</returns>
    private static JsonObject Fallback(ModelRoot graph)
    {
        var metadata = graph.Extras!["aweMorphTimingFallback"]!.AsObject();
        Assert.Equal(1, metadata["version"]!.GetValue<int>());
        Assert.Equal("legacy-name-clock-30fps", metadata["policy"]!.GetValue<string>());
        return metadata;
    }

    /// <summary>Compares complete serialized source clocks while preserving absent versus empty declarations.</summary>
    /// <param name="expected">The original or independently expected clock.</param>
    /// <param name="actual">The corresponding JSON array or null.</param>
    private static void AssertClock(IReadOnlyList<float>? expected, JsonNode? actual)
    {
        if (expected is null) Assert.Null(actual);
        else Assert.Equal(expected, actual!.AsArray().Select(static value => value!.GetValue<float>()));
    }

    /// <summary>Captures identities and independent array values so normalization cannot hide source mutation.</summary>
    /// <param name="source">The source before preparation or publication.</param>
    /// <returns>An assertion that every borrowed geometry and clock value remains unchanged.</returns>
    private static Action Snapshot(LegacyModelDocument source)
    {
        var extras = source.ExtrasJson;
        var animation = source.Animation;
        var documentTimes = animation?.FrameTimes.ToArray();
        var meshes = source.Meshes.ToArray();
        var clocks = meshes.Select(static mesh => mesh.FrameTimes).ToArray();
        var times = clocks.Select(static clock => clock?.ToArray()).ToArray();
        var primitives = meshes.Select(static mesh => Assert.Single(mesh.Primitives)).ToArray();
        var vertices = primitives.Select(static primitive => primitive.Vertices.ToArray()).ToArray();
        var indices = primitives.Select(static primitive => primitive.Indices.ToArray()).ToArray();
        var targetReferences = primitives.Select(static primitive => primitive.MorphTargets.ToArray()).ToArray();
        var targets = primitives.Select(static primitive => primitive.MorphTargets.Select(static target => target.ToArray()).ToArray()).ToArray();
        return () =>
        {
            Assert.Equal(extras, source.ExtrasJson);
            Assert.Same(animation, source.Animation);
            Assert.Equal(documentTimes, source.Animation?.FrameTimes);
            Assert.Equal(meshes.Length, source.Meshes.Count);
            for (var mesh = 0; mesh < meshes.Length; mesh++)
            {
                Assert.Same(meshes[mesh], source.Meshes[mesh]);
                Assert.Same(clocks[mesh], source.Meshes[mesh].FrameTimes);
                Assert.Equal(times[mesh], source.Meshes[mesh].FrameTimes);
                Assert.Same(primitives[mesh], Assert.Single(source.Meshes[mesh].Primitives));
                Assert.Equal(vertices[mesh], primitives[mesh].Vertices);
                Assert.Equal(indices[mesh], primitives[mesh].Indices);
                Assert.Equal(targets[mesh].Length, primitives[mesh].MorphTargets.Count);
                for (var target = 0; target < targets[mesh].Length; target++)
                {
                    Assert.Same(targetReferences[mesh][target], primitives[mesh].MorphTargets[target]);
                    Assert.Equal(targets[mesh][target], primitives[mesh].MorphTargets[target]);
                }
            }
        };
    }
}
