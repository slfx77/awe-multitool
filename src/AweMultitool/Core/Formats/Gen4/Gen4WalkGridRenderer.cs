using System.Collections.ObjectModel;
using System.Numerics;
using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Core.Formats.Gen4;

/// <summary>The smallest row-major rectangle containing every marked walk-grid cell.</summary>
public readonly record struct Gen4WalkGridBounds(int X, int Y, int Width, int Height)
{
    public int Right => X + Width - 1;

    public int Bottom => Y + Height - 1;
}

/// <summary>One integer cell addressed by the engine, in stored column/row order.</summary>
public readonly record struct Gen4GridCell(int Column, int Row);

/// <summary>One 3D level object projected onto the walk-grid raster.</summary>
public sealed record Gen4ObjectMarker(
    LevelObject Entity,
    Vector3 WorldPosition,
    Vector2 GridPosition,
    Gen4GridCell Cell);

/// <summary>A rendered generation-4 walk grid and the measurements made during the same pass.</summary>
public sealed record Gen4WalkGridRender
{
    public required CanvasImage Image { get; init; }

    /// <summary>One count for each possible byte value, indexed by that value.</summary>
    public required ReadOnlyCollection<int> CellCounts { get; init; }

    /// <summary>The bounds of all nonzero cells, or <see langword="null"/> for an empty grid.</summary>
    public Gen4WalkGridBounds? MarkedBounds { get; init; }

    public int MarkedCells { get; init; }

    /// <summary>Nonzero cells outside the corpus's known values 1 through 4.</summary>
    public int UnknownCells { get; init; }

    /// <summary>The projected 3D objects drawn over this image, empty for a raw grid render.</summary>
    public required ReadOnlyCollection<Gen4ObjectMarker> ObjectMarkers { get; init; }
}

/// <summary>
/// Turns Nighty Nightmare's fixed 512×512 byte raster into the transparent colour overlay shared by
/// the CLI and GUI.
/// </summary>
/// <remarks>
/// Storage is displayed row-major without a flip: byte <c>y*512+x</c> becomes pixel <c>(x,y)</c>.
/// The engine starts activation slot zero inactive and slots 1 through 9 active; the corpus stores
/// only groups zero through 4 and its scripts toggle groups 1 through 4 with
/// <c>SETCOLLISIONGRID</c>. The colours are categorical display choices, not engine colours. Other
/// nonzero values are magenta so newly observed data stays visible. Optional object
/// markers show authored initial positions only: scripts can move them, and a marker does not claim
/// that its object queries or belongs to the collision group beneath it.
/// </remarks>
public static class Gen4WalkGridRenderer
{
    private const string Object3DPrefix = "CGAMEOBJECT_C3DOBJECT";

    /// <summary>The engine maps 32 world units to one grid cell.</summary>
    public const float WorldUnitsPerCell = 32f;

    /// <summary>World (0,0) lies at stored grid coordinate (64,64).</summary>
    public const float WorldOriginCell = 64f;

    /// <summary>Renders one parsed level's grid.</summary>
    public static Gen4WalkGridRender Render(LevelDocument level)
    {
        ArgumentNullException.ThrowIfNull(level);
        return Render(level.WalkGrid, CancellationToken.None);
    }

    /// <summary>Renders one parsed level's grid while observing cancellation between rows.</summary>
    public static Gen4WalkGridRender Render(
        LevelDocument level, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(level);
        return Render(level.WalkGrid, cancellationToken);
    }

    /// <summary>Renders a level grid and optionally overlays every positioned 3D object.</summary>
    public static Gen4WalkGridRender Render(
        LevelDocument level, bool includeObjectMarkers, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(level);
        var grid = Render(level.WalkGrid, cancellationToken);
        return includeObjectMarkers ? AddObjectMarkers(grid, level.Objects, cancellationToken) : grid;
    }

    /// <summary>Renders exactly one 512×512 grid.</summary>
    public static Gen4WalkGridRender Render(ReadOnlySpan<byte> cells) =>
        Render(cells, CancellationToken.None);

