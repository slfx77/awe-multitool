using Slfx77.Multitool.WinUI.Images;
using Slfx77.Multitool.WinUI.Playback;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Audio;
using AweMultitool.Core.Formats.Images;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool;

/// <summary>Browses exact cabinet records with persistent selection, bounded standalone previews and captured exports.</summary>
public sealed class ArchiveTab : UserControl, IAsyncDisposable
{
    private const long MaximumPreviewBytes = 64L * 1024 * 1024;
    private const long MaximumPreviewPixels = 16L * 1024 * 1024;
    private readonly TextBox _filter = new();
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Multiple, IsItemClickEnabled = true };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _details = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private readonly TextBlock _previewStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _exportStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _export = new();
    private readonly Button _cancelExport = new();
    private readonly NativeMediaPreview _playback = new()
    {
        IsAudioOnly = true, Height = 72, Volume = 0.8, Visibility = Visibility.Collapsed
    };
    private readonly ImagePreviewControl _image = new();
    private readonly Grid _preview = new() { RowSpacing = 8 };
    private AssetCheckSelection<CabinetCatalogEntry>? _selection;
    private readonly List<Task> _pending = [];
    private readonly NativeMediaSession _media;
    private ExploreWorkspace? _workspace;
    private InstallShieldAssetSource? _source;
    private CabinetCatalogEntry? _focused;
    private CancellationTokenSource? _previewWork;
    private CancellationTokenSource? _exportWork;
    private bool _updatingSelection;
    private bool _disposed;
    private bool _playbackFailed;
    private int _previewVersion;
    private Task? _disposeTask;

    /// <summary>Creates one persistent catalog and preview surface shared by Data and Assets.</summary>
    public ArchiveTab()
    {
        _media = new NativeMediaSession(_playback);
        _media.Failed += OnPlaybackFailed;
        var root = new Grid { Margin = new Thickness(16), RowSpacing = 8 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        UiText.Bind(_filter, TextBox.PlaceholderTextProperty, "Archive.Filter");
        AutomationProperties.SetAutomationId(_filter, "Archive.Filter");
        _filter.TextChanged += (_, _) => ApplyFilter();
        root.Children.Add(_filter);
        Grid.SetRow(_summary, 1); root.Children.Add(_summary);
        var body = new Grid { ColumnSpacing = 16 };
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition());
        _list.SelectionChanged += OnSelectionChanged;
        _list.ItemClick += (_, args) =>
        {
            if (args.ClickedItem is ArchiveRow row) Focus(row.Entry);
        };
        _list.ContainerContentChanging += (_, args) =>
        {
            if (!args.InRecycleQueue && args.Item is ArchiveRow row)
                AutomationProperties.SetAutomationId(args.ItemContainer, "Archive." + row.Entry.Reference.Path);
        };
        AutomationProperties.SetAutomationId(_list, "Archive.Entries");
        body.Children.Add(_list);
        var right = new Grid { RowSpacing = 8 };
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition());
        right.Children.Add(_details);
        _preview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _preview.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _preview.RowDefinitions.Add(new RowDefinition());
        _preview.Children.Add(_previewStatus);
        AutomationProperties.SetAutomationId(_playback, "Archive.Playback");
        Grid.SetRow(_playback, 1); _preview.Children.Add(_playback);
        Grid.SetRow(_image, 2); _preview.Children.Add(_image);
        Grid.SetRow(_preview, 1); right.Children.Add(_preview);
        Grid.SetColumn(right, 1); body.Children.Add(right);
        Grid.SetRow(body, 2); root.Children.Add(body);
        var footer = new StackPanel { Spacing = 8 };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var select = new Button();
        ConfigureButton(select, "Archive.SelectVisible", "Archive.SelectVisible", (_, _) => _list.SelectAll());
        var clear = new Button();
        ConfigureButton(clear, "Archive.ClearSelection", "Archive.ClearSelection", (_, _) =>
        {
            if (CurrentSelectionSnapshot() is not { } snapshot) return;
            _selection!.Clear(snapshot);
            ApplyFilter();
        });
        ConfigureButton(_export, "Archive.Export", "Archive.Export", (_, _) => Track(ExportAsync()));
        ConfigureButton(_cancelExport, "Archive.CancelExport", "Archive.CancelExport", (_, _) => _exportWork?.Cancel());
        _export.IsEnabled = _cancelExport.IsEnabled = false;
        actions.Children.Add(select); actions.Children.Add(clear); actions.Children.Add(_export); actions.Children.Add(_cancelExport);
        footer.Children.Add(actions); footer.Children.Add(_exportStatus);
        var scope = UiText.Label("Archive.Scope");
        scope.TextWrapping = TextWrapping.Wrap;
        footer.Children.Add(scope);
        Grid.SetRow(footer, 3); root.Children.Add(footer);
        Content = root;
    }

    /// <summary>Binds once to the owning window so hidden archive controls also retire stale previews.</summary>
    public void Bind(ExploreWorkspace workspace)
    {
        if (_workspace is not null) throw new InvalidOperationException("Archive pane is already bound.");
        _workspace = workspace;
        workspace.Changed += OnSourceChanged;
        OnSourceChanged(workspace, EventArgs.Empty);
    }

    /// <summary>Switches metadata/preview presentation without changing the catalog or selected export identities.</summary>
    public void ShowView(string view)
    {
        var visibility = view == "assets" ? Visibility.Visible : Visibility.Collapsed;
        if (_preview.Visibility == visibility) return;
        _preview.Visibility = visibility;
        if (view != "assets") ClearPreview();
        else if (_focused is { } entry) Track(PreviewAsync(entry));
    }

    /// <summary>Applies centralized text and stable UI automation identity to an action.</summary>
    private static void ConfigureButton(Button button, string textKey, string automationId, RoutedEventHandler handler)
    {
        UiText.Bind(button, ContentControl.ContentProperty, textKey);
        UiText.Bind(button, AutomationProperties.NameProperty, textKey);
        AutomationProperties.SetAutomationId(button, automationId);
        button.Click += handler;
    }

    /// <summary>Observes asynchronous handlers and retains them until owned resource cleanup completes.</summary>
    private void Track(Task task)
    {
        _pending.RemoveAll(item => item.IsCompleted);
        _pending.Add(task);
    }

    /// <summary>Replaces the catalog after source publication; an already-captured export keeps its separate lease.</summary>
    private void OnSourceChanged(object? sender, EventArgs args)
    {
        ClearPreview();
        if (_selection is not null) _selection.Changed -= OnChecksChanged;
        _selection = null;
        var snapshot = _workspace?.Session.Current;
        _source = snapshot?.Source as InstallShieldAssetSource;
        if (_source is not null)
        {
            _selection = new AssetCheckSelection<CabinetCatalogEntry>(snapshot!, _source.Catalog,
                static _ => Array.Empty<CabinetCatalogEntry>(), static entry => entry.Reference);
            _selection.Changed += OnChecksChanged;
        }
        _focused = null;
        UiText.SetValue(_details, TextBlock.TextProperty, string.Empty);
        ApplyFilter();
    }

    /// <summary>Uses the window's existing source opening; identical catalog IDs do not authorize a stale callback.</summary>
    private BrowserSnapshot? CurrentSelectionSnapshot()
    {
        var snapshot = _workspace?.Session.Current;
        return !_disposed && snapshot is not null && !snapshot.CancellationToken.IsCancellationRequested &&
               ReferenceEquals(snapshot, _selection?.Snapshot) && ReferenceEquals(snapshot.Source, _source)
            ? snapshot : null;
    }

    /// <summary>Refreshes counts after a coherent check batch without changing preview focus.</summary>
    private void OnChecksChanged(object? sender, AssetChecksChangedEventArgs<CabinetCatalogEntry> args)
    {
        if (!_disposed && ReferenceEquals(sender, _selection)) UpdateSelectionStatus();
    }

    /// <summary>Filters display rows while keeping checked identities outside the visible subset.</summary>
    private void ApplyFilter()
    {
        _updatingSelection = true;
        try
        {
            _list.Items.Clear();
            if (_source is not null)
                foreach (var entry in _source.Catalog)
                {
                    if (!entry.OriginalPath.Contains(_filter.Text, StringComparison.OrdinalIgnoreCase) &&
                        !entry.Reference.Path.Contains(_filter.Text, StringComparison.OrdinalIgnoreCase)) continue;
                    var row = new ArchiveRow(entry, $"{entry.OriginalPath}\n{entry.Reference.Path} · {entry.Length:N0} B");
                    _list.Items.Add(row);
                    if (_selection?.GetState(entry) == true) _list.SelectedItems.Add(row);
                }
        }
        finally { _updatingSelection = false; }
        UpdateSelectionStatus();
    }

    /// <summary>Updates explicit export choices; keyboard selection also establishes preview focus.</summary>
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_updatingSelection || CurrentSelectionSnapshot() is not { } snapshot) return;
        var changes = args.RemovedItems.Cast<ArchiveRow>()
            .Select(row => new AssetCheckChange<CabinetCatalogEntry>(row.Entry, false))
            .Concat(args.AddedItems.Cast<ArchiveRow>()
                .Select(row => new AssetCheckChange<CabinetCatalogEntry>(row.Entry, true))).ToArray();
        // A delayed native event from the previous catalog must not check or focus an old record.
        if (changes.Any(change => !_selection!.ContainsNode(change.Node))) return;
        _selection!.Apply(snapshot, changes);
        if (args.AddedItems.LastOrDefault() is ArchiveRow focused) Focus(focused.Entry);
    }

    /// <summary>Shows selected counts independently of the current filter or focused preview row.</summary>
    private void UpdateSelectionStatus()
    {
        var count = _selection?.SelectedCount ?? 0;
        UiText.Bind(_summary, TextBlock.TextProperty, "Archive.Counts", _list.Items.Count, _source?.Catalog.Count ?? 0, count);
        _export.IsEnabled = !_disposed && count > 0 && _exportWork is null;
    }

    /// <summary>Shows original identity and its planned export destination before attempting any preview.</summary>
    private void Focus(CabinetCatalogEntry entry)
    {
        if (CurrentSelectionSnapshot() is null || _selection?.ContainsNode(entry) != true ||
            ReferenceEquals(_focused, entry)) return;
        _focused = entry;
        UiText.Bind(_details, TextBlock.TextProperty, "Archive.Details", entry.OriginalPath, entry.Reference.Path, entry.Volume,
            entry.Offset, entry.Length, entry.StoredLength, entry.ExportPath,
            entry.HasConflictingPath ? new UiTextArgument("Archive.Collision") : (object)string.Empty);
        if (_preview.Visibility == Visibility.Visible) Track(PreviewAsync(entry));
    }

    /// <summary>Cancels obsolete reads and releases player/image state without affecting export selection.</summary>
    private void ClearPreview()
    {
        _previewVersion++;
        _playbackFailed = false;
        try { _previewWork?.Cancel(); }
        finally
        {
            try { ReleaseWavePreview(); }
            finally
            {
                _image.Clear();
                UiText.SetValue(_previewStatus, TextBlock.TextProperty, string.Empty);
            }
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

    /// <summary>Prepares one bounded original and retains a WAVE file with its source lease for stock native playback.</summary>
    private async Task PreviewAsync(CabinetCatalogEntry entry)
    {
        var selection = _selection;
        var snapshot = CurrentSelectionSnapshot();
        if (selection is null || snapshot is null || !selection.ContainsNode(entry)) return;
        ClearPreview();
        var version = _previewVersion;
        var lease = _workspace?.Session.AcquireCurrent();
        if (lease?.Snapshot.Source is not InstallShieldAssetSource source || !ReferenceEquals(source, _source) ||
            !ReferenceEquals(lease.Snapshot, snapshot) || !ReferenceEquals(selection, _selection))
        {
            if (lease is not null) await lease.DisposeAsync();
            return;
        }
        CabinetEntryMaterialization? materialized = null;
        using var work = CancellationTokenSource.CreateLinkedTokenSource(lease.Snapshot.CancellationToken);
        _previewWork = work;
        var token = work.Token;
        try
        {
            if (!entry.CanRead || entry.Length > MaximumPreviewBytes)
            { UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.PreviewLimit"); return; }
            UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.Loading");
            materialized = await CabinetEntryMaterialization.CreateAsync(source, entry.Reference, token);
            var preparedPath = materialized.FilePath;
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                var bytes = File.ReadAllBytes(preparedPath);
                if (WaveFile.IsWave(bytes))
                {
                    _ = WaveFile.Read(bytes);
                    return (Wave: true, Image: (AweMultitool.Core.Formats.Canvas.CanvasImage?)null);
                }
                var info = LooseImageFile.Identify(preparedPath);
                if (info is null) throw new LocalizedPreviewException("Archive.NoPreview");
                if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > MaximumPreviewPixels)
                    throw new LocalizedPreviewException("Archive.PixelLimit");
                token.ThrowIfCancellationRequested();
                return (Wave: false, Image: LooseImageFile.Decode(preparedPath));
            }, token);
            token.ThrowIfCancellationRequested();
            if (_disposed || version != _previewVersion || !ReferenceEquals(selection, _selection) ||
                !_workspace!.Session.IsCurrent(lease.Snapshot)) return;
            if (result.Wave)
            {
                var sourceToken = lease.Snapshot.CancellationToken;
                var preparedFile = materialized;
                var preparedLease = lease;
                try
                {
                    _playback.Visibility = Visibility.Visible;
                    await _media.ReplaceAsync(_ =>
                    {
                        var prepared = PreparedMediaInput.FromFile(preparedFile.FilePath, preparedFile, preparedLease);
                        materialized = null;
                        lease = null;
                        return Task.FromResult(prepared);
                    }, cancellationToken: sourceToken);
                    if (!_disposed && version == _previewVersion && !_playbackFailed)
                        UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.WaveReady");
                }
                catch
                {
                    if (!_disposed && version == _previewVersion) ReleaseWavePreview();
                    throw;
                }
            }
            else if (result.Image is { } image)
            {
                _image.SetSource(BitmapHelper.CreateFromRgba(image.Width, image.Height, image.Rgba));
                UiText.Bind(_previewStatus, TextBlock.TextProperty, "Archive.ImageReady", image.Width, image.Height);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { /* Replaced source or preview. */ }
        catch (LocalizedPreviewException ex)
        { if (!_disposed && version == _previewVersion) UiText.Bind(_previewStatus, TextBlock.TextProperty, ex.ResourceKey); }
        catch (Exception ex)
        { if (!_disposed && version == _previewVersion) UiText.SetValue(_previewStatus, TextBlock.TextProperty, ex.Message); }
        finally
        {
            if (ReferenceEquals(_previewWork, work)) _previewWork = null;
            try { if (materialized is not null) await materialized.DisposeAsync(); }
            finally { if (lease is not null) await lease.DisposeAsync(); }
        }
    }

    /// <summary>Captures selected identities and source ownership before the output picker opens.</summary>
    private async Task ExportAsync()
    {
        if (_exportWork is not null || _selection is not { SelectedCount: > 0 } selection) return;
        await using var lease = _workspace?.Session.AcquireCurrent();
        if (lease?.Snapshot.Source is not InstallShieldAssetSource source || !ReferenceEquals(source, _source) ||
            !ReferenceEquals(lease.Snapshot, selection.Snapshot)) return;
        var entries = selection.CaptureSelected(lease.Snapshot);
        using var work = new CancellationTokenSource();
        _exportWork = work;
        UpdateSelectionStatus();
        _cancelExport.IsEnabled = true;
        try
        {
            var output = await TabChrome.PickFolderAsync();
            if (output is null) return;
            var complete = 0;
            var failures = new List<string>();
            foreach (var reference in entries)
            {
                work.Token.ThrowIfCancellationRequested();
                try { await CabinetExportService.ExportAsync(source, reference, output, work.Token); complete++; }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
                { failures.Add(reference.Path + ": " + ex.Message); }
                if (!_disposed) UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.ExportProgress", source.DisplayName, complete, entries.Count, failures.Count);
            }
            if (!_disposed && failures.Count > 0) UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.ExportFailures", source.DisplayName, complete, entries.Count, failures.Count, string.Join("\n", failures.Take(5)));
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested)
        { if (!_disposed) UiText.Bind(_exportStatus, TextBlock.TextProperty, "Archive.ExportCanceled"); }
        catch (Exception ex) { if (!_disposed) UiText.SetValue(_exportStatus, TextBlock.TextProperty, ex.Message); }
        finally
        {
            _exportWork = null;
            _cancelExport.IsEnabled = false;
            UpdateSelectionStatus();
        }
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
            System.Diagnostics.Trace.TraceWarning("Archive WAVE preview cleanup failed: {0}", ex.Message);
        }
    }

    /// <summary>Stores display text as data so ListView virtualizes its visual containers.</summary>
    private sealed record ArchiveRow(CabinetCatalogEntry Entry, string Label)
    {
        /// <summary>Supplies the two-line original-path/identity label to the default item template.</summary>
        public override string ToString() => Label;
    }

    /// <summary>Retires owned work, awaits temporary-file cleanup, and releases the player.</summary>
    /// <returns>The retained shutdown operation, including repeated calls while cleanup is pending.</returns>
    public ValueTask DisposeAsync() => new(_disposeTask ??= DisposeCoreAsync());

    /// <summary>Drains preview and export cleanup even when cancellation callbacks fail.</summary>
    private async Task DisposeCoreAsync()
    {
        if (_disposed) return;
        _disposed = true;
        if (_workspace is not null) _workspace.Changed -= OnSourceChanged;
        if (_selection is not null) _selection.Changed -= OnChecksChanged;
        _media.Failed -= OnPlaybackFailed;
        try { ClearPreview(); }
        finally
        {
            var mediaDisposal = _media.DisposeAsync();
            try
            {
                try { if (_exportWork is { } exportWork) await exportWork.CancelAsync(); }
                finally { await Task.WhenAll(_pending); }
            }
            finally
            {
                try { await mediaDisposal; }
                finally { _playback.Dispose(); }
            }
        }
    }
}
