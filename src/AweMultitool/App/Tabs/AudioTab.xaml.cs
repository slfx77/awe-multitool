using Slfx77.Multitool.Core.Concurrency;
using Slfx77.Multitool.WinUI.Browsing;
using System.Collections.Specialized;
using Slfx77.Multitool.Core.Settings;
using Microsoft.UI.Xaml.Automation;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.WinUI.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.WinUI.Workflows;
using Slfx77.Multitool.WinUI.Playback;
using Slfx77.Multitool.Core.Playback;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Workflows;

namespace AweMultitool;

/// <summary>
///     Browses and plays the game's sounds: container <c>Wave</c> chunks, standalone audio files and what
///     is still readable in container free space.
/// </summary>
public sealed partial class AudioTab : UserControl, IAsyncDisposable
{
    private WindowWorkflowContext? _workflowContext;

    /// <summary>The borrowed source and window services assigned before this pane is loaded.</summary>
    /// <exception cref="InvalidOperationException">The pane has not been bound to its owning window.</exception>
    private AssetTabLocation? _location;
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The pane has not been bound to its owning workflow.");

    private Slfx77.Multitool.Core.Localization.DisplayLanguage? _displayLanguage;

    /// <summary>How much audio a looping preview should be able to play before it runs out.</summary>
    private static readonly TimeSpan LoopPreviewLength = TimeSpan.FromMinutes(5);

    private ExportJobPresenter<AudioExportRequest, OperationAttempt<bool>>? _export;
    private readonly Button _noTree = new();
    private readonly ExclusiveWorkflowOperation _exportActions;
    private readonly ExclusiveWorkflowOperation _destinationActions;
    private readonly NativeMediaSession _media;
    private readonly List<Task> _pending = [];
    private readonly LatestOnlyJob _scanJob = new();
    private readonly OwnedPreparation<AudioPreviewSelection> _selectionJob = new();
    private readonly SemaphoreSlim _recoverySlot = new(1, 1);

    private readonly BrowserFilterController<ThumbnailGroup> _groups;
    private readonly Dictionary<ThumbnailGroup, AudioContainerRow> _groupRows = new(ReferenceEqualityComparer.Instance);
    private List<AudioContainerRow> _all = [];
    private CancellationToken _catalogueCancellation;
    private bool _updatingProjection;
    private bool _projectionChanged;
    private AudioEntryRow? _previewItem;

    /// <summary>The existing shared gallery's native leaf selection surface.</summary>
    private GridView SoundList => AudioGallery.ItemsView;
    private IReadOnlyList<AudioSource> _catalogue = [];

    /// <summary>
    ///     False until initialization finishes, so initial checkbox/selector events do not access unassigned fields.
    /// </summary>
    private bool _constructed;

    private bool _disposed;
    private SharedFolderBinding? _folder;
    private long _rootGeneration;
    private AudioRef? _selected;
    private AudioPreviewSelection? _selectedAudio;
    private WaveFile? _selectedWave;
    private MediaFileMetadata? _selectedMediaMetadata;
    private BrowserSnapshot? _selectedSnapshot;
    private int _playbackVersion;
    private Task? _disposeTask;
    private long _selectionStatusRevision;

    /// <summary>Creates the retained sound catalog, domain details and shared native player owner.</summary>
    public AudioTab()
    {
        _exportActions = new(RefreshAudioExportAvailability, RefreshAudioExportAvailability, ReportAudioExportCommandFailure);
        _destinationActions = new(static () => { }, static () => { }, ReportAudioExportCommandFailure);
        _groups = new BrowserFilterController<ThumbnailGroup>(GroupSearchFields);
        ((INotifyCollectionChanged)_groups.VisibleItems).CollectionChanged += OnProjectionChanged;
        InitializeComponent();
        AudioGallery.ViewMode = BrowserViewMode.List;
        AudioGallery.SetGroupedSource(_groups.VisibleItems);
        AutomationProperties.SetAutomationId(SoundList, "SoundList");
        SoundList.SelectionChanged += SoundList_SelectionChanged;
        AudioGallery.GroupExpansionRequested += OnGroupExpansionRequested;
        AudioGallery.ThumbnailRequested += OnAudioThumbnailRequested;
        AudioGallery.ThumbnailScaleChanged += OnAudioThumbnailScaleChanged;
        SearchToolbar.SearchChanged += Filter_TextChanged;
        SearchToolbar.SettingsFailed += OnViewSettingsFailed;
        var selectVisible = SearchToolbar.Results.SelectVisible;
        selectVisible.Visibility = Visibility.Visible;
        selectVisible.IsEnabled = false;
        UiText.Bind(selectVisible, ContentControl.ContentProperty, "AudioBrowser.CheckVisible");
        AutomationProperties.SetAutomationId(selectVisible, "Audio.CheckVisible");
        selectVisible.Click += CheckVisible_Click;

        _media = new NativeMediaSession(AudioPlayback);
        _media.Failed += OnPlayerFailed;

        Loaded += OnLoaded;
        _constructed = true;
    }

