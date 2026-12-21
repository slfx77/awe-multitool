// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Tests.Core.Formats.Scene;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Constructs small authored scene records independently of the export operation.</summary>
internal static class SceneGridExportFixture
{
    /// <summary>Creates a grid with its original float extent and row-major cells.</summary>
    /// <param name="offset">The identifying source offset.</param>
    /// <param name="side">An even authored side length.</param>
    /// <param name="cells">The initial cells, with unspecified cells left zero.</param>
    /// <param name="cellSize">The source's authored cell size.</param>
    /// <param name="origin">The source's authored world origin.</param>
    /// <returns>The standalone grid occurrence.</returns>
    internal static SceneRecord Grid(int offset, int side, ReadOnlySpan<byte> cells,
        float cellSize = 40, Vector3 origin = default)
    {
        var bytes = new byte[24 + side * side];
        "DIRG"u8.CopyTo(bytes);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(4), side / 2f);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(8), cellSize);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(12), origin.X);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(16), origin.Y);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(20), origin.Z);
        cells.CopyTo(bytes.AsSpan(24));
        return Record("GRID", 0, offset, bytes);
    }

    /// <summary>Creates a camera record containing a two-by-one tile map.</summary>
    /// <param name="offset">The identifying source offset.</param>
    /// <param name="first">The first cell value.</param>
    /// <param name="second">The second cell value.</param>
    /// <returns>The authored camera occurrence.</returns>
    internal static SceneRecord TileMap(int offset, byte first, byte second)
    {
        var bytes = new byte[SceneFileSourceFixture.CameraLength + 6];
        "RMAC"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 20);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(SceneFileSourceFixture.CameraLength), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(SceneFileSourceFixture.CameraLength + 2), 1);
        bytes[^2] = first;
        bytes[^1] = second;
        return Record("CAMR", 20, offset, bytes);
    }

    /// <summary>Wraps exact bytes without asking the production parser to repair malformed test records.</summary>
    /// <param name="code">The decoded record code.</param>
    /// <param name="version">The original version word.</param>
    /// <param name="offset">The identifying source offset.</param>
    /// <param name="bytes">The exact record payload.</param>
    /// <returns>A borrowed-memory record.</returns>
    internal static SceneRecord Record(string code, int version, int offset, byte[] bytes) => new()
    {
        Code = code,
        Version = version,
        Offset = offset,
        Length = bytes.Length,
        ExtraBlocks = 0,
        Data = bytes
    };

    /// <summary>Retains supplied record order without source-file discovery.</summary>
    /// <param name="records">The original occurrences, including controlled malformed inputs.</param>
    /// <returns>A caller-owned in-memory scene.</returns>
    internal static SceneDocument Scene(IReadOnlyList<SceneRecord> records) => new()
    {
        Name = "room.scn",
        Generation = SceneGeneration.Generation2,
        SelfPath = "",
        Records = records,
        HasTerminator = false,
        BytesConsumed = 0,
        Length = 0
    };

    /// <summary>Creates one parseable generation-two scene for retained-source ownership checks.</summary>
    /// <returns>The complete camera and authored-grid payload.</returns>
    internal static byte[] SourceBytes()
    {
        var camera = SceneFileSourceFixture.Create("generation2");
        var grid = Grid(camera.Length, 2, [1, 2, 3, 4]).Data;
        var bytes = new byte[camera.Length + grid.Length];
        camera.CopyTo(bytes, 0);
        grid.Span.CopyTo(bytes.AsSpan(camera.Length));
        return bytes;
    }
}
