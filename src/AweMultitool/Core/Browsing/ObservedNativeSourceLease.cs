using AweMultitool.Core.Diagnostics;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Retains the existing Explore lease for native retirement and records actual release completion.</summary>
internal sealed class ObservedNativeSourceLease : IAsyncDisposable
{
    private readonly BrowserLease _lease;
    private readonly ViewerParityTrace _trace;
    private readonly object _gate = new();
    private Task? _release;

    /// <summary>Accepts ownership of an already acquired lease inside the native preparation factory.</summary>
    internal ObservedNativeSourceLease(BrowserLease lease, ViewerParityTrace trace)
    {
        _lease = lease;
        _trace = trace;
        _trace.Record("native-source-acquired", new { sourceGeneration = lease.Snapshot.Generation });
    }

    /// <summary>Releases the original session lease once, after the shared view retires its prepared scene.</summary>
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_release is not null) return new ValueTask(_release);
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _release = completion.Task;
            _ = ReleaseAsync(completion);
            return new ValueTask(_release);
        }
    }

    /// <summary>Observes the sole release callback after publishing its shared completion marker.</summary>
    private async Task ReleaseAsync(TaskCompletionSource completion)
    {
        try
        {
            await _lease.DisposeAsync().ConfigureAwait(false);
            _trace.Record("native-source-released", new { sourceGeneration = _lease.Snapshot.Generation });
            completion.TrySetResult();
        }
        catch (Exception exception) { completion.TrySetException(exception); }
    }
}
