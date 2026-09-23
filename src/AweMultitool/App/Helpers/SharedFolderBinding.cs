using AweMultitool.Core.Browsing;
using Microsoft.UI.Xaml;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool;

/// <summary>Loads a window's current source on demand and cancels scans when that source is replaced.</summary>
internal sealed class SharedFolderBinding : IDisposable
{
    private readonly ExploreWorkspace _workspace;
    private readonly Func<string, CancellationToken, Task> _load;
    private readonly FrameworkElement _owner;
    private readonly Action<string> _showPath;
    private readonly string _tabName;
    private readonly long _visibilityToken;
    private long _loadedGeneration;
    private bool _disposed;

    /// <summary>Binds an existing persistent pane to its owning window's source.</summary>
    public SharedFolderBinding(FrameworkElement owner, string tabName, Action<string> showPath,
        Func<string, CancellationToken, Task> load)
    {
        _workspace = MainWindow.Instance?.Workspace ?? throw new InvalidOperationException("The pane has no owning window.");
        _owner = owner;
        _tabName = tabName;
        _showPath = showPath;
        _load = load;
        _workspace.Changed += OnSourceChanged;
        _visibilityToken = owner.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Sync());
    }

    /// <summary>Loads the current source only when this pane is visible.</summary>
    public void Sync() => _ = SyncAsync();

    /// <summary>Retains the window's current source for one read or prepared preview.</summary>
    /// <returns>A caller-owned lease, or null after disposal or before a source is opened.</returns>
    internal BrowserLease? AcquireCurrent() => _disposed ? null : _workspace.Session.AcquireCurrent();

    /// <summary>Checks whether a prepared selection still belongs to the window's current source.</summary>
    /// <param name="snapshot">The snapshot captured before reading or preparing the selection.</param>
    /// <returns>True only while this binding and that source generation remain current.</returns>
    internal bool IsCurrent(BrowserSnapshot snapshot) => !_disposed && _workspace.Session.IsCurrent(snapshot);

    /// <summary>Routes legacy pane picker actions to the window's shared source.</summary>
    public async Task PickAsync()
    {
        var folder = await TabChrome.PickFolderAsync();
        if (folder is not null) await _workspace.OpenFolderAsync(folder, refresh: true);
    }

    private void OnSourceChanged(object? sender, EventArgs args) => Sync();

    private async Task SyncAsync()
    {
        if (_disposed || _owner.Visibility != Visibility.Visible || _workspace.Folder is not { } folder) return;
        await using var lease = _workspace.Session.AcquireCurrent();
        if (lease is null || lease.Snapshot.Generation == _loadedGeneration) return;
        var snapshot = lease.Snapshot;
        _loadedGeneration = snapshot.Generation;
        _showPath(folder);
        try { await _load(folder, snapshot.CancellationToken); }
        catch (OperationCanceledException) when (snapshot.CancellationToken.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            if (!_disposed && _workspace.Session.IsCurrent(snapshot))
            {
                _loadedGeneration = 0;
                TabChrome.Report(_tabName, ex);
            }
        }
    }

    /// <summary>Unsubscribes source and visibility callbacks.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _workspace.Changed -= OnSourceChanged;
        _owner.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, _visibilityToken);
    }
}
