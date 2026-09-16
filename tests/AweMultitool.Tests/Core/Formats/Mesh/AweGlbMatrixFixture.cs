using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Builds a tiny embedded matrix sidecar with independent accessor offsets and padded strides.</summary>
internal sealed class AweGlbMatrixFixture
{
    internal const int MatrixStart = 52;
    /// <summary>Repeated and out-of-duration knots must retain the legacy interpolation policy.</summary>
    internal static readonly float[] Times = [-.5f, .5f, .5f, 2f];
    /// <summary>Source matrices include shear, reflection, translation, and singular scale.</summary>
    internal static readonly Matrix4x4[] Matrices =
    [
        Matrix4x4.Identity,
        new(2, 0, 0, 0, .25f, 1, 0, 0, 0, 0, 1, 0, 3, 4, 5, 1),
        Matrix4x4.CreateScale(-1, 0, 2),
        Matrix4x4.CreateTranslation(7, 8, 9)
    ];
    /// <summary>The mutable fixture JSON, independent of production serializers.</summary>
    internal JsonObject Root { get; }
    /// <summary>The stored buffer, including padding deliberately outside the accessors.</summary>
    internal byte[] Binary { get; } = new byte[372];
    /// <summary>The first legacy clip whose fields can be mutated for admission checks.</summary>
    internal JsonObject Clip => Root["extras"]!["aweMatrixAnimations"]!["clips"]![0]!.AsObject();
    /// <summary>The first matrix track metadata.</summary>
    internal JsonObject Track => Clip["tracks"]![0]!.AsObject();

    /// <summary>Creates one indexed standard clip plus one attached matrix channel using valid strided FLOAT accessors.</summary>
    internal AweGlbMatrixFixture()
    {
        Root = JsonNode.Parse("""
            {"asset":{"version":"2.0"},"buffers":[{"byteLength":372}],
             "bufferViews":[{"buffer":0,"byteOffset":4,"byteLength":36,"byteStride":8},
                            {"buffer":0,"byteOffset":48,"byteLength":324,"byteStride":80}],
             "accessors":[{"bufferView":0,"byteOffset":4,"componentType":5126,"count":4,"type":"SCALAR"},
                          {"bufferView":1,"byteOffset":4,"componentType":5126,"count":4,"type":"MAT4"}],
             "extras":{"aweMatrixAnimations":{"version":1,"clips":[
               {"name":"move","duration":1,"animation":0,"tracks":[
                 {"node":1,"input":0,"output":1,"interpolation":"LINEAR"}]}]}}}
            """)!.AsObject();
        for (var index = 0; index < Times.Length; index++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(Binary.AsSpan(8 + index * 8), Times[index]);
            WriteMatrix(Binary.AsSpan(MatrixStart + index * 80), Matrices[index]);
        }
    }

    /// <summary>Creates an already-normalized standard import with a distinct TRS parent and raw-matrix child.</summary>
    internal static SceneDocument Imported()
    {
        var clip = new SceneAnimation("move", [], transformTracks:
            [new SceneTransformTrack(0, SceneTransformProperty.Translation, [0, 1], [0, 0, 0, 1, 0, 0])], durationSeconds: 1);
        return new SceneDocument("glb", "fixture", [new SceneDefinition("scene", [0])],
            [new SceneNode("parent", new SceneTrs(Vector3.Zero, Quaternion.Identity, Vector3.One), [1]),
             new SceneNode("matrix", Matrix4x4.Identity)], [], animations: [clip]);
    }

    /// <summary>Frames the current JSON and binary data as one exact GLB without reinterpreting sidecar values.</summary>
    internal byte[] Glb()
    {
        var json = Encoding.UTF8.GetBytes(Root.ToJsonString());
        var jsonLength = (json.Length + 3) & ~3;
        var bytes = new byte[28 + jsonLength + Binary.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, 0x46546c67);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), bytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), jsonLength);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), 0x4e4f534a);
        bytes.AsSpan(20, jsonLength).Fill((byte)' ');
        json.CopyTo(bytes, 20);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20 + jsonLength), Binary.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(24 + jsonLength), 0x004e4942);
        Binary.CopyTo(bytes, 28 + jsonLength);
        return bytes;
    }

    /// <summary>Writes complete row-vector components in the same order as the established exporter.</summary>
    private static void WriteMatrix(Span<byte> target, Matrix4x4 matrix)
    {
        ReadOnlySpan<float> values =
        [matrix.M11, matrix.M12, matrix.M13, matrix.M14, matrix.M21, matrix.M22, matrix.M23, matrix.M24,
         matrix.M31, matrix.M32, matrix.M33, matrix.M34, matrix.M41, matrix.M42, matrix.M43, matrix.M44];
        for (var component = 0; component < values.Length; component++)
            BinaryPrimitives.WriteSingleLittleEndian(target[(component * 4)..], values[component]);
    }
}
