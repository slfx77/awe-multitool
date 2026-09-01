using System.Collections.ObjectModel;
using AweMultitool.Core.Formats.Audio;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace AweMultitool;

/// <summary>
/// Browses and plays the game's sounds: container <c>Wave</c> chunks, standalone RIFF files and what
/// is still readable in container free space.
/// </summary>
public sealed partial class AudioTab : UserControl, IDisposable
{
    /// <summary>How much audio a looping preview should be able to play before it runs out.</summary>
    private static readonly TimeSpan LoopPreviewLength = TimeSpan.FromMinutes(5);

    private readonly ObservableCollection<ListRow> _visible = [];
    private readonly LatestOnlyJob _scanJob = new();
    private readonly LatestOnlyJob _selectionJob = new();
    private readonly AudioPlayer _player;
    private readonly ExportRun _export;

    private List<ListRow> _all = [];
    private IReadOnlyList<AudioSource> _catalogue = [];
    private AudioRef? _selected;
    private WaveFile? _selectedWave;
    private byte[]? _selectedPayload;
    private long _rootGeneration;
    private bool _updatingSlider;

    /// <summary>
    /// False until the constructor finishes. A control declaring an initial state — the Recovered box
    /// is checked, the volume slider starts at 80 — raises its change event during
    /// <c>InitializeComponent</c>, when the fields those handlers touch are still null.
    /// </summary>
    private bool _constructed;
    private bool _disposed;
    private SharedFolderBinding? _folder;

    public AudioTab()
    {
        InitializeComponent();
        SoundList.ItemsSource = _visible;

        _player = new AudioPlayer(DispatcherQueue);
        _player.Progressed += OnPlayerProgressed;
        _player.Failed += OnPlayerFailed;
        _player.Volume = VolumeSlider.Value / 100.0;
        _export = new ExportRun(ExportProgress, ExportStatus);

        Loaded += OnLoaded;
        _constructed = true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _folder?.Dispose();
        _scanJob.Dispose();
        _selectionJob.Dispose();
        _export.Dispose();
        _player.Progressed -= OnPlayerProgressed;
        _player.Failed -= OnPlayerFailed;
        _player.Dispose();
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

    private Task LoadAsync(string root)
    {
        // A root change invalidates everything backed by the old paths before scanning can yield.
        // The scan itself is latest-only, so a slow first folder can never overwrite a newer pick.
        ResetForRootChange();
        TabChrome.SetStatus("Scanning for sounds…");

        return _scanJob.RunAsync(
            token => AudioCatalog.Scan(root, token),
            ShowCatalogue);
    }

    private void ShowCatalogue(IReadOnlyList<AudioSource> catalogue)
    {
        _catalogue = catalogue;
        _all = [.. catalogue.Select(source => (ListRow)new AudioContainerRow
        {
            Source = source,
            DisplayName = source.DisplayName,
            Summary = $"{source.Live.Count} sound(s), {source.Duration.TotalSeconds:F0}s",
        })];

        ApplyFilter();

        var total = catalogue.Sum(source => source.Live.Count);
        ExportAllButton.IsEnabled = total > 0;
        var minutes = catalogue.Aggregate(TimeSpan.Zero, (sum, source) => sum + source.Duration);
        TabChrome.SetStatus(
            $"Found {total} sound(s) in {catalogue.Count} source(s), {minutes.TotalMinutes:F1} min.");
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
        ExportContainerButton.Content = "Export this container…";
        CancelExportButton.Visibility = Visibility.Collapsed;
        ExportProgress.Visibility = Visibility.Collapsed;
        ExportStatus.Text = "";

        ClearSelectedPresentation("Select a sound to play.", "Nothing selected");
    }

    /// <summary>
    /// Clears every byte- and parser-derived control synchronously before a new selection reads.
    /// This prevents play/loop actions from pairing the previous payload with the new row's key.
    /// </summary>
    private void ClearSelectedPresentation(string playerName, string detailsName)
    {
        _player.Stop();
        _selectedWave = null;
        _selectedPayload = null;

        NowPlayingName.Text = playerName;
        NowPlayingFormat.Text = "";
        PlayerNote.Text = "";
        PlayerNote.Visibility = Visibility.Collapsed;
        PlayPauseButton.IsEnabled = false;
        StopButton.IsEnabled = false;
        LoopButton.IsEnabled = false;
        LoopButton.IsChecked = false;
        PlaybackSlider.Value = 0;
        CurrentTimeText.Text = "0:00";
        TotalTimeText.Text = "0:00";

        DetailsName.Text = detailsName;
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
                await SelectAsync(entry.Reference);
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
            TabChrome.SetStatus($"Reading {source.DisplayName}…");
            container.CachedChildren = await Task.Run(() => BuildChildren(source, includeRecovered));
            TabChrome.SetStatus($"{source.DisplayName}: {container.CachedChildren.Count} sound(s).");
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
        Summary = AudioEntryRow.Describe(reference),
    };

    private async Task SelectAsync(AudioRef reference)
    {
        _selected = reference;
        ClearSelectedPresentation(reference.Name, reference.Name);
        NowPlayingFormat.Text = "Reading…";
        SetExportEnabled(true);
        ExportContainerButton.Content = reference.Origin == AudioOrigin.LooseFile
            ? "Export loose files…"
            : "Export this container…";

        try
        {
            await _selectionJob.RunAsync(
                _ => AudioCatalog.ReadPayload(reference),
                payload => Present(reference, payload));
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            if (ReferenceEquals(_selected, reference))
            {
                NowPlayingFormat.Text = "";
                PlayerNote.Text = $"Cannot read this sound: {ex.Message}";
                PlayerNote.Visibility = Visibility.Visible;
            }
        }
    }

    private void Present(AudioRef reference, byte[] payload)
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

        NowPlayingName.Text = reference.Name;
        NowPlayingFormat.Text = _selectedWave.Format.Describe();
        PlayerNote.Visibility = Visibility.Collapsed;

        var canLoop = WaveLoopRenderer.CanRender(_selectedWave);
        LoopButton.IsEnabled = canLoop;
        if (!canLoop)
        {
            LoopButton.IsChecked = false;
        }

        UpdateDetails(reference, _selectedWave);
        StartPlayback();
    }

    private void StartPlayback()
    {
        if (_selectedWave is null || _selectedPayload is null || _selected is null)
        {
            return;
        }

        var looping = LoopButton.IsChecked == true && WaveLoopRenderer.CanRender(_selectedWave);
        var bytes = _selectedPayload;
        var key = _selected.Key;

        if (looping)
        {
            var repeats = WaveLoopRenderer.RepeatsFor(_selectedWave, LoopPreviewLength);
            bytes = WaveLoopRenderer.Render(_selectedWave, _selectedPayload, repeats);
            key += "|loop";
        }

        _player.Play(bytes, key);
        PlayPauseButton.IsEnabled = true;
        StopButton.IsEnabled = true;
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_player.HasSound)
        {
            _player.TogglePause();
            return;
        }

        StartPlayback();
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => _player.Rewind();

    private void Loop_Click(object sender, RoutedEventArgs e)
    {
        // The loop is spliced into the bytes rather than seeked, so switching it re-renders.
        StartPlayback();
    }

    private void Volume_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_constructed)
        {
            _player.Volume = e.NewValue / 100.0;
        }
    }

    private void PlaybackSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_constructed || _updatingSlider)
        {
            return;
        }

        _player.Seek(e.NewValue / PlaybackSlider.Maximum);
    }

    private void OnPlayerProgressed(object? sender, EventArgs e)
    {
        var duration = _player.Duration;
        var position = _player.Position;

        _updatingSlider = true;
        PlaybackSlider.Value = duration > TimeSpan.Zero
            ? Math.Clamp(position / duration * PlaybackSlider.Maximum, 0, PlaybackSlider.Maximum)
            : 0;
        _updatingSlider = false;

        CurrentTimeText.Text = Format(position);
        TotalTimeText.Text = Format(duration);
        PlayPauseIcon.Glyph = _player.IsPlaying ? "" : "";
    }

    private void OnPlayerFailed(object? sender, string message)
    {
        PlayerNote.Text = $"Playback failed: {message}";
        PlayerNote.Visibility = Visibility.Visible;
    }

    private static string Format(TimeSpan value) =>
        $"{(int)value.TotalMinutes}:{value.Seconds:00}";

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
