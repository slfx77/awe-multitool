using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Granny;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks shared matrix preview and disk export, ordinary bind geometry and unambiguous dual-protocol import.</summary>
public sealed class SharedGltfMatrixExportTests
{
    private static readonly float[] SampleTimes = [0, .25f, .75f, 1, 1.5f, 2, .25f];

    /// <summary>Current output and the frozen legacy GLB retain exact quadratic controls and their authored endpoint interval.</summary>
    /// <param name="legacy">Whether to reopen the frozen compatibility output instead of current shared output.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuadraticControlsRetainAliasesAndPosedSkin(bool legacy)
    {
        var source = Gr2QuadraticMatrixFixture.Create();
        var bytes = Export(legacy ? Gr2QuadraticMatrixFixture.Create(ModelSourceKind.Generic) : source);
        var graph = ModelRoot.ParseGLB(bytes);
        var alias = graph.Extras!["aweMatrixAnimations"]!["clips"]![0]!["tracks"]![0]!;
        Assert.Equal("GRANNY2_QUADRATIC", alias["interpolation"]!.GetValue<string>());
        Assert.Equal(3, alias["curveDuration"]!.GetValue<float>());
        if (legacy) Assert.Null(graph.Extras["multitoolMatrixAnimations"]);
        else
        {
            var canonical = graph.Extras["multitoolMatrixAnimations"]!["clips"]![0]!["tracks"]![0]!;
            Assert.True(JsonNode.DeepEquals(canonical, alias));
        }
        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity,
            TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        var reopened = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(3, Assert.Single(Assert.Single(reopened.Animations).MatrixTracks).CurveDurationSeconds);
        AssertPoses(source, reopened);
    }

