using System.Numerics;
using AweMultitool.Core.BinaryIO;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>
///     The walkable-area raster a generation-2 scene carries, read from a <c>GRID</c> record.
/// </summary>
/// <remarks>
///     <para>
///         One byte per cell over a square <c>2 * HalfExtent</c> a side, values 0 to 3. This is what the
///         scripts' <c>walkgrid</c>, <c>block</c> and <c>unblock</c> verbs address, and rendering it at its
///         own width gives a coherent silhouette of the room.
///     </para>
///     <para>
///         Every generation-2 scene holds exactly two <c>GRID</c> records, without exception, which is the
///         same habit that has generation 4 write a 512-by-512 grid into every level whether it uses one or
///         not. Most of the pair is the 40-byte default — an extent of 2, a cell size of 40, a zero origin
///         and sixteen zero cells — with only 261 of the 788 authored. But 8 scenes author both, so the
///         second is not merely padding: a walkable set and a blocking set, which is what the scripts'
///         <c>walkgrid</c> against <c>block</c> and <c>unblock</c> suggest, fits what the corpus holds.
///     </para>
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

    /// <summary>One byte per cell, row-major, <see cref="Side" /> to a row.</summary>
    public IReadOnlyList<byte> Cells { get; }

    /// <summary>
    ///     Whether this is the unauthored default rather than a grid anyone drew.
    /// </summary>
    public bool IsDefault => Side == 4 && Cells.All(static cell => cell == 0);

    /// <summary>The cell at a position, or 0 outside the grid.</summary>
    public byte this[int x, int y] =>
        x >= 0 && y >= 0 && x < Side && y < Side ? Cells[y * Side + x] : (byte)0;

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
}