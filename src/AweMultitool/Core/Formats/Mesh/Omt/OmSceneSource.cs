using System.Globalization;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Mesh.Omt;

/// <summary>Serves one owned or borrowed OMT directory's exact occurrences through bounded cursors.</summary>
/// <remarks>Only directory metadata remains in memory. Owned-file cursors have fixed read buffers and retain
/// the opened file across pathname replacement. Borrowed cursors follow the external source's snapshot and
/// buffering contract, which may reject changed files. Callers serialize reads when supplying a fingerprint;
/// their operation token controls each parse. Retiring this source leaves already admitted cursors usable.</remarks>
public sealed class OmSceneSource : IDisposable, IAsyncDisposable
{
    private const int ReadBufferBytes = 16 * 1024;
    private readonly RetainedReadOnlySource? _source;
    private readonly Func<ArchiveEntry, CancellationToken, Stream>? _borrowedOpenRead;
    private readonly object _borrowedGate = new();
    private readonly long _length;
    private bool _borrowedRetired;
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
        _length = source.Length;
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

    /// <summary>Freezes borrowed directory references without opening or taking ownership of their source.</summary>
    /// <param name="identity">The caller's stable container identity, which need not be a filesystem path.</param>
    /// <param name="length">The captured container length.</param>
    /// <param name="entries">The original directory occurrences in their source order.</param>
    /// <param name="openRead">Creates independently owned, bounded cursors for the retained occurrences.</param>
    /// <param name="cancellationToken">The borrowed source lifetime used to cancel parsing.</param>
    private OmSceneSource(string identity, long length, IReadOnlyList<ArchiveEntry> entries,
        Func<ArchiveEntry, CancellationToken, Stream> openRead, CancellationToken cancellationToken)
    {
        Path = identity;
        _length = length;
        _borrowedOpenRead = openRead;
        _cancellationToken = cancellationToken;
        var retained = new ArchiveEntry[entries.Count];
        for (var index = 0; index < retained.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = entries[index];
            if (entry is null || !_ordinals.TryAdd(entry, index))
                throw new ArgumentException("Each OMT occurrence must be a distinct non-null entry instance.", nameof(entries));
            retained[index] = entry;
        }
        Entries = Array.AsReadOnly(retained);
    }

    /// <summary>Gets the full owned file path or caller-supplied stable identity of a borrowed container.</summary>
    public string Path { get; }

    /// <summary>Gets the captured container extent without reading its payload.</summary>
    public long Length => _length;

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

    /// <summary>Borrows an existing OMT directory and cursor factory without reopening or buffering its container.</summary>
    /// <param name="identity">The stable original container identity, not a temporary materialization path.</param>
    /// <param name="length">The nonnegative captured container length, used only as metadata.</param>
    /// <param name="entries">Original entry references in directory order; the list is copied but entries are retained.</param>
    /// <param name="openRead">Returns a readable, seekable cursor starting at zero and bounded to the requested leaf.</param>
    /// <param name="cancellationToken">Cancels source admission and, through the scene builder, each leaf parse.</param>
    /// <returns>A borrower which rejects new cursors after retirement without retiring the external source.</returns>
    /// <exception cref="ArgumentException">The identity is empty or entries contain null or repeated instances.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The captured length is negative.</exception>
    /// <exception cref="OperationCanceledException">Directory retention was canceled.</exception>
    /// <remarks>The caller keeps the source and callback alive through all reads. Each returned cursor belongs
    /// to its reader and remains independent of this borrower's retirement. The callback must not return a shared
    /// cursor. Scene parsing combines source and operation cancellation before requesting leaves.</remarks>
    internal static OmSceneSource Borrow(string identity, long length, IReadOnlyList<ArchiveEntry> entries,
        Func<ArchiveEntry, CancellationToken, Stream> openRead, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrEmpty(identity);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(openRead);
        return new OmSceneSource(identity, length, entries, openRead, cancellationToken);
    }

    /// <summary>Opens an independent bounded cursor for an exact occurrence in this source's directory.</summary>
    /// <param name="entry">The original entry instance from <see cref="Entries"/>.</param>
    /// <param name="cancellationToken">Cancels admission; parsers must also receive their operation token.</param>
    /// <returns>A readable, seekable leaf stream owned by its reader. File-backed cursors also own a fixed buffer
    /// and retained read admission; borrowed cursors retain their external source's ownership contract.</returns>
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
        if (_borrowedOpenRead is not null) return OpenBorrowedRead(entry, cancellationToken);
        var identity = string.Create(CultureInfo.InvariantCulture,
            $"{Path}\0omt-leaf:{entry.Directory.Length}:{entry.Directory}:{entry.Id}:{entry.Offset}:{entry.Size}:{ordinal}");
        return OpenRange(entry.Offset, entry.Size, identity, cancellationToken);
    }

    /// <summary>Rejects new cursors; an owned file closes after its reads, while a borrowed source remains caller-owned.</summary>
    public void Dispose()
    {
        if (_source is not null) _source.Dispose();
        else lock (_borrowedGate) _borrowedRetired = true;
    }

    /// <summary>Retires the source, awaiting owned file reads but never waiting for or closing borrowed cursors.</summary>
    /// <returns>The owned source's retirement completion, or an already completed borrowed retirement.</returns>
    public ValueTask DisposeAsync()
    {
        if (_source is not null) return _source.DisposeAsync();
        Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>Serializes borrowed admission with retirement without taking ownership of successful cursors.</summary>
    /// <param name="entry">An exact retained occurrence.</param>
    /// <param name="cancellationToken">The operation lifetime passed to the external cursor factory.</param>
    /// <returns>The independent leaf cursor, owned by the reader after successful admission.</returns>
    /// <exception cref="ObjectDisposedException">The borrower has retired.</exception>
    /// <exception cref="InvalidDataException">The factory did not return a readable, seekable bounded leaf.</exception>
    /// <exception cref="OperationCanceledException">Either lifetime was canceled before admission completed.</exception>
    private Stream OpenBorrowedRead(ArchiveEntry entry, CancellationToken cancellationToken)
    {
        lock (_borrowedGate)
        {
            ObjectDisposedException.ThrowIf(_borrowedRetired, this);
            _cancellationToken.ThrowIfCancellationRequested();
            cancellationToken.ThrowIfCancellationRequested();
            var stream = _borrowedOpenRead!(entry, cancellationToken);
            try
            {
                _cancellationToken.ThrowIfCancellationRequested();
                cancellationToken.ThrowIfCancellationRequested();
                if (stream is null || !stream.CanRead || !stream.CanSeek || stream.Position != 0 || stream.Length != entry.Size)
                    throw new InvalidDataException("The borrowed OMT cursor must expose exactly one readable, seekable leaf from position zero.");
                return stream;
            }
            catch
            {
                stream?.Dispose();
                throw;
            }
        }
    }

    /// <summary>Buffers small parser reads below the observer so the transcript sees only delivered bytes.</summary>
    /// <param name="offset">The container-relative beginning of the allowed range.</param>
    /// <param name="length">The captured range length.</param>
    /// <param name="identity">The deterministic directory or leaf occurrence identity.</param>
    /// <param name="cancellationToken">Cancellation before admission.</param>
    /// <returns>The owning observed or unobserved cursor, with a fixed maximum read buffer.</returns>
    private Stream OpenRange(long offset, long length, string identity, CancellationToken cancellationToken)
    {
        var cursor = _source!.OpenRead(offset, length, cancellationToken);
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
