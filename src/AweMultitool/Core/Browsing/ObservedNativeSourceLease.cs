using AweMultitool.Core.Diagnostics;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Connects the existing application trace to the shared one-time browser-lease retirement.</summary>
internal sealed class ObservedNativeSourceLease : IAsyncDisposable
{
    private readonly ObservedBrowserLease _owner;

    /// <summary>Transfers the acquired lease to shared retirement after optional acquisition tracing succeeds.</summary>
    /// <param name="lease">The actual session lease retained by the native dependent.</param>
    /// <param name="trace">Optional borrowed application trace; construction failure leaves the lease with the caller.</param>
    internal ObservedNativeSourceLease(BrowserLease lease, ViewerParityTrace? trace = null) =>
        _owner = new ObservedBrowserLease(lease, trace is null ? null : trace.Record);

    /// <summary>Returns the sole shared release task, preserving repeated-call and failure behavior.</summary>
    /// <returns>The exact observed lease retirement.</returns>
    public ValueTask DisposeAsync() => _owner.DisposeAsync();
}
