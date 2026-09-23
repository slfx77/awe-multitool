namespace AweMultitool.Core.Formats.Granny;

/// <summary>
///     One record in a Granny 1 file: a tagged node in the section's tree, with its payload bytes.
/// </summary>
/// <remarks>
///     The tag is a little-endian <c>0xca5e_GG_NN</c> code. Its low sixteen bits are the record
///     <see cref="Code" /> (<c>0x0506</c> a bone, <c>0x0801</c> positions), and the <c>GG</c> byte is the
///     <see cref="Group" /> that partitions the vocabulary into subsystems — skeleton, mesh, material,
///     animation. A grouping node has an empty payload and owns the next <see cref="DescendantCount" />
///     records as its subtree.
/// </remarks>
public sealed class GrannyRecord
{
    public required uint Tag { get; init; }

    public required ReadOnlyMemory<byte> Payload { get; init; }

    public required int DescendantCount { get; init; }

    /// <summary>The low sixteen bits, e.g. <c>0x0506</c>.</summary>
    public int Code => (int)(Tag & 0xFFFF);

    /// <summary>The <c>GG</c> byte, e.g. <c>0x05</c> for the skeleton group.</summary>
    public int Group => (int)((Tag >> 8) & 0xFF);
}