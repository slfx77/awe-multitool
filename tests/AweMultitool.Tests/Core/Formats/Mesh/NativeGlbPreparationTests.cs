using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.CommandLine;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks direct GLB adoption, native identity and unchanged original export bytes at the application seam.</summary>
public sealed class NativeGlbPreparationTests
{
    /// <summary>Camera-bearing GLBs retain authored lenses and animated node bindings while using the existing native viewing camera.</summary>
    /// <param name="unusualLens">Whether the source includes a valid negative orthographic magnification and infinite perspective far plane.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AuthoredCamerasAdmitNativePreviewAndRetainOriginalExports(bool unusualLens)
    {
        var bytes = RewriteJson(Fixture(), json =>
        {
            json["cameras"] = JsonNode.Parse("""
                [{"name":"same","type":"perspective","perspective":{"yfov":0.75,"znear":0.125,"zfar":400,"extras":{"lens":"perspective"}}},
                 {"name":"same","type":"orthographic","orthographic":{"xmag":4,"ymag":3,"znear":0,"zfar":200}}]
                """);
            json["nodes"]![0]!["camera"] = 0;
            // Forces the application's legacy metadata decoration to copy the camera-bearing animated node.
            json["nodes"]![0]!["extras"] = new JsonObject { ["sky"] = false };
            if (unusualLens)
            {
                json["cameras"]![0]!["perspective"]!.AsObject().Remove("zfar");
                json["cameras"]![1]!["orthographic"]!["xmag"] = -4;
            }
        });
        var token = TestContext.Current.CancellationToken;
        var prepared = ModelPreviewPreparation.FromGlb(bytes, "camera-bearing model", "fixture:cameras.glb", token);
        Assert.Null(prepared.NativeUnsupportedReason);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(2, scene.Cameras.Count);
        Assert.Equal(scene.Cameras[0].Name, scene.Cameras[1].Name);
        Assert.Equal(0, scene.Nodes[0].CameraIndex);
        var perspective = Assert.IsType<ScenePerspectiveCamera>(scene.Cameras[0].Perspective);
        Assert.Equal(.75, perspective.VerticalFieldOfViewRadians);
        Assert.Null(perspective.AspectRatio);
        Assert.Equal(unusualLens ? null : (double?)400, perspective.FarPlane);
        Assert.Contains("perspective", perspective.ExtrasJson!, StringComparison.Ordinal);
        Assert.Equal(unusualLens ? -4d : 4d, scene.Cameras[1].Orthographic!.XMagnitude);
        Assert.Single(scene.Animations);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, true, out var reason, token), reason);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, State(scene.DefaultSceneIndex, 0), false, out reason, token), reason);
        Assert.Same(bytes, prepared.GetExportGlb(token).Glb);
        Assert.Equal(1, prepared.Triangles);
    }

    /// <summary>Absent authored normals retain flat shading, skinning and source identity through native preparation and exact-byte export.</summary>
    /// <param name="throughFileBuilder">Whether the application reads the GLB file or adopts its already retained bytes.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingNormalsAdmitNativePreparationAndRetainOriginalExport(bool throughFileBuilder)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "animated flat triangle.glb");
        var bytes = RewriteJson(Fixture(), json =>
            json["meshes"]![0]!["primitives"]![0]!["attributes"]!.AsObject().Remove("NORMAL"));
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, bytes, token);
        var prepared = throughFileBuilder
            ? ModelPreviewBuilder.Prepare(new ModelPreviewRequest(ModelSource.Glb, path, "flat triangle"),
                cancellationToken: token)
            : ModelPreviewPreparation.FromGlb(bytes, "flat triangle", path, token);

        Assert.Null(prepared.Document);
        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Equal(1, prepared.Triangles);
        Assert.Equal(bytes, prepared.GetGlb(token).Glb);
        Assert.Equal(SHA256.HashData(bytes), prepared.SourceGlbSha256.ToArray());
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(path, scene.SourceIdentity);
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Equal(SceneNormalMode.Flat, primitive.NormalMode);
        Assert.Equal(3, primitive.Vertices.Count);
        Assert.Equal(Vector3.Zero, primitive.Vertices[0].Position);
        Assert.Equal(Vector3.UnitX, primitive.Vertices[1].Position);
        Assert.Equal(Vector3.UnitY, primitive.Vertices[2].Position);
        Assert.Equal(Enumerable.Range(0, 3), primitive.Indices);
        var influences = Assert.IsType<SceneSkinInfluences>(primitive.SkinInfluences);
        Assert.Equal(4, influences.InfluencesPerVertex);
        Assert.Equal(12, influences.JointIndices.Count);
        Assert.All(influences.JointIndices, joint => Assert.Equal(0, joint));
        Assert.Equal(Enumerable.Range(0, 12).Select(index => index % 4 == 0 ? 1f : 0f), influences.Weights);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, true, out var reason, token), reason);
        var animation = Assert.Single(scene.Animations);
        Assert.Equal(2f, animation.DurationSeconds);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, 1024 * 1024, token);
        evaluator.EvaluateClip(pose, 0, 1, token);
        var positions = pose.GetWorldPositions(0).Span;
        Assert.Equal(new Vector3(5, 0, 0), positions[0]);
        Assert.Equal(new Vector3(6, 0, 0), positions[1]);
        Assert.Equal(new Vector3(5, 1, 0), positions[2]);

        await File.WriteAllTextAsync(path, "replaced source", token);
        var destination = Path.Combine(directory.Root, "export");
        var result = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, destination, "flat triangle"), token);
        Assert.Equal(1, result.Triangles);
        Assert.Equal(Path.Combine(destination, "flat triangle.glb"), result.OutputPath);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(result.OutputPath!, token));
        Assert.Same(scene, prepared.SharedScene);
        Assert.Same(prepared.GetGlb(token).Glb, prepared.GetExportGlb(token).Glb);
    }

    /// <summary>Reopening an effect-only export retains source bytes and admits both ordinary and copied-state native capture.</summary>
    [Fact]
    public void StandaloneFlipbookGlbAdmitsNativePreviewAndCaptureWithoutWorldGeometry()
    {
        var source = NativeLegacyGlbFixture.Effects();
        source.Scenes[0].RootNodeIndices.Clear();
        source.Scenes[0].RootNodeIndices.AddRange([3, 4]);
        var bytes = GltfModelExporter.BuildGlbBytes(source).GlbBytes!;
        var token = TestContext.Current.CancellationToken;
        const string identity = "fixture:standalone-atoms.glb";
        var prepared = ModelPreviewPreparation.FromGlb(bytes, source.Name, identity, token);
        Assert.Null(prepared.NativeUnsupportedReason);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(identity, scene.SourceIdentity);
        Assert.Same(bytes, prepared.GetGlb(token).Glb);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, true, out var reason, token), reason);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, State(scene.DefaultSceneIndex, 0), false, out reason, token), reason);
        var bounds = NativeModelPreviewAdmission.Measure(scene, token);
        Assert.InRange(bounds.Minimum.X, -2, -.7f);
        Assert.InRange(bounds.Maximum.X, .7f, 2);
        Assert.InRange(bounds.Center.Z, .09999f, .10001f);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, 1024 * 1024, token);
        Assert.Equal(2, pose.Instances.Count);
        evaluator.EvaluateClip(pose, 0, .75f, token);
        var presentation = new ScenePresentationWorkspace(scene, scene.DefaultSceneIndex, token);
        presentation.Update(pose, NativeModelPreviewAdmission.Frame(bounds, 1).CreateFrame(1, 1), token);
        var roots = scene.Scenes[scene.DefaultSceneIndex].RootNodeIndices;
        var visible = Assert.Single(roots, presentation.IsVisible);
        Assert.Equal(1, scene.Nodes[visible].Presentation!.Flipbook!.FrameIndex);
        Assert.Equal(SceneBillboardMode.CameraPlane, scene.Nodes[visible].Presentation!.Billboard);
        Assert.Same(bytes, prepared.GetGlb(token).Glb);
    }

    /// <summary>The portable builder preserves original exports and optional native animation import, including legacy header rejection.</summary>
    /// <param name="prepareNativeGlb">Whether the source is being prepared for a native preview or raw batch export.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FilePreparationRetainsRawExportAndOptionalNativeImport(bool prepareNativeGlb)
    {
        var bytes = Fixture();
        var path = Path.GetTempFileName();
        var token = TestContext.Current.CancellationToken;
        try
        {
            File.WriteAllBytes(path, bytes);
            var request = new ModelPreviewRequest(ModelSource.Glb, path, "prepared model",
                PrepareNativeGlb: prepareNativeGlb);
            var prepared = ModelPreviewBuilder.Prepare(request, cancellationToken: token);
            Assert.Null(prepared.Document);
            Assert.Equal(1, prepared.Frames);
            Assert.Equal(bytes, prepared.GetGlb(token).Glb);
            if (prepareNativeGlb)
            {
                Assert.NotNull(prepared.SharedScene);
                Assert.Equal(path, prepared.SharedScene.SourceIdentity);
                Assert.Equal(2f, Assert.Single(prepared.SharedScene.Animations).DurationSeconds);
            }
            else Assert.Null(prepared.SharedScene);

            File.WriteAllBytes(path, bytes[..11]);
            var failure = Assert.Throws<InvalidDataException>(() => ModelPreviewBuilder.Prepare(request, cancellationToken: token));
            Assert.Equal($"{Path.GetFileName(path)} is not a valid glTF 2 binary.", failure.Message);
        }
        finally { File.Delete(path); }
    }

    /// <summary>Original bytes remain byte-identical while the imported shared scene retains its actual animation.</summary>
    [Fact]
    public void NativeGlbPreparationRetainsBytesAnimationAndCaptureIdentity()
    {
        var bytes = Fixture();
        var token = TestContext.Current.CancellationToken;
        const string source = "C:/games/model's $(literal)`name.glb";
        var prepared = ModelPreviewPreparation.FromGlb(bytes, "model", source, token);
        Assert.Null(prepared.Document);
        Assert.NotNull(prepared.SharedScene);
        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Same(bytes, prepared.GetGlb(token).Glb);
        Assert.Equal(1, prepared.Triangles);
        var scene = prepared.SharedScene;
        Assert.Equal(source, scene.SourceIdentity);
        var animation = Assert.Single(scene.Animations);
        Assert.Equal(2f, animation.DurationSeconds);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, true, out var reason, token), reason);
        var evaluator = new ScenePoseEvaluator(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, 1024 * 1024, token);
        evaluator.EvaluateLayers(pose, CaptureAnimationPolicy.CreateLayers(scene, 1, token), 1, token);
        var animatedNode = Assert.Single(scene.Animations[0].TransformTracks).NodeIndex;
        Assert.Equal(5f, pose.WorldMatrices.Span[animatedNode].M41, 5);
        Assert.Equal(5f, pose.GetWorldPositions(0).ToArray().Min(position => position.X), 5);
        var state = State(scene.DefaultSceneIndex, 0);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, state, false, out reason, token), reason);
        var command = new NativeCaptureCommand(source, null).Format(state);
        Assert.Contains("--renderer native --view-state", command, StringComparison.Ordinal);
        Assert.Contains("model''s $(literal)`name.glb", command, StringComparison.Ordinal);
    }

    /// <summary>Original scene order is retained and native framing uses the declared default rather than assuming zero.</summary>
    [Fact]
    public void NonzeroDefaultSceneControlsFramingAndCopiedStateValidation()
    {
        var bytes = RewriteJson(Fixture(), json =>
        {
            var scenes = json["scenes"]!.AsArray();
            scenes.Insert(0, new JsonObject { ["name"] = "empty" });
            json["scene"] = 1;
        });
        var token = TestContext.Current.CancellationToken;
        var scene = ModelPreviewPreparation.FromGlb(bytes, "multiple", "multiple.glb", token).SharedScene!;
        Assert.Equal(2, scene.Scenes.Count);
        Assert.Equal("empty", scene.Scenes[0].Name);
        Assert.Equal(1, scene.DefaultSceneIndex);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, false, out var reason, token), reason);
        var bounds = NativeModelPreviewAdmission.Measure(scene, token);
        Assert.Equal(new Vector3(0.5f, 0.5f, 0), bounds.Center);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, 1, false, out reason, token), reason);
        Assert.Equal(bounds.Center, NativeModelPreviewAdmission.Measure(scene, 1, token).Center);
        Assert.False(NativeGlbAdmission.TryAdmit(scene, 0, false, out reason, token));
        Assert.Contains("geometry", reason, StringComparison.Ordinal);
        Assert.False(NativeGlbAdmission.TryAdmit(scene, State(0, null), false, out reason, token));
        Assert.Contains("geometry", reason, StringComparison.Ordinal);
        Assert.False(NativeGlbAdmission.TryAdmit(scene, State(2, null), false, out reason, token));
        Assert.Contains("scene index", reason, StringComparison.Ordinal);
        Assert.False(NativeGlbAdmission.TryAdmit(scene, State(1, 1), false, out reason, token));
        Assert.Contains("clip index", reason, StringComparison.Ordinal);
    }

    /// <summary>Unsupported fidelity retains a reason and original bytes; malformed or canceled input never becomes fallback.</summary>
    [Fact]
    public void CapabilityFallbackIsDistinctFromMalformedInputAndCancellation()
    {
        var bytes = RewriteJson(Fixture(), json =>
        {
            var used = json["extensionsUsed"] as JsonArray ?? new JsonArray();
            if (used.Parent is null) json["extensionsUsed"] = used;
            used.Add(JsonValue.Create("MULTITOOL_unknown_required"));
            var required = json["extensionsRequired"] as JsonArray ?? new JsonArray();
            if (required.Parent is null) json["extensionsRequired"] = required;
            required.Add(JsonValue.Create("MULTITOOL_unknown_required"));
            json["extensions"] = new JsonObject { ["MULTITOOL_unknown_required"] = new JsonObject() };
        });
        var token = TestContext.Current.CancellationToken;
        var unsupported = ModelPreviewPreparation.FromGlb(bytes, "unsupported", null, token);
        Assert.Null(unsupported.SharedScene);
        Assert.NotNull(unsupported.NativeUnsupportedReason);
        Assert.Contains("MULTITOOL_unknown_required", unsupported.NativeUnsupportedReason, StringComparison.Ordinal);
        Assert.Same(bytes, unsupported.GetGlb(token).Glb);
        Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromGlb([0, 1, 2], "bad", null, token));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var failure = Assert.Throws<OperationCanceledException>(() =>
            ModelPreviewPreparation.FromGlb(bytes, "canceled", null, canceled.Token));
        Assert.Equal(canceled.Token, failure.CancellationToken);
    }

    /// <summary>Creates actual skinned exporter output containing one triangle and a two-second joint translation.</summary>
    /// <returns>Self-contained original GLB bytes with no external resources.</returns>
    private static byte[] Fixture()
    {
        var document = new LegacyModelDocument { Name = "GLB fixture", SourceKind = ModelSourceKind.Granny2 };
        document.Materials.Add(new RenderMaterial { Name = "unlit", Unlit = true });
        var mesh = new ModelMesh { Name = "triangle" };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = "triangle",
            MaterialIndex = 0,
            Indices = [0, 1, 2],
            VertexSkin = Enumerable.Repeat(new ModelVertexSkin(Vector4.Zero, new Vector4(1, 0, 0, 0)), 3).ToArray(),
            Vertices =
            [
                new ModelVertex(Vector3.Zero, Vector3.UnitZ, Vector4.One, Vector2.Zero),
                new ModelVertex(Vector3.UnitX, Vector3.UnitZ, Vector4.One, Vector2.UnitX),
                new ModelVertex(Vector3.UnitY, Vector3.UnitZ, Vector4.One, Vector2.UnitY)
            ]
        });
        document.Meshes.Add(mesh);
        document.Nodes.Add(new ModelNode
        {
            Name = "joint",
            LocalTrs = new ModelTrs(Vector3.Zero, Quaternion.Identity, Vector3.One)
        });
        document.Nodes.Add(new ModelNode { Name = "mesh", MeshIndex = 0, SkinIndex = 0 });
        document.Skins.Add(new ModelSkin
        {
            Name = "skin",
            JointNodeIndices = [0],
            InverseBindMatrices = [Matrix4x4.Identity],
            SkeletonRootNodeIndex = 0
        });
        document.Scenes.Add(new ModelScene { Name = "model", RootNodeIndices = { 0, 1 } });
        var clip = new ModelSkeletalAnimation { Name = "move", Duration = 2 };
        clip.Tracks.Add(new ModelBoneTrack(0, [0, 2], [Vector3.Zero, new Vector3(10, 0, 0)], null, null));
        document.SkeletalAnimations.Add(clip);
        return GltfModelExporter.BuildGlbBytes(document).GlbBytes!;
    }

    /// <summary>Changes only a fixture's JSON chunk and keeps all original binary views and accessor payloads intact.</summary>
    /// <param name="bytes">A GLB produced by the application's actual writer.</param>
    /// <param name="change">The bounded metadata mutation being exercised.</param>
    /// <returns>A valid aligned GLB container with updated declared lengths.</returns>
    private static byte[] RewriteJson(byte[] bytes, Action<JsonObject> change)
    {
        var previousLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12));
        var json = JsonNode.Parse(Encoding.UTF8.GetString(bytes, 20, previousLength))!.AsObject();
        change(json);
        var encoded = Encoding.UTF8.GetBytes(json.ToJsonString());
        var alignedLength = (encoded.Length + 3) & ~3;
        var result = new byte[bytes.Length - previousLength + alignedLength];
        bytes.AsSpan(0, 20).CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8), (uint)result.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(12), (uint)alignedLength);
        encoded.CopyTo(result.AsSpan(20));
        result.AsSpan(20 + encoded.Length, alignedLength - encoded.Length).Fill(0x20);
        bytes.AsSpan(20 + previousLength).CopyTo(result.AsSpan(20 + alignedLength));
        return result;
    }

    /// <summary>Creates copied native state with independent effect time and explicit scene/clip identity.</summary>
    /// <param name="sceneIndex">The original glTF scene index.</param>
    /// <param name="clipIndex">The original animation index, or rest.</param>
    /// <returns>A valid orthographic viewport capture state.</returns>
    private static SceneCaptureState State(int sceneIndex, int? clipIndex) => new(sceneIndex, 320, 200,
        CameraPose.LookAt(new Vector3(0, 0, -10), Vector3.Zero, Vector3.UnitY),
        CameraLens.Orthographic(8, 0.1f, 100), Vector3.Zero, Vector3.UnitY, Vector3.One, 1, false,
        clipIndex, clipIndex.HasValue ? 1 : 0, 7);
}
