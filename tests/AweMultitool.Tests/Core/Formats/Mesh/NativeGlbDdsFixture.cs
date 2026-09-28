using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Authors compressed DDS GLBs independently of the scene and texture exporters under test.</summary>
internal static class NativeGlbDdsFixture
{
    private const string FallbackPngBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAGElEQVR4nGM40PDuf8OBd/8ZHEAMh3f/AWoQC7Wge7wcAAAAAElFTkSuQmCC";

    /// <summary>Returns the independent PNG fallback, whose dimensions and colors differ from the preferred DDS.</summary>
    internal static byte[] FallbackPng => Convert.FromBase64String(FallbackPngBase64);

    /// <summary>Creates a triangle with a preferred compressed DDS, a distinct PNG fallback and two authored mip levels.</summary>
    /// <param name="format">Zero selects legacy DXT1; other values are literal DXGI identities in a DX10 header.</param>
    /// <returns>A complete binary glTF containing independent geometry, image bytes and nearest-mip sampling.</returns>
    internal static byte[] Create(int format)
    {
        using var payload = new MemoryStream();
        using var writer = new BinaryWriter(payload, Encoding.UTF8, leaveOpen: true);
        var views = new JsonArray();
        var positionOffset = payload.Position;
        foreach (var value in new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 }) writer.Write(value);
        AddView(views, positionOffset, 36);
        var coordinateOffset = payload.Position;
        foreach (var value in new float[] { 0, 0, 1, 0, 0, 1 }) writer.Write(value);
        AddView(views, coordinateOffset, 24);
        AddBytes(writer, views, [0, 0, 1, 0, 2, 0]);
        AddBytes(writer, views, FallbackPng);
        AddBytes(writer, views, Surface(format));
        var binary = payload.ToArray();
        var json = JsonNode.Parse("""
            {
              "asset":{"version":"2.0"},
              "extensionsUsed":["KHR_materials_unlit","MSFT_texture_dds"],
              "scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"name":"DDS triangle","mesh":0}],
              "meshes":[{"primitives":[{"attributes":{"POSITION":0,"TEXCOORD_0":1},"indices":2,"material":0}]}],
              "materials":[{"name":"compressed surface","doubleSided":true,
                "pbrMetallicRoughness":{"baseColorTexture":{"index":0}},"extensions":{"KHR_materials_unlit":{}}}],
              "textures":[{"source":0,"sampler":0,"extensions":{"MSFT_texture_dds":{"source":1}}}],
              "samplers":[{"wrapS":33071,"wrapT":33648,"minFilter":9984,"magFilter":9728}],
              "images":[{"name":"fallback","bufferView":3,"mimeType":"image/png"},
                {"name":"authored mip chain","bufferView":4,"mimeType":"image/vnd-ms.dds"}],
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

    /// <summary>Writes a two-level DDS with independently specified constant-color blocks, without generating any mip pixels.</summary>
    /// <param name="format">Zero selects DXT1; otherwise this is the declared DXGI identity.</param>
    /// <returns>One stored 4×4 level followed by one different stored 2×2 level; the 1×1 tail is intentionally absent.</returns>
    private static byte[] Surface(int format)
    {
        var legacy = format == 0;
        var headerLength = legacy ? 128 : 148;
        var blockLength = legacy ? 8 : 16;
        var bytes = new byte[headerLength + 2 * blockLength];
        "DDS "u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 124);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 0xA1007);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), 4);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20), blockLength);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(28), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(76), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(80), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(108), 0x401008);
        if (legacy)
        {
            "DXT1"u8.CopyTo(bytes.AsSpan(84));
            // Selector zero chooses RGB565 endpoint zero: red above, blue below.
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(128), 0xf800);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(136), 0x001f);
        }
        else
        {
            "DX10"u8.CopyTo(bytes.AsSpan(84));
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(128), format);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(132), 3);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(140), 1);
            WriteBc7Block(bytes.AsSpan(148, 16), 100, 20, 40);
            WriteBc7Block(bytes.AsSpan(164, 16), 5, 15, 105);
        }
        return bytes;
    }

    /// <summary>Authors BC7 mode six with equal endpoints, one-valued endpoint p-bits and zero interpolation selectors.</summary>
    /// <param name="block">A zero-initialized sixteen-byte destination.</param>
    /// <param name="red">Seven-bit red endpoint.</param><param name="green">Seven-bit green endpoint.</param>
    /// <param name="blue">Seven-bit blue endpoint.</param>
    private static void WriteBc7Block(Span<byte> block, uint red, uint green, uint blue)
    {
        var bit = 0;
        WriteBits(block, ref bit, 64, 7);
        foreach (var component in new[] { red, green, blue, 127u })
        {
            WriteBits(block, ref bit, component, 7);
            WriteBits(block, ref bit, component, 7);
        }
        WriteBits(block, ref bit, 3, 2);
    }

    /// <summary>Writes literal least-significant-first fields into one bounded hand-authored compression block.</summary>
    /// <param name="bytes">The zero-initialized block.</param><param name="position">The next bit offset.</param>
    /// <param name="value">Bits to write.</param><param name="count">The exact field width.</param>
    private static void WriteBits(Span<byte> bytes, ref int position, uint value, int count)
    {
        for (var index = 0; index < count; index++, position++)
            bytes[position / 8] |= (byte)(((value >> index) & 1) << (position % 8));
    }

    /// <summary>Appends exact encoded bytes after alignment and records their view without trailing padding.</summary>
    /// <param name="writer">The owned fixture writer.</param><param name="views">The JSON buffer-view collection.</param>
    /// <param name="bytes">Independent image or index bytes.</param>
    private static void AddBytes(BinaryWriter writer, JsonArray views, byte[] bytes)
    {
        while (writer.BaseStream.Position % 4 != 0) writer.Write((byte)0);
        var offset = writer.BaseStream.Position;
        writer.Write(bytes);
        AddView(views, offset, bytes.Length);
    }

    /// <summary>Records one exact view into the fixture's single embedded buffer.</summary>
    /// <param name="views">The destination JSON array.</param><param name="offset">Byte offset in the BIN payload.</param>
    /// <param name="length">Authored length excluding alignment padding.</param>
    private static void AddView(JsonArray views, long offset, int length) =>
        views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = length });
}
