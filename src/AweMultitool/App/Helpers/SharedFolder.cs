using Microsoft.UI.Xaml;

namespace AweMultitool;

/// <summary>
/// The game folder the window is pointed at, shared by every tab.
/// </summary>
/// <remarks>
/// One installation is the subject of a whole session, so browsing in any tab moves all of them.
/// Tabs that are not on screen when the choice changes catch up the moment they are shown, which
/// also means only the visible tab ever scans — the other three no longer walk the install at
/// startup just to sit collapsed.
/// </remarks>
internal static class SharedFolder
{
    private static string? _current;

    public static string? Current => _current;

    /// <summary>Raised when the folder changes.</summary>
    public static event EventHandler? Changed;

    /// <summary>
    /// Points every tab at <paramref name="folder"/>. Ignores a null, empty or unchanged path so
    /// re-selecting the open folder does not throw the loaded tab away and rescan.
    /// </summary>
    public static void Set(string? folder)
    {
        if (string.IsNullOrEmpty(folder) ||
            string.Equals(_current, folder, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _current = folder;
        Changed?.Invoke(null, EventArgs.Empty);
    }
}

/// <summary>
/// Keeps one tab in step with <see cref="SharedFolder"/>: loads the current folder when the tab is
/// shown, and reloads when another tab picks a different one.
/// </summary>
/// <remarks>
/// Loading is deferred while the tab is collapsed and performed on the transition to visible, so a
/// browse costs one scan rather than four. The loaded path is remembered, so switching back and
/// forth between tabs does not rescan.
/// </remarks>
internal sealed class SharedFolderBinding : IDisposable
{
    private readonly FrameworkElement _owner;
    private readonly string _tabName;
    private readonly Action<string> _showPath;
    private readonly Func<string, Task> _load;
    private readonly long _visibilityToken;
    private string? _loaded;

    public SharedFolderBinding(
        FrameworkElement owner, string tabName, Action<string> showPath, Func<string, Task> load)
    {
        ArgumentNullException.ThrowIfNull(owner);

        _owner = owner;
        _tabName = tabName;
        _showPath = showPath;
        _load = load;

        SharedFolder.Changed += OnFolderChanged;
        _visibilityToken = owner.RegisterPropertyChangedCallback(
            UIElement.VisibilityProperty, (_, _) => Sync());
    }

    /// <summary>Loads the shared folder if this tab is visible and has not already loaded it.</summary>
    public void Sync() => _ = SyncAsync();

    /// <summary>
    /// Shows the folder picker and points every tab at the choice.
    /// </summary>
    /// <remarks>
    /// Choosing the folder that is already open rescans it: the only reason to pick it a second
    /// time is to pick up changes on disk.
    /// </remarks>
    public async Task PickAsync()
    {
        var folder = await TabChrome.PickFolderAsync();
        if (folder is null)
        {
            return;
        }

        if (string.Equals(folder, SharedFolder.Current, StringComparison.OrdinalIgnoreCase))
        {
            _loaded = null;
            await SyncAsync();
            return;
        }

        SharedFolder.Set(folder);
    }

    private void OnFolderChanged(object? sender, EventArgs e) => Sync();

    // The caller is an event handler with nothing to observe a fault, so failures are reported here
    // rather than left to fault an unawaited task.
    private async Task SyncAsync()
    {
        try
        {
            if (_owner.Visibility != Visibility.Visible ||
                SharedFolder.Current is not { } folder ||
                string.Equals(_loaded, folder, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            // Recorded before awaiting: a second visibility change during the load must not start
            // the same scan again.
            _loaded = folder;
            _showPath(folder);
            await _load(folder);
        }
        catch (Exception ex)
        {
            TabChrome.Report(_tabName, ex);
        }
    }

    public void Dispose()
    {
        SharedFolder.Changed -= OnFolderChanged;
        _owner.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, _visibilityToken);
    }
}
