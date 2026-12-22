using Slfx77.Multitool.Core.Concurrency;
using System.Globalization;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Layout;
using Slfx77.Multitool.WinUI.Styles;
using Slfx77.Multitool.WinUI.Localization;
using Slfx77.Multitool.Core.Settings;
using Slfx77.Multitool.WinUI.Images;
using Slfx77.Multitool.WinUI.Playback;
using Slfx77.Multitool.WinUI.Operations;
using Slfx77.Multitool.WinUI.Documents;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Localization;
using AweMultitool.Core.Presentation.Archives;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Granny;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Tables;
using Slfx77.Multitool.Core.Workflows;
using Slfx77.Multitool.Core.Lifetime;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool;

/// <summary>Browses exact archive records and loose files with retained selection, shared previews and captured exports.</summary>
public sealed partial class ArchiveTab : UserControl, IAsyncDisposable
{
    private const long MaximumPreviewImageBytes = 64L * 1024 * 1024;
    private const long MaximumPreviewPixels = 16L * 1024 * 1024;
    private const int MaximumPreviewImageFrames = 256;
    private const long MaximumPreviewDecodedFrameBytes = 256L * 1024 * 1024;
    private const long MaximumPreviewModelBytes = 256L * 1024 * 1024;
    // Navigable folders have no source reference. Keep them out of all export, preview and decoding paths.
    private sealed class FolderTile(ArchiveFolder folder, DisplayLanguage language) : ThumbnailTile
    {
        internal ArchiveFolder Folder => folder;
        public override string Caption => language.GetString("Data.Overview.Folder");
        public override string ListCaption => folder.Path;
        public override string NoArtworkGlyph => "\uE8B7";
        public override string Badge => string.Empty;
        public override string AutomationKey => "Archive.Folder." + folder.Path;
        public override bool CanRequestThumbnail => false;
    }

    // Type views offer a way into a mixed OMT, never a checkbox for exporting its entire payload.
    private sealed class OmtTile(ArchiveGalleryItem file, OmtBrowserAction action) : ThumbnailTile
    {
        internal ArchiveGalleryItem File => file;
        internal OmtBrowserAction Action => action;
        public override string Caption => file.Caption;
        public override string ListCaption => file.ListCaption;
        public override string ListDetails => file.ListDetails;
        public override string ListSize => file.ListSize;
        public override string TypeLabel => file.TypeLabel;
        public override bool IsContainer => true;
        public override string Badge => file.Badge;
        public override string AutomationKey => "Archive.Omt." + file.Entry.Reference.Path;
        public override bool CanRequestThumbnail => false;
    }

    private readonly Dictionary<ArchiveCatalogEntry, OmtTile> _omtTiles = new(ReferenceEqualityComparer.Instance);
    private readonly BrowserFilterController<ThumbnailTile> _filter = new(static item => item switch
    {
        ArchiveGalleryItem { Entry: var entry } => [entry.OriginalPath, entry.Reference.Path, entry.ExportPath,
            entry.OmtEntry?.Type ?? string.Empty, entry.OmtEntry?.Id.ToString(CultureInfo.InvariantCulture) ?? string.Empty],
        FolderTile folder => [folder.Folder.Path],
        OmtTile { File.Entry: var entry } => [entry.OriginalPath, entry.Reference.Path, entry.ExportPath],
        _ => []
    });
    private IReadOnlyList<ArchiveFolder>? _listedFolders;
    private readonly ArchiveAssetViews _assetViews = new();
    private readonly Dictionary<string, ArchiveCatalogEntry> _focusByView = new(StringComparer.Ordinal);
    private readonly Button _tools = new() { Visibility = Visibility.Collapsed };
    internal Action<string>? OpenTools { get; set; }
    private readonly BrowserViewSelector _views = new(thumbnailsFirst: true);
    private readonly AssetResultsView _results;
    private readonly AssetDetailsTable _detailsTable;
    private readonly ThumbnailCacheControl _cacheActions = new();
    private readonly BrowserTypeFilterControl _typeFilters = new() { ShowFolderOption = true };
    private readonly ThumbnailGallery _gallery = new()
    {
        ViewMode = BrowserViewMode.Thumbnails,
        RevealUncheckedCheckForSelection = false
    };
    private readonly Grid _archiveRoot = new();
    private readonly Grid _archiveBrowser = new();
    private ArchiveDataWorkspace? _archiveData;

    /// <summary>Opens the named Data tab of the open archive.</summary>
    internal bool SelectDataTab(string key) => _archiveData?.Select(key) ?? false;
    private readonly AssetBrowserLayout _assetLayout = new() { UseExploreLayout = true };
    private readonly PanelRailPage _extractionPage = new()
    {
        CaptionKey = "Archive.ExtractionSettings", Glyph = "\uE713", FillsPane = true, AutomationId = "Archive.ExtractionSettings"
    };
    private readonly ArchiveFolderNavigation _folders;
    private readonly Dictionary<ArchiveCatalogEntry, ArchiveGalleryItem> _tiles = new(ReferenceEqualityComparer.Instance);
    private readonly CheckBox _readableOnly = new();
    private readonly CheckBox _renamedOnly = new();
    private LocalizationController? _localization;
    private WindowWorkflowContext? _workflowContext;

    /// <summary>The window's borrowed source, presentation and codec registration services.</summary>
    /// <exception cref="InvalidOperationException">The retained archive pane has not been bound.</exception>
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The archive pane has not been bound to its owning workflow.");

    /// <summary>Resolves Files metadata and shared model pose captions in the owning window's current language.</summary>
    private ArchiveThumbnailStringCatalog ThumbnailStrings => new(Workflow.Window.Localization.Language.Catalog,
        SharedStrings.Create(Workflow.Window.Localization.Language.Culture, Workflow.Window.Localization.Language.IsPseudoLocalized));

