using AweMultitool.Core.Diagnostics;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Connects the existing application trace to shared browser-lease retirement and cleanup retry.</summary>
internal sealed class ObservedNativeSourceLease : IAsyncDisposable
{
    private readonly ObservedBrowserLease _owner;

    /// <summary>Transfers the acquired lease to shared retirement after optional acquisition tracing succeeds.</summary>
    /// <param name="lease">The actual session lease retained by the native dependent.</param>
    /// <param name="trace">Optional borrowed application trace; construction failure leaves the lease with the caller.</param>
    internal ObservedNativeSourceLease(BrowserLease lease, ViewerParityTrace? trace = null) =>
        _owner = new ObservedBrowserLease(lease, trace is null ? null : trace.Record);

    /// <summary>Joins active or successful shared retirement, or explicitly retries failed cleanup.</summary>
    /// <returns>The shared cleanup attempt, retaining original failures and single reference release.</returns>
    public ValueTask DisposeAsync() => _owner.DisposeAsync();
}
