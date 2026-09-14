using AweMultitool.Core.Browsing;
using Slfx77.Multitool.WinUI.Workflows;

namespace AweMultitool;

/// <summary>Supplies the existing source policy and borrowed window services to persistent application panes.</summary>
/// <remarks>This composition creates no source session, navigation state or resource lifetime.</remarks>
internal sealed class WindowWorkflowContext
{
    private readonly Func<bool> _isClosing;

    /// <summary>Connects panes to their actual owning window without consulting an application singleton.</summary>
    /// <param name="workspace">The window's existing source-opening policy and browser session.</param>
    /// <param name="window">The same window's native pickers, display catalog and status callbacks.</param>
    /// <param name="isClosing">Reads the existing window lifetime's shutdown state.</param>
    /// <exception cref="ArgumentNullException">A required borrowed owner or callback is null.</exception>
    internal WindowWorkflowContext(ExploreWorkspace workspace, IWindowWorkflowServices window, Func<bool> isClosing)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(isClosing);
        Workspace = workspace;
        Window = window;
        _isClosing = isClosing;
    }

    /// <summary>The existing window-owned source policy; callers do not dispose it.</summary>
    internal ExploreWorkspace Workspace { get; }

    /// <summary>The existing window's presentation services; callers do not dispose them.</summary>
    internal IWindowWorkflowServices Window { get; }

    /// <summary>Whether the existing window lifetime has started retiring its workflows.</summary>
    internal bool IsClosing => _isClosing();
}