    private ApplicationThumbnailCache? _thumbnailCache;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213",
        Justification = "RetireThumbnails transfers the loader to _thumbnailInputs before clearing it; awaited cleanup retains failed owners for RetryThumbnailInputsAsync.")]
    private ThumbnailLoader<AssetReference>? _thumbnails;
    private double _thumbnailScale;
    private BrowserSnapshot? _thumbnailScaleSnapshot;
    private Task _thumbnailScaleRefresh = Task.CompletedTask;
    private Task _thumbnailRetirement = Task.CompletedTask;
    private readonly RetainedAsyncDisposal _thumbnailInputs = new();
    private readonly TextBlock _summary;
    private readonly StructuredDetailsView _details = new();
    private readonly Expander _detailsPanel = new()
    {
        IsExpanded = true,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch
    };
    private bool? _showingAssets;
    private bool _assetsDetailsExpanded;
    private bool _dataDetailsExpanded = true;
    private readonly StackPanel _previewHeading = new() { Spacing = 4, Visibility = Visibility.Collapsed };
    private readonly TextBlock _previewKind = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _previewTitle = new() { TextWrapping = TextWrapping.Wrap, FontSize = 18 };
    private readonly TextBlock _previewFacts = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _previewStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _imageDiagnostic = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly TextBlock _exportStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _exportControls = new() { Spacing = 8 };
    private readonly ToggleButton _showExportControls = new() { Visibility = Visibility.Collapsed };
    private readonly OutputFolderControl _exportDestination = new();
    private readonly Button _export = new();
    private readonly Button _extractFocused = new() { Visibility = Visibility.Collapsed };
    private readonly Button _cancelExport = new();
    private readonly ProgressBar _exportProgress = new() { Visibility = Visibility.Collapsed };
    private readonly NativeMediaPreview _playback = new()
    {
        IsAudioOnly = true,
        ShowAudioWaveform = true,
        Volume = 0.8,
        Visibility = Visibility.Collapsed
    };
    // A picture opens fitted with Filtering off, as in BMT and NMT (owner, December 22).
    private readonly ImagePreviewControl _image = new()
    {
        Visibility = Visibility.Collapsed,
        FilteringEnabled = false
    };
    private readonly LatestOnlyJob _imageSubresourceJob = new();
    private readonly HashSet<ArchiveImagePreviewInput> _retiredImageInputs = [];
    private readonly RetainedAsyncDisposal _previewInputs = new();
    private ArchiveImagePreviewInput? _imageInput;
    private int _imageSubresourceRevision;
    private int _displayedMipLevel;
    private int _displayedFrameIndex;
    private bool _imageHasFrames;
    private bool _restoringImageSelection;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213",
        Justification = "DisposeCoreAsync awaits StartRetirement(_contents.DisposeAsync); explicit failed-shutdown retries revisit it through RetrySourceOwnersAsync while SourceOwnersRetired gates window closure.")]
    private readonly AssetContentView _contents = new() { Visibility = Visibility.Collapsed };
    private readonly ResponsiveSelectorBar _previewMode = new();
    private readonly SelectorBarItem _mediaMode = new();
    private readonly SelectorBarItem _contentsMode = new();
    private bool IsMediaMode => ReferenceEquals(_previewMode.SelectedItem, _mediaMode);
    private bool IsContentsMode => ReferenceEquals(_previewMode.SelectedItem, _contentsMode);
    private readonly Grid _preview = new() { RowSpacing = 8 };
    private readonly RowDefinition _detailsRow = new() { Height = new GridLength(2, GridUnitType.Star) };
    private readonly RowDefinition _previewRow = new() { Height = new GridLength(3, GridUnitType.Star) };
    private AssetCheckSelection<object>? _selection;
    private TableSort _sort = TableSort.None;
    private readonly CheckBox _expandCabinetExports = new() { Visibility = Visibility.Collapsed };
    private long _cabinetLocationRequest;
    private readonly List<Task> _pending = [];
    private readonly NativeMediaSession _media;
    private ExploreWorkspace? _workspace;
    private AssetBrowserCatalog? _source;
    private BrowserSnapshot? _catalogSnapshot;
    private CancellationTokenSource? _catalogWork;
    private readonly PresentationActivity _catalogActivity;
    private bool _catalogFailed;
    private ArchiveCatalogEntry? _focused;
    private ArchiveCatalogEntry? _contentEntry;
    private CancellationTokenSource? _previewWork;
    private ExportJobPresenter<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>? _exportJobs;
    private readonly RetainedWorkflowOperation _exportActions;
    private readonly ExclusiveWorkflowOperation _destinationActions;
    private CancellationTokenSource? _exportCancellation;
    private bool _updatingSelection;
    private bool _disposed;
    private bool _playbackFailed;
    private int _previewVersion;
    private Task? _disposeTask;
    private Task? _sourceRetirement;
    private Task? _retirementRetry;
    private bool _sourceWorkDrained;

    /// <summary>Distinguishes current source ownership from the original shutdown diagnostic.</summary>
    internal bool SourceOwnersRetired => _disposed && _sourceWorkDrained &&
        (_archiveData?.IsRetired ?? true) &&
        _sourceRetirement is { IsCompletedSuccessfully: true } && NativeResourcesRetired &&
        _pending.All(static task => task.IsCompleted) && _thumbnails is null && !_thumbnailInputs.HasPending &&
        _thumbnailRetirement.IsCompletedSuccessfully && !_previewInputs.HasPending && _imageInput is null &&
        _retiredImageInputs.Count == 0 && _failedArchiveModelInputOwner is null;

    /// <summary>Lets the opt-in consumer probe switch the real gallery layout without requesting decoder work directly.</summary>
    internal BrowserViewMode MediaProbeViewMode
    {
        get => _gallery.ViewMode;
        set { if (Diagnostics.ArchiveMediaProbe.IsEnabled) _gallery.ViewMode = value; }
    }

    /// <summary>Snapshots the current real tile adapters for bounded opt-in metadata and realization observations.</summary>
    internal ArchiveGalleryItem[] SnapshotMediaProbeTiles() => _tiles.Values.ToArray();

    /// <summary>Reports whether thumbnail work left interactive selection and playback untouched.</summary>
    internal bool MediaProbeHasNoPreview => _media.Player is null && _focused is null && _gallery.ItemsView.SelectedItem is null;

    /// <summary>The source owner's actual detached-thumbnail retirement task, including any cleanup failures.</summary>
    internal Task MediaProbeRetirement => _thumbnailRetirement;

    /// <summary>Creates one retained catalog and preview in the shared two-column workspace for Data and Assets.</summary>
    public ArchiveTab()
    {
        // Capture source identities inside the admitted action before native updates can reenter.
        _exportActions = RetainedWorkflowOperation.CreateBatchProjected(
            static () => MediaInputLease.Own(), static failure => StagedStreamExport.GetInputRetirement(failure)
                ?? ArchiveEntryMaterialization.GetInputRetirement(failure),
            RefreshExportControls, ReportExportFailure, CancelExport, new(
                "No original export action is active.", "The original export action has already drained.",
                "Original export input preparation failed.", "Original export and source retirement failed.",
                "Original export retirement reporting failed.", "Original export input retirement requires another attempt.",
                "Original export retirement remains incomplete."));
        _destinationActions = new(static () => { }, static () => { }, ReportExportFailure);
        _media = new NativeMediaSession(_playback);
        _media.Failed += OnPlaybackFailed;
        var root = _archiveBrowser;
        _detailsTable = new AssetDetailsTable(_gallery, Arrange);
        _results = new AssetResultsView(_views, _detailsTable.Host);
        _summary = _results.Status;
        UiText.Bind(_results.SelectVisible, ContentControl.ContentProperty, "Archive.SelectVisible");
        AutomationProperties.SetAutomationId(_results.SelectVisible, "Archive.SelectVisible");
        _results.SelectVisible.IsEnabled = false;
        _results.SelectVisible.Click += (_, _) => ToggleVisible();
        _results.Sort.Visibility = Visibility.Visible;
        AutomationProperties.SetAutomationId(_results.Sort, "Archive.Sort");
        AutomationProperties.SetAutomationId(_results, "Archive.FilterToolbar");
        AutomationProperties.SetAutomationId(_results.Search, "Browser.Search");
        AutomationProperties.SetAutomationId(_results.ToggleTree, "Archive.Folders.Toggle");
        _assetLayout.UseTreeToolbarButton(_results.ToggleTree);
        _results.Search.TextChanged += OnSearchTextChanged;
        _views.SettingsFailed += OnViewSettingsFailed;
        _cacheActions.Failed += OnThumbnailCacheFailed;
        var filters = new StackPanel { Spacing = 8 };
        filters.Children.Add(_typeFilters);
        _assetViews.Types.Changed += OnAssetTypesChanged;
        _typeFilters.FoldersChanged += OnAssetTypesChanged;
        UiText.Bind(_readableOnly, ContentControl.ContentProperty, "Archive.ReadableOnly");
        UiText.Bind(_renamedOnly, ContentControl.ContentProperty, "Archive.RenamedOnly");
        AutomationProperties.SetAutomationId(_readableOnly, "Archive.Filter.Readable");
        AutomationProperties.SetAutomationId(_renamedOnly, "Archive.Filter.Renamed");
        _readableOnly.Checked += OnFilterChanged;
        _readableOnly.Unchecked += OnFilterChanged;
        _renamedOnly.Checked += OnFilterChanged;
        _renamedOnly.Unchecked += OnFilterChanged;
        filters.Children.Add(_readableOnly);
        filters.Children.Add(_renamedOnly);
        _results.Filter.Flyout = new Flyout { Content = filters };
        _folders = new ArchiveFolderNavigation(_assetLayout, _results, OnLocationChanged,
            CheckFolderContents, entry => Track(OpenCabinetContainerAsync(entry)));
        _tools.Click += (_, _) => OpenTools?.Invoke(_assetViews.Current);
        _folders.Location.Commands = _tools;
        _assetLayout.LocationBar = _folders.Location;
        _assetLayout.TreeContent = _folders.Tree;
        AutomationProperties.SetAutomationId(_summary, "Archive.Summary");
        AutomationProperties.SetAutomationId(_details, "Archive.Details");
        AutomationProperties.SetAutomationId(_detailsPanel, "Archive.DetailsPanel");
        UiText.Bind(_detailsPanel, Expander.HeaderProperty, "Fact.Properties");
        UiText.Bind(_detailsPanel, AutomationProperties.NameProperty, "Fact.Properties");
        AutomationProperties.SetAutomationId(_previewStatus, "Archive.PreviewStatus");
        AutomationProperties.SetAutomationId(_exportStatus, "Archive.ExportStatus");
        _gallery.UseExploreTiles();
        _gallery.ItemsView.IsSynchronizedWithCurrentItem = false;
        _gallery.ItemsView.ItemsSource = _filter.VisibleItems;
        _gallery.ItemActivated += OnItemActivated;
        _gallery.ItemsView.SelectionChanged += OnSelectionChanged;
        _gallery.ItemsView.ContainerContentChanging += OnContainerContentChanging;
        _gallery.ThumbnailRequested += OnThumbnailRequested;
        _gallery.ThumbnailScaleChanged += OnThumbnailScaleChanged;
        AutomationProperties.SetAutomationId(_gallery.ItemsView, "Archive.Entries");
        _assetLayout.GalleryContent = _results;
        var right = new Grid { RowSpacing = 8 };
        right.RowDefinitions.Add(_previewRow);
        right.RowDefinitions.Add(_detailsRow);
        _detailsPanel.Content = _details;
        Grid.SetRow(_detailsPanel, 1);
        right.Children.Add(_detailsPanel);
        // The heading, Preview | Contents, the model's options, the status, the player, the body, the commands.
        _preview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _preview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _preview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _preview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _preview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _preview.RowDefinitions.Add(new RowDefinition());
        _preview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _previewKind.Style = (Style)Application.Current.Resources["ExploreMetadataStyle"];
        _previewTitle.Style = (Style)Application.Current.Resources["ExploreSectionHeadingStyle"];
        _previewFacts.Style = (Style)Application.Current.Resources["ExploreMetadataStyle"];
        AutomationProperties.SetAutomationId(_previewTitle, "Archive.PreviewTitle");
        _previewHeading.Children.Add(_previewKind);
        _previewHeading.Children.Add(_previewTitle);
        _previewHeading.Children.Add(_previewFacts);
        _preview.Children.Add(_previewHeading);
        UiText.Bind(_previewMode, AutomationProperties.NameProperty, "Archive.View.Label");
        AutomationProperties.SetAutomationId(_previewMode, "Archive.PreviewMode");
        AutomationProperties.SetAutomationId(_mediaMode, "Archive.PreviewMode.Preview");
        AutomationProperties.SetAutomationId(_contentsMode, "Archive.PreviewMode.Contents");
        _previewMode.Items.Add(_mediaMode);
        _previewMode.Items.Add(_contentsMode);
        _previewMode.SelectedItem = _mediaMode;
        _previewMode.SelectionChanged += OnPreviewModeChanged;
        _contents.Failed += OnContentFailed;
        _image.ChannelConversionFailed += OnContentFailed;
        _image.MipLevelChanged += OnImageSubresourceChanged;
        _image.FrameChanged += OnImageSubresourceChanged;
        var modelOptions = new Grid();
        UiText.Bind(_showExportControls, ContentControl.ContentProperty, "Archive.ExportControls");
        AutomationProperties.SetAutomationId(_showExportControls, "Archive.ExportControls");
        _showExportControls.HorizontalAlignment = HorizontalAlignment.Right;
        _showExportControls.VerticalAlignment = VerticalAlignment.Top;
        _showExportControls.Checked += OnExportControlsToggled;
        _showExportControls.Unchecked += OnExportControlsToggled;
        InitializeModelAnimationControls();
        modelOptions.Children.Add(_modelAnimationPanel);
        InitializeModelShapeControls();
        modelOptions.Children.Add(_modelShapes);
        Grid.SetRow(modelOptions, 2);
        _preview.Children.Add(modelOptions);
        var imageStatus = new StackPanel { Spacing = 4 };
        imageStatus.Children.Add(_previewStatus);
        imageStatus.Children.Add(_imageDiagnostic);
        InitializeImageExportButton(imageStatus);
        AutomationProperties.SetAutomationId(_imageDiagnostic, "Archive.ImageMipDiagnostic");
        Grid.SetRow(imageStatus, 3);
        _preview.Children.Add(imageStatus);
        AutomationProperties.SetAutomationId(_playback, "Archive.Playback");
        Grid.SetRow(_playback, 4); _preview.Children.Add(_playback);
        Grid.SetRow(_image, 5); _preview.Children.Add(_image);
        Grid.SetRow(_contents, 5); _preview.Children.Add(_contents);
        Grid.SetRow(_nativeModelHost, 5); _preview.Children.Add(_nativeModelHost);
        // The choice of what the body shows sits above the body.
        Grid.SetRow(_previewMode, 1);
        _preview.Children.Add(_previewMode);
        var previewActions = new ResponsiveCommandPanel();
        ConfigureButton(_extractFocused, "Archive.ExtractFocused", "Archive.ExtractFocused", ExtractFocused_Click);
        previewActions.Children.Add(_extractFocused);
        previewActions.Children.Add(_showExportControls);
        Grid.SetRow(previewActions, 6);
        _preview.Children.Add(previewActions);
        right.Children.Add(_preview);
        right.Margin = new Thickness(12);
        _assetLayout.PreviewContent = right;
        var footer = new StackPanel { Spacing = 8 };
        var actions = new ResponsiveCommandPanel();
        var clear = new Button();
        ConfigureButton(clear, "Archive.ClearSelection", "Archive.ClearSelection", (_, _) =>
        {
            if (CurrentSelectionSnapshot() is not { } snapshot) return;
            if (_source?.CabinetOmt is { } cabinet)
            {
                cabinet.Clear();
                RefreshCabinetChecks();
            }
            else _selection!.Clear(snapshot);
        });
        ConfigureButton(_export, "Archive.Export", "Archive.Export", Export_Click);
        ConfigureButton(_cancelExport, "Archive.CancelExport", "Archive.CancelExport", (_, _) => CancelExport());
        UiText.Bind(_expandCabinetExports, ContentControl.ContentProperty, "Archive.ExpandOmtExports");
        AutomationProperties.SetAutomationId(_expandCabinetExports, "Archive.ExpandOmtExports");
        AutomationProperties.SetAutomationId(_exportProgress, "Archive.ExportProgress");
        _cancelExport.Visibility = Visibility.Collapsed;
        _export.IsEnabled = _cancelExport.IsEnabled = false;
        actions.Children.Add(clear); actions.Children.Add(_export);
        actions.Children.Add(_cacheActions);
        InitializeModelExportControls(actions);
        _exportDestination.BrowseRequested += ExportDestination_BrowseRequested;
        _extractionPage.Content = new StackPanel
        {
            Spacing = 8, Margin = new Thickness(12), Children = { _exportDestination, _expandCabinetExports }
        };
        _assetLayout.RailPages.Add(_extractionPage);
        _exportControls.Children.Add(actions);
        footer.Children.Add(_exportControls);
        footer.Children.Add(_cancelExport);
        footer.Children.Add(_exportProgress);
        footer.Children.Add(_exportStatus);
        _exportStatus.Visibility = Visibility.Collapsed;
        _exportStatus.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
            _exportStatus.Visibility = string.IsNullOrEmpty(_exportStatus.Text) ? Visibility.Collapsed : Visibility.Visible);
        _assetLayout.BottomCommands = new Border
        {
            Child = footer, Padding = new Thickness(12, 6, 12, 6), BorderThickness = new Thickness(0, 1, 0, 0)
        }.Paint(Border.BorderBrushProperty, "ExploreDividerBrush");
        root.Children.Add(_assetLayout);
        _archiveRoot.Children.Add(root);
        Content = _archiveRoot;
        _catalogActivity = new PresentationActivity(this, OnArchivePresentationInactive, OnArchivePresentationActive);
        _modelActivity = new PresentationActivity(_nativeModelHost, OnModelPresentationInactive, OnModelPresentationActive);
    }

    /// <summary>Binds retained presentation to its existing window source, localization and workflow preference owners.</summary>
    /// <param name="context">The existing source policy and borrowed services belonging to this pane's window.</param>
    /// <param name="viewSettings">The archive workflow's layout preference in the common settings store.</param>
    /// <param name="thumbnailCache">The window's existing bounded persistent artwork cache.</param>
    /// <exception cref="ArgumentNullException">A required owner or workflow preference is null.</exception>
    /// <exception cref="ObjectDisposedException">The pane is already disposed.</exception>
    /// <exception cref="InvalidOperationException">The pane was previously bound.</exception>
    internal void Bind(WindowWorkflowContext context, BrowserViewSettings viewSettings,
        ApplicationThumbnailCache thumbnailCache, UnusedContentPage unused)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(viewSettings);
        ArgumentNullException.ThrowIfNull(thumbnailCache);
        if (_workspace is not null) throw new InvalidOperationException("Archive pane is already bound.");
        var workspace = context.Workspace;
        var localization = context.Window.Localization;
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext(this, localization);
        _workflowContext = context;
        _workspace = workspace;
        _localization = localization;
        _exportDestination.Initialize(localization, "Archive.Export.Destination");
        BindModelAnimationControls();
        localization.Bind(_mediaMode, SelectorBarItem.TextProperty, "Archive.View.Preview");
        localization.Bind(_contentsMode, SelectorBarItem.TextProperty, "Archive.View.Contents");
        _assetLayout.Initialize(localization, null, "Archive");
        _exportJobs = new ExportJobPresenter<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
            ArchiveExportItemOperation.CreateRecoverable(), _exportProgress, _exportStatus, _cancelExport, localization,
            static result => result.IsSuccess);
        BindImageExport(localization);
        BindModelExport(localization);
        _thumbnailCache = thumbnailCache;
        _cacheActions.Initialize(thumbnailCache, localization, "Archive.ThumbnailCache.Clear");
        _typeFilters.Initialize(_assetViews.Types, localization, "Archive.Filter.Types");
        _contents.Initialize(localization, "Archive.Contents", alignCommands: true);
        _archiveData = new ArchiveDataWorkspace(context, unused, ExportRecordsAsync);
        _archiveRoot.Children.Add(_archiveData.View);
        MountArchiveVariant(_showingAssets != false);
        workspace.Changed += OnSourceChanged;
        localization.Language.Changed += OnDisplayLanguageChanged;
        Track(InitializeToolbarAsync(viewSettings));
        OnSourceChanged(workspace, EventArgs.Empty);
    }

    /// <summary>Uses the shared view selector's retained settings reader and reports initialization failures beside the workflow.</summary>
    /// <param name="settings">The already constructed workflow preference; this method creates no parallel storage owner.</param>
    private async Task InitializeToolbarAsync(BrowserViewSettings settings)
    {
        _folders.Initialize(_localization!);
        RefreshDetailsHeaders();
        _results.Sort.Flyout = BrowserSortMenu.Create(_localization!, "Archive.Sort",
            [("name", "Archive.Sort.Name"), ("details", "Archive.Sort.Details"),
                ("type", "Archive.Sort.Type"), ("size", "Archive.Sort.Size")], () => _sort, Arrange);
        try { await _views.InitializeAsync(_gallery, _localization!, settings); }
        catch (Exception error) { if (!_disposed) UiText.SetValue(_exportStatus, TextBlock.TextProperty, error.Message); }
    }

    /// <summary>Reports recoverable view preference storage failures without changing the source or chosen mode.</summary>
    /// <param name="sender">The retained shared browser toolbar.</param><param name="error">The original storage failure.</param>
    private void OnViewSettingsFailed(object? sender, Exception error)
    {
        if (!_disposed) UiText.SetValue(_exportStatus, TextBlock.TextProperty, error.Message);
    }

    /// <summary>Reports shared cache-action failures through the existing archive workflow diagnostics.</summary>
    /// <param name="sender">The shared contextual cache control.</param>
    /// <param name="error">The original failure, also represented by localized inline status.</param>
    private void OnThumbnailCacheFailed(object? sender, Exception error)
    {
        if (!_disposed) _workflowContext?.Window.ReportFailure(nameof(ArchiveTab), error);
    }

    /// <summary>Refreshes existing metadata bindings without decoding, filtering or changing preview and export selection.</summary>
    /// <param name="sender">The window's live language service.</param><param name="args">The applied display-language change.</param>
    private void OnDisplayLanguageChanged(object? sender, EventArgs args)
    {
        if (_disposed || _localization is null) return;
        RefreshDetailsHeaders();
        var catalog = ThumbnailStrings;
        foreach (var tile in _tiles.Values) tile.SetDisplayCatalog(catalog);
        foreach (var folder in _filter.VisibleItems.OfType<FolderTile>()) folder.RefreshMetadata();
        foreach (var omt in _omtTiles.Values) omt.RefreshMetadata();
        _folders.SetRootLabel(RootLabel());
        RefreshModelShapeCaptions();
    }

    /// <summary>Switches only the focused preview implementation; checked exports and the source snapshot are retained.</summary>
    /// <param name="sender">The native preview-mode selector.</param><param name="args">The committed selection change.</param>
    private void OnPreviewModeChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_disposed) return;
        RefreshExportPresentation();
        if (_preview.Visibility == Visibility.Visible && _focused is { } entry)
            Track(PreviewAsync(entry));
    }

    private void OnExportControlsToggled(object sender, RoutedEventArgs args) => RefreshExportPresentation();

    /// <summary>Gives the byte grid room while keeping the same export controls and active job feedback.</summary>
    private void RefreshExportPresentation()
    {
        var inspectingContents = _showingAssets is true && IsContentsMode;
        _showExportControls.Visibility = inspectingContents ? Visibility.Visible : Visibility.Collapsed;
        var showControls = !inspectingContents || _showExportControls.IsChecked == true;
        _exportControls.Visibility = showControls ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Reports shared image or text/hex preview failures through the existing application diagnostics.</summary>
    /// <param name="sender">The retained shared preview.</param><param name="error">The current conversion, read or retirement failure.</param>
    private void OnContentFailed(object? sender, Exception error)
    {
        if (!_disposed) _workflowContext?.Window.ReportFailure(nameof(ArchiveTab), error);
    }

    /// <summary>Switches metadata/preview presentation without changing the catalog or selected export identities.</summary>
    /// <param name="view">Files, Models, Textures or Audio select one browser projection. Data uses the archive inspector.</param>
    /// <remarks>Each destination retains its expansion choice for this pane's lifetime. Expanding properties never retires the central preview.</remarks>
    public void ShowView(string view)
    {
        var showAssets = view != "data";
        if (view == "assets") view = "Files";
        var changingView = showAssets && _assetViews.Current != view;
        if (_showingAssets == showAssets && !changingView) return;
        if (changingView)
        {
            if (_focused is not null) _focusByView[_assetViews.Current] = _focused;
            _updatingSelection = true;
            try { _assetViews.Select(view); }
            finally { _updatingSelection = false; }
            _focused = null;
            RefreshFocusedHeading();
            _details.Clear();
            SetModelAnimationContext(null, null);
            SetModelShapeContext(null, null);
            ClearPreview();
        }
        if (_showingAssets is true) _assetsDetailsExpanded = _detailsPanel.IsExpanded;
        else if (_showingAssets is false) _dataDetailsExpanded = _detailsPanel.IsExpanded;
        _showingAssets = showAssets;
        MountArchiveVariant(showAssets);
        _folders.SetAssetsActive(showAssets);
        UpdateTools();
        OnLocationChanged();
        var visibility = showAssets ? Visibility.Visible : Visibility.Collapsed;
        _preview.Visibility = visibility;
        RefreshExportPresentation();
        _detailsPanel.IsExpanded = showAssets ? _assetsDetailsExpanded : _dataDetailsExpanded;
        _detailsRow.Height = showAssets ? GridLength.Auto : new GridLength(2, GridUnitType.Star);
        _details.MaxHeight = showAssets ? 160 : double.PositiveInfinity;
        _previewRow.Height = visibility == Visibility.Visible
            ? new GridLength(3, GridUnitType.Star) : GridLength.Auto;
        if (!showAssets) ClearPreview(preserveContents: true);
        else if (changingView && _focusByView.TryGetValue(view, out var previous) &&
                 VisibleTile(previous) is { } tile)
            _gallery.ItemsView.SelectedItem = tile;
        else if (_focused is { } entry)
        {
            if (IsContentsMode && ReferenceEquals(_contentEntry, entry))
            {
                _contents.Visibility = Visibility.Visible;
                _contents.SetPresentationActive(true);
                UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.ContentsReady");
            }
            else Track(PreviewAsync(entry));
        }
    }

    private void UpdateTools()
    {
        var view = _assetViews.Current;
        // Preserve the dedicated folder workflows for shape inspection, recovery and batch conversion.
        var available = _showingAssets == true && _workspace?.Archive is null && view != "Files";
        _tools.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        if (!available) return;
        UiText.Bind(_tools, ContentControl.ContentProperty, "Assets.Tools." + view);
        AutomationProperties.SetAutomationId(_tools, "Explore.assets." + view + ".Tools");
    }

    private void MountArchiveVariant(bool showAssets)
    {
        if (_archiveData is not { } data) return;
        _archiveBrowser.Visibility = showAssets ? Visibility.Visible : Visibility.Collapsed;
        data.View.Visibility = showAssets ? Visibility.Collapsed : Visibility.Visible;
        Track(data.SetPresentationActiveAsync(!showAssets && _catalogActivity.IsActive));
    }

    private void OnArchivePresentationActive()
    {
        EnsureFolderCatalog();
        if (_archiveData is { } data && _showingAssets == false)
            Track(data.SetPresentationActiveAsync(true));
    }

    private void OnArchivePresentationInactive()
    {
        SuspendCatalogDiscovery();
        if (!_disposed && _archiveData is { } data)
            Track(data.SetPresentationActiveAsync(false));
    }

    /// <summary>Applies centralized text and stable UI automation identity to an action.</summary>
    private static void ConfigureButton(Button button, string textKey, string automationId, RoutedEventHandler handler)
    {
        UiText.Bind(button, ContentControl.ContentProperty, textKey);
        UiText.Bind(button, AutomationProperties.NameProperty, textKey);
        AutomationProperties.SetAutomationId(button, automationId);
        button.Click += handler;
    }

    /// <summary>Retains asynchronous handlers and their completed failures until owned shutdown observes them.</summary>
    private void Track(Task task)
    {
        _pending.RemoveAll(item => item.IsCompletedSuccessfully);
        _pending.Add(task);
    }

    /// <summary>Retires prior discovery immediately and publishes archives without scanning loose files until shown.</summary>
    private void OnSourceChanged(object? sender, EventArgs args)
    {
        if (_disposed) return;
        ResetModelExportSource();
        UpdateTools();
        SuspendCatalogDiscovery();
        _catalogWork = null;
        _catalogFailed = false;
        _catalogSnapshot = _workspace?.Session.Current;
        var archive = _catalogSnapshot?.Source as IArchiveAssetSource;
        if (_archiveData is { } data) Track(data.SetSourceAsync(_catalogSnapshot));
        SetCatalog(archive switch
        {
            InstallShieldAssetSource cabinet => AssetBrowserCatalog.FromCabinet(_catalogSnapshot!, cabinet),
            not null => AssetBrowserCatalog.FromArchive(archive),
            _ => null
        });
        var folder = _catalogSnapshot?.Source is FolderAssetSource;
        _readableOnly.Visibility = folder ? Visibility.Collapsed : Visibility.Visible;
        EnsureFolderCatalog();
        RefreshExportControls();
    }

    /// <summary>Adopts one completed metadata projection without taking ownership away from the window snapshot.</summary>
    /// <param name="catalog">The complete archive or folder catalog, or null while discovery is pending.</param>
    private void SetCatalog(AssetBrowserCatalog? catalog)
    {
        RetireThumbnails();
        SetModelAnimationContext(null, null);
        SetModelShapeContext(null, null);
        ClearPreview();
        if (_selection is not null) _selection.Changed -= OnChecksChanged;
        _selection = null;
        _source = catalog;
        var cabinet = catalog?.CabinetOmt;
        _expandCabinetExports.Visibility = cabinet is null ? Visibility.Collapsed : Visibility.Visible;
        var listed = catalog is not null && (cabinet is not null || _catalogSnapshot is not null) ? catalog.Catalog : [];
        var root = _folders.Build(listed, cabinet is not null, RootLabel());
        if (catalog is not null && cabinet is null && _catalogSnapshot is { } snapshot)
        {
            _selection = new AssetCheckSelection<object>(snapshot, [root],
                ArchiveFolderNavigation.ChildrenOf, ArchiveFolderNavigation.IdentityOf);
            _selection.Changed += OnChecksChanged;
        }
        _focused = null;
        RefreshFocusedHeading();
        _focusByView.Clear();
        _details.Clear();
        _updatingSelection = true;
        try
        {
            _gallery.ItemsView.SelectedItem = null;
            _tiles.Clear();
            _omtTiles.Clear();
            if (catalog is not null && (_selection is not null || cabinet is not null))
                AddTiles(catalog.Catalog);
            _filter.ReplaceItems(ArrangedTiles());
            _assetViews.SetEntries(_tiles.Keys, newSource: true);
            _folders.SetEntries(catalog is not null, _selection);
        }
        finally { _updatingSelection = false; }
        ApplyFilter();
    }

    private void AddTiles(IEnumerable<ArchiveCatalogEntry> entries)
    {
        var thumbnailStrings = _localization is null ? null : ThumbnailStrings;
        var cabinet = _source?.CabinetOmt;
        foreach (var entry in entries)
        {
            if (_tiles.ContainsKey(entry)) continue;
            var name = Path.GetFileName(entry.OriginalPath);
            var displayName = name.Length > 0 ? name : Path.GetFileName(entry.ExportPath);
            var tile = cabinet is null
                ? new ArchiveGalleryItem(entry, _selection!, CurrentSelectionSnapshot, thumbnailStrings!)
                    { Reference = entry.Reference, DisplayName = displayName }
                : new ArchiveGalleryItem(entry, cabinet, CurrentSelectionSnapshot, thumbnailStrings!, UpdateSelectionStatus)
                    { Reference = entry.Reference, DisplayName = displayName };
            _tiles.Add(entry, tile);
            if (!tile.IsContainer) continue;
            var action = ArchiveAssetViews.OmtAction(entry, cabinet);
            if (action != OmtBrowserAction.None)
                _omtTiles.Add(entry, new OmtTile(tile, action) { DisplayName = displayName });
        }
    }

    /// <summary>Starts at most one discovery for an active Files pane, retaining completed catalogs across navigation.</summary>
    private void EnsureFolderCatalog()
    {
        if (_disposed || !_catalogActivity.IsActive || _source is not null || _catalogWork is not null ||
            _catalogFailed || _catalogSnapshot is not { Source: FolderAssetSource folder } snapshot ||
            _workspace?.Session.IsCurrent(snapshot) != true) return;
        Track(LoadFolderCatalogAsync(snapshot, folder));
    }

    /// <summary>Cancels hidden discovery without discarding a completed catalog, focus or export checks.</summary>
    private void SuspendCatalogDiscovery()
    {
        try { _catalogWork?.Cancel(); }
        catch (Exception error) { _workflowContext?.Window.ReportFailure(nameof(ArchiveTab), error); }
    }

    /// <summary>Builds folder metadata away from the UI thread under the exact window-owned source lease.</summary>
    /// <param name="snapshot">The source generation captured before background enumeration starts.</param>
    /// <param name="folder">The original folder source, never an archive wrapper or a second source owner.</param>
    /// <returns>Completion after publication or cancellation and source-lease retirement.</returns>
    private async Task LoadFolderCatalogAsync(BrowserSnapshot snapshot, FolderAssetSource folder)
    {
        using var work = CancellationTokenSource.CreateLinkedTokenSource(snapshot.CancellationToken);
        _catalogWork = work;
        var token = work.Token;
        var canceled = false;
        UiText.Bind(_summary, TextBlock.TextProperty, "Files.Loading");
        try
        {
            // Keep a failed final-lease release reachable after the workspace root has retired.
            await using var lease = _previewInputs.Own(snapshot.AcquireLease())!;
            var catalog = await Task.Run(() => AssetBrowserCatalog.CreateFolderAsync(folder, token), token);
            token.ThrowIfCancellationRequested();
            if (!_disposed && ReferenceEquals(snapshot, _catalogSnapshot) && _workspace?.Session.IsCurrent(snapshot) == true)
                SetCatalog(catalog);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { canceled = true; }
        catch (Exception error)
        {
            if (!_disposed && ReferenceEquals(snapshot, _catalogSnapshot) && _workspace?.Session.IsCurrent(snapshot) == true)
            {
                _catalogFailed = true;
                UiText.Bind(_summary, TextBlock.TextProperty, "Files.LoadFailed", error.Message);
                _workflowContext?.Window.ReportFailure(nameof(ArchiveTab), error);
            }
        }
        finally
        {
            if (ReferenceEquals(_catalogWork, work)) _catalogWork = null;
        }
        // A quick return can activate the pane before the canceled worker finishes retiring.
        if (canceled && !_disposed && ReferenceEquals(snapshot, _catalogSnapshot)) EnsureFolderCatalog();
    }

    /// <summary>Uses the window's existing source opening; identical catalog IDs do not authorize a stale callback.</summary>
    private BrowserSnapshot? CurrentSelectionSnapshot()
    {
        var snapshot = _workspace?.Session.Current;
        return !_disposed && snapshot is not null && !snapshot.CancellationToken.IsCancellationRequested &&
               ReferenceEquals(snapshot, _source?.CabinetOmt?.Snapshot ?? _selection?.Snapshot) &&
               ReferenceEquals(snapshot.Source, _source?.Source)
            ? snapshot : null;
    }

    /// <summary>Refreshes only changed native check bindings after the existing owner commits one coherent batch.</summary>
    /// <param name="sender">The current source's fixed catalog selection.</param><param name="args">Its final changed node states.</param>
    private void OnChecksChanged(object? sender, AssetChecksChangedEventArgs<object> args)
    {
        if (_disposed || !ReferenceEquals(sender, _selection)) return;
        foreach (var change in args.Changes)
            if (change.Node is ArchiveCatalogEntry entry && _tiles.TryGetValue(entry, out var tile)) tile.RefreshChecks();
        UpdateSelectionStatus();
    }

    /// <summary>Applies native search input through the shared retained projection.</summary>
    /// <param name="sender">The common browser toolbar.</param><param name="args">The changed query.</param>
    private void OnSearchTextChanged(object sender, TextChangedEventArgs args) => ApplyFilter();

    /// <summary>Combines domain checkbox predicates with the same search projection.</summary>
    /// <param name="sender">One contextual archive filter.</param><param name="args">Its new native check state.</param>
    private void OnFilterChanged(object sender, RoutedEventArgs args) => ApplyFilter();

    /// <summary>Refreshes visibility without changing the existing export-check owner or focused preview.</summary>
    /// <param name="sender">The retained kind-selection model.</param>
    /// <param name="args">The completed selection change.</param>
    private void OnAssetTypesChanged(object? sender, EventArgs args)
    {
        if (!_updatingSelection) ApplyFilter();
    }

    private void OnLocationChanged()
    {
        ++_cabinetLocationRequest;
        if (!ReferenceEquals(_listedFolders, _folders.ListedFolders))
        {
            var wasUpdating = _updatingSelection;
            _updatingSelection = true;
            try { _filter.ReplaceItems(ArrangedTiles()); }
            finally { _updatingSelection = wasUpdating; }
        }
        ApplyFilter();
    }

    /// <summary>Filters existing tile objects while retaining hidden checks, focused preview and the shared layout state.</summary>
    private void ApplyFilter()
    {
        if (_disposed) return;
        var readableOnly = _readableOnly.IsChecked == true;
        var renamedOnly = _renamedOnly.IsChecked == true;
        bool MatchesScope(ArchiveCatalogEntry entry) => _folders.Contains(entry) &&
            (!readableOnly || entry.CanRead) && (!renamedOnly || entry.HasConflictingPath);
        _updatingSelection = true;
        try
        {
            var folders = _typeFilters.IncludeFolders;
            _filter.SetFilter(_results.Search.Text, tile => tile switch
            {
                FolderTile => folders,
                OmtTile omt => _assetViews.IncludesOmtAction(omt.Action, folders) && MatchesScope(omt.File.Entry),
                ArchiveGalleryItem file => _assetViews.Types.IsSelected(file.KindId) && MatchesScope(file.Entry),
                _ => false
            });
            _gallery.ItemsView.SelectedItem = _focused is { } entry ? VisibleTile(entry) : null;
        }
        finally { _updatingSelection = false; }
        UpdateSelectionStatus();
    }

    private ThumbnailTile? VisibleTile(ArchiveCatalogEntry entry)
    {
        ThumbnailTile? tile = _assetViews.Current != "Files" && _omtTiles.TryGetValue(entry, out var omt)
            ? omt : _tiles.GetValueOrDefault(entry);
        return tile is not null && _filter.VisibleItems.Contains(tile) ? tile : null;
    }

    /// <summary>Checks the visible original records in one batch, or clears them when all are checked.</summary>
    private void ToggleVisible()
    {
        if (CurrentSelectionSnapshot() is not { } snapshot)
        {
            UpdateSelectionStatus();
            return;
        }
        var visible = _filter.VisibleItems.OfType<ArchiveGalleryItem>().ToArray();
        var check = !visible.All(tile => tile.IsChecked);
        if (_source?.CabinetOmt is { } cabinet)
        {
            if (check) cabinet.CheckVisible(visible.Select(tile => tile.Entry));
            else foreach (var tile in visible) cabinet.SetChecked(tile.Entry, false);
            RefreshCabinetChecks();
        }
        else _selection!.Apply(snapshot,
            visible.Select(tile => new AssetCheckChange<object>(tile.Entry, check)));
        UpdateSelectionStatus();
    }

    /// <summary>The items in the chosen order; catalog order while no sort is chosen.</summary>
    private IEnumerable<ThumbnailTile> ArrangedTiles()
    {
        _listedFolders = _folders.ListedFolders;
        return _listedFolders.OrderBy(folder => folder.Name, StringComparer.OrdinalIgnoreCase)
            .Select(folder => (ThumbnailTile)new FolderTile(folder, _localization!.Language) { DisplayName = folder.Name })
            .Concat(_omtTiles.Values.OrderBy(tile => tile.DisplayName, StringComparer.OrdinalIgnoreCase))
            .Concat(ArrangedFiles());
    }

    private IEnumerable<ArchiveGalleryItem> ArrangedFiles()
    {
        IEnumerable<ArchiveGalleryItem> tiles = _tiles.Values;
        if (_sort.ColumnId is not { } column) return tiles;
        var ordered = column switch
        {
            "type" => tiles.OrderBy(tile => Path.GetExtension(tile.Entry.OriginalPath), StringComparer.OrdinalIgnoreCase)
                .ThenBy(tile => tile.DisplayName, StringComparer.OrdinalIgnoreCase),
            "details" => tiles.OrderBy(tile => tile.Entry.OriginalPath, StringComparer.OrdinalIgnoreCase)
                .ThenBy(tile => tile.Entry.Reference.Path, StringComparer.OrdinalIgnoreCase),
            "size" => tiles.OrderBy(tile => tile.Entry.Length),
            _ => tiles.OrderBy(tile => tile.DisplayName, StringComparer.OrdinalIgnoreCase)
        };
        return _sort.Ascending ? ordered : ordered.Reverse();
    }

    private void RefreshDetailsHeaders()
    {
        var catalog = ThumbnailStrings;
        _detailsTable.RefreshHeaders(catalog.GetString("Archive.Sort.Name"),
            catalog.GetString("Archive.Sort.Details"), catalog.GetString("Archive.Sort.Size"), _sort);
    }

    private void Arrange(TableSort sort)
    {
        _sort = sort;
        RefreshDetailsHeaders();
        _updatingSelection = true;
        try { _filter.ReplaceItems(ArrangedTiles()); }
        finally { _updatingSelection = false; }
        ApplyFilter();
    }

    private void CheckFolderContents()
    {
        if (CurrentSelectionSnapshot() is not { } snapshot) return;
        if (_source?.CabinetOmt is { } cabinet)
            Track(DiscoverCabinetScopeAsync(cabinet, _folders.CurrentScope));
        else _selection!.Apply(snapshot, _tiles.Keys.Where(_folders.ContainsDescendant)
                .Select(entry => new AssetCheckChange<object>(entry, true)));
    }

    private bool ContainsCheckableEntry(ArchiveCatalogEntry entry) =>
        _source?.CabinetOmt?.Contains(entry) ?? _selection?.ContainsNode(entry) == true;

    private int CheckedCount => _source?.CabinetOmt?.CheckedCount ?? _selection?.SelectedCount ?? 0;

    private IReadOnlyList<AssetReference> CaptureChecked(BrowserSnapshot snapshot) =>
        _source?.CabinetOmt?.CaptureChecked() ?? _selection!.CaptureSelected(snapshot);

    private void RefreshCabinetChecks()
    {
        foreach (var tile in _tiles.Values) tile.RefreshChecks();
        UpdateSelectionStatus();
    }

    private async Task DiscoverCabinetScopeAsync(CabinetOmtCatalog cabinet, string scope)
    {
        UiText.Bind(_summary, TextBlock.TextProperty, "Archive.DiscoveringOmt");
        try
        {
            await cabinet.SelectContentsAsync(scope, cabinet.Snapshot.CancellationToken);
        }
        catch (OperationCanceledException) when (cabinet.Snapshot.CancellationToken.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException)
        {
            if (ReferenceEquals(cabinet.Snapshot, CurrentSelectionSnapshot()))
                UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.OmtOpenFailed", error.Message);
        }
        finally
        {
            if (ReferenceEquals(cabinet.Snapshot, CurrentSelectionSnapshot())) RefreshCabinetChecks();
        }
    }

    private async Task OpenCabinetContainerAsync(ArchiveCatalogEntry entry)
    {
        if (_showingAssets is not true || _source?.CabinetOmt is not { } cabinet ||
            CurrentSelectionSnapshot() is not { } snapshot || !cabinet.CanOpenContainer(entry)) return;
        var request = ++_cabinetLocationRequest;
        UiText.Bind(_summary, TextBlock.TextProperty, "Archive.DiscoveringOmt");
        try
        {
            var files = await cabinet.OpenContainerAsync(entry, snapshot.CancellationToken);
            if (!IsCurrentRequest()) return;
            AddTiles(files);
            _listedFolders = null;
            _assetViews.SetEntries(_tiles.Keys, newSource: false);
            _folders.ShowArchive(entry);
        }
        catch (OperationCanceledException) when (snapshot.CancellationToken.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException)
        {
            if (IsCurrentRequest())
                UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.OmtOpenFailed", error.Message);
        }
        finally
        {
            if (IsCurrentRequest()) UpdateSelectionStatus();
        }

        bool IsCurrentRequest() => request == _cabinetLocationRequest &&
            ReferenceEquals(snapshot, CurrentSelectionSnapshot());
    }

    private void OnItemActivated(object? sender, ThumbnailTile tile)
    {
        if (_disposed || CurrentSelectionSnapshot() is null || !_filter.VisibleItems.Contains(tile)) return;
        if (tile is FolderTile folder) _folders.OpenLocation(folder.Folder);
        else if (tile is OmtTile { Action: OmtBrowserAction.OpenContainer } omt) _folders.OpenLocation(omt.File.Entry);
        else if (tile is ArchiveGalleryItem item && _source?.CabinetOmt?.CanOpenContainer(item.Entry) == true)
            _folders.OpenLocation(item.Entry);
    }

    /// <summary>Uses native keyboard or pointer row selection only for preview focus; checks have a separate binding.</summary>
    /// <param name="sender">The shared gallery's native single-selection surface.</param><param name="args">Its selection notification.</param>
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_disposed || _updatingSelection || _filter.IsUpdating || CurrentSelectionSnapshot() is null) return;
        var tile = _gallery.ItemsView.SelectedItem switch
        {
            ArchiveGalleryItem file => file,
            OmtTile { Action: OmtBrowserAction.ChooseShape } omt => omt.File,
            _ => null
        };
        if (tile is null || !_tiles.TryGetValue(tile.Entry, out var current) || !ReferenceEquals(current, tile)) return;
        Focus(tile.Entry);
    }

    /// <summary>Adds exact archive record automation identity while the shared control supplies accessible metadata and recycling.</summary>
    /// <param name="sender">The retained native gallery.</param><param name="args">The current or recycled container.</param>
    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue) args.ItemContainer.ClearValue(AutomationProperties.AutomationIdProperty);
        else if (!_disposed && args.Item is ArchiveGalleryItem tile && _tiles.TryGetValue(tile.Entry, out var current) &&
                 ReferenceEquals(current, tile))
            AutomationProperties.SetAutomationId(args.ItemContainer, "Archive." + tile.Entry.Reference.Path);
    }

    /// <summary>Queues bounded artwork and media metadata only for a realized record in the current source snapshot.</summary>
    /// <param name="sender">The retained shared gallery.</param>
    /// <param name="tile">The realized tile whose source identity must still belong to this catalog.</param>
    private async void OnThumbnailRequested(object? sender, ThumbnailTile tile)
    {
        if (_disposed || tile is not ArchiveGalleryItem item || !item.CanRequestThumbnail ||
            CurrentSelectionSnapshot() is not { } snapshot ||
            (ReferenceEquals(snapshot, _thumbnailScaleSnapshot) &&
             (!_thumbnailScaleRefresh.IsCompleted || !_thumbnailRetirement.IsCompletedSuccessfully)) ||
            !_tiles.TryGetValue(item.Entry, out var current) || !ReferenceEquals(current, item)) return;
        try
        {
            var loader = _thumbnails ?? await CreateThumbnailLoaderAsync(snapshot);
            loader.Request(item);
        }
        catch (Exception error)
        {
            if (!_disposed && ReferenceEquals(snapshot, CurrentSelectionSnapshot()))
                UiText.SetValue(_previewStatus, TextBlock.TextProperty, error.Message);
        }
    }

    /// <summary>Creates bounded workers borrowing one explicitly retained archive source.</summary>
    /// <param name="snapshot">The exact current catalog snapshot captured before loader construction.</param>
    /// <returns>A newly configured loader that never waits for an older source's worker on the UI thread.</returns>
    /// <exception cref="InvalidOperationException">The supplied source no longer owns this archive catalog.</exception>
    private async ValueTask<ThumbnailLoader<AssetReference>> CreateThumbnailLoaderAsync(BrowserSnapshot snapshot)
    {
        if (!ReferenceEquals(snapshot, CurrentSelectionSnapshot()) || _source is not { } source ||
            !ReferenceEquals(snapshot.Source, source.Source))
            throw new InvalidOperationException("The thumbnail source is no longer the current catalog.");
        BrowserLease? lease = snapshot.AcquireLease();
        ThumbnailLoader<AssetReference>? loader = null;
        ArchiveThumbnailProducer? producer = null;
        try
        {
            var scale = _gallery.ThumbnailScale;
            producer = new ArchiveThumbnailProducer(source, _thumbnailCache!, Workflow.MediaDecoders, snapshot,
                ThumbnailGallery.FileArtworkPixels(scale));
            loader = new ThumbnailLoader<AssetReference>(DispatcherQueue,
                Math.Max(1, (int)Math.Round(ThumbnailGallery.ThumbnailCellDips * scale)), scale,
                decoderOwner: producer, inputOwner: lease);
            var decode = producer.ProduceAsync;
            var selectWorkClass = producer.SelectWorkClass;
            var pictureMediaFallback = producer.ProducePictureMediaFallbackAsync;
            producer = null;
            lease = null;
            // A new loader opens immediately. The asynchronous producer covers the worker's entire source access.
            await loader.BeginContentSessionAsync(decode, selectWorkClass, pictureMediaFallback, snapshot.CancellationToken);
            _thumbnails = loader;
            _thumbnailScale = scale;
            return loader;
        }
        catch
        {
            IAsyncDisposable owner = loader is not null ? loader :
                new MediaInputOwner(producer is null ? [lease!] : [producer, lease!]);
            BeginThumbnailRetirement(_thumbnailInputs.Own(owner)!);
            throw;
        }
    }

    /// <summary>Detaches a source immediately while its workers drain asynchronously under the captured lease.</summary>
    private void RetireThumbnails()
    {
        var cleanup = _thumbnailInputs.Own(_thumbnails);
        _thumbnails = null;
        if (cleanup is not null) BeginThumbnailRetirement(cleanup);
    }

    /// <summary>Rebinds artwork at the gallery's current pixel scale without replacing catalog rows.</summary>
    private void OnThumbnailScaleChanged(object? sender, EventArgs args)
    {
        if (_disposed || CurrentSelectionSnapshot() is not { } snapshot || !_thumbnailScaleRefresh.IsCompleted ||
            (_thumbnails is not null && _thumbnailScale == _gallery.ThumbnailScale))
        {
            return;
        }
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _thumbnailScaleSnapshot = snapshot;
        _thumbnailScaleRefresh = completion.Task;
        Track(completion.Task);
        _ = RefreshThumbnailScaleAsync(snapshot, completion);
    }

    /// <summary>Waits for the old worker before requesting only current realized occurrences.</summary>
    private async Task RefreshThumbnailScaleAsync(BrowserSnapshot snapshot, TaskCompletionSource completion)
    {
        try
        {
            var rows = _tiles.Values.ToArray();
            RetireThumbnails();
            var retirement = _thumbnailRetirement;
            foreach (var row in rows)
            {
                if (_disposed || !ReferenceEquals(snapshot, CurrentSelectionSnapshot()))
                {
                    break;
                }
                row.Reset();
            }
            await retirement;
            foreach (var row in rows)
            {
                if (_disposed || !ReferenceEquals(snapshot, CurrentSelectionSnapshot()))
                {
                    break;
                }
                if (row.IsRealized && row.CanRequestThumbnail &&
                    _tiles.TryGetValue(row.Entry, out var current) && ReferenceEquals(row, current))
                {
                    var loader = _thumbnails ?? await CreateThumbnailLoaderAsync(snapshot);
                    loader.Request(row);
                }
            }
            completion.TrySetResult();
            if (!_disposed && _thumbnails is not null && _thumbnailScale != _gallery.ThumbnailScale)
            {
                OnThumbnailScaleChanged(_gallery, EventArgs.Empty);
            }
        }
        catch (Exception error)
        {
            // This marker joins UI work; failed owners remain in the separate retirement barrier.
            completion.TrySetResult();
            if (!_disposed && ReferenceEquals(snapshot, CurrentSelectionSnapshot()))
            {
                try { UiText.SetValue(_previewStatus, TextBlock.TextProperty, error.Message); }
                catch (Exception reportingFailure) { System.Diagnostics.Debug.WriteLine(reportingFailure); }
            }
        }
    }

    /// <summary>Publishes the first drain before callbacks can reenter source replacement or shutdown.</summary>
    /// <param name="cleanup">The Shared handle retaining one detached loader or ordered unstarted producer and source.</param>
    private void BeginThumbnailRetirement(IAsyncDisposable cleanup)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _thumbnailRetirement = Task.WhenAll(_thumbnailRetirement, completion.Task);
        _ = CompleteThumbnailRetirementAsync(cleanup, completion);
    }

    /// <summary>Observes initial cleanup while Shared retains any unfinished owner for explicit retry.</summary>
    /// <param name="cleanup">The already registered owner, detached from current presentation.</param>
    /// <param name="completion">The marker already joined into this pane's source-retirement barrier.</param>
    /// <returns>Completion after the original cleanup outcome has been published.</returns>
    private static async Task CompleteThumbnailRetirementAsync(IAsyncDisposable cleanup, TaskCompletionSource completion)
    {
        try { await cleanup.DisposeAsync(); completion.SetResult(); }
        catch (Exception failure) { completion.SetException(failure); }
    }

    /// <summary>Drains initial attempts before retrying detached owners without touching the current source's loader.</summary>
    /// <returns>Completion after the current detached inputs retire; failures retain their original owners.</returns>
    /// <remarks>Shared refuses source release after a failed worker drain. Successful retries clear only the
    /// current drain barrier; the pane's original shutdown task and its diagnostic remain unchanged.</remarks>
    private async Task RetryThumbnailInputsAsync()
    {
        Task retirement;
        do
        {
            retirement = _thumbnailRetirement;
            await retirement.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext |
                                            ConfigureAwaitOptions.SuppressThrowing);
            await _thumbnailInputs.RetryFailedAsync();
        } while (!ReferenceEquals(retirement, _thumbnailRetirement));
        _thumbnailRetirement = Task.CompletedTask;
    }

    /// <summary>Shows selected counts independently of the current filter or focused preview row.</summary>
    /// <summary>The tree's root and the breadcrumb's first step: the opened folder's or file's name.</summary>
    private string RootLabel()
    {
        var path = _workspace?.SourcePath;
        var name = string.IsNullOrEmpty(path) ? null : Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return string.IsNullOrEmpty(name) ? _localization?.Language.Catalog.GetString("Archive.AllFolders") ?? string.Empty : name;
    }

    private void UpdateSelectionStatus()
    {
        var count = CheckedCount;
        var shown = 0;
        var containers = 0;
        var checkedVisible = 0;
        foreach (var tile in _filter.VisibleItems)
        {
            if (tile is OmtTile) containers++;
            if (tile is not ArchiveGalleryItem file) continue;
            shown++;
            if (file.IsChecked) checkedVisible++;
        }
        // A tab/filter change must not replace discovery progress or a failed read with "0 of 0".
        if (_source is not null || (_catalogWork is null && !_catalogFailed))
            UiText.Bind(_summary, TextBlock.TextProperty, "Archive.Counts", shown + containers, _tiles.Count);
        UiText.Bind(_results.CheckedStatus, TextBlock.TextProperty, "Archive.CheckedCount", count);
        _results.SelectVisible.IsChecked = checkedVisible == 0 ? false : checkedVisible == shown ? true : null;
        _results.SelectVisible.IsEnabled = !_disposed && shown > 0 && CurrentSelectionSnapshot() is not null;
        _export.IsEnabled = !_disposed && count > 0 && !_exportActions.IsBusy && _exportJobs?.IsRunning != true;
        RefreshFocusedExport();
        RefreshDisplayedImageExport();
        RefreshModelExportControls();
    }

    /// <summary>Shows original identity and its planned export destination before attempting any preview.</summary>
    /// <param name="entry">The exact current catalog occurrence, independent of checked exports and visibility filters.</param>
    private void Focus(ArchiveCatalogEntry entry)
    {
        if (CurrentSelectionSnapshot() is not { } snapshot || !ContainsCheckableEntry(entry) ||
            ReferenceEquals(_focused, entry)) return;
        _focused = entry;
        RefreshFocusedHeading();
        SetModelShapeContext(entry, snapshot);
        _details.UseSharedCatalog = false;
        _details.SetDocument(ArchiveDetailsPresentation.Create(entry, snapshot, snapshot.Generation),
            sourceCancellation: snapshot.CancellationToken);
        if (_preview.Visibility == Visibility.Visible) Track(PreviewAsync(entry));
        else ClearPreview();
    }

    private void RefreshFocusedHeading()
    {
        _previewHeading.Visibility = _focused is null ? Visibility.Collapsed : Visibility.Visible;
        if (_focused is { } entry)
        {
            UiText.Bind(_previewKind, TextBlock.TextProperty, "ArchiveRecords.Kind." + ArchiveAssetTypeHints.GetKindId(entry));
            var title = entry.OmtEntry?.Name ?? Path.GetFileName(entry.OriginalPath.Replace('\\', '/'));
            UiText.SetValue(_previewTitle, TextBlock.TextProperty,
                string.IsNullOrEmpty(title) ? Path.GetFileName(entry.ExportPath) : title);
            UiText.Bind(_previewFacts, TextBlock.TextProperty, "Archive.Details.Bytes", entry.Length);
        }
        RefreshFocusedExport();
    }

    private void RefreshFocusedExport()
    {
        var available = !_disposed && _focused is { CanRead: true } entry &&
                        CurrentSelectionSnapshot() is not null && ContainsCheckableEntry(entry);
        _extractFocused.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        _extractFocused.IsEnabled = available && !_exportActions.IsBusy && _exportJobs?.IsRunning != true &&
                                    _imageExportJobs?.IsRunning != true && _modelExportJobs?.IsRunning != true;
    }

    /// <summary>Cancels obsolete reads, hides contextual image controls and releases preview state without affecting export selection.</summary>
    /// <param name="preserveContents">Retains the text/hex page while Data hides the same selected record; source or focus replacement retires it.</param>
    private void ClearPreview(bool preserveContents = false)
    {
        _previewVersion++;
        _playbackFailed = false;
        try { _previewWork?.Cancel(); }
        finally
        {
            try { ReleaseWavePreview(); }
            finally
            {
                _contents.SetPresentationActive(false);
                _contents.Visibility = Visibility.Collapsed;
                if (!preserveContents)
                {
                    _contentEntry = null;
                    Track(_contents.ClearAsync());
                }
                try { ClearImagePreview(); }
                finally
                {
                    DismissModelShapeControls();
                    try { ClearModelPreview(); }
                    finally { UiText.SetValue(_previewStatus, TextBlock.TextProperty, string.Empty); }
                }
            }
        }
    }

    /// <summary>Cancels selected frame/mip work and retires its input after all admitted readers drain.</summary>
    private void ClearImagePreview()
    {
        _displayedImage = null;
        RefreshDisplayedImageExport();
        _imageSubresourceRevision++;
        try { _imageSubresourceJob.Cancel(); }
        finally
        {
            var input = _imageInput;
            _imageInput = null;
            if (input is not null)
            {
                _retiredImageInputs.Add(input);
                Track(RetireImageInputAsync(input));
            }
            _image.Visibility = Visibility.Collapsed;
            _imageHasFrames = false;
            _displayedFrameIndex = 0;
            _displayedMipLevel = 0;
            _image.Clear();
            Track(_image.ChannelUpdate);
            _imageDiagnostic.Visibility = Visibility.Collapsed;
            UiText.SetValue(_imageDiagnostic, TextBlock.TextProperty, string.Empty);
        }
    }

    /// <summary>Retains failed prerequisite owners for shutdown retry without giving them publication rights.</summary>
    /// <param name="input">The already detached materialized image and original source lease.</param>
    private async Task RetireImageInputAsync(ArchiveImagePreviewInput input)
    {
        await input.DisposeAsync();
        _retiredImageInputs.Remove(input);
    }

    /// <summary>Displays selected authored pixels and shared frame/mip controls without changing original-entry export.</summary>
    /// <param name="result">The decoded subresource and optional nonfatal discovery diagnostic.</param>
    /// <param name="preserveViewport">Retains the current channel, zoom and pan during an image subresource change.</param>
    private void ShowImagePreview(ArchivePreviewResult result, bool preserveViewport)
    {
        var image = result.Image ?? throw new InvalidOperationException("The archive image preview has no decoded pixels.");
        var entry = _focused;
        var snapshot = CurrentSelectionSnapshot();
        _displayedMipLevel = result.Level;
        _displayedFrameIndex = result.FrameIndex;
        _imageHasFrames = result.Frames?.FrameCount > 1;
        _restoringImageSelection = true;
        try
        {
            _image.SetSource(new DecodedImage(image.Width, image.Height, image.Rgba), preserveViewport);
            _image.SetMipLevels(result.Mips?.Levels.Select(level =>
                new ImageMipOption(level.Level, level.Width, level.Height)) ?? [], result.Level);
            _image.SetFrames(Enumerable.Range(0, result.Frames?.FrameCount ?? 0)
                .Select(index => new ImageFrameOption(index)), result.FrameIndex);
        }
        finally { _restoringImageSelection = false; }
        _image.Visibility = Visibility.Visible;
        CaptureDisplayedImage(image, result, entry, snapshot);
        UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.ImageReady", image.Width, image.Height);
        if (result.MipDiagnostic is { } diagnostic)
        {
            UiText.Bind(_imageDiagnostic, TextBlock.TextProperty, "Archive.MipUnavailable", diagnostic);
            _imageDiagnostic.Visibility = Visibility.Visible;
        }
        else if (result.FrameDiagnostic is { } frameDiagnostic)
        {
            UiText.Bind(_imageDiagnostic, TextBlock.TextProperty, "Archive.FramesUnavailable", frameDiagnostic);
            _imageDiagnostic.Visibility = Visibility.Visible;
        }
        else
        {
            _imageDiagnostic.Visibility = Visibility.Collapsed;
            UiText.SetValue(_imageDiagnostic, TextBlock.TextProperty, string.Empty);
        }
    }

    /// <summary>Captures both shared selectors into one latest-only request, independently of export checks.</summary>
    /// <param name="sender">The shared image control.</param><param name="selection">The changed frame or mip identity.</param>
    private void OnImageSubresourceChanged(object? sender, int selection)
    {
        if (_restoringImageSelection || _disposed || _imageInput is not { } input ||
            CurrentSelectionSnapshot() is not { } snapshot) return;
        Track(ChangeImageSubresourceAsync(input, snapshot, _image.SelectedMipLevel, _image.SelectedFrameIndex));
    }

    /// <summary>Publishes only the latest combined choice and restores both displayed selectors on failure.</summary>
    /// <param name="input">The immutable image owner retained through all selected-subresource reads.</param>
    /// <param name="snapshot">The existing source generation, used to reject obsolete results.</param>
    /// <param name="level">The authored level requested by the user.</param>
    /// <param name="frameIndex">The stored frame requested by the user.</param>
    private async Task ChangeImageSubresourceAsync(ArchiveImagePreviewInput input, BrowserSnapshot snapshot, int level, int frameIndex)
    {
        var revision = ++_imageSubresourceRevision;
        try
        {
            _image.SetLoading(true);
            await _imageSubresourceJob.RunOnContextAsync(token => input.ReadSubresourceAsync(level, frameIndex, token), result =>
            {
                if (!_disposed && revision == _imageSubresourceRevision && ReferenceEquals(input, _imageInput) &&
                    _workspace?.Session.IsCurrent(snapshot) == true && _image.SelectedMipLevel == level &&
                    _image.SelectedFrameIndex == frameIndex)
                    ShowImagePreview(result, preserveViewport: true);
            }, snapshot.CancellationToken);
        }
        catch (Exception error)
        {
            if (_disposed || revision != _imageSubresourceRevision || !ReferenceEquals(input, _imageInput) ||
                _workspace?.Session.IsCurrent(snapshot) != true) return;
            _image.SetLoading(false);
            _restoringImageSelection = true;
            try
            {
                if (_image.SelectedMipLevel != _displayedMipLevel) _image.SetMipLevel(_displayedMipLevel);
                if (_image.SelectedFrameIndex != _displayedFrameIndex) _image.SetFrame(_displayedFrameIndex);
            }
            finally { _restoringImageSelection = false; }
            UiText.Bind(_imageDiagnostic, TextBlock.TextProperty,
                _imageHasFrames ? "Archive.FramesUnavailable" : "Archive.MipUnavailable", error.Message);
            _imageDiagnostic.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Detaches the borrowed player before retiring the prepared file and its source lease.</summary>
    private void ReleaseWavePreview()
    {
        try { Track(RetirePlaybackAsync()); }
        finally
        {
            _playback.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Prepares an image, model or Windows-first media input under the shared session and original source lease.</summary>
    /// <param name="entry">The exact focused archive record; checks remain independent from preview.</param>
    /// <param name="preserveModelCamera">Retains the native camera when explicit animation options recompose this same model.</param>
    private async Task PreviewAsync(ArchiveCatalogEntry entry, bool preserveModelCamera = false)
    {
        var source = _source;
        var snapshot = CurrentSelectionSnapshot();
        if (source is null || snapshot is null || !ContainsCheckableEntry(entry)) return;
        SetModelAnimationContext(entry, snapshot);
        SetModelShapeContext(entry, snapshot);
        var modelCamera = CaptureModelAnimationCamera(preserveModelCamera);
        var modelOptions = _modelReaderOptions;
        var mediaDecoders = Workflow.MediaDecoders;
        ClearPreview();
        var version = _previewVersion;
        var lease = _workspace?.Session.AcquireCurrent();
        if (lease is null || !ReferenceEquals(lease.Snapshot.Source, source.Source) ||
            !ReferenceEquals(lease.Snapshot, snapshot) || !ReferenceEquals(source, _source))
        {
            if (lease is not null)
            {
                await RetirePreviewInputsAsync([lease], previewFailure: null);
            }
            return;
        }
        ArchiveEntryMaterialization? materialized = null;
        PreparedMediaInput? preparedMedia = null;
        ModelReadLifetime? modelReadLifetime = null;
        var sourceToken = snapshot.CancellationToken;
        using var work = CancellationTokenSource.CreateLinkedTokenSource(sourceToken);
        _previewWork = work;
        var token = work.Token;
        Exception? previewFailure = null;
        var preparingCurrentInput = false;
        try
        {
            // Retry only earlier failed inputs, before any work for this captured preview starts.
            await _previewInputs.RetryFailedAsync();
            token.ThrowIfCancellationRequested();
            if (_disposed || version != _previewVersion || !ReferenceEquals(source, _source) ||
                _workspace?.Session.IsCurrent(snapshot) != true)
            {
                return;
            }
            preparingCurrentInput = true;
            if (IsContentsMode)
            {
                if (!entry.CanRead)
                { UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.ContentsLimit"); return; }
                token.ThrowIfCancellationRequested();
                var reader = new AssetContentReader(lease, entry.Reference, entry.Length);
                lease = null;
                // The shared view owns the reader immediately, including superseded or failed presentation.
                var showing = _contents.SetReaderAsync(reader);
                _contentEntry = entry;
                _contents.Visibility = Visibility.Visible;
                _contents.SetPresentationActive(true);
                await showing;
                if (!_disposed && version == _previewVersion)
                    UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.ContentsReady");
                return;
            }
            if (!entry.CanRead)
            { UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.PreviewLimit"); return; }
            if (entry.Length > MaximumPreviewModelBytes &&
                Path.GetExtension(entry.OriginalPath).Equals(".glb", StringComparison.OrdinalIgnoreCase))
            { UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.ModelByteLimit"); return; }
            UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.Loading");
            if (ArchiveAssetTypeHints.RequiresModelCompanions(entry))
            {
                var embeddedOmt = entry.OmtEntry is null &&
                    Path.GetExtension(entry.OriginalPath).Equals(".omt", StringComparison.OrdinalIgnoreCase);
                if (embeddedOmt && !await PrepareModelShapeSelectionAsync(source, entry, snapshot, version, token)) return;
                var initialActorCandidate = Gr2ModelIdleBinding.IsInitialAppearanceCandidate(entry.OriginalPath);
                if (initialActorCandidate) modelReadLifetime = new ModelReadLifetime();
                var modelRequest = new ArchiveModelPreviewRequest(source, entry.Reference, readerOptions: modelOptions,
                        omtDirectoryOrdinal: embeddedOmt ? _modelShapeOrdinal : null,
                        expectedOmtDirectoryFingerprint: embeddedOmt ? _modelShapeCatalog?.DirectoryFingerprint : null,
                        readLifetime: modelReadLifetime);
                var sourceModel = initialActorCandidate
                    ? (await AweOperations.PrepareArchiveModelThumbnailAsync(modelRequest, token)).Model
                    : await AweOperations.PrepareArchiveModelPreviewAsync(modelRequest, token);
                token.ThrowIfCancellationRequested();
                await ShowModelPreviewAsync(sourceModel, entry, snapshot, version, modelCamera, token);
                return;
            }
            materialized = await ArchiveEntryMaterialization.CreatePreviewAsync(source, entry.Reference,
                MaximumPreviewPixels, MaximumPreviewImageBytes, MaximumPreviewModelBytes, token);
            var preparedPath = materialized.FilePath;
            var result = await AweOperations.PrepareArchivePreviewAsync(
                new ArchivePreviewRequest(preparedPath, MaximumPreviewPixels, PrepareMediaAsync,
                    maximumImageBytes: MaximumPreviewImageBytes, maximumImageFrames: MaximumPreviewImageFrames,
                    maximumDecodedFrameBytes: MaximumPreviewDecodedFrameBytes,
                    displayName: Path.GetFileName(entry.OriginalPath),
                    sourceIdentity: System.Text.Json.JsonSerializer.Serialize(entry.Reference),
                    maximumModelBytes: MaximumPreviewModelBytes), token);
            token.ThrowIfCancellationRequested();
            if (_disposed || version != _previewVersion || !ReferenceEquals(source, _source) ||
                !_workspace!.Session.IsCurrent(snapshot)) return;
            if (result.Model is { } model)
            {
                await ShowModelPreviewAsync(model, entry, snapshot, version, modelCamera, token);
            }
            else if (result.MediaMetadata is { } inspectedMetadata)
            {
                // WAVE inspection intentionally keeps its existing metadata reader.
                // Other media has already prepared the actual owning input through the inspector callback.
                if (preparedMedia is null) await PrepareMediaAsync(preparedPath, token);
                token.ThrowIfCancellationRequested();
                if (_disposed || version != _previewVersion || !ReferenceEquals(source, _source) ||
                    !_workspace.Session.IsCurrent(snapshot)) return;
                var metadata = result.Wave ? inspectedMetadata : preparedMedia!.MediaMetadata ?? inspectedMetadata;
                if (_tiles.TryGetValue(entry, out var tile)) tile.SetPreviewMetadata(metadata);
                try
                {
                    _playback.IsAudioOnly = metadata.VideoTrackCount == 0;
                    var playbackMetadata = preparedMedia!.MediaMetadata ?? metadata;
                    _playback.ShowAudioWaveform = _playback.IsAudioOnly && playbackMetadata.AudioTrackCount > 0;
                    Grid.SetRow(_playback, _playback.IsAudioOnly ? 3 : 4);
                    _playback.Visibility = Visibility.Visible;
                    await _media.ReplaceAsync(prepareToken =>
                    {
                        prepareToken.ThrowIfCancellationRequested();
                        token.ThrowIfCancellationRequested();
                        var prepared = preparedMedia ?? throw new InvalidOperationException("Archive media input was already transferred.");
                        preparedMedia = null;
                        return Task.FromResult(prepared);
                    }, cancellationToken: sourceToken);
                    if (!_disposed && version == _previewVersion && !_playbackFailed)
                    {
                        var readyKey = metadata.VideoTrackCount > 0 ? "Archive.VideoReady" : "Archive.AudioReady";
                        if (result.Wave) readyKey = "Archive.WaveReady";
                        UiText.Bind(_previewStatus, TextBlock.TextProperty, readyKey);
                    }
                }
                catch
                {
                    if (!_disposed && version == _previewVersion) ReleaseWavePreview();
                    throw;
                }
            }
            else if (result.Image is not null)
            {
                if (result.Mips?.Levels.Count > 1 || result.Frames?.FrameCount > 1)
                {
                    _imageInput = new ArchiveImagePreviewInput(new ArchivePreviewRequest(preparedPath,
                            MaximumPreviewPixels, maximumImageBytes: MaximumPreviewImageBytes,
                            maximumImageFrames: MaximumPreviewImageFrames,
                            maximumDecodedFrameBytes: MaximumPreviewDecodedFrameBytes),
                        new MediaInputOwner(materialized, lease), sourceCancellation: sourceToken);
                    materialized = null;
                    lease = null;
                }
                ShowImagePreview(result, preserveViewport: false);
            }
        }
        catch (Exception ex)
        {
            previewFailure = ex;
            // Capture before cancellation is suppressed. A prior retry's error belongs to its older source.
            if (preparingCurrentInput && RetainPreviewPreparationFailure(ex, lease))
            {
                lease = null;
            }
            if (ex is OperationCanceledException && token.IsCancellationRequested)
            {
                // Replaced source or preview; failed input ownership is still retained above.
            }
            else if (ex is LocalizedPreviewException localized)
            {
                if (!_disposed && version == _previewVersion)
                {
                    UiText.Bind(_previewStatus, TextBlock.TextProperty, localized.ResourceKey);
                }
            }
            else if (!_disposed && version == _previewVersion)
            {
                ClearModelPreview();
                ShowModelAnimationControls(_modelAnimationFormat);
                _contentEntry = null;
                UiText.SetValue(_previewStatus, TextBlock.TextProperty, ex.Message);
            }
        }
        finally
        {
            if (ReferenceEquals(_previewWork, work)) _previewWork = null;
            List<IAsyncDisposable> remaining = [];
            if (modelReadLifetime?.UnretiredInput is { } modelInput) remaining.Add(modelInput);
            if (modelReadLifetime?.UnretiredCache is { } modelCache) remaining.Add(modelCache);
            if (preparedMedia is not null)
            {
                remaining.Add(preparedMedia);
            }
            if (materialized is not null)
            {
                remaining.Add(materialized);
            }
            if (lease is not null)
            {
                remaining.Add(lease);
            }
            if (remaining.Count > 0)
            {
                await RetirePreviewInputsAsync(remaining, previewFailure);
            }
        }

        // Transfers prepared bytes and their exact source lease before the owning factory can fail or cancel.
        // The operation callback runs away from the UI; only this completed preview task publishes its result.
        async Task<MediaFileMetadata> PrepareMediaAsync(string path, CancellationToken preparationToken)
        {
            var originalName = Path.GetFileName(entry.OriginalPath);
            if (string.IsNullOrWhiteSpace(originalName)) originalName = Path.GetFileName(entry.ExportPath);
            var input = new MediaDecoderInput(path, originalName, entry.Reference);
            var inputOwner = new MediaInputOwner(
                materialized ?? throw new InvalidOperationException("Archive media bytes were already transferred."),
                lease ?? throw new InvalidOperationException("Archive source lease was already transferred."));
            materialized = null;
            lease = null;
            preparedMedia = await WindowsFirstMediaInput.CreateAsync(input, inputOwner, mediaDecoders, preparationToken);
            return preparedMedia.MediaMetadata ?? throw new InvalidDataException("Prepared archive media has no admitted track metadata.");
        }
    }

    /// <summary>Retains failed preparation prerequisites before their exact source without retrying them from the catch.</summary>
    /// <param name="failure">The current input's complete failure, before cancellation or display normalization.</param>
    /// <param name="sourceLease">The captured original lease, or null when a media/content owner already took it.</param>
    /// <returns>True when ownership transferred, allowing the caller to clear its source reference.</returns>
    /// <remarks>Previously failed retries must not be passed here with a newer source lease. Windows-first media
    /// preparation already includes its transferred file and source in its declared retirement owner.</remarks>
    private bool RetainPreviewPreparationFailure(Exception failure, BrowserLease? sourceLease)
    {
        var materialization = ArchiveEntryMaterialization.GetInputRetirement(failure);
        var media = failure.Data[WindowsFirstMediaInput.RetirementDataKey] as IAsyncDisposable;
        if (materialization is null && media is null)
        {
            return false;
        }
        List<IAsyncDisposable> owners = [];
        if (materialization is not null)
        {
            owners.Add(materialization);
        }
        if (media is not null && !ReferenceEquals(materialization, media))
        {
            owners.Add(media);
        }
        if (sourceLease is not null)
        {
            owners.Add(sourceLease);
        }
        _previewInputs.RetainFailed(new MediaInputOwner([.. owners]));
        return true;
    }

    /// <summary>Attempts ordinary preview cleanup once in dependency order and retains any unfinished source-last owner.</summary>
    /// <param name="inputs">Only the current action's untransferred media, prepared file and original source lease.</param>
    /// <param name="previewFailure">The original preparation/display failure, if one was already observed.</param>
    /// <returns>Completion after cleanup, preserving both independent failures when necessary.</returns>
    private async Task RetirePreviewInputsAsync(IReadOnlyList<IAsyncDisposable> inputs, Exception? previewFailure)
    {
        var handle = _previewInputs.Own(new MediaInputOwner([.. inputs]))!;
        try { await handle.DisposeAsync(); }
        catch (Exception cleanupFailure)
        {
            if (previewFailure is not null && !ReferenceEquals(previewFailure, cleanupFailure))
            {
                throw new AggregateException("Archive preview and input retirement failed.",
                    previewFailure, cleanupFailure);
            }
            throw;
        }
    }

    /// <summary>Retains an explicitly chosen output folder without starting an export.</summary>
    /// <param name="sender">The shared destination input.</param><param name="e">The browse command.</param>
    private async void ExportDestination_BrowseRequested(object sender, RoutedEventArgs e)
    {
        if (_disposed || _workflowContext is not { IsClosing: false } context) return;
        await _destinationActions.RunAsync(() => _exportDestination.PickAsync(
            () => context.Window.PickFolderAsync(), () => !_disposed && !context.IsClosing));
    }

    /// <summary>Exports the Records page's checked rows as originals, as Extract selected does.</summary>
    /// <param name="entries">The checked identities in table order.</param>
    /// <returns>The export status, empty when nothing ran.</returns>
    private async Task<string> ExportRecordsAsync(IReadOnlyList<AssetReference> entries)
    {
        if (_disposed || _source is not { CabinetOmt: null } source || CurrentSelectionSnapshot() is not { } snapshot || entries.Count == 0)
            return string.Empty;
        await _exportActions.RunAsync(() => MediaInputLease.Own(snapshot.AcquireLease()), () => ExportAsync(source, entries));
        return _disposed ? string.Empty : _exportStatus.Text;
    }

    /// <summary>Admits the complete captured export, including the optional picker and final input release.</summary>
    /// <param name="sender">The export command.</param>
    /// <param name="e">The native click notification.</param>
    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || _source is not { } source || CurrentSelectionSnapshot() is not { } snapshot || CheckedCount == 0)
            return;
        var selected = CaptureChecked(snapshot);
        if (source.CabinetOmt is { } cabinet &&
            (_expandCabinetExports.IsChecked == true || selected.Any(reference => reference.OccurrenceId is not null)))
        {
            var failures = new List<Exception>();
            var export = cabinet.CaptureExport(_expandCabinetExports.IsChecked == true, failures.Add);
            await _exportActions.RunAsync(() => MediaInputLease.Own(snapshot.AcquireLease()),
                () => ExportCabinetAsync(export, failures));
            return;
        }
        await _exportActions.RunAsync(() => MediaInputLease.Own(snapshot.AcquireLease()),
            () => ExportAsync(source, selected));
    }

    private async void ExtractFocused_Click(object sender, RoutedEventArgs e)
    {
        if (_disposed || _source is not { } source || _focused is not { CanRead: true } entry ||
            CurrentSelectionSnapshot() is not { } snapshot || !ContainsCheckableEntry(entry)) return;

        if (source.CabinetOmt is { } cabinet)
        {
            var failures = new List<Exception>();
            var export = cabinet.CaptureFocusedExport(entry, failures.Add);
            await _exportActions.RunAsync(() => MediaInputLease.Own(snapshot.AcquireLease()),
                () => ExportCabinetAsync(export, failures));
            return;
        }
        await _exportActions.RunAsync(() => MediaInputLease.Own(snapshot.AcquireLease()),
            () => ExportAsync(source, [entry.Reference]));
    }

    private async Task ExportCabinetAsync(Func<string, CancellationToken,
        Task<IReadOnlyList<OriginalAssetExportResult>>> export, List<Exception> failures)
    {
        using var cancellation = new CancellationTokenSource();
        _exportCancellation = cancellation;
        try
        {
            await _exportActions.RetryRetainedInputsAsync();
            await RetryFailedArchiveModelInputOwnerAsync();
            if (_disposed || _workflowContext is not { IsClosing: false } context) return;
            _imageExportJobs?.ClearPresentation();
            ClearModelExportPresentation();
            RefreshExportControls();
            cancellation.Token.ThrowIfCancellationRequested();
            var output = await _exportDestination.CaptureAsync(() => context.Window.PickFolderAsync(),
                () => !_disposed && !context.IsClosing);
            if (output is null || _disposed || context.IsClosing) return;
            UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.ExportingOmt");
            var files = await export(output, cancellation.Token);
            if (!_disposed)
            {
                if (failures.Count == 0) UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.OmtExported", files.Count);
                else UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.OmtExportFailures", files.Count,
                    failures.Count, string.Join(Environment.NewLine, failures.Take(4).Select(error => error.Message)));
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (!_disposed) UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.ExportCanceled");
        }
        catch (Exception error)
        {
            _exportActions.CaptureInputFailure()(error);
            throw;
        }
        finally
        {
            var captureFailure = _exportActions.CaptureInputFailure();
            foreach (var error in failures) captureFailure(error);
            if (ReferenceEquals(_exportCancellation, cancellation)) _exportCancellation = null;
        }
    }

    /// <summary>Refreshes cancellation and admission without changing focused or checked records.</summary>
    private void RefreshExportControls()
    {
        if (!_exportActions.IsBusy) _modelExportFailureCanPublish = null;
        if (_disposed) return;
        UpdateSelectionStatus();
        var busy = _exportActions.IsBusy || _exportJobs?.IsRunning == true || _imageExportJobs?.IsRunning == true ||
                   _modelExportJobs?.IsRunning == true;
        _cancelExport.IsEnabled = busy && _exportCancellation?.IsCancellationRequested != true;
        _cancelExport.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Reports a live command failure; the shared owner retains failures during retirement.</summary>
    /// <param name="error">The original picker, processing, presentation or input-release failure.</param>
    private void ReportExportFailure(Exception error)
    {
        if (_modelExportFailureCanPublish?.Invoke() == false)
        {
            _workflowContext?.Window.ReportFailure(nameof(ArchiveTab), error);
            return;
        }
        if (!_disposed) UiText.SetValue(_exportStatus, TextBlock.TextProperty, error.Message);
    }

    /// <summary>Runs the captured plan with source-last retirement after explicit retries of prior failed inputs.</summary>
    /// <param name="source">The exact catalog retained by this admitted action's source lease.</param>
    /// <param name="entries">Checked identities captured before the action's first asynchronous boundary.</param>
    /// <returns>Completion after picker dismissal or the admitted job and deferred input-failure capture.</returns>
    /// <remarks>Source navigation does not cancel the captured export. Expected per-file failures remain typed results.</remarks>
    private async Task ExportAsync(AssetBrowserCatalog source, IReadOnlyList<AssetReference> entries)
    {
        using var cancellation = new CancellationTokenSource();
        _exportCancellation = cancellation;
        try
        {
            await _exportActions.RetryRetainedInputsAsync();
            await RetryFailedArchiveModelInputOwnerAsync();
            if (cancellation.IsCancellationRequested)
            {
                if (!_disposed)
                {
                    UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.ExportCanceled");
                }
                return;
            }
            var captureFailure = _exportActions.CaptureInputFailure();
            await ExportCoreAsync(source, entries, captureFailure, cancellation);
        }
        finally
        {
            if (ReferenceEquals(_exportCancellation, cancellation))
            {
                _exportCancellation = null;
            }
        }
    }

    /// <summary>Runs the captured export while the enclosing Shared action retains failed cursors before its exact source.</summary>
    /// <param name="source">The original catalog, independent of later source navigation.</param>
    /// <param name="entries">The captured checked identities in their original export order.</param>
    /// <param name="captureFailure">The nonthrowing action-local receiver invoked before per-item recovery or cancellation normalization.</param>
    /// <param name="cancellation">The same independent command lifetime published before prior-input retry and the picker.</param>
    /// <returns>Completion after the destination, job and presentation finish; the enclosing action retires its source last.</returns>
    private async Task ExportCoreAsync(AssetBrowserCatalog source, IReadOnlyList<AssetReference> entries,
        Action<Exception> captureFailure, CancellationTokenSource cancellation)
    {
        if (_disposed || _workflowContext is not { } context || context.IsClosing ||
            _exportJobs is not { IsRunning: false } export)
        {
            return;
        }
        // Both serialized jobs borrow these controls; invalidate the previous PNG admission before reuse.
        _imageExportJobs?.ClearPresentation();
        ClearModelExportPresentation();
        RefreshExportControls();
        var output = await _exportDestination.CaptureAsync(() => context.Window.PickFolderAsync(),
            () => !_disposed && !context.IsClosing);
        if (output is null || _disposed || context.IsClosing) return;
        if (cancellation.IsCancellationRequested)
        {
            UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.ExportCanceled");
            return;
        }
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
            entries.Select(reference => new ArchiveExportItemRequest(source, reference, output)
            { CaptureInputFailure = captureFailure }));
        var execution = export.RunAsync(request, ArchiveExportStatus.Create(source.DisplayName), inputOwner: null,
            cancellationToken: CancellationToken.None);
        var presentation = await execution;
        // Typed per-file errors are already in the terminal caption. Processing, display,
        // cancellation and cleanup errors still require observation after owned retirement.
        presentation.ThrowIfUnreportedFailure();
    }

    /// <summary>Cancels a pending destination choice or delegates admitted work cancellation to its shared owner.</summary>
    private void CancelExport()
    {
        try { _exportCancellation?.Cancel(); }
        finally
        {
            try { _exportJobs?.Cancel(); }
            finally
            {
                try { _imageExportJobs?.Cancel(); }
                finally { _modelExportJobs?.Cancel(); }
            }
        }
        RefreshExportControls();
    }

    /// <summary>Reports platform playback failure beside the selected archive record.</summary>
    /// <param name="sender">The shared session after checking the originating player identity.</param>
    /// <param name="message">The current native source's error message, dispatched on this view's thread.</param>
    private void OnPlaybackFailed(object? sender, string message)
    {
        if (_disposed) return;
        _playbackFailed = true;
        UiText.SetValue(_previewStatus, TextBlock.TextProperty, message);
    }

    /// <summary>Drains a detached preview owner without allowing an old cleanup failure to replace new preview state.</summary>
    private async Task RetirePlaybackAsync()
    {
        try { await _media.ClearAsync(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                      ObjectDisposedException or System.Runtime.InteropServices.COMException)
        {
            System.Diagnostics.Trace.TraceWarning("Archive media preview cleanup failed: {0}", ex.Message);
        }
    }

    /// <summary>Retires owned work, awaits temporary-file cleanup, and releases the player.</summary>
    /// <returns>The retained shutdown operation, or a shared explicit input retry preserving its original failure.</returns>
    public ValueTask DisposeAsync()
    {
        if (_disposeTask is { IsCompleted: true, IsCompletedSuccessfully: false } failed)
        {
            if (_retirementRetry is not { IsCompleted: false })
            {
                var retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _retirementRetry = retry.Task;
                _ = CompleteRetirementRetryAsync(failed, retry);
            }
            return new ValueTask(_retirementRetry);
        }
        if (_disposeTask is not null)
        {
            return new ValueTask(_disposeTask);
        }
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _disposeTask = completion.Task;
        _disposed = true;
        _ = CompleteDisposalAsync(completion);
        return new ValueTask(_disposeTask);
    }

    /// <summary>Settles the published shutdown marker after cleanup succeeds or preserves its original failures.</summary>
    /// <param name="completion">The marker published before callbacks can request shutdown again.</param>
    /// <returns>Completion after all independent owners have been given a retirement opportunity.</returns>
    private async Task CompleteDisposalAsync(TaskCompletionSource completion)
    {
        try { await DisposeCoreAsync(); completion.TrySetResult(); }
        catch (Exception error) { completion.TrySetException(error); }
    }

    /// <summary>Retries current input owners only after the complete original shutdown has stopped their users.</summary>
    /// <param name="previous">The unchanged original shutdown and its diagnostic.</param>
    /// <param name="completion">The retry marker published before any cleanup callback can reenter.</param>
    /// <returns>Completion after all current attempts settle; the original failure remains observable.</returns>
    private async Task CompleteRetirementRetryAsync(Task previous, TaskCompletionSource completion)
    {
        List<Exception> failures = [];
        await previous.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (previous.Exception is { } original)
        {
            failures.Add(original);
        }
        else if (previous.IsCanceled)
        {
            failures.Add(new TaskCanceledException(previous));
        }
        try
        {
            if (!_sourceWorkDrained || _pending.Any(static task => !task.IsCompleted))
            {
                throw new InvalidOperationException("Archive source users have not completed shutdown.");
            }
            // Publish separately from the historical diagnostic, before cleanup callbacks can reenter.
            var retired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _sourceRetirement = retired.Task;
            try
            {
                await RetrySourceOwnersAsync();
                retired.TrySetResult();
            }
            catch (Exception error)
            {
                retired.TrySetException(error);
            }
            await _sourceRetirement;
        }
        catch (Exception error)
        {
            failures.Add(error);
        }
        completion.TrySetException(new AggregateException("Archive pane retirement failed.", failures));
    }

    /// <summary>Gives each retained source owner an independent retry without replaying canceled work or permanent teardown.</summary>
    /// <returns>Completion only after every current input-cleanup attempt succeeds.</returns>
    private async Task RetrySourceOwnersAsync()
    {
        var retirement = Task.WhenAll(
            StartRetirement(() => new ValueTask(_exportActions.RetryRetainedInputsAsync())),
            StartRetirement(() => new ValueTask(_previewInputs.RetryFailedAsync())),
            StartRetirement(() => new ValueTask(RetryDetachedThumbnailsAsync())),
            StartRetirement(() => new ValueTask(RetryImageInputsAsync())),
            StartRetirement(() => new ValueTask(RetryFailedArchiveModelInputOwnerAsync())),
            StartRetirement(() => new ValueTask(_media.RetryInputCleanupAsync())),
            StartRetirement(_contents.DisposeAsync),
            _archiveData is { } data ? StartRetirement(data.DisposeAsync) : Task.CompletedTask,
            StartRetirement(DisposeModelPreviewAsync));
        await retirement.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (retirement.Exception is { } failures)
        {
            throw failures;
        }
        if (retirement.IsCanceled)
        {
            throw new TaskCanceledException(retirement);
        }
    }

    /// <summary>Detaches any loader left by an earlier failed shutdown before using its existing retirement barrier.</summary>
    /// <returns>Completion after the original detached thumbnail owners retire.</returns>
    private async Task RetryDetachedThumbnailsAsync()
    {
        if (_thumbnails is not null)
        {
            RetireThumbnails();
        }
        await RetryThumbnailInputsAsync();
    }

    /// <summary>Retires all image inputs after the original subresource jobs drain, including a failed preview clear.</summary>
    /// <returns>Completion after each detached image owner has received one retry.</returns>
    private Task RetryImageInputsAsync()
    {
        if (_imageInput is { } current)
        {
            _retiredImageInputs.Add(current);
            _imageInput = null;
        }
        // Successful retirement removes its owner synchronously, so snapshot before invoking callbacks.
        return Task.WhenAll(_retiredImageInputs.ToArray().Select(RetireImageInputAsync));
    }

    /// <summary>Cancels existing work and drains complete actions before retiring their borrowed controls.</summary>
    /// <returns>Completion after export pickers, source readers and native previews have retired.</returns>
    /// <exception cref="AggregateException">Cleanup failed; independent owners were still given a retirement opportunity.</exception>
    private async Task DisposeCoreAsync()
    {
        List<Exception> failures = [];
        var actions = Task.WhenAll(StartRetirement(_exportActions.DisposeAsync),
            StartRetirement(_destinationActions.DisposeAsync));
        TryRelease(_catalogActivity.Dispose, failures);
        TryRelease(_modelActivity.Dispose, failures);
        TryRelease(SuspendCatalogDiscovery, failures);
        _results.Search.TextChanged -= OnSearchTextChanged;
        _views.SettingsFailed -= OnViewSettingsFailed;
        _cacheActions.Failed -= OnThumbnailCacheFailed;
        _assetViews.Types.Changed -= OnAssetTypesChanged;
        _typeFilters.FoldersChanged -= OnAssetTypesChanged;
        OpenTools = null;
        TryRelease(_typeFilters.Dispose, failures);
        _readableOnly.Checked -= OnFilterChanged;
        TryRelease(_folders.Dispose, failures);
        _readableOnly.Unchecked -= OnFilterChanged;
        _renamedOnly.Checked -= OnFilterChanged;
        _renamedOnly.Unchecked -= OnFilterChanged;
        _gallery.ItemActivated -= OnItemActivated;
        _gallery.ItemsView.SelectionChanged -= OnSelectionChanged;
        _gallery.ItemsView.ContainerContentChanging -= OnContainerContentChanging;
        _gallery.ThumbnailRequested -= OnThumbnailRequested;
        _gallery.ThumbnailScaleChanged -= OnThumbnailScaleChanged;
        _previewMode.SelectionChanged -= OnPreviewModeChanged;
        _showExportControls.Checked -= OnExportControlsToggled;
        _showExportControls.Unchecked -= OnExportControlsToggled;
        _contents.Failed -= OnContentFailed;
        _image.ChannelConversionFailed -= OnContentFailed;
        _image.MipLevelChanged -= OnImageSubresourceChanged;
        _image.FrameChanged -= OnImageSubresourceChanged;
        _exportDestination.BrowseRequested -= ExportDestination_BrowseRequested;
        _exportDisplayedImage.Click -= ExportDisplayedImage_Click;
        _convertCheckedModels.Click -= ConvertCheckedModels_Click;
        TryRelease(_modelExportFlyout.Hide, failures);
        if (_localization is not null) _localization.Language.Changed -= OnDisplayLanguageChanged;
        var toolbarDisposal = Task.WhenAll(StartRetirement(_views.DisposeAsync), StartRetirement(_cacheActions.DisposeAsync));
        TryRelease(RetireThumbnails, failures);
        if (_workspace is not null) _workspace.Changed -= OnSourceChanged;
        if (_selection is not null) _selection.Changed -= OnChecksChanged;
        _media.Failed -= OnPlaybackFailed;
        var imageSubresourceDisposal = StartRetirement(_imageSubresourceJob.DisposeAsync);
        TryRelease(() => ClearPreview(), failures);
        // Stop playback and decoding promptly, even if an uncancelable picker remains open.
        var mediaDisposal = StartRetirement(_media.DisposeAsync);
        var contentDisposal = StartRetirement(_contents.DisposeAsync);
        var modelDisposal = StartRetirement(DisposeModelPreviewAsync);
        var archiveDataDisposal = _archiveData is { } data ? StartRetirement(data.DisposeAsync) : Task.CompletedTask;
        await actions.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (actions.Exception is { } actionFailures) failures.AddRange(actionFailures.InnerExceptions);
        else if (actions.IsCanceled) failures.Add(new TaskCanceledException(actions));
        _modelExportFailureCanPublish = null;
        try { await RetryFailedArchiveModelInputOwnerAsync(); }
        catch (Exception failure) { failures.Add(failure); }

        var exportDisposal = _exportJobs is null ? Task.CompletedTask : StartRetirement(_exportJobs.DisposeAsync);
        var imageExportDisposal = _imageExportJobs is null ? Task.CompletedTask : StartRetirement(_imageExportJobs.DisposeAsync);
        var modelExportDisposal = _modelExportJobs is null ? Task.CompletedTask : StartRetirement(_modelExportJobs.DisposeAsync);
        var retirement = Task.WhenAll(_pending.Append(_thumbnailRetirement).Append(imageSubresourceDisposal)
            .Append(exportDisposal).Append(imageExportDisposal).Append(modelExportDisposal).Append(mediaDisposal)
            .Append(contentDisposal).Append(modelDisposal).Append(toolbarDisposal).Append(archiveDataDisposal));
        _sourceRetirement = Task.WhenAll(actions, retirement);
        await retirement.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        _sourceWorkDrained = true;
        if (retirement.Exception is { } errors) failures.AddRange(errors.InnerExceptions);
        else if (retirement.IsCanceled) failures.Add(new TaskCanceledException(retirement));
        // All preview factories/readers have drained; shutdown is an explicit input-cleanup retry boundary.
        var previewRetirement = StartRetirement(() => new ValueTask(_previewInputs.RetryFailedAsync()));
        _sourceRetirement = Task.WhenAll(_sourceRetirement, previewRetirement);
        try { await previewRetirement; }
        catch (Exception failure) { failures.Add(failure); }
        await _sourceRetirement.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        TryRelease(_playback.Dispose, failures);
        try { await _assetLayout.DisposeAsync(); }
        catch (Exception failure) { failures.Add(failure); }
        TryRelease(_details.Dispose, failures);
        try { _detailsTable.Dispose(); }
        catch (Exception failure) { failures.Add(failure); }
        TryRelease(_gallery.Dispose, failures);
        TryRelease(_filter.Dispose, failures);
        _listedFolders = null;
        _focusByView.Clear();
        _tiles.Clear();
        _omtTiles.Clear();
        _selection = null;
        _focused = null;
        _source = null;
        _catalogSnapshot = null;
        _workspace = null;
        _thumbnailCache = null;
        _localization = null;
        _workflowContext = null;
        if (failures.Count != 0) throw new AggregateException("Archive pane retirement failed.", failures);
    }

    /// <summary>Keeps a synchronous cleanup failure while allowing later independent owners to retire.</summary>
    /// <param name="release">The existing cancellation or release action.</param>
    /// <param name="failures">Original failures retained for the public retirement result.</param>
    private static void TryRelease(Action release, List<Exception> failures)
    {
        try { release(); }
        catch (Exception error) { failures.Add(error); }
    }

    /// <summary>Represents synchronous and asynchronous retirement failures in the same drain.</summary>
    /// <param name="retire">The existing owner's asynchronous retirement entry point.</param>
    /// <returns>The full retirement task, or a faulted task if its entry point threw.</returns>
    private static Task StartRetirement(Func<ValueTask> retire)
    {
        try { return retire().AsTask(); }
        catch (Exception error) { return Task.FromException(error); }
    }
}
