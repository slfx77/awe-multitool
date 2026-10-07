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

/// <summary>Checks clearcoat through application preparation, native admission and original-byte selected export.</summary>
public sealed class NativeGlbClearcoatTests
{
    private const string Extension = "KHR_materials_clearcoat";

    /// <summary>Both application entry points preserve independent clearcoat maps, existing animation and source identity.</summary>
    /// <param name="throughFileBuilder">Whether preparation reads the file or adopts the supplied GLB bytes.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreparationRetainsClearcoatAndAdmitsNativeScene(bool throughFileBuilder)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "independent clearcoat.glb");
        var bytes = Fixture();
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, bytes, token);
        var prepared = throughFileBuilder
            ? ModelPreviewBuilder.Prepare(new ModelPreviewRequest(ModelSource.Glb, path, "clearcoat"), cancellationToken: token)
            : ModelPreviewPreparation.FromGlb(bytes, "clearcoat", path, token);

        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Null(prepared.Document);
        Assert.Equal(1, prepared.Triangles);
        Assert.Equal(SHA256.HashData(bytes), prepared.SourceGlbSha256.ToArray());
        Assert.Equal(bytes, prepared.GetGlb(token).Glb);
        Assert.Same(prepared.GetGlb(token).Glb, prepared.GetExportGlb(token).Glb);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(path, scene.SourceIdentity);
        AssertClearcoatAndScene(scene, token);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, true, out var reason, token), reason);
        Assert.True(NativeModelThumbnailAdmission.TryAdmit(prepared, out var thumbnailScene, out var index, out reason, token), reason);
        Assert.Same(scene, thumbnailScene);
        Assert.Equal(scene.DefaultSceneIndex, index);
    }

    /// <summary>Registered export retains the original clearcoat container even after a prepared source file changes.</summary>
    /// <param name="deferred">Whether export prepares its captured source request or uses an already selected preview.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectedExportPreservesOriginalClearcoatBytes(bool deferred)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "selected.glb");
        var bytes = Fixture();
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, bytes, token);
        var source = new ModelPreviewRequest(ModelSource.Glb, path, "selected clearcoat");
        var destination = Path.Combine(directory.Root, "export");
        ModelExportRequest request;
        if (deferred) request = new ModelExportRequest(source, null, destination, "selected");
        else
        {
            var prepared = ModelPreviewBuilder.Prepare(source, cancellationToken: token);
            AssertClearcoatAndScene(Assert.IsType<ModelDocument>(prepared.SharedScene), token);
            request = new ModelExportRequest(prepared, destination, "selected");
            await File.WriteAllTextAsync(path, "source replaced after clearcoat preview preparation", token);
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
        AssertClearcoatAndScene(scene, token);
        Assert.Single(Directory.GetFiles(destination));
    }

    /// <summary>Checks retained values and a real pose sample without repeating the importer's malformed-input matrix.</summary>
    /// <param name="scene">The scene returned by AWE's actual preparation path.</param>
    /// <param name="cancellationToken">The test lifetime used for pose evaluation.</param>
    private static void AssertClearcoatAndScene(ModelDocument scene, CancellationToken cancellationToken)
    {
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        var material = scene.Materials[Assert.IsType<int>(primitive.MaterialIndex)];
        Assert.False(material.Unlit);
        Assert.True(material.HasClearcoat);
        Assert.Equal(SceneLightingModel.MetallicRoughness, material.LightingModel);
        Assert.Equal(.625f, material.ClearcoatFactor);
        Assert.Equal(.375f, material.ClearcoatRoughnessFactor);
        Assert.Equal(-2f, material.ClearcoatNormalScale);
        AssertBinding(material.ClearcoatTexture, 1, 7,
            new SceneTextureTransform(new Vector2(.125f, .25f), new Vector2(2, -1), .5f)
                { TextureCoordinateOverride = 0 });
        AssertBinding(material.ClearcoatRoughnessTexture, 2, 1,
            new SceneTextureTransform(new Vector2(-.5f, .75f), new Vector2(.5f, 3), -.25f));
        AssertBinding(material.ClearcoatNormalTexture, 3, 0,
            new SceneTextureTransform(new Vector2(.875f, .625f), new Vector2(-2, .25f), .75f)
                { TextureCoordinateOverride = 1 });
        Assert.Equal(.65f, material.NormalScale);
        Assert.Equal(.8f, material.RoughnessFactor);
        Assert.Equal(0f, material.MetallicFactor);
        Assert.Equal(new SceneTextureBinding(0, 0)
        {
            TextureCoordinateSet = 1,
            Transform = new SceneTextureTransform(new Vector2(-.5f, .125f), new Vector2(-1, 2))
                { TextureCoordinateOverride = 0 }
        }, material.NormalTexture);
        // The base normal map permits this authored GLB to omit TANGENT while retaining the coat's independent map.
        Assert.Null(primitive.Tangents);
        Assert.All(primitive.Vertices, vertex => Assert.Equal(Vector3.UnitZ, vertex.Normal));
        Assert.Equal(4, scene.Images.Count);
        Assert.Equal(5, scene.Samplers.Count);
        Assert.Equal(new SceneSampler(SceneTextureWrap.ClampToEdge, SceneTextureWrap.MirroredRepeat,
            SceneTextureFilter.Nearest, SceneTextureFilter.Nearest), scene.Samplers[1]);
        Assert.Equal(new SceneSampler(SceneTextureWrap.MirroredRepeat, SceneTextureWrap.Repeat,
            SceneTextureFilter.Linear, SceneTextureFilter.Linear), scene.Samplers[2]);
        Assert.Equal(new SceneSampler(SceneTextureWrap.Repeat, SceneTextureWrap.ClampToEdge,
            SceneTextureFilter.Nearest, SceneTextureFilter.Linear), scene.Samplers[3]);
        Assert.Equal<int>([0, 1, 2], primitive.Indices);
        Assert.Equal(2f, Assert.Single(scene.Animations).DurationSeconds);
        var evaluator = new ScenePoseEvaluator(scene, cancellationToken);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, 1024 * 1024, cancellationToken);
        evaluator.EvaluateClip(pose, 0, 1f, cancellationToken);
        Assert.Equal(new[] { new Vector3(0, -1, 0), new Vector3(2, -1, 0), new Vector3(1, 1, 0) },
            pose.GetWorldPositions(0).ToArray());
    }

    /// <summary>Checks each occurrence's independent resource identity and full coordinate selection.</summary>
    /// <param name="value">The imported clearcoat binding.</param>
    /// <param name="resourceIndex">Its exact authored image and sampler slots.</param>
    /// <param name="coordinateSet">Its original outer coordinate domain.</param>
    /// <param name="transform">Its independently authored transform and optional coordinate override.</param>
    private static void AssertBinding(SceneTextureBinding? value, int resourceIndex, int coordinateSet,
        SceneTextureTransform transform)
    {
        var binding = Assert.IsType<SceneTextureBinding>(value);
        Assert.Equal(resourceIndex, binding.ImageIndex);
        Assert.Equal(resourceIndex, binding.SamplerIndex);
        Assert.Equal(coordinateSet, binding.TextureCoordinateSet);
        Assert.Equal(transform.TextureCoordinateOverride ?? coordinateSet, binding.EffectiveTextureCoordinateSet);
        Assert.Equal(transform, binding.Transform);
    }

    /// <summary>Adds required clearcoat with independent resource slots to an existing animated native GLB fixture.</summary>
    /// <returns>A self-contained GLB retaining original geometry and encoded image bytes.</returns>
    private static byte[] Fixture()
    {
        var bytes = NativeGlbTextureTransformTests.TextureTransformGlb();
        var previousLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12)));
        var json = JsonNode.Parse(Encoding.UTF8.GetString(bytes, 20, previousLength))!.AsObject();
        json["extensionsUsed"]!.AsArray().Add((JsonNode)JsonValue.Create(Extension)!);
        json["extensionsRequired"]!.AsArray().Add((JsonNode)JsonValue.Create(Extension)!);
        var images = json["images"]!.AsArray();
        var textures = json["textures"]!.AsArray();
        for (var index = 1; index <= 3; index++)
        {
            images.Add(images[0]!.DeepClone());
            textures.Add(new JsonObject { ["source"] = index, ["sampler"] = index });
        }
        var samplers = json["samplers"]!.AsArray();
        samplers.Add(JsonNode.Parse("{\"wrapS\":33071,\"wrapT\":33648,\"minFilter\":9728,\"magFilter\":9728}"));
        samplers.Add(JsonNode.Parse("{\"wrapS\":33648,\"wrapT\":10497,\"minFilter\":9729,\"magFilter\":9729}"));
        samplers.Add(JsonNode.Parse("{\"wrapS\":10497,\"wrapT\":33071,\"minFilter\":9728,\"magFilter\":9729}"));
        json["materials"]![0]!["extensions"]![Extension] = JsonNode.Parse("""
            {
              "clearcoatFactor": 0.625,
              "clearcoatRoughnessFactor": 0.375,
              "clearcoatTexture": { "index": 1, "texCoord": 7, "extensions": {
                "KHR_texture_transform": { "offset": [0.125,0.25], "scale": [2,-1], "rotation": 0.5, "texCoord": 0 } } },
              "clearcoatRoughnessTexture": { "index": 2, "texCoord": 1, "extensions": {
                "KHR_texture_transform": { "offset": [-0.5,0.75], "scale": [0.5,3], "rotation": -0.25 } } },
              "clearcoatNormalTexture": { "index": 3, "texCoord": 0, "scale": -2, "extensions": {
                "KHR_texture_transform": { "offset": [0.875,0.625], "scale": [-2,0.25], "rotation": 0.75, "texCoord": 1 } } }
            }
            """);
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