    /// <summary>Assigns the existing window owner without loading a source or rebuilding this pane.</summary>
    /// <param name="context">The borrowed workspace and native window services.</param>
    /// <exception cref="ArgumentNullException">The context is null.</exception>
    /// <exception cref="ObjectDisposedException">The pane is already disposed.</exception>
    /// <exception cref="InvalidOperationException">A different window context was already assigned.</exception>
    internal void BindWorkflow(WindowWorkflowContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ReferenceEquals(_workflowContext, context)) return;
        if (_workflowContext is not null)
            throw new InvalidOperationException("The pane is already bound to another workflow owner.");
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext(this, context.Window.Localization);
        _workflowContext = context;
        ExportDestination.Initialize(context.Window.Localization, "Audio.Export.Destination");
        _export = new ExportJobPresenter<AudioExportRequest, OperationAttempt<bool>>(
            new RecoverableOperation<AudioExportRequest, bool>(new AudioExportOperation(),
                static error => error is IOException or UnauthorizedAccessException or InvalidDataException),
            ExportProgress, ExportStatus, CancelExportButton, context.Window.Localization,
            static result => result.IsSuccess && result.Value);
        _displayLanguage = context.Window.Localization.Language;
        _displayLanguage.Changed += OnDisplayLanguageChanged;
        // Sounds are grouped under their containers in the gallery, so the layout's tree pane stays hidden.
        Workspace.UseTreeToolbarButton(_noTree);
        Workspace.Initialize(context.Window.Localization, null, "Audio");
        Workspace.TreePanel.SetCollapsed(true);
    }

    /// <summary>Retires audio and artwork when the window replaces its source, retaining native volume.</summary>
    internal void StopPlayback()
    {
        _ = RetireAudioThumbnails().AsTask();
        _selectionJob.Cancel();
        _selectedSnapshot = null;
        DetailsPane.Clear();
        RetireSelectedAudio();
        _selectedWave = null;
        _selectedMediaMetadata = null;
        _playbackVersion++;
        Track(RetirePlaybackAsync());
    }

    /// <summary>Lets the explicit developer probe observe the existing player without creating or taking ownership of playback.</summary>
    internal NativeMediaSession WaveformProbeSession => _media;

    /// <summary>Exposes the mounted production waveform and activity state to the opt-in consumer check.</summary>
    internal NativeMediaPreview WaveformProbePreview => AudioPlayback;

    /// <summary>The exact prepared selection filename, used only to verify source-replacement retirement.</summary>
    internal string? WaveformProbePreparedPath => _selectedAudio?.File.FilePath;

    /// <summary>The parsed source's authored WAVE format tag, independent of its eventual playback decoder.</summary>
    internal int? WaveformProbeFormatTag => _selectedWave is { } wave ? (int)wave.Format.Tag : null;

    /// <summary>Selects an already cataloged loose fixture through the same native leaf-selection event used interactively.</summary>
    /// <param name="fileName">The exact fixture basename supplied by the opt-in workflow check.</param>
    /// <returns>Whether the current catalog contained and selected the matching visible occurrence.</returns>
    internal bool TrySelectWaveformProbeInput(string fileName)
    {
        if (!Diagnostics.AudioWaveformProbe.IsEnabled || _disposed || !_constructed || _catalogueCancellation.IsCancellationRequested)
            return false;
        foreach (var group in _all)
        {
            var entry = group.LiveItems.SingleOrDefault(item => item.Reference.Origin == AudioOrigin.LooseFile &&
                string.Equals(Path.GetFileName(item.Reference.SourcePath), fileName, StringComparison.OrdinalIgnoreCase));
            if (entry is null) continue;
            group.Presentation.IsExpanded = true;
            ApplyFilter();
            SoundList.SelectedItem = entry;
            SoundList.ScrollIntoView(entry);
            return ReferenceEquals(SoundList.SelectedItem, entry);
        }
        return false;
    }

    /// <summary>Whether catalog loads and detached thumbnail source owners have retired.</summary>
    internal bool FolderSourceRetired => _thumbnails is null && !_thumbnailInputs.HasPending &&
        _thumbnailRetirement.IsCompletedSuccessfully && _folder?.IsRetired != false;

    /// <summary>Retries detached thumbnail inputs and catalog cleanup independently of one-time native teardown.</summary>
    /// <returns>Completion after both independent owner groups have received their cleanup attempt.</returns>
    /// <exception cref="AggregateException">One or more retained owners could not retire.</exception>
    internal async ValueTask RetireFolderSourceAsync()
    {
        Task folderRetirement;
        try { folderRetirement = _folder?.DisposeAsync().AsTask() ?? Task.CompletedTask; }
        catch (Exception failure) { folderRetirement = Task.FromException(failure); }
        List<Exception> failures = [];
        try { await RetryAudioThumbnailInputsAsync(); }
        catch (Exception failure) { failures.Add(failure); }
        try { await folderRetirement; }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count > 0) throw new AggregateException("Audio source cleanup remains incomplete.", failures);
    }

    /// <summary>Publishes one shutdown task before retiring exports, previews and native controls.</summary>
    /// <returns>The shared teardown task, including all accepted export input retirement.</returns>
    public ValueTask DisposeAsync()
    {
        if (_disposeTask is not null) return new ValueTask(_disposeTask);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _disposeTask = completion.Task;
        _disposed = true;
        _ = CompleteDisposalAsync(completion);
        return new ValueTask(_disposeTask);
    }

    /// <summary>Settles the published shutdown task even if cleanup fails outside its per-owner failure boundaries.</summary>
    /// <param name="completion">The shutdown marker already visible to reentrant callers.</param>
    /// <returns>Completion after success, cancellation or the original cleanup failure reaches the public task.</returns>
    private async Task CompleteDisposalAsync(TaskCompletionSource completion)
    {
        try
        {
            await DisposeCoreAsync();
            completion.TrySetResult();
        }
        catch (OperationCanceledException error) { completion.TrySetCanceled(error.CancellationToken); }
        catch (Exception error) { completion.TrySetException(error); }
    }

    /// <summary>Drains independent owners and preserves cleanup failures without skipping later resources.</summary>
    /// <returns>Completion after every attempted retirement and native detachment has settled.</returns>
    private async Task DisposeCoreAsync()
    {
        List<Exception> failures = [];
        List<Task> retirements = [];

        // Attempts one synchronous detachment while retaining its original failure.
        void Detach(Action action)
        {
            try { action(); }
            catch (Exception failure) { failures.Add(failure); }
        }

        // Starts an independent retirement even when another owner failed synchronously.
        void Retire(Func<ValueTask> retirement)
        {
            try { retirements.Add(retirement().AsTask()); }
            catch (Exception failure) { failures.Add(failure); }
        }

        Task exportActions = Task.CompletedTask;
        try { exportActions = _exportActions.DisposeAsync().AsTask(); }
        catch (Exception failure) { failures.Add(failure); }
        Task destinationActions = Task.CompletedTask;
        try { destinationActions = _destinationActions.DisposeAsync().AsTask(); }
        catch (Exception failure) { failures.Add(failure); }
        Detach(() => _export?.Cancel());
        Detach(_scanJob.Cancel);
        Detach(_selectionJob.Cancel);
        foreach (var group in _all) Detach(() => group.RecoveryCancellation?.Cancel());
        Retire(_media.DisposeAsync);
        Retire(_selectionJob.DisposeAsync);
        Retire(RetireAudioThumbnails);
        Detach(RetireSelectedAudio);
        var actions = Task.WhenAll(exportActions, destinationActions);
        await actions.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (actions.Exception is { } actionFailures) failures.AddRange(actionFailures.InnerExceptions);
        else if (actions.IsCanceled) failures.Add(new TaskCanceledException(actions));

        try
        {
            Retire(() => _export?.DisposeAsync() ?? ValueTask.CompletedTask);
            Retire(SearchToolbar.DisposeAsync);
            Loaded -= OnLoaded;
            _media.Failed -= OnPlayerFailed;
            SoundList.SelectionChanged -= SoundList_SelectionChanged;
            AudioGallery.GroupExpansionRequested -= OnGroupExpansionRequested;
            AudioGallery.ThumbnailRequested -= OnAudioThumbnailRequested;
            AudioGallery.ThumbnailScaleChanged -= OnAudioThumbnailScaleChanged;
            SearchToolbar.SearchChanged -= Filter_TextChanged;
            _location?.Dispose();
            SearchToolbar.Results.SelectVisible.Click -= CheckVisible_Click;
            if (_displayLanguage is { } language) language.Changed -= OnDisplayLanguageChanged;
            Retire(Workspace.DisposeAsync);
            Retire(() => _folder?.DisposeAsync() ?? ValueTask.CompletedTask);
            Retire(_scanJob.DisposeAsync);
        }
        catch (Exception failure) { failures.Add(failure); }

        try
        {
            var drain = Task.WhenAll(retirements.Concat(_pending));
            await drain.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext |
                ConfigureAwaitOptions.SuppressThrowing);
            if (drain.Exception is { } errors) failures.AddRange(errors.InnerExceptions);
            else if (drain.IsCanceled) failures.Add(new TaskCanceledException(drain));

            SearchToolbar.SettingsFailed -= OnViewSettingsFailed;
            Detach(AudioPlayback.Dispose);
            Detach(AudioGallery.Dispose);
            Detach(DetailsPane.Dispose);
            ((INotifyCollectionChanged)_groups.VisibleItems).CollectionChanged -= OnProjectionChanged;
            Detach(_groups.Dispose);
            foreach (var group in _all)
            {
                ((INotifyCollectionChanged)group.Filter.VisibleItems).CollectionChanged -= OnProjectionChanged;
                Detach(group.Dispose);
            }
            _checks = null;
            _all.Clear();
            _groupRows.Clear();
            Detach(_recoverySlot.Dispose);
        }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count > 0) throw new AggregateException("Audio workflow cleanup failed.", failures);
    }

    /// <summary>Retains asynchronous read, preparation and cleanup work until window teardown drains it.</summary>
    /// <param name="task">A task whose caller or body observes its operational failures.</param>
    private void Track(Task task)
    {
        _pending.RemoveAll(item => item.IsCompleted);
        _pending.Add(task);
    }

    /// <summary>Releases the selected file owner while admitted playback and loop work retain their independent leases.</summary>
    private void RetireSelectedAudio()
    {
        var selected = _selectedAudio;
        _selectedAudio = null;
        if (selected is not null) Track(ReleaseSelectedAudioAsync(selected));
    }

    /// <summary>Observes temporary-file cleanup without replacing a newer selection's status.</summary>
    /// <param name="selected">The retired selection; active media owns its own file lease.</param>
    /// <returns>Completion after selection ownership releases or an operating-system cleanup failure is reported.</returns>
    private static async Task ReleaseSelectedAudioAsync(AudioPreviewSelection selected)
    {
        try { await selected.DisposeAsync(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Audio selection cleanup failed: {0}", error.Message);
        }
    }

    /// <summary>Detaches the native player immediately and observes cleanup without changing a later selection's status.</summary>
    /// <returns>Completion after prepared playback ownership retires or reports its cleanup failure.</returns>
    private async Task RetirePlaybackAsync()
    {
        try { await _media.ClearAsync(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException or System.Runtime.InteropServices.COMException)
        {
            System.Diagnostics.Trace.TraceWarning("Audio preview cleanup failed: {0}", ex.Message);
        }
    }

    // Every async void handler below is wrapped: an exception escaping one has no caller to observe
    // it, so the runtime terminates the application rather than surfacing an error in the UI.
    /// <summary>Restores the shared browser's layout choice and binds the retained pane to its window source.</summary>
    /// <param name="sender">The mounted audio pane.</param>
    /// <param name="e">The initial native loaded notification.</param>
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;

        try
        {
            PanelSelector.SelectedItem = DetailsPanelItem;
            var workflowPath = Path.Combine(Path.GetDirectoryName(SettingsLocation.ForApplication("AweMultitool"))!, "workflow.json");
            _location ??= new AssetTabLocation(Workflow.Window.Localization, Workspace, FolderText, "Assets.AudioOnly", RecoveredCheckBox);
            await SearchToolbar.InitializeAsync(AudioGallery, Workflow.Window.Localization,
                new BrowserViewSettings(new WorkflowSettingsStore(workflowPath), "Audio"));
            if (_disposed) return;
            _folder = new SharedFolderBinding(
                Workflow, this, nameof(AudioTab), path => FolderText.Text = path, LoadAsync, cancelLoad: _scanJob.Cancel);
            _folder.Sync();
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(AudioTab), ex);
        }
    }

    /// <summary>Routes the legacy picker action through the window's shared source selector.</summary>
    /// <param name="sender">The folder action.</param>
    /// <param name="e">The native activation.</param>
    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // Shared: the pick moves every tab, and this one reloads through the binding.
            if (_folder is { } binding)
            {
                await binding.PickAsync();
            }
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(AudioTab), ex);
        }
    }

    /// <summary>Retires the prior source before starting a tracked scan under the current browser snapshot.</summary>
    /// <param name="root">The current source folder.</param>
    /// <param name="cancellationToken">Cancellation from the exact source generation.</param>
    /// <param name="status">Status authority captured when this exact source load was admitted.</param>
    /// <returns>The scan and catalog-publication task retained through teardown.</returns>
    private Task LoadAsync(string root, IWindowWorkflowServices status, CancellationToken cancellationToken)
    {
        if (_disposed) return Task.CompletedTask;
        ResetForRootChange();
        _catalogueCancellation = cancellationToken;
        status.SetStatusResource("Status.AudioTabxaml.1");
        // Retain unscanned recovery candidates once; the checkbox only changes their visibility.
        var scan = _scanJob.RunAsync(token => AudioCatalog.Scan(root, includeRecoveryCandidates: true,
                includeLooseMediaCandidates: true, token),
            catalogue => ShowCatalogue(catalogue, status), cancellationToken);
        Track(scan);
        return scan;
    }

    /// <summary>Creates stable source and leaf adapters, then publishes their shared grouped projection.</summary>
    /// <param name="catalogue">The current scan's indexed banks and loose-file group.</param>
    /// <param name="status">The initiating source's retained status authority.</param>
    private void ShowCatalogue(IReadOnlyList<AudioSource> catalogue, IWindowWorkflowServices status)
    {
        if (_disposed || _catalogueCancellation.IsCancellationRequested) return;
        _catalogue = catalogue;
        var snapshot = Workflow.Workspace.Session.Current;
        if (snapshot is null || snapshot.CancellationToken != _catalogueCancellation) return;
        _thumbnailSnapshot = snapshot;
        _checks = new AweMultitool.Core.Browsing.AudioCheckSelection(snapshot, catalogue);
        _all = catalogue.Select(source => new AudioContainerRow(source, Workflow.Window.Localization.Language.Catalog)).ToList();
        foreach (var group in _all)
        {
            _groupRows.Add(group.Presentation, group);
            BindAudioChecks(group);
            ((INotifyCollectionChanged)group.Filter.VisibleItems).CollectionChanged += OnProjectionChanged;
        }
        ApplyFilter(replaceGroups: true);
        RefreshAudioChecks();
        var total = catalogue.Sum(source => source.Live.Count);
        RefreshAudioExportAvailability();
        status.SetStatusResource("AudioBrowser.CatalogStatus", total, catalogue.Count);
    }

    /// <summary>Invalidates old recovery and preview identities before clearing a replaced catalog's native presentation.</summary>
    private void ResetForRootChange()
    {
        Interlocked.Increment(ref _rootGeneration);
        _ = RetireAudioThumbnails().AsTask();
        _selectionJob.Cancel();
        _export?.Cancel();
        _export?.ClearPresentation();

        _selected = null;
        _checks = null;
        _catalogue = [];
        _previewItem = null;
        _updatingProjection = true;
        try
        {
            SoundList.SelectedItem = null;
            _groups.ReplaceItems([]);
            AudioGallery.ResetScrollPositions();
            foreach (var group in _all)
            {
                ((INotifyCollectionChanged)group.Filter.VisibleItems).CollectionChanged -= OnProjectionChanged;
                group.Dispose();
            }
            _all = [];
            _groupRows.Clear();
        }
        finally { _updatingProjection = false; }

        SetExportEnabled(false);
        ExportAllButton.IsEnabled = false;
        RefreshAudioChecks();
        UiText.Bind(ExportContainerButton, ContentControl.ContentProperty, "Audio.ExportContainer");

        ClearSelectedPresentation(null);
    }

    /// <summary>
    ///     Clears every byte- and parser-derived control synchronously before a new selection reads.
    ///     This prevents play/loop actions from pairing the previous payload with the new row's key.
    /// </summary>
    /// <param name="selectedName">The new authored label, or null to restore the empty-source labels.</param>
    private void ClearSelectedPresentation(string? selectedName)
    {
        _playbackVersion++;
        Track(RetirePlaybackAsync());
        _selectedWave = null;
        _selectedMediaMetadata = null;
        RetireSelectedAudio();
        _selectedSnapshot = null;

        if (selectedName is null) UiText.Bind(NowPlayingName, TextBlock.TextProperty, "Audio.Idle");
        else UiText.SetValue(NowPlayingName, TextBlock.TextProperty, selectedName);
        UiText.SetValue(NowPlayingFormat, TextBlock.TextProperty, "");
        UiText.SetValue(PlayerNote, TextBlock.TextProperty, "");
        PlayerNote.Visibility = Visibility.Collapsed;
        LoopButton.IsEnabled = false;
        LoopButton.IsChecked = false;

        DetailsPane.Clear();
    }

    /// <summary>Supplies indexed group and leaf fields to shared matching, without recovery or decoder work.</summary>
    /// <param name="presentation">The retained group identity requested by shared filtering.</param>
    /// <returns>The original heading name and the searchable fields of available child occurrences.</returns>
    private IEnumerable<string?> GroupSearchFields(ThumbnailGroup presentation)
    {
        yield return presentation.DisplayName;
        if (!_groupRows.TryGetValue(presentation, out var group)) yield break;
        foreach (var item in group.Items)
            foreach (var field in item.SearchFields) yield return field;
    }

    /// <summary>Changes only the shared visibility projection when the search text changes.</summary>
    /// <param name="sender">The retained shared toolbar.</param>
    /// <param name="e">The query notification.</param>
    private void Filter_TextChanged(object? sender, EventArgs e)
    {
        if (_constructed && !_disposed) ApplyFilter(resetChangedResults: true);
    }

    /// <summary>Projects stable groups and leaves while ignoring native reset-induced selection changes.</summary>
    /// <param name="replaceGroups">Whether a new catalog replaces the shared outer source.</param>
    /// <param name="resetChangedResults">Whether a search change starts actually different results at the beginning.</param>
    private void ApplyFilter(bool replaceGroups = false, bool resetChangedResults = false)
    {
        if (_disposed) return;
        _updatingProjection = true;
        _projectionChanged = false;
        try
        {
            var query = SearchToolbar.Query;
            var searching = !string.IsNullOrWhiteSpace(query);
            foreach (var group in _all)
                group.Filter.SetFilter(query, searching || group.Presentation.IsExpanded ? null : _ => false);
            if (replaceGroups) _groups.ReplaceItems(_all.Select(group => group.Presentation));
            var showRecoveryCandidates = RecoveredCheckBox.IsChecked == true;
            _groups.SetFilter(query, presentation => showRecoveryCandidates ||
                _groupRows[presentation].LiveItems.Length > 0);
            if (replaceGroups || resetChangedResults && _projectionChanged) AudioGallery.ResetScrollPositions();
            if (_previewItem is { } selected && _groups.VisibleItems.Any(presentation =>
                    _groupRows[presentation].Filter.VisibleItems.Contains(selected)))
                SoundList.SelectedItem = selected;
        }
        finally { _updatingProjection = false; }
        RefreshSelectVisible();
    }

    /// <summary>Records committed visibility changes without forcing scrolling during group expansion or recovery.</summary>
    /// <param name="sender">An exact shared outer or leaf projection.</param>
    /// <param name="e">The committed collection notification.</param>
    private void OnProjectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => _projectionChanged = true;

    /// <summary>Invalidates pending recovery and its prior results without recreating live tiles or selecting audio.</summary>
    /// <param name="sender">The explicit source-recovery checkbox.</param>
    /// <param name="e">The changed discovery option.</param>
    private void Recovered_Changed(object sender, RoutedEventArgs e)
    {
        if (!_constructed || _disposed) return;
        try
        {
            _updatingProjection = true;
            try
            {
                foreach (var group in _all)
                {
                    group.ResetRecovery(Workflow.Window.Localization.Language.Catalog);
                    if (HasCurrentChecks) _checks!.SetRecovered(group.Source, []);
                }
            }
            finally { _updatingProjection = false; }
            RefreshAudioChecks();
            ApplyFilter();
        }
        catch (Exception ex) { Workflow.Window.ReportFailure(nameof(AudioTab), ex); }
    }

    /// <summary>Plays only an explicitly focused new leaf, retaining playback through search and layout changes.</summary>
    /// <param name="sender">The shared gallery's native leaf selection surface.</param>
    /// <param name="e">The native selection notification.</param>
    private async void SoundList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_disposed || !_constructed || _updatingProjection || _catalogueCancellation.IsCancellationRequested ||
            SoundList.SelectedItem is not AudioEntryRow entry || ReferenceEquals(entry, _previewItem) ||
            !_groups.VisibleItems.Any(group => _groupRows[group].Filter.VisibleItems.Contains(entry))) return;
        var revision = ++_selectionStatusRevision;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureCurrentSourceStatus(),
            () => !_disposed && revision == _selectionStatusRevision && ReferenceEquals(_previewItem, entry));
        try
        {
            _previewItem = entry;
            var selection = SelectAsync(entry.Reference);
            Track(selection);
            await selection;
        }
        catch (Exception ex) { if (!_disposed) status.ReportFailure(nameof(AudioTab), ex); }
    }

    /// <summary>Expands or collapses one native group header independently of preview selection.</summary>
    /// <param name="sender">The retained shared gallery.</param>
    /// <param name="presentation">The exact group header activated by the user.</param>
    private void OnGroupExpansionRequested(object? sender, ThumbnailGroup presentation)
    {
        if (_disposed || _catalogueCancellation.IsCancellationRequested ||
            !_groupRows.TryGetValue(presentation, out var group)) return;
        try
        {
            group.Revision++;
            presentation.IsExpanded = !presentation.IsExpanded;
            if (!presentation.IsExpanded) group.RecoveryCancellation?.Cancel();
            ApplyFilter();
            StartRecovery(group);
        }
        catch (Exception ex) { Workflow.Window.ReportFailure(nameof(AudioTab), ex); }
    }

    /// <summary>Starts at most one recovery operation per bank; later requests wait for canceled work to drain.</summary>
    /// <param name="group">The current source adapter whose explicit expansion may request recovery.</param>
    private void StartRecovery(AudioContainerRow group)
    {
        if (_disposed || _catalogueCancellation.IsCancellationRequested || group.IsRecovering ||
            !group.Presentation.IsExpanded || group.RecoveryLoaded || group.Source.IsLooseFiles ||
            RecoveredCheckBox.IsChecked != true || !_groupRows.ContainsKey(group.Presentation)) return;
        group.IsRecovering = true;
        Track(RecoverGroupAsync(group, _rootGeneration, group.Revision));
    }

    /// <summary>Retains the exact source until recovery drains and publishes only the current expansion/option revision.</summary>
    /// <param name="group">The exact bank adapter, retained even if a new catalog replaces it.</param>
    /// <param name="generation">The catalog generation that requested the work.</param>
    /// <param name="revision">The expansion and recovery-option revision that requested the work.</param>
    /// <returns>Completion after source release; operational failures are reported only for a still-current request.</returns>
    private async Task RecoverGroupAsync(AudioContainerRow group, long generation, long revision)
    {
        CancellationTokenSource? cancellation = null;
        BrowserSnapshot? snapshot = null;
        var status = Workflow.CaptureStatus(() => snapshot is not null &&
            IsCurrentRecovery(group, generation, revision, snapshot));
        try
        {
            await using var lease = _folder?.AcquireCurrent();
            if (lease is null || lease.Snapshot.CancellationToken != _catalogueCancellation) return;
            snapshot = lease.Snapshot;
            if (!IsCurrentRecovery(group, generation, revision, snapshot)) return;
            cancellation = CancellationTokenSource.CreateLinkedTokenSource(snapshot.CancellationToken);
            group.RecoveryCancellation = cancellation;
            var recoveryToken = cancellation.Token;
            await _recoverySlot.WaitAsync(recoveryToken);
            try
            {
                recoveryToken.ThrowIfCancellationRequested();
                if (!IsCurrentRecovery(group, generation, revision, snapshot)) return;
                status.SetStatusResource("Status.AudioTabxaml.3", group.Source.DisplayName);
                var references = await Task.Run(() => RecoverReferences(group.Source, recoveryToken), recoveryToken);
                if (!IsCurrentRecovery(group, generation, revision, snapshot) || cancellation.IsCancellationRequested) return;
                _updatingProjection = true;
                try
                {
                    _checks?.SetRecovered(group.Source, references);
                    group.SetRecovered(references, Workflow.Window.Localization.Language.Catalog);
                    BindAudioChecks(group);
                }
                finally { _updatingProjection = false; }
                RefreshAudioChecks();
                ApplyFilter();
                status.SetStatusResource("Status.AudioTabxaml.4", group.Source.DisplayName,
                    group.LiveItems.Length + references.Count);
            }
            finally { _recoverySlot.Release(); }
        }
        catch (OperationCanceledException) when (cancellation?.IsCancellationRequested == true ||
            snapshot is null || !IsCurrentRecovery(group, generation, revision, snapshot))
        {
            // Canceled or replaced recovery requests must not publish a failure to the current pane.
        }
        catch (Exception ex)
        {
            if (snapshot is not null && IsCurrentRecovery(group, generation, revision, snapshot))
                status.ReportFailure(nameof(AudioTab), ex);
        }
        finally
        {
            if (ReferenceEquals(group.RecoveryCancellation, cancellation)) group.RecoveryCancellation = null;
            cancellation?.Dispose();
            group.IsRecovering = false;
            // Re-expansion can request a newer revision while an uncancelable parser section drains.
            // It starts only here, after the prior operation has released its source lease.
            if (!_disposed && generation == _rootGeneration && group.Revision != revision)
                StartRecovery(group);
        }
    }

    /// <summary>Rejects late results and status updates after source, recovery-option or expansion changes.</summary>
    /// <param name="group">The requested bank adapter.</param>
    /// <param name="generation">Its captured catalog generation.</param>
    /// <param name="revision">Its captured expansion/option revision.</param>
    /// <param name="snapshot">The exact leased browser source.</param>
    /// <returns>Whether this request may still publish to the retained pane.</returns>
    private bool IsCurrentRecovery(AudioContainerRow group, long generation, long revision, BrowserSnapshot snapshot) =>
        !_disposed && generation == _rootGeneration && group.Revision == revision &&
        group.Presentation.IsExpanded && RecoveredCheckBox.IsChecked == true &&
        _groupRows.TryGetValue(group.Presentation, out var current) && ReferenceEquals(current, group) &&
        _folder?.IsCurrent(snapshot) == true;

    /// <summary>Runs explicit recovery through one borrowed file cursor with bounded, cancellable reads.</summary>
    /// <param name="source">The non-loose bank selected for explicit recovery.</param>
    /// <param name="cancellationToken">Cancellation from its source and expansion lifetime.</param>
    /// <returns>Nonduplicate, nonsilent recovered occurrences, retaining those found before an unreadable section.</returns>
    /// <exception cref="OperationCanceledException">The request was canceled before publication.</exception>
    private static List<AudioRef> RecoverReferences(AudioSource source, CancellationToken cancellationToken)
    {
        List<AudioRef> references = [];
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = File.OpenRead(source.Path);
            foreach (var reference in AudioCatalog.Recover(source.Path, stream, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!reference.IsDuplicateOfLiveChunk && !reference.IsSilent) references.Add(reference);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // Preserve the reader's live-only fallback when explicit carving cannot finish.
        }
        cancellationToken.ThrowIfCancellationRequested();
        return references;
    }

    /// <summary>Refreshes existing group and tile captions without changing query results, selection or playback.</summary>
    /// <param name="sender">The window's display-language service.</param>
    /// <param name="e">The completed language update.</param>
    private void OnDisplayLanguageChanged(object? sender, EventArgs e)
    {
        if (_disposed) return;
        foreach (var group in _all) group.RefreshMetadata(Workflow.Window.Localization.Language.Catalog);
        _previewItem?.SetDisplayCatalog(Workflow.Window.Localization.Language.Catalog);
        if (_selectedAudio is not null) UpdatePlayingFormat(_selectedWave, _selectedMediaMetadata);
    }

    /// <summary>Reports a failed workflow-preference write without resetting the chosen browser mode.</summary>
    /// <param name="sender">The retained shared toolbar.</param>
    /// <param name="error">The original settings failure.</param>
    private void OnViewSettingsFailed(object? sender, Exception error) => Workflow.Window.ReportFailure(nameof(AudioTab), error);

    /// <summary>Prepares the selected original audio while retaining its source snapshot and original autoplay eligibility.</summary>
    /// <param name="reference">The selected row's source identity and payload extent.</param>
    /// <returns>Completion after the existing selection job publishes or retires its read.</returns>
    private async Task SelectAsync(AudioRef reference)
    {
        _selected = reference;
        ClearSelectedPresentation(reference.Name);
        UiText.Bind(NowPlayingFormat, TextBlock.TextProperty, "Audio.Reading");
        SetExportEnabled(true);
        UiText.Bind(ExportContainerButton, ContentControl.ContentProperty, reference.Origin == AudioOrigin.LooseFile
            ? "Audio.ExportLoose" : "Audio.ExportContainer");

        try
        {
            await using var lease = _folder?.AcquireCurrent();
            if (lease is null) return;
            var snapshot = lease.Snapshot;
            _selectedSnapshot = snapshot;
            var presentationVersion = AudioPlayback.PresentationVersion;
            var autoPlay = AudioPlayback.IsPresentationActive;
            await _selectionJob.RunAsync(
                token => AweOperations.PrepareAudioPreviewAsync(reference, token),
                prepared =>
                {
                    if (_disposed || _folder?.IsCurrent(snapshot) != true || !ReferenceEquals(_selected, reference))
                        throw new OperationCanceledException("The audio selection was replaced.", snapshot.CancellationToken);
                    Present(reference, prepared, autoPlay && AudioPlayback.IsPresentationActive &&
                        presentationVersion == AudioPlayback.PresentationVersion);
                }, snapshot.CancellationToken);
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            if (!_disposed && ReferenceEquals(_selected, reference) &&
                _selectedSnapshot is { } current && _folder?.IsCurrent(current) == true)
            {
                UiText.SetValue(NowPlayingFormat, TextBlock.TextProperty, "");
                UiText.Bind(PlayerNote, TextBlock.TextProperty, "Audio.ReadFailed", ex.Message);
                PlayerNote.Visibility = Visibility.Visible;
            }
        }
    }

    /// <summary>Retains decoded selection details and enables explicit replay, starting only while the audio pane is active.</summary>
    /// <param name="reference">The still-current sound identity associated with these bytes.</param>
    /// <param name="prepared">The independently owned original file and metadata parsed from its exact bytes.</param>
    /// <param name="autoPlay">Whether the initial read completed without leaving its original active presentation.</param>
    private void Present(AudioRef reference, AudioPreviewSelection prepared, bool autoPlay)
    {
        var wave = prepared.Wave;

        UiText.SetValue(NowPlayingName, TextBlock.TextProperty, reference.Origin == AudioOrigin.LooseFile
            ? Path.GetFileName(reference.RelativePath) : reference.Name);
        UpdatePlayingFormat(wave);
        PlayerNote.Visibility = Visibility.Collapsed;

        var canLoop = wave is not null && WaveLoopRenderer.CanRender(wave);
        LoopButton.IsEnabled = canLoop;
        if (!canLoop)
        {
            LoopButton.IsChecked = false;
        }

        UpdateDetails(reference, wave);
        _selectedAudio = prepared;
        _selectedWave = wave;
        Track(PreparePlaybackAsync(autoPlay));
    }

    /// <summary>Prepares original audio or an authored finite WAVE loop through Windows, then optional shared codec fallback.</summary>
    /// <param name="autoPlay">Whether the unchanged active presentation may start after preparation.</param>
    private async Task PreparePlaybackAsync(bool autoPlay)
    {
        if (_disposed || _selectedAudio is not { } selectedAudio ||
            _selectedSnapshot is not { } snapshot || _selected is not { } reference)
        {
            return;
        }

        var mediaDecoders = Workflow.MediaDecoders;
        var version = ++_playbackVersion;
        var wave = selectedAudio.Wave;
        var looping = wave is not null && LoopButton.IsChecked == true && WaveLoopRenderer.CanRender(wave);
        MediaFileMetadata? admittedMetadata = null;
        IAsyncDisposable? originalLease = selectedAudio.File.AcquireLease();
        try
        {
            await _media.ReplaceAsync(async token =>
            {
                token.ThrowIfCancellationRequested();
                var lease = _folder?.AcquireCurrent();
                PreparedMediaFile? rendered = null;
                try
                {
                    if (lease is null || !ReferenceEquals(lease.Snapshot, snapshot) || _folder?.IsCurrent(snapshot) != true)
                        throw new OperationCanceledException(token);
                    var path = selectedAudio.File.FilePath;
                    if (looping && wave is not null)
                    {
                        var repeats = WaveLoopRenderer.RepeatsFor(wave, LoopPreviewLength);
                        rendered = await PreparedMediaFile.CreateAsync(async (output, cancellation) =>
                        {
                            await using var input = new FileStream(selectedAudio.File.FilePath, FileMode.Open,
                                FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
                            await WaveLoopRenderer.WriteAsync(wave, input, output, repeats, cancellation).ConfigureAwait(false);
                        }, ".wav", WaveLoopRenderer.GetRenderedLength(wave, repeats), token);
                        path = rendered.FilePath;
                    }
                    token.ThrowIfCancellationRequested();
                    var originalName = Path.GetFileName(reference.Origin == AudioOrigin.LooseFile ? reference.SourcePath : reference.Name);
                    if (string.IsNullOrWhiteSpace(originalName)) originalName = Path.GetFileName(path);
                    var mediaInput = new MediaDecoderInput(path, originalName);
                    var fileLease = originalLease ?? throw new InvalidOperationException("Audio preview ownership was already transferred.");
                    var inputOwner = rendered is null
                        ? new MediaInputOwner(fileLease, lease)
                        : new MediaInputOwner(rendered, fileLease, lease);
                    // The shared factory owns all prerequisites on entry, including cancellation or failed admission.
                    rendered = null;
                    originalLease = null;
                    lease = null;
                    var prepared = await WindowsFirstMediaInput.CreateAsync(mediaInput, inputOwner, mediaDecoders, token);
                    if (prepared.MediaMetadata is not { AudioTrackCount: > 0 } metadata)
                    {
                        var failure = new InvalidDataException("The selected file has no supported audio track.");
                        try { await prepared.DisposeAsync(); }
                        catch (Exception cleanupFailure)
                        {
                            failure.Data[WindowsFirstMediaInput.CleanupFailureDataKey] = cleanupFailure;
                            failure.Data[WindowsFirstMediaInput.RetirementDataKey] = prepared;
                        }
                        throw failure;
                    }
                    admittedMetadata = metadata;
                    return prepared;
                }
                finally
                {
                    try { if (rendered is not null) await rendered.DisposeAsync(); }
                    finally { if (lease is not null) await lease.DisposeAsync(); }
                }
            }, autoPlay, snapshot.CancellationToken);
            if (!_disposed && version == _playbackVersion && ReferenceEquals(_selected, reference) &&
                ReferenceEquals(_selectedAudio, selectedAudio) && _folder?.IsCurrent(snapshot) == true &&
                admittedMetadata is not null)
            {
                _selectedMediaMetadata = admittedMetadata;
                if (_previewItem is { } item && ReferenceEquals(item.Reference, reference))
                    item.SetPreviewMetadata(admittedMetadata);
                UpdatePlayingFormat(wave, admittedMetadata);
                UpdateDetails(reference, wave, admittedMetadata);
            }
        }
        catch (OperationCanceledException) { /* A replaced source or preview has no current error to display. */ }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
                                      ArgumentException or NotSupportedException or TimeoutException or System.Runtime.InteropServices.COMException)
        {
            if (!_disposed && version == _playbackVersion && ReferenceEquals(_selected, reference) &&
                _folder?.IsCurrent(snapshot) == true)
            {
                OnPlayerFailed(this, ex.Message);
            }
        }
        finally
        {
            if (originalLease is not null) await originalLease.DisposeAsync();
        }
    }

    /// <summary>Rebuilds the authored PCM loop variant while retaining the selected source and shared controls.</summary>
    /// <param name="sender">The existing workflow-specific loop toggle.</param>
    /// <param name="e">The native click notification.</param>
    private async void Loop_Click(object sender, RoutedEventArgs e)
    {
        var selected = _selected;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureCurrentSourceStatus(),
            () => !_disposed && ReferenceEquals(_selected, selected));
        try
        {
            var preparation = PreparePlaybackAsync(AudioPlayback.IsPresentationActive);
            var version = _playbackVersion;
            status = WindowWorkflowContext.CaptureStatus(status, () => version == _playbackVersion);
            Track(preparation);
            await preparation;
        }
        catch (Exception ex) { status.ReportFailure(nameof(AudioTab), ex); }
    }

    /// <summary>Displays only the shared owner's current native playback failure.</summary>
    /// <param name="sender">The retained shared media owner.</param>
    /// <param name="message">The current source's failure description.</param>
    private void OnPlayerFailed(object? sender, string message)
    {
        UiText.Bind(PlayerNote, TextBlock.TextProperty, "Audio.PlaybackFailed", message);
        PlayerNote.Visibility = Visibility.Visible;
    }

    /// <summary>Switches the retained domain details and export controls without altering playback or checked scope.</summary>
    /// <param name="sender">The workflow panel selector.</param>
    /// <param name="args">The native selection notification.</param>
    private void PanelSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_constructed)
        {
            return;
        }

        var showingDetails = ReferenceEquals(sender.SelectedItem, DetailsPanelItem);
        DetailsPane.Visibility = showingDetails ? Visibility.Visible : Visibility.Collapsed;
        ExportPane.Visibility = showingDetails ? Visibility.Collapsed : Visibility.Visible;
    }
}
