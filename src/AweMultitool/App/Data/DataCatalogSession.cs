using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool;

/// <summary>Shares one decoded script catalog per opened source across the Data tabs.</summary>
internal sealed class DataCatalogSession : IAsyncDisposable
{
    private readonly BrowserSourceLoad _loader = new();
    private BrowserSnapshot? _snapshot;
    private Task<ScriptBrowserCatalogResult>? _catalog;

    internal bool IsRetired => _loader.IsRetired;

    internal void FollowSource(BrowserSnapshot? snapshot)
    {
        if (ReferenceEquals(_snapshot, snapshot)) return;
        _snapshot = snapshot;
        _catalog = null;
    }

    internal Task<ScriptBrowserCatalogResult> GetAsync(BrowserSnapshot snapshot, string folder, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        FollowSource(snapshot);
        if (_catalog is null || _catalog.IsCanceled || _catalog.IsFaulted)
        {
            _catalog = ScanAsync(snapshot, folder);
        }

        return _catalog.WaitAsync(token);
    }

    private async Task<ScriptBrowserCatalogResult> ScanAsync(BrowserSnapshot snapshot, string folder)
    {
        ScriptBrowserCatalogResult? result = null;
        await _loader.EnsureAsync(snapshot, async token =>
        {
            result = snapshot.Source is IArchiveAssetSource archive
                ? await Task.Run(() => ScriptBrowserCatalog.ScanArchiveAsync(archive, token), token)
                : await Task.Run(() => ScriptBrowserCatalog.Scan(folder, token), token);
        });
        return result ?? throw new InvalidOperationException("The catalog scan completed without a result.");
    }

    public ValueTask DisposeAsync()
    {
        FollowSource(null);
        return _loader.DisposeAsync();
    }
}
