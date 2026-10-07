using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Slfx77.Multitool.WinUI.Playback;
using Windows.Media.Playback;

namespace AweMultitool.Diagnostics;

/// <summary>Records bounded, opt-in observations of the actual dialogue mount without changing native presentation.</summary>
/// <remarks>AWEMULTITOOL_DIALOGUE_TRACE=1 enables at most 64 stderr records and 256 visited visuals per record.
/// No template application, layout update, playback command, timer or file is introduced.</remarks>
internal sealed class DialoguePlaybackTrace : IDisposable
{
    private const int MaximumRecords = 64;
    private const int MaximumVisuals = 256;
    private readonly NativeDialoguePreview _dialogue;
    private readonly Func<string> _context;
    private readonly (string Name, FrameworkElement Element)[] _watched;
    private readonly long _started = Stopwatch.GetTimestamp();
    private MediaPlayer? _observedPlayer;
    private MediaPlaybackSession? _observedSession;
    private bool _disposed;
    private int _records;

    /// <summary>Subscribes only to the four retained native owners' existing mount notifications.</summary>
    private DialoguePlaybackTrace(NativeDialoguePreview dialogue, Func<string> context)
    {
        _dialogue = dialogue;
        _context = context;
        _watched = [("dialogue", dialogue), ("preview", dialogue.Playback),
            ("element", dialogue.Playback.NativeElement), ("transport", dialogue.Playback.TransportControls)];
    }

    /// <summary>Creates a trace only for an explicit process opt-in; unavailable diagnostics never block the pane.</summary>
    /// <param name="dialogue">The actual borrowed dialogue owner, never a diagnostic replacement.</param>
    /// <param name="context">Current row revision and source identity, read only on its dispatcher.</param>
    /// <returns>The disposable observer, or null for an ordinary launch or a failed diagnostic setup.</returns>
    internal static DialoguePlaybackTrace? Create(NativeDialoguePreview dialogue, Func<string> context)
    {
        DialoguePlaybackTrace? trace = null;
        try
        {
            if (Environment.GetEnvironmentVariable("AWEMULTITOOL_DIALOGUE_TRACE") != "1") return null;
            trace = new DialoguePlaybackTrace(dialogue, context);
            foreach (var (_, element) in trace._watched)
            {
                element.Loaded += trace.OnLoaded;
                element.Unloaded += trace.OnUnloaded;
            }
            return trace;
        }
        catch (Exception error)
        {
            trace?.WriteFailure("create", error);
            trace?.Dispose();
            return null;
        }
    }

    /// <summary>Reads one compact dispatcher snapshot; native disposal or diagnostic I/O failures stay diagnostic-only.</summary>
    /// <param name="stage">The exact caller or mount boundary, including a captured request revision when relevant.</param>
    internal void Record(string stage)
    {
        if (_disposed || _records >= MaximumRecords) return;
        var ordinal = Interlocked.Increment(ref _records);
        if (ordinal > MaximumRecords) return;
        try
        {
            var preview = _dialogue.Playback;
            var player = _dialogue.Player;
            var session = player?.PlaybackSession;
            var text = new StringBuilder(string.Create(CultureInfo.InvariantCulture,
                $"DIALOGUE_TRACE n={ordinal} ms={Stopwatch.GetElapsedTime(_started).TotalMilliseconds:F3} stage={stage} {_context()}"));
            text.Append(string.Create(CultureInfo.InvariantCulture,
                $" player={Identity(player)} session={Identity(session)} mpePlayer={Identity(preview.NativeElement.MediaPlayer)} state={session?.PlaybackState} durationTicks={session?.NaturalDuration.Ticks} positionTicks={session?.Position.Ticks} active={preview.IsPresentationActive} enabled={preview.NativeElement.AreTransportControlsEnabled}"));
            foreach (var (name, element) in _watched) AppendElement(text, name, element);
            AppendParts(text, preview.NativeElement);
            Console.Error.WriteLine(text.ToString());
        }
        catch (Exception error) { WriteFailure(stage, error, reserved: true); }
    }

    /// <summary>Observes post-adoption layout and the actual player's first ready state without waiting or changing it.</summary>
    /// <param name="stage">The captured request revision used by the immediate and queued snapshots.</param>
    internal void AfterReplace(string stage)
    {
        if (_disposed || _records >= MaximumRecords) return;
        try
        {
            RetirePlayer();
            var player = _dialogue.Player;
            Record(stage);
            _dialogue.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                try
                {
                    Record(string.Create(CultureInfo.InvariantCulture,
                        $"{stage}:queued capturedPlayer={Identity(player)} currentPlayerMatches={ReferenceEquals(player, _dialogue.Player)}"));
                }
                catch (Exception error) { WriteFailure("queued", error); }
            });
            if (player is null) return;
            _observedPlayer = player;
            _observedSession = player.PlaybackSession;
            player.MediaOpened += OnMediaOpened;
            _observedSession.PlaybackStateChanged += OnPlaybackStateChanged;
            if (_observedSession.PlaybackState == MediaPlaybackState.Paused)
            {
                Record(stage + ":already-paused");
                RetirePlayer();
            }
        }
        catch (Exception error)
        {
            RetirePlayer();
            WriteFailure(stage, error);
        }
    }

    /// <summary>Detaches readiness observers before row or source retirement, without touching the player.</summary>
    internal void RetirePlayer()
    {
        var player = _observedPlayer;
        var session = _observedSession;
        _observedPlayer = null;
        _observedSession = null;
        try { if (player is not null) player.MediaOpened -= OnMediaOpened; }
        catch (Exception error) { WriteFailure("detach-opened", error); }
        try { if (session is not null) session.PlaybackStateChanged -= OnPlaybackStateChanged; }
        catch (Exception error) { WriteFailure("detach-state", error); }
    }

    /// <summary>Retires all diagnostic subscriptions before the production native owners are disposed.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RetirePlayer();
        foreach (var (_, element) in _watched)
        {
            try { element.Loaded -= OnLoaded; element.Unloaded -= OnUnloaded; }
            catch (Exception error) { WriteFailure("detach-mount", error); }
        }
    }

    /// <summary>Records native load order after production event handlers already registered on these owners.</summary>
    private void OnLoaded(object sender, RoutedEventArgs args) => Record("loaded:" + OwnerName(sender));

    /// <summary>Records native unload order without remounting or retaining the presentation.</summary>
    private void OnUnloaded(object sender, RoutedEventArgs args) => Record("unloaded:" + OwnerName(sender));

    /// <summary>Queues a UI observation of the exact player that reported opening.</summary>
    private void OnMediaOpened(MediaPlayer sender, object args) => QueueReady(sender, "media-opened");

    /// <summary>Queues a UI observation only for the currently observed session reaching Paused.</summary>
    private void OnPlaybackStateChanged(MediaPlaybackSession sender, object args)
    {
        try
        {
            if (ReferenceEquals(sender, _observedSession) && sender.PlaybackState == MediaPlaybackState.Paused &&
                _observedPlayer is { } player)
                QueueReady(player, "paused");
        }
        catch (Exception error) { WriteFailure("state-event", error); }
    }

    /// <summary>Rejects retired native callbacks and detaches the one-shot observer after a ready dispatcher snapshot.</summary>
    private void QueueReady(MediaPlayer player, string stage)
    {
        try
        {
            _dialogue.DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    if (_disposed || !ReferenceEquals(player, _observedPlayer) ||
                        !ReferenceEquals(player, _dialogue.Player)) return;
                    Record(stage);
                    if (player.PlaybackSession.PlaybackState == MediaPlaybackState.Paused) RetirePlayer();
                }
                catch (Exception error) { WriteFailure(stage, error); }
            });
        }
        catch (Exception error) { WriteFailure(stage, error); }
    }

    /// <summary>Names one retained owner without traversing its ancestry.</summary>
    private string OwnerName(object sender) => _watched.FirstOrDefault(item => ReferenceEquals(item.Element, sender)).Name ?? "unknown";

    /// <summary>Formats a process-local reference identity without serializing the native object.</summary>
    /// <param name="value">The borrowed owner or null.</param>
    /// <returns>An invariant identity useful only within this process.</returns>
    internal static string Identity(object? value) => value is null ? "null" : RuntimeHelpers.GetHashCode(value).ToString("X8", CultureInfo.InvariantCulture);

    /// <summary>Records geometry and ownership that distinguishes missing parts, layout and VSM opacity suppression.</summary>
    private static void AppendElement(StringBuilder text, string label, FrameworkElement element)
    {
        text.Append(string.Create(CultureInfo.InvariantCulture,
            $" |{label}#{Identity(element)} parent={Identity(VisualTreeHelper.GetParent(element))} root={Identity(element.XamlRoot)} loaded={element.IsLoaded} visibility={element.Visibility} opacity={element.Opacity:R} actual={element.ActualWidth:R},{element.ActualHeight:R} desired={element.DesiredSize.Width:R},{element.DesiredSize.Height:R} enabled={(element as Control)?.IsEnabled}"));
        if (element.Clip is RectangleGeometry clip)
            text.Append(string.Create(CultureInfo.InvariantCulture, $" clip={clip.Rect.X:R},{clip.Rect.Y:R},{clip.Rect.Width:R},{clip.Rect.Height:R}"));
        else text.Append(" clip=").Append(element.Clip?.GetType().Name ?? "null");
        if (element is CommandBar commands) text.Append(" content=").Append(Identity(commands.Content));
        if (element is TextBlock caption) text.Append(" text=").Append(caption.Text.Replace('\r', ' ').Replace('\n', ' '));
    }

    /// <summary>Visits a bounded template subtree and emits only known transport parts and their current visual states.</summary>
    private static void AppendParts(StringBuilder text, DependencyObject root)
    {
        HashSet<string> missing = new(StringComparer.Ordinal)
        {
            "TransportControlsPresenter", "RootGrid", "ControlPanelGrid",
            "ControlPanel_ControlPanelVisibilityStates_Border", "MediaControlsCommandBar", "ProgressSlider", "caption"
        };
        Queue<DependencyObject> pending = new();
        pending.Enqueue(root);
        var visited = 0;
        var scheduled = 1;
        while (pending.TryDequeue(out var node))
        {
            visited++;
            if (node is FrameworkElement element)
            {
                var name = AutomationProperties.GetAutomationId(element) == "Playback.ElapsedAndDuration"
                    ? "caption" : element.Name;
                if (missing.Remove(name) || name == "LayoutRoot") AppendElement(text, name, element);
                foreach (var group in VisualStateManager.GetVisualStateGroups(element).Take(8)
                             .Where(group => group.Name is "MediaStates" or "ControlPanelVisibilityStates"))
                    text.Append(" vsm#").Append(Identity(element)).Append(':').Append(group.Name).Append('=').Append(group.CurrentState?.Name ?? "null");
            }
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(node) && scheduled < MaximumVisuals; index++)
            {
                pending.Enqueue(VisualTreeHelper.GetChild(node, index));
                scheduled++;
            }
        }
        text.Append(string.Create(CultureInfo.InvariantCulture, $" visited={visited} traversalCapReached={scheduled == MaximumVisuals} missing={string.Join(',', missing)}"));
    }

    /// <summary>Suppresses failures from diagnostic reads and stderr itself; no production failure policy is changed.</summary>
    private void WriteFailure(string stage, Exception error, bool reserved = false)
    {
        if (!reserved && Interlocked.Increment(ref _records) > MaximumRecords) return;
        try { Console.Error.WriteLine($"DIALOGUE_TRACE stage={stage} diagnostic-error={error.GetType().Name}"); }
        catch (Exception)
        {
            // A retired stderr sink disables further diagnostic writes without changing production ownership.
            Interlocked.Exchange(ref _records, MaximumRecords);
        }
    }
}
