// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Formats.Mesh;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Composition;

namespace AweMultitool.Tests.Core.Formats.Level;

/// <summary>Exercises the opt-in level seam through actual placement and independent skinned animation, without a renderer or GLB writer.</summary>
public sealed class LevelSceneCompositionTests
{
    private static readonly float[] ExpectedLayerTimes = [.5f, 2.5f, .5f, 2.5f];
    private static readonly float[] FullWeights = [.1f, .15f, .2f, .25f, .3f];
    /// <summary>The same synthetic scenario preserves legacy assembly while direct composition retains exact entity occurrences.</summary>
    [Fact]
    public void ComposedScenarioMatchesLegacyPlacementAndOwnsDataAfterSourceRetirement()
    {
        using var fixture = new OmtThumbnailFixture();
        var path = Path.Combine(fixture.Root, "fixture.omt");
        var entityPath = Path.Combine(fixture.Root, "fixture.gam");
        var containerBytes = OmtNativePreviewAdmissionTests.Container(fixture.Payload);
        var entityBytes = EntityPopulation();
        File.WriteAllBytes(path, containerBytes);
        File.WriteAllBytes(entityPath, entityBytes);
        var token = TestContext.Current.CancellationToken;
        var scenario = Assert.Single(LevelAssembler.Scenarios(path, token));
        var options = new LevelAssemblyOptions { IncludeSky = false, StoryProgress = 0 };
        var assembled = LevelAssembler.Build(scenario, options, token);
        var legacy = LevelPreviewBuilder.Prepare(path, scenario, null, options, token);
        var result = LevelPreviewBuilder.PrepareComposed(path, scenario, null, options, cancellationToken: token);

        Assert.Null(legacy.Preparation.SharedScene);
        Assert.Null(legacy.Composition);
        Assert.Null(legacy.Timeline);
        var legacyDocument = Assert.IsType<LegacyModelDocument>(legacy.Preparation.Document);
        Assert.Equal(assembled.Document.TriangleCount, legacyDocument.TriangleCount);
        Assert.Equal(assembled.Document.SourceIdentity, legacyDocument.SourceIdentity);
        Assert.Equal(3, result.EntityCount);
        Assert.Equal(2, result.MeshCount);
        Assert.Equal(0, result.SpriteCount);
        Assert.Equal(assembled.EntityCount, result.EntityCount);
        Assert.Equal(assembled.MeshCount, result.MeshCount);
        Assert.Equal(assembled.Scenario, result.Scenario);
        Assert.Equal(assembled.SkyContainer, result.SkyContainer);
        Assert.Equal(legacy.TextureCount, result.TextureCount);
        Assert.Equal(4, result.Preparation.Triangles);
        Assert.Empty(result.Warnings);
        Assert.Equal(assembled.Warnings, result.Warnings);
        Assert.Null(result.Preparation.Document);
        var scene = Assert.IsType<ModelDocument>(result.Preparation.SharedScene);
        var composition = Assert.IsType<ModelCompositionResult>(result.Composition);
        var timeline = Assert.IsType<SceneAnimationTimeline>(result.Timeline);
        Assert.Same(scene, composition.Document);
        Assert.Same(scene, timeline.Document);
        Assert.Empty(timeline.Clips);
        Assert.Equal(["terrain", "entity:0:duplicate [TEST]", "entity:1:duplicate [TEST]"],
            composition.Placements.Select(static map => map.Placement.Identity));
        var first = composition.Placements[1];
        var second = composition.Placements[2];
        Assert.Same(first.Placement.Model, second.Placement.Model);
        Assert.Equal(Path.GetFullPath(path) + "/omt-shape:0", first.Placement.Model.SourceIdentity);
        Assert.Equal(Path.GetFullPath(path) + "|scenario:" + Path.GetFullPath(entityPath), scene.SourceIdentity);
        Assert.Equal(first.MeshOffset, second.MeshOffset);
        Assert.NotEqual(first.NodeOffset, second.NodeOffset);
        Assert.Equal(new Vector3(10, 20, -30), first.Placement.Transform.Translation);
        Assert.Equal(new Vector3(40, 50, -60), second.Placement.Transform.Translation);
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(legacyDocument, out var legacyScene, out var reason, token), reason);
        Assert.Equal(RestVertices(legacyScene!, token), RestVertices(scene, token));
        Assert.Contains(new Vector3(11, 22, -36), RestVertices(scene, token));
        Assert.Contains(new Vector3(41, 52, -66), RestVertices(scene, token));
        Assert.Equal(containerBytes, File.ReadAllBytes(path));
        Assert.Equal(entityBytes, File.ReadAllBytes(entityPath));
        var pixels = scene.Images.Select(static image => image.CopyContent()).ToArray();
        // Preparation has already retired both inputs; no native device or compatibility encoding is needed.
        using (var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.True(exclusive.CanWrite);
        using (var exclusive = File.Open(entityPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.True(exclusive.CanWrite);
        File.Delete(path);
        File.Delete(entityPath);
        Array.Fill(fixture.Payload, (byte)0);
        Assert.Equal(RestVertices(legacyScene!, token), RestVertices(scene, token));
        for (var index = 0; index < pixels.Length; index++) Assert.Equal(pixels[index], scene.Images[index].CopyContent());
    }

    /// <summary>Repeated full templates keep five influences and both differently timed clips at every placement.</summary>
    [Fact]
    public void SimultaneousTimelinePosesEveryPlacementWithoutMergingClipsOrSkins()
    {
        var token = TestContext.Current.CancellationToken;
        var source = AnimatedSource();
        var collector = new LevelSceneComposition("fixture.omt", "fixture.gam", token);
        collector.Add("first", source, Matrix4x4.CreateTranslation(10, 0, 0));
        collector.Add("second", source, Matrix4x4.CreateTranslation(20, 0, 0));
        var result = collector.Complete(EmptyScratch());
        var scene = Assert.IsType<ModelDocument>(result.Preparation.SharedScene);
        var composition = Assert.IsType<ModelCompositionResult>(result.Composition);
        var timeline = Assert.IsType<SceneAnimationTimeline>(result.Timeline);
        Assert.Same(scene, composition.Document);
        Assert.Same(scene, timeline.Document);
        Assert.Null(result.Preparation.Document);
        Assert.Equal(4, scene.Animations.Count);
        Assert.Equal(new float?[] { 2, 3, 2, 3 }, timeline.Clips.Select(static clip => clip.IntervalEndSeconds));
        Assert.All(timeline.Clips, static clip => Assert.True(clip.Loop));
        Assert.Equal(2, scene.Skins.Count);
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Same(source.Meshes[0].Primitives[0].Vertices, primitive.Vertices);
        Assert.Same(source.Meshes[0].Primitives[0].SkinInfluences, primitive.SkinInfluences);
        Assert.Equal(5, primitive.SkinInfluences!.InfluencesPerVertex);
        Assert.Equal(source.Materials[0].BaseColor, Assert.Single(scene.Materials).BaseColor);
        Assert.Equal(source.Materials[0].Texture, scene.Materials[0].Texture);
        Assert.Equal(SceneAlphaMode.Blend, scene.Materials[0].AlphaMode);
        Assert.True(scene.Materials[0].DoubleSided);
        Assert.Equal(source.Samplers, scene.Samplers);
        Assert.Equal(source.Images[0].CopyContent(), Assert.Single(scene.Images).CopyContent());
        foreach (var map in composition.Placements)
        {
            Assert.Same(source, map.Placement.Model);
            Assert.Equal("source:rig-with-two-clips", map.Placement.Model.SourceIdentity);
            Assert.Equal(Enumerable.Range(map.NodeOffset + 1, 5), scene.Skins[map.SkinOffset].JointNodeIndices);
            Assert.Equal(source.Skins[0].InverseBindMatrices, scene.Skins[map.SkinOffset].InverseBindMatrices);
            Assert.Equal(map.NodeOffset + 1, scene.Animations[map.AnimationOffset].TransformTracks[0].NodeIndex);
            Assert.Equal(map.NodeOffset + 2, scene.Animations[map.AnimationOffset + 1].TransformTracks[0].NodeIndex);
            var mapped = map.Map(new SceneElementRef(SceneElementKind.Node, 1));
            Assert.True(map.TryGetSource(mapped, out var original));
            Assert.Equal(new SceneElementRef(SceneElementKind.Node, 1), original);
        }
        var layers = new SceneAnimationLayer[timeline.Clips.Count];
        timeline.Sample(2.5, layers, token);
        Assert.Equal(ExpectedLayerTimes, layers.Select(static layer => layer.TimeSeconds));
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        evaluator.EvaluateLayers(pose, layers, 2.5, token);
        for (var index = 0; index < composition.Placements.Count; index++)
        {
            var map = composition.Placements[index];
            var instance = Enumerable.Range(0, pose.Instances.Count).Single(item => pose.Instances[item].NodeIndex == map.NodeOffset);
            var position = pose.GetWorldPositions(instance).Span[0];
            // Five normalized weights survive: joint0 contributes .1*.5 X, joint1 contributes .15*2.5 Y.
            Assert.Equal(10f * (index + 1) + .05f, position.X, 4);
            Assert.Equal(.375f, position.Y, 4);
            Assert.Equal(0f, position.Z, 4);
        }
        // A first-clip-only consumer would leave the second occurrence in rest pose: the result must expose all four.
        evaluator.EvaluateClip(pose, 0, .5f, token);
        var secondInstance = Enumerable.Range(0, pose.Instances.Count)
            .Single(item => pose.Instances[item].NodeIndex == composition.Placements[1].NodeOffset);
        Assert.Equal(new Vector3(20, 0, 0), pose.GetWorldPositions(secondInstance).Span[0]);
        Assert.Equal(2, source.Animations.Count);
        Assert.Single(source.Skins);
    }

    /// <summary>Cancellation wins before input access and after template collection, so incomplete results never escape.</summary>
    [Fact]
    public void SourceCancellationPreventsOpeningOrPublishingPreparation()
    {
        using var cancellation = new CancellationTokenSource();
        var collector = new LevelSceneComposition("absent.omt", null, cancellation.Token);
        collector.Add("template", AnimatedSource(), Matrix4x4.Identity);
        cancellation.Cancel();
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "absent.omt");
        var openFailure = Assert.Throws<OperationCanceledException>(() => LevelPreviewBuilder.PrepareComposed(
            path, null, null, new(), cancellationToken: cancellation.Token));
        Assert.Equal(cancellation.Token, openFailure.CancellationToken);
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
        var publishFailure = Assert.Throws<OperationCanceledException>(() => collector.Complete(EmptyScratch()));
        Assert.Equal(cancellation.Token, publishFailure.CancellationToken);
    }

    /// <summary>An otherwise valid composed clip domain cannot allocate a timeline larger than its explicit admission limit.</summary>
    [Fact]
    public void ExcessiveSimultaneousClipsFailWithExplicitLevelLimit()
    {
        var collector = new LevelSceneComposition("fixture.omt", null, TestContext.Current.CancellationToken);
        collector.Add("template", AnimatedSource(SceneAnimationTimeline.MaximumClips + 1), Matrix4x4.Identity);
        var failure = Assert.Throws<NotSupportedException>(() => collector.Complete(EmptyScratch()));
        Assert.Contains("timeline clip limit", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>Returns actual world-space rest vertices, ordered only to compare two different resource layouts.</summary>
    private static Vector3[] RestVertices(ModelDocument document, CancellationToken cancellationToken)
    {
        var evaluator = new ScenePoseEvaluator(document, cancellationToken);
        var pose = evaluator.CreateWorkspace(document.DefaultSceneIndex, cancellationToken);
        evaluator.EvaluateRest(pose, cancellationToken);
        return Enumerable.Range(0, pose.Instances.Count).SelectMany(index => pose.GetWorldPositions(index).ToArray())
            .OrderBy(static value => value.X).ThenBy(static value => value.Y).ThenBy(static value => value.Z).ToArray();
    }

    /// <summary>Supplies no sprite geometry; the collector must publish its retained full templates instead.</summary>
    private static LevelAssemblyResult EmptyScratch() => new()
    {
        Document = new LegacyModelDocument { Name = "private sprites", SourceKind = ModelSourceKind.Omt }
    };

    /// <summary>Authors a five-joint triangle with disjoint two- and three-second channels and one shared textured material.</summary>
    /// <param name="clipCount">The source clip count; a larger value exercises timeline admission without large geometry.</param>
    private static ModelDocument AnimatedSource(int clipCount = 2)
    {
        var identity = new SceneTrs(Vector3.Zero, Quaternion.Identity, Vector3.One);
        var nodes = new List<SceneNode> { new("mesh", identity, meshIndex: 0, skinIndex: 0) };
        nodes.AddRange(Enumerable.Range(0, 5).Select(index => new SceneNode("joint" + index, identity)));
        nodes.Add(new SceneNode("root", identity, Enumerable.Range(0, 6)));
        var clips = new[]
        {
            new SceneAnimation("same label", [], transformTracks: [new SceneTransformTrack(1,
                SceneTransformProperty.Translation, [0, 2], [0, 0, 0, 2, 0, 0])], durationSeconds: 2),
            new SceneAnimation("same label", [], transformTracks: [new SceneTransformTrack(2,
                SceneTransformProperty.Translation, [0, 3], [0, 0, 0, 0, 3, 0])])
        };
        var influences = new SceneSkinInfluences(5, Enumerable.Range(0, 3).SelectMany(static _ => Enumerable.Range(0, 5)),
            Enumerable.Range(0, 3).SelectMany(static _ => FullWeights));
        var primitive = new ScenePrimitive("surface", new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY }
            .Select(static point => new SceneVertex(point, Vector3.UnitZ, Vector4.One, Vector2.Zero)),
            [0, 1, 2], 0, skinInfluences: influences);
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aKXQAAAAASUVORK5CYII=");
        return new ModelDocument("fixture", "rig", [new SceneDefinition("selected", [6])], nodes,
            [new SceneMesh("body", [primitive])],
            [new SceneMaterial("art", new Vector4(.2f, .3f, .4f, .5f), new SceneTextureBinding(0, 0),
                SceneAlphaMode.Blend, doubleSided: true)], [new SceneImage("pixel", png)],
            [new SceneSampler(SceneTextureWrap.Repeat, SceneTextureWrap.ClampToEdge)],
            Enumerable.Range(0, clipCount).Select(index => clips[index % clips.Length]),
            sourceIdentity: "source:rig-with-two-clips", skins: [new SceneSkin("full palette", Enumerable.Range(1, 5),
                Enumerable.Repeat(Matrix4x4.Identity, 5), skeletonRootNodeIndex: 6)], extrasJson: "{\"original\":7}");
    }

    /// <summary>Writes three original-format explicit OMT bodies: two duplicate labels and one later story gate.</summary>
    private static byte[] EntityPopulation()
    {
        using var stream = new MemoryStream();
        stream.Write("TEST"u8);
        Word(stream, 3);
        for (var index = 0; index < 3; index++)
        {
            stream.Write("TEST"u8);
            Word(stream, 7);
            TextProperty(stream, "ObjectTag", "duplicate");
            TextProperty(stream, "OmtDatabase", "fixture.omt");
            var x = BitConverter.SingleToUInt32Bits(10f + 30f * index);
            var y = BitConverter.SingleToUInt32Bits(20f + 30f * index);
            var z = BitConverter.SingleToUInt32Bits(30f + 30f * index);
            var gate = index == 2 ? 10u : 0u;
            NumericProperty(stream, "OmtIndex", GamValueKind.Word, 1);
            NumericProperty(stream, "PositionX", GamValueKind.Real, x);
            NumericProperty(stream, "PositionY", GamValueKind.Real, y);
            NumericProperty(stream, "PositionZ", GamValueKind.Real, z);
            NumericProperty(stream, "RequiredLevel", GamValueKind.Word, gate);
            Word(stream, unchecked(1 + x + y + z + gate));
        }
        return stream.ToArray();
    }

    /// <summary>Writes one GAM text property's declared character count and independent stored count byte.</summary>
    private static void TextProperty(Stream stream, string name, string value)
    {
        ShortText(stream, name);
        Word(stream, (uint)GamValueKind.Text);
        Word(stream, checked((uint)value.Length));
        ShortText(stream, value);
    }

    /// <summary>Writes a four-byte original numeric property without interpreting its bit pattern.</summary>
    private static void NumericProperty(Stream stream, string name, GamValueKind kind, uint value)
    {
        ShortText(stream, name);
        Word(stream, (uint)kind);
        Word(stream, 4);
        Word(stream, value);
    }

    /// <summary>Writes the GAM fixture's count-prefixed ASCII strings.</summary>
    private static void ShortText(Stream stream, string value)
    {
        stream.WriteByte(checked((byte)value.Length));
        stream.Write(Encoding.ASCII.GetBytes(value));
    }

    /// <summary>Writes one independently authored big-endian GAM word.</summary>
    private static void Word(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
