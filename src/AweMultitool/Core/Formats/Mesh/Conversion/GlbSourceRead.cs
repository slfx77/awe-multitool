using System.Buffers.Binary;
using Slfx77.Multitool.Media.IO;
using Slfx77.Multitool.Media.Models.Import;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Applies the Shared scene import budget before retaining bytes for a native GLB preview.</summary>
internal static class GlbSourceRead
{
    /// <summary>Checks the established raw-copy header contract without inspecting or rewriting the payload.</summary>
    /// <param name="header">At least the first twelve bytes, or the complete input for a shorter file.</param>
    /// <param name="sourceLength">The complete source extent captured from the retained input.</param>
    /// <param name="path">The source path used only to label a rejected file.</param>
    /// <exception cref="InvalidDataException">The magic, version or declared complete length is invalid.</exception>
    /// <remarks>Raw export historically validates this header only. Native preview performs its additional
    /// admission after reading; this method does not require native renderer or importer capabilities.</remarks>
    internal static void ValidateHeader(ReadOnlySpan<byte> header, long sourceLength, string path)
    {
        const uint Magic = 0x46546c67;
        if (header.Length < 12 || sourceLength < 12 ||
            BinaryPrimitives.ReadUInt32LittleEndian(header) != Magic ||
            BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) != 2 ||
            BinaryPrimitives.ReadUInt32LittleEndian(header[8..]) != sourceLength)
            throw new InvalidDataException($"{Path.GetFileName(path)} is not a valid glTF 2 binary.");
    }

    /// <summary>Reads one source with bounded read requests and the existing preview or raw-output size policy.</summary>
    /// <param name="path">The exact source file, opened once without changing its contents.</param>
    /// <param name="prepareNative">Whether the bytes will be imported into the Shared scene model.</param>
    /// <param name="fingerprint">Optional transcript of the same complete bytes supplied to the importer.</param>
    /// <param name="cancellationToken">Cancels before allocation, between reads and during transcript hashing.</param>
    /// <returns>One owned source buffer, retaining original chunk layout and padding.</returns>
    /// <exception cref="InvalidDataException">Native input exceeds the existing Shared import byte limit.</exception>
    /// <exception cref="IOException">The file cannot be read or changes length during the read.</exception>
    /// <exception cref="NotSupportedException">Raw output exceeds the runtime array limit.</exception>
    /// <exception cref="OperationCanceledException">The request or fingerprint lifetime is canceled.</exception>
    /// <remarks>Raw export and compatibility capture do not inherit the native import limit.
    /// Header and scene validation remain with the caller; this does not add a GLB interpretation.</remarks>
    internal static byte[] Read(string path, bool prepareNative, SourceReadFingerprint? fingerprint,
        CancellationToken cancellationToken)
    {
        var maximumBytes = prepareNative ? new SceneGlbImportLimits().MaximumInputBytes : Array.MaxLength;
        try
        {
            return SourceFileRead.ReadAllBytes(path, maximumBytes, fingerprint, cancellationToken);
        }
        catch (NotSupportedException failure) when (prepareNative)
        {
            throw new InvalidDataException("GLB input exceeds its byte limit.", failure);
        }
    }
}
