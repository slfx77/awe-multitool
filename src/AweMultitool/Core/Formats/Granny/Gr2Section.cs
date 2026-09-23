namespace AweMultitool.Core.Formats.Granny;

/// <summary>
///     One section in a Granny 2 container, including the file-resident compressed bytes and its
///     relocation and marshalling metadata.
/// </summary>
public sealed class Gr2Section
{
    public required int Index { get; init; }

    public required Gr2Compression Compression { get; init; }

    public required int DataOffset { get; init; }

    public required int DataSize { get; init; }

    public required int ExpandedDataSize { get; init; }

    public required int Alignment { get; init; }

    /// <summary>Expanded-byte offset at which 16-bit-marshalled values begin.</summary>
    public required int First16Bit { get; init; }

    /// <summary>Expanded-byte offset at which 8-bit values begin.</summary>
    public required int First8Bit { get; init; }

    public required int RelocationsOffset { get; init; }

    public required IReadOnlyList<Gr2Relocation> Relocations { get; init; }

    public required int MarshallingOffset { get; init; }

    public required IReadOnlyList<Gr2Marshalling> Marshalling { get; init; }

    /// <summary>The bytes stored in the file; compressed sections are not expanded by this reader.</summary>
    public required ReadOnlyMemory<byte> Data { get; init; }
}