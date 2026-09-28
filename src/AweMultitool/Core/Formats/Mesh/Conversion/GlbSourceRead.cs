using Slfx77.Multitool.Media.IO;
using Slfx77.Multitool.Media.Models.Import;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Applies the Shared scene import budget before retaining bytes for a native GLB preview.</summary>
internal static class GlbSourceRead
{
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
