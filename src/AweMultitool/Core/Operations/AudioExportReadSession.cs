using AweMultitool.Core.Formats.Audio;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Operations;

/// <summary>Retains at most one source handle while a serialized audio export reads captured occurrences.</summary>
/// <remarks>The job owns this session independently of browser selection. Calls are serialized; close current cursors before switching files.
/// Disposal rejects new reads and defers current source release until admitted cursors drain.</remarks>
internal sealed class AudioExportReadSession : IDisposable, IAsyncDisposable
{
    private RetainedReadOnlySource? _source;
    private string? _path;
    private bool _disposed;

    /// <summary>Opens a bounded cursor over the captured range, reusing the current source handle when possible.</summary>
    /// <param name="reference">The source file, offset and length captured before export admission.</param>
    /// <returns>A caller-owned cursor; the session retains its handle until all cursors and writes drain.</returns>
    /// <exception cref="ArgumentNullException">The reference is null.</exception>
    /// <exception cref="ObjectDisposedException">The session has already retired.</exception>
    /// <exception cref="EndOfStreamException">The source ends before the captured range is complete.</exception>
    /// <exception cref="IOException">Opening or reading the source fails.</exception>
    /// <remarks>A failed source switch leaves no stale handle or path. No output file is opened by this method.</remarks>
    public Stream OpenRead(AudioRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var source = GetSource(reference.SourcePath);
        try
        {
            return source.OpenRead(reference.Offset, reference.Length);
        }
        catch (ArgumentOutOfRangeException error) when (reference.Offset >= 0 && reference.Length >= 0)
        {
            throw new EndOfStreamException(
                $"Expected {reference.Length} bytes at offset {reference.Offset}, but the captured range exceeds the source.", error);
        }
    }

    /// <summary>Opens a full-source metadata cursor without reading its payload into memory.</summary>
    /// <param name="path">The source pathname whose handle remains owned by this serialized session.</param>
    /// <returns>A caller-owned cursor retained alongside later range exports from the same handle.</returns>
    public Stream OpenSource(string path)
    {
        var source = GetSource(path);
        return source.OpenRead(0, source.Length);
    }

    /// <summary>Reuses the captured source or retires it before admitting the next backing file.</summary>
    /// <param name="path">The next source in the caller's serialized order.</param>
    /// <returns>An owned readable source; callers borrow it only through returned range cursors.</returns>
    /// <remarks>Delete sharing allows a staged export to replace the same pathname after reading its retained bytes.
    /// External pathname replacement does not retarget this handle; in-place writes remain excluded on Windows.</remarks>
    private RetainedReadOnlySource GetSource(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!string.Equals(_path, path, StringComparison.OrdinalIgnoreCase))
        {
            var previous = _source;
            _source = null;
            _path = null;
            previous?.Dispose();
            _source = RetainedReadOnlySource.OpenFile(path);
            _path = path;
        }
        return _source ?? throw new InvalidOperationException("The audio source handle is unavailable.");
    }

    /// <summary>Rejects new reads and awaits release of the current source after its cursors drain.</summary>
    /// <returns>The same retirement completion, including after synchronous disposal.</returns>
    public ValueTask DisposeAsync()
    {
        Dispose();
        return _source?.DisposeAsync() ?? ValueTask.CompletedTask;
    }

    /// <summary>Rejects new reads and retires the source after its last admitted cursor closes.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _path = null;
        _source?.Dispose();
    }
}
