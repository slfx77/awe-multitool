using AweMultitool.Core.Formats.Audio;
using Microsoft.Win32.SafeHandles;

namespace AweMultitool.Core.Operations;

/// <summary>Retains at most one source handle while a serialized audio export reads captured occurrences.</summary>
/// <remarks>The job owns this session independently of browser selection. Reads and disposal must not overlap; dispose only after admitted work drains.</remarks>
internal sealed class AudioExportReadSession : IAsyncDisposable
{
    private SafeFileHandle? _handle;
    private string? _path;
    private bool _disposed;

    /// <summary>Reads the complete captured range, reusing the current source handle when possible.</summary>
    /// <param name="reference">The source file, offset and length captured before export admission.</param>
    /// <returns>A newly allocated array containing exactly the requested bytes.</returns>
    /// <exception cref="ArgumentNullException">The reference is null.</exception>
    /// <exception cref="ObjectDisposedException">The session has already retired.</exception>
    /// <exception cref="EndOfStreamException">The source ends before the captured range is complete.</exception>
    /// <exception cref="IOException">Opening or reading the source fails.</exception>
    /// <remarks>A failed source switch leaves no stale handle or path. No output file is opened by this method.</remarks>
    public byte[] Read(AudioRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!string.Equals(_path, reference.SourcePath, StringComparison.OrdinalIgnoreCase))
        {
            var previous = _handle;
            _handle = null;
            _path = null;
            previous?.Dispose();
            _handle = File.OpenHandle(reference.SourcePath);
            _path = reference.SourcePath;
        }

        var handle = _handle ?? throw new InvalidOperationException("The audio source handle is unavailable.");
        return AudioPayloadReader.ReadExactly(handle, reference.Offset, reference.Length);
    }

    /// <summary>Releases the current source handle after the owning job has drained.</summary>
    /// <returns>Completed retirement; repeated calls do nothing.</returns>
    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        var handle = _handle;
        _handle = null;
        _path = null;
        handle?.Dispose();
        return ValueTask.CompletedTask;
    }
}
