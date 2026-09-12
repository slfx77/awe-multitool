using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace AweMultitool.Core.Diagnostics;

/// <summary>Writes bounded runtime observations without treating a report as visual parity evidence.</summary>
internal sealed class ViewerParityTrace : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new() { IncludeFields = true };
    private readonly Channel<string> _queue = Channel.CreateBounded<string>(256);
    private readonly Task _writer;
    private long _sequence;
    private long _dropped;

    /// <summary>Creates a fresh report and starts its sole background writer; existing evidence is never overwritten.</summary>
    /// <param name="path">Absolute report path whose parent already exists.</param>
    internal ViewerParityTrace(string path)
    {
        var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read,
            4096, FileOptions.Asynchronous);
        _writer = Task.Run(() => WriteAsync(stream));
    }

    /// <summary>Queues scalar observations; overload is explicit in the final dropped-event count.</summary>
    /// <param name="kind">Invariant event identifier.</param>
    /// <param name="data">Owned values captured at the actual event, never a borrowed native resource.</param>
    internal void Record(string kind, object data)
    {
        var row = JsonSerializer.Serialize(new { sequence = Interlocked.Increment(ref _sequence), kind, data }, JsonOptions);
        if (!_queue.Writer.TryWrite(row)) Interlocked.Increment(ref _dropped);
    }

    /// <summary>Drains queued events and reports whether any observations were lost.</summary>
    public async ValueTask DisposeAsync()
    {
        _queue.Writer.TryComplete();
        await _writer.ConfigureAwait(false);
    }

    /// <summary>Serializes file access on one worker and preserves write failures for window cleanup.</summary>
    /// <param name="stream">The exclusively owned fresh evidence file.</param>
    private async Task WriteAsync(FileStream stream)
    {
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        await foreach (var line in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
            await writer.WriteLineAsync(line).ConfigureAwait(false);
        await writer.WriteLineAsync(JsonSerializer.Serialize(new
        {
            kind = "trace-closed", droppedEvents = Interlocked.Read(ref _dropped),
            visualParity = "not-assessed", nativeReadback = "not-integrated"
        })).ConfigureAwait(false);
    }
}
