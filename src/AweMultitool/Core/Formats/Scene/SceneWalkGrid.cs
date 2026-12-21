using System.Numerics;
using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>
///     The walkable-area raster a generation-2 scene carries, read from a <c>GRID</c> record.
/// </summary>
/// <remarks>
///     <para>
///         One byte per cell over a square <c>2 * HalfExtent</c> a side, values 0 and 1 in the staged
///         final PC scene corpus. This is what the
///         scripts' <c>walkgrid</c>, <c>block</c> and <c>unblock</c> verbs address, and rendering it at its
///         own width gives a coherent silhouette of the room.
///     </para>
///     <para>
///         Every generation-2 scene holds exactly two <c>GRID</c> records, without exception, which is the
///         same habit that has generation 4 write a 512-by-512 grid into every level whether it uses one or
///         not. Most of the pair is the 40-byte default — an extent of 2, a cell size of 40, a zero origin
///         and sixteen zero cells — with 264 of the 788 authored and nine scenes authoring both.
///         The original EOTM engine uses the two grids as separately authored horizontal planes at
///         their own Y heights. Its temporary occupancy raster lives separately in memory, and
///         <c>block</c> and <c>unblock</c> operate on the active grid.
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
    public bool IsDefault => Side == 4 && CellSize == 40 && Origin == Vector3.Zero &&
                             Cells.All(static cell => cell == 0);

    /// <summary>The cell at a position, or 0 outside the grid.</summary>
    public byte this[int x, int y] =>
        x >= 0 && y >= 0 && x < Side && y < Side ? Cells[y * Side + x] : (byte)0;

    /// <summary>Reads a <c>GRID</c> record.</summary>
    /// <param name="record">The tagged occurrence whose header and retained cells are read.</param>
    /// <returns>The original grid fields and cells without retaining encoded record bytes.</returns>
    /// <exception cref="InvalidDataException">The record is too short or states an absurd extent.</exception>
    public static SceneWalkGrid Parse(SceneRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        using var stream = record.OpenDataRead();
        var reader = new BorrowedBinaryReader(stream);

        if (reader.Length < HeaderLength)
        {
            throw new InvalidDataException(
                $"A {record.Code} record needs {HeaderLength} bytes but has {reader.Length}.");
        }

        // The floats start at +4 rather than +6: this record carries no version word, and what
        // would be one is the low half of the extent.
        Span<byte> header = stackalloc byte[HeaderLength];
        reader.Read(0, header);
        var halfExtent = LittleEndian.F32(header, 4);
        var side = (int)halfExtent * 2;
        if (!float.IsInteger(halfExtent) || halfExtent < 0.5f || side * side > reader.Length - HeaderLength)
        {
            throw new InvalidDataException(
                $"A {record.Code} record states a half-extent of {halfExtent}, which does not fit " +
                $"its {reader.Length} bytes.");
        }

        var cellsReader = reader.Slice(HeaderLength, side * side);
        var cells = new byte[side * side];
        cellsReader.Read(0, cells);
        return new SceneWalkGrid(
            halfExtent,
            LittleEndian.F32(header, 8),
            new Vector3(LittleEndian.F32(header, 12), LittleEndian.F32(header, 16), LittleEndian.F32(header, 20)),
            cells);
    }
}
