namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>A parsed <c>.ASE</c> file.</summary>
public sealed class AseScene
{
    public required string Name { get; init; }

    /// <summary>The validated export revision for strict parsing, or null when legacy parsing did not inspect it.</summary>
    public int? Revision { get; init; }

    /// <summary>
    ///     The file this was read from, which is the key the engine's class table is indexed by.
    /// </summary>
    public string? SourceFile { get; init; }

    /// <summary>An optional exact source identity independent of the basename used by the native class table.</summary>
    public string? SourceIdentity { get; init; }

    public required IReadOnlyList<AseMaterial> Materials { get; init; }

    public required IReadOnlyList<AseGeometryObject> Objects { get; init; }

    public int FirstFrame { get; init; }

    public int LastFrame { get; init; }

    /// <summary>Frames per second the scene was authored at.</summary>
    public int FrameSpeed { get; init; } = 30;

    /// <summary>Ticks per frame. Always <c>4800 / FrameSpeed</c> in this game's exports.</summary>
    public int TicksPerFrame { get; init; } = 160;
}
