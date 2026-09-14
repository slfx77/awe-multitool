using AweMultitool.Core.Formats.Audio;
using Microsoft.Win32.SafeHandles;
using Slfx77.Multitool.Core.IO;

namespace AweMultitool.Core.Operations;

/// <summary>Retains at most one source handle while a serialized audio export reads captured occurrences.</summary>
/// <remarks>The job owns this session independently of browser selection. Reads and disposal must not overlap; dispose only after admitted work drains.</remarks>
internal sealed class AudioExportReadSession : IDisposable, IAsyncDisposable
{
    private SafeFileHandle? _handle;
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
    public ReadOnlyFileRangeStream OpenRead(AudioRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var handle = GetHandle(reference.SourcePath);
        try
        {
            return new ReadOnlyFileRangeStream(handle, reference.Offset, reference.Length);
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
    public ReadOnlyFileRangeStream OpenSource(string path)
    {
        var handle = GetHandle(path);
        return new ReadOnlyFileRangeStream(handle, 0, RandomAccess.GetLength(handle));
    }

    /// <summary>Reuses the captured handle or closes it before admitting the next backing file.</summary>
    /// <param name="path">The next source in the caller's serialized order.</param>
    /// <returns>An owned readable handle; callers borrow it only through returned range cursors.</returns>
    /// <remarks>Delete sharing allows a staged export to replace the same pathname after reading its retained bytes.
    /// External pathname replacement does not retarget this handle; in-place writes remain excluded on Windows.</remarks>
    private SafeFileHandle GetHandle(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!string.Equals(_path, path, StringComparison.OrdinalIgnoreCase))
        {
            var previous = _handle;
            _handle = null;
            _path = null;
            previous?.Dispose();
            _handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            _path = path;
        }
        return _handle ?? throw new InvalidOperationException("The audio source handle is unavailable.");
    }

    /// <summary>Releases the current source handle after the owning job has drained.</summary>
    /// <returns>Completed retirement; repeated calls do nothing.</returns>
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>Releases the handle after a synchronous CLI run has closed its borrowed cursors.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var handle = _handle;
        _handle = null;
        _path = null;
        handle?.Dispose();
    }
}
