// SPDX-License-Identifier: 0BSD

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Owns original four-byte Granny 2 weights and ordered mapped joint slots before compatibility projection.</summary>
/// <remarks>This is retained source data, not a declaration of the source game's deformation arithmetic.</remarks>
internal sealed class ModelGranny2SkinSource
{
    /// <summary>Copies complete vertex-major rows without decoding weights, pruning zeros or merging repeated joints.</summary>
    /// <param name="jointIndices">Four mapped skeleton-palette slots per vertex, including zero-weight slots.</param>
    /// <param name="weights">The original four unsigned weight bytes per vertex, in the same order.</param>
    /// <param name="cancellationToken">Cancellation observed before copying and between bounded validation batches.</param>
    /// <exception cref="ArgumentException">The parallel buffers do not contain complete four-slot rows.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A source slot has no valid nonnegative joint mapping.</exception>
    /// <exception cref="OperationCanceledException">Copying or validation was canceled.</exception>
    internal ModelGranny2SkinSource(ReadOnlySpan<int> jointIndices, ReadOnlySpan<byte> weights,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (jointIndices.Length != weights.Length || jointIndices.Length % 4 != 0)
            throw new ArgumentException("Granny 2 skin buffers require parallel complete four-slot rows.");
        for (var index = 0; index < jointIndices.Length; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (jointIndices[index] < 0) throw new ArgumentOutOfRangeException(nameof(jointIndices));
        }
        JointIndices = Array.AsReadOnly(jointIndices.ToArray());
        Weights = Array.AsReadOnly(weights.ToArray());
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>Original vertex count, independent of triangle-group selection.</summary>
    internal int VertexCount => JointIndices.Count / 4;

    /// <summary>Original vertex-major mapped palette slots, including duplicates and zero-weight slots.</summary>
    internal IReadOnlyList<int> JointIndices { get; }

    /// <summary>Original vertex-major unsigned bytes, without normalization or a sum-to-255 requirement.</summary>
    internal IReadOnlyList<byte> Weights { get; }
}
