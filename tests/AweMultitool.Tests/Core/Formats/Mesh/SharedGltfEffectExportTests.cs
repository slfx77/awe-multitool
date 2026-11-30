using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Tests.Core.Operations;
using SharpGLTF.Schema2;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks shared effect export at AWE's actual viewer, disk and native reopening boundaries.</summary>
public sealed class SharedGltfEffectExportTests
{
    /// <summary>Each admitted producer retains canonical effects and exact browser aliases on the original node indices.</summary>
    /// <param name="kind">The explicit normalized source producer.</param>
    /// <param name="disk">Whether to exercise committed interchange output instead of viewer bytes.</param>
    [Theory]
    [InlineData(ModelSourceKind.Omt, false)]
    [InlineData(ModelSourceKind.Omt, true)]
    [InlineData(ModelSourceKind.Ase, false)]
    [InlineData(ModelSourceKind.Ase, true)]
    [InlineData(ModelSourceKind.Granny1, false)]
    [InlineData(ModelSourceKind.Granny1, true)]
    [InlineData(ModelSourceKind.Granny2, false)]
    [InlineData(ModelSourceKind.Granny2, true)]
    public void EffectsUseSharedWriterAndRetainBrowserAliases(ModelSourceKind kind, bool disk)
    {
        var document = Effects(kind, 1250.25f);
        var bytes = Export(document, disk, 7);
        var graph = ModelRoot.ParseGLB(bytes);
        AssertMetadata(document, graph, disk);
        AssertReopenedPresentation(document, bytes, disk);
    }

    /// <summary>Disk baking derives every authored level and leaves shared ordinary bindings and original image bytes intact.</summary>
    /// <param name="disk">Whether the material must use the baked alpha or original additive art.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AdditiveImagesAndAuthoredMipsFollowTheMaterialBinding(bool disk)
    {
        var document = NativeLegacyGlbFixture.Effects();
        var original = Png(2, new Rgba32(0x11, 0x33, 0x22, 7));
        var originalMip = Png(1, new Rgba32(0xa1, 0x22, 0x44, 251));
        var sourceBytes = (byte[])original.Clone();
        document.Textures.Add(new ModelTexture
        {
            Name = "shared effect art",
            PngBytes = original,
            Width = 2,
            Height = 2,
            HasTransparency = true,
            HasSoftAlpha = true,
            MipLevels = [new SceneImageMipLevel(1, 1, originalMip)]
        });
        foreach (var material in document.Materials) material.TextureIndex = 0;
        document.Materials[1].BaseColor = new Vector4(1, 0, 0, .3f);
        var bytes = Export(document, disk, 7);
        var graph = ModelRoot.ParseGLB(bytes);
        AssertMetadata(document, graph, disk);
        var ordinary = graph.LogicalMaterials[0].FindChannel("BaseColor")!.Value.Texture!;
        var effect = graph.LogicalMaterials[1].FindChannel("BaseColor")!.Value.Texture!;
        Assert.Equal(sourceBytes, ordinary.FallbackImage.Content.Content.ToArray());
        Assert.True(effect.PrimaryImage.Content.IsDds);
        AssertPixels(effect.FallbackImage.Content.Content.ToArray(), 2,
            new Rgba32(0x11, 0x33, 0x22, disk ? (byte)0x33 : (byte)7));
        var prepared = ModelPreviewPreparation.FromGlb(bytes, document.Name, document.SourceIdentity,
            TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        var ordinaryImage = scene.Images[scene.Materials[0].Texture!.Value.ImageIndex];
        AssertPixels(ordinaryImage.CopyContent(), 2, new Rgba32(0x11, 0x33, 0x22, 7));
        AssertPixels(Assert.Single(ordinaryImage.MipLevels).CopyContent(), 1, new Rgba32(0xa1, 0x22, 0x44, 251));
        foreach (var index in new[] { 1, 2 })
        {
            var material = scene.Materials[index];
            Assert.Equal(disk ? SceneAlphaMode.Blend : SceneAlphaMode.Additive, material.AlphaMode);
            Assert.Equal(document.Materials[index].BaseColor, material.BaseColor);
            var image = scene.Images[material.Texture!.Value.ImageIndex];
            AssertPixels(image.CopyContent(), 2, new Rgba32(0x11, 0x33, 0x22, disk ? (byte)0x33 : (byte)7));
            AssertPixels(Assert.Single(image.MipLevels).CopyContent(), 1,
                new Rgba32(0xa1, 0x22, 0x44, disk ? (byte)0xa1 : (byte)251));
        }
        Assert.Equal(sourceBytes, original);
        Assert.Equal(sourceBytes, Assert.Single(document.Textures).PngBytes);
        Assert.Equal(originalMip, Assert.Single(document.Textures[0].MipLevels).CopyContent());
        Assert.Equal(ModelAlphaMode.Add, document.Materials[1].AlphaMode);
        Assert.Equal(new Vector4(1, 0, 0, .3f), document.Materials[1].BaseColor);
    }

    /// <summary>Effects can accompany supported skeletal animation without losing skin slots or creating a second presentation clock.</summary>
    /// <param name="kind">The Granny reader whose ordinary skin and effect siblings coexist.</param>
    /// <param name="disk">Whether to exercise actual disk interchange.</param>
    [Theory]
    [InlineData(ModelSourceKind.Granny1, false)]
    [InlineData(ModelSourceKind.Granny1, true)]
    [InlineData(ModelSourceKind.Granny2, false)]
    [InlineData(ModelSourceKind.Granny2, true)]
    public void GrannyEffectsRetainSkinAnimationAndSourceMetadata(ModelSourceKind kind, bool disk)
    {
        var document = Effects(kind);
        var original = document.Meshes[0].Primitives[0];
        var binding = new ModelVertexSkin(Vector4.Zero, new Vector4(1, 0, 0, 0));
        var mesh = new ModelMesh { Name = "skin mesh" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = original.Name,
            Vertices = original.Vertices,
            Indices = original.Indices,
            MaterialIndex = 0,
            VertexSkin = [binding, binding, binding],
            ExtrasJson = "{\"fixtureSource\":37}"
        });
        document.Meshes.Add(mesh);
        document.Nodes.Add(new ModelNode { Name = "joint", LocalTrs = new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One) });
        document.Nodes.Add(new ModelNode { Name = "skin mesh", MeshIndex = 3, SkinIndex = 0 });
        document.Scenes[0].RootNodeIndices.AddRange([7, 8]);
        document.Skins.Add(new ModelSkin
        {
            Name = "skin",
            JointNodeIndices = [7],
            InverseBindMatrices = [Matrix4x4.Identity],
            SkeletonRootNodeIndex = 7
        });
        var clip = new ModelSkeletalAnimation { Name = "move", Duration = 2 };
        clip.Tracks.Add(new ModelBoneTrack(7, [0, 2], [Vector3.Zero, new Vector3(0, 2, 0)], null, null));
        document.SkeletalAnimations.Add(clip);
        var bytes = Export(document, disk, 8);
        var graph = ModelRoot.ParseGLB(bytes);
        AssertMetadata(document, graph, disk);
        Assert.Single(graph.LogicalSkins);
        Assert.Single(graph.LogicalAnimations);
        Assert.Null(graph.Extras?["multitoolPresentationAnimations"]);
        Assert.Equal("fixture:effect-animation", graph.Extras!["aweAnimationSource"]!.GetValue<string>());
        Assert.Equal(37, graph.LogicalMeshes[3].Primitives[0].Extras!["fixtureSource"]!.GetValue<int>());
        Assert.Equal(0, graph.LogicalNodes[8].Skin!.LogicalIndex);
        Assert.Equal(7, graph.LogicalSkins[0].GetJoint(0).Joint.LogicalIndex);
        AssertReopenedPresentation(document, bytes, disk);
    }

    /// <summary>Standalone effects retain export metadata and native admission without inventing ordinary world geometry.</summary>
    /// <param name="disk">Whether to exercise actual disk interchange.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StandaloneEffectsExportAndNativeAdmissionPreservePresentation(bool disk)
    {
        var document = NativeLegacyGlbFixture.Effects();
        document.Scenes[0].RootNodeIndices.Remove(0);
        document.Scenes[0].RootNodeIndices.Remove(6);
        var token = TestContext.Current.CancellationToken;
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(document, out var native, out var reason, token), reason);
        Assert.True(new ScenePresentationWorkspace(native!, 0, token).HasPreviewGeometry);
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForExport(document, out var exported, out reason, token), reason);
        Assert.False(new ScenePresentationWorkspace(exported!, 0, token).HasFrameableGeometry);
        AssertMetadata(document, ModelRoot.ParseGLB(Export(document, disk, 5)), disk);
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(document, out _, out reason, token), reason);
    }

    /// <summary>Supported legacy aliases cannot silently replace contradictory canonical node behavior.</summary>
    /// <param name="key">The independently conflicting compatibility field.</param>
    [Theory]
    [InlineData("sky")]
    [InlineData("billboard")]
    [InlineData("flipbook")]
    public void ConflictingCanonicalAndLegacyEffectsFailPreparation(string key)
    {
        var bytes = Export(NativeLegacyGlbFixture.Effects(), false, 7);
        var conflicting = Rewrite(bytes, root =>
        {
            if (key == "sky") root["nodes"]![1]!["extras"]!["sky"] = false;
            else if (key == "billboard") root["nodes"]![2]!["extras"]!["billboard"] = "spherical";
            else root["nodes"]![3]!["extras"]!["flipbook"] = "7:0:2:2000";
        });
        Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromGlb(conflicting, "conflict", null,
            TestContext.Current.CancellationToken));
    }

    /// <summary>An absent optional alias leaves canonical billboard and flipbook fields intact without adding a clock.</summary>
    [Fact]
    public void PartialLegacyAliasesRetainCanonicalPresentation()
    {
        var bytes = Export(NativeLegacyGlbFixture.Effects(), false, 7);
        var partial = Rewrite(bytes, root => root["nodes"]![3]!["extras"]!.AsObject().Remove("billboard"));
        var prepared = ModelPreviewPreparation.FromGlb(partial, "partial", null, TestContext.Current.CancellationToken);
        Assert.Null(prepared.NativeUnsupportedReason);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        var presentation = scene.Nodes[3].Presentation!;
        Assert.Equal(SceneBillboardMode.CameraPlane, presentation.Billboard);
        Assert.Equal("7", presentation.Flipbook!.GroupIdentity);
        Assert.Equal(0, presentation.Flipbook.FrameIndex);
        Assert.Equal(2, presentation.Flipbook.FrameCount);
        Assert.Equal(1d, presentation.Flipbook.PeriodSeconds);
        Assert.Equal(1f, Assert.Single(scene.Animations).DurationSeconds);
        Assert.Same(partial, prepared.GetGlb(TestContext.Current.CancellationToken).Glb);
    }

    /// <summary>Checks both protocols against the exact source slots, including fractional source-millisecond periods.</summary>
    private static void AssertMetadata(LegacyModelDocument document, ModelRoot graph, bool disk)
    {
        var marker = graph.Extras!["multitoolSceneSource"]!;
        Assert.Equal(document.SourceIdentity, marker["identity"]!.GetValue<string>());
        Assert.Equal(document.Name, marker["name"]!.GetValue<string>());
        Assert.Equal(document.Nodes.Count, graph.LogicalNodes.Count);
        for (var index = 0; index < document.Nodes.Count; index++)
        {
            var source = document.Nodes[index];
            var node = graph.LogicalNodes[index];
            Assert.Equal(source.Name, node.Name);
            Assert.Equal(source.MeshIndex, node.Mesh?.LogicalIndex);
            Assert.Equal(source.ChildNodeIndices, node.VisualChildren.Select(static child => child.LogicalIndex));
            var canonical = node.Extras?["multitoolNodePresentation"];
            if (!source.Sky && source.Billboard is null && source.Flipbook is null)
            {
                Assert.Null(canonical);
                Assert.Null(node.Extras?["sky"]);
                Assert.Null(node.Extras?["billboard"]);
                Assert.Null(node.Extras?["flipbook"]);
                continue;
            }
            Assert.NotNull(canonical);
            Assert.Equal(1, canonical["version"]!.GetValue<int>());
            Assert.Equal(source.Sky, canonical["isSky"]!.GetValue<bool>());
            if (source.Sky) Assert.True(node.Extras!["sky"]!.GetValue<bool>());
            var (canonicalMode, alias) = source.Billboard switch
            {
                ModelBillboard.Axial => ("axial-y", "axial"),
                ModelBillboard.Spherical => ("camera-plane", "spherical"),
                _ => ("none", (string?)null)
            };
            Assert.Equal(canonicalMode, canonical["billboard"]!.GetValue<string>());
            Assert.Equal(alias, node.Extras?["billboard"]?.GetValue<string>());
            if (source.Flipbook is not { } frame) continue;
            Assert.Equal(frame.Group.ToString(CultureInfo.InvariantCulture), canonical["flipbook"]!["groupIdentity"]!.GetValue<string>());
            Assert.Equal(frame.Frame, canonical["flipbook"]!["frameIndex"]!.GetValue<int>());
            Assert.Equal(frame.Count, canonical["flipbook"]!["frameCount"]!.GetValue<int>());
            Assert.Equal(frame.PeriodMs / 1000d, canonical["flipbook"]!["periodSeconds"]!.GetValue<double>());
            Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"{frame.Group}:{frame.Frame}:{frame.Count}:{frame.PeriodMs:R}"),
                node.Extras!["flipbook"]!.GetValue<string>());
        }
        for (var index = 1; index <= 2; index++)
        {
            var material = graph.LogicalMaterials[index];
            Assert.Equal(AlphaMode.BLEND, material.Alpha);
            if (disk)
            {
                Assert.Null(material.Extras?["blend"]);
                Assert.Null(material.Extras?["multitoolMaterialPresentation"]);
            }
            else
            {
                Assert.Equal("add", material.Extras!["blend"]!.GetValue<string>());
                Assert.Equal("additive", material.Extras["multitoolMaterialPresentation"]!["alphaMode"]!.GetValue<string>());
            }
        }
    }

    /// <summary>Samples rest, forward, wrapped and backward clocks and compares posed geometry before and after camera presentation.</summary>
    private static void AssertReopenedPresentation(LegacyModelDocument document, byte[] bytes, bool disk)
    {
        var token = TestContext.Current.CancellationToken;
        Assert.True(ModelNeutralSceneAdapter.TryAdaptForNative(document, out var expected, out var reason, token), reason);
        var prepared = ModelPreviewPreparation.FromGlb(bytes, document.Name, document.SourceIdentity, token);
        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Same(bytes, prepared.GetGlb(token).Glb);
        var actual = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(expected!.Nodes.Count, actual.Nodes.Count);
        Assert.Equal(expected.Skins.Count, actual.Skins.Count);
        var clip = Assert.Single(actual.Animations);
        Assert.Equal(Assert.Single(expected.Animations).DurationSeconds, clip.DurationSeconds);
        Assert.Equal(expected.Animations[0].TransformTracks.Count, clip.TransformTracks.Count);
        var sourceClip = expected.Animations[0];
        var expectedExtras = sourceClip.ExtrasJson is { } sourceExtras ? JsonNode.Parse(sourceExtras)!.AsObject() : new JsonObject();
        if (sourceClip.MorphTracks.Count > 0 || sourceClip.TransformTracks.Count > 0)
            expectedExtras["multitoolDurationSeconds"] = sourceClip.DurationSeconds!.Value;
        var importedMetadata = JsonNode.Parse(Assert.IsType<string>(clip.ExtrasJson))!.AsObject();
        Assert.Equal(0, importedMetadata["glTFIndex"]!.GetValue<int>());
        Assert.True(JsonNode.DeepEquals(expectedExtras, importedMetadata["glTFExtras"]));
        Assert.Equal(disk ? SceneAlphaMode.Blend : SceneAlphaMode.Additive, actual.Materials[1].AlphaMode);
        var expectedEvaluator = new ScenePoseEvaluator(expected, token);
        var actualEvaluator = new ScenePoseEvaluator(actual, token);
        var expectedPose = expectedEvaluator.CreateWorkspace(0, token);
        var actualPose = actualEvaluator.CreateWorkspace(0, token);
        var expectedPresentation = new ScenePresentationWorkspace(expected, 0, token);
        var actualPresentation = new ScenePresentationWorkspace(actual, 0, token);
        var camera = NativeModelPreviewAdmission.Frame(NativeModelPreviewAdmission.Measure(expected, token), 1).CreateFrame(1, 1);
        double period = document.Nodes[3].Flipbook!.PeriodMs / 1000d;
        double[] samples = [-1, 0, period * .25, period * .5, period * .75, period * 1.75, period * .25, -1];
        foreach (var time in samples)
        {
            if (time < 0)
            {
                expectedEvaluator.EvaluateRest(expectedPose, token);
                actualEvaluator.EvaluateRest(actualPose, token);
            }
            else
            {
                var local = (float)(time % clip.DurationSeconds!.Value);
                expectedEvaluator.EvaluateClip(expectedPose, 0, local, time, token);
                actualEvaluator.EvaluateClip(actualPose, 0, local, time, token);
            }
            expectedPresentation.Update(expectedPose, camera, token);
            actualPresentation.Update(actualPose, camera, token);
            Assert.Equal(expectedPose.PresentationTimeSeconds, actualPose.PresentationTimeSeconds);
            Assert.Equal(time < 0 || time % period < period / 2, actualPresentation.IsVisible(3));
            Assert.NotEqual(actualPresentation.IsVisible(3), actualPresentation.IsVisible(4));
            Assert.Equal(expectedPose.Instances.Count, actualPose.Instances.Count);
            for (var instance = 0; instance < expectedPose.Instances.Count; instance++)
            {
                var node = expectedPose.Instances[instance].NodeIndex;
                Assert.Equal(node, actualPose.Instances[instance].NodeIndex);
                var expectedEffect = expected.Nodes[node].Presentation;
                var actualEffect = actual.Nodes[node].Presentation;
                Assert.Equal(expectedEffect?.IsSky ?? false, actualEffect?.IsSky ?? false);
                Assert.Equal(expectedEffect?.Billboard ?? SceneBillboardMode.None, actualEffect?.Billboard ?? SceneBillboardMode.None);
                Assert.Equal(expectedEffect?.Flipbook?.GroupIdentity, actualEffect?.Flipbook?.GroupIdentity);
                Assert.Equal(expectedEffect?.Flipbook?.FrameIndex, actualEffect?.Flipbook?.FrameIndex);
                Assert.Equal(expectedEffect?.Flipbook?.FrameCount, actualEffect?.Flipbook?.FrameCount);
                Assert.Equal(expectedEffect?.Flipbook?.PeriodSeconds, actualEffect?.Flipbook?.PeriodSeconds);
                Assert.Equal(expectedPresentation.IsVisible(node), actualPresentation.IsVisible(node));
                var reference = expectedPose.GetWorldPositions(instance).Span;
                var restored = actualPose.GetWorldPositions(instance).Span;
                Assert.Equal(reference.Length, restored.Length);
                for (var vertex = 0; vertex < reference.Length; vertex++)
                {
                    Assert.True(Vector3.Distance(reference[vertex], restored[vertex]) < .0002f);
                    Assert.True(Vector3.Distance(Vector3.Transform(reference[vertex], expectedPresentation.GetWorldCorrection(node)),
                        Vector3.Transform(restored[vertex], actualPresentation.GetWorldCorrection(node))) < .0002f);
                }
            }
        }
    }

    /// <summary>Uses the actual application entry points and reads committed disk bytes before fixture cleanup.</summary>
    private static byte[] Export(LegacyModelDocument document, bool disk, int triangles)
    {
        if (!disk)
        {
            var result = GltfModelExporter.BuildGlbBytes(document);
            Assert.Equal(triangles, result.Triangles);
            return Assert.IsType<byte[]>(result.GlbBytes);
        }
        using var output = new ModelExportTestDirectory();
        var saved = GltfModelExporter.Save(document, output.Root, "effects", TestContext.Current.CancellationToken);
        Assert.Equal(triangles, saved.Triangles);
        return File.ReadAllBytes(Assert.IsType<string>(saved.OutputPath));
    }

    /// <summary>Reuses the real consumer fixture with an explicit producer and exact fractional source period.</summary>
    private static LegacyModelDocument Effects(ModelSourceKind kind, float periodMs = 1000)
    {
        var fixture = NativeLegacyGlbFixture.Effects();
        var document = new LegacyModelDocument
        {
            Name = fixture.Name,
            SourceKind = kind,
            SourceIdentity = fixture.SourceIdentity,
            AnimationSourceIdentity = "fixture:effect-animation"
        };
        document.Materials.AddRange(fixture.Materials);
        document.Meshes.AddRange(fixture.Meshes);
        document.Nodes.AddRange(fixture.Nodes);
        document.Scenes.AddRange(fixture.Scenes);
        for (var index = 3; index <= 4; index++)
        {
            var node = document.Nodes[index];
            document.Nodes[index] = new ModelNode
            {
                Name = node.Name,
                MeshIndex = node.MeshIndex,
                Transform = node.Transform,
                Billboard = node.Billboard,
                Flipbook = node.Flipbook! with { PeriodMs = periodMs }
            };
        }
        return document;
    }

    /// <summary>Produces independently specified PNG pixels without invoking additive conversion.</summary>
    private static byte[] Png(int size, Rgba32 pixel)
    {
        using var image = new Image<Rgba32>(size, size, pixel);
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    /// <summary>Mutates only JSON metadata while preserving every encoded accessor and image byte.</summary>
    private static byte[] Rewrite(byte[] source, Action<JsonObject> mutate)
    {
        var oldLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(12)));
        var root = JsonNode.Parse(source.AsSpan(20, oldLength))!.AsObject();
        mutate(root);
        var json = Encoding.UTF8.GetBytes(root.ToJsonString());
        var paddedLength = checked((json.Length + 3) & ~3);
        var result = new byte[checked(source.Length - oldLength + paddedLength)];
        source.AsSpan(0, 20).CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8), (uint)result.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(12), (uint)paddedLength);
        result.AsSpan(20, paddedLength).Fill(32);
        json.CopyTo(result, 20);
        source.AsSpan(20 + oldLength).CopyTo(result.AsSpan(20 + paddedLength));
        return result;
    }

    /// <summary>Checks complete decoded levels, including alpha deliberately different from source RGB maxima.</summary>
    private static void AssertPixels(byte[] png, int size, Rgba32 expected)
    {
        using var image = SixLabors.ImageSharp.Image.Load<Rgba32>(png);
        Assert.Equal(size, image.Width);
        Assert.Equal(size, image.Height);
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++) Assert.Equal(expected, image[x, y]);
    }
}