    /// <summary>Renders exactly one 512×512 grid while observing cancellation between rows.</summary>
    public static Gen4WalkGridRender Render(
        ReadOnlySpan<byte> cells, CancellationToken cancellationToken)
    {
        if (cells.Length != LevelDocument.WalkGridBytes)
        {
            throw new ArgumentException(
                $"A generation-4 walk grid must contain exactly {LevelDocument.WalkGridBytes} bytes.",
                nameof(cells));
        }

        var rgba = new byte[checked(cells.Length * 4)];
        var counts = new int[byte.MaxValue + 1];
        var minX = LevelDocument.WalkGridSide;
        var minY = LevelDocument.WalkGridSide;
        var maxX = -1;
        var maxY = -1;
        var marked = 0;
        var unknown = 0;

        for (var y = 0; y < LevelDocument.WalkGridSide; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            for (var x = 0; x < LevelDocument.WalkGridSide; x++)
            {
                var index = (y * LevelDocument.WalkGridSide) + x;
                var value = cells[index];
                counts[value]++;

                var (r, g, b, a) = Color(value);
                var pixel = index * 4;
                rgba[pixel] = r;
                rgba[pixel + 1] = g;
                rgba[pixel + 2] = b;
                rgba[pixel + 3] = a;

                if (value == 0)
                {
                    continue;
                }

                marked++;
                if (value > 4)
                {
                    unknown++;
                }

                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
        }

        return new Gen4WalkGridRender
        {
            Image = new CanvasImage(
                LevelDocument.WalkGridSide, LevelDocument.WalkGridSide, 32, rgba),
            CellCounts = Array.AsReadOnly(counts),
            MarkedBounds = marked == 0
                ? null
                : new Gen4WalkGridBounds(
                    minX, minY, (maxX - minX) + 1, (maxY - minY) + 1),
            MarkedCells = marked,
            UnknownCells = unknown,
            ObjectMarkers = Array.AsReadOnly(Array.Empty<Gen4ObjectMarker>()),
        };
    }

    /// <summary>
    /// Projects world X/Y onto fractional stored grid column/row using the recovered runtime lookup.
    /// Z is vertical and does not enter the map.
    /// </summary>
    public static Vector2 WorldToGrid(Vector2 world) => new(
        WorldOriginCell - (world.Y / WorldUnitsPerCell),
        WorldOriginCell + (world.X / WorldUnitsPerCell));

    /// <summary>
    /// Converts world X/Y to the exact integer cell selected by the engine's truncating lookup.
    /// </summary>
    public static Gen4GridCell WorldToCell(Vector2 world)
    {
        // The retail x86 path loads the single-precision position and integer constants into x87,
        // then keeps the add/subtract and divide in extended precision until __ftol truncates it.
        // Promoting the exact float inputs to double prevents a managed float add from rounding a
        // value just below a cell boundary onto that boundary.
        var origin = (double)WorldOriginCell * WorldUnitsPerCell;
        return new Gen4GridCell(
            (int)((origin - world.Y) / WorldUnitsPerCell),
            (int)((world.X + origin) / WorldUnitsPerCell));
    }

    /// <summary>Maps a fractional stored grid column/row back to world X/Y.</summary>
    public static Vector2 GridToWorld(Vector2 grid) => new(
        WorldUnitsPerCell * (grid.Y - WorldOriginCell),
        WorldUnitsPerCell * (WorldOriginCell - grid.X));

    /// <summary>The stable display colour for one stored cell value, as straight RGBA.</summary>
    public static (byte R, byte G, byte B, byte A) Color(byte cell) => cell switch
    {
        0 => (0x00, 0x00, 0x00, 0x00),
        1 => (0x4C, 0xAF, 0x50, 0xFF),
        2 => (0xFF, 0xC1, 0x07, 0xFF),
        3 => (0xF4, 0x43, 0x36, 0xFF),
        4 => (0x21, 0x96, 0xF3, 0xFF),
        _ => (0x9C, 0x27, 0xB0, 0xFF),
    };

    private static Gen4WalkGridRender AddObjectMarkers(
        Gen4WalkGridRender grid,
        IReadOnlyList<LevelObject> objects,
        CancellationToken cancellationToken)
    {
        var markers = new List<Gen4ObjectMarker>();
        foreach (var entity in objects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!entity.ClassName.StartsWith(Object3DPrefix, StringComparison.Ordinal) ||
                !entity.TryGetPosition(out var world))
            {
                continue;
            }

            var gridPosition = WorldToGrid(new Vector2(world.X, world.Y));
            var cell = WorldToCell(new Vector2(world.X, world.Y));
            if ((uint)cell.Column >= LevelDocument.WalkGridSide ||
                (uint)cell.Row >= LevelDocument.WalkGridSide)
            {
                continue;
            }

            markers.Add(new Gen4ObjectMarker(entity, world, gridPosition, cell));
        }

        var rgba = (byte[])grid.Image.Rgba.Clone();
        foreach (var cell in markers.Select(static marker => marker.Cell))
        {
            var x = cell.Column;
            var y = cell.Row;
            for (var dy = -1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    SetPixel(rgba, x + dx, y + dy, 0x18, 0x18, 0x18);
                }
            }
        }

        foreach (var cell in markers.Select(static marker => marker.Cell))
        {
            SetPixel(
                rgba,
                cell.Column,
                cell.Row,
                0xFF,
                0xFF,
                0xFF);
        }

        return grid with
        {
            Image = grid.Image with { Rgba = rgba },
            ObjectMarkers = Array.AsReadOnly(markers.ToArray()),
        };
    }

    private static void SetPixel(byte[] rgba, int x, int y, byte r, byte g, byte b)
    {
        if ((uint)x >= LevelDocument.WalkGridSide || (uint)y >= LevelDocument.WalkGridSide)
        {
            return;
        }

        var offset = ((y * LevelDocument.WalkGridSide) + x) * 4;
        rgba[offset] = r;
        rgba[offset + 1] = g;
        rgba[offset + 2] = b;
        rgba[offset + 3] = byte.MaxValue;
    }
}
