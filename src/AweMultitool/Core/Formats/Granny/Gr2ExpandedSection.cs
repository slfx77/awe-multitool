namespace AweMultitool.Core.Formats.Granny;

/// <summary>
///     One decompressed Granny 2 section. Its bytes remain in their own logical address space; pointer
///     fix-ups are represented by <see cref="Relocations" /> rather than written into the byte array.
/// </summary>
public sealed class Gr2ExpandedSection
{
    internal Gr2ExpandedSection(
        Gr2Section source,
        ReadOnlyMemory<byte> data,
        IReadOnlyDictionary<int, Gr2Address> relocations)
    {
        Source = source;
        Data = data;
        Relocations = relocations;
    }

    public Gr2Section Source { get; }

    public int Index => Source.Index;

    public ReadOnlyMemory<byte> Data { get; }

    /// <summary>Pointer-slot offset to logical target address.</summary>
    public IReadOnlyDictionary<int, Gr2Address> Relocations { get; }

    /// <summary>
    ///     Byte-order marshalling metadata retained from the container. AWE's files and the managed
    ///     reader are both little-endian, so no marshalling transform is needed here.
    /// </summary>
    public IReadOnlyList<Gr2Marshalling> Marshalling => Source.Marshalling;
}