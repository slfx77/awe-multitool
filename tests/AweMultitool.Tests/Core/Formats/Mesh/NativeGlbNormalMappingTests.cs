using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks normal-map fidelity through application preparation and export without inventing source tangents.</summary>
/// <remarks>Portable admission covers source geometry and animation. Windows material admission and shader output require separate renderer checks.</remarks>
public sealed class NativeGlbNormalMappingTests
{
    private const string NormalPng = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAGElEQVR4nGM40PDuf8OBd/8ZHEAMh3f/AWoQC7Wge7wcAAAAAElFTkSuQmCC";
    private static readonly float[] TranslationTimes = [0, 2];
    private static readonly float[] TranslationValues = [0, 0, 0, 2, 0, 0];

    /// <summary>Both preparation routes preserve independent normal coordinates, missing tangents and an executable transform clip.</summary>
    /// <param name="throughFileBuilder">Whether to prepare through the application file builder or its retained-byte import seam.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreparationRetainsNormalMappingAndAnimation(bool throughFileBuilder)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "animated normal mapping.glb");
        var bytes = NormalMappedGlb();
        var token = TestContext.Current.CancellationToken;
        ModelPreviewPreparation prepared;
        if (throughFileBuilder)
        {
            File.WriteAllBytes(path, bytes);
            prepared = ModelPreviewBuilder.Prepare(new ModelPreviewRequest(ModelSource.Glb, path, "normal mapping"),
                cancellationToken: token);
        }
        else prepared = ModelPreviewPreparation.FromGlb(bytes, "normal mapping", path, token);

        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Null(prepared.Document);
        Assert.Equal(1, prepared.Triangles);
        Assert.Equal(bytes, prepared.GetGlb(token).Glb);
        Assert.Equal(bytes, prepared.GetExportGlb(token).Glb);
        Assert.Equal(SHA256.HashData(bytes), prepared.SourceGlbSha256.ToArray());
        var scene = Assert.IsType<SceneDocument>(prepared.SharedScene);
        Assert.Equal(path, scene.SourceIdentity);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, true, out var reason, token), reason);
        AssertNormalMapping(scene);
        AssertAnimation(scene, token);
    }

    /// <summary>Selected prepared and deferred exports retain authored GLB bytes, map coordinates and animation.</summary>
    /// <param name="deferred">Whether the registered operation prepares the source rather than reusing an owned preview.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectedExportPreservesOriginalNormalMappingBytes(bool deferred)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "selected.glb");
        var bytes = NormalMappedGlb();
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, bytes, token);
        var source = new ModelPreviewRequest(ModelSource.Glb, path, "selected normal mapping");
        var destination = Path.Combine(directory.Root, "export");
        ModelExportRequest request;
        if (deferred) request = new ModelExportRequest(source, null, destination, "selected");
        else
        {
            var prepared = ModelPreviewBuilder.Prepare(source, cancellationToken: token);
            AssertNormalMapping(Assert.IsType<SceneDocument>(prepared.SharedScene));
            request = new ModelExportRequest(prepared, destination, "selected");
            await File.WriteAllBytesAsync(path, new byte[] { 1, 2, 3 }, token);
        }

        var result = await AweOperations.ExportModelAsync(request, token);

        Assert.Equal(1, result.Triangles);
        Assert.Equal(Path.Combine(destination, "selected.glb"), result.OutputPath);
        var exported = await File.ReadAllBytesAsync(result.OutputPath!, token);
        Assert.Equal(bytes, exported);
        var inspected = ModelPreviewPreparation.FromGlb(exported, "exported selection", result.OutputPath, token);
        Assert.Null(inspected.NativeUnsupportedReason);
        var scene = Assert.IsType<SceneDocument>(inspected.SharedScene);
        AssertNormalMapping(scene);
        AssertAnimation(scene, token);
        Assert.Single(Directory.GetFiles(destination));
    }

    /// <summary>Checks the actual imported normal channel and geometry rather than display labels or export syntax.</summary>
    /// <param name="scene">The application's imported shared scene.</param>
    private static void AssertNormalMapping(SceneDocument scene)
    {
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Null(primitive.Tangents);
        var materialIndex = Assert.IsType<int>(primitive.MaterialIndex);
        Assert.Equal(0, materialIndex);
        var material = scene.Materials[materialIndex];
        Assert.False(material.Unlit);
        Assert.True(material.DoubleSided);
        Assert.Equal(SceneLightingModel.MetallicRoughness, material.LightingModel);
        Assert.Equal(0.65f, material.NormalScale);
        var normal = Assert.IsType<SceneTextureBinding>(material.NormalTexture);
        Assert.Equal(1, normal.TextureCoordinateSet);
        Assert.Equal(Convert.FromBase64String(NormalPng), scene.Images[normal.ImageIndex].CopyContent());
        Assert.Equal(new SceneSampler(SceneTextureWrap.Repeat, SceneTextureWrap.ClampToEdge,
            SceneTextureFilter.Nearest, SceneTextureFilter.Nearest), scene.Samplers[normal.SamplerIndex]);
        Assert.All(primitive.Vertices, vertex => Assert.Equal(new Vector2(0.5f, 0.5f), vertex.TexCoord));
        var coordinates = Assert.Single(primitive.AdditionalTextureCoordinates);
        Assert.Equal(new[] { Vector2.UnitX, Vector2.Zero, Vector2.One }, coordinates.Values);
    }

    /// <summary>Samples the retained clip to prove the imported normal-mapped geometry remains animated.</summary>
    /// <param name="scene">The exact prepared document.</param>
    /// <param name="cancellationToken">The current test lifetime.</param>
    private static void AssertAnimation(SceneDocument scene, CancellationToken cancellationToken)
    {
        var animation = Assert.Single(scene.Animations);
        Assert.Equal(2f, animation.DurationSeconds);
        var track = Assert.Single(animation.TransformTracks);
        Assert.Equal(SceneTransformProperty.Translation, track.Property);
        Assert.Equal(TranslationTimes, track.Times);
        Assert.Equal(TranslationValues, track.Values);
        var evaluator = new ScenePoseEvaluator(scene, cancellationToken);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, 1024 * 1024, cancellationToken);
        evaluator.EvaluateClip(pose, 0, 1f, cancellationToken);
        Assert.Equal(1f, pose.WorldMatrices.Span[track.NodeIndex].M41, 5);
        Assert.Equal(0f, pose.GetWorldPositions(0).ToArray().Min(position => position.X), 5);
    }

    /// <summary>Provides a bounded independent GLB fixture for tests and actual application native-viewer checks.</summary>
    /// <returns>A lit triangle with mirrored UV1 normal mapping, no tangents, an embedded four-texel normal map and a two-second translation.</returns>
    internal static byte[] NormalMappedGlb()
    {
        using var payload = new MemoryStream();
        using var writer = new BinaryWriter(payload, Encoding.UTF8, leaveOpen: true);
        var views = new JsonArray();
        AddFloats(writer, views, [-1, -1, 0, 1, -1, 0, 0, 1, 0]);
        AddFloats(writer, views, [0, 0, 1, 0, 0, 1, 0, 0, 1]);
        AddFloats(writer, views, [0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f]);
        AddFloats(writer, views, [1, 0, 0, 0, 1, 1]);
        AddFloats(writer, views, [0, 2]);
        AddFloats(writer, views, [0, 0, 0, 2, 0, 0]);
        AddBytes(writer, views, [0, 0, 1, 0, 2, 0]);
        AddBytes(writer, views, Convert.FromBase64String(NormalPng));
        var binary = payload.ToArray();
        var json = JsonNode.Parse("""
            {
              "asset":{"version":"2.0"},
              "scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"name":"moving triangle","mesh":0}],
              "meshes":[{"primitives":[{"attributes":{"POSITION":0,"NORMAL":1,"TEXCOORD_0":2,"TEXCOORD_1":3},"indices":6,"material":0}]}],
              "materials":[{"name":"normal mapped","doubleSided":true,
                "pbrMetallicRoughness":{"baseColorFactor":[0.6,0.6,0.6,1],"metallicFactor":0,"roughnessFactor":0.8},
                "normalTexture":{"index":0,"texCoord":1,"scale":0.65}}],
              "textures":[{"source":0,"sampler":0}],
              "samplers":[{"wrapS":10497,"wrapT":33071,"minFilter":9728,"magFilter":9728}],
              "images":[{"bufferView":7,"mimeType":"image/png"}],
              "animations":[{"name":"translate","samplers":[{"input":4,"output":5,"interpolation":"LINEAR"}],
                "channels":[{"sampler":0,"target":{"node":0,"path":"translation"}}]}],
              "buffers":[{"byteLength":0}],
              "accessors":[
                {"bufferView":0,"componentType":5126,"count":3,"type":"VEC3","min":[-1,-1,0],"max":[1,1,0]},
                {"bufferView":1,"componentType":5126,"count":3,"type":"VEC3"},
                {"bufferView":2,"componentType":5126,"count":3,"type":"VEC2"},
                {"bufferView":3,"componentType":5126,"count":3,"type":"VEC2"},
                {"bufferView":4,"componentType":5126,"count":2,"type":"SCALAR","min":[0],"max":[2]},
                {"bufferView":5,"componentType":5126,"count":2,"type":"VEC3"},
                {"bufferView":6,"componentType":5123,"count":3,"type":"SCALAR"}]
            }
            """)!.AsObject();
        json["buffers"]![0]!["byteLength"] = binary.Length;
        json["bufferViews"] = views;
        var encoded = Encoding.UTF8.GetBytes(json.ToJsonString());
        var jsonLength = (encoded.Length + 3) & ~3;
        var binaryLength = (binary.Length + 3) & ~3;
        using var glb = new MemoryStream();
        using var output = new BinaryWriter(glb, Encoding.UTF8, leaveOpen: true);
        output.Write(0x46546C67u); output.Write(2u); output.Write(28 + jsonLength + binaryLength);
        output.Write(jsonLength); output.Write(0x4E4F534Au); output.Write(encoded);
        while (glb.Position % 4 != 0) output.Write((byte)0x20);
        output.Write(binaryLength); output.Write(0x004E4942u); output.Write(binary);
        while (glb.Position % 4 != 0) output.Write((byte)0);
        return glb.ToArray();
    }

    /// <summary>Writes an aligned little-endian float accessor and records its exact buffer view.</summary>
    /// <param name="writer">The owned fixture binary writer.</param>
    /// <param name="views">The corresponding JSON view array.</param>
    /// <param name="values">The authored values in accessor order.</param>
    private static void AddFloats(BinaryWriter writer, JsonArray views, float[] values)
    {
        var offset = writer.BaseStream.Position;
        foreach (var value in values) writer.Write(value);
        views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = values.Length * 4 });
    }

    /// <summary>Aligns an index or image payload without including padding in its recorded view.</summary>
    /// <param name="writer">The owned fixture binary writer.</param>
    /// <param name="views">The corresponding JSON view array.</param>
    /// <param name="bytes">The authored index or encoded-image bytes.</param>
    private static void AddBytes(BinaryWriter writer, JsonArray views, byte[] bytes)
    {
        while (writer.BaseStream.Position % 4 != 0) writer.Write((byte)0);
        var offset = writer.BaseStream.Position;
        writer.Write(bytes);
        views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = bytes.Length });
    }
}
