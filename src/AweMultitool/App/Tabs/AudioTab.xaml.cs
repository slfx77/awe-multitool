using Slfx77.Multitool.WinUI.Layout;
using System.Collections.ObjectModel;
using AweMultitool.Core.Formats.Audio;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.WinUI.Playback;

namespace AweMultitool;

/// <summary>
///     Browses and plays the game's sounds: container <c>Wave</c> chunks, standalone RIFF files and what
///     is still readable in container free space.
/// </summary>
public sealed partial class AudioTab : UserControl, IAsyncDisposable
{
    /// <summary>How much audio a looping preview should be able to play before it runs out.</summary>
    private static readonly TimeSpan LoopPreviewLength = TimeSpan.FromMinutes(5);

    private readonly ExportRun _export;
    private readonly NativeMediaSession _media;
    private readonly List<Task> _pending = [];
    private readonly LatestOnlyJob _scanJob = new();
    private readonly LatestOnlyJob _selectionJob = new();

    private readonly ObservableCollection<ListRow> _visible = [];

    private List<ListRow> _all = [];
    private IReadOnlyList<AudioSource> _catalogue = [];

    /// <summary>
    ///     False until initialization finishes, so initial checkbox/selector events do not access unassigned fields.
    /// </summary>
    private bool _constructed;

    private bool _disposed;
    private SharedFolderBinding? _folder;
    private long _rootGeneration;
    private AudioRef? _selected;
    private byte[]? _selectedPayload;
    private WaveFile? _selectedWave;
    private BrowserSnapshot? _selectedSnapshot;
    private int _playbackVersion;
    private Task? _disposeTask;

    /// <summary>Creates the retained sound catalog, domain details and shared native player owner.</summary>
    public AudioTab()
    {
        InitializeComponent();
        SoundList.ItemsSource = _visible;

        _media = new NativeMediaSession(AudioPlayback);
        _media.Failed += OnPlayerFailed;
        _export = new ExportRun(ExportProgress, ExportStatus);

        Loaded += OnLoaded;
        _constructed = true;
    }

    /// <summary>Retires decoded and prepared audio when the window replaces its source, retaining native volume.</summary>
    internal void StopPlayback()
    {
        _selectionJob.Cancel();
        _selectedSnapshot = null;
        _selectedPayload = null;
        _selectedWave = null;
        _playbackVersion++;
        Track(RetirePlaybackAsync());
    }

    /// <summary>Cancels selection work and drains prepared source ownership before the window source is retired.</summary>
    /// <returns>The shared asynchronous teardown, reused for repeated disposal requests.</returns>
    public ValueTask DisposeAsync() => new(_disposeTask ??= DisposeCoreAsync());

