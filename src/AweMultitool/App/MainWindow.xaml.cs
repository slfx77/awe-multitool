using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Dialogs;
using Slfx77.Multitool.WinUI.Styles;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Media.Playback;
using Slfx77.Multitool.WinUI.Localization;
using Slfx77.Multitool.WinUI.Layout;
using Slfx77.Multitool.WinUI.Settings;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using UiLocalization = Slfx77.Multitool.WinUI.Localization.Localization;
using Windows.Graphics;
using System.Globalization;
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Caching;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Settings;
using Slfx77.Multitool.WinUI.Controls;
using Slfx77.Multitool.Core.Workflows;
using Slfx77.Multitool.WinUI.Workflows;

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
    private static readonly string[] ArchiveHiddenViews = ["maps"];
    private static readonly string[] FolderTools = ["Models.Tools", "Textures.Tools", "Audio.Tools"];
    private static readonly string[] StatusPaneIds = ["Data", "Levels", "Scenes", "Gen4", "WorldCatalog", "Models", "Textures", "Audio", "Archive", "Recovery", "GameSetup"];
    private SettingsView? _sharedSettings;
    private DisplayLanguage _strings => DisplayLanguage;
    private ExploreShell? _shell;
    private Slfx77.Multitool.WinUI.Workspaces.SourceBar? _sourceBar;
    private Button? _refreshButton;
    private Button? _returnToBrowser;
    private readonly UnusedContentPage _unusedContent;
    private NavigationViewItem? _gameSetupNavigationItem;
    private bool _synchronizingNavigation;
    private DialogFrame? _keyboardShortcutsDialog;
    private bool _closed;
    private readonly Slfx77.Multitool.WinUI.Shell.WindowLifetime _lifetime;
    private readonly WindowWorkflowContext _workflows;
    private readonly DataCatalogSession _dataCatalog = new();
    private readonly DataWorkspace _dataWorkspace;
    private readonly DecodedMediaProviderChain _mediaDecoders;
    private readonly WorkflowStatusController _workflowStatus;
    private readonly AweWorldCatalogPane? _worldCatalog;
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

    /// <summary>The display language owned by this window.</summary>
    public DisplayLanguage DisplayLanguage { get; } = new(AweMultitool.Core.Localization.AppStrings.Create);
    /// <summary>The common binding owner for this window's retained controls.</summary>
    public LocalizationController Localization { get; }

    /// <summary>Creates persistent panes and binds them to this window's existing source and presentation owners.</summary>
    public MainWindow() : this([])
    {
    }

    /// <summary>Registers application media decoders after Shared's optional FFmpeg fallback for every retained pane.</summary>
    /// <param name="applicationMediaDecoders">Reusable providers in application priority order. Providers must support
    /// concurrent opens for previews, thumbnails and analysis, returning independently owned decoders for each call.</param>
    /// <remarks>Construction snapshots registration without discovering or launching codecs. Consumers still try Windows
    /// first. This window owns the immutable chain, while media sessions own returned decoders and their input lifetimes.</remarks>
    /// <exception cref="ArgumentNullException">The provider sequence is null.</exception>
    /// <exception cref="ArgumentException">A provider is null or has a blank or duplicate identifier, including "ffmpeg".</exception>
    internal MainWindow(IEnumerable<IMediaDecoderProvider> applicationMediaDecoders)
    {
        ArgumentNullException.ThrowIfNull(applicationMediaDecoders);
        _mediaDecoders = new DecodedMediaProviderChain(applicationMediaDecoders.Prepend(new FfmpegDecoderProvider()));
        Localization = new LocalizationController(DisplayLanguage);
        InitializeComponent();
        _workflowStatus = new WorkflowStatusController(StatusPaneIds, DispatchStatus, PresentStatus, () => _closed);
        _workflows = new WindowWorkflowContext(Workspace,
            new Slfx77.Multitool.WinUI.Workflows.WindowWorkflowServices(this, Localization,
                SetStatus, SetStatusResource, ReportWorkflowFailure), () => _closed, _mediaDecoders);
        PersistentWorkspace.Children.Remove(ScriptsTabContent);
        PersistentWorkspace.Children.Remove(RecoveryTabContent);
        _unusedContent = new UnusedContentPage(RecoveryTabContent);
        _dataWorkspace = new DataWorkspace(CreateWorkflowContext("Data"), ScriptsTabContent, _unusedContent, _dataCatalog, ThumbnailCache);
        PersistentWorkspace.Children.Add(_dataWorkspace.View);
        BindFolderWorkflows();
        RecoveryTabContent.ConfigureThumbnailCache(ThumbnailCache);
        RecoveryTabContent.Bind(CreateWorkflowContext("Data"));
        GameSetupTabContent.Bind(CreateWorkflowContext("GameSetup"));
        TexturesTabContent.ConfigureThumbnailCache(ThumbnailCache);
        ModelsTabContent.ConfigureThumbnailCache(ThumbnailCache);
        AudioTabContent.ConfigureThumbnailCache(ThumbnailCache);
        ApplicationFrame.BindLocalization(Localization);
        // Back and Forward for the Records page stand in the title bar, as in BMT.
        ApplicationFrame.ShowRecordHistory();
        AppNavigation.SelectionChanged += OnNavigationSelectionChanged;
        UiLocalization.SetContext(WindowRoot, Localization);
        UiLocalization.Bind(KeyboardShortcutsButton, AutomationProperties.NameProperty, "KeyboardShortcuts.Title");
        UiLocalization.Bind(KeyboardShortcutsButton, ToolTipService.ToolTipProperty, "KeyboardShortcuts.Hint");
        Title = _strings.GetString("Application.Title");
        ApplicationFrame.Title = Title;

        _windowChrome = new Slfx77.Multitool.WinUI.Shell.WindowChrome(this, ApplicationFrame);
        _windowChrome.SetCaptionShortcut(KeyboardShortcutsButton);

        SizeAndCenter();
        if (App.ViewerParity is null)
        {
            _worldCatalog = new AweWorldCatalogPane(CreateWorkflowContext("WorldCatalog"));
            PersistentWorkspace.Children.Add(_worldCatalog.View);
        }
        BuildShell(CultureInfo.CurrentUICulture);
        var workflowPath = Path.Combine(Path.GetDirectoryName(SettingsLocation.ForApplication("AweMultitool"))!, "workflow.json");
        ArchiveTabContent.Bind(CreateWorkflowContext("Archive"),
            new BrowserViewSettings(new WorkflowSettingsStore(workflowPath), "Archive"), ThumbnailCache, _unusedContent);
        DisplayLanguage.Changed += OnDisplayLanguageChanged;
        RefreshDisplayLanguage();

        _lifetime = new Slfx77.Multitool.WinUI.Shell.WindowLifetime(this, ApplicationFrame,
            DisposeCoreAsync, static exception => System.Diagnostics.Trace.TraceError("Window cleanup failed: {0}", exception),
            () => ModelsTabContent.NativeResourcesRetired && LevelsTabContent.NativeResourcesRetired &&
                ArchiveTabContent.NativeResourcesRetired && RecoveryTabContent.NativeResourcesRetired &&
                _nativeGraphics is null && SourceOwnersRetired, RetrySourceCleanupAsync);
        WindowRoot.Loaded += OnLoaded;
    }

    /// <summary>Supplies borrowed window context without starting scans before each retained pane's Loaded setup.</summary>
    private void BindFolderWorkflows()
    {
        ScriptsTabContent.BindWorkflow(CreateWorkflowContext("Data"), _dataCatalog);
        LevelsTabContent.BindWorkflow(CreateWorkflowContext("Levels"));
        ScenesTabContent.BindWorkflow(CreateWorkflowContext("Scenes"));
        Gen4TabContent.BindWorkflow(CreateWorkflowContext("Gen4"));
        ModelsTabContent.BindWorkflow(CreateWorkflowContext("Models"));
        TexturesTabContent.BindWorkflow(CreateWorkflowContext("Textures"));
        AudioTabContent.BindWorkflow(CreateWorkflowContext("Audio"));
    }

    /// <summary>Scopes presentation to one registered pane while borrowing the existing window and source owners.</summary>
    /// <param name="paneId">The stable identity registered with the window's pane-status controller.</param>
    /// <returns>A context whose asynchronous work can capture narrower source or request authority.</returns>
    private WindowWorkflowContext CreateWorkflowContext(string paneId) => new(Workspace,
        CreateStatusServices(paneId, () => !_closed), () => _closed, _mediaDecoders,
        isCurrent => CreateStatusServices(paneId, isCurrent));

    /// <summary>Separates diagnostic logging from the pane's retained, authority-checked footer message.</summary>
    /// <param name="paneId">The registered pane that owns the message.</param>
    /// <param name="isCurrent">Captured source or request validity, rechecked by the shared controller.</param>
    /// <returns>Borrowed pickers and localization with scoped status and diagnostic-only failure forwarding.</returns>
    private ScopedWindowWorkflowServices CreateStatusServices(string paneId, Func<bool> isCurrent) =>
        new ScopedWindowWorkflowServices(_workflows.Window, _workflowStatus.CreateReporter(paneId, isCurrent),
            LogWorkflowFailure, static exception => WorkflowStatusMessage.Resource("Status.TabChrome.1", exception.Message));

    /// <summary>Reports every observed workflow failure without granting it authority over another pane's footer.</summary>
    /// <param name="workflow">The existing diagnostic identifier.</param>
    /// <param name="exception">The original failure.</param>
    private static void LogWorkflowFailure(string workflow, Exception exception) =>
        Console.WriteLine($"[AweMultitool] {workflow}: {exception}");

    /// <summary>Reports a workflow failure to this window's console and live localized status.</summary>
    /// <param name="workflow">The existing application diagnostic label.</param>
    /// <param name="exception">The original operation failure.</param>
    /// <exception cref="ArgumentNullException">The failure is null.</exception>
    private void ReportWorkflowFailure(string workflow, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        LogWorkflowFailure(workflow, exception);
        SetStatusResource("Status.TabChrome.1", exception.Message);
    }

    /// <summary>Publishes an explicit window command message without attributing it to a pane.</summary>
    /// <param name="text">The untranslated command status.</param>
    public void SetStatus(string text) => _workflowStatus.SetWindowMessage(WorkflowStatusMessage.Raw(text));

    /// <summary>Retains an explicit window command's resource key and original values for live localization.</summary>
    /// <param name="key">The invariant application resource key.</param>
    /// <param name="arguments">Values copied into the shared retained message.</param>
    public void SetStatusResource(string key, params object?[] arguments) =>
        _workflowStatus.SetWindowMessage(WorkflowStatusMessage.Resource(key, arguments));

    /// <summary>Serializes shared status mutation with source publication and native navigation on this window.</summary>
    /// <param name="action">A publication action that rechecks its captured authority before display.</param>
    private void DispatchStatus(Action action)
    {
        if (_closed) return;
        if (DispatcherQueue.HasThreadAccess) action();
        else DispatcherQueue.TryEnqueue(() => { if (!_closed) action(); });
    }

    /// <summary>Renders the shared controller's current message without selecting, reloading or recreating a pane.</summary>
    /// <param name="message">The active valid message, or null when the active pane has no status.</param>
    private void PresentStatus(WorkflowStatusMessage? message)
    {
        if (_closed) return;
        if (message?.ResourceKey is { } key) UiText.Bind(StatusText, TextBlock.TextProperty, key, message.Arguments.ToArray());
        else UiText.SetValue(StatusText, TextBlock.TextProperty, message?.Text ?? string.Empty);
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
                if (Path.GetExtension(parity.SourcePath).Equals(".ase", StringComparison.OrdinalIgnoreCase) ||
                    Path.GetExtension(parity.SourcePath).Equals(".omt", StringComparison.OrdinalIgnoreCase))
                    await Workspace.OpenFolderAsync(Path.GetDirectoryName(parity.SourcePath)!);
                if (_closed) return;
                _shell!.SelectRoute(parity.LevelOptions is null ? "Models.Tools" : "Levels");
                SynchronizeExploreNavigation();
                if (parity.LevelOptions is { } levelOptions)
                    await LevelsTabContent.OpenParitySourceAsync(parity.SourcePath, levelOptions, parity.ShapeId, parity.ScenarioName);
                else
                    await ModelsTabContent.OpenParitySourceAsync(parity.SourcePath, parity.AnimateOwnAnimation, parity.AnimationPath, parity.ShapeId);
            }
            else if (App.StartupSource is { } source) await Workspace.OpenSourceAsync(source);
            if (App.Picture is { } picture) await TakePictureAsync(picture);
            if (Diagnostics.AudioWaveformProbe.IsEnabled) await RunAudioWaveformProbeAsync();
            else if (Diagnostics.ArchiveMediaProbe.IsEnabled) await RunArchiveMediaProbeAsync();
        }
        catch (OperationCanceledException ex) when (App.ViewerParity is not null &&
            (_closed || ex.CancellationToken.IsCancellationRequested))
        {
            // Closing or replacing the initial source is an interactive cancellation, not a failed fixture.
        }
        catch (Exception ex)
        {
            if (Diagnostics.ArchiveMediaProbe.IsEnabled)
            {
                await RunArchiveMediaProbeAsync(ex);
                return;
            }
            if (Diagnostics.AudioWaveformProbe.IsEnabled)
            {
                await RunAudioWaveformProbeAsync(ex);
                return;
            }
            if (App.ViewerParity is null)
            {
                ReportWorkflowFailure(nameof(MainWindow), ex);
                if (App.Picture is { } failed)
                {
                    // A picture run has nobody to close its hidden window, so a source or page that fails ends it.
                    App.PictureFailed = true;
                    Console.WriteLine($"[AweMultitool] No picture of {failed.Page}: {ex.Message}");
                    await _lifetime.CloseAsync();
                }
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

    /// <summary>Runs the explicitly requested waveform consumer check through retained panes and the normal window lifetime.</summary>
    /// <param name="startupFailure">An existing startup failure to preserve in the same receipt and cleanup path.</param>
    /// <returns>Completion of consumer evidence, ordered owner retirement and the native close request.</returns>
    private Task RunAudioWaveformProbeAsync(Exception? startupFailure = null) => Diagnostics.AudioWaveformProbe.RunAsync(
        this, AudioTabContent, route =>
        {
            _shell!.SelectRoute(route + ".Tools");
            ShowExplore();
            SynchronizeExploreNavigation();
        }, () => _lifetime.CloseAsync(), startupFailure);

    /// <summary>Runs explicit archive-thumbnail evidence through the mounted Assets destination and normal window lifetime.</summary>
    /// <param name="startupFailure">An earlier startup failure retained in the same receipt and cleanup path.</param>
    /// <returns>Completion of the bounded consumer check and coordinated native closure.</returns>
    private Task RunArchiveMediaProbeAsync(Exception? startupFailure = null) => Diagnostics.ArchiveMediaProbe.RunAsync(
        this, ArchiveTabContent, () =>
        {
            _shell!.SelectedView = "assets";
            ShowExplore();
            SynchronizeExploreNavigation();
        }, () => _lifetime.CloseAsync(), startupFailure);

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
                schema = "awt-viewer-parity-v1",
                parity.SourcePath,
                sharedCommit = Core.Diagnostics.ViewerParityTrace.ReadSourceCommit(
                    typeof(Slfx77.Multitool.WinUI.Direct3D12.Direct3D12Graphics).Assembly),
                admissionProfile = Core.Formats.Mesh.Conversion.NativeModelPreviewAdmission.Profile,
                nativeRendering = "interactive-candidate",
                visualParity = "not-assessed",
                nativeReadback = "not-integrated",
                captureBackend = "existing-WebView2-command-preserved"
            });
        }
        _nativeGraphics = new Slfx77.Multitool.WinUI.Direct3D12.Direct3D12Graphics();
        ModelsTabContent.EnableNativePreview(_nativeGraphics, parity?.LevelOptions is null ? _parityTrace : null);
        LevelsTabContent.EnableNativePreview(_nativeGraphics, parity?.LevelOptions is not null ? _parityTrace : null);
        _worldCatalog?.SetGraphics(_nativeGraphics);
        ArchiveTabContent.EnableNativePreview(_nativeGraphics);
        RecoveryTabContent.EnableNativePreview(_nativeGraphics);
        _dataWorkspace.EnableNativePreview(_nativeGraphics);
    }

    /// <summary>Mounts shared Explore destinations once in native left navigation and retains every preview control.</summary>
    /// <param name="culture">The shared navigation catalog's display culture.</param>
    private void BuildShell(CultureInfo culture)
    {
        ShellHost.Children.Remove(PersistentWorkspace);
        var sharedStrings = SharedStrings.Create(culture);
        _shell = new ExploreShell(sharedStrings) { WorkspaceContent = PersistentWorkspace };
        _shell.SetHostActive(false);
        RegisterExploreWorkflows();
        ExploreNavigationItem.Content = sharedStrings.GetString("Explore.Title");
        ApplicationFrame.MountExploreNavigation(_shell);
        AddToolNavigation();
        _sourceBar = new Slfx77.Multitool.WinUI.Workspaces.SourceBar(Localization, "Source.Empty");
        _returnToBrowser = _sourceBar.AddCommand("Assets.ReturnToBrowser", "Explore.assets.Return",
            (_, _) =>
            {
                var pane = _shell.EffectivePresentation?.PaneId;
                if (pane is "Models" or "Textures" or "Audio")
                    _shell.SelectRoute(pane);
            }, "\uE72B");
        _returnToBrowser.Visibility = Visibility.Collapsed;
        _sourceBar.AddCommand("Source.OpenArchive", "Explore.OpenArchive", OpenArchive_Click);
        _sourceBar.AddCommand("Source.OpenFolder", "Explore.OpenFolder", OpenFolder_Click);
        _refreshButton = _sourceBar.AddCommand("Source.Refresh", "Explore.Refresh", Refresh_Click, "\uE72C");
        _refreshButton.IsEnabled = false;
        _shell.SourceHeader = _sourceBar;
        _shell.NavigationSelectionChanged += OnExploreNavigationChanged;
        _shell.EffectivePresentationChanged += OnEffectivePresentationChanged;
        ShellHost.Children.Add(_shell);
        SettingsHost.Content = BuildSettingsPanel();
        ApplySourceAvailability();
        ShowExplore();
        SynchronizeExploreNavigation();
    }

    /// <summary>Registers existing application panes and domain routes without creating source or disposal owners.</summary>
    /// <remarks>Models and Levels retain separate activity callbacks. Native media controls observe their retained
    /// pane visibility; source replacement remains responsible for canceling prepared Audio selection.</remarks>
    private void RegisterExploreWorkflows()
    {
        var shell = _shell!;
        shell.RegisterPane(new("Models", () => ModelsTabContent, SetModelsPresentationActive));
        shell.RegisterPane(new("Levels", () => LevelsTabContent, SetLevelPresentationActive));
        shell.RegisterPane(new("Scenes", () => ScenesTabContent));
        shell.RegisterPane(new("Gen4", () => Gen4TabContent));
        shell.RegisterPane(new("Textures", () => TexturesTabContent));
        shell.RegisterPane(new("Audio", () => AudioTabContent));
        shell.RegisterPane(new("Data", () => _dataWorkspace.View, _dataWorkspace.SetPresentationActive));
        shell.RegisterPane(new("Archive", () => ArchiveTabContent,
            SelectVariant: view => ArchiveTabContent.ShowView(view ?? "data")));

        shell.RegisterRoute(new("Data", "data", new("Data"), IsDefault: true));
        if (_worldCatalog is { } worldCatalog)
        {
            shell.RegisterPane(new("WorldCatalog", () => worldCatalog.View, worldCatalog.SetPresentationActive));
            shell.RegisterRoute(new("WorldCatalog", "maps", new("WorldCatalog"), IsDefault: true));
        }
        else
        {
            shell.RegisterRoute(new("Levels", "maps", new("Levels"), "View.Levels", "Explore.maps.Levels", true) { InView = true }, Localization);
            shell.RegisterRoute(new("Scenes", "maps", new("Scenes"), "View.Scenes", "Explore.maps.Scenes") { InView = true }, Localization);
            shell.RegisterRoute(new("Gen4", "maps", new("Gen4"), "View.Grids", "Explore.maps.Gen4") { InView = true }, Localization);
        }
        shell.RegisterRoute(new("Files", "assets", new("Archive", "Files"), "View.Files", "Explore.assets.Files", true) { InView = true }, Localization);
        foreach (var view in new[] { "Models", "Textures", "Audio" })
        {
            shell.RegisterRoute(new(view, "assets", new("Archive", view), "View." + view,
                "Explore.assets." + view) { InView = true }, Localization);
            // Keep container recovery, conversion, source checks and the parity probes in their original owners.
            shell.RegisterRoute(new(view + ".Tools", "assets", new(view)));
        }
        ArchiveTabContent.OpenTools = view => shell.SelectRoute(view + ".Tools");
    }

    /// <summary>Adds the tools that work without the Explore source, under the Tools heading.</summary>
    private void AddToolNavigation()
    {
        _gameSetupNavigationItem = new NavigationViewItem { Icon = new FontIcon { Glyph = "\uE70F" } };
        UiText.Bind(_gameSetupNavigationItem, ContentControl.ContentProperty, "GameSetup.NavigationTitle");
        AutomationProperties.SetAutomationId(_gameSetupNavigationItem, "Navigation.GameSetup");
        ApplicationFrame.AddToolSection("Navigation.Tools", [_gameSetupNavigationItem]);
    }

    /// <summary>Routes native navigation to retained Explore, independent workflows or application Settings.</summary>
    /// <param name="sender">The application-owned navigation control.</param>
    /// <param name="args">The newly selected destination.</param>
    private async void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_shell is null || _closed || _synchronizingNavigation) return;
        try
        {
            if (ReferenceEquals(args.SelectedItem, ApplicationFrame.SettingsNavigationItem))
            {
                try { _shell.SetHostActive(false); }
                finally
                {
                    GameSetupTabContent.Visibility = Visibility.Collapsed;
                    ShellHost.Visibility = Visibility.Collapsed;
                    SettingsHost.Visibility = Visibility.Visible;
                    _workflowStatus.SetWindowMessage(null);
                    _workflowStatus.SetActivePane(null);
                }
                if (_sharedSettings is not null) await _sharedSettings.RefreshAsync();
                return;
            }

            if (ReferenceEquals(args.SelectedItem, _gameSetupNavigationItem))
            {
                ShowGameSetup();
            }
            else if (ReferenceEquals(args.SelectedItem, ExploreNavigationItem))
            {
                ShowExplore();
                SynchronizeExploreNavigation();
            }
            else if (_shell.TrySelectNavigationItem(args.SelectedItem))
            {
                _shell.SelectedNavigationItem.IsExpanded = true;
                ShowExplore();
                SynchronizeExploreNavigation();
            }
        }
        catch (Exception exception) { ReportWorkflowFailure(nameof(MainWindow), exception); }
    }

    /// <summary>Opens the requested page, lets it fill, writes its picture and closes the window.</summary>
    /// <param name="request">The page, the window size and the file.</param>
    private async Task TakePictureAsync(PagePicture request)
    {
        Slfx77.Multitool.WinUI.Shell.WindowPicture.Resize(this, request.Width, request.Height);
        switch (request.Page.Split('/'))
        {
            case ["settings"]: AppNavigation.SelectedItem = ApplicationFrame.SettingsNavigationItem; break;
            case ["setup"]: AppNavigation.SelectedItem = _gameSetupNavigationItem; break;
            case ["shortcuts"]:
                // A dialog is a popup, which the window's picture cannot hold, so the same frame is drawn inside the window.
                ShellHost.Children.Add(new Border
                {
                    Child = CreateKeyboardShortcuts(),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8)
                }.Paint(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush")
                    .Paint(Border.BorderBrushProperty, "SurfaceStrokeColorDefaultBrush"));
                break;
            case [var view, .. var tab] when Workspace.Archive is not null &&
                                               view.ToLowerInvariant() is "data" or "assets":
                // Only Data uses an archive override. Assets keeps the four filtered Files routes.
                _shell!.TrySelectView(_shell.NavigationItems.First(item => (string)item.Tag == view.ToLowerInvariant()));
                ShowExplore();
                SynchronizeExploreNavigation();
                if (view.Equals("assets", StringComparison.OrdinalIgnoreCase))
                    _shell.SelectRoute(tab is [var assetTab, ..] ? assetTab : "Files");
                else if (tab is [var archiveTab, ..])
                    for (var tries = 0; tries < 40 && !ArchiveTabContent.SelectDataTab(archiveTab); tries++) await Task.Delay(250);
                break;
            case [var route, .. var tab]:
                _shell!.SelectRoute(route);
                ShowExplore();
                SynchronizeExploreNavigation();
                if (tab is [var key, ..])
                    for (var tries = 0; tries < 40 && !_dataWorkspace.Select(key); tries++) await Task.Delay(250);
                // "data/Records/Level1/3" also selects that file and its fourth row.
                if (tab is [_, var file, .. var row])
                {
                    int? item = row is [var position, ..] && int.TryParse(position, out int at) ? at : null;
                    for (var tries = 0; tries < 80 && !ScriptsTabContent.SelectFile(file, item); tries++) await Task.Delay(250);
                }
                break;
        }
        await Task.Delay(request.Wait);
        await Slfx77.Multitool.WinUI.Shell.WindowPicture.SaveAsync(ApplicationFrame, request.Path, request.Width);
        Console.WriteLine($"[AweMultitool] Picture of {request.Page}: {request.Path}");
        await _lifetime.CloseAsync();
    }

    /// <summary>Activates the already selected shared presentation after restoring the existing Explore host.</summary>
    /// <remarks>Select the requested route before this call so returning from Settings never activates an old pane first.</remarks>
    private void ShowExplore()
    {
        GameSetupTabContent.Visibility = Visibility.Collapsed;
        SettingsHost.Visibility = Visibility.Collapsed;
        ShellHost.Visibility = Visibility.Visible;
        _shell!.SetHostActive(true);
    }

    /// <summary>Deactivates Explore previews while preserving independent setup inputs, results and admitted jobs.</summary>
    private void ShowGameSetup()
    {
        try { _shell!.SetHostActive(false); }
        finally
        {
            SettingsHost.Visibility = Visibility.Collapsed;
            ShellHost.Visibility = Visibility.Collapsed;
            GameSetupTabContent.Visibility = Visibility.Visible;
            _workflowStatus.SetWindowMessage(null);
            _workflowStatus.SetActivePane("GameSetup");
        }
    }

    /// <summary>Synchronizes global navigation after the shared owner finishes a parent, child or source-policy change.</summary>
    /// <param name="sender">The retained shared shell.</param>
    /// <param name="args">The completed navigation change.</param>
    private void OnExploreNavigationChanged(object? sender, EventArgs args) => SynchronizeExploreNavigation();

    /// <summary>Uses the shell's settled actual presentation as the sole authority for the shared pane footer.</summary>
    /// <param name="sender">The retained shared shell.</param>
    /// <param name="args">Notification after successful activity or an observed failed transition.</param>
    private void OnEffectivePresentationChanged(object? sender, EventArgs args)
    {
        if (_closed) return;
        _workflowStatus.SetWindowMessage(null);
        var pane = _shell?.EffectivePresentation?.PaneId;
        if (_returnToBrowser is not null)
            _returnToBrowser.Visibility = pane is "Models" or "Textures" or "Audio"
                ? Visibility.Visible : Visibility.Collapsed;
        if (GameSetupTabContent.Visibility == Visibility.Visible) pane = "GameSetup";
        _workflowStatus.SetActivePane(pane);
    }

    /// <summary>Reflects the exact shared route while preserving Settings and independent workflows during source changes.</summary>
    private void SynchronizeExploreNavigation()
    {
        if (_shell is null || _closed || _synchronizingNavigation || !_shell.IsHostActive ||
            ShellHost.Visibility != Visibility.Visible || _shell.IsCurrentNavigationItem(AppNavigation.SelectedItem)) return;
        _synchronizingNavigation = true;
        try { AppNavigation.SelectedItem = _shell.SelectedRouteNavigationItem; }
        finally { _synchronizingNavigation = false; }
    }

    /// <summary>Mounts the common preference view without replacing the Explore workspace.</summary>
    /// <returns>The shared settings control.</returns>
    private SettingsView BuildSettingsPanel()
        => _sharedSettings = new SettingsView(Localization, "AweMultitool", WindowRoot)
            .UseExploreLayout()
            .AddRestoreDefaults()
            .AddAppearance()
            .AddLanguage()
            .AddThumbnailCache(ThumbnailCache);

    /// <summary>Refreshes labels only; existing navigation, sources and previews remain mounted.</summary>
    private async void KeyboardHelp_Click(object sender, RoutedEventArgs args) =>
        await ShowKeyboardShortcutsAsync();

    private async void KeyboardHelp_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await ShowKeyboardShortcutsAsync();
    }

    private DialogFrame CreateKeyboardShortcuts() => KeyboardShortcutDialog.Create(Localization,
        DisplayLanguage.GetString("Application.Title"), KeyboardShortcutList.Create(DisplayLanguage));

    private async Task ShowKeyboardShortcutsAsync()
    {
        if (_closed || _keyboardShortcutsDialog is not null || WindowRoot.XamlRoot is not { } root)
        {
            return;
        }

        var dialog = CreateKeyboardShortcuts();
        _keyboardShortcutsDialog = dialog;
        try
        {
            await dialog.ShowAsync(root);
        }
        finally
        {
            _keyboardShortcutsDialog = null;
        }
    }

    private void OnDisplayLanguageChanged(object? sender, EventArgs args) => RefreshDisplayLanguage();

    /// <summary>Updates application and shared navigation labels from the same captured display selection.</summary>
    private void RefreshDisplayLanguage()
    {
        Title = _strings.GetString("Application.Title");
        ApplicationFrame.Title = Title;
        var shared = SharedStrings.Create(DisplayLanguage.Culture, DisplayLanguage.IsPseudoLocalized);
        _shell?.RefreshLocalization(shared);
        ExploreNavigationItem.Content = shared.GetString("Explore.Title");
        RefreshSourceDetection();
    }

    /// <summary>Publishes the user's selected folder into the window-owned source session.</summary>
    private async void OpenFolder_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            var folder = await _workflows.Window.PickFolderAsync();
            if (folder is not null && !_closed) await Workspace.OpenFolderAsync(folder, refresh: true);
        }
        catch (Exception ex) { SetStatusResource("Source.Error", ex.Message); }
    }

    /// <summary>Opens supported cabinet and OMT archives through the window-owned file picker.</summary>
    private async void OpenArchive_Click(object sender, RoutedEventArgs args)
    {
        try
        {
            var file = await _workflows.Window.PickFileAsync([".hdr", ".cab", ".omt", ".iso", ".bin", ".img", ".cue"]);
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

    /// <summary>Refreshes source controls and shared policy without changing Settings or independent workflow navigation.</summary>
    /// <param name="sender">The window-owned source workspace.</param>
    /// <param name="args">Its completed source publication.</param>
    private void OnSourceChanged(object? sender, EventArgs args)
    {
        if (_closed) return;
        if (_sourceBar is not null) _sourceBar.SourcePath = Workspace.SourcePath ?? "";
        RefreshSourceDetection();
        if (_refreshButton is not null) _refreshButton.IsEnabled = Workspace.SourcePath is not null;
        AudioTabContent.StopPlayback();
        ApplySourceAvailability();
        _workflowStatus.SetWindowMessage(null);
        _workflowStatus.RefreshValidity();
    }

    private void RefreshSourceDetection()
    {
        var title = Workspace.GameTitle;
        if (title is null && Workspace.Archive is { } archive)
            _sourceBar?.SetDetection(AweMultitool.Core.Presentation.Data.SourceOverviewPresentation.DetectedName(archive.Kind, _strings));
        else _sourceBar?.SetDetection(title, title is null ? null : _strings.GetString("Maps.GamePlatform.PC"));
    }

    /// <summary>Supplies one complete folder or archive policy to the existing shared navigation owner.</summary>
    /// <remarks>The Archive pane keeps independent Data/Assets variants. Shared retains remembered folder children
    /// while overrides hide those routes; this method does not reload a pane or acquire another source.</remarks>
    private void ApplySourceAvailability()
    {
        if (_shell is null) return;
        var overrides = new Dictionary<string, ExplorePresentation>(StringComparer.Ordinal);
        if (Workspace.Archive is not null)
        {
            overrides.Add("data", new("Archive", "data"));
        }
        _shell.ApplyAvailability(new ExploreAvailability(
            Workspace.Archive is null ? Array.Empty<string>() : ArchiveHiddenViews,
            Workspace.Archive is null ? Array.Empty<string>() : FolderTools, overrides));
    }

    /// <summary>Updates only Models through its existing owner for pending native presentation work.</summary>
    /// <param name="active">Whether the registered Models pane is the visible Explore workflow.</param>
    private void SetModelsPresentationActive(bool active)
    {
        if (!_closed) ModelsTabContent.SetPresentationActive(active);
    }

    /// <summary>Updates only Levels while retaining its existing asynchronous activity and shutdown tracking.</summary>
    /// <param name="active">Whether the registered Levels pane is the visible Explore workflow.</param>
    private void SetLevelPresentationActive(bool active)
    {
        if (_closed || _levelPresentationActive == active) return;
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
        try { _shell?.SetHostActive(false); }
        catch (Exception exception) { failures.Add(exception); }
        _closed = true;
        _keyboardShortcutsDialog?.Close();
        DisplayLanguage.Changed -= OnDisplayLanguageChanged;
        if (_shell is not null)
        {
            _shell.NavigationSelectionChanged -= OnExploreNavigationChanged;
            _shell.EffectivePresentationChanged -= OnEffectivePresentationChanged;
        }
        AppNavigation.SelectionChanged -= OnNavigationSelectionChanged;
        Workspace.Changed -= OnSourceChanged;
        try { await Task.WhenAll(_levelPresentationTasks.ToArray()); }
        catch (Exception exception) { failures.Add(exception); }
        failures.AddRange(_levelPresentationFailures);
        await ReleaseAsync(RecoveryTabContent, failures);
        await ReleaseAsync(GameSetupTabContent, failures);
        await ReleaseAsync(ArchiveTabContent, failures);
        await ReleaseAsync(AudioTabContent, failures);
        await ReleaseAsync(_worldCatalog, failures);
        await ReleaseAsync(LevelsTabContent, failures);
        await ReleaseAsync(ScenesTabContent, failures);
        await ReleaseAsync(Gen4TabContent, failures);
        await ReleaseAsync(ModelsTabContent, failures);
        await ReleaseAsync(TexturesTabContent, failures);
        await ReleaseAsync(ScriptsTabContent, failures);
        await ReleaseAsync(_dataWorkspace, failures);
        ReleaseNativeGraphics(failures);
        await ReleaseAsync(Workspace, failures);
        await ReleaseAsync(_sharedSettings, failures);
        Release(_windowChrome, failures);
        Release(Localization, failures);
        _parityTrace?.Record("window-owners-released", new { failures = failures.Select(static exception => exception.ToString()).ToArray() });
        await ReleaseAsync(_parityTrace, failures);
        if (failures.Count > 0) throw new AggregateException("Window resource cleanup failed.", failures);
    }

    /// <summary>Distinguishes remaining source ownership from previously reported operation or teardown failures.</summary>
    private bool SourceOwnersRetired => Workspace.IsRetired && AudioTabContent.FolderSourceRetired &&
        Gen4TabContent.FolderSourceRetired && LevelsTabContent.FolderSourceRetired && ModelsTabContent.FolderSourceRetired &&
        ScenesTabContent.FolderSourceRetired && TexturesTabContent.FolderSourceRetired && ScriptsTabContent.FolderSourceRetired &&
        RecoveryTabContent.SourceOwnersRetired && ArchiveTabContent.SourceOwnersRetired && _dataWorkspace.IsRetired &&
        _worldCatalog?.IsRetired is not false;

    /// <summary>Retries retained source cleanup and deferred native release without replaying permanent pane teardown.</summary>
    /// <returns>Completion after every source owner is visited, preserving all failures from this retry.</returns>
    private async Task RetrySourceCleanupAsync()
    {
        List<Task> attempts = [];
        foreach (var retire in new Func<ValueTask>[]
        {
            RecoveryTabContent.DisposeAsync,
            ArchiveTabContent.DisposeAsync,
            _dataWorkspace.DisposeAsync,
            Workspace.DisposeAsync,
            AudioTabContent.RetireFolderSourceAsync,
            Gen4TabContent.RetireFolderSourceAsync,
            LevelsTabContent.RetireFolderSourceAsync,
            ModelsTabContent.RetireFolderSourceAsync,
            ScenesTabContent.RetireFolderSourceAsync,
            TexturesTabContent.RetireFolderSourceAsync,
            ScriptsTabContent.RetireFolderSourceAsync
        })
        {
            try { attempts.Add(retire().AsTask()); }
            catch (Exception exception) { attempts.Add(Task.FromException(exception)); }
        }
        var drain = Task.WhenAll(attempts);
        await drain.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        List<Exception> failures = [];
        if (drain.Exception is { } errors)
        {
            failures.AddRange(errors.InnerExceptions);
        }
        else if (drain.IsCanceled)
        {
            failures.Add(new TaskCanceledException(drain));
        }
        await ReleaseAsync(_worldCatalog, failures);
        // Historical pane failures do not block device release after every native owner actually retires.
        ReleaseNativeGraphics(failures);
        if (failures.Count > 0)
        {
            throw new AggregateException("Window resource cleanup failed.", failures);
        }
    }

    /// <summary>Releases graphics only after every borrowing native pane has completed retirement.</summary>
    /// <param name="failures">Receives a failed release without losing the device needed by a later explicit retry.</param>
    private void ReleaseNativeGraphics(List<Exception> failures)
    {
        if (_nativeGraphics is null || !ModelsTabContent.NativeResourcesRetired || !LevelsTabContent.NativeResourcesRetired ||
            !ArchiveTabContent.NativeResourcesRetired || !RecoveryTabContent.NativeResourcesRetired ||
            !_dataWorkspace.NativeResourcesRetired || _worldCatalog?.IsRetired == false)
        {
            return;
        }
        try
        {
            _nativeGraphics.Dispose();
            _nativeGraphics = null;
            _parityTrace?.Record("native-graphics-released", new { remainingLeases = 0 });
        }
        catch (Exception exception)
        {
            failures.Add(exception);
        }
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
