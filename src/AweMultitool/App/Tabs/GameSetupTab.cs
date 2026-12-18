using AweMultitool.Core.Install;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Workflows;
using Slfx77.Multitool.WinUI.Localization;
using Slfx77.Multitool.WinUI.Operations;
using Slfx77.Multitool.WinUI.Workspaces;

namespace AweMultitool;

/// <summary>Runs explicit independent game setup, preview and restoration through the existing portable operation.</summary>
/// <remarks>Inputs and completed outcomes survive navigation and Explore changes. The pane never downloads
/// optional components, selects an Explore source or starts work merely because it becomes visible.</remarks>
public sealed class GameSetupTab : UserControl, IAsyncDisposable
{
    private readonly List<Exception> _retirementFailures = [];
    private readonly ExclusiveWorkflowOperation _actions;
    private readonly TextBox _gameFolder = new() { MinWidth = 0 };
    private readonly TextBox _wrapperPath = new() { MinWidth = 0 };
    private readonly TextBox _hookPath = new() { MinWidth = 0 };
    private readonly ComboBox _mode = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBoxItem _applyMode = new() { Tag = "Apply" };
    private readonly ComboBoxItem _restoreMode = new() { Tag = "Restore" };
    private readonly ComboBox _steps = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBoxItem _completeSetup = new() { Tag = "Complete" };
    private readonly ComboBoxItem _discCheckOnly = new() { Tag = "CdCheck" };
    private readonly ComboBoxItem _launcherOnly = new() { Tag = "Launcher" };
    private readonly CheckBox _force = new();
    private readonly Button _pickGameFolder = new();
    private readonly Button _pickWrapper = new();
    private readonly Button _pickHook = new();
    private readonly Button _preview = new();
    private readonly Button _apply = new();
    private readonly Button _cancel = new() { Visibility = Visibility.Collapsed };
    // The job owner drives this bar; the page's footer shows what it holds.
    private readonly ProgressBar _jobProgress = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _title = WorkspacePane.Title(string.Empty);
    private readonly ScrollViewer _results = new()
    {
        HorizontalScrollMode = ScrollMode.Disabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
    private WindowWorkflowContext? _context;
    private ToolWorkspace? _page;
    private ExportJobPresenter<GameSetupInvocation, GameSetupResult>? _jobs;
    private GameSetupResult? _shown;
    private Task? _disposeTask;
    private bool _running;
    private bool _disposed;
    private long _revision;

    /// <summary>Creates retained native inputs without inspecting or modifying any game directory.</summary>
    public GameSetupTab()
    {
        _actions = new ExclusiveWorkflowOperation(RefreshControls, CompleteOperation, ReportFailure);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        _mode.Items.Add(_applyMode);
        _mode.Items.Add(_restoreMode);
        _mode.SelectedIndex = 0;
        _steps.Items.Add(_completeSetup);
        _steps.Items.Add(_discCheckOnly);
        _steps.Items.Add(_launcherOnly);
        _steps.SelectedIndex = 0;
        _title.Margin = new Thickness(0);
        _apply.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        (string Id, FrameworkElement Control)[] named =
        [
            ("GameSetup.GameFolder", _gameFolder), ("GameSetup.PickGameFolder", _pickGameFolder), ("GameSetup.Mode", _mode),
            ("GameSetup.Steps", _steps), ("GameSetup.Wrapper", _wrapperPath), ("GameSetup.PickWrapper", _pickWrapper),
            ("GameSetup.Hook", _hookPath), ("GameSetup.PickHook", _pickHook), ("GameSetup.Force", _force),
            ("GameSetup.Preview", _preview), ("GameSetup.Apply", _apply), ("GameSetup.Cancel", _cancel),
            ("GameSetup.Results", _results)
        ];
        foreach (var (id, control) in named) AutomationProperties.SetAutomationId(control, id);
        _pickGameFolder.Click += PickGameFolder_Click;
        _pickWrapper.Click += PickWrapper_Click;
        _pickHook.Click += PickHook_Click;
        _preview.Click += Preview_Click;
        _apply.Click += Apply_Click;
        _cancel.Click += Cancel_Click;
        _mode.SelectionChanged += ModeBox_SelectionChanged;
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
        var localization = context.Window.Localization;
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext(this, localization);
        localization.BindChoice(_applyMode, "GameSetup.Mode.Apply");
        localization.BindChoice(_restoreMode, "GameSetup.Mode.Restore");
        localization.BindChoice(_completeSetup, "GameSetup.CompleteSetup");
        localization.BindChoice(_discCheckOnly, "GameSetup.DiscCheckOnly");
        localization.BindChoice(_launcherOnly, "GameSetup.LauncherOnly");
        localization.Bind(_gameFolder, TextBox.PlaceholderTextProperty, "GameSetup.GameFolderPlaceholder");
        localization.Bind(_gameFolder, ToolTipService.ToolTipProperty, "GameSetup.Help");
        localization.Bind(_wrapperPath, TextBox.PlaceholderTextProperty, "GameSetup.OptionalFile");
        localization.Bind(_wrapperPath, ToolTipService.ToolTipProperty, "GameSetup.WrapperHint");
        localization.Bind(_hookPath, TextBox.PlaceholderTextProperty, "GameSetup.OptionalFile");
        localization.Bind(_hookPath, ToolTipService.ToolTipProperty, "GameSetup.HookHint");
        localization.Bind(_steps, ToolTipService.ToolTipProperty, "GameSetup.DefaultSteps");
        foreach (var (button, name) in new[]
                 {
                     (_pickGameFolder, "GameSetup.PickGameFolder"), (_pickWrapper, "GameSetup.PickWrapper"),
                     (_pickHook, "GameSetup.PickHook")
                 })
        {
            localization.Bind(button, ContentControl.ContentProperty, "GameSetup.Browse");
            localization.Bind(button, AutomationProperties.NameProperty, name);
        }
        localization.Bind(_preview, ContentControl.ContentProperty, "GameSetup.Preview");
        localization.Bind(_preview, ToolTipService.ToolTipProperty, "GameSetup.NoWrites");
        localization.Bind(_cancel, ContentControl.ContentProperty, "GameSetup.Cancel");
        var forceText = new TextBlock { TextWrapping = TextWrapping.Wrap };
        localization.Bind(forceText, TextBlock.TextProperty, "GameSetup.Force");
        _force.Content = forceText;

        var page = _page = new ToolWorkspace(localization, "GameSetup");
        page.AddField("GameFolder", static catalog => catalog.GetString("GameSetup.GameFolder"), _gameFolder, _pickGameFolder);
        page.AddField("Mode", static catalog => catalog.GetString("GameSetup.Mode"), _mode);
        page.AddField("Wrapper", static catalog => catalog.GetString("GameSetup.Wrapper"), _wrapperPath, _pickWrapper);
        page.AddField("Hook", static catalog => catalog.GetString("GameSetup.Hook"), _hookPath, _pickHook);
        page.Bar.Add(_title);
        page.Body = _results;
        var steps = PanelRow.Above(localization.Language.GetString("GameSetup.StepSelection"), _steps);
        localization.Bind((TextBlock)steps.Children[0], TextBlock.TextProperty, "GameSetup.StepSelection");
        page.Options.Children.Add(PanelSection.Untitled(steps, _force));
        page.Actions.Children.Add(_cancel);
        page.Actions.Children.Add(_preview);
        page.Actions.Children.Add(_apply);
        localization.Bind(page.Status, TextBlock.TextProperty, "GameSetup.Ready");
        _jobProgress.ValueChanged += (_, _) => ShowProgress();
        _jobProgress.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => ShowProgress());
        localization.Language.Changed += OnLanguageChanged;
        Content = page;

        _jobs = new ExportJobPresenter<GameSetupInvocation, GameSetupResult>(new GameSetupInvocationOperation(),
            _jobProgress, page.Bar.Count, _cancel, localization,
            static result => GameSetupPresentation.ChangedFiles(result) > 0);
        ShowResult(null);
        RefreshControls();
    }

