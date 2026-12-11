using AweMultitool.Core.Presentation.Maps;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Owns the folder or archive source shared by one window's Explore views.</summary>
public sealed class ExploreWorkspace : IAsyncDisposable
{
    private readonly SemaphoreSlim _changeGate = new(1, 1);
    private readonly object _disposeGate = new();
    private volatile bool _disposed;
    private Task? _disposal;

    /// <summary>The shared leased source session.</summary>
    public BrowserSession Session { get; } = new();

    /// <summary>Whether session-root retirement succeeded; retained pane leases report their own cleanup separately.</summary>
    public bool IsRetired
    {
        get
        {
            lock (_disposeGate) return _disposal is { IsCompletedSuccessfully: true };
        }
    }

    /// <summary>The selected folder, or null for an archive or unopened workspace.</summary>
    public string? Folder { get; private set; }

    /// <summary>The selected source path, also used for refresh.</summary>
    public string? SourcePath { get; private set; }

    /// <summary>The installed game identified by a recognized original Windows executable.</summary>
    public string? GameTitle { get; private set; }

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
        ObjectDisposedException.ThrowIf(_disposed, this);
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        await _changeGate.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!refresh && string.Equals(SourcePath, full, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return;
            var isFolder = folderOnly || Directory.Exists(full);
            var game = isFolder
                ? await Task.Run(() => AweInstallTitle.Detect(full, cancellationToken), cancellationToken)
                : null;
            IAssetSource source = isFolder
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
                    GameTitle = game;
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            }
        }
        finally { _changeGate.Release(); }
    }

    /// <summary>Closes admission and shares or retries session-root retirement while outstanding pane leases finish.</summary>
    /// <returns>The active or successful attempt, or a new attempt after a previous cleanup failure.</returns>
    public ValueTask DisposeAsync()
    {
        TaskCompletionSource? start = null;
        Task attempt;
        lock (_disposeGate)
        {
            _disposed = true;
            if (_disposal is null || _disposal.IsFaulted || _disposal.IsCanceled)
            {
                start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _disposal = start.Task;
            }
            attempt = _disposal;
        }
        if (start is not null) _ = CompleteDisposalAsync(start);
        return new ValueTask(attempt);
    }

    /// <summary>Waits for an admitted source change before retiring the session without reopening admission on failure.</summary>
    /// <param name="completion">The shared marker published before callbacks can reenter shutdown.</param>
    /// <returns>Completion after recording the current retirement outcome.</returns>
    private async Task CompleteDisposalAsync(TaskCompletionSource completion)
    {
        try
        {
            await _changeGate.WaitAsync();
            try { await Session.DisposeAsync(); }
            finally { _changeGate.Release(); }
            completion.TrySetResult();
        }
        catch (Exception exception) { completion.TrySetException(exception); }
    }
}
