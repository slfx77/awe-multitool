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

/// <summary>Checks per-map transforms through actual application GLB preparation, native admission and original-byte export.</summary>
public sealed class NativeGlbTextureTransformTests
{
    private const string Extension = "KHR_texture_transform";
    private static readonly int[] TriangleIndices = [0, 1, 2];

    /// <summary>Required texture transforms import independently without baking UVs or changing animated geometry.</summary>
    /// <param name="throughFileBuilder">Whether the application reads its file or adopts already retained source bytes.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreparationPreservesIndependentTransformsGeometryAndSourceIdentity(bool throughFileBuilder)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "transformed maps.glb");
        var bytes = TextureTransformGlb();
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, bytes, token);
        var prepared = throughFileBuilder
            ? ModelPreviewBuilder.Prepare(new ModelPreviewRequest(ModelSource.Glb, path, "transformed maps"),
                cancellationToken: token)
            : ModelPreviewPreparation.FromGlb(bytes, "transformed maps", path, token);

        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Null(prepared.Document);
        Assert.Equal(1, prepared.Triangles);
        Assert.Equal(SHA256.HashData(bytes), prepared.SourceGlbSha256.ToArray());
        Assert.Equal(bytes, prepared.GetGlb(token).Glb);
        Assert.Same(prepared.GetGlb(token).Glb, prepared.GetExportGlb(token).Glb);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(path, scene.SourceIdentity);
        AssertTransformsAndGeometry(scene, token);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, true, out var reason, token), reason);

        // Encoded-image copies are caller-owned; their mutation cannot alter the prepared image or original export.
        var image = Assert.Single(scene.Images);
        var originalImage = image.CopyContent();
        var mutableCopy = image.CopyContent();
        mutableCopy.AsSpan().Clear();
        Assert.Equal(originalImage, image.CopyContent());
        Assert.Equal(bytes, prepared.GetExportGlb(token).Glb);
    }

    /// <summary>Prepared and deferred registered exports preserve the exact authored transform extension and binary payload.</summary>
    /// <param name="deferred">Whether the operation prepares its captured source or uses the retained selected preview.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectedExportRetainsOriginalBytesAndTransformedBindings(bool deferred)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "selected.glb");
        var bytes = TextureTransformGlb();
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, bytes, token);
        var source = new ModelPreviewRequest(ModelSource.Glb, path, "selected transform");
        var destination = Path.Combine(directory.Root, "export");
        ModelExportRequest request;
        if (deferred) request = new ModelExportRequest(source, null, destination, "selected");
        else
        {
            var prepared = ModelPreviewBuilder.Prepare(source, cancellationToken: token);
            AssertTransformsAndGeometry(Assert.IsType<ModelDocument>(prepared.SharedScene), token);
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
        AssertTransformsAndGeometry(Assert.IsType<ModelDocument>(reopened.SharedScene), token);
        Assert.Single(Directory.GetFiles(destination));
    }

    /// <summary>An override selects an existing domain even when the unused outer binding names an absent domain.</summary>
    [Fact]
    public void CoordinateOverrideControlsNativeAdmissionWithoutRewritingOuterBinding()
    {
        var bytes = RewriteJson(TextureTransformGlb(), json =>
            json["materials"]![0]!["pbrMetallicRoughness"]!["baseColorTexture"]!["texCoord"] = 7);
        var token = TestContext.Current.CancellationToken;
        var prepared = ModelPreviewPreparation.FromGlb(bytes, "override", "override.glb", token);
        Assert.Null(prepared.NativeUnsupportedReason);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        var materialIndex = Assert.IsType<int>(Assert.Single(Assert.Single(scene.Meshes).Primitives).MaterialIndex);
        var binding = Assert.IsType<SceneTextureBinding>(scene.Materials[materialIndex].Texture);
        Assert.Equal(7, binding.TextureCoordinateSet);
        Assert.Equal(1, binding.EffectiveTextureCoordinateSet);
        Assert.Equal(1, Assert.IsType<SceneTextureTransform>(binding.Transform).TextureCoordinateOverride);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, true, out var reason, token), reason);
        Assert.Same(bytes, prepared.GetExportGlb(token).Glb);
    }

    /// <summary>Malformed transform data fails preparation instead of creating a native scene or a capability fallback.</summary>
    /// <param name="member">The malformed extension member.</param>
    /// <param name="value">JSON whose shape or index domain violates the transform contract.</param>
    [Theory]
    [InlineData("offset", "[0]")]
    [InlineData("scale", "[1,1,1]")]
    [InlineData("rotation", "\"invalid\"")]
    [InlineData("texCoord", "-1")]
    public void MalformedTransformsRemainInputFailures(string member, string value)
    {
        var bytes = RewriteJson(TextureTransformGlb(), json =>
            json["materials"]![0]!["pbrMetallicRoughness"]!["baseColorTexture"]!["extensions"]![Extension]![member] =
                JsonNode.Parse(value));
        Assert.Throws<InvalidDataException>(() => ModelPreviewPreparation.FromGlb(bytes, "malformed", null,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Newly supported transforms do not conceal unrelated required capabilities or lose their original fallback bytes.</summary>
    [Fact]
    public void UnknownRequiredExtensionStillHasExplicitFallback()
    {
        const string unsupported = "MULTITOOL_unknown_required";
        var bytes = RewriteJson(TextureTransformGlb(), json =>
        {
            json["extensionsUsed"]!.AsArray().Add(JsonValue.Create(unsupported));
            json["extensionsRequired"]!.AsArray().Add(JsonValue.Create(unsupported));
            json["extensions"] = new JsonObject { [unsupported] = new JsonObject() };
        });
        var token = TestContext.Current.CancellationToken;
        var prepared = ModelPreviewPreparation.FromGlb(bytes, "unsupported", null, token);
        Assert.Null(prepared.SharedScene);
        Assert.NotNull(prepared.NativeUnsupportedReason);
        Assert.Contains(unsupported, prepared.NativeUnsupportedReason, StringComparison.Ordinal);
        Assert.Equal(SHA256.HashData(bytes), prepared.SourceGlbSha256.ToArray());
        Assert.Same(bytes, prepared.GetExportGlb(token).Glb);
    }

    /// <summary>Checks all seven map occurrences, unchanged UV arrays and a real sampled translation.</summary>
    /// <param name="scene">The document returned by the actual application preparation path.</param>
    /// <param name="cancellationToken">The current test lifetime used by pose evaluation.</param>
    private static void AssertTransformsAndGeometry(ModelDocument scene, CancellationToken cancellationToken)
    {
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Equal(0, primitive.MaterialIndex);
        Assert.Equal(TriangleIndices, primitive.Indices);
        Assert.Equal(new[] { new Vector3(-1, -1, 0), new Vector3(1, -1, 0), new Vector3(0, 1, 0) },
            primitive.Vertices.Select(vertex => vertex.Position));
        Assert.All(primitive.Vertices, vertex => Assert.Equal(new Vector2(0.5f, 0.5f), vertex.TexCoord));
        Assert.Equal(new[] { Vector2.UnitX, Vector2.Zero, Vector2.One },
            Assert.Single(primitive.AdditionalTextureCoordinates).Values);
        Assert.All(primitive.Vertices, vertex => Assert.Equal(Vector3.UnitZ, vertex.Normal));
        Assert.Null(primitive.Tangents);
        var material = scene.Materials[Assert.IsType<int>(primitive.MaterialIndex)];
        Assert.False(material.Unlit);
        Assert.Equal(0.65f, material.NormalScale);
        AssertBinding(material.Texture, new Vector2(0.25f, 0.5f), new Vector2(2, 3), MathF.PI / 2, 0, 1);
        AssertBinding(material.NormalTexture, new Vector2(-0.5f, 0.125f), new Vector2(-1, 2), 0, 1, 0);
        AssertBinding(material.MetallicRoughnessTexture, new Vector2(0.125f, 0.25f), new Vector2(0.5f, 1), 0.25f, 1);
        AssertBinding(material.OcclusionTexture, new Vector2(0.375f, 0.5f), new Vector2(1.5f, 0.5f), -0.25f, 1);
        AssertBinding(material.EmissiveTexture, new Vector2(0.5f, 0.75f), new Vector2(0.25f, 1.5f), 0.5f, 1);
        AssertBinding(material.SpecularTexture, new Vector2(0.75f, 0.125f), new Vector2(2, 0.25f), -0.5f, 1);
        AssertBinding(material.SpecularColorTexture, new Vector2(0.875f, 0.625f), new Vector2(0.75f, 2), 0.75f, 1);
        Assert.Equal(2f, Assert.Single(scene.Animations).DurationSeconds);
        var evaluator = new ScenePoseEvaluator(scene, cancellationToken);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, 1024 * 1024, cancellationToken);
        evaluator.EvaluateClip(pose, 0, 1f, cancellationToken);
        Assert.Equal(new[] { new Vector3(0, -1, 0), new Vector3(2, -1, 0), new Vector3(1, 1, 0) },
            pose.GetWorldPositions(0).ToArray());
    }

    /// <summary>Checks authored coordinate identity separately from the effective domain and per-map affine parameters.</summary>
    /// <param name="value">The actual material slot.</param>
    /// <param name="offset">Expected final translation.</param>
    /// <param name="scale">Expected independent U/V scales.</param>
    /// <param name="rotation">Expected rotation in radians.</param>
    /// <param name="coordinateSet">Expected outer texture-info domain.</param>
    /// <param name="coordinateOverride">Expected optional extension domain.</param>
    private static void AssertBinding(SceneTextureBinding? value, Vector2 offset, Vector2 scale, float rotation,
        int coordinateSet, int? coordinateOverride = null)
    {
        var binding = Assert.IsType<SceneTextureBinding>(value);
        Assert.Equal(0, binding.ImageIndex);
        Assert.Equal(0, binding.SamplerIndex);
        Assert.Equal(coordinateSet, binding.TextureCoordinateSet);
        Assert.Equal(coordinateOverride ?? coordinateSet, binding.EffectiveTextureCoordinateSet);
        var transform = Assert.IsType<SceneTextureTransform>(binding.Transform);
        Assert.Equal(offset, transform.Offset);
        Assert.Equal(scale, transform.Scale);
        Assert.Equal(rotation, transform.Rotation);
        Assert.Equal(coordinateOverride, transform.TextureCoordinateOverride);
    }

    /// <summary>Creates an animated native capture fixture with seven independently transformed occurrences of one embedded image.</summary>
    /// <returns>An aligned self-contained GLB retaining the original fixture's positions, normal map and both UV domains.</returns>
    internal static byte[] TextureTransformGlb() => RewriteJson(NativeGlbNormalMappingTests.NormalMappedGlb(), json =>
    {
        json["extensionsUsed"] = new JsonArray(Extension, "KHR_materials_specular");
        json["extensionsRequired"] = new JsonArray(Extension, "KHR_materials_specular");
        var material = json["materials"]![0]!.AsObject();
        var pbr = material["pbrMetallicRoughness"]!.AsObject();
        pbr["baseColorTexture"] = Binding(0, "[0.25,0.5]", "[2,3]", MathF.PI / 2, 1);
        pbr["metallicRoughnessTexture"] = Binding(1, "[0.125,0.25]", "[0.5,1]", 0.25f);
        material["normalTexture"] = Binding(1, "[-0.5,0.125]", "[-1,2]", 0, 0);
        material["normalTexture"]!["scale"] = 0.65f;
        material["occlusionTexture"] = Binding(1, "[0.375,0.5]", "[1.5,0.5]", -0.25f);
        material["emissiveTexture"] = Binding(1, "[0.5,0.75]", "[0.25,1.5]", 0.5f);
        material["emissiveFactor"] = new JsonArray(0.1f, 0.2f, 0.3f);
        material["extensions"] = new JsonObject
        {
            ["KHR_materials_specular"] = new JsonObject
            {
                ["specularTexture"] = Binding(1, "[0.75,0.125]", "[2,0.25]", -0.5f),
                ["specularColorTexture"] = Binding(1, "[0.875,0.625]", "[0.75,2]", 0.75f)
            }
        };
    });

    /// <summary>Authors one independent texture-info occurrence without using the importer or exporter under test.</summary>
    /// <param name="coordinateSet">The outer coordinate index.</param>
    /// <param name="offset">Two-component JSON translation.</param>
    /// <param name="scale">Two-component JSON scale.</param>
    /// <param name="rotation">Rotation in radians.</param>
    /// <param name="coordinateOverride">Optional effective coordinate index.</param>
    /// <returns>The texture-info JSON object with its own transform extension.</returns>
    private static JsonObject Binding(int coordinateSet, string offset, string scale, float rotation, int? coordinateOverride = null)
    {
        var transform = new JsonObject
        {
            ["offset"] = JsonNode.Parse(offset),
            ["scale"] = JsonNode.Parse(scale),
            ["rotation"] = rotation
        };
        if (coordinateOverride.HasValue) transform["texCoord"] = coordinateOverride.Value;
        return new JsonObject
        {
            ["index"] = 0,
            ["texCoord"] = coordinateSet,
            ["extensions"] = new JsonObject { [Extension] = transform }
        };
    }

    /// <summary>Rewrites only JSON metadata while preserving the original accessor and embedded-image payload bytes.</summary>
    /// <param name="bytes">The small independent GLB fixture.</param>
    /// <param name="change">The bounded JSON transformation being exercised.</param>
    /// <returns>A padded GLB with corrected lengths and unchanged binary views.</returns>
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
