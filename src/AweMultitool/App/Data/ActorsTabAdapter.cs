// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Presentation.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Lifetime;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Workflows;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.WinUI.Data;
using Slfx77.Multitool.WinUI.Direct3D12;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;
using Slfx77.Multitool.WinUI.Images;
using Slfx77.Multitool.WinUI.Operations;
using Slfx77.Multitool.WinUI.Workspaces;

namespace AweMultitool;

/// <summary>Opens each authored class-art entry in the same native model viewer used by Assets.</summary>
internal sealed class ActorsTabAdapter(WindowWorkflowContext context, ApplicationThumbnailCache cache) : IAsyncDisposable
{
    private readonly BrowserFilterController<ActorRow> _filter = new(static row =>
        [row.DisplayName, row.Caption, row.Reference.Art.OriginalPath]);
    private readonly NativeScenePreview _preview = new() { AutomationPrefix = "Awe.Actors.Native" };
    private readonly StackPanel _details = new();
    private readonly TextBlock _exportStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _exportFeedback = new() { Spacing = 6, Visibility = Visibility.Collapsed };
    private (string Resource, object?[] Args)? _stageMessage;
    private readonly Button _export = new() { IsEnabled = false };
    private readonly Button _cancelExport = new() { Visibility = Visibility.Collapsed };
    private readonly HashSet<AweGenOneActorArt> _checked = [];
    private readonly RetainedAsyncDisposal _thumbnailInputs = new();
    private ActorRow[] _rows = [];
    private NativeModelPresenter? _presenter;
    private RetainedWorkflowOperation? _exportActions;
    private ExportJobPresenter<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>? _exportJob;
    private ActorWorkspace? _view;
    private Task _initialization = Task.CompletedTask;
    private ThumbnailLoader<AweGenOneActorArt>? _thumbnails;
    private Task _thumbnailRefresh = Task.CompletedTask;
    private double _thumbnailScale;
    private AssetBrowserCatalog? _catalog;
    private BrowserSnapshot? _snapshot;
    private CancellationTokenSource? _selection;
    private Task _selectionWork = Task.CompletedTask;
    private bool _active;
    private bool _closed;
    private bool _retired;

    internal FrameworkElement View => _view ??= CreateView();
    internal bool NativeResourcesRetired => _presenter is null && !_thumbnailInputs.HasPending && _thumbnails is null;

