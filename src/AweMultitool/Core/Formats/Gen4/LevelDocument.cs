namespace AweMultitool.Core.Formats.Gen4;

/// <summary>
///     A generation-4 level file — the extensionless binary a <c>Levelfile</c> directory holds. It is a
///     header, a flat object stream, a one-byte trailer and a fixed 512×512 walk grid.
/// </summary>
/// <remarks>
///     The file states no lengths, so exact byte consumption is the only integrity check, exactly as in
///     the scene stream. The one thing that makes it walkable is that every object writes its full class
///     name, and the bytes after its property list — the <em>class tail</em> — are sized by that name's
///     prefix: a <c>C2DSPRITE</c> is 240, a <c>C3DPARTICLES</c> is nothing, and a <c>C3DOBJECT</c> is
///     <c>756 + 68·animCount</c> where the count is a word inside the tail. An unseen subclass inherits
///     its parent's tail for free, which is why the inline name beats a compiled-in registry.
/// </remarks>
public sealed class LevelDocument
{
    /// <summary>The one version every level file carries.</summary>
    public const uint FormatVersion = 260;

    /// <summary>The walk grid is a fixed square raster, one byte per cell.</summary>
    public const int WalkGridSide = 512;

    /// <summary>The walk grid's byte length, <c>512 × 512</c>.</summary>
    public const int WalkGridBytes = WalkGridSide * WalkGridSide;

    public required string Name { get; init; }

    public required uint Version { get; init; }

    /// <summary>The eight header floats; the first seven are identical across every level file.</summary>
    public required IReadOnlyList<float> Parameters { get; init; }

    public required IReadOnlyList<LevelObject> Objects { get; init; }

    /// <summary>The 262,144-byte walk grid, or empty when the file stopped short of it.</summary>
    public required byte[] WalkGrid { get; init; }

    public required int Length { get; init; }

    /// <summary>How many bytes the walk accounted for. Equal to <see cref="Length" /> when whole.</summary>
    public required int BytesConsumed { get; init; }

    /// <summary>Whether every byte was accounted for — the only correctness gate the format offers.</summary>
    public bool IsComplete => BytesConsumed == Length;

    /// <summary>Whether the walk grid marks any cell — nine of the sixteen are entirely zero.</summary>
    public bool HasWalkGrid => WalkGrid.Length == WalkGridBytes && Array.Exists(WalkGrid, cell => cell != 0);
}