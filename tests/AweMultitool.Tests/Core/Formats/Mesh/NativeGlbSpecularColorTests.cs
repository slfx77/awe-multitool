using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks colored specular fidelity through the actual application preparation and selected-export paths.</summary>
public sealed class NativeGlbSpecularColorTests
{
    private const string StrengthPng = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAYAAAD0In+KAAAAEUlEQVR4nGP4z8CgwPCf4QAADF4C38kw5kYAAAAASUVORK5CYII=";
    private const string ColorPng = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAYAAAD0In+KAAAAEUlEQVR4nGOQu+T23yj0/38AEhoEu2V7TPIAAAAASUVORK5CYII=";

    /// <summary>A required colored-specular extension prepares natively with independent strength and color interpretation.</summary>
    [Fact]
    public void PreparationRetainsIndependentSpecularFactorsImagesSamplersAndCoordinates()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "colored specular.glb");
        var bytes = Fixture();
        File.WriteAllBytes(path, bytes);
        var token = TestContext.Current.CancellationToken;
        var prepared = ModelPreviewBuilder.Prepare(new ModelPreviewRequest(ModelSource.Glb, path, "source label"),
            cancellationToken: token);

        Assert.Null(prepared.NativeUnsupportedReason);
        Assert.Null(prepared.Document);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(path, scene.SourceIdentity);
        Assert.Equal(SHA256.HashData(bytes), prepared.SourceGlbSha256.ToArray());
        Assert.Equal(1, prepared.Triangles);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, false, out var reason, token), reason);
        AssertSpecular(scene);
    }

    /// <summary>Selected prepared and deferred exports preserve authored GLB bytes and the independently bound specular channels.</summary>
    /// <param name="deferred">Whether the registered operation prepares its captured source or uses an already prepared selection.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectedExportPreservesColoredSpecularWithoutReencoding(bool deferred)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "selected.glb");
        var bytes = Fixture();
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllBytesAsync(path, bytes, token);
        var source = new ModelPreviewRequest(ModelSource.Glb, path, "selected colored material");
        var destination = Path.Combine(directory.Root, "export");
        ModelExportRequest request;
        if (deferred)
        {
            request = new ModelExportRequest(source, null, destination, "selected");
        }
        else
        {
            var prepared = ModelPreviewBuilder.Prepare(source, cancellationToken: token);
            AssertSpecular(Assert.IsType<ModelDocument>(prepared.SharedScene));
            request = new ModelExportRequest(prepared, destination, "selected");
            // A selected preview already owns the authored bytes; later disk changes cannot alter that export.
            await File.WriteAllBytesAsync(path, new byte[] { 1, 2, 3 }, token);
        }

        var result = await AweOperations.ExportModelAsync(request, token);
        Assert.Equal(1, result.Triangles);
        Assert.Equal(Path.Combine(destination, "selected.glb"), result.OutputPath);
        var exported = await File.ReadAllBytesAsync(result.OutputPath!, token);
        Assert.Equal(bytes, exported);
        var inspected = ModelPreviewPreparation.FromGlb(exported, "exported selection", result.OutputPath, token);
        Assert.Null(inspected.NativeUnsupportedReason);
        AssertSpecular(Assert.IsType<ModelDocument>(inspected.SharedScene));
        Assert.Single(Directory.GetFiles(destination));
    }

    /// <summary>Checks authored color, alpha-strength and per-slot sampling without relying on texture display names.</summary>
    /// <param name="scene">The application's imported shared scene.</param>
    private static void AssertSpecular(ModelDocument scene)
    {
        var primitive = Assert.Single(Assert.Single(scene.Meshes).Primitives);
        Assert.Equal(0, primitive.MaterialIndex);
        var material = scene.Materials[Assert.IsType<int>(primitive.MaterialIndex)];
        Assert.False(material.Unlit);
        Assert.Equal(new Vector3(0.2f, 0.65f, 0.95f), material.SpecularColorFactor);
        Assert.Equal(0.4f, material.SpecularFactor);
        var strength = Assert.IsType<SceneTextureBinding>(material.SpecularTexture);
        var color = Assert.IsType<SceneTextureBinding>(material.SpecularColorTexture);
        Assert.NotEqual(strength.ImageIndex, color.ImageIndex);
        Assert.Equal(Convert.FromBase64String(StrengthPng), scene.Images[strength.ImageIndex].CopyContent());
        Assert.Equal(Convert.FromBase64String(ColorPng), scene.Images[color.ImageIndex].CopyContent());
        Assert.Equal(1, strength.TextureCoordinateSet);
        Assert.Equal(2, color.TextureCoordinateSet);
        Assert.Equal(new SceneSampler(SceneTextureWrap.Repeat, SceneTextureWrap.Repeat,
            SceneTextureFilter.Nearest, SceneTextureFilter.Nearest), scene.Samplers[strength.SamplerIndex]);
        Assert.Equal(new SceneSampler(SceneTextureWrap.ClampToEdge, SceneTextureWrap.ClampToEdge,
            SceneTextureFilter.Linear, SceneTextureFilter.Linear), scene.Samplers[color.SamplerIndex]);
        Assert.Equal(2, primitive.AdditionalTextureCoordinates.Count);
        Assert.All(primitive.AdditionalTextureCoordinates[0].Values, value => Assert.Equal(new Vector2(0.25f, 0.5f), value));
        Assert.All(primitive.AdditionalTextureCoordinates[1].Values, value => Assert.Equal(new Vector2(0.75f, 0.5f), value));
    }

    /// <summary>Authors a small self-contained GLB directly, independently of the exporter under test.</summary>
    /// <returns>One lit triangle with separate two-texel strength-alpha and color-RGB images.</returns>
    private static byte[] Fixture()
    {
        using var payload = new MemoryStream();
        using var writer = new BinaryWriter(payload, Encoding.UTF8, leaveOpen: true);
        var views = new JsonArray();
        AddFloats(writer, views, [-1, -1, 0, 1, -1, 0, 0, 1, 0]);
        AddFloats(writer, views, [0, 0, 1, 0, 0, 1, 0, 0, 1]);
        AddFloats(writer, views, [0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f]);
        AddFloats(writer, views, [0.25f, 0.5f, 0.25f, 0.5f, 0.25f, 0.5f]);
        AddFloats(writer, views, [0.75f, 0.5f, 0.75f, 0.5f, 0.75f, 0.5f]);
        AddBytes(writer, views, [0, 0, 1, 0, 2, 0]);
        AddBytes(writer, views, Convert.FromBase64String(StrengthPng));
        AddBytes(writer, views, Convert.FromBase64String(ColorPng));
        var binary = payload.ToArray();
        var json = JsonNode.Parse("""
            {
              "asset":{"version":"2.0"},
              "extensionsUsed":["KHR_materials_specular"],
              "extensionsRequired":["KHR_materials_specular"],
              "scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"mesh":0}],
              "meshes":[{"primitives":[{"attributes":{"POSITION":0,"NORMAL":1,"TEXCOORD_0":2,"TEXCOORD_1":3,"TEXCOORD_2":4},"indices":5,"material":0}]}],
              "materials":[{"name":"colored specular","pbrMetallicRoughness":{"baseColorFactor":[0.04,0.04,0.04,1],"metallicFactor":0,"roughnessFactor":0.25},
                "extensions":{"KHR_materials_specular":{"specularFactor":0.4,"specularColorFactor":[0.2,0.65,0.95],"specularTexture":{"index":0,"texCoord":1},"specularColorTexture":{"index":1,"texCoord":2}}}}],
              "textures":[{"source":0,"sampler":0},{"source":1,"sampler":1}],
              "samplers":[{"wrapS":10497,"wrapT":10497,"minFilter":9728,"magFilter":9728},{"wrapS":33071,"wrapT":33071,"minFilter":9729,"magFilter":9729}],
              "images":[{"bufferView":6,"mimeType":"image/png"},{"bufferView":7,"mimeType":"image/png"}],
              "buffers":[{"byteLength":0}],
              "accessors":[
                {"bufferView":0,"componentType":5126,"count":3,"type":"VEC3","min":[-1,-1,0],"max":[1,1,0]},
                {"bufferView":1,"componentType":5126,"count":3,"type":"VEC3"},
                {"bufferView":2,"componentType":5126,"count":3,"type":"VEC2"},
                {"bufferView":3,"componentType":5126,"count":3,"type":"VEC2"},
                {"bufferView":4,"componentType":5126,"count":3,"type":"VEC2"},
                {"bufferView":5,"componentType":5123,"count":3,"type":"SCALAR"}]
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
    /// <param name="writer">The owned fixture binary writer.</param><param name="views">The corresponding JSON view array.</param>
    /// <param name="values">The authored values in accessor order.</param>
    private static void AddFloats(BinaryWriter writer, JsonArray views, float[] values)
    {
        var offset = writer.BaseStream.Position;
        foreach (var value in values) writer.Write(value);
        views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = values.Length * 4 });
    }

    /// <summary>Aligns an index or image payload without including padding in its recorded view.</summary>
    /// <param name="writer">The owned fixture binary writer.</param><param name="views">The corresponding JSON view array.</param>
    /// <param name="bytes">The authored index or encoded-image bytes.</param>
    private static void AddBytes(BinaryWriter writer, JsonArray views, byte[] bytes)
    {
        while (writer.BaseStream.Position % 4 != 0) writer.Write((byte)0);
        var offset = writer.BaseStream.Position;
        writer.Write(bytes);
        views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = bytes.Length });
    }
}