    private ActorWorkspace CreateView()
    {
        var localization = context.Window.Localization;
        AutomationProperties.SetAutomationId(_export, "Awe.Actors.ExportChecked");
        localization.Bind(_export, ContentControl.ContentProperty, "Data.Actors.ExportChecked");
        localization.Bind(_cancelExport, ContentControl.ContentProperty, "Archive.CancelExport");
        _export.Click += OnExportChecked;
        _cancelExport.Click += OnCancelExport;
        _preview.Visibility = Visibility.Collapsed;
        var progress = new ProgressBar { Visibility = Visibility.Collapsed };
        _exportFeedback.Children.Add(progress);
        _exportFeedback.Children.Add(_exportStatus);
        progress.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => RefreshExportFeedback(progress));
        _exportStatus.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => RefreshExportFeedback(progress));
        var view = new ActorWorkspace(localization, new ActorWorkspaceParts
        {
            Stage = _preview, Animation = _exportFeedback, Commands = [_export, _cancelExport],
            Pages = [new WorkspacePage("Details", "Data.Actors.Details", new ScrollViewer { Content = _details })]
        }, "Awe.Actors");
        AutomationProperties.SetAutomationId(view.Gallery, "Awe.Actors.ClassArt");
        localization.Bind(view.Gallery, AutomationProperties.NameProperty, "Data.Actors.ClassArt");
        view.Gallery.ItemsView.SelectionChanged += OnSelectionChanged;
        view.Gallery.ItemsView.ItemsSource = _filter.VisibleItems;
        view.Gallery.ThumbnailRequested += OnThumbnailRequested;
        view.Gallery.ThumbnailScaleChanged += OnThumbnailScaleChanged;
        view.Toolbar.SearchChanged += OnSearchChanged;
        view.SelectAllRequested += OnCheckVisible;
        view.DeselectAllRequested += OnUncheckAll;
        localization.Language.Changed += OnLanguageChanged;
        _exportJob = new ExportJobPresenter<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
            ArchiveExportItemOperation.CreateRecoverable(), progress, _exportStatus, _cancelExport, localization,
            static result => result.IsSuccess);
        _exportActions = RetainedWorkflowOperation.CreateBatchProjected(
            static () => MediaInputLease.Own(), StagedStreamExport.GetInputRetirement,
            RefreshExportAvailability, OnExportFailure, () => _exportJob?.Cancel(), new(
                "No actor artwork export is active.", "The actor artwork export has already drained.",
                "Actor artwork input preparation failed.", "Actor artwork export and source retirement failed.",
                "Actor artwork retirement reporting failed.", "Actor artwork needs another retirement attempt.",
                "Actor artwork retirement remains incomplete."));

        _view = view;
        _initialization = InitializeViewAsync(view);
        RefreshCounts();
        ApplyStageMessage();
        return view;
    }

    private static async Task InitializeViewAsync(ActorWorkspace view)
    {
        await view.InitializeAsync();
        view.Toolbar.SetSearchCaption(static catalog => catalog.GetString("Data.Actors.Search"));
        view.Gallery.ViewMode = BrowserViewMode.Thumbnails;
    }

    private void RefreshExportFeedback(ProgressBar progress) => _exportFeedback.Visibility =
        progress.Visibility == Visibility.Visible || !string.IsNullOrEmpty(_exportStatus.Text) ? Visibility.Visible : Visibility.Collapsed;

    private void OnLanguageChanged(object? sender, EventArgs args)
    {
        if (_closed) return;
        ApplyStageMessage();
        RefreshCounts();
        ShowDetails(_view?.Gallery.ItemsView.SelectedItem as ActorRow);
    }

    /// <summary>Counts the shown and checked actors under the list and enables Select all and Deselect all.</summary>
    private void RefreshCounts()
    {
        if (_view is not { } view) return;
        var language = context.Window.Localization.Language;
        int shown = _filter.VisibleItems.Count, marked = _filter.VisibleItems.Count(row => _checked.Contains(row.Reference));
        view.Status = string.Format(language.Culture, language.GetString("Data.Actors.Shown"), shown, marked);
        view.SetSelection(marked < shown, _checked.Count > 0);
    }

    /// <summary>Fills the Details page with the open actor's class and artwork, and its other artwork.</summary>
    private void ShowDetails(ActorRow? row)
    {
        _details.Children.Clear();
        if (row is null) return;
        var language = context.Window.Localization.Language;
        var art = row.Reference.Art;
        var code = row.Reference.ClassCode;
        _details.Children.Add(PanelSection.Untitled(PanelRow.Facts(
            (language.GetString("Data.Actors.EngineClass"), row.Reference.EngineClass),
            (language.GetString("Data.Actors.ClassCode"), code.Length > 0 ? code : language.GetString("Data.Actors.NoCode")),
            (language.GetString("Data.Actors.Artwork"), art.OriginalPath),
            (language.GetString("Data.Actors.Type"), Path.GetExtension(art.OriginalPath).ToUpperInvariant() switch
            {
                ".GRN" => language.GetString("Data.Actors.Type.Granny"),
                ".ASE" => language.GetString("Data.Actors.Type.Ase"),
                _ => row.Detail
            }),
            (language.GetString("Data.Actors.Size"), string.Format(language.Culture, language.GetString("Data.Actors.Bytes"), art.Length)))));
        ActorRow[] others = [.. _rows.Where(other => other != row && other.Reference.EngineClass == row.Reference.EngineClass)];
        if (others.Length > 0)
            _details.Children.Add(new PanelSection(language.GetString("Data.Actors.OtherArtwork"), OtherArtwork(others)));
    }

    private Grid OtherArtwork(ActorRow[] others)
    {
        const int columns = 4;
        var grid = new Grid { ColumnSpacing = WorkspaceMetrics.Gap, RowSpacing = WorkspaceMetrics.Gap, HorizontalAlignment = HorizontalAlignment.Left };
        for (int i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(65) });
        for (int i = 0; i < others.Length; i++)
        {
            var other = others[i];
            var name = Path.GetFileNameWithoutExtension(other.Reference.Art.OriginalPath);
            var image = new Image { Source = other.Thumbnail };
            System.ComponentModel.PropertyChangedEventHandler follow = (_, change) =>
            {
                if (change.PropertyName is null or "" or nameof(ThumbnailTile.Thumbnail)) image.Source = other.Thumbnail;
            };
            other.PropertyChanged += follow;
            image.Unloaded += (_, _) => other.PropertyChanged -= follow;
            if (other.Thumbnail is null) OnThumbnailRequested(this, other);
            var picture = new Border
            {
                Width = 44, Height = 44, CornerRadius = new CornerRadius(4),
                Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["ExploreSceneBrush"],
                Child = image
            };
            var button = new Button
            {
                Padding = new Thickness(4), Width = 65, Content = new StackPanel
                {
                    Spacing = 4,
                    Children = { picture, new TextBlock { Text = name, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis } }
                }
            };
            AutomationProperties.SetName(button, name);
            ToolTipService.SetToolTip(button, other.Reference.Art.OriginalPath);
            button.Click += (_, _) => { if (_view is { } view && _filter.VisibleItems.Contains(other)) view.Gallery.ItemsView.SelectedItem = other; };
            if (i % columns == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(button, i % columns);
            Grid.SetRow(button, i / columns);
            grid.Children.Add(button);
        }
        return grid;
    }

    internal void EnableNativePreview(Direct3D12Graphics graphics)
    {
        _presenter = new NativeModelPresenter(_preview, graphics, context.Window);
        _presenter.SharedPresentationFailed += OnPresentationFailed;
        _presenter.SetPresentationActive(_active);
    }

    internal void SetPresentationActive(bool active)
    {
        _active = active;
        _presenter?.SetPresentationActive(active);
    }

    internal async Task FillAsync(BrowserSnapshot snapshot, DataTabFillContext fill)
    {
        if (snapshot.Source is not FolderAssetSource folder) return;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(snapshot.CancellationToken, fill.Token);
        var token = cancellation.Token;
        await using var lease = snapshot.AcquireLease();
        var (catalog, rows) = await Task.Run(async () =>
        {
            var assetCatalog = await AssetBrowserCatalog.CreateFolderAsync(folder, token).ConfigureAwait(false);
            var art = await AweGenOneActors.ReadAsync(assetCatalog, token).ConfigureAwait(false);
            return (assetCatalog, art);
        }, token);
        token.ThrowIfCancellationRequested();
        if (_closed || !context.Workspace.Session.IsCurrent(snapshot)) return;
        if (rows.Count == 0)
        {
            fill.MarkEmpty(DocumentText.Resource("Data.Actors.Empty"));
            return;
        }
        _ = View;
        await _initialization.WaitAsync(token);
        token.ThrowIfCancellationRequested();
        if (_closed || !context.Workspace.Session.IsCurrent(snapshot)) return;
        _catalog = catalog;
        _snapshot = snapshot;
        ShowStatus("Data.Actors.Choose");
        _rows = rows.Select(CreateRow).ToArray();
        _filter.ReplaceItems(_rows);
        RefreshCounts();
        if (_view is { } view && view.Gallery.ItemsView.SelectedItem is null && _rows.Length > 0)
            view.Gallery.ItemsView.SelectedItem = _rows[0];
    }

    private ActorRow CreateRow(AweGenOneActorArt item)
    {
        var row = new ActorRow { Reference = item, DisplayName = item.EngineClass };
        row.BindExportCheck(() => _checked.Contains(item), value => SetChecked(row, value));
        return row;
    }

    private void OnSearchChanged(object? sender, EventArgs args)
    {
        _filter.SetFilter(_view?.Toolbar.Query ?? "");
        RefreshCounts();
    }

    private void SetChecked(ActorRow row, bool value)
    {
        if (_snapshot is not { } snapshot || !context.Workspace.Session.IsCurrent(snapshot) ||
            !_rows.Contains(row)) return;
        if (value) _checked.Add(row.Reference);
        else _checked.Remove(row.Reference);
        row.RefreshExportCheck();
        RefreshExportAvailability();
    }

    private void OnCheckVisible(object? sender, EventArgs args)
    {
        foreach (var row in _filter.VisibleItems) SetChecked(row, true);
    }

    private void OnUncheckAll(object? sender, EventArgs args)
    {
        foreach (var row in _rows) SetChecked(row, false);
    }

    private void RefreshExportAvailability()
    {
        _export.IsEnabled = !_closed && _checked.Count != 0 && _exportActions?.IsBusy == false;
        RefreshCounts();
    }

    private void OnExportFailure(Exception failure)
    {
        context.Window.ReportFailure(nameof(ActorsTabAdapter), failure);
        if (!_closed) context.Window.Localization.SetRaw(_exportStatus, TextBlock.TextProperty, failure.Message);
    }

    private void OnCancelExport(object sender, RoutedEventArgs args) => _exportJob?.Cancel();

    private async void OnExportChecked(object sender, RoutedEventArgs args)
    {
        if (_closed || _catalog is not { } catalog || _snapshot is not { } snapshot ||
            !context.Workspace.Session.IsCurrent(snapshot) || _exportActions is not { } actions ||
            _exportJob is not { } job) return;
        var entries = _rows.Where(row => _checked.Contains(row.Reference))
            .Select(static row => row.Reference.Art.Reference).Distinct().ToArray();
        if (entries.Length == 0) return;
        await actions.RunAsync(() => MediaInputLease.Own(snapshot.AcquireLease()), async () =>
        {
            await actions.RetryRetainedInputsAsync();
            var output = await context.Window.PickFolderAsync();
            if (_closed || string.IsNullOrEmpty(output)) return;
            var captureFailure = actions.CaptureInputFailure();
            var request = new SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
                entries.Select(entry => new ArchiveExportItemRequest(catalog, entry, output)
                { CaptureInputFailure = captureFailure }));
            var result = await job.RunAsync(request, ArchiveExportStatus.Create(catalog.DisplayName), inputOwner: null,
                cancellationToken: CancellationToken.None);
            result.ThrowIfUnreportedFailure();
        });
    }

    private async void OnThumbnailRequested(object? sender, ThumbnailTile tile)
    {
        if (_closed || !_thumbnailRefresh.IsCompletedSuccessfully || tile is not ActorRow row ||
            !_rows.Contains(row) || _view is not { } view ||
            _snapshot is not { } snapshot || _catalog is not { } catalog ||
            !context.Workspace.Session.IsCurrent(snapshot)) return;
        try
        {
            if (_thumbnails is null)
            {
                var scale = view.Gallery.ThumbnailScale;
                var input = snapshot.AcquireLease();
                ArchiveModelThumbnailSource? producer = null;
                ThumbnailLoader<AweGenOneActorArt>? loader = null;
                try
                {
                    var artwork = new ArchiveModelThumbnailSource(catalog, cache, snapshot);
                    producer = artwork;
                    loader = new ThumbnailLoader<AweGenOneActorArt>(view.DispatcherQueue,
                        Math.Max(1, (int)Math.Round(ThumbnailGallery.ThumbnailCellDips * scale)), scale,
                        decoderOwner: artwork, inputOwner: input);
                    loader.BeginContentSession((item, pixels, token) =>
                        artwork.ProduceAsync(item.Art.Reference, pixels, token).GetAwaiter().GetResult(),
                        snapshot.CancellationToken);
                    _thumbnails = loader;
                    _thumbnailScale = scale;
                }
                catch
                {
                    IAsyncDisposable owner = loader is null
                        ? new MediaInputOwner(producer is null ? [input] : [producer, input])
                        : loader;
                    await _thumbnailInputs.Own(owner)!.DisposeAsync();
                    throw;
                }
            }
            _thumbnails.Request(row);
        }
        catch (Exception failure) { context.Window.ReportFailure(nameof(ActorsTabAdapter), failure); }
    }

    private async void OnThumbnailScaleChanged(object? sender, EventArgs args)
    {
        if (_closed || _thumbnails is null || !_thumbnailRefresh.IsCompleted ||
            _view?.Gallery.ThumbnailScale == _thumbnailScale || _snapshot is not { } snapshot) return;
        _thumbnailRefresh = RetireThumbnailsAsync();
        try
        {
            foreach (var row in _rows) row.Reset();
            await _thumbnailRefresh;
            if (_closed || !context.Workspace.Session.IsCurrent(snapshot)) return;
            foreach (var row in _rows.Where(static row => row.IsRealized)) OnThumbnailRequested(sender, row);
        }
        catch (Exception failure) { context.Window.ReportFailure(nameof(ActorsTabAdapter), failure); }
    }

    private Task RetireThumbnailsAsync()
    {
        var owner = _thumbnailInputs.Own(_thumbnails);
        _thumbnails = null;
        return owner?.DisposeAsync().AsTask() ?? Task.CompletedTask;
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_closed || _catalog is not { } catalog || _snapshot is not { } snapshot ||
            !context.Workspace.Session.IsCurrent(snapshot)) return;
        var previous = _selection;
        previous?.Cancel();
        _selection = CancellationTokenSource.CreateLinkedTokenSource(snapshot.CancellationToken);
        _preview.Visibility = Visibility.Collapsed;
        var row = _view?.Gallery.ItemsView.SelectedItem as ActorRow;
        ShowDetails(row);
        _view?.ShowName(row?.DisplayName ?? string.Empty,
            row is null ? null : row.Reference.ClassCode.Length > 0 ? $"{row.Reference.ClassCode} · {row.Reference.Art.OriginalPath}" : row.Reference.Art.OriginalPath);
        _selectionWork = ShowAsync(_selectionWork, previous, snapshot, catalog, row,
            _selection.Token);
    }

    private async Task ShowAsync(Task previousWork, CancellationTokenSource? previous, BrowserSnapshot snapshot,
        AssetBrowserCatalog catalog, ActorRow? row, CancellationToken token)
    {
        var status = context.CaptureStatus(() => !_closed && _active && !token.IsCancellationRequested &&
            context.Workspace.Session.IsCurrent(snapshot));
        try
        {
            try { await previousWork; }
            finally { previous?.Dispose(); }
            token.ThrowIfCancellationRequested();
            if (_presenter is not { } presenter)
            {
                ShowStatus("Archive.ModelUnavailable");
                return;
            }
            await presenter.ClearAsync();
            token.ThrowIfCancellationRequested();
            if (row is null)
            {
                ShowStatus("Data.Actors.Choose");
                return;
            }

            ShowStatus("Archive.Loading");
            status.SetStatusResource("Archive.Loading");
            await using var lease = snapshot.AcquireLease();
            var entry = row.Reference.Art;
            var request = new ArchiveModelPreviewRequest(catalog, entry.Reference);
            var prepared = Path.GetExtension(entry.OriginalPath).Equals(".grn", StringComparison.OrdinalIgnoreCase)
                ? (await AweOperations.PrepareArchiveModelThumbnailAsync(request, token)).Model
                : await AweOperations.PrepareArchiveModelPreviewAsync(request, token);
            token.ThrowIfCancellationRequested();
            if (!context.Workspace.Session.IsCurrent(snapshot)) return;
            if (prepared.SharedScene is not { } scene)
            {
                if (prepared.NativeUnsupportedReason is { } reason) ShowStatus("Archive.ModelUnsupported", reason);
                else ShowStatus("Archive.ModelUnavailable");
                return;
            }
            _preview.Visibility = Visibility.Visible;
            var shown = await presenter.TryShowAsync(scene, snapshot, preserveCamera: false, eyeHeight: null,
                retainedCamera: null, captureCommand: null, mapCoordinates: null,
                animationTimeline: prepared.AnimationTimeline, cancellationToken: token);
            token.ThrowIfCancellationRequested();
            if (shown)
            {
                ShowStatus("Data.Actors.Art", entry.OriginalPath);
                status.SetStatusResource("Data.Actors.Art", entry.OriginalPath);
            }
            else
            {
                _preview.Visibility = Visibility.Collapsed;
                if (presenter.ImportedUnsupportedReason is { } reason) ShowStatus("Archive.ModelUnsupported", reason);
                else ShowStatus("Archive.ModelUnavailable");
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception failure)
        {
            status.ReportFailure(nameof(ActorsTabAdapter), failure);
            if (token.IsCancellationRequested || !context.Workspace.Session.IsCurrent(snapshot)) return;
            _preview.Visibility = Visibility.Collapsed;
            ShowStatus("Archive.ModelFailed", failure.Message);
        }
    }

    private void OnPresentationFailed(ModelDocument scene, BrowserSnapshot? snapshot, long request, Exception failure)
    {
        if (!ReferenceEquals(snapshot, _snapshot) || _selection?.IsCancellationRequested != false ||
            _presenter?.IsCurrent(scene, snapshot, request) != true) return;
        _preview.Visibility = Visibility.Collapsed;
        ShowStatus("Archive.ModelFailed", failure.Message);
        context.CaptureStatus(() => !_closed && _active && ReferenceEquals(snapshot, _snapshot) &&
            _selection?.IsCancellationRequested == false && _presenter?.IsCurrent(scene, snapshot, request) == true)
            .ReportFailure(nameof(ActorsTabAdapter), failure);
    }

    private void ShowStatus(string resource, params object?[] args)
    {
        _stageMessage = (resource, args);
        ApplyStageMessage();
    }

    /// <summary>Writes the preview's state in the line under the stage, in the display language.</summary>
    private void ApplyStageMessage()
    {
        if (_view is not { } view || _stageMessage is not { } message) return;
        var language = context.Window.Localization.Language;
        view.StageStatus = string.Format(language.Culture, language.GetString(message.Resource), message.Args);
    }

    internal async Task ClearAsync()
    {
        _catalog = null;
        _snapshot = null;
        var thumbnail = RetireThumbnailsAsync();
        _rows = [];
        _filter.ReplaceItems([]);
        _checked.Clear();
        RefreshExportAvailability();
        ShowDetails(null);
        _view?.ShowName(string.Empty, null);
        var selection = _selection;
        _selection = null;
        selection?.Cancel();
        try { await _selectionWork; }
        finally { selection?.Dispose(); }
        _preview.Visibility = Visibility.Collapsed;
        await Task.WhenAll(_presenter?.ClearAsync() ?? Task.CompletedTask, thumbnail);
        _thumbnailRefresh = Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_retired) return;
        if (!_closed)
        {
            _closed = true;
            _export.Click -= OnExportChecked;
            _cancelExport.Click -= OnCancelExport;
            context.Window.Localization.Language.Changed -= OnLanguageChanged;
            if (_view is { } view)
            {
                view.Gallery.ItemsView.SelectionChanged -= OnSelectionChanged;
                view.Gallery.ThumbnailRequested -= OnThumbnailRequested;
                view.Gallery.ThumbnailScaleChanged -= OnThumbnailScaleChanged;
                view.Toolbar.SearchChanged -= OnSearchChanged;
                view.SelectAllRequested -= OnCheckVisible;
                view.DeselectAllRequested -= OnUncheckAll;
            }
        }
        await ClearAsync();
        await _thumbnailInputs.RetryFailedAsync();
        if (_exportActions is { } actions) await actions.DisposeAsync();
        if (_exportJob is { } job) await job.DisposeAsync();
        await _initialization;
        if (_view is { } browser) await browser.DisposeAsync();
        if (_presenter is { } presenter)
        {
            presenter.SharedPresentationFailed -= OnPresentationFailed;
            await presenter.DisposeAsync();
            _presenter = null;
        }
        _filter.Dispose();
        _retired = true;
    }

    private sealed class ActorRow : ThumbnailItem<AweGenOneActorArt>
    {
        public override string Caption => Reference.ClassCode;
        public override string ListCaption => Reference.Art.OriginalPath;
        public override string AutomationKey => Reference.EngineClass + ":" + Reference.Art.Reference.Path;
        public override string Detail => Path.GetExtension(Reference.Art.OriginalPath).TrimStart('.').ToUpperInvariant();
        public override string Badge => string.Empty;
        public override string NoArtworkGlyph => "\uE77B";
    }
}
