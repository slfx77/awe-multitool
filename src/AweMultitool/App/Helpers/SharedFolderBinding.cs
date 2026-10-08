using AweMultitool.Core.Browsing;
using Microsoft.UI.Xaml;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.WinUI.Workflows;

namespace AweMultitool;

/// <summary>Loads a window's current source on demand and cancels scans when that source is replaced.</summary>
internal sealed class SharedFolderBinding : IDisposable, IAsyncDisposable
{
    private readonly WindowWorkflowContext _context;
    private readonly ExploreWorkspace _workspace;
    private readonly Func<string, IWindowWorkflowServices, CancellationToken, Task> _load;
    private readonly FrameworkElement _owner;
    private readonly Action<string> _showPath;
    private readonly string _tabName;
    private readonly bool _loadOwnsFailureStatus;
    private readonly long _visibilityToken;
    private readonly BrowserSourceLoad _sourceLoad = new();
    private readonly CancellationTokenSource _loadLifetime = new();
    private readonly object _disposeGate = new();
    private readonly Action? _cancelLoad;
    private Task? _observedLoad;
    private Task? _disposal;
    private volatile bool _disposed;
    private bool _detached;
    private bool _cancellationDrained;
    private bool _lifetimeDisposed;

    /// <summary>Binds an existing persistent pane to its owning window's source.</summary>
    /// <param name="context">The source policy and services explicitly supplied by this pane's owning window.</param>
    /// <param name="owner">The retained pane supplying visibility notifications.</param>
    /// <param name="tabName">The existing diagnostic label for this pane.</param>
    /// <param name="showPath">Updates the pane's displayed source before loading.</param>
    /// <param name="load">Publishes the catalog under the source token and captured status authority.</param>
    /// <param name="loadOwnsFailureStatus">The load presents faults under narrower request authority before rethrowing;
    /// this binding still observes its original task and reports diagnostics, without a second source-only display.</param>
    /// <param name="cancelLoad">Cancels the pane's existing scan owner before complete catalog loads are drained.</param>
    /// <exception cref="ArgumentNullException">The owning context is null.</exception>
    public SharedFolderBinding(WindowWorkflowContext context, FrameworkElement owner, string tabName, Action<string> showPath,
        Func<string, IWindowWorkflowServices, CancellationToken, Task> load, bool loadOwnsFailureStatus = false,
        Action? cancelLoad = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _workspace = context.Workspace;
        _owner = owner;
        _tabName = tabName;
        _showPath = showPath;
        _load = load;
        _loadOwnsFailureStatus = loadOwnsFailureStatus;
        _cancelLoad = cancelLoad;
        _workspace.Changed += OnSourceChanged;
        _visibilityToken = owner.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Sync());
    }

    /// <summary>Loads a visible pane through its shared attempt and attaches at most one ordinary error observer.</summary>
    public void Sync()
    {
        if (_disposed || _context.IsClosing || _owner.Visibility != Visibility.Visible || _workspace.Folder is null) return;
        var snapshot = _workspace.Session.Current;
        if (snapshot is null) return;
        Task task;
        try { task = EnsureLoadedAsync(snapshot); }
        catch (Exception exception) { ReportFailure(snapshot, exception); return; }
        if (ReferenceEquals(_observedLoad, task)) return;
        _observedLoad = task;
        _ = ObserveAsync(task, snapshot);
    }

    /// <summary>Joins the exact source's pending catalog publication, even for an explicitly opened retained pane.</summary>
    /// <param name="snapshot">The caller-leased current source; generations from other sessions are not interchangeable.</param>
    /// <returns>The complete load and lease cleanup, with failures preserved for explicit startup callers.</returns>
    /// <exception cref="ObjectDisposedException">This binding is already disposed.</exception>
    /// <exception cref="OperationCanceledException">The caller's source has been replaced.</exception>
    /// <exception cref="InvalidOperationException">The source is not the window's current folder.</exception>
    internal Task EnsureLoadedAsync(BrowserSnapshot snapshot)
    {
        ObjectDisposedException.ThrowIf(_disposed || _context.IsClosing, this);
        ArgumentNullException.ThrowIfNull(snapshot);
        snapshot.CancellationToken.ThrowIfCancellationRequested();
        if (!_workspace.Session.IsCurrent(snapshot) || _workspace.Folder is not { } folder)
            throw new InvalidOperationException("The requested catalog source is not the current folder.");
        return _sourceLoad.EnsureAsync(snapshot, token =>
        {
            token.ThrowIfCancellationRequested();
            ObjectDisposedException.ThrowIf(_disposed, this);
            var status = _context.CaptureStatus(() => !_disposed && _workspace.Session.IsCurrent(snapshot));
            _showPath(folder);
            token.ThrowIfCancellationRequested();
            return _load(folder, status, token);
        });
    }

    /// <summary>Retains the window's current source for one read or prepared preview.</summary>
    /// <returns>A caller-owned lease, or null after disposal or before a source is opened.</returns>
    internal BrowserLease? AcquireCurrent() => _disposed || _context.IsClosing ? null : _workspace.Session.AcquireCurrent();

    /// <summary>Checks whether a prepared selection still belongs to the window's current source.</summary>
    /// <param name="snapshot">The snapshot captured before reading or preparing the selection.</param>
    /// <returns>True only while this binding and that source generation remain current.</returns>
    internal bool IsCurrent(BrowserSnapshot snapshot) => !_disposed && _workspace.Session.IsCurrent(snapshot);

    /// <summary>Whether catalog admission is closed and every admitted load and retained cleanup has finished.</summary>
    internal bool IsRetired => _sourceLoad.IsRetired && _lifetimeDisposed;

    /// <summary>Cancels catalog scans at binding shutdown without replacing the snapshot token used for source identity.</summary>
    internal CancellationToken LoadCancellation => _loadLifetime.Token;

    /// <summary>Routes legacy pane picker actions to the window's shared source.</summary>
    /// <returns>Completion after a selected folder is published; dismissal leaves the source unchanged.</returns>
    public async Task PickAsync()
    {
        if (_disposed || _context.IsClosing) return;
        var folder = await _context.Window.PickFolderAsync();
        if (folder is not null && !_disposed && !_context.IsClosing)
            await _workspace.OpenFolderAsync(folder, refresh: true, cancellationToken: _loadLifetime.Token);
    }

    /// <summary>Requests the newly published source without starting a duplicate generation scan.</summary>
    /// <param name="sender">The owning Explore workspace.</param>
    /// <param name="args">The source-publication notification.</param>
    private void OnSourceChanged(object? sender, EventArgs args) => Sync();

    /// <summary>Reports ordinary background failures once while explicit callers independently await the original task.</summary>
    /// <param name="task">The single complete load selected for observation.</param>
    /// <param name="snapshot">The source that owns diagnostic authority.</param>
    /// <returns>Completion of a contained observer; load and notification failures do not escape a fire-and-forget task.</returns>
    private async Task ObserveAsync(Task task, BrowserSnapshot snapshot)
    {
        try { await task; }
        catch (Exception exception)
        {
            if (exception is OperationCanceledException && task.IsCanceled && snapshot.CancellationToken.IsCancellationRequested)
                return;
            ReportFailure(snapshot, exception);
        }
    }

    /// <summary>Reports a current source failure; secondary diagnostics cannot replace the explicit caller's original task failure.</summary>
    /// <param name="snapshot">The source whose failure may still be shown.</param>
    /// <param name="exception">The original catalog, acquisition, or cleanup failure.</param>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Roslynator", "RCS1075:Avoid empty catch clause that catches System.Exception",
        Justification = "Only failure of the secondary debug listener is contained; load failures remain on the original observed task.")]
    private void ReportFailure(BrowserSnapshot snapshot, Exception exception)
    {
        if (_disposed || !_workspace.Session.IsCurrent(snapshot)) return;
        try
        {
            var status = _loadOwnsFailureStatus
                ? _context.CaptureStatus(static () => false)
                : _context.CaptureSourceStatus(snapshot);
            status.ReportFailure(_tabName, exception);
        }
        catch (Exception reportingFailure)
        {
            try { System.Diagnostics.Debug.WriteLine(new AggregateException("Catalog failure reporting failed.", exception, reportingFailure)); }
            catch (Exception)
            {
                // Debug listeners are external; failure to notify them must not fault this background observer.
            }
        }
    }

    /// <summary>Unsubscribes source and visibility callbacks.</summary>
    public void Dispose() => DetachCallbacks();

    /// <summary>Closes admission and removes callbacks once without starting asynchronous retirement.</summary>
    private void DetachCallbacks()
    {
        _disposed = true;
        if (_detached) return;
        _detached = true;
        _workspace.Changed -= OnSourceChanged;
        _owner.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, _visibilityToken);
    }

    /// <summary>Closes callbacks, drains every complete catalog load and retries retained final-lease cleanup.</summary>
    /// <returns>The cleanup attempt; later calls retry unfinished cleanup without loading a catalog again.</returns>
    public ValueTask DisposeAsync()
    {
        TaskCompletionSource completion;
        lock (_disposeGate)
        {
            _disposed = true;
            if (_disposal is not null && !_disposal.IsFaulted && !_disposal.IsCanceled)
                return new ValueTask(_disposal);
            completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _disposal = completion.Task;
        }
        _ = CompleteDisposalAsync(completion);
        return new ValueTask(completion.Task);
    }

    /// <summary>Attempts cancellation once and drains every load even if a cancellation callback fails.</summary>
    /// <param name="completion">The shared attempt published before callbacks can reenter.</param>
    /// <returns>Completion after the current cleanup result has reached the published attempt.</returns>
    private async Task CompleteDisposalAsync(TaskCompletionSource completion)
    {
        List<Exception> failures = [];
        try { DetachCallbacks(); }
        catch (Exception exception) { failures.Add(exception); }
        if (!_cancellationDrained)
        {
            try { _cancelLoad?.Invoke(); }
            catch (Exception exception) { failures.Add(exception); }
            try { await _loadLifetime.CancelAsync(); }
            catch (Exception exception) { failures.Add(exception); }
            _cancellationDrained = true;
        }
        try { await _sourceLoad.DisposeAsync(); }
        catch (Exception exception) { failures.Add(exception); }
        if (_sourceLoad.IsRetired && !_lifetimeDisposed)
        {
            _loadLifetime.Dispose();
            _lifetimeDisposed = true;
        }
        if (failures.Count > 0) completion.TrySetException(new AggregateException("Catalog binding cleanup failed.", failures));
        else completion.TrySetResult();
    }
}
