using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp.PixelFormats;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Authors canonical RGBA16 DDS and a preferred-image GLB without the production image or model writers.</summary>
internal static class NativeGlbRgba16DdsFixture
{
    /// <summary>Gets exact level-zero words, including adjacent low bits and nonzero RGB beneath zero alpha.</summary>
    internal static Rgba64[] BasePixels =>
    [
        new(0x1200, 0x3400, 0xfe00, 0), new(0x1201, 0x3403, 0xfdff, 1),
        new(0x1202, 0x3406, 0xfdfe, 0x7fff), new(0x1203, 0x3409, 0xfdfd, 0x8000),
        new(0x1204, 0x340c, 0xfdfc, 0xff04), new(0x1205, 0x340f, 0xfdfb, 0xff05),
        new(0x1206, 0x3412, 0xfdfa, 0xff06), new(0x1207, 0x3415, 0xfdf9, 0xff07),
        new(0x1208, 0x3418, 0xfdf8, 0xff08), new(0x1209, 0x341b, 0xfdf7, 0xff09),
        new(0x120a, 0x341e, 0xfdf6, 0xff0a), new(0x120b, 0x3421, 0xfdf5, 0xff0b),
        new(0x120c, 0x3424, 0xfdf4, 0xff0c), new(0x120d, 0x3427, 0xfdf3, 0xff0d),
        new(0x120e, 0x342a, 0xfdf2, 0xff0e), new(0x120f, 0x342d, 0xfdf1, 0xffff)
    ];

    /// <summary>Gets the distinct authored lower-level words; no generated base-level average can reproduce these samples.</summary>
    internal static Rgba64[] MipPixels =>
    [
        new(0xab01, 0x0102, 0x7f03, 0), new(0xab02, 0x0103, 0x7f04, 0x4001),
        new(0xab03, 0x0104, 0x7f05, 0x8001), new(0xab04, 0x0105, 0x7f06, 0xfffe)
    ];

    /// <summary>Builds a triangle with a preferred DDS image, a distinct PNG fallback and an intentionally partial authored mip chain.</summary>
    /// <param name="format">The literal DXGI format: 11 is UNORM; 9 and 10 exercise unsupported typeless and floating-point identities.</param>
    /// <param name="truncatedTail">Whether the DDS alone lacks its final payload byte while the containing GLB remains valid.</param>
    /// <returns>A complete binary glTF whose selected primitive refers to material one.</returns>
    internal static byte[] Create(int format = 11, bool truncatedTail = false)
    {
        using var payload = new MemoryStream();
        using var writer = new BinaryWriter(payload, Encoding.UTF8, leaveOpen: true);
        var views = new JsonArray();
        foreach (var value in new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 }) writer.Write(value);
        AddView(views, 0, 36);
        foreach (var value in new float[] { 0, 0, 1, 0, 0, 1 }) writer.Write(value);
        AddView(views, 36, 24);
        AddBytes(writer, views, [0, 0, 1, 0, 2, 0]);
        AddBytes(writer, views, NativeGlbDdsFixture.FallbackPng);
        AddBytes(writer, views, Surface(format, truncatedTail));
        var binary = payload.ToArray();
        var json = JsonNode.Parse("""
            {
              "asset":{"version":"2.0"},
              "extensionsUsed":["KHR_materials_unlit","MSFT_texture_dds"],
              "scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"name":"RGBA16 triangle","mesh":0}],
              "meshes":[{"primitives":[{"attributes":{"POSITION":0,"TEXCOORD_0":1},"indices":2,"material":1}]}],
              "materials":[
                {"name":"unused material","extensions":{"KHR_materials_unlit":{}}},
                {"name":"RGBA16 surface","doubleSided":true,
                 "pbrMetallicRoughness":{"baseColorTexture":{"index":0}},"extensions":{"KHR_materials_unlit":{}}}],
              "textures":[{"source":0,"sampler":0,"extensions":{"MSFT_texture_dds":{"source":1}}}],
              "samplers":[{"wrapS":33071,"wrapT":33648,"minFilter":9984,"magFilter":9728}],
              "images":[{"name":"fallback","bufferView":3,"mimeType":"image/png"},
                {"name":"authored rgba16 mip chain","bufferView":4,"mimeType":"image/vnd-ms.dds"}],
              "buffers":[{"byteLength":0}],
              "accessors":[
                {"bufferView":0,"componentType":5126,"count":3,"type":"VEC3","min":[0,0,0],"max":[1,1,0]},
                {"bufferView":1,"componentType":5126,"count":3,"type":"VEC2"},
                {"bufferView":2,"componentType":5123,"count":3,"type":"SCALAR"}]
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

    /// <summary>Writes one tight straight-alpha 4×4 surface and its authored 2×2 level, deliberately omitting a 1×1 tail.</summary>
    /// <param name="format">The literal DXGI pixel identity.</param>
    /// <param name="truncatedTail">Whether to remove one payload byte after complete independent framing.</param>
    /// <returns>The exact DDS bytes with little-endian sixteen-bit channels and no row padding.</returns>
    private static byte[] Surface(int format, bool truncatedTail)
    {
        var bytes = new byte[148 + (16 + 4) * 8];
        "DDS "u8.CopyTo(bytes);
        Put(bytes, 4, 124); Put(bytes, 8, 0x2100f); Put(bytes, 12, 4); Put(bytes, 16, 4); Put(bytes, 20, 32);
        Put(bytes, 28, 2); Put(bytes, 76, 32); Put(bytes, 80, 4); Put(bytes, 84, 0x30315844);
        Put(bytes, 108, 0x401008); Put(bytes, 128, (uint)format); Put(bytes, 132, 3);
        Put(bytes, 140, 1); Put(bytes, 144, 1);
        var offset = 148;
        foreach (var pixel in BasePixels.Concat(MipPixels))
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset), pixel.R);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset + 2), pixel.G);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset + 4), pixel.B);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset + 6), pixel.A);
            offset += 8;
        }
        return truncatedTail ? bytes[..^1] : bytes;
    }

    /// <summary>Writes one literal little-endian DDS header field.</summary>
    /// <param name="bytes">The complete owned DDS destination.</param><param name="offset">The fixed header offset.</param>
    /// <param name="value">The authored field value.</param>
    private static void Put(byte[] bytes, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);

    /// <summary>Appends independently authored bytes after alignment without including padding in their declared view.</summary>
    /// <param name="writer">The fixture's owned binary payload writer.</param><param name="views">The destination buffer views.</param>
    /// <param name="bytes">An exact index or encoded-image payload.</param>
    private static void AddBytes(BinaryWriter writer, JsonArray views, byte[] bytes)
    {
        while (writer.BaseStream.Position % 4 != 0) writer.Write((byte)0);
        var offset = writer.BaseStream.Position;
        writer.Write(bytes);
        AddView(views, offset, bytes.Length);
    }

    /// <summary>Records an exact range in the fixture's single embedded binary payload.</summary>
    /// <param name="views">The destination view list.</param><param name="offset">The payload offset.</param>
    /// <param name="length">The range length, excluding padding.</param>
    private static void AddView(JsonArray views, long offset, int length) =>
        views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = length });
}
