using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks authored IOR through actual AWE GLB preparation, native admission and original-byte export.</summary>
public sealed class NativeGlbIorTests
{
    private const string Extension = "KHR_materials_ior";

    /// <summary>Ordinary and special-zero IOR retain source identity, animation and every independently transformed map.</summary>
    /// <param name="throughFileBuilder">Whether AWE reads the source file or adopts its already retained bytes.</param>
    /// <param name="ior">The exact authored index, including the permanent special-zero mode.</param>
    [Theory]
    [InlineData(false, 1.8f)]
    [InlineData(true, 1.8f)]
    [InlineData(false, 0f)]
    [InlineData(true, 0f)]
    [InlineData(false, 1f)]
    public async Task PreparationPreservesIorMapsAnimationAndSourceIdentity(bool throughFileBuilder, float ior)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "authored IOR.glb");
        var bytes = Fixture(ior);
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, bytes, token);
        var prepared = throughFileBuilder
            ? ModelPreviewBuilder.Prepare(new ModelPreviewRequest(ModelSource.Glb, path, "authored IOR"), cancellationToken: token)
            : ModelPreviewPreparation.FromGlb(bytes, "authored IOR", path, token);

        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Null(prepared.Document);
        Assert.Equal(1, prepared.Triangles);
        Assert.Equal(SHA256.HashData(bytes), prepared.SourceGlbSha256.ToArray());
        Assert.Equal(bytes, prepared.GetGlb(token).Glb);
        Assert.Same(prepared.GetGlb(token).Glb, prepared.GetExportGlb(token).Glb);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(path, scene.SourceIdentity);
        AssertIorAndScene(scene, ior, token);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, true, out var reason, token), reason);
        Assert.True(NativeModelThumbnailAdmission.TryAdmit(prepared, out var thumbnailScene, out var index, out reason, token), reason);
        Assert.Same(scene, thumbnailScene);
        Assert.Equal(scene.DefaultSceneIndex, index);
    }

    /// <summary>Absent IOR and an explicitly empty extension retain the same default while preserving all other inputs.</summary>
    /// <param name="declared">Whether the default is explicitly declared by an empty extension object.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingAndEmptyIorUseDefaultWithoutChangingSource(bool declared)
    {
        var bytes = declared ? Fixture(null) : FixtureWithoutIor();
        var token = TestContext.Current.CancellationToken;
        var prepared = ModelPreviewPreparation.FromGlb(bytes, "default IOR", "fixture:default-ior", token);
        Assert.Null(prepared.NativeUnsupportedReason);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal("fixture:default-ior", scene.SourceIdentity);
        AssertIorAndScene(scene, 1.5f, token);
        Assert.Same(bytes, prepared.GetExportGlb(token).Glb);
    }

    /// <summary>Prepared and deferred registered exports retain the exact extension, animation and original binary payload.</summary>
    /// <param name="deferred">Whether the operation prepares its captured source or exports the already selected preparation.</param>
    /// <param name="ior">The authored IOR preserved in original bytes and reopened scene data.</param>
    [Theory]
    [InlineData(false, 0f)]
    [InlineData(true, 2.42f)]
    public async Task SelectedExportRetainsOriginalIorBytes(bool deferred, float ior)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "selected.glb");
        var bytes = Fixture(ior);
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, bytes, token);
        var source = new ModelPreviewRequest(ModelSource.Glb, path, "selected IOR");
        var destination = Path.Combine(directory.Root, "export");
        ModelExportRequest request;
        if (deferred) request = new ModelExportRequest(source, null, destination, "selected");
        else
        {
            var prepared = ModelPreviewBuilder.Prepare(source, cancellationToken: token);
            AssertIorAndScene(Assert.IsType<ModelDocument>(prepared.SharedScene), ior, token);
            request = new ModelExportRequest(prepared, destination, "selected");
            await File.WriteAllTextAsync(path, "source replaced after preview preparation", token);
        }

        var result = await AweOperations.ExportModelAsync(request, token);
        Assert.Equal(1, result.Triangles);
        Assert.Equal(Path.Combine(destination, "selected.glb"), result.OutputPath);
        var exported = await File.ReadAllBytesAsync(result.OutputPath!, token);
        Assert.Equal(bytes, exported);
        var reopened = ModelPreviewPreparation.FromGlb(exported, "reopened", result.OutputPath, token);
        Assert.Null(reopened.NativeUnsupportedReason);
        var scene = Assert.IsType<ModelDocument>(reopened.SharedScene);
        Assert.Equal(result.OutputPath, scene.SourceIdentity);
        AssertIorAndScene(scene, ior, token);
        Assert.Single(Directory.GetFiles(destination));
    }

    /// <summary>Invalid values remain input errors instead of being published as native content or capability fallback.</summary>
    /// <param name="value">The malformed type, forbidden nonzero value below one, or nonfinite Float32 value.</param>
    [Theory]
    [InlineData("\"invalid\"")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("-1")]
    [InlineData("0.5")]
    [InlineData("1e40")]
    public void MalformedIorIsAnInputFailure(string value)
    {
        var bytes = RewriteJson(Fixture(1.8f), json =>
            json["materials"]![0]!["extensions"]![Extension]!["ior"] = JsonNode.Parse(value));
        Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromGlb(bytes, "malformed IOR", null,
            TestContext.Current.CancellationToken));
    }

    /// <summary>The forbidden unlit combination fails even when the IOR extension merely declares its default.</summary>
    /// <param name="emptyIor">Whether IOR is an empty extension rather than an authored nondefault value.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IorCannotCoexistWithUnlit(bool emptyIor)
    {
        var bytes = RewriteJson(Fixture(emptyIor ? null : 1.8f), json =>
        {
            json["extensionsUsed"]!.AsArray().Add((JsonNode)JsonValue.Create("KHR_materials_unlit")!);
            json["materials"]![0]!["extensions"]!["KHR_materials_unlit"] = new JsonObject();
        });
        var failure = Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromGlb(bytes, "unlit IOR", null,
            TestContext.Current.CancellationToken));
        Assert.Contains("ior", failure.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Adding IOR support does not conceal unrelated required capabilities or lose fallback source bytes.</summary>
    [Fact]
    public void UnrelatedRequiredExtensionRetainsExplicitFallbackAndBytes()
    {
        const string unsupported = "MULTITOOL_unknown_required";
        var bytes = RewriteJson(Fixture(1.8f), json =>
        {
            json["extensionsUsed"]!.AsArray().Add((JsonNode)JsonValue.Create(unsupported)!);
            json["extensionsRequired"]!.AsArray().Add((JsonNode)JsonValue.Create(unsupported)!);
            json["extensions"] = new JsonObject { [unsupported] = new JsonObject() };
        });
        var token = TestContext.Current.CancellationToken;
        var prepared = ModelPreviewPreparation.FromGlb(bytes, "unsupported IOR source", null, token);
        Assert.Null(prepared.SharedScene);
        Assert.Contains(unsupported, prepared.NativeUnsupportedReason, StringComparison.Ordinal);
        Assert.Equal(SHA256.HashData(bytes), prepared.SourceGlbSha256.ToArray());
        Assert.Same(bytes, prepared.GetExportGlb(token).Glb);
    }

    /// <summary>Cancellation takes precedence over malformed IOR without becoming an import capability fallback.</summary>
    [Fact]
    public void CancellationPrecedesIorValidation()
    {
        var bytes = RewriteJson(Fixture(1.8f), json =>
            json["materials"]![0]!["extensions"]![Extension]!["ior"] = -1);
        var token = new CancellationToken(canceled: true);
        var failure = Assert.Throws<OperationCanceledException>(() =>
            ModelPreviewPreparation.FromGlb(bytes, "canceled IOR", null, token));
        Assert.Equal(token, failure.CancellationToken);
    }

    /// <summary>Checks the authored IOR beside unchanged independent material bindings, original geometry and a real animation sample.</summary>
    /// <param name="scene">The exact scene produced by AWE's delegated GLB import.</param>
    /// <param name="ior">The expected authored or default value, without normalizing special zero.</param>
    /// <param name="cancellationToken">The current test lifetime used for pose evaluation.</param>
    private static void AssertIorAndScene(ModelDocument scene, float ior, CancellationToken cancellationToken)
    {
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        var material = scene.Materials[Assert.IsType<int>(primitive.MaterialIndex)];
        Assert.False(material.Unlit);
        Assert.True(material.DoubleSided);
        Assert.Equal(SceneLightingModel.MetallicRoughness, material.LightingModel);
        Assert.Equal(ior, material.IndexOfRefraction);
        Assert.Equal(new Vector4(0.6f, 0.6f, 0.6f, 1), material.BaseColor);
        Assert.Equal(0f, material.MetallicFactor);
        Assert.Equal(0.8f, material.RoughnessFactor);
        Assert.Equal(0.4f, material.SpecularFactor);
        Assert.Equal(new Vector3(0.2f, 0.65f, 0.95f), material.SpecularColorFactor);
        Assert.Equal(0.65f, material.NormalScale);
        Assert.Equal(new Vector3(0.1f, 0.2f, 0.3f), material.EmissiveFactor);
        AssertBinding(material.Texture, new Vector2(0.25f, 0.5f), new Vector2(2, 3), MathF.PI / 2, 0, 1);
        AssertBinding(material.NormalTexture, new Vector2(-0.5f, 0.125f), new Vector2(-1, 2), 0, 1, 0);
        AssertBinding(material.MetallicRoughnessTexture, new Vector2(0.125f, 0.25f), new Vector2(0.5f, 1), 0.25f, 1);
        AssertBinding(material.OcclusionTexture, new Vector2(0.375f, 0.5f), new Vector2(1.5f, 0.5f), -0.25f, 1);
        AssertBinding(material.EmissiveTexture, new Vector2(0.5f, 0.75f), new Vector2(0.25f, 1.5f), 0.5f, 1);
        AssertBinding(material.SpecularTexture, new Vector2(0.75f, 0.125f), new Vector2(2, 0.25f), -0.5f, 1);
        AssertBinding(material.SpecularColorTexture, new Vector2(0.875f, 0.625f), new Vector2(0.75f, 2), 0.75f, 1);
        Assert.Equal(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAGElEQVR4nGM40PDuf8OBd/8ZHEAMh3f/AWoQC7Wge7wcAAAAAElFTkSuQmCC"),
            Assert.Single(scene.Images).CopyContent());
        // The importer retains authored sampler zero and appends the explicit glTF fallback.
        Assert.Equal(2, scene.Samplers.Count);
        Assert.Equal(new SceneSampler(SceneTextureWrap.Repeat, SceneTextureWrap.ClampToEdge,
            SceneTextureFilter.Nearest, SceneTextureFilter.Nearest), scene.Samplers[0]);
        Assert.Equal(new SceneSampler(SceneTextureWrap.Repeat, SceneTextureWrap.Repeat,
            SceneTextureFilter.Automatic, SceneTextureFilter.Automatic), scene.Samplers[1]);
        Assert.Equal<int>([0, 1, 2], primitive.Indices);
        Assert.Equal(new[] { new Vector3(-1, -1, 0), new Vector3(1, -1, 0), new Vector3(0, 1, 0) },
            primitive.Vertices.Select(vertex => vertex.Position));
        Assert.All(primitive.Vertices, vertex => Assert.Equal(new Vector2(0.5f, 0.5f), vertex.TexCoord));
        Assert.Equal(new[] { Vector2.UnitX, Vector2.Zero, Vector2.One },
            Assert.Single(primitive.AdditionalTextureCoordinates).Values);
        Assert.All(primitive.Vertices, vertex => Assert.Equal(Vector3.UnitZ, vertex.Normal));
        Assert.Equal(2f, Assert.Single(scene.Animations).DurationSeconds);
        var evaluator = new ScenePoseEvaluator(scene, cancellationToken);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, 1024 * 1024, cancellationToken);
        evaluator.EvaluateClip(pose, 0, 1f, cancellationToken);
        Assert.Equal(new[] { new Vector3(0, -1, 0), new Vector3(2, -1, 0), new Vector3(1, 1, 0) },
            pose.GetWorldPositions(0).ToArray());
    }

    /// <summary>Checks exact image/sampler identity and original UV transform parameters for one material occurrence.</summary>
    /// <param name="value">The imported map binding.</param>
    /// <param name="offset">Its authored final translation.</param>
    /// <param name="scale">Its independent U/V scale.</param>
    /// <param name="rotation">Its counterclockwise rotation in radians.</param>
    /// <param name="coordinateSet">Its outer texture-info coordinate domain.</param>
    /// <param name="coordinateOverride">Its optional effective coordinate-domain override.</param>
    private static void AssertBinding(SceneTextureBinding? value, Vector2 offset, Vector2 scale, float rotation,
        int coordinateSet, int? coordinateOverride = null)
    {
        var binding = Assert.IsType<SceneTextureBinding>(value);
        Assert.Equal(0, binding.ImageIndex);
        Assert.Equal(0, binding.SamplerIndex);
        Assert.Equal(coordinateSet, binding.TextureCoordinateSet);
        Assert.Equal(coordinateOverride ?? coordinateSet, binding.EffectiveTextureCoordinateSet);
        Assert.Equal(new SceneTextureTransform(offset, scale, rotation) { TextureCoordinateOverride = coordinateOverride },
            Assert.IsType<SceneTextureTransform>(binding.Transform));
    }

    /// <summary>Adds an authored or empty IOR extension to the existing independently authored animation-and-maps fixture.</summary>
    /// <param name="ior">The exact value to encode, or null for an empty extension using the default.</param>
    /// <returns>Original geometry and image payload with a required material IOR extension.</returns>
    private static byte[] Fixture(float? ior) => RewriteJson(FixtureWithoutIor(), json =>
    {
        json["extensionsUsed"]!.AsArray().Add((JsonNode)JsonValue.Create(Extension)!);
        json["extensionsRequired"]!.AsArray().Add((JsonNode)JsonValue.Create(Extension)!);
        var extension = new JsonObject();
        if (ior.HasValue) extension["ior"] = ior.Value;
        json["materials"]![0]!["extensions"]![Extension] = extension;
    });

    /// <summary>Adds independent specular color and strength factors to the existing seven-map fixture without an IOR declaration.</summary>
    /// <returns>An animated baseline GLB whose prior native behavior remains the default-IOR path.</returns>
    private static byte[] FixtureWithoutIor() => RewriteJson(NativeGlbTextureTransformTests.TextureTransformGlb(), json =>
    {
        var specular = json["materials"]![0]!["extensions"]!["KHR_materials_specular"]!.AsObject();
        specular["specularFactor"] = 0.4f;
        specular["specularColorFactor"] = JsonNode.Parse("[0.2,0.65,0.95]");
    });

    /// <summary>Changes only fixture JSON while preserving original accessor/image bytes and GLB alignment.</summary>
    /// <param name="bytes">The self-contained fixture's complete original container.</param>
    /// <param name="change">The bounded material or required-extension mutation.</param>
    /// <returns>A padded GLB with exact corrected lengths and unchanged binary views.</returns>
    private static byte[] RewriteJson(byte[] bytes, Action<JsonObject> change)
    {
        var previousLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12)));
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
}