    /// <summary>A legacy alias cannot reinterpret the endpoint interval retained by the canonical track.</summary>
    /// <param name="defect">The independent missing, rounded or conflicting declaration.</param>
    [Theory]
    [InlineData("missing")]
    [InlineData("different")]
    [InlineData("rounded")]
    [InlineData("null")]
    public void QuadraticAliasDurationConflictsFailPreparation(string defect)
    {
        var bytes = Rewrite(Export(Gr2QuadraticMatrixFixture.Create()), root =>
        {
            var alias = root["extras"]!["aweMatrixAnimations"]!["clips"]![0]!["tracks"]![0]!.AsObject();
            switch (defect)
            {
                case "missing": alias.Remove("curveDuration"); break;
                case "different": alias["curveDuration"] = 2; break;
                case "rounded": alias["curveDuration"] = 3.0000000001; break;
                case "null": alias["curveDuration"] = null; break;
            }
        });
        Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromGlb(bytes, "conflicting quadratic", null,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Both Granny producers preserve matrix-only clip ordering, shared accessors and exact posed skin geometry.</summary>
    /// <param name="kind">The explicit Granny producer admitted by the production preview exporter.</param>
    [Theory]
    [InlineData(ModelSourceKind.Granny1)]
    [InlineData(ModelSourceKind.Granny2)]
    public void ViewerUsesSharedMatrixKeysAndRetainsSourceClipOrder(ModelSourceKind kind)
    {
        var source = Fixture(kind);
        var bytes = Export(source);
        var graph = ModelRoot.ParseGLB(bytes);
        AssertMatrixAliases(source, graph);

        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity,
            TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Same(bytes, prepared.GetGlb(TestContext.Current.CancellationToken).Glb);
        var actual = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(source.SkeletalAnimations.Select(static clip => clip.Name), actual.Animations.Select(static clip => clip.Name));
        Assert.All(actual.Animations, static clip => Assert.Single(clip.MatrixTracks));
        Assert.Empty(actual.Animations[0].TransformTracks);
        Assert.Single(actual.Animations[1].TransformTracks);
        AssertPoses(source, actual);
    }

    /// <summary>Shared disk interchange retains legacy matrix aliases, full deformation and usable standard bind geometry.</summary>
    /// <param name="kind">The Granny producer whose disk-export contract must remain unchanged.</param>
    [Theory]
    [InlineData(ModelSourceKind.Granny1)]
    [InlineData(ModelSourceKind.Granny2)]
    public void DiskExportUsesSharedWriterAndRetainsLegacyMatrixAliases(ModelSourceKind kind)
    {
        using var output = new ModelExportTestDirectory();
        var source = Fixture(kind, nonIdentityRest: true);
        Assert.Equal(GltfExportIntent.InterchangeWithMatrixSidecar,
            new ModelExportRequest(source, output.Root, "matrix").Intent);
        var saved = GltfModelExporter.Save(source, output.Root, "matrix", TestContext.Current.CancellationToken);
        Assert.Equal(1, saved.Triangles);
        var path = Assert.IsType<string>(saved.OutputPath);
        var bytes = File.ReadAllBytes(path);
        var graph = ModelRoot.ParseGLB(bytes);
        AssertMatrixAliases(source, graph);
        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity,
            TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        AssertPoses(source, Assert.IsType<ModelDocument>(prepared.SharedScene));
        AssertStandardBindPose(source, bytes);
        var written = File.GetLastWriteTimeUtc(path);
        Assert.Throws<OperationCanceledException>(() => GltfModelExporter.Save(source, output.Root, "matrix",
            new CancellationToken(canceled: true)));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
    }

    /// <summary>Matrix disk export retains the existing additive alpha approximation without mutating the source art or skin.</summary>
    [Fact]
    public void MatrixDiskExportBakesAdditiveTextureWhileRetainingBothAnimationProtocols()
    {
        using var output = new ModelExportTestDirectory();
        var source = Fixture(ModelSourceKind.Granny2, nonIdentityRest: true);
        Rgba32[] originalPixels = [new(17, 51, 34, 7), new(192, 16, 32, 254), new(0, 0, 0, 255), new(10, 9, 8, 0)];
        byte[] art;
        using (var image = new Image<Rgba32>(2, 2))
        using (var stream = new MemoryStream())
        {
            for (var pixel = 0; pixel < originalPixels.Length; pixel++) image[pixel % 2, pixel / 2] = originalPixels[pixel];
            image.SaveAsPng(stream);
            art = stream.ToArray();
        }
        var originalBytes = (byte[])art.Clone();
        source.Textures.Add(new ModelTexture
        {
            Name = "matrix effect art",
            PngBytes = art,
            Width = 2,
            Height = 2,
            HasTransparency = true,
            HasSoftAlpha = true
        });
        var factor = new Vector4(.8f, .6f, .4f, .3f);
        source.Materials[0].TextureIndex = 0;
        source.Materials[0].AlphaMode = ModelAlphaMode.Add;
        source.Materials[0].BaseColor = factor;
        var saved = GltfModelExporter.Save(source, output.Root, "matrix-additive", TestContext.Current.CancellationToken);
        Assert.Equal(1, saved.Triangles);
        var bytes = File.ReadAllBytes(Assert.IsType<string>(saved.OutputPath));
        var graph = ModelRoot.ParseGLB(bytes);
        AssertMatrixAliases(source, graph);
        var material = graph.LogicalMeshes[0].Primitives[0].Material;
        Assert.Equal(AlphaMode.BLEND, material.Alpha);
        Assert.Null(material.Extras?["blend"]);
        Assert.Null(material.Extras?["multitoolMaterialPresentation"]);
        var binding = material.FindChannel("BaseColor")!.Value;
        Assert.Equal(factor, binding.Color);
        var exportedImage = binding.Texture!.PrimaryImage.Content;
        Assert.True(exportedImage.IsPng);
        using (var baked = SixLabors.ImageSharp.Image.Load<Rgba32>(exportedImage.Content.ToArray()))
        {
            Assert.Equal(2, baked.Width);
            Assert.Equal(2, baked.Height);
            Rgba32[] expected = [new(17, 51, 34, 51), new(192, 16, 32, 192), new(0, 0, 0, 0), new(10, 9, 8, 10)];
            for (var pixel = 0; pixel < expected.Length; pixel++) Assert.Equal(expected[pixel], baked[pixel % 2, pixel / 2]);
        }
        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity,
            TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        var restoredMaterial = scene.Materials[scene.Meshes[0].Primitives[0].MaterialIndex!.Value];
        Assert.Equal(SceneAlphaMode.Blend, restoredMaterial.AlphaMode);
        Assert.Equal(factor, restoredMaterial.BaseColor);
        AssertPoses(source, scene);
        AssertStandardBindPose(source, bytes);
        Assert.Equal(originalBytes, art);
        Assert.Equal(originalBytes, Assert.Single(source.Textures).PngBytes);
        Assert.Equal(ModelAlphaMode.Add, source.Materials[0].AlphaMode);
        Assert.Equal(factor, source.Materials[0].BaseColor);
    }

    /// <summary>Equal knots and keys outside the authored interval survive the shared path without sorting or clamping.</summary>
    /// <param name="kind">The explicit Granny producer with native next-knot semantics.</param>
    [Theory]
    [InlineData(ModelSourceKind.Granny1)]
    [InlineData(ModelSourceKind.Granny2)]
    public void NativeKnotsRemainExactAcrossSharedExport(ModelSourceKind kind)
    {
        var source = Fixture(kind);
        foreach (var clip in source.SkeletalAnimations)
        {
            var track = Assert.Single(clip.MatrixTracks);
            clip.MatrixTracks[0] = track with
            {
                Times = [-.5f, 0, 0, 3],
                Matrices = [track.Matrices[0], track.Matrices[1], track.Matrices[0], track.Matrices[^1]]
            };
        }
        var bytes = Export(source);
        Assert.NotNull(ModelRoot.ParseGLB(bytes).Extras?["multitoolSceneSource"]);
        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, source.SourceIdentity,
            TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        AssertPoses(source, Assert.IsType<ModelDocument>(prepared.SharedScene));
    }

    /// <summary>An indexless legacy matrix alias cannot also claim a standard clip's name.</summary>
    [Fact]
    public void MatrixOnlyAliasCannotCollideWithAStandardClipName()
    {
        var source = Fixture(ModelSourceKind.Granny2);
        source.SkeletalAnimations[1].MatrixTracks.Clear();
        var bytes = Rewrite(Export(source), static root =>
        {
            root["extras"]!["multitoolMatrixAnimations"]!["clips"]![0]!["name"] = "combined";
            var legacyAlias = root["extras"]!["aweMatrixAnimations"]!["clips"]![0]!.AsObject();
            legacyAlias.Remove("clip");
            legacyAlias["name"] = "combined";
        });
        var failure = Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromGlb(bytes,
            source.Name, source.SourceIdentity, TestContext.Current.CancellationToken));
        Assert.Contains("collides with a standard animation", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>Redundant legacy declarations must agree exactly rather than replacing, duplicating or silently simplifying canonical tracks.</summary>
    /// <param name="conflict">The independent identity, accessor or collection violation introduced into valid exporter output.</param>
    [Theory]
    [InlineData("name")]
    [InlineData("duration")]
    [InlineData("precise duration")]
    [InlineData("animation index")]
    [InlineData("missing animation")]
    [InlineData("extra animation")]
    [InlineData("input accessor")]
    [InlineData("output accessor")]
    [InlineData("node")]
    [InlineData("interpolation")]
    [InlineData("missing clip")]
    [InlineData("extra clip")]
    [InlineData("duplicate clip")]
    [InlineData("missing track")]
    [InlineData("extra track")]
    [InlineData("duplicate track")]
    [InlineData("missing field")]
    public void ConflictingAliasesFailPreparation(string conflict)
    {
        var bytes = Rewrite(Export(Fixture(ModelSourceKind.Granny2)), root => Mutate(root, conflict));
        Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromGlb(bytes, "conflicting aliases", null,
            TestContext.Current.CancellationToken));
    }

    /// <summary>A repeated scalar field cannot hide a contradictory earlier value through last-value JSON lookup.</summary>
    [Fact]
    public void DuplicateAliasFieldFailsPreparation()
    {
        var source = Export(Fixture(ModelSourceKind.Granny1));
        var root = Parse(source);
        var declaration = root["extras"]!["aweMatrixAnimations"]!.ToJsonString();
        const string marker = "\"duration\":2";
        Assert.Contains(marker, declaration, StringComparison.Ordinal);
        var repeated = declaration.Replace(marker, "\"duration\":1,\"duration\":2", StringComparison.Ordinal);
        var json = root.ToJsonString().Replace(declaration, repeated, StringComparison.Ordinal);
        var bytes = ReplaceJson(source, json);
        Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromGlb(bytes, "repeated field", null,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Alias publication observes cancellation and reserved ownership before changing an already exported graph.</summary>
    [Fact]
    public void AliasPublicationDoesNotOverwriteReservedMetadataOrIgnoreCancellation()
    {
        var graph = ModelRoot.ParseGLB(Export(Fixture(ModelSourceKind.Granny1)));
        var before = graph.Extras!.ToJsonString();
        var canceled = new CancellationToken(canceled: true);
        var failure = Assert.Throws<OperationCanceledException>(() => AweGltfMatrixMetadata.Apply(graph, canceled));
        Assert.Equal(canceled, failure.CancellationToken);
        Assert.Equal(before, graph.Extras.ToJsonString());
        Assert.Throws<InvalidDataException>(() => AweGltfMatrixMetadata.Apply(graph, TestContext.Current.CancellationToken));
        Assert.Equal(before, graph.Extras.ToJsonString());
    }

    /// <summary>Shared admission must preserve AWE's rejection of unnamed clips and matrix targets that already own TRS channels.</summary>
    /// <param name="blankName">Whether the invalid source is an unnamed clip rather than a TRS matrix target.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidSourceMatrixContractsRetainRejection(bool blankName)
    {
        var source = Fixture(ModelSourceKind.Granny1);
        if (blankName)
        {
            var original = source.SkeletalAnimations[0];
            var invalid = new ModelSkeletalAnimation { Name = " ", Duration = original.Duration };
            invalid.MatrixTracks.AddRange(original.MatrixTracks);
            source.SkeletalAnimations[0] = invalid;
        }
        else source.Nodes[1] = new ModelNode
        {
            Name = "scale-shear",
            LocalTrs = new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One)
        };
        Assert.Throws<InvalidDataException>(() => GltfModelExporter.BuildGlbBytes(source));
    }

    /// <summary>The implicit morph clip reserves idle even without an explicit document animation object.</summary>
    [Fact]
    public void ImplicitMorphNameCollisionRetainsLegacyRejection()
    {
        var source = Fixture(ModelSourceKind.Granny2);
        var original = source.SkeletalAnimations[0];
        var collision = new ModelSkeletalAnimation { Name = "idle", Duration = original.Duration };
        collision.MatrixTracks.AddRange(original.MatrixTracks);
        source.SkeletalAnimations[0] = collision;
        var mesh = source.Meshes[0];
        mesh.FrameTimes = [0, 1];
        var primitive = mesh.Primitives[0];
        mesh.Primitives[0] = new ModelPrimitive
        {
            Name = primitive.Name,
            MaterialIndex = primitive.MaterialIndex,
            Vertices = primitive.Vertices,
            Indices = primitive.Indices,
            VertexSkin = primitive.VertexSkin,
            MorphTargets = [Enumerable.Repeat(Vector3.UnitY, primitive.Vertices.Length).ToArray()]
        };
        Assert.Null(source.Animation);
        Assert.Throws<InvalidDataException>(() => GltfModelExporter.BuildGlbBytes(source));
    }

    /// <summary>Reuses real legacy-export geometry, placing the matrix-only clip before its mixed-channel counterpart.</summary>
    /// <param name="kind">The explicit application source family, independent of fixture filenames.</param>
    /// <param name="nonIdentityRest">Whether the root translation and raw child scale/translation also exercise ordinary bind geometry.</param>
    /// <returns>A one-skin source with next-key and extrapolating shear animation.</returns>
    private static LegacyModelDocument Fixture(ModelSourceKind kind, bool nonIdentityRest = false)
    {
        var original = NativeLegacyGlbFixture.MatrixAnimation();
        var source = new LegacyModelDocument { Name = original.Name, SourceKind = kind, SourceIdentity = original.SourceIdentity };
        source.Materials.AddRange(original.Materials);
        source.Meshes.AddRange(original.Meshes);
        source.Nodes.AddRange(original.Nodes);
        source.Skins.AddRange(original.Skins);
        source.Scenes.AddRange(original.Scenes);
        source.SkeletalAnimations.Add(original.SkeletalAnimations[1]);
        source.SkeletalAnimations.Add(original.SkeletalAnimations[0]);
        if (nonIdentityRest)
        {
            var translation = new Vector3(2, -1, 3);
            source.Nodes[0] = new ModelNode
            {
                Name = "root",
                Transform = Matrix4x4.CreateTranslation(translation),
                LocalTrs = new ModelTrs(translation, Quaternion.Identity, Vector3.One),
                ChildNodeIndices = { 1 }
            };
            source.Nodes[1] = new ModelNode
            {
                Name = "scale-shear",
                Transform = Matrix4x4.CreateScale(1.5f, .5f, 2) * Matrix4x4.CreateTranslation(-2, 3, 1)
            };
        }
        source.RecomputeTriangleCount();
        return source;
    }

    /// <summary>Reads the frozen Generic oracle or exercises the production viewer writer.</summary>
    /// <param name="source">The owned source fixture.</param>
    /// <returns>The original exported GLB payload.</returns>
    private static byte[] Export(LegacyModelDocument source)
        => source.SourceKind == ModelSourceKind.Generic
            ? LegacyGltfBaseline.Read(source, false)
            : ExportActual(source);

    /// <summary>Requires actual geometry before inspecting the production writer's metadata.</summary>
    /// <param name="source">The unchanged owned source fixture.</param>
    /// <returns>The exported GLB payload.</returns>
    private static byte[] ExportActual(LegacyModelDocument source)
    {
        var result = GltfModelExporter.BuildGlbBytes(source);
        Assert.Equal(1, result.Triangles);
        return Assert.IsType<byte[]>(result.GlbBytes);
    }

    /// <summary>Checks the shared source marker and exact alias references without treating a source clip index as a standard animation index.</summary>
    /// <param name="source">The authored model with its matrix-only clip preceding its mixed clip.</param>
    /// <param name="graph">The actual viewer or disk graph.</param>
    private static void AssertMatrixAliases(LegacyModelDocument source, ModelRoot graph)
    {
        Assert.NotNull(graph.Extras?["multitoolSceneSource"]);
        Assert.Equal(source.SourceIdentity, graph.Extras!["multitoolSceneSource"]!["identity"]!.GetValue<string>());
        Assert.Equal("combined", Assert.Single(graph.LogicalAnimations).Name);
        var canonical = Assert.IsType<JsonArray>(graph.Extras["multitoolMatrixAnimations"]!["clips"]);
        var aliases = Assert.IsType<JsonArray>(graph.Extras["aweMatrixAnimations"]!["clips"]);
        Assert.Equal(2, canonical.Count);
        Assert.Equal(2, aliases.Count);
        Assert.Equal(0, canonical[0]!["clip"]!.GetValue<int>());
        Assert.Null(canonical[0]!["animation"]);
        Assert.Null(aliases[0]!["animation"]);
        Assert.Equal(1, canonical[1]!["clip"]!.GetValue<int>());
        Assert.Equal(0, canonical[1]!["animation"]!.GetValue<int>());
        Assert.Equal(0, aliases[1]!["animation"]!.GetValue<int>());
        for (var clip = 0; clip < canonical.Count; clip++)
        {
            Assert.Equal(source.SkeletalAnimations[clip].Name, canonical[clip]!["name"]!.GetValue<string>());
            Assert.True(JsonNode.DeepEquals(canonical[clip]!["name"], aliases[clip]!["name"]));
            Assert.True(JsonNode.DeepEquals(canonical[clip]!["duration"], aliases[clip]!["duration"]));
            var track = Assert.Single(canonical[clip]!["tracks"]!.AsArray())!;
            var alias = Assert.Single(aliases[clip]!["tracks"]!.AsArray())!;
            Assert.True(JsonNode.DeepEquals(track["node"], alias["node"]));
            Assert.True(JsonNode.DeepEquals(track["input"], alias["input"]));
            Assert.True(JsonNode.DeepEquals(track["output"], alias["output"]));
            Assert.Equal(clip == 0 ? "STEP_NEXT" : "LINEAR_EXTRAPOLATED_END", track["interpolation"]!.GetValue<string>());
            Assert.Equal(clip == 0 ? "STEP_NEXT" : "LINEAR", alias["interpolation"]!.GetValue<string>());
        }
    }

    /// <summary>Reopens standard bind data with both matrix protocols removed and compares actual skinned world positions.</summary>
    /// <param name="source">The original source whose authored rest geometry must remain available to ordinary glTF consumers.</param>
    /// <param name="bytes">The committed GLB containing the standard hierarchy, skin and optional sidecars.</param>
    private static void AssertStandardBindPose(LegacyModelDocument source, byte[] bytes)
    {
        var token = TestContext.Current.CancellationToken;
        var ordinary = Rewrite(bytes, static root =>
        {
            var extras = root["extras"]!.AsObject();
            extras.Remove("multitoolMatrixAnimations");
            extras.Remove("aweMatrixAnimations");
            extras.Remove("multitoolNodeMatrices");
        });
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(source, out var adapted, out var reason, token), reason);
        var expected = Assert.IsType<ModelDocument>(adapted);
        var preparation = ModelPreviewPreparation.FromGlb(ordinary, source.Name, source.SourceIdentity, token);
        Assert.Null(preparation.NativeUnsupportedReason);
        var actual = Assert.IsType<ModelDocument>(preparation.SharedScene);
        Assert.Single(actual.Skins);
        Assert.All(actual.Animations, static clip => Assert.Empty(clip.MatrixTracks));
        var expectedEvaluator = new ScenePoseEvaluator(expected, token);
        var actualEvaluator = new ScenePoseEvaluator(actual, token);
        var expectedPose = expectedEvaluator.CreateWorkspace(expected.DefaultSceneIndex, token);
        var actualPose = actualEvaluator.CreateWorkspace(actual.DefaultSceneIndex, token);
        expectedEvaluator.EvaluateRest(expectedPose, token);
        actualEvaluator.EvaluateRest(actualPose, token);
        Assert.Single(expectedPose.Instances);
        Assert.Single(actualPose.Instances);
        AssertPositions(expectedPose.GetWorldPositions(0).ToArray(), actualPose.GetWorldPositions(0).ToArray());
    }

    /// <summary>Compares skinned world positions and joint transforms against direct source adaptation while seeking both ways.</summary>
    /// <param name="source">The original unsimplified game model.</param>
    /// <param name="actual">The scene reopened from the exact exported bytes.</param>
    private static void AssertPoses(LegacyModelDocument source, ModelDocument actual)
    {
        var token = TestContext.Current.CancellationToken;
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(source, out var adapted, out var reason, token), reason);
        var expected = Assert.IsType<ModelDocument>(adapted);
        Assert.Single(actual.Skins);
        Assert.Equal(expected.Animations.Count, actual.Animations.Count);
        var expectedEvaluator = new ScenePoseEvaluator(expected, token);
        var actualEvaluator = new ScenePoseEvaluator(actual, token);
        var expectedPose = expectedEvaluator.CreateWorkspace(expected.DefaultSceneIndex, token);
        var actualPose = actualEvaluator.CreateWorkspace(actual.DefaultSceneIndex, token);
        Assert.Single(expectedPose.Instances);
        Assert.Single(actualPose.Instances);
        for (var clip = 0; clip < expected.Animations.Count; clip++)
        {
            var reference = expected.Animations[clip];
            var actualIndex = Enumerable.Range(0, actual.Animations.Count).Single(index => actual.Animations[index].Name == reference.Name);
            var restored = actual.Animations[actualIndex];
            Assert.Equal(reference.DurationSeconds, restored.DurationSeconds);
            var track = Assert.Single(reference.MatrixTracks);
            var restoredTrack = Assert.Single(restored.MatrixTracks);
            Assert.Equal(track.Interpolation, restoredTrack.Interpolation);
            Assert.Equal(track.CurveDurationSeconds, restoredTrack.CurveDurationSeconds);
            Assert.Equal(track.Times, restoredTrack.Times);
            Assert.Equal(track.Matrices, restoredTrack.Matrices);
            Vector3[]? firstQuarter = null;
            for (var sample = 0; sample < SampleTimes.Length; sample++)
            {
                var time = SampleTimes[sample];
                expectedEvaluator.EvaluateClip(expectedPose, clip, time, token);
                actualEvaluator.EvaluateClip(actualPose, actualIndex, time, token);
                var positions = actualPose.GetWorldPositions(0).ToArray();
                AssertPositions(expectedPose.GetWorldPositions(0).ToArray(), positions);
                Assert.Equal(expectedPose.WorldMatrices.Span[track.NodeIndex], actualPose.WorldMatrices.Span[restoredTrack.NodeIndex]);
                if (sample == 1) firstQuarter = positions;
                else if (sample == SampleTimes.Length - 1) Assert.Equal(firstQuarter, positions);
            }
        }
    }

    /// <summary>Matches complete triangle positions independently of an exporter's valid vertex reordering.</summary>
    /// <param name="expected">The source-evaluated skin positions.</param>
    /// <param name="actual">The reopened output positions.</param>
    private static void AssertPositions(Vector3[] expected, Vector3[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        var remaining = actual.ToList();
        foreach (var point in expected)
        {
            var match = remaining.FindIndex(candidate => Vector3.Distance(point, candidate) < .0002f);
            Assert.True(match >= 0, $"Export lost posed vertex {point}.");
            remaining.RemoveAt(match);
        }
    }

    /// <summary>Changes one semantic declaration while leaving all canonical metadata and binary keys intact.</summary>
    /// <param name="root">The parsed valid viewer-export JSON.</param>
    /// <param name="conflict">The focused alias inconsistency to introduce.</param>
    private static void Mutate(JsonObject root, string conflict)
    {
        var clips = root["extras"]!["aweMatrixAnimations"]!["clips"]!.AsArray();
        var first = clips[0]!.AsObject();
        var second = clips[1]!.AsObject();
        var tracks = first["tracks"]!.AsArray();
        var track = tracks[0]!.AsObject();
        switch (conflict)
        {
            case "name": first["name"] = "unregistered clip"; break;
            case "duration": first["duration"] = 3; break;
            case "precise duration": first["duration"] = 2.0000000001d; break;
            case "animation index": second["animation"] = 1; break;
            case "missing animation": second.Remove("animation"); break;
            case "extra animation": first["animation"] = 0; break;
            case "input accessor": track["input"] = second["tracks"]![0]!["input"]!.DeepClone(); break;
            case "output accessor": track["output"] = second["tracks"]![0]!["output"]!.DeepClone(); break;
            case "node": track["node"] = 0; break;
            case "interpolation": track["interpolation"] = "LINEAR"; break;
            case "missing clip": clips.RemoveAt(0); break;
            case "extra clip": clips.Add(first.DeepClone()); clips[^1]!["name"] = "extra"; break;
            case "duplicate clip": second["name"] = first["name"]!.DeepClone(); break;
            case "missing track": tracks.Clear(); break;
            case "extra track": tracks.Add(track.DeepClone()); tracks[^1]!["node"] = 0; break;
            case "duplicate track": tracks.Add(track.DeepClone()); break;
            case "missing field": track.Remove("input"); break;
            default: throw new ArgumentOutOfRangeException(nameof(conflict));
        }
    }

    /// <summary>Reads only the JSON chunk of a real GLB without re-encoding its binary buffers.</summary>
    /// <param name="source">The valid production GLB.</param>
    /// <returns>An independent mutable JSON root.</returns>
    private static JsonObject Parse(byte[] source) => JsonNode.Parse(source.AsSpan(20,
        checked((int)BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(12)))))!.AsObject();

    /// <summary>Applies one metadata mutation while preserving the original binary chunk byte for byte.</summary>
    /// <param name="source">The production-exported GLB.</param>
    /// <param name="mutate">The isolated protocol mutation.</param>
    /// <returns>A GLB differing only in JSON and the corresponding length headers.</returns>
    private static byte[] Rewrite(byte[] source, Action<JsonObject> mutate)
    {
        var root = Parse(source);
        mutate(root);
        return ReplaceJson(source, root.ToJsonString());
    }

    /// <summary>Replaces the JSON chunk, including deliberately repeated fields, without normalizing binary accessors.</summary>
    /// <param name="source">The valid original GLB owning the binary chunk.</param>
    /// <param name="jsonText">The replacement JSON text.</param>
    /// <returns>A correctly padded GLB retaining all binary bytes and offsets.</returns>
    private static byte[] ReplaceJson(byte[] source, string jsonText)
    {
        var originalLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(12)));
        var json = Encoding.UTF8.GetBytes(jsonText);
        var paddedLength = checked((json.Length + 3) & ~3);
        var result = new byte[checked(source.Length - originalLength + paddedLength)];
        source.AsSpan(0, 20).CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8), (uint)result.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(12), (uint)paddedLength);
        result.AsSpan(20, paddedLength).Fill(32);
        json.CopyTo(result, 20);
        source.AsSpan(20 + originalLength).CopyTo(result.AsSpan(20 + paddedLength));
        return result;
    }
}