    /// <summary>Releases domain jobs and the shared player owner before disposing the native view.</summary>
    private async Task DisposeCoreAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Loaded -= OnLoaded;
        _media.Failed -= OnPlayerFailed;
        var mediaDisposal = _media.DisposeAsync();
        try
        {
            try
            {
                _folder?.Dispose();
                _scanJob.Dispose();
                _selectionJob.Dispose();
                _export.Dispose();
            }
            finally { await Task.WhenAll(_pending); }
        }
        finally
        {
            try { await mediaDisposal; }
            finally { AudioPlayback.Dispose(); }
        }
    }

    /// <summary>Retains asynchronous read, preparation and cleanup work until window teardown drains it.</summary>
    /// <param name="task">A task whose caller or body observes its operational failures.</param>
    private void Track(Task task)
    {
        _pending.RemoveAll(item => item.IsCompleted);
        _pending.Add(task);
    }

    /// <summary>Detaches the native player immediately and observes cleanup without changing a later selection's status.</summary>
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
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;

        try
        {
            PanelSelector.SelectedItem = DetailsPanelItem;
            _ = new PanelWidthClamp(ContentColumnsGrid, ListColumn, PlayerColumn, SidePanelColumn);

            _folder = new SharedFolderBinding(
                this, nameof(AudioTab), path => FolderText.Text = path, LoadAsync);
            _folder.Sync();
        }
        catch (Exception ex)
        {
            TabChrome.Report(nameof(AudioTab), ex);
        }
    }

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
            TabChrome.Report(nameof(AudioTab), ex);
        }
    }

    private Task LoadAsync(string root, CancellationToken cancellationToken)
    {
        // A root change invalidates everything backed by the old paths before scanning can yield.
        // The scan itself is latest-only, so a slow first folder can never overwrite a newer pick.
        ResetForRootChange();
        TabChrome.SetStatusResource("Status.AudioTabxaml.1");

        return _scanJob.RunAsync(
            token => AudioCatalog.Scan(root, token),
            ShowCatalogue, cancellationToken);
    }

    private void ShowCatalogue(IReadOnlyList<AudioSource> catalogue)
    {
        _catalogue = catalogue;
        _all =
        [
            .. catalogue.Select(source => (ListRow)new AudioContainerRow
            {
                Source = source,
                DisplayName = source.DisplayName,
                Summary = $"{source.Live.Count} sound(s), {source.Duration.TotalSeconds:F0}s"
            })
        ];

        ApplyFilter();

        var total = catalogue.Sum(source => source.Live.Count);
        ExportAllButton.IsEnabled = total > 0;
        var minutes = catalogue.Aggregate(TimeSpan.Zero, (sum, source) => sum + source.Duration);
        TabChrome.SetStatusResource("Status.AudioTabxaml.2", total, catalogue.Count, minutes.TotalMinutes);
    }

    private void ResetForRootChange()
    {
        Interlocked.Increment(ref _rootGeneration);
        _selectionJob.Cancel();
        _export.Cancel();

        _selected = null;
        _catalogue = [];
        _all = [];
        SoundList.SelectedItem = null;
        _visible.Clear();

        SetExportEnabled(false);
        ExportAllButton.IsEnabled = false;
        UiText.Bind(ExportContainerButton, ContentControl.ContentProperty, "Audio.ExportContainer");
        CancelExportButton.Visibility = Visibility.Collapsed;
        ExportProgress.Visibility = Visibility.Collapsed;
        ExportStatus.Text = "";

        ClearSelectedPresentation(null);
    }

    /// <summary>
    ///     Clears every byte- and parser-derived control synchronously before a new selection reads.
    ///     This prevents play/loop actions from pairing the previous payload with the new row's key.
    /// </summary>
    private void ClearSelectedPresentation(string? selectedName)
    {
        _playbackVersion++;
        Track(RetirePlaybackAsync());
        _selectedWave = null;
        _selectedPayload = null;
        _selectedSnapshot = null;

        if (selectedName is null) UiText.Bind(NowPlayingName, TextBlock.TextProperty, "Audio.Idle");
        else UiText.SetValue(NowPlayingName, TextBlock.TextProperty, selectedName);
        NowPlayingFormat.Text = "";
        PlayerNote.Text = "";
        PlayerNote.Visibility = Visibility.Collapsed;
        LoopButton.IsEnabled = false;
        LoopButton.IsChecked = false;

        if (selectedName is null) UiText.Bind(DetailsName, TextBlock.TextProperty, "Common.NothingSelected");
        else UiText.SetValue(DetailsName, TextBlock.TextProperty, selectedName);
        DetailsFacts.Children.Clear();
        LoopFacts.Children.Clear();
        LoopSection.Visibility = Visibility.Collapsed;
        CueFacts.Children.Clear();
        CueSection.Visibility = Visibility.Collapsed;
        CreditsFacts.Children.Clear();
        CreditsSection.Visibility = Visibility.Collapsed;
        DetailsNote.Text = "";
        DetailsNote.Visibility = Visibility.Collapsed;
    }

    private void Filter_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_constructed)
        {
            ApplyFilter();
        }
    }

    private void ApplyFilter()
    {
        var filter = FilterBox.Text;
        _visible.Clear();

        foreach (var row in _all)
        {
            if (string.IsNullOrWhiteSpace(filter))
            {
                _visible.Add(row);

                if (row is AudioContainerRow { IsExpanded: true, CachedChildren: { } children })
                {
                    foreach (var child in children)
                    {
                        _visible.Add(child);
                    }
                }

                continue;
            }

            if (row is not AudioContainerRow container)
            {
                if (row.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase))
                {
                    _visible.Add(row);
                }

                continue;
            }

            // A loose install is represented by one top-level row, so filtering only that row's
            // label would make all 4,298 relative filenames undiscoverable. Live references are
            // already indexed and cheap to project; cached recoveries join the search after their
            // container has explicitly been carved.
            var candidates = container.CachedChildren is { } cached
                ? cached.OfType<AudioEntryRow>()
                : container.Source.Live.Select(NewRow);
            var matches = candidates.Where(child =>
                    child.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                    child.Reference.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                    child.Reference.RelativePath.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (!row.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                matches.Count == 0)
            {
                continue;
            }

            _visible.Add(row);
            foreach (var child in matches)
            {
                _visible.Add(child);
            }
        }
    }

    private async void Recovered_Changed(object sender, RoutedEventArgs e)
    {
        if (!_constructed)
        {
            return;
        }

        try
        {
            // Every cached child list was built under the old setting, so drop them all.
            foreach (var container in _all.OfType<AudioContainerRow>())
            {
                container.CachedChildren = null;
                container.IsExpanded = false;
            }

            ApplyFilter();
            await Task.CompletedTask;
        }
        catch (Exception ex)
        {
            TabChrome.Report(nameof(AudioTab), ex);
        }
    }

    private async void SoundList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (SoundList.SelectedItem is AudioContainerRow container)
            {
                // A container is a heading, not something to play.
                SoundList.SelectedItem = null;
                await ToggleContainerAsync(container);
                return;
            }

            if (SoundList.SelectedItem is AudioEntryRow entry)
            {
                var selection = SelectAsync(entry.Reference);
                Track(selection);
                await selection;
            }
        }
        catch (Exception ex)
        {
            TabChrome.Report(nameof(AudioTab), ex);
        }
    }

    /// <summary>Splices a container's sounds in below it, or takes them back out.</summary>
    private async Task ToggleContainerAsync(AudioContainerRow container)
    {
        var filtering = !string.IsNullOrWhiteSpace(FilterBox.Text);
        if (container.IsExpanded)
        {
            container.IsExpanded = false;
            if (filtering)
            {
                ApplyFilter();
                return;
            }

            var index = _visible.IndexOf(container);
            while (index >= 0 && index + 1 < _visible.Count && _visible[index + 1] is AudioEntryRow)
            {
                _visible.RemoveAt(index + 1);
            }

            return;
        }

        if (container.CachedChildren is null)
        {
            var includeRecovered = RecoveredCheckBox.IsChecked == true;
            var source = container.Source;
            TabChrome.SetStatusResource("Status.AudioTabxaml.3", source.DisplayName);
            // Container expansion precedes sound selection and does not share that selection's cancellation.
            container.CachedChildren = await Task.Run(() => BuildChildren(source, includeRecovered), CancellationToken.None);
            TabChrome.SetStatusResource("Status.AudioTabxaml.4", source.DisplayName, container.CachedChildren.Count);
        }

        container.IsExpanded = true;
        if (filtering)
        {
            // Filtered children are projected by ApplyFilter rather than spliced into the live
            // collection; inserting here would duplicate the matching rows already on screen.
            ApplyFilter();
            return;
        }

        var at = _visible.IndexOf(container);
        if (at < 0)
        {
            return;
        }

        for (var i = 0; i < container.CachedChildren.Count; i++)
        {
            _visible.Insert(at + 1 + i, container.CachedChildren[i]);
        }
    }

    private static List<ListRow> BuildChildren(AudioSource source, bool includeRecovered)
    {
        var rows = new List<ListRow>();

        foreach (var reference in source.Live)
        {
            rows.Add(NewRow(reference));
        }

        if (!includeRecovered || source.IsLooseFiles)
        {
            return rows;
        }

        try
        {
            var data = File.ReadAllBytes(source.Path);
            foreach (var reference in AudioCatalog.Recover(source.Path, data))
            {
                // A carved payload identical to a live chunk is a stale copy left by a rewrite, not a
                // recovery, and listing it twice would only be confusing.
                if (!reference.IsDuplicateOfLiveChunk && !reference.IsSilent)
                {
                    rows.Add(NewRow(reference));
                }
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // A container that will not carve still lists its live sounds.
        }

        return rows;
    }

    private static AudioEntryRow NewRow(AudioRef reference) => new()
    {
        Reference = reference,
        DisplayName = reference.Origin == AudioOrigin.LooseFile
            ? reference.RelativePath
            : reference.Name,
        Summary = AudioEntryRow.Describe(reference)
    };

    /// <summary>Reads the selected WAVE while retaining its source snapshot and the original autoplay eligibility.</summary>
    /// <param name="reference">The selected row's source identity and payload extent.</param>
    private async Task SelectAsync(AudioRef reference)
    {
        _selected = reference;
        ClearSelectedPresentation(reference.Name);
        NowPlayingFormat.Text = "Reading…";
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
                _ => AudioCatalog.ReadPayload(reference),
                payload =>
                {
                    if (!_disposed && _folder?.IsCurrent(snapshot) == true && ReferenceEquals(_selected, reference))
                        Present(reference, payload, autoPlay && AudioPlayback.IsPresentationActive &&
                            presentationVersion == AudioPlayback.PresentationVersion);
                }, snapshot.CancellationToken);
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            if (!_disposed && ReferenceEquals(_selected, reference) &&
                _selectedSnapshot is { } current && _folder?.IsCurrent(current) == true)
            {
                NowPlayingFormat.Text = "";
                PlayerNote.Text = $"Cannot read this sound: {ex.Message}";
                PlayerNote.Visibility = Visibility.Visible;
            }
        }
    }

    /// <summary>Retains decoded selection details and enables explicit replay, starting only while the audio pane is active.</summary>
    /// <param name="reference">The still-current sound identity associated with these bytes.</param>
    /// <param name="payload">The complete WAVE payload returned by the current selection job.</param>
    /// <param name="autoPlay">Whether the initial read completed without leaving its original active presentation.</param>
    private void Present(AudioRef reference, byte[] payload, bool autoPlay)
    {
        _selectedPayload = payload;

        try
        {
            _selectedWave = WaveFile.Read(payload);
        }
        catch (InvalidDataException ex)
        {
            _selectedWave = null;
            NowPlayingFormat.Text = "";
            PlayerNote.Text = $"Cannot read this sound: {ex.Message}";
            PlayerNote.Visibility = Visibility.Visible;
            return;
        }

        UiText.SetValue(NowPlayingName, TextBlock.TextProperty, reference.Name);
        NowPlayingFormat.Text = _selectedWave.Format.Describe();
        PlayerNote.Visibility = Visibility.Collapsed;

        var canLoop = WaveLoopRenderer.CanRender(_selectedWave);
        LoopButton.IsEnabled = canLoop;
        if (!canLoop)
        {
            LoopButton.IsChecked = false;
        }

        UpdateDetails(reference, _selectedWave);
        Track(PreparePlaybackAsync(autoPlay));
    }

    /// <summary>Prepares the current WAVE or its authored finite loop using shared native source ownership.</summary>
    /// <param name="autoPlay">Whether the unchanged active presentation may start after preparation.</param>
    private async Task PreparePlaybackAsync(bool autoPlay)
    {
        if (_disposed || _selectedWave is not { } wave || _selectedPayload is not { } payload ||
            _selectedSnapshot is not { } snapshot || _selected is not { } reference)
        {
            return;
        }

        var version = ++_playbackVersion;
        var looping = LoopButton.IsChecked == true && WaveLoopRenderer.CanRender(wave);
        try
        {
            await _media.ReplaceAsync(async token =>
            {
                token.ThrowIfCancellationRequested();
                var lease = _folder?.AcquireCurrent();
                if (lease is null) throw new OperationCanceledException(token);
                try
                {
                    if (!ReferenceEquals(lease.Snapshot, snapshot) || _folder?.IsCurrent(snapshot) != true)
                        throw new OperationCanceledException(token);
                    var bytes = looping
                        ? await Task.Run(() => WaveLoopRenderer.Render(wave, payload,
                            WaveLoopRenderer.RepeatsFor(wave, LoopPreviewLength)), token)
                        : payload;
                    token.ThrowIfCancellationRequested();
                    var waveformSource = await Task.Run(() => WavePcmSourceAdapter.TryCreateFactory(bytes, token), token);
                    var prepared = await PreparedMediaInput.FromWaveAsync(bytes, token, lease);
                    lease = null;
                    try
                    {
                        if (waveformSource is not null) prepared.WithWaveformSource(waveformSource);
                        return prepared;
                    }
                    catch
                    {
                        await prepared.DisposeAsync();
                        throw;
                    }
                }
                finally
                {
                    if (lease is not null) await lease.DisposeAsync();
                }
            }, autoPlay, snapshot.CancellationToken);
        }
        catch (OperationCanceledException) { /* A replaced source or preview has no current error to display. */ }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
                                      ArgumentException or System.Runtime.InteropServices.COMException)
        {
            if (!_disposed && version == _playbackVersion && ReferenceEquals(_selected, reference) &&
                _folder?.IsCurrent(snapshot) == true)
            {
                OnPlayerFailed(this, ex.Message);
            }
        }
    }

    /// <summary>Rebuilds the authored PCM loop variant while retaining the selected source and shared controls.</summary>
    /// <param name="sender">The existing workflow-specific loop toggle.</param>
    /// <param name="e">The native click notification.</param>
    private async void Loop_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var preparation = PreparePlaybackAsync(AudioPlayback.IsPresentationActive);
            Track(preparation);
            await preparation;
        }
        catch (Exception ex) { TabChrome.Report(nameof(AudioTab), ex); }
    }

    /// <summary>Displays only the shared owner's current native playback failure.</summary>
    /// <param name="sender">The retained shared media owner.</param>
    /// <param name="message">The current source's failure description.</param>
    private void OnPlayerFailed(object? sender, string message)
    {
        PlayerNote.Text = $"Playback failed: {message}";
        PlayerNote.Visibility = Visibility.Visible;
    }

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
