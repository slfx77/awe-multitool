// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Authors quantized glTF accessors independently of the production model and image writers.</summary>
internal static class NativeGlbMeshQuantizationFixture
{
    /// <summary>Builds one transformed triangle with signed position words, normalized directions and signed normalized UVs.</summary>
    /// <param name="invalidNormal">Whether to violate the integer-normal normalization requirement.</param>
    /// <param name="unsupportedExtension">Whether to declare an unrelated unsupported capability beside valid quantization.</param>
    /// <returns>Complete self-contained GLB bytes, including exact signed endpoints and four-byte vertex alignment.</returns>
    internal static byte[] Create(bool invalidNormal = false, bool unsupportedExtension = false)
    {
        var positions = new byte[24];
        ReadOnlySpan<short> coordinates = [-32768, 0, 0, 32767, 0, 0, 0, 16384, 0];
        for (var vertex = 0; vertex < 3; vertex++)
            for (var component = 0; component < 3; component++)
                BinaryPrimitives.WriteInt16LittleEndian(positions.AsSpan(vertex * 8 + component * 2),
                    coordinates[vertex * 3 + component]);
        // Normal XYZ occupies three bytes plus one pad; tangent W deliberately uses -128, which normalizes to -1.
        byte[] normals = [0, 0, 128, 0, 0, 0, 128, 0, 0, 0, 128, 0];
        byte[] tangents = [127, 0, 0, 128, 127, 0, 0, 128, 127, 0, 0, 128];
        var coordinates0 = new byte[12];
        ReadOnlySpan<short> uv = [-32768, 0, 32767, 0, 0, 32767];
        for (var component = 0; component < uv.Length; component++)
            BinaryPrimitives.WriteInt16LittleEndian(coordinates0.AsSpan(component * 2), uv[component]);
        using var payload = new MemoryStream();
        var views = new JsonArray();
        AddView(payload, views, positions, 8, 34962);
        AddView(payload, views, normals, 4, 34962);
        AddView(payload, views, tangents, 4, 34962);
        AddView(payload, views, coordinates0, 4, 34962);
        AddView(payload, views, [0, 0, 1, 0, 2, 0], null, 34963);
        AddView(payload, views, NativeGlbDdsFixture.FallbackPng);
        var binary = payload.ToArray();
        var root = JsonNode.Parse("""
            {
              "asset":{"version":"2.0"},"scene":1,
              "extensionsUsed":["KHR_materials_unlit","KHR_mesh_quantization"],
              "extensionsRequired":["KHR_mesh_quantization"],
              "scenes":[{"name":"empty"},{"name":"quantized","nodes":[0]}],
              "nodes":[{"name":"placed triangle","mesh":0,"translation":[2,3,4],
                        "scale":[0.000030517578125,0.00006103515625,1]}],
              "meshes":[{"name":"quantized mesh","primitives":[{
                "attributes":{"POSITION":0,"NORMAL":1,"TANGENT":2,"TEXCOORD_0":3},"indices":4,"material":1}]}],
              "materials":[{"name":"unused","extensions":{"KHR_materials_unlit":{}}},
                {"name":"quantized surface","doubleSided":true,"extensions":{"KHR_materials_unlit":{}},
                 "pbrMetallicRoughness":{"baseColorTexture":{"index":0}}}],
              "textures":[{"source":0}],
              "images":[{"name":"authored texture","bufferView":5,"mimeType":"image/png"}],
              "buffers":[{"byteLength":0}],
              "accessors":[
                {"bufferView":0,"componentType":5122,"count":3,"type":"VEC3",
                 "min":[-32768,0,0],"max":[32767,16384,0]},
                {"bufferView":1,"componentType":5120,"normalized":true,"count":3,"type":"VEC3"},
                {"bufferView":2,"componentType":5120,"normalized":true,"count":3,"type":"VEC4"},
                {"bufferView":3,"componentType":5122,"normalized":true,"count":3,"type":"VEC2"},
                {"bufferView":4,"componentType":5123,"count":3,"type":"SCALAR"}]
            }
            """)!.AsObject();
        root["buffers"]![0]!["byteLength"] = binary.Length;
        root["bufferViews"] = views;
        if (invalidNormal) root["accessors"]![1]!["normalized"] = false;
        if (unsupportedExtension)
        {
            root["extensionsUsed"]!.AsArray().Add(JsonValue.Create("MULTITOOL_unknown_quantized_fixture"));
        }
        return Frame(root, binary);
    }

    /// <summary>Appends an exact payload range with glTF alignment and an optional explicitly authored vertex stride.</summary>
    /// <param name="payload">The owned binary chunk.</param><param name="views">Ordered JSON view declarations.</param>
    /// <param name="bytes">The exact source range.</param><param name="stride">The vertex stride, or null for packed data.</param>
    /// <param name="target">An explicit glTF buffer target, or null for an encoded image.</param>
    private static void AddView(Stream payload, JsonArray views, byte[] bytes, int? stride = null, int? target = null)
    {
        while (payload.Position % 4 != 0) payload.WriteByte(0);
        var view = new JsonObject { ["buffer"] = 0, ["byteOffset"] = payload.Position, ["byteLength"] = bytes.Length };
        if (stride is { } step) view["byteStride"] = step;
        if (target is { } usage) view["target"] = usage;
        views.Add(view);
        payload.Write(bytes);
    }

    /// <summary>Writes GLB framing directly without using the production glTF serializer.</summary>
    /// <param name="root">The independently authored metadata.</param><param name="binary">Exact source accessor and image bytes.</param>
    /// <returns>A complete version-two GLB with independently padded JSON and BIN chunks.</returns>
    private static byte[] Frame(JsonObject root, byte[] binary)
    {
        var json = Encoding.UTF8.GetBytes(root.ToJsonString());
        var jsonLength = (json.Length + 3) & ~3;
        var binaryLength = (binary.Length + 3) & ~3;
        var glb = new byte[28 + jsonLength + binaryLength];
        BinaryPrimitives.WriteUInt32LittleEndian(glb, 0x46546c67);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(glb.AsSpan(8), glb.Length);
        BinaryPrimitives.WriteInt32LittleEndian(glb.AsSpan(12), jsonLength);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(16), 0x4e4f534a);
        glb.AsSpan(20, jsonLength).Fill((byte)' ');
        json.CopyTo(glb, 20);
        BinaryPrimitives.WriteInt32LittleEndian(glb.AsSpan(20 + jsonLength), binaryLength);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(24 + jsonLength), 0x004e4942);
        binary.CopyTo(glb, 28 + jsonLength);
        return glb;
    }
}
