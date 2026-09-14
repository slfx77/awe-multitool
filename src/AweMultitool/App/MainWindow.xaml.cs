using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.WinUI.Localization;
using Slfx77.Multitool.WinUI.Settings;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using System.Globalization;
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Caching;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Settings;
using Slfx77.Multitool.WinUI.Controls;

namespace AweMultitool;

public sealed partial class MainWindow : Window, IAsyncDisposable
{
    private Slfx77.Multitool.WinUI.Shell.WindowChrome? _windowChrome;

    /// <summary>The shared navigation owning implemented application destinations.</summary>
    private NavigationView AppNavigation => ApplicationFrame.Navigation;
    /// <summary>The shared Explore parent of this application's supported views.</summary>
    private NavigationViewItem ExploreNavigationItem => ApplicationFrame.ExploreNavigationItem;
    /// <summary>The retained root used for theme and lifecycle bindings.</summary>
    private FrameworkElement WindowRoot => ApplicationFrame;
    /// <summary>The shared status display for the application's current operation.</summary>
    private TextBlock StatusText => ApplicationFrame.StatusElement;


    private const int LogicalWidth = 1500;
    private const int LogicalHeight = 940;
    private ThemeLanguageSettings? _sharedSettings;
    private DisplayLanguage _strings => DisplayLanguage;
    private ExploreShell? _shell;
    private SourceToolbar? _sourceToolbar;
    private AppBarButton? _refreshButton;
    private readonly Dictionary<NavigationViewItem, (string View, string Pane)> _paneItems = [];
    private bool _synchronizingNavigation;
    private readonly Dictionary<string, string> _selectedPanes = new(StringComparer.Ordinal)
        { ["data"] = "Scripts", ["maps"] = "Levels", ["assets"] = "Textures" };
    private bool _closed;
    private readonly Slfx77.Multitool.WinUI.Shell.WindowLifetime _lifetime;
    private readonly FolderWorkflowContext _folderWorkflows;
    private Slfx77.Multitool.WinUI.Direct3D12.Direct3D12Graphics? _nativeGraphics;
    private Core.Diagnostics.ViewerParityTrace? _parityTrace;
    private readonly List<Exception> _parityStartupReportingFailures = [];
    private readonly HashSet<Task> _levelPresentationTasks = [];
    private readonly List<Exception> _levelPresentationFailures = [];
    private bool? _levelPresentationActive;

    /// <summary>The source session owned by this application window.</summary>
    public ExploreWorkspace Workspace { get; } = new();

    /// <summary>The window-owned application artwork cache, opened only by background workers.</summary>
    public ApplicationThumbnailCache ThumbnailCache { get; } = new("AweMultitool");

    /// <summary>Creates one persistent Explore workspace and the native application navigation.</summary>
    /// <summary>The display language owned by this window.</summary>
    public DisplayLanguage DisplayLanguage { get; } = new(AweMultitool.Core.Localization.AppStrings.Create);
    /// <summary>The common binding owner for this window's retained controls.</summary>
    public LocalizationController Localization { get; }

    public MainWindow()
    {
        Instance = this;
        Localization = new LocalizationController(DisplayLanguage);
        InitializeComponent();
        _folderWorkflows = new FolderWorkflowContext(Workspace,
            new Slfx77.Multitool.WinUI.Workflows.WindowWorkflowServices(this, Localization,
                SetStatus, SetStatusResource, ReportWorkflowFailure), () => _closed);
        BindFolderWorkflows();
        TexturesTabContent.ConfigureThumbnailCache(ThumbnailCache);
        ApplicationFrame.BindLocalization(Localization);
        AppNavigation.SelectionChanged += OnNavigationSelectionChanged;
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext((FrameworkElement)Content, Localization);
        Title = _strings.GetString("Application.Title");
        ApplicationFrame.Title = Title;

        _windowChrome = new Slfx77.Multitool.WinUI.Shell.WindowChrome(this, ApplicationFrame);

        SizeAndCenter();
        BuildShell(CultureInfo.CurrentUICulture);
        var workflowPath = Path.Combine(Path.GetDirectoryName(SettingsLocation.ForApplication("AweMultitool"))!, "workflow.json");
        ArchiveTabContent.Bind(Workspace, Localization,
            new BrowserViewSettings(new WorkflowSettingsStore(workflowPath), "Archive"), ThumbnailCache);
        DisplayLanguage.Changed += OnDisplayLanguageChanged;
        RefreshDisplayLanguage();

        _lifetime = new Slfx77.Multitool.WinUI.Shell.WindowLifetime(this, ApplicationFrame,
            DisposeCoreAsync, static exception => System.Diagnostics.Trace.TraceError("Window cleanup failed: {0}", exception),
            () => ModelsTabContent.NativeResourcesRetired && _nativeGraphics is null);
        WindowRoot.Loaded += OnLoaded;
    }