    /// <summary>Whether another picker or complete setup invocation may be admitted.</summary>
    private bool CanStart => !_disposed && !_actions.IsBusy && _context is { IsClosing: false };

    /// <summary>The invariant selected action, independent of localized ComboBox captions.</summary>
    private bool IsRestore => (_mode.SelectedItem as ComboBoxItem)?.Tag as string == "Restore";

    /// <summary>Copies the job owner's progress into the page's footer.</summary>
    private void ShowProgress()
    {
        if (_page is not { } page) return;
        page.Progress = _jobProgress.Visibility != Visibility.Visible ? null
            : _jobProgress.Maximum > _jobProgress.Minimum
                ? (_jobProgress.Value - _jobProgress.Minimum) / (_jobProgress.Maximum - _jobProgress.Minimum)
                : 0;
    }

    /// <summary>Shows one run's file outcomes as a table under the heading for a preview or a run.</summary>
    /// <param name="result">The complete or observed partial outcomes, or null before the first run.</param>
    private void ShowResult(GameSetupResult? result)
    {
        if (_context is not { } context) return;
        _shown = result;
        var localization = context.Window.Localization;
        localization.Bind(_title, TextBlock.TextProperty, GameSetupPresentation.Title(result?.Request));
        var catalog = localization.Language.Catalog;
        var table = new PageTable(new PageTableColumn(catalog.GetString("GameSetup.File")),
            new PageTableColumn(catalog.GetString("GameSetup.Outcome")),
            new PageTableColumn(catalog.GetString("GameSetup.Detail")));
        table.Show(result is null ? [] : GameSetupPresentation.Rows(result, catalog));
        _results.Content = table;
    }

