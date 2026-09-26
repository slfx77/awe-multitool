using System.Globalization;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Reads model texture metadata and selected canvases through one retained OMT handle.</summary>
/// <remarks>Each cursor is bounded and contributes its actual reads to the optional fingerprint.
/// Unrelated chunk bodies are never copied or hashed. The source survives pathname replacement,
/// but does not promise an immutable snapshot of external in-place changes.</remarks>
internal sealed class OmtModelTextureSource : IDisposable
{
    private readonly RetainedReadOnlySource _source;
    private readonly SourceReadFingerprint? _fingerprint;
    private readonly string _path;

    /// <summary>Opens the original file once without reading or copying its payload.</summary>
    /// <param name="path">The original container pathname.</param>
    /// <param name="fingerprint">Borrowed exact-read transcript, or null when no cache identity is needed.</param>
    /// <param name="cancellationToken">Cancels before opening the source.</param>
    internal OmtModelTextureSource(string path, SourceReadFingerprint? fingerprint,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        fingerprint?.ThrowIfCancellationRequested();
        _path = Path.GetFullPath(path);
        _fingerprint = fingerprint;
        _source = RetainedReadOnlySource.OpenFile(_path);
    }

    /// <summary>Reads directory names and ranges without consuming any chunk bodies.</summary>
    /// <param name="cancellationToken">Cancels metadata reads and directory traversal.</param>
    /// <returns>The existing directory projection and duplicate-name policy.</returns>
    internal OmtDirectory ReadDirectory(CancellationToken cancellationToken)
    {
        using var stream = OpenRange(0, _source.Length, cancellationToken);
        return OmtFile.Read(stream, cancellationToken);
    }

    /// <summary>Reads the existing ordered canvas catalog and nullable header facts.</summary>
    /// <param name="cancellationToken">Cancels directory and canvas-header reads.</param>
    /// <returns>The original live canvas occurrences without decoded pixel bodies.</returns>
    internal IReadOnlyList<CanvasRef> ReadCanvases(CancellationToken cancellationToken)
    {
        using var stream = OpenRange(0, _source.Length, cancellationToken);
        return CanvasCatalog.ReadLive(_path, stream, cancellationToken);
    }

    /// <summary>Decodes only the selected original canvas through the existing decoder's range and geometry validation.</summary>
    /// <param name="offset">The selected source-relative byte offset.</param>
    /// <param name="length">The exact canvas extent.</param>
    /// <param name="name">The original texture name.</param>
    /// <param name="chunkId">The source chunk identifier.</param>
    /// <param name="cancellationToken">Cancels header inspection, pixel decoding and publication.</param>
    /// <returns>Owned PNG pixels and the unchanged alpha and source metadata.</returns>
    /// <exception cref="InvalidDataException">The selected leaf is not a readable canvas.</exception>
    /// <remarks>Storage scales with the selected decoded image and PNG, never with the enclosing OMT size.
    /// Thumbnail-cache admission limits do not restrict full model texture fidelity.</remarks>
    internal ModelTexture ReadTexture(long offset, long length, string name, int chunkId,
        CancellationToken cancellationToken)
    {
        using var stream = OpenRange(offset, length, cancellationToken);
        return CanvasTexture.From(OmtTextureSource.Encode(stream, name, cancellationToken), name, chunkId);
    }

    /// <summary>Opens one observed range over the retained handle, without transferring the fingerprint owner.</summary>
    /// <param name="offset">The first original container byte.</param>
    /// <param name="length">The bounded readable extent.</param>
    /// <param name="cancellationToken">Cancels cursor admission.</param>
    /// <returns>A caller-owned cursor, whose disposal completes its exact-read transcript entry.</returns>
    private Stream OpenRange(long offset, long length, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _fingerprint?.ThrowIfCancellationRequested();
        var stream = _source.OpenRead(offset, length, cancellationToken);
        // ObserveReads closes the transferred cursor even when observer construction fails.
        return _fingerprint?.ObserveReads(string.Create(CultureInfo.InvariantCulture, $"{_path}::omt[{offset},{length}]"), stream)
            ?? stream;
    }

    /// <summary>Releases the retained file after the synchronous metadata and decoder cursors have closed.</summary>
    public void Dispose() => _source.Dispose();
}