    /// <summary>The live window, so tabs can post status without threading a reference through.</summary>
    public static MainWindow? Instance { get; private set; }

    /// <summary>Supplies borrowed window context without starting scans before each retained pane's Loaded setup.</summary>
    private void BindFolderWorkflows()
    {
        ScriptsTabContent.BindWorkflow(_folderWorkflows);
        LevelsTabContent.BindWorkflow(_folderWorkflows);
        ScenesTabContent.BindWorkflow(_folderWorkflows);
        Gen4TabContent.BindWorkflow(_folderWorkflows);
        ModelsTabContent.BindWorkflow(_folderWorkflows);
        TexturesTabContent.BindWorkflow(_folderWorkflows);
        AudioTabContent.BindWorkflow(_folderWorkflows);
    }

    /// <summary>Reports a workflow failure to this window's console and live localized status.</summary>
    /// <param name="workflow">The existing application diagnostic label.</param>
    /// <param name="exception">The original operation failure.</param>
    /// <exception cref="ArgumentNullException">The failure is null.</exception>
    private void ReportWorkflowFailure(string workflow, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Console.WriteLine($"[AweMultitool] {workflow}: {exception}");
        SetStatusResource("Status.TabChrome.1", exception.Message);
    }

    /// <summary>Updates the shared status line on the window's dispatcher.</summary>
    /// <param name="text">The current operation or preview status.</param>
    public void SetStatus(string text)
    {
        if (_closed) return;
        if (DispatcherQueue.HasThreadAccess)
        {
            UiText.SetValue(StatusText, TextBlock.TextProperty, text);
        }
        else
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_closed) UiText.SetValue(StatusText, TextBlock.TextProperty, text);
            });
        }
    }

    /// <summary>Retains an operation message and arguments so its visible status follows language changes.</summary>
    public void SetStatusResource(string key, params object?[] arguments)
    {
        if (_closed) return;
        if (DispatcherQueue.HasThreadAccess) UiText.Bind(StatusText, TextBlock.TextProperty, key, arguments);
        else
        {
            var snapshot = (object?[])arguments.Clone();
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_closed) UiText.Bind(StatusText, TextBlock.TextProperty, key, snapshot);
            });
        }
    }

    /// <summary>Centers the initial window within the current display's work area.</summary>
    private void SizeAndCenter()
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        var width = Math.Min(LogicalWidth, area.WorkArea.Width - 40);
        var height = Math.Min(LogicalHeight, area.WorkArea.Height - 40);

        AppWindow.MoveAndResize(new RectInt32(
            area.WorkArea.X + ((area.WorkArea.Width - width) / 2),
            area.WorkArea.Y + ((area.WorkArea.Height - height) / 2),
            width,
            height));
    }

    /// <summary>Applies preferences and opens a startup source after the shell is loaded.</summary>
    private async void OnLoaded(object sender, RoutedEventArgs args)
    {
        WindowRoot.Loaded -= OnLoaded;
        try
        {
            if (_sharedSettings is not null) await _sharedSettings.InitializeAsync();
            if (_closed) return;
            RefreshDisplayLanguage();
            Workspace.Changed += OnSourceChanged;
            try { InitializeNativePreview(App.ViewerParity); }
            catch (Exception exception) when (App.ViewerParity is null)
            {
                // Partial configuration remains owned by the mounted view and window until ordered cleanup.
                // The existing browser remains available when ordinary native configuration fails.
                ReportStartupFailure(exception);
            }
            if (App.ViewerParity is { } parity)
            {
                await Workspace.OpenFolderAsync(Path.GetDirectoryName(parity.SourcePath)!);
                if (_closed) return;
                _selectedPanes["assets"] = "Models";
                _shell!.SelectedView = "assets";
                SelectView("assets");
                SynchronizeExploreNavigation();
                await ModelsTabContent.OpenParitySourceAsync(parity.SourcePath);
            }
            else if (App.StartupSource is { } source) await Workspace.OpenSourceAsync(source);
        }
        catch (OperationCanceledException ex) when (App.ViewerParity is not null &&
            (_closed || ex.CancellationToken.IsCancellationRequested))
        {
            // Closing or replacing the initial source is an interactive cancellation, not a failed fixture.
        }
        catch (Exception ex)
        {
            if (App.ViewerParity is null)
            {
                ReportWorkflowFailure(nameof(MainWindow), ex);
                return;
            }

            App.ViewerParityStartupFailed = true;
            try
            {
                ReportStartupFailure(ex);
            }
            finally
            {
                // Preserve mounted retirement even if reporting the startup failure also fails.
                // A retained native prerequisite still defers closure through the existing predicate.
                await _lifetime.CloseAsync();
            }
        }
    }

    /// <summary>Attempts independent startup diagnostics without letting their secondary failures escape the loaded event.</summary>
    /// <param name="failure">The caught startup failure; explicit parity startup has already recorded its nonzero outcome.</param>
    /// <remarks>Only reporting exceptions are contained. Resource retirement remains in the caller's ordered close path.</remarks>
    private void ReportStartupFailure(Exception failure)
    {
        try { _parityTrace?.Record("startup-failure", new { failure = failure.ToString() }); }
        catch (Exception reportingFailure) { _parityStartupReportingFailures.Add(reportingFailure); }

        try { ReportWorkflowFailure(nameof(MainWindow), failure); }
        catch (Exception reportingFailure) { _parityStartupReportingFailures.Add(reportingFailure); }

        if (_parityStartupReportingFailures.Count == 0) return;
        try
        {
            Console.Error.WriteLine(new AggregateException("Native developer-route startup and diagnostic reporting failed.",
                _parityStartupReportingFailures.Prepend(failure)));
        }
        catch (Exception reportingFailure)
        {
            // Keep failures on the window when even the independent console sink is unavailable.
            _parityStartupReportingFailures.Add(reportingFailure);
        }
    }

    /// <summary>Configures admitted native Models previews and registers partial owners before any startup failure.</summary>
    /// <param name="parity">Optional developer-route source and fresh report path; ordinary launches create no trace.</param>
    /// <remarks>Device creation remains lazy. Both routes retire graphics only after the mounted Models view releases its owners.</remarks>
    private void InitializeNativePreview(Core.CommandLine.ViewerParityOptions? parity = null)
    {
        if (parity is not null)
        {
            _parityTrace = new Core.Diagnostics.ViewerParityTrace(parity.ReportPath);
            _parityTrace.Record("route-opened", new
            {
                schema = "awt-viewer-parity-v1", parity.SourcePath,
                sharedCommit = Core.Diagnostics.ViewerParityTrace.ReadSourceCommit(
                    typeof(Slfx77.Multitool.WinUI.Direct3D12.Direct3D12Graphics).Assembly),
                admissionProfile = Core.Formats.Mesh.Conversion.AseNativePreviewAdmission.Profile,
                nativeRendering = "interactive-candidate", visualParity = "not-assessed",
                nativeReadback = "not-integrated", captureBackend = "existing-WebView2-command-preserved"
            });
        }
        _nativeGraphics = new Slfx77.Multitool.WinUI.Direct3D12.Direct3D12Graphics();
        ModelsTabContent.EnableNativePreview(_nativeGraphics, _parityTrace);
    }

    /// <summary>Mounts shared Explore destinations once in native left navigation and retains every preview control.</summary>
    /// <param name="culture">The shared navigation catalog's display culture.</param>
    private void BuildShell(CultureInfo culture)
    {
        ShellHost.Children.Remove(PersistentWorkspace);
        var sharedStrings = SharedStrings.Create(culture);
        _shell = new ExploreShell(sharedStrings) { WorkspaceContent = PersistentWorkspace };
        ExploreNavigationItem.Content = sharedStrings.GetString("Explore.Title");
        foreach (var item in _shell.NavigationItems) ExploreNavigationItem.MenuItems.Add(item);
        AddPaneNavigation("maps", "Levels", "Levels");
        AddPaneNavigation("maps", "Scenes", "Scenes");
        AddPaneNavigation("maps", "Grids", "Gen4");
        AddPaneNavigation("assets", "Models", "Models");
        AddPaneNavigation("assets", "Textures", "Textures");
        AddPaneNavigation("assets", "Audio", "Audio");
        _sourceToolbar = new SourceToolbar { Margin = new Thickness(12, 0, 12, 0) };
        _sourceToolbar.SetLocalization(Localization, "Source.Empty");
        _sourceToolbar.AddCommand("Source.OpenFolder", "Explore.OpenFolder", new SymbolIcon(Symbol.OpenFile), OpenFolder_Click);
        _sourceToolbar.AddCommand("Source.OpenArchive", "Explore.OpenArchive", new SymbolIcon(Symbol.Library), OpenArchive_Click);
        _refreshButton = _sourceToolbar.AddCommand("Source.Refresh", "Explore.Refresh", new SymbolIcon(Symbol.Refresh), Refresh_Click);
        _refreshButton.IsEnabled = false;
        _shell.SourceHeader = _sourceToolbar;
        _shell.SelectedViewChanged += OnExploreViewChanged;
        ShellHost.Children.Add(_shell);
        SettingsHost.Content = BuildSettingsPanel();
        SelectView("data");
        SynchronizeExploreNavigation();
    }

    /// <summary>Adds one persistent domain view beneath its shared Explore destination.</summary>
    /// <param name="view">The shared parent identifier.</param>
    /// <param name="label">The application's localized domain label suffix.</param>
    /// <param name="pane">The existing native pane identity.</param>
    private void AddPaneNavigation(string view, string label, string pane)
    {
        var parent = _shell!.NavigationItems.Single(item => item.Tag is string tag && tag == view);
        var item = new NavigationViewItem();
        UiText.Bind(item, ContentControl.ContentProperty, "View." + label);
        AutomationProperties.SetAutomationId(item, "Explore." + view + "." + pane);
        parent.MenuItems.Add(item);
        _paneItems.Add(item, (view, pane));
    }

    /// <summary>Routes native selection to existing Explore panes or application settings.</summary>
    /// <param name="sender">The application-owned navigation control.</param>
    /// <param name="args">The newly selected destination.</param>
    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_shell is null || _synchronizingNavigation) return;
        if (ReferenceEquals(args.SelectedItem, ApplicationFrame.SettingsNavigationItem))
        {
            SetViewerPresentation(null);
            ShellHost.Visibility = Visibility.Collapsed;
            SettingsHost.Visibility = Visibility.Visible;
            return;
        }

        if (ReferenceEquals(args.SelectedItem, ExploreNavigationItem))
        {
            ShowExplore();
            SynchronizeExploreNavigation();
        }
        else if (args.SelectedItem is NavigationViewItem item && _paneItems.TryGetValue(item, out var pane))
        {
            if (item.Visibility != Visibility.Visible) return;
            ShowExplore();
            _selectedPanes[pane.View] = pane.Pane;
            _shell.SelectedView = pane.View;
            SelectView(pane.View);
        }
        else if (_shell.TrySelectView(args.SelectedItem))
        {
            ShowExplore();
            _shell.SelectedNavigationItem.IsExpanded = true;
            SelectView(_shell.SelectedView);
        }
    }

    /// <summary>Returns to the persistent Explore content without replacing its source or previews.</summary>
    private void ShowExplore()
    {
        SettingsHost.Visibility = Visibility.Collapsed;
        ShellHost.Visibility = Visibility.Visible;
        SetViewerPresentation(Workspace.Archive is null ? _selectedPanes[_shell!.SelectedView] : null);
    }

    /// <summary>Updates native pane visibility and synchronizes selection only while Explore is active.</summary>
    /// <param name="sender">The persistent shared shell.</param>
    /// <param name="view">The newly selected shared destination.</param>
    private void OnExploreViewChanged(object? sender, string view)
    {
        SelectView(view);
        SynchronizeExploreNavigation();
    }

    /// <summary>Keeps a valid domain selection and avoids redirecting background updates away from settings.</summary>
    private void SynchronizeExploreNavigation()
    {
        if (_shell is null || ShellHost.Visibility != Visibility.Visible) return;
        if (ReferenceEquals(AppNavigation.SelectedItem, _shell.SelectedNavigationItem)) return;
        if (AppNavigation.SelectedItem is NavigationViewItem { Visibility: Visibility.Visible } selected
            && _paneItems.TryGetValue(selected, out var pane) && pane.View == _shell.SelectedView) return;
        _synchronizingNavigation = true;
        try { AppNavigation.SelectedItem = _shell.SelectedNavigationItem; }
        finally { _synchronizingNavigation = false; }
    }

    /// <summary>Mounts the common preference view without replacing the Explore workspace.</summary>
    /// <returns>The shared settings control.</returns>
    private ThemeLanguageSettings BuildSettingsPanel()
        => _sharedSettings = new ThemeLanguageSettings(Localization, "AweMultitool", WindowRoot);

    /// <summary>Refreshes labels only; existing navigation, sources and previews remain mounted.</summary>
    private void OnDisplayLanguageChanged(object? sender, EventArgs args) => RefreshDisplayLanguage();

    /// <summary>Updates application and shared navigation labels from the same captured display selection.</summary>
    private void RefreshDisplayLanguage()
    {
        Title = _strings.GetString("Application.Title");
        ApplicationFrame.Title = Title;
        var shared = SharedStrings.Create(DisplayLanguage.Culture, DisplayLanguage.IsPseudoLocalized);
        _shell?.RefreshLocalization(shared);
        ExploreNavigationItem.Content = shared.GetString("Explore.Title");

    }

    /// <summary>Publishes the user's selected folder into the window-owned source session.</summary>
    private async void OpenFolder_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            var folder = await _folderWorkflows.Window.PickFolderAsync();
            if (folder is not null && !_closed) await Workspace.OpenFolderAsync(folder, refresh: true);
        }
        catch (Exception ex) { SetStatusResource("Source.Error", ex.Message); }
    }

    /// <summary>Opens the first supported archive family through the window-owned file picker.</summary>
    private async void OpenArchive_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            var file = await _folderWorkflows.Window.PickFileAsync([".hdr", ".cab"]);
            if (file is not null && !_closed) await Workspace.OpenSourceAsync(file, refresh: true);
        }
        catch (Exception ex) { SetStatusResource("Source.Error", ex.Message); }
    }

    /// <summary>Refreshes the current source without replacing navigation or preview control instances.</summary>
    private async void Refresh_Click(object sender, RoutedEventArgs args)
    {
        try { if (Workspace.SourcePath is { } source) await Workspace.OpenSourceAsync(source, refresh: true); }
        catch (Exception ex) { SetStatusResource("Source.Error", ex.Message); }
    }

    /// <summary>Refreshes source-dependent capabilities without moving selection away from another workflow.</summary>
    private void OnSourceChanged(object? sender, EventArgs args)
    {
        if (_sourceToolbar is not null) _sourceToolbar.SourcePath = Workspace.SourcePath ?? "";
        if (_refreshButton is not null) _refreshButton.IsEnabled = Workspace.SourcePath is not null;
        AudioTabContent.StopPlayback();
        foreach (var item in _paneItems.Keys)
            item.Visibility = Workspace.Archive is null ? Visibility.Visible : Visibility.Collapsed;
        _shell?.SetViewAvailable("maps", Workspace.Archive is null);
        SelectView(_shell?.SelectedView ?? "data");
        SynchronizeExploreNavigation();
    }

    /// <summary>Retains persistent panes while limiting both 3D viewers to the visible Explore workflow.</summary>
    /// <param name="view">Implemented Explore view whose saved domain pane should be displayed.</param>
    private void SelectView(string view)
    {
        SetViewerPresentation(ShellHost.Visibility == Visibility.Visible && Workspace.Archive is null
            ? _selectedPanes[view] : null);
        LevelsTabContent.Visibility = Visibility.Collapsed;
        ScenesTabContent.Visibility = Visibility.Collapsed;
        Gen4TabContent.Visibility = Visibility.Collapsed;
        ModelsTabContent.Visibility = Visibility.Collapsed;
        TexturesTabContent.Visibility = Visibility.Collapsed;
        AudioTabContent.Visibility = Visibility.Collapsed;
        ScriptsTabContent.Visibility = Visibility.Collapsed;
        ArchiveTabContent.Visibility = Workspace.Archive is null ? Visibility.Collapsed : Visibility.Visible;
        if (Workspace.Archive is not null)
        {
            ArchiveTabContent.ShowView(view);
            return;
        }
        var tag = _selectedPanes[view];

        switch (tag)
        {
            case "Scenes":
                ScenesTabContent.Visibility = Visibility.Visible;
                break;
            case "Gen4":
                Gen4TabContent.Visibility = Visibility.Visible;
                break;
            case "Models":
                ModelsTabContent.Visibility = Visibility.Visible;
                break;
            case "Textures":
                TexturesTabContent.Visibility = Visibility.Visible;
                break;
            case "Audio":
                AudioTabContent.Visibility = Visibility.Visible;
                break;
            case "Scripts":
                ScriptsTabContent.Visibility = Visibility.Visible;
                break;
            default:
                LevelsTabContent.Visibility = Visibility.Visible;
                break;
        }
    }

    /// <summary>Updates both retained 3D panes from the window's actual visible destination.</summary>
    /// <param name="pane">Visible pane identifier, or null while settings or an archive hides both viewers.</param>
    /// <remarks>Models owns its pending activity tasks. The window retains level activity until the level control can be disposed.</remarks>
    private void SetViewerPresentation(string? pane)
    {
        if (_closed) return;
        ModelsTabContent.SetPresentationActive(pane == "Models");
        var active = pane == "Levels";
        if (_levelPresentationActive == active) return;
        _levelPresentationActive = active;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _levelPresentationTasks.Add(completion.Task);
        _ = CompleteLevelPresentationAsync(active, completion);
    }

    /// <summary>Observes the level activity bridge after publishing its lifetime, preserving failures for ordered shutdown.</summary>
    /// <param name="active">Captured activity command; the control records it before its first await.</param>
    /// <param name="completion">Already tracked completion, shared with the window's shutdown drain.</param>
    /// <returns>Completion after observing the native scripting bridge and removing the pending task.</returns>
    private async Task CompleteLevelPresentationAsync(bool active, TaskCompletionSource completion)
    {
        try { await LevelsTabContent.SetPresentationActiveAsync(active); }
        catch (Exception exception) { _levelPresentationFailures.Add(exception); }
        finally
        {
            _levelPresentationTasks.Remove(completion.Task);
            completion.TrySetResult();
        }
    }

    /// <summary>Cancels the window source and releases preview controls and pending settings writes.</summary>
    public ValueTask DisposeAsync() => _lifetime.DisposeAsync();

    /// <summary>Stops presentation, drains activity bridges and releases each preview after detaching source and navigation callbacks.</summary>
    /// <returns>Completion of ordered owner retirement; collected cleanup failures are reported together.</returns>
    private async Task DisposeCoreAsync()
    {
        List<Exception> failures = [];
        try { SetViewerPresentation(null); }
        catch (Exception exception) { failures.Add(exception); }
        _closed = true;
        DisplayLanguage.Changed -= OnDisplayLanguageChanged;
        if (_shell is not null) _shell.SelectedViewChanged -= OnExploreViewChanged;
        AppNavigation.SelectionChanged -= OnNavigationSelectionChanged;
        Workspace.Changed -= OnSourceChanged;
        await Task.WhenAll(_levelPresentationTasks.ToArray());
        failures.AddRange(_levelPresentationFailures);
        await ReleaseAsync(ArchiveTabContent, failures);
        await ReleaseAsync(AudioTabContent, failures);
        Release(LevelsTabContent, failures);
        Release(ScenesTabContent, failures);
        Release(Gen4TabContent, failures);
        await ReleaseAsync(ModelsTabContent, failures);
        if (ModelsTabContent.NativeResourcesRetired)
        {
            try
            {
                _nativeGraphics?.Dispose();
                _nativeGraphics = null;
                _parityTrace?.Record("native-graphics-released", new { remainingLeases = 0 });
            }
            catch (Exception exception) { failures.Add(exception); }
        }
        await ReleaseAsync(TexturesTabContent, failures);
        await ReleaseAsync(ScriptsTabContent, failures);
        await ReleaseAsync(Workspace, failures);
        await ReleaseAsync(_sharedSettings, failures);
        Release(_windowChrome, failures);
        Release(Localization, failures);
        Instance = null;
        _parityTrace?.Record("window-owners-released", new { failures = failures.Select(static exception => exception.ToString()).ToArray() });
        await ReleaseAsync(_parityTrace, failures);
        if (failures.Count > 0) throw new AggregateException("Window resource cleanup failed.", failures);
    }

    /// <summary>Attempts a synchronous owner even when another owner has already failed.</summary>
    /// <param name="resource">An existing window-owned resource, or null when never created.</param>
    /// <param name="failures">Receives cleanup failures without interrupting the remaining owners.</param>
    private static void Release(IDisposable? resource, List<Exception> failures)
    {
        try { resource?.Dispose(); }
        catch (Exception ex) { failures.Add(ex); }
    }

    /// <summary>Drains an asynchronous owner before continuing with dependent source retirement.</summary>
    /// <param name="resource">An existing window-owned resource, or null when never created.</param>
    /// <param name="failures">Receives cleanup failures without interrupting the remaining owners.</param>
    /// <returns>Completion of this resource's cleanup attempt, with failures retained for the final report.</returns>
    private static async ValueTask ReleaseAsync(IAsyncDisposable? resource, List<Exception> failures)
    {
        try { if (resource is not null) await resource.DisposeAsync(); }
        catch (Exception ex) { failures.Add(ex); }
    }
}
