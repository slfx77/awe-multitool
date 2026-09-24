using System.Globalization;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>Retains one OMT container and serves its exact directory occurrences through bounded cursors.</summary>
/// <remarks>Only directory metadata remains in memory. Each cursor has a bounded read buffer and retains
/// the opened file across pathname replacement. Callers serialize reads when supplying a fingerprint;
/// their operation token controls each parse. Retiring the source leaves already admitted cursors usable.</remarks>
public sealed class OmSceneSource : IDisposable, IAsyncDisposable
{
    private const int ReadBufferBytes = 16 * 1024;
    private readonly RetainedReadOnlySource _source;
    private readonly SourceReadFingerprint? _fingerprint;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<ArchiveEntry, int> _ordinals = new(ReferenceEqualityComparer.Instance);

    /// <summary>Reads directory metadata from the owned source and records the original occurrence order.</summary>
    /// <param name="path">The full source identity.</param>
    /// <param name="source">The retained handle, released by the factory if construction fails.</param>
    /// <param name="fingerprint">Optional observation of bytes delivered to each parser.</param>
    /// <param name="cancellationToken">Cancels bounded metadata reads.</param>
    private OmSceneSource(string path, RetainedReadOnlySource source,
        SourceReadFingerprint? fingerprint, CancellationToken cancellationToken)
    {
        Path = path;
        _source = source;
        _fingerprint = fingerprint;
        _cancellationToken = cancellationToken;
        using var stream = OpenRange(0, source.Length, path + "\0omt-directory", cancellationToken);
        Entries = Array.AsReadOnly(OmtFile.Read(stream, cancellationToken).Entries.ToArray());
        for (var index = 0; index < Entries.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _ordinals.Add(Entries[index], index);
        }
    }

    /// <summary>Gets the full path retained as identity; subsequent reads use the opened handle.</summary>
    public string Path { get; }

    /// <summary>Gets the captured container extent without reading its payload.</summary>
    public long Length => _source.Length;

    /// <summary>Gets the original ordered directory occurrences, including their container-relative ranges.</summary>
    public IReadOnlyList<ArchiveEntry> Entries { get; }

    /// <summary>Gets the source lifetime used to reject obsolete parse work after replacement.</summary>
    internal CancellationToken SourceCancellationToken => _cancellationToken;

    /// <summary>Returns the original directory position of this exact retained occurrence, rejecting foreign snapshots.</summary>
    /// <param name="entry">An original instance from this source's directory.</param>
    /// <returns>The all-entry ordinal before type filtering or display sorting.</returns>
    /// <exception cref="ArgumentException">The occurrence belongs to another directory snapshot.</exception>
    internal int GetOrdinal(ArchiveEntry entry) => _ordinals.TryGetValue(entry, out var ordinal)
        ? ordinal : throw new ArgumentException("The OMT occurrence belongs to another directory snapshot.", nameof(entry));

    /// <summary>Opens and validates one OMT directory without loading the complete container.</summary>
    /// <param name="path">The container to open once.</param>
    /// <param name="fingerprint">Optional shared transcript; decoding must finish before it is completed.</param>
    /// <param name="cancellationToken">Cancellation during opening and directory parsing.</param>
    /// <returns>An owning source which the caller retires after its consumers finish.</returns>
    /// <exception cref="InvalidDataException">The OMT directory is unsupported or malformed.</exception>
    /// <exception cref="IOException">The file cannot be opened or read.</exception>
    /// <exception cref="OperationCanceledException">Opening or directory parsing was canceled.</exception>
    public static OmSceneSource Open(string path, SourceReadFingerprint? fingerprint = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = System.IO.Path.GetFullPath(path);
        var source = RetainedReadOnlySource.OpenFile(fullPath);
        try { return new OmSceneSource(fullPath, source, fingerprint, cancellationToken); }
        catch
        {
            source.Dispose();
            throw;
        }
    }

    /// <summary>Opens an independent bounded cursor for an exact occurrence in this source's directory.</summary>
    /// <param name="entry">The original entry instance from <see cref="Entries"/>.</param>
    /// <param name="cancellationToken">Cancels admission; parsers must also receive their operation token.</param>
    /// <returns>A readable, seekable leaf stream which owns its buffer and retained read admission.</returns>
    /// <exception cref="ArgumentException">The entry belongs to another directory snapshot.</exception>
    /// <exception cref="ObjectDisposedException">The source has retired.</exception>
    /// <exception cref="OperationCanceledException">Read admission or fingerprint observation was canceled.</exception>
    /// <remarks>Close the cursor after parsing, including failures, to finish its optional read transcript.</remarks>
    public Stream OpenRead(ArchiveEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _cancellationToken.ThrowIfCancellationRequested();
        cancellationToken.ThrowIfCancellationRequested();
        if (!_ordinals.TryGetValue(entry, out var ordinal))
            throw new ArgumentException("The OMT occurrence belongs to another directory snapshot.", nameof(entry));
        var identity = string.Create(CultureInfo.InvariantCulture,
            $"{Path}\0omt-leaf:{entry.Directory.Length}:{entry.Directory}:{entry.Id}:{entry.Offset}:{entry.Size}:{ordinal}");
        return OpenRange(entry.Offset, entry.Size, identity, cancellationToken);
    }

    /// <summary>Rejects new cursors and releases the handle after admitted reads close.</summary>
    public void Dispose() => _source.Dispose();

    /// <summary>Retires the source and waits for all admitted cursors and the owned handle to close.</summary>
    /// <returns>The retained source's shared retirement completion.</returns>
    public ValueTask DisposeAsync() => _source.DisposeAsync();

    /// <summary>Buffers small parser reads below the observer so the transcript sees only delivered bytes.</summary>
    /// <param name="offset">The container-relative beginning of the allowed range.</param>
    /// <param name="length">The captured range length.</param>
    /// <param name="identity">The deterministic directory or leaf occurrence identity.</param>
    /// <param name="cancellationToken">Cancellation before admission.</param>
    /// <returns>The owning observed or unobserved cursor, with a fixed maximum read buffer.</returns>
    private Stream OpenRange(long offset, long length, string identity, CancellationToken cancellationToken)
    {
        var cursor = _source.OpenRead(offset, length, cancellationToken);
        Stream? buffered = null;
        try
        {
            buffered = new BufferedStream(cursor, ReadBufferBytes);
            return _fingerprint is null ? buffered : _fingerprint.ObserveReads(identity, buffered);
        }
        catch
        {
            if (buffered is null) cursor.Dispose();
            else buffered.Dispose();
            throw;
        }
    }
}
