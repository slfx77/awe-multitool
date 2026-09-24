using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks strip and fan admission at AWE's production native-preview and original-export boundary.</summary>
public sealed class NativeGlbTopologyPreparationTests
{
    /// <summary>Indexed strips and fans produce an admitted native scene while registered export preserves the original topology bytes.</summary>
    /// <param name="mode">The authored glTF TRIANGLE_STRIP or TRIANGLE_FAN primitive mode.</param>
    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public async Task IndexedStripAndFanAdmitNativePreviewAndExportOriginalBytes(int mode)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = CreateGlb(mode);
        var name = mode == 5 ? "indexed-strip" : "indexed-fan";
        var identity = "fixture:" + name + ".glb";
        var prepared = ModelPreviewPreparation.FromGlb(bytes, name, identity, token);

        Assert.Null(prepared.Document);
        Assert.Null(prepared.NativeUnsupportedReason);
        var scene = Assert.IsType<ModelDocument>(prepared.SharedScene);
        Assert.Equal(identity, scene.SourceIdentity);
        Assert.Equal(2, prepared.Triangles);
        Assert.True(NativeGlbAdmission.TryAdmit(scene, null, false, out var reason, token), reason);
        Assert.Null(reason);
        Assert.Same(bytes, prepared.GetGlb(token).Glb);
        Assert.Same(bytes, prepared.GetExportGlb(token).Glb);

        using var output = new ModelExportTestDirectory();
        var result = await AweOperations.ExportModelAsync(new ModelExportRequest(prepared, output.Root, name), token);

        Assert.Equal(2, result.Triangles);
        Assert.Equal(Path.Combine(output.Root, name + ".glb"), result.OutputPath);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(result.OutputPath!, token));
        Assert.Same(scene, prepared.SharedScene);
        Assert.Same(bytes, prepared.GetExportGlb(token).Glb);
    }

    /// <summary>Authors a tiny self-contained indexed quad without relying on an exporter that already expands its topology.</summary>
    /// <param name="mode">The original glTF strip or fan mode retained in the source JSON.</param>
    /// <returns>A complete aligned GLB with four positions, normals and unsigned-short indices.</returns>
    private static byte[] CreateGlb(int mode)
    {
        var binary = new byte[104];
        ReadOnlySpan<float> positions = [0, 0, 0, 1, 0, 0, 0, 1, 0, 1, 1, 0];
        for (var component = 0; component < positions.Length; component++)
            BinaryPrimitives.WriteSingleLittleEndian(binary.AsSpan(component * sizeof(float)), positions[component]);
        for (var vertex = 0; vertex < 4; vertex++)
            BinaryPrimitives.WriteSingleLittleEndian(binary.AsSpan(48 + vertex * 12 + 8), 1);
        ReadOnlySpan<ushort> indices = mode == 5 ? [0, 1, 2, 3] : [0, 1, 3, 2];
        for (var index = 0; index < indices.Length; index++)
            BinaryPrimitives.WriteUInt16LittleEndian(binary.AsSpan(96 + index * sizeof(ushort)), indices[index]);
        var root = JsonNode.Parse("""
            {"asset":{"version":"2.0"},"scene":0,
             "scenes":[{"name":"quad","nodes":[0]}],"nodes":[{"name":"quad","mesh":0}],
             "meshes":[{"primitives":[{"attributes":{"POSITION":0,"NORMAL":1},"indices":2,"material":0,"mode":5}]}],
             "extensionsUsed":["KHR_materials_unlit"],
             "materials":[{"name":"unlit","extensions":{"KHR_materials_unlit":{}}}],
             "buffers":[{"byteLength":104}],
             "bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":48},
                            {"buffer":0,"byteOffset":48,"byteLength":48},
                            {"buffer":0,"byteOffset":96,"byteLength":8}],
             "accessors":[{"bufferView":0,"componentType":5126,"count":4,"type":"VEC3","min":[0,0,0],"max":[1,1,0]},
                          {"bufferView":1,"componentType":5126,"count":4,"type":"VEC3"},
                          {"bufferView":2,"componentType":5123,"count":4,"type":"SCALAR"}]}
            """)!.AsObject();
        root["meshes"]![0]!["primitives"]![0]!["mode"] = mode;
        var json = Encoding.UTF8.GetBytes(root.ToJsonString());
        var jsonLength = (json.Length + 3) & ~3;
        var glb = new byte[28 + jsonLength + binary.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(glb, 0x46546c67);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(glb.AsSpan(8), glb.Length);
        BinaryPrimitives.WriteInt32LittleEndian(glb.AsSpan(12), jsonLength);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(16), 0x4e4f534a);
        glb.AsSpan(20, jsonLength).Fill((byte)' ');
        json.CopyTo(glb, 20);
        BinaryPrimitives.WriteInt32LittleEndian(glb.AsSpan(20 + jsonLength), binary.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(24 + jsonLength), 0x004e4942);
        binary.CopyTo(glb, 28 + jsonLength);
        return glb;
    }
}
