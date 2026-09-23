using AweMultitool.Core.BinaryIO;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>
///     The minigame tile map a camera record can carry.
/// </summary>
/// <remarks>
///     Eleven scenes across <i>Battle for Bikini Bottom</i> and <i>Scooby-Doo 2</i> hold one, and in
///     every one of them the map spans the scene's background canvas at ten pixels per cell — 64 by 480
///     over a 640 by 4800 backdrop, 192 by 144 over 1920 by 1440. That the ratio holds against a
///     different file format entirely is the strongest evidence there is that the field is read right.
///     Two rooms qualify it: Scooby-Doo 2's <c>l7g2s2</c> is 252 cells over 2529 pixels, so the division
///     rounds down, and its <c>l7g3s2</c> gives a 1280 by 1920 backdrop a playfield eight times as tall.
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

    /// <summary>The cell at a position, or 0 outside the map.</summary>
    public byte this[int x, int y] =>
        x >= 0 && y >= 0 && x < Width && y < Height ? Cells[y * Width + x] : (byte)0;

    /// <summary>
    ///     Reads the tile map out of a camera record, or <see langword="null" /> when it carries none.
    /// </summary>
    /// <param name="record">The camera occurrence whose map header and retained cells are read.</param>
    /// <returns>The original dimensions and cells, or null when no complete map is present.</returns>
    public static SceneTileMap? TryParse(SceneRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        using var stream = record.OpenDataRead();
        var reader = new BorrowedBinaryReader(stream);

        if (SceneRecordTable.Default.CameraBase(record.Version) is not { } fixedPart ||
            reader.Length < fixedPart + HeaderLength)
        {
            return null;
        }

        Span<byte> header = stackalloc byte[HeaderLength];
        reader.Read(fixedPart, header);
        var width = LittleEndian.U16(header, 0);
        var height = LittleEndian.U16(header, 2);
        if (width == 0 || height == 0 ||
            !LittleEndian.IsRangeWithin(fixedPart + HeaderLength, width * height, reader.Length))
        {
            return null;
        }

        var cells = new byte[width * height];
        reader.Read(fixedPart + HeaderLength, cells);
        return new SceneTileMap(width, height, cells);
    }
}
