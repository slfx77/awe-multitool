using System.Numerics;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>
/// The walkable-area raster a generation-2 scene carries, read from a <c>GRID</c> record.
/// </summary>
/// <remarks>
/// <para>
/// One byte per cell over a square <c>2 * HalfExtent</c> a side, values 0 to 3. This is what the
/// scripts' <c>walkgrid</c>, <c>block</c> and <c>unblock</c> verbs address, and rendering it at its
/// own width gives a coherent silhouette of the room.
/// </para>
/// <para>
/// Every generation-2 scene holds exactly two <c>GRID</c> records, without exception, which is the
/// same habit that has generation 4 write a 512-by-512 grid into every level whether it uses one or
/// not. Most of the pair is the 40-byte default — an extent of 2, a cell size of 40, a zero origin
/// and sixteen zero cells — with only 261 of the 788 authored. But 8 scenes author both, so the
/// second is not merely padding: a walkable set and a blocking set, which is what the scripts'
/// <c>walkgrid</c> against <c>block</c> and <c>unblock</c> suggest, fits what the corpus holds.
/// </para>
/// </remarks>
public sealed class SceneWalkGrid
{
    /// <summary>The fields before the cells: the code, the extent, the cell size and the origin.</summary>
    internal const int HeaderLength = 4 + 4 + 4 + 12;

    private SceneWalkGrid(float halfExtent, float cellSize, Vector3 origin, byte[] cells)
    {
        HalfExtent = halfExtent;
        CellSize = cellSize;
        Origin = origin;
        Cells = cells;
        Side = (int)halfExtent * 2;
    }

    /// <summary>Half the grid's width in cells. The record stores this rather than the width.</summary>
    public float HalfExtent { get; }

    /// <summary>World units per cell.</summary>
    public float CellSize { get; }

    public Vector3 Origin { get; }

    /// <summary>The grid's width and height in cells, which are always equal.</summary>
    public int Side { get; }

    /// <summary>One byte per cell, row-major, <see cref="Side"/> to a row.</summary>
    public IReadOnlyList<byte> Cells { get; }

    /// <summary>
    /// Whether this is the unauthored default rather than a grid anyone drew.
    /// </summary>
    public bool IsDefault => Side == 4 && Cells.All(static cell => cell == 0);

    /// <summary>Reads a <c>GRID</c> record.</summary>
    /// <exception cref="InvalidDataException">The record is too short or states an absurd extent.</exception>
    public static SceneWalkGrid Parse(SceneRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var data = record.Data.Span;

        if (data.Length < HeaderLength)
        {
            throw new InvalidDataException(
                $"A {record.Code} record needs {HeaderLength} bytes but has {data.Length}.");
        }

        // The floats start at +4 rather than +6: this record carries no version word, and what
        // would be one is the low half of the extent.
        var halfExtent = LittleEndian.F32(data, 4);
        var side = (int)halfExtent * 2;
        if (!float.IsInteger(halfExtent) || halfExtent < 0.5f || side * side > data.Length - HeaderLength)
        {
            throw new InvalidDataException(
                $"A {record.Code} record states a half-extent of {halfExtent}, which does not fit " +
                $"its {data.Length} bytes.");
        }

        return new SceneWalkGrid(
            halfExtent,
            LittleEndian.F32(data, 8),
            new Vector3(LittleEndian.F32(data, 12), LittleEndian.F32(data, 16), LittleEndian.F32(data, 20)),
            data.Slice(HeaderLength, side * side).ToArray());
    }

    /// <summary>The cell at a position, or 0 outside the grid.</summary>
    public byte this[int x, int y] =>
        x >= 0 && y >= 0 && x < Side && y < Side ? Cells[(y * Side) + x] : (byte)0;
}

/// <summary>
/// The minigame tile map a camera record can carry.
/// </summary>
/// <remarks>
/// Eleven scenes across <i>Battle for Bikini Bottom</i> and <i>Scooby-Doo 2</i> hold one, and in
/// every one of them the map spans the scene's background canvas at ten pixels per cell — 64 by 480
/// over a 640 by 4800 backdrop, 192 by 144 over 1920 by 1440. That the ratio holds against a
/// different file format entirely is the strongest evidence there is that the field is read right.
/// Two rooms qualify it: Scooby-Doo 2's <c>l7g2s2</c> is 252 cells over 2529 pixels, so the division
/// rounds down, and its <c>l7g3s2</c> gives a 1280 by 1920 backdrop a playfield eight times as tall.
/// </remarks>
public sealed class SceneTileMap
{
    /// <summary>The two dimensions written before the cells.</summary>
    internal const int HeaderLength = 4;

    /// <summary>The largest side taken as real, which the widest shipped map is well inside.</summary>
    internal const int MaxSide = 4096;

    /// <summary>Background pixels one cell covers, in every scene that ships a map.</summary>
    public const int PixelsPerCell = 10;

    private SceneTileMap(int width, int height, byte[] cells)
    {
        Width = width;
        Height = height;
        Cells = cells;
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>One byte per cell, row-major.</summary>
    public IReadOnlyList<byte> Cells { get; }

    /// <summary>
    /// Reads the tile map out of a camera record, or <see langword="null"/> when it carries none.
    /// </summary>
    public static SceneTileMap? TryParse(SceneRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var data = record.Data.Span;

        if (SceneRecordTable.Default.CameraBase(record.Version) is not { } fixedPart ||
            data.Length < fixedPart + HeaderLength)
        {
            return null;
        }

        var width = LittleEndian.U16(data, fixedPart);
        var height = LittleEndian.U16(data, fixedPart + 2);
        if (width == 0 || height == 0 ||
            !LittleEndian.IsRangeWithin(fixedPart + HeaderLength, width * height, data.Length))
        {
            return null;
        }

        return new SceneTileMap(
            width, height, data.Slice(fixedPart + HeaderLength, width * height).ToArray());
    }

    /// <summary>The cell at a position, or 0 outside the map.</summary>
    public byte this[int x, int y] =>
        x >= 0 && y >= 0 && x < Width && y < Height ? Cells[(y * Width) + x] : (byte)0;
}
