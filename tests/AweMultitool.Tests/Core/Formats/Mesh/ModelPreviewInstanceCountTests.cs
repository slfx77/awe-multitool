// SPDX-License-Identifier: 0BSD

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks actual GLB placement counts without discarding unused source meshes or rebuilding original bytes.</summary>
public sealed class ModelPreviewInstanceCountTests
{
    private static readonly int[] NestedChildren = [2];
    private static readonly int[] PrimaryRoots = [0, 1];
    private static readonly int[] SecondaryRoots = [0, 3];

    /// <summary>Counts reachable mesh placements once across shared scene roots and preserves both original-byte cache paths.</summary>
    /// <param name="multipleScenes">Adds a second scene sharing one root and introducing a third placement.</param>
    /// <param name="exportFirst">Requests file export before browser output to exercise either cache order.</param>
    /// <param name="expectedTriangles">The independently authored number of reachable single-triangle placements.</param>
    [Theory]
    [InlineData(false, false, 2)]
    [InlineData(false, true, 2)]
    [InlineData(true, false, 3)]
    [InlineData(true, true, 3)]
    public void ImportedGlbCountsReachablePlacementsAndPreservesOriginalBytes(
        bool multipleScenes, bool exportFirst, int expectedTriangles)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = CreateGlb(multipleScenes);
        var original = bytes.ToArray();
        const string identity = "archive:fixture/entry:7/placed-triangles.glb";

        var preparation = ModelPreviewPreparation.FromGlb(bytes, "placed triangles", identity, token);

        Assert.Null(preparation.NativeUnsupportedReason);
        Assert.Null(preparation.Document);
        var scene = Assert.IsType<ModelDocument>(preparation.SharedScene);
        Assert.Equal(identity, scene.SourceIdentity);
        Assert.Equal(2, scene.Meshes.Count);
        Assert.Equal(3, Assert.Single(scene.Meshes[0].Primitives).Indices.Count);
        Assert.Equal(12, Assert.Single(scene.Meshes[1].Primitives).Indices.Count);
        Assert.DoesNotContain(scene.Nodes, node => node.MeshIndex == 1);
        Assert.Equal(4, scene.Nodes.Count);
        Assert.Equal(NestedChildren, scene.Nodes[1].Children);
        Assert.Equal(multipleScenes ? 2 : 1, scene.Scenes.Count);
        Assert.Equal(PrimaryRoots, scene.Scenes[0].RootNodeIndices);
        if (multipleScenes)
            Assert.Equal(SecondaryRoots, scene.Scenes[1].RootNodeIndices);
        Assert.Equal(expectedTriangles, preparation.Triangles);
        Assert.Equal(SHA256.HashData(original), preparation.SourceGlbSha256.ToArray());

        var first = exportFirst ? preparation.GetExportGlb(token) : preparation.GetGlb(token);
        var second = exportFirst ? preparation.GetGlb(token) : preparation.GetExportGlb(token);

        Assert.Same(bytes, first.Glb);
        Assert.Same(bytes, second.Glb);
        Assert.Equal(expectedTriangles, first.Triangles);
        Assert.Equal(expectedTriangles, second.Triangles);
        Assert.Equal(expectedTriangles, preparation.Triangles);
        Assert.Equal(original, bytes);
        Assert.Same(scene, preparation.SharedScene);
        Assert.Equal(identity, scene.SourceIdentity);
    }

    /// <summary>Frames indexed geometry directly so a writer cannot remove the unused four-triangle mesh or unreachable node.</summary>
    /// <param name="multipleScenes">Makes the last node reachable through a second scene that also reuses the first root.</param>
    /// <returns>An aligned self-contained GLB with two mesh definitions and two or three reachable triangle placements.</returns>
    private static byte[] CreateGlb(bool multipleScenes)
    {
        var binary = new byte[104];
        ReadOnlySpan<float> positions = [0, 0, 0, 1, 0, 0, 0, 1, 0];
        for (var component = 0; component < positions.Length; component++)
            BinaryPrimitives.WriteSingleLittleEndian(binary.AsSpan(component * sizeof(float)), positions[component]);
        for (var vertex = 0; vertex < 3; vertex++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(binary.AsSpan(36 + vertex * 12 + 8), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(binary.AsSpan(72 + vertex * sizeof(ushort)), (ushort)vertex);
        }
        for (var index = 0; index < 12; index++)
            BinaryPrimitives.WriteUInt16LittleEndian(binary.AsSpan(80 + index * sizeof(ushort)), (ushort)(index % 3));
        var root = JsonNode.Parse("""
            {"asset":{"version":"2.0"},"scene":0,
             "scenes":[{"name":"primary","nodes":[0,1]}],
             "nodes":[{"name":"first placement","mesh":0},
                      {"name":"parent","children":[2]},
                      {"name":"nested placement","mesh":0,"translation":[2,0,0]},
                      {"name":"secondary placement","mesh":0,"translation":[4,0,0]}],
             "meshes":[{"name":"placed triangle","primitives":[
                         {"attributes":{"POSITION":0,"NORMAL":1},"indices":2,"material":0}]},
                       {"name":"unused four triangles","primitives":[
                         {"attributes":{"POSITION":0,"NORMAL":1},"indices":3,"material":0}]}],
             "extensionsUsed":["KHR_materials_unlit"],
             "materials":[{"name":"unlit","extensions":{"KHR_materials_unlit":{}}}],
             "buffers":[{"byteLength":104}],
             "bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":36},
                            {"buffer":0,"byteOffset":36,"byteLength":36},
                            {"buffer":0,"byteOffset":72,"byteLength":6},
                            {"buffer":0,"byteOffset":80,"byteLength":24}],
             "accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3","min":[0,0,0],"max":[1,1,0]},
                          {"bufferView":1,"componentType":5126,"count":3,"type":"VEC3"},
                          {"bufferView":2,"componentType":5123,"count":3,"type":"SCALAR"},
                          {"bufferView":3,"componentType":5123,"count":12,"type":"SCALAR"}]}
            """)!.AsObject();
        if (multipleScenes)
            root["scenes"]!.AsArray().Add(new JsonObject { ["name"] = "secondary", ["nodes"] = new JsonArray(0, 3) });
        var json = Encoding.UTF8.GetBytes(root.ToJsonString());
        var jsonLength = (json.Length + 3) & ~3;
        var bytes = new byte[28 + jsonLength + binary.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, 0x46546c67);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), bytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), jsonLength);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), 0x4e4f534a);
        bytes.AsSpan(20, jsonLength).Fill((byte)' ');
        json.CopyTo(bytes, 20);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20 + jsonLength), binary.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(24 + jsonLength), 0x004e4942);
        binary.CopyTo(bytes, 28 + jsonLength);
        return bytes;
    }
}
