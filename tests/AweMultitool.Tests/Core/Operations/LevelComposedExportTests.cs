// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Formats.Mesh;
using SharpGLTF.Schema2;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models.Import;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks opt-in level publication against the complete scene prepared for native Levels.</summary>
public sealed class LevelComposedExportTests(TestPaths paths)
{
    /// <summary>Whole levels and exact duplicate props retain prepared appearance, source identities and actual summary counts.</summary>
    /// <param name="prop">Whether selection names one exact original directory occurrence.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RegisteredExportUsesPreparedSceneAndActualCounts(bool prop)
    {
        using var directory = new ModelExportTestDirectory();
        using var artwork = new OmtThumbnailFixture();
        var bytes = OmtNativePreviewAdmissionTests.Container(artwork.Payload);
        var second = OmtFile.ReadStrict(bytes, TestContext.Current.CancellationToken).SourceEntries[1];
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(second.RecordOffset), 1);
        BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(second.Offset + 50), 9);
        var input = await WriteSourceAsync(directory, bytes);
        var token = TestContext.Current.CancellationToken;
        var options = new LevelAssemblyOptions { IncludeCollision = true, IncludeSky = false, IncludeSprites = false };
        var prepared = LevelPreviewBuilder.PrepareComposed(input, null, prop ? 1 : null, options,
            shapeOrdinal: prop ? 1 : null, cancellationToken: token);
        var expected = Assert.IsType<ModelDocument>(prepared.Preparation.SharedScene);
        Assert.Null(prepared.Preparation.Document);
        Assert.NotEmpty(expected.NativeStates);
        using var source = OmSceneSource.Open(input, cancellationToken: token);
        var output = Path.Combine(directory.Root, "export");
        LevelExportSummary? observed = null;
        var request = new LevelExportRequest(input, null, options, output, "level",
            ShapeId: prop ? 1 : null, ShapeOrdinal: prop ? 1 : null, BorrowedSource: source)
        {
            PreserveScene = true,
            Assembled = summary => { Assert.False(Directory.Exists(output)); observed = summary; }
        };

        var result = await AweOperations.ExportLevelAsync(request, token);

        Assert.Same(observed, result.Summary);
        AssertSummary(prepared, result, prop ? 1 : 4);
        var graph = ModelRoot.Load(result.OutputPath!);
        Assert.Equal(expected.Materials.Count, graph.LogicalMaterials.Count);
        Assert.Equal(expected.Images.Count, graph.LogicalImages.Count);
        Assert.Equal(expected.Nodes.Count, graph.LogicalNodes.Count);
        AssertExtras(expected.ExtrasJson, graph.Extras);
        for (var node = 0; node < expected.Nodes.Count; node++)
        {
            Assert.Equal(expected.Nodes[node].MeshIndex, graph.LogicalNodes[node].Mesh?.LogicalIndex);
            AssertExtras(expected.Nodes[node].ExtrasJson, graph.LogicalNodes[node].Extras);
        }
        for (var material = 0; material < expected.Materials.Count; material++)
        {
            var before = expected.Materials[material];
            var after = graph.LogicalMaterials[material];
            Assert.Equal(before.Name, after.Name);
            Assert.Equal(before.BaseColor, after.FindChannel("BaseColor")!.Value.Color);
            Assert.Equal(before.DoubleSided, after.DoubleSided);
            Assert.Equal(before.Unlit, after.Unlit);
            Assert.Equal(before.AlphaMode switch
            {
                SceneAlphaMode.Mask => AlphaMode.MASK,
                SceneAlphaMode.Blend => AlphaMode.BLEND,
                _ => AlphaMode.OPAQUE
            }, after.Alpha);
            AssertExtras(before.ExtrasJson, after.Extras);
        }
        for (var image = 0; image < expected.Images.Count; image++)
            Assert.Equal(expected.Images[image].CopyContent(), graph.LogicalImages[image].Content.Content.ToArray());
        var readback = SceneGlbImporter.Read(await File.ReadAllBytesAsync(result.OutputPath!, token), "prepared level",
            cancellationToken: token);
        Assert.Equal(expected.Meshes.Count, readback.Meshes.Count);
        for (var mesh = 0; mesh < expected.Meshes.Count; mesh++)
        {
            var before = Assert.Single(expected.Meshes[mesh].Primitives);
            var after = Assert.Single(readback.Meshes[mesh].Primitives);
            Assert.Equal(before.MaterialIndex, after.MaterialIndex);
            Assert.Equal(before.Vertices, after.Vertices);
            Assert.Equal(before.Indices, after.Indices);
        }
        if (prop)
        {
            Assert.Equal(new Vector3(9, 2, -6), Assert.Single(Assert.Single(readback.Meshes).Primitives).Vertices[0].Position);
            var metadata = Assert.Single(graph.LogicalNodes).Extras!["aweOmtAppearance"]!;
            Assert.Equal(1, metadata["directoryOrdinal"]!.GetValue<int>());
            Assert.Equal(1, metadata["chunkId"]!.GetValue<int>());
        }
        else Assert.Equal(4, result.Triangles);
        using var cursor = source.OpenRead(source.Entries[0], token);
        Assert.NotEqual(-1, cursor.ReadByte());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(input, token));
    }

    /// <summary>Cancellation in the assembly observer cannot create a destination or retire the borrowed source.</summary>
    [Fact]
    public async Task CancellationAfterComposedAssemblyLeavesOutputAbsent()
    {
        using var directory = new ModelExportTestDirectory();
        var input = await WriteSourceAsync(directory, OmtNativePreviewAdmissionTests.Container([]));
        var token = TestContext.Current.CancellationToken;
        using var source = OmSceneSource.Open(input, cancellationToken: token);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var output = Path.Combine(directory.Root, "export");
        var assembled = false;
        var request = new LevelExportRequest(input, null, new() { IncludeSky = false }, output, "level", BorrowedSource: source)
        {
            PreserveScene = true,
            Assembled = summary =>
            {
                Assert.Equal(2, summary.TriangleCount);
                assembled = true;
                cancellation.Cancel();
            }
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.ExportLevelAsync(request, cancellation.Token));
        Assert.True(assembled);
        Assert.False(Directory.Exists(output));
        using var cursor = source.OpenRead(source.Entries[0], token);
        Assert.NotEqual(-1, cursor.ReadByte());
    }

    /// <summary>Source retirement after assembly cancels publication even when the export request token remains active.</summary>
    /// <param name="preserveScene">Whether the completed input uses the full prepared scene or legacy assembly.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SourceCancellationAfterAssemblyCannotPublish(bool preserveScene)
    {
        using var directory = new ModelExportTestDirectory();
        var input = await WriteSourceAsync(directory, OmtNativePreviewAdmissionTests.Container([]));
        var token = TestContext.Current.CancellationToken;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var source = OmSceneSource.Open(input, cancellationToken: lifetime.Token);
        var output = Path.Combine(directory.Root, "export");
        var observed = false;
        var request = new LevelExportRequest(input, null, new() { IncludeSky = false }, output, "level", BorrowedSource: source)
        {
            PreserveScene = preserveScene,
            Assembled = _ => { observed = true; lifetime.Cancel(); }
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AweOperations.ExportLevelAsync(request, token));
        Assert.True(observed);
        Assert.False(token.IsCancellationRequested);
        Assert.False(Directory.Exists(output));
        await source.DisposeAsync();
        using var exclusive = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>Invalid scenario/prop combinations and stale ordinal selections cannot publish a substitute scene.</summary>
    /// <param name="invalid">The caller's incompatible or stale selection.</param>
    [Theory]
    [InlineData("prop and scenario")]
    [InlineData("ordinal and scenario")]
    [InlineData("unregistered scenario")]
    [InlineData("non-shape ordinal")]
    [InlineData("absent ordinal")]
    public async Task InvalidSelectionsLeaveBorrowedSourceUsable(string invalid)
    {
        using var directory = new ModelExportTestDirectory();
        var input = await WriteSourceAsync(directory, OmtNativePreviewAdmissionTests.Container([]));
        var token = TestContext.Current.CancellationToken;
        using var source = OmSceneSource.Open(input, cancellationToken: token);
        var output = Path.Combine(directory.Root, "export");
        var scenario = invalid.EndsWith("scenario", StringComparison.Ordinal)
            ? new LevelScenario(input, Path.Combine(directory.Root, "unknown.gam")) : null;
        var request = new LevelExportRequest(input, scenario, new(), output, "level",
            ShapeId: invalid == "prop and scenario" ? 1 : null,
            ShapeOrdinal: invalid switch { "ordinal and scenario" => 0, "non-shape ordinal" => 4, "absent ordinal" => 999, _ => null },
            BorrowedSource: source)
        { PreserveScene = true };
        if (scenario is not null)
            await Assert.ThrowsAsync<ArgumentException>(() => AweOperations.ExportLevelAsync(request, token));
        else await Assert.ThrowsAsync<InvalidDataException>(() => AweOperations.ExportLevelAsync(request, token));
        Assert.False(Directory.Exists(output));
        using var cursor = source.OpenRead(source.Entries[0], token);
        Assert.NotEqual(-1, cursor.ReadByte());
    }

    /// <summary>Malformed input never produces a composed export or leaves an operation-owned file handle alive.</summary>
    [Fact]
    public async Task InvalidSourceCannotPublishComposedOutput()
    {
        using var directory = new ModelExportTestDirectory();
        var input = await WriteSourceAsync(directory, [1, 2, 3, 4]);
        var output = Path.Combine(directory.Root, "export");
        await Assert.ThrowsAsync<InvalidDataException>(() => AweOperations.ExportLevelAsync(
            new(input, null, new(), output, "level") { PreserveScene = true }, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(output));
        using var exclusive = File.Open(input, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>Actual sequel placements retain every actor clip and rebased rig while default export retains its morph-only policy.</summary>
    [CorpusFact]
    public async Task Level3cExportsEveryPlacedGrannyClipAndJointBinding()
    {
        var build = paths.Build(AweGame.JimmyVsNegatron);
        Assert.SkipUnless(build is not null, "Jimmy vs. Negatron is not staged.");
        var path = build.File("omt/level3c.omt");
        Assert.SkipUnless(path is not null, "The sequel level with placed Granny actors is not staged.");
        var token = TestContext.Current.CancellationToken;
        var options = new LevelAssemblyOptions { IncludeSprites = false, IncludeSky = false };
        var prepared = LevelAssembler.Prepare(path, null, options, token);
        var expected = Assert.IsType<ModelDocument>(prepared.Preparation.SharedScene);
        var composition = Assert.IsType<Slfx77.Multitool.Core.Models.Composition.ModelCompositionResult>(prepared.Composition);
        var actors = composition.Placements.Where(static placement =>
            placement.Placement.Model.SourceFormat == "Granny1" && placement.Placement.Model.Animations.Count > 0).ToArray();
        Assert.NotEmpty(actors);
        Assert.Empty(prepared.Warnings);
        using var directory = new ModelExportTestDirectory();
        using var source = OmSceneSource.Open(path, cancellationToken: token);
        var result = await AweOperations.ExportLevelAsync(new(path, null, options, directory.Root, "composed", BorrowedSource: source)
        { PreserveScene = true }, token);
        AssertSummary(prepared, result, source.Entries.Count(static entry => entry.Directory == OmtFile.ShapeType));
        var bytes = await File.ReadAllBytesAsync(result.OutputPath!, token);
        var json = JsonNode.Parse(bytes.AsSpan(20, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12))))!;
        var metadata = json["extras"]!["aweAnimationTimeline"]!;
        Assert.Equal(1, metadata["version"]!.GetValue<int>());
        var timeline = Assert.IsType<SceneAnimationTimeline>(prepared.Timeline);
        var policies = metadata["clips"]!.AsArray();
        Assert.Equal(timeline.Clips.Count, policies.Count);
        for (var index = 0; index < timeline.Clips.Count; index++)
        {
            var policy = timeline.Clips[index];
            var row = policies[index]!;
            var clip = expected.Animations[policy.ClipIndex];
            int? standardIndex = clip.TransformTracks.Count > 0 || clip.MorphTracks.Count > 0
                ? expected.Animations.Take(policy.ClipIndex).Count(static item => item.TransformTracks.Count > 0 || item.MorphTracks.Count > 0)
                : null;
            Assert.Equal(policy.ClipIndex, row["sourceClipIndex"]!.GetValue<int>());
            Assert.Equal(standardIndex, row["animationIndex"]?.GetValue<int>());
            Assert.Equal(policy.IntervalEndSeconds, row["intervalEndSeconds"]?.GetValue<float>());
            Assert.Equal(policy.Loop, row["loop"]!.GetValue<bool>());
            Assert.Equal(policy.Weight, row["weight"]!.GetValue<float>());
        }
        var actual = SceneGlbImporter.Read(bytes, "level3c composed", cancellationToken: token);
        Assert.Equal(expected.Animations.Count, actual.Animations.Count);
        Assert.Equal(expected.Nodes.Count, actual.Nodes.Count);
        Assert.Equal(expected.Skins.Count, actual.Skins.Count);
        Assert.Equal(expected.Meshes.Count, actual.Meshes.Count);
        for (var node = 0; node < expected.Nodes.Count; node++)
        {
            Assert.Equal(expected.Nodes[node].MeshIndex, actual.Nodes[node].MeshIndex);
            Assert.Equal(expected.Nodes[node].SkinIndex, actual.Nodes[node].SkinIndex);
            Assert.Equal(expected.Nodes[node].Children, actual.Nodes[node].Children);
        }
        for (var clip = 0; clip < expected.Animations.Count; clip++) AssertClip(expected.Animations[clip], actual.Animations[clip]);
        for (var skin = 0; skin < expected.Skins.Count; skin++)
        {
            Assert.Equal(expected.Skins[skin].JointNodeIndices, actual.Skins[skin].JointNodeIndices);
            Assert.Equal(expected.Skins[skin].InverseBindMatrices, actual.Skins[skin].InverseBindMatrices);
            Assert.Equal(expected.Skins[skin].SkeletonRootNodeIndex, actual.Skins[skin].SkeletonRootNodeIndex);
        }
        for (var mesh = 0; mesh < expected.Meshes.Count; mesh++)
        {
            Assert.Equal(expected.Meshes[mesh].Primitives.Count, actual.Meshes[mesh].Primitives.Count);
            for (var primitive = 0; primitive < expected.Meshes[mesh].Primitives.Count; primitive++)
                AssertInfluences(expected.Meshes[mesh].Primitives[primitive], actual.Meshes[mesh].Primitives[primitive]);
        }
        foreach (var actor in actors)
        {
            var model = actor.Placement.Model;
            for (var clip = 0; clip < model.Animations.Count; clip++)
            {
                var retained = actual.Animations[actor.AnimationOffset + clip];
                Assert.Equal(model.Animations[clip].Name, retained.Name);
                Assert.Equal(model.Animations[clip].TransformTracks.Select(track => actor.NodeOffset + track.NodeIndex),
                    retained.TransformTracks.Select(static track => track.NodeIndex));
            }
            for (var skin = 0; skin < model.Skins.Count; skin++)
                Assert.Equal(model.Skins[skin].JointNodeIndices.Select(node => actor.NodeOffset + node),
                    actual.Skins[actor.SkinOffset + skin].JointNodeIndices);
        }
        var legacyRequest = new LevelExportRequest(path, null, options, directory.Root, "legacy", BorrowedSource: source);
        Assert.False(legacyRequest.PreserveScene);
        var legacy = await AweOperations.ExportLevelAsync(legacyRequest, token);
        var legacyGraph = ModelRoot.Load(legacy.OutputPath!);
        Assert.NotEmpty(legacyGraph.LogicalSkins);
        // The old merged route retains OMT morph animation, including single-frame holds.
        // It also retains rest-pose skins, but no animated joint tracks; the composed route preserves actor clips.
        Assert.All(legacyGraph.LogicalAnimations.SelectMany(static clip => clip.Channels),
            static channel => Assert.Equal(PropertyPath.weights, channel.TargetNodePath));
        Assert.Equal(0, legacy.Summary.AnimationCount);
        Assert.Equal(result.Summary.EntityCount, legacy.Summary.EntityCount);
        Assert.Equal(result.Summary.MeshCount, legacy.Summary.MeshCount);
        using var cursor = source.OpenRead(source.Entries[0], token);
        Assert.NotEqual(-1, cursor.ReadByte());
    }

    /// <summary>Compares real presentation counts rather than the empty legacy carrier used during composition.</summary>
    private static void AssertSummary(LevelPreviewResult prepared, LevelExportResult result, int shapes)
    {
        var scene = Assert.IsType<ModelDocument>(prepared.Preparation.SharedScene);
        Assert.Equal(shapes, result.Summary.ShapeCount);
        Assert.Equal(scene.Materials.Count, result.Summary.MaterialCount);
        Assert.Equal(scene.Images.Count, result.Summary.TextureCount);
        Assert.Equal(SceneValidation.CountSceneTriangles(scene, TestContext.Current.CancellationToken), result.Summary.TriangleCount);
        Assert.Equal(result.Summary.TriangleCount, result.Triangles);
        Assert.Equal(prepared.EntityCount, result.Summary.EntityCount);
        Assert.Equal(prepared.SpriteCount, result.Summary.SpriteCount);
        Assert.Equal(prepared.MeshCount, result.Summary.MeshCount);
        Assert.Equal(scene.Animations.Count, result.Summary.AnimationCount);
        Assert.Equal(prepared.SkyContainer, result.Summary.SkyContainer);
        Assert.Equal(prepared.Warnings, result.Summary.Warnings);
    }

    /// <summary>Checks original metadata fields while permitting the maintained writer's additional declarations.</summary>
    private static void AssertExtras(string? source, JsonNode? actual)
    {
        if (source is null) return;
        foreach (var entry in JsonNode.Parse(source)!.AsObject())
            Assert.True(JsonNode.DeepEquals(entry.Value, actual?[entry.Key]), $"Source metadata '{entry.Key}' changed.");
    }

    /// <summary>Compares every keyed component and native channel by exact source clip and target index.</summary>
    private static void AssertClip(SceneAnimation expected, SceneAnimation actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        var duration = expected.DurationSeconds ?? expected.TransformTracks.SelectMany(static track => track.Times)
            .Concat(expected.MorphTracks.SelectMany(static track => track.Times))
            .Concat(expected.MatrixTracks.SelectMany(static track => track.Times)).DefaultIfEmpty(0).Max();
        Assert.Equal(duration, actual.DurationSeconds);
        Assert.Equal(expected.TransformTracks.Count, actual.TransformTracks.Count);
        for (var track = 0; track < expected.TransformTracks.Count; track++)
        {
            var before = expected.TransformTracks[track];
            var after = actual.TransformTracks[track];
            Assert.Equal(before.NodeIndex, after.NodeIndex);
            Assert.Equal(before.Property, after.Property);
            Assert.Equal(before.Interpolation, after.Interpolation);
            Assert.Equal(before.Times, after.Times);
            Assert.Equal(before.Values, after.Values);
        }
        Assert.Equal(expected.MorphTracks.Count, actual.MorphTracks.Count);
        for (var track = 0; track < expected.MorphTracks.Count; track++)
        {
            var before = expected.MorphTracks[track];
            var after = actual.MorphTracks[track];
            Assert.Equal(before.NodeIndex, after.NodeIndex);
            Assert.Equal(before.TargetCount, after.TargetCount);
            Assert.Equal(before.Interpolation, after.Interpolation);
            Assert.Equal(before.Times, after.Times);
            Assert.Equal(before.Weights, after.Weights);
        }
        Assert.Equal(expected.MatrixTracks.Count, actual.MatrixTracks.Count);
        for (var track = 0; track < expected.MatrixTracks.Count; track++)
        {
            var before = expected.MatrixTracks[track];
            var after = actual.MatrixTracks[track];
            Assert.Equal(before.NodeIndex, after.NodeIndex);
            Assert.Equal(before.Interpolation, after.Interpolation);
            Assert.Equal(before.CurveDurationSeconds, after.CurveDurationSeconds);
            Assert.Equal(before.Times, after.Times);
            Assert.Equal(before.Matrices, after.Matrices);
        }
        Assert.Equal(expected.TransformBases.Select(static basis => (basis.NodeIndex, basis.PostTransform)),
            actual.TransformBases.Select(static basis => (basis.NodeIndex, basis.PostTransform)));
    }

    /// <summary>Checks all original influence slots and only permits zero-weight padding required by glTF VEC4 sets.</summary>
    private static void AssertInfluences(ScenePrimitive expected, ScenePrimitive actual)
    {
        if (expected.SkinInfluences is not { } before) { Assert.Null(actual.SkinInfluences); return; }
        var after = Assert.IsType<SceneSkinInfluences>(actual.SkinInfluences);
        Assert.Equal(expected.Vertices.Count, actual.Vertices.Count);
        Assert.True(after.InfluencesPerVertex >= before.InfluencesPerVertex);
        for (var vertex = 0; vertex < expected.Vertices.Count; vertex++)
            for (var influence = 0; influence < after.InfluencesPerVertex; influence++)
            {
                var offset = vertex * after.InfluencesPerVertex + influence;
                if (influence < before.InfluencesPerVertex)
                {
                    var sourceOffset = vertex * before.InfluencesPerVertex + influence;
                    Assert.Equal(before.JointIndices[sourceOffset], after.JointIndices[offset]);
                    Assert.Equal(before.Weights[sourceOffset], after.Weights[offset]);
                }
                else Assert.Equal(0, after.Weights[offset]);
            }
    }

    /// <summary>Writes only synthetic input into the existing bounded temporary fixture owner.</summary>
    /// <remarks>
    ///     The container stands one folder below the test's own root. The level reader looks for a container's entity
    ///     file in the folder above it and everything below that; directly in the root, that is the folder every
    ///     test's root shares, where another test's <c>fixture.gam</c> may stand for a moment.
    /// </remarks>
    private static async Task<string> WriteSourceAsync(ModelExportTestDirectory directory, byte[] bytes)
    {
        var folder = Path.Combine(directory.Root, "omt");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "fixture.omt");
        await File.WriteAllBytesAsync(path, bytes, TestContext.Current.CancellationToken);
        return path;
    }
}
