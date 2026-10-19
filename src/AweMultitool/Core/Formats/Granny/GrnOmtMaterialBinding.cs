// SPDX-License-Identifier: 0BSD
using System.Security.Cryptography;
using AweMultitool.Core.Formats.Mesh.Omt;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Owns one exact same-stem OMT material occurrence without retaining its input stream.</summary>
internal sealed class GrnOmtMaterialBinding
{
    private readonly byte[] _originalBytes;

    /// <summary>Copies the bounded original payload beside its source-preserving material and exact occurrence.</summary>
    /// <param name="material">The parsed material; catalog admission requires original revision-one fields.</param>
    /// <param name="location">The exact container occurrence and material byte range.</param>
    /// <param name="originalBytes">The complete material payload copied before the caller retires its source.</param>
    /// <param name="chunkId">The unchanged signed chunk identifier.</param>
    /// <param name="directoryOrdinal">The original all-entry ordinal, independent of names or IDs.</param>
    /// <param name="containerSha256">A previously measured complete-container digest, or null when only range reads are known.</param>
    internal GrnOmtMaterialBinding(OmMaterial material, SceneSourceLocation location,
        ReadOnlyMemory<byte> originalBytes, int chunkId = 0, int directoryOrdinal = 0,
        string? containerSha256 = null)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentOutOfRangeException.ThrowIfNegative(directoryOrdinal);
        if (originalBytes.Length > OmMaterialFile.MaximumSourcePayloadBytes)
        {
            throw new InvalidDataException("The original OMT material exceeds its 1 MiB payload limit.");
        }
        Material = material;
        Location = location;
        _originalBytes = originalBytes.ToArray();
        ChunkId = chunkId;
        DirectoryOrdinal = directoryOrdinal;
        ContainerSha256 = containerSha256;
        PayloadSha256 = Convert.ToHexStringLower(SHA256.HashData(_originalBytes));
    }

    /// <summary>The parsed material, including its original fields and complete trailer.</summary>
    internal OmMaterial Material { get; }
    /// <summary>The exact source occurrence and material byte range.</summary>
    internal SceneSourceLocation Location { get; }
    /// <summary>The private complete original payload, independent of source retirement or mutation.</summary>
    internal ReadOnlyMemory<byte> OriginalBytes => _originalBytes;
    /// <summary>The original signed chunk identifier.</summary>
    internal int ChunkId { get; }
    /// <summary>The original all-entry directory ordinal.</summary>
    internal int DirectoryOrdinal { get; }
    /// <summary>The measured whole-container digest when already available; never inferred from range reads.</summary>
    internal string? ContainerSha256 { get; }
    /// <summary>The lowercase SHA-256 of precisely the complete owned material payload.</summary>
    internal string PayloadSha256 { get; }
}
