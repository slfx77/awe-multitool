using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Media.Playback;
using Slfx77.Multitool.WinUI.Workflows;

namespace AweMultitool;

/// <summary>Supplies the existing source policy and borrowed window services to persistent application panes.</summary>
/// <remarks>This composition creates no source session, navigation state or resource lifetime.</remarks>
internal sealed class WindowWorkflowContext
{
    private readonly Func<bool> _isClosing;
    private readonly Func<Func<bool>, IWindowWorkflowServices>? _createStatus;

    /// <summary>Connects panes to their actual owning window without consulting an application singleton.</summary>
    /// <param name="workspace">The window's existing source-opening policy and browser session.</param>
    /// <param name="window">The same window's native pickers, display catalog and status callbacks.</param>
    /// <param name="isClosing">Reads the existing window lifetime's shutdown state.</param>
    /// <param name="mediaDecoders">The same window-owned ordered fallback chain, borrowed by all media consumers
    /// after native Windows admission declines their input.</param>
    /// <param name="createStatus">Creates a pane-scoped publication service for authority captured before work starts.</param>
    /// <exception cref="ArgumentNullException">A required borrowed owner or callback is null.</exception>
    internal WindowWorkflowContext(ExploreWorkspace workspace, IWindowWorkflowServices window, Func<bool> isClosing,
        DecodedMediaProviderChain mediaDecoders, Func<Func<bool>, IWindowWorkflowServices>? createStatus = null)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(isClosing);
        ArgumentNullException.ThrowIfNull(mediaDecoders);
        Workspace = workspace;
        Window = window;
        MediaDecoders = mediaDecoders;
        _isClosing = isClosing;
        _createStatus = createStatus;
    }

    /// <summary>The existing window-owned source policy; callers do not dispose it.</summary>
    internal ExploreWorkspace Workspace { get; }

    /// <summary>The existing window's presentation services; callers do not dispose them.</summary>
    internal IWindowWorkflowServices Window { get; }

    /// <summary>The window's borrowed FFmpeg-then-application fallback registration, shared across retained panes.</summary>
    /// <remarks>Providers may receive concurrent preview and analysis opens and must return independent decoders.
    /// Consumers retain Windows-first admission and own their prepared sessions; this context adds no disposal owner.</remarks>
    internal DecodedMediaProviderChain MediaDecoders { get; }

    /// <summary>Whether the existing window lifetime has started retiring its workflows.</summary>
    internal bool IsClosing => _isClosing();

    /// <summary>Captures publication authority without borrowing a new source or changing job cancellation.</summary>
    /// <param name="isCurrent">Checks the exact request admitted by the caller, including its owning pane lifetime.</param>
    /// <returns>Borrowed window services whose queued status rechecks the captured request.</returns>
    /// <exception cref="ArgumentNullException">The authority predicate is null.</exception>
    /// <exception cref="InvalidOperationException">This is the window command context, without a registered pane.</exception>
    internal IWindowWorkflowServices CaptureStatus(Func<bool> isCurrent)
    {
        ArgumentNullException.ThrowIfNull(isCurrent);
        return (_createStatus ?? throw new InvalidOperationException("Status authority requires a registered pane."))
            .Invoke(() => !IsClosing && isCurrent());
    }

    /// <summary>Narrows existing source authority with a request identity without recapturing the current source.</summary>
    /// <param name="captured">Services captured by the initiating source or independent workflow.</param>
    /// <param name="isCurrent">Additional request validity, checked at queued publication.</param>
    /// <returns>Services retaining both the original authority and the new request predicate.</returns>
    /// <exception cref="ArgumentNullException">Either argument is null.</exception>
    /// <exception cref="ArgumentException">The services do not carry registered pane authority.</exception>
    internal static IWindowWorkflowServices CaptureStatus(IWindowWorkflowServices captured, Func<bool> isCurrent)
    {
        ArgumentNullException.ThrowIfNull(captured);
        ArgumentNullException.ThrowIfNull(isCurrent);
        return captured is ScopedWindowWorkflowServices scoped
            ? scoped.WithStatusAuthority(isCurrent)
            : throw new ArgumentException("The captured services must carry pane status authority.", nameof(captured));
    }

    /// <summary>Captures the exact existing browser snapshot before asynchronous source work starts.</summary>
    /// <param name="snapshot">The source whose identity remains attached to status through queued publication.</param>
    /// <returns>Pane-scoped services valid only while this session still publishes that snapshot.</returns>
    /// <exception cref="ArgumentNullException">The snapshot is null.</exception>
    internal IWindowWorkflowServices CaptureSourceStatus(BrowserSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return CaptureStatus(() => Workspace.Session.IsCurrent(snapshot));
    }

    /// <summary>Captures the current source, including the unopened state, before a workflow interaction awaits.</summary>
    /// <returns>Pane-scoped services that never assign a late result to a replacement source.</returns>
    internal IWindowWorkflowServices CaptureCurrentSourceStatus()
    {
        var snapshot = Workspace.Session.Current;
        return CaptureStatus(() => ReferenceEquals(Workspace.Session.Current, snapshot));
    }
}
