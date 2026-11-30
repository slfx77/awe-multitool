using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;

namespace AweMultitool.Core.Diagnostics;

/// <summary>Writes bounded runtime observations without treating a report as visual parity evidence.</summary>
/// <remarks>Dynamic diagnostic payloads use explicit reflection metadata; this API does not establish NativeAOT or trimming support.</remarks>
internal sealed class ViewerParityTrace : IAsyncDisposable
{
    // Trace payloads intentionally contain captured anonymous types and public numeric fields.
    // Resolve only this opt-in diagnostic stream explicitly; do not change application JSON defaults.
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        IncludeFields = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };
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

    /// <summary>Reads the source commit declared by a loaded assembly instead of retaining an earlier dependency pin.</summary>
    /// <param name="assembly">The actual loaded implementation whose SDK informational version is inspected.</param>
    /// <returns>The lowercase 40-digit commit suffix, or null when the assembly does not declare that identity.</returns>
    /// <remarks>This is build metadata, not a substitute for executable hashes and compiled-source verification.</remarks>
    /// <exception cref="ArgumentNullException">The assembly is null.</exception>
    internal static string? ReadSourceCommit(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var separator = version?.LastIndexOf('+') ?? -1;
        if (version is null || separator < 0 || version.Length - separator - 1 != 40) return null;
        var commit = version[(separator + 1)..];
        return commit.All(char.IsAsciiHexDigit) ? commit.ToLowerInvariant() : null;
    }

    /// <summary>Drains queued events and reports whether any observations were lost.</summary>
    public async ValueTask DisposeAsync()
    {
        _queue.Writer.TryComplete();
        await _writer.ConfigureAwait(false);
    }

    /// <summary>Flushes bounded event batches for live observers and preserves write failures for window cleanup.</summary>
    /// <param name="stream">The exclusively owned fresh evidence file.</param>
    private async Task WriteAsync(FileStream stream)
    {
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        while (await _queue.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            // Limit each batch so continuous playback cannot postpone live visibility indefinitely.
            for (var count = 0; count < 256 && _queue.Reader.TryRead(out var line); count++)
                await writer.WriteLineAsync(line).ConfigureAwait(false);
            await writer.FlushAsync().ConfigureAwait(false);
        }
        await writer.WriteLineAsync(JsonSerializer.Serialize(new
        {
            kind = "trace-closed",
            droppedEvents = Interlocked.Read(ref _dropped),
            visualParity = "not-assessed",
            nativeReadback = "not-integrated"
        }, JsonOptions)).ConfigureAwait(false);
    }
}