    /// <summary>Writes the table's headings and outcomes again in the new language.</summary>
    /// <param name="sender">The window's display language.</param><param name="args">Its change.</param>
    private void OnLanguageChanged(object? sender, EventArgs args)
    {
        if (!_disposed) ShowResult(_shown);
    }

    /// <summary>Writes one line of state into the page's footer.</summary>
    /// <param name="key">The application's text.</param><param name="arguments">Its values.</param>
    private void SetStatus(string key, params object?[] arguments)
    {
        if (_context is { } context && _page is { } page)
            context.Window.Localization.Bind(page.Status, TextBlock.TextProperty, key, arguments);
    }

    /// <summary>Chooses an independent installed-game directory through the borrowed native window.</summary>
    /// <param name="sender">The folder command.</param><param name="args">The native activation event.</param>
    private async void PickGameFolder_Click(object sender, RoutedEventArgs args) => await RunExclusiveAsync(async () =>
    {
        if (_context is not { IsClosing: false } context) return;
        var path = await context.Window.PickFolderAsync();
        if (!_disposed && !context.IsClosing && path is not null) _gameFolder.Text = path;
    });

    /// <summary>Chooses a caller-supplied wrapper ZIP or DLL without downloading or deploying it.</summary>
    /// <param name="sender">The wrapper command.</param><param name="args">The native activation event.</param>
    private async void PickWrapper_Click(object sender, RoutedEventArgs args) => await PickFileAsync(_wrapperPath, [".zip", ".dll"]);

