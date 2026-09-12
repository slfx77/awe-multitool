namespace AweMultitool.Core.Formats.Archives;

/// <summary>
///     One addressable item inside a container, independent of which container produced it.
/// </summary>
public sealed class ArchiveEntry
{
    /// <summary>Leaf name, e.g. <c>level1.omt</c> or <c>triger</c>.</summary>
    public string Name { get; init; } = "";

    /// <summary>
    ///     Parent path within the container. For InstallShield cabinets this is the cabinet directory
    ///     (<c>omt</c>, <c>ASE</c>, …); for OMT containers it is the chunk type code (<c>Canv</c>,
    ///     <c>Wave</c>, …).
    /// </summary>
    public string Directory { get; init; } = "";

    /// <summary>Decoded length in bytes.</summary>
    public long Size { get; init; }

    /// <summary>Offset of the stored bytes within the container that holds the data.</summary>
    public long Offset { get; init; }

    /// <summary>Whether <see cref="Offset" /> addresses compressed rather than plain bytes.</summary>
    public bool IsCompressed { get; init; }

    /// <summary>Stored length when <see cref="IsCompressed" />; otherwise zero.</summary>
    public long CompressedSize { get; init; }

    /// <summary>Container-specific identifier. OMT chunk id, or -1 when the container has none.</summary>
    public int Id { get; init; } = -1;

    /// <summary>
    ///     Which data volume holds the bytes, for multi-volume containers. InstallShield 7 cabinets
    ///     spread their payload across <c>DATA1.CAB</c>, <c>DATA2.CAB</c>, …; everything else is 1.
    /// </summary>
    public int Volume { get; init; } = 1;

    public string FullName => string.IsNullOrEmpty(Directory) ? Name : $"{Directory}/{Name}";

    public override string ToString()
    {
        return FullName;
    }
}