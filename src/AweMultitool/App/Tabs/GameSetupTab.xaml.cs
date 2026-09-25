using AweMultitool.Core.Install;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.WinUI.Operations;

namespace AweMultitool;

/// <summary>Runs explicit independent game setup, preview and restoration through the existing portable operation.</summary>
/// <remarks>Inputs and completed outcomes survive navigation and Explore changes. The pane never downloads
/// optional components, selects an Explore source or starts work merely because it becomes visible.</remarks>
public sealed partial class GameSetupTab : UserControl, IAsyncDisposable
{
    private readonly List<Exception> _retirementFailures = [];
    private WindowWorkflowContext? _context;
    private ExportJobPresenter<GameSetupInvocation, GameSetupResult>? _jobs;
    private Task _activeTask = Task.CompletedTask;
    private Task? _disposeTask;
    private bool _busy;
    private bool _constructed;
    private bool _running;
    private bool _disposed;
    private long _revision;

    /// <summary>Creates retained native inputs without inspecting or modifying any game directory.</summary>
    public GameSetupTab()
    {
        InitializeComponent();
        _constructed = true;
    }

    /// <summary>Borrows one owning window's native pickers and localization without observing its Explore source.</summary>
    /// <param name="context">The pane-scoped window services retained until shutdown drains this pane.</param>
    /// <exception cref="ArgumentNullException">The context is null.</exception>
    /// <exception cref="ObjectDisposedException">The pane has retired.</exception>
    /// <exception cref="InvalidOperationException">A different owning context was already bound.</exception>
    internal void Bind(WindowWorkflowContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ReferenceEquals(_context, context)) return;
        if (_context is not null) throw new InvalidOperationException("Game setup is already bound to a window.");
        _context = context;
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext(this, context.Window.Localization);
        Workspace.Initialize(context.Window.Localization, "GameSetup.Options", null, "GameSetup");
        _jobs = new ExportJobPresenter<GameSetupInvocation, GameSetupResult>(new GameSetupInvocationOperation(),
            JobProgress, JobStatus, CancelButton, context.Window.Localization,
            static result => GameSetupPresentation.ChangedFiles(result) > 0);
        RefreshControls();
    }

    /// <summary>Whether another picker or complete setup invocation may be admitted.</summary>
    private bool CanStart => !_disposed && !_busy && _context is { IsClosing: false };

    /// <summary>The invariant selected action, independent of localized ComboBox captions.</summary>
    private bool IsRestore => (ModeBox.SelectedItem as ComboBoxItem)?.Tag as string == "Restore";

    /// <summary>Chooses an independent installed-game directory through the borrowed native window.</summary>
    /// <param name="sender">The folder command.</param><param name="args">The native activation event.</param>
    private async void PickGameFolder_Click(object sender, RoutedEventArgs args) => await RunExclusiveAsync(async () =>
    {
        if (_context is not { IsClosing: false } context) return;
        var path = await context.Window.PickFolderAsync();
        if (!_disposed && !context.IsClosing && path is not null) GameFolder.Text = path;
    });

    /// <summary>Chooses a caller-supplied wrapper ZIP or DLL without downloading or deploying it.</summary>
    /// <param name="sender">The wrapper command.</param><param name="args">The native activation event.</param>
    private async void PickWrapper_Click(object sender, RoutedEventArgs args) => await PickFileAsync(WrapperPath, [".zip", ".dll"]);

    /// <summary>Chooses a caller-supplied JimmyHook DLL without downloading or deploying it.</summary>
    /// <param name="sender">The hook command.</param><param name="args">The native activation event.</param>
    private async void PickHook_Click(object sender, RoutedEventArgs args) => await PickFileAsync(HookPath, [".dll"]);

    /// <summary>Serializes a native file choice with all setup work and rejects late picker results during shutdown.</summary>
    /// <param name="target">The retained optional-file text input.</param>
    /// <param name="extensions">The actual supported native file extensions.</param>
    /// <returns>Completion after the picker and any current input update.</returns>
    private Task PickFileAsync(TextBox target, IReadOnlyList<string> extensions) => RunExclusiveAsync(async () =>
    {
        if (_context is not { IsClosing: false } context) return;
        var path = await context.Window.PickFileAsync(extensions);
        if (!_disposed && !context.IsClosing && path is not null) target.Text = path;
    });

    /// <summary>Updates only applicable options and captions while retaining the last run's independent result.</summary>
    /// <param name="sender">The action selector.</param><param name="args">The native selection event.</param>
    private void ModeBox_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_constructed && !_disposed) RefreshControls();
    }

    /// <summary>Inspects the captured apply or restore request without writing any game file.</summary>
    /// <param name="sender">The explicit preview command.</param><param name="args">The activation event.</param>
    private async void Preview_Click(object sender, RoutedEventArgs args) => await StartAsync(dryRun: true);

    /// <summary>Runs the explicitly selected apply or restore operation with captured options.</summary>
    /// <param name="sender">The explicit modifying command.</param><param name="args">The activation event.</param>
    private async void Apply_Click(object sender, RoutedEventArgs args) => await StartAsync(dryRun: false);

    /// <summary>Captures all paths and flags before disabling input and admitting the complete shared job.</summary>
    /// <param name="dryRun">Whether the user requested inspection only.</param>
    /// <returns>The complete tracked operation and native terminal presentation.</returns>
    private Task StartAsync(bool dryRun)
    {
        if (!CanStart) return Task.CompletedTask;
        var folder = GameFolder.Text.Trim();
        if (folder.Length == 0)
        {
            UiText.Bind(LocalStatus, TextBlock.TextProperty, "GameSetup.FolderRequired");
            return Task.CompletedTask;
        }
        var restore = IsRestore;
        var steps = (StepsBox.SelectedItem as ComboBoxItem)?.Tag as string;
        var request = new GameSetupRequest(folder, !restore && steps == "CdCheck",
            !restore && steps == "Launcher", restore ? null : OptionalPath(WrapperPath.Text),
            restore ? null : OptionalPath(HookPath.Text), restore, dryRun, !restore && ForceBox.IsChecked == true);
        return RunExclusiveAsync(() => ExecuteAsync(request));
    }

    /// <summary>Retains completed file outcomes even when cancellation prevents Shared from confirming its final item.</summary>
    /// <param name="request">The user's immutable independent operation plan.</param>
    /// <returns>Completion after the registered operation and shared job have fully drained.</returns>
    /// <exception cref="InvalidOperationException">The pane has not bound its window's job owner.</exception>
    private async Task ExecuteAsync(GameSetupRequest request)
    {
        var jobs = _jobs ?? throw new InvalidOperationException("Game setup is not bound to a window.");
        var revision = ++_revision;
        var identity = new object();
        var observedSteps = new List<GameSetupStep>();
        GameSetupResult? completed = null;
        _running = true;
        Results.SetDocument(GameSetupPresentation.Create(identity, new GameSetupResult(request, [], null, false), running: true));
        UiText.Bind(LocalStatus, TextBlock.TextProperty, request.DryRun ? "GameSetup.NoWrites" : "GameSetup.RetainedOutcomes");
        var observedRequest = request with
        {
            StepCompleted = step => DispatcherQueue.TryEnqueue(() =>
            {
                if (_disposed || !_running || revision != _revision) return;
                try
                {
                    observedSteps.Add(step);
                    Results.SetDocument(GameSetupPresentation.Create(identity,
                        new GameSetupResult(request, observedSteps.ToArray(), null, false), running: true));
                    UiText.Bind(LocalStatus, TextBlock.TextProperty, "GameSetup.StepCompleted", observedSteps.Count, step.FileName);
                }
                catch (Exception error) { ReportFailure(error); }
            })
        };
        var invocation = new GameSetupInvocation(observedRequest, result => completed = result);
        var status = new ExportStatusText<GameSetupInvocation, GameSetupResult>(
            _ => GameSetupPresentation.Running(request), _ => GameSetupPresentation.Running(request),
            (result, _) =>
            {
                if (completed is { } outcome) return GameSetupPresentation.Status(outcome);
                if (result.ExecutionFailure is { } error) return DocumentText.Resource("GameSetup.OperationFailed", error.Message);
                return DocumentText.Resource("GameSetup.Canceled", 0, 0);
            });
        try
        {
            var presentation = await jobs.RunAsync(new SequentialOperationRequest<GameSetupInvocation, GameSetupResult>([invocation]), status);
            _running = false;
            if (!_disposed && _context is { IsClosing: false } context)
            {
                if (completed is { } result)
                {
                    Results.SetDocument(GameSetupPresentation.Create(identity, result));
                    context.Window.Localization.Bind(LocalStatus, TextBlock.TextProperty, GameSetupPresentation.Status(result).Resolve);
                }
                else if (presentation.Operation.ExecutionFailure is { } error)
                    Results.SetDocument(GameSetupPresentation.Create(identity,
                        new GameSetupResult(request, observedSteps.ToArray(), error, false)));
                else
                    Results.SetDocument(GameSetupPresentation.Create(identity,
                        new GameSetupResult(request, observedSteps.ToArray(), null, true)));
            }
            presentation.ThrowIfUnreportedFailure();
        }
        finally { _running = false; }
    }

    /// <summary>Requests cooperative cancellation while retaining all already completed file outcomes.</summary>
    /// <param name="sender">The native cancel command.</param><param name="args">The activation event.</param>
    private void Cancel_Click(object sender, RoutedEventArgs args)
    {
        if (_disposed) return;
        try { _jobs?.Cancel(); }
        catch (Exception error) { ReportFailure(error); }
    }

    /// <summary>Publishes complete shutdown tracking before invoking an admitted picker or setup operation.</summary>
    /// <param name="action">The captured task to run while inputs remain disabled.</param>
    /// <returns>The retained completion marker, including local error reporting.</returns>
    private Task RunExclusiveAsync(Func<Task> action)
    {
        if (!CanStart) return Task.CompletedTask;
        _busy = true;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _activeTask = completion.Task;
        _ = CompleteExclusiveAsync(action, completion);
        return completion.Task;
    }

    /// <summary>Drains the entire admitted task and presents failures without releasing the busy guard early.</summary>
    /// <param name="action">The operation already registered with shutdown.</param>
    /// <param name="completion">The marker published before any reentrant native callback.</param>
    /// <returns>Completion once processing, result adoption and reporting all settle.</returns>
    private async Task CompleteExclusiveAsync(Func<Task> action, TaskCompletionSource completion)
    {
        try { RefreshControls(); await action(); }
        catch (Exception error)
        {
            if (_disposed) _retirementFailures.Add(error);
            else ReportFailure(error);
        }
        finally
        {
            _busy = false;
            _running = false;
            try { if (!_disposed) RefreshControls(); }
            catch (Exception error) { _retirementFailures.Add(error); }
            completion.TrySetResult();
        }
    }

    /// <summary>Keeps request options fixed during native picking and admitted work while retaining inactive mode choices.</summary>
    private void RefreshControls()
    {
        InputPanel.IsEnabled = CanStart;
        ApplyOptions.IsEnabled = !IsRestore;
        UiText.Bind(ApplyButton, ContentControl.ContentProperty, IsRestore ? "GameSetup.Restore" : "GameSetup.Apply");
        UiText.Bind(ModeHelp, TextBlock.TextProperty, IsRestore ? "GameSetup.RestoreHelp" : "GameSetup.ApplyHelp");
    }

    /// <summary>Retains an error locally and forwards unexpected presentation failures to the existing diagnostic sink.</summary>
    /// <param name="error">The original picker, operation or native presentation failure.</param>
    private void ReportFailure(Exception error)
    {
        try
        {
            UiText.Bind(LocalStatus, TextBlock.TextProperty, "GameSetup.OperationFailed", error.Message);
            _context?.Window.ReportFailure(nameof(GameSetupTab), error);
        }
        catch (Exception reportingError) { _retirementFailures.Add(new AggregateException(error, reportingError)); }
    }

    /// <summary>Converts an optional native text entry into the portable request's explicit absence value.</summary>
    /// <param name="text">The user's unchanged input field.</param><returns>A trimmed path or null when blank.</returns>
    private static string? OptionalPath(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>Stops admission immediately, cancels the job and drains it before borrowed controls retire.</summary>
    /// <returns>The same complete shutdown task for repeated calls.</returns>
    public ValueTask DisposeAsync()
    {
        if (_disposeTask is not null) return new ValueTask(_disposeTask);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _disposeTask = completion.Task;
        _disposed = true;
        _running = false;
        ++_revision;
        _ = DisposeCoreAsync(completion);
        return new ValueTask(_disposeTask);
    }

    /// <summary>Retires shared jobs and their full native continuations before releasing structured presentation.</summary>
    /// <param name="completion">The retirement marker published before native callbacks can reenter.</param>
    /// <returns>Completion after all independent releases and reporting failures have been observed.</returns>
    private async Task DisposeCoreAsync(TaskCompletionSource completion)
    {
        List<Exception> failures = [];
        Task jobRetirement = Task.CompletedTask;
        try { jobRetirement = _jobs?.DisposeAsync().AsTask() ?? Task.CompletedTask; }
        catch (Exception error) { failures.Add(error); }
        try { await Task.WhenAll(_activeTask, jobRetirement); }
        catch (Exception error) { failures.Add(error); }
        try { Results.Dispose(); }
        catch (Exception error) { failures.Add(error); }
        try { Workspace.Dispose(); }
        catch (Exception error) { failures.Add(error); }
        failures.AddRange(_retirementFailures);
        if (failures.Count == 0) completion.TrySetResult();
        else completion.TrySetException(new AggregateException("Game setup cleanup failed.", failures));
    }

}