    /// <summary>Chooses a caller-supplied JimmyHook DLL without downloading or deploying it.</summary>
    /// <param name="sender">The hook command.</param><param name="args">The native activation event.</param>
    private async void PickHook_Click(object sender, RoutedEventArgs args) => await PickFileAsync(_hookPath, [".dll"]);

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
        if (!_disposed) RefreshControls();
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
        var folder = _gameFolder.Text.Trim();
        if (folder.Length == 0)
        {
            SetStatus("GameSetup.FolderRequired");
            return Task.CompletedTask;
        }
        var restore = IsRestore;
        var steps = (_steps.SelectedItem as ComboBoxItem)?.Tag as string;
        var request = new GameSetupRequest(folder, !restore && steps == "CdCheck",
            !restore && steps == "Launcher", restore ? null : OptionalPath(_wrapperPath.Text),
            restore ? null : OptionalPath(_hookPath.Text), restore, dryRun, !restore && _force.IsChecked == true);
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
        var observedSteps = new List<GameSetupStep>();
        GameSetupResult? completed = null;
        _running = true;
        ShowResult(new GameSetupResult(request, [], null, false));
        SetStatus(request.DryRun ? "GameSetup.NoWrites" : "GameSetup.RetainedOutcomes");
        var observedRequest = request with
        {
            StepCompleted = step => DispatcherQueue.TryEnqueue(() =>
            {
                if (_disposed || !_running || revision != _revision) return;
                try
                {
                    observedSteps.Add(step);
                    ShowResult(new GameSetupResult(request, observedSteps.ToArray(), null, false));
                    SetStatus("GameSetup.StepCompleted", observedSteps.Count, step.FileName);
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
            if (!_disposed && _context is { IsClosing: false } context && _page is { } page)
            {
                if (completed is { } result)
                {
                    ShowResult(result);
                    context.Window.Localization.Bind(page.Status, TextBlock.TextProperty, GameSetupPresentation.Status(result).Resolve);
                }
                else if (presentation.Operation.ExecutionFailure is { } error)
                    ShowResult(new GameSetupResult(request, observedSteps.ToArray(), error, false));
                else
                    ShowResult(new GameSetupResult(request, observedSteps.ToArray(), null, true));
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
    private Task RunExclusiveAsync(Func<Task> action) => CanStart ? _actions.RunAsync(action) : Task.CompletedTask;

    /// <summary>Retires per-step presentation before Shared refreshes this live pane's idle controls.</summary>
    private void CompleteOperation()
    {
        _running = false;
        RefreshControls();
    }

    /// <summary>Keeps request options fixed during native picking and admitted work while retaining inactive mode choices.</summary>
    private void RefreshControls()
    {
        if (_context is not { } context) return;
        var free = CanStart;
        foreach (Control input in new Control[] { _gameFolder, _pickGameFolder, _mode, _preview, _apply }) input.IsEnabled = free;
        foreach (Control option in new Control[] { _steps, _wrapperPath, _pickWrapper, _hookPath, _pickHook, _force })
            option.IsEnabled = free && !IsRestore;
        var localization = context.Window.Localization;
        localization.Bind(_apply, ContentControl.ContentProperty, IsRestore ? "GameSetup.Restore" : "GameSetup.Apply");
        localization.Bind(_mode, ToolTipService.ToolTipProperty, IsRestore ? "GameSetup.RestoreHelp" : "GameSetup.ApplyHelp");
    }

    /// <summary>Retains an error locally and forwards unexpected presentation failures to the existing diagnostic sink.</summary>
    /// <param name="error">The original picker, operation or native presentation failure.</param>
    private void ReportFailure(Exception error)
    {
        try
        {
            SetStatus("GameSetup.OperationFailed", error.Message);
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
        if (_context is { } context) context.Window.Localization.Language.Changed -= OnLanguageChanged;
        var actionRetirement = _actions.DisposeAsync().AsTask();
        _ = DisposeCoreAsync(completion, actionRetirement);
        return new ValueTask(_disposeTask);
    }

    /// <summary>Retires shared jobs and their full native continuations before releasing the page.</summary>
    /// <param name="completion">The retirement marker published before native callbacks can reenter.</param>
    /// <param name="actionRetirement">Shared's complete picker/action drain, admitted before existing job cancellation.</param>
    /// <returns>Completion after all independent releases and reporting failures have been observed.</returns>
    private async Task DisposeCoreAsync(TaskCompletionSource completion, Task actionRetirement)
    {
        List<Exception> failures = [];
        Task jobRetirement = Task.CompletedTask;
        try { jobRetirement = _jobs?.DisposeAsync().AsTask() ?? Task.CompletedTask; }
        catch (Exception error) { failures.Add(error); }
        var drain = Task.WhenAll(actionRetirement, jobRetirement);
        try { await drain; }
        catch (Exception error)
        {
            if (drain.Exception is { } errors) failures.AddRange(errors.InnerExceptions);
            else failures.Add(error);
        }
        try { _page?.Dispose(); }
        catch (Exception error) { failures.Add(error); }
        failures.AddRange(_retirementFailures);
        if (failures.Count == 0) completion.TrySetResult();
        else completion.TrySetException(new AggregateException("Game setup cleanup failed.", failures));
    }
}
