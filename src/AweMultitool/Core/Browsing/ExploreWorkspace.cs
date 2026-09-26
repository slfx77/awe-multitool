using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Owns the folder or archive source shared by one window's Explore views.</summary>
public sealed class ExploreWorkspace : IAsyncDisposable
{
    private readonly SemaphoreSlim _changeGate = new(1, 1);
    private bool _disposed;

    /// <summary>The shared leased source session.</summary>
    public BrowserSession Session { get; } = new();

    /// <summary>The selected folder, or null for an archive or unopened workspace.</summary>
    public string? Folder { get; private set; }

    /// <summary>The selected source path, also used for refresh.</summary>
    public string? SourcePath { get; private set; }

    /// <summary>The current archive catalog, or null for folder sources.</summary>
    public IArchiveAssetSource? Archive => Session.Current?.Source as IArchiveAssetSource;

    /// <summary>Raised after source publication, on the caller's synchronization context.</summary>
    public event EventHandler? Changed;

    /// <summary>Publishes a folder and cancels stale browsing; refresh creates a new generation for the same path.</summary>
    public Task OpenFolderAsync(string path, bool refresh = false, CancellationToken cancellationToken = default) =>
        OpenAsync(path, folderOnly: true, refresh, cancellationToken);

    /// <summary>Publishes a folder, OMT container, supported disc image or InstallShield archive without extracting its contents.</summary>
    public Task OpenSourceAsync(string path, bool refresh = false, CancellationToken cancellationToken = default) =>
        OpenAsync(path, folderOnly: false, refresh, cancellationToken);

    /// <summary>Serializes opens and transfers ownership even if an old source's cancellation callback fails.</summary>
    private async Task OpenAsync(string path, bool folderOnly, bool refresh, CancellationToken cancellationToken)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        await _changeGate.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!refresh && string.Equals(SourcePath, full, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return;
            IAssetSource source = folderOnly || Directory.Exists(full)
                ? new FolderAssetSource(full)
                : await Task.Run(() => ArchiveAssetSources.Open(full, cancellationToken), cancellationToken);
            try { await Session.ReplaceAsync(source, cancellationToken); }
            catch
            {
                if (!ReferenceEquals(Session.Current?.Source, source)) await source.DisposeAsync();
                throw;
            }
            finally
            {
                if (ReferenceEquals(Session.Current?.Source, source))
                {
                    Folder = source is FolderAssetSource ? full : null;
                    SourcePath = source is IArchiveAssetSource archive ? archive.SourcePath : full;
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            }
        }
        finally { _changeGate.Release(); }
    }

    /// <summary>Retires the source while outstanding pane leases finish.</summary>
    public async ValueTask DisposeAsync()
    {
        await _changeGate.WaitAsync();
        try
        {
            if (_disposed) return;
            _disposed = true;
            await Session.DisposeAsync();
        }
        finally { _changeGate.Release(); }
    }
}
