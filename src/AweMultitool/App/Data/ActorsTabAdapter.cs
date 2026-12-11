// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Presentation.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.WinUI.Data;
using Slfx77.Multitool.WinUI.Direct3D12;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;

namespace AweMultitool;

/// <summary>Opens each authored class-art entry in the same native model viewer used by Assets.</summary>
internal sealed class ActorsTabAdapter(WindowWorkflowContext context) : IAsyncDisposable
{
    private readonly ListView _rows = new() { DisplayMemberPath = nameof(ActorRow.Label) };
    private readonly NativeScenePreview _preview = new() { AutomationPrefix = "Awe.Actors.Native" };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    private NativeModelPresenter? _presenter;
    private Grid? _view;
    private AssetBrowserCatalog? _catalog;
    private BrowserSnapshot? _snapshot;
    private CancellationTokenSource? _selection;
    private Task _selectionWork = Task.CompletedTask;
    private bool _active;
    private bool _closed;

    internal FrameworkElement View => _view ??= CreateView();
    internal bool NativeResourcesRetired => _presenter is null;

    private Grid CreateView()
    {
        AutomationProperties.SetAutomationId(_rows, "Awe.Actors.ClassArt");
        context.Window.Localization.Bind(_rows, AutomationProperties.NameProperty, "Data.Actors.ClassArt");
        AutomationProperties.SetAutomationId(_status, "Awe.Actors.Status");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _rows.SelectionChanged += OnSelectionChanged;

        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 320 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRowSpan(_rows, 2);
        Grid.SetColumn(_status, 1);
        Grid.SetColumn(_preview, 1);
        Grid.SetRow(_preview, 1);
        _preview.Visibility = Visibility.Collapsed;
        grid.Children.Add(_rows);
        grid.Children.Add(_status);
        grid.Children.Add(_preview);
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
        _catalog = catalog;
        _snapshot = snapshot;
        _rows.ItemsSource = rows.Select(static row => new ActorRow(row)).ToArray();
        ShowStatus("Data.Actors.Choose");
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_closed || _catalog is not { } catalog || _snapshot is not { } snapshot ||
            !context.Workspace.Session.IsCurrent(snapshot)) return;
        var previous = _selection;
        previous?.Cancel();
        _selection = CancellationTokenSource.CreateLinkedTokenSource(snapshot.CancellationToken);
        _preview.Visibility = Visibility.Collapsed;
        _selectionWork = ShowAsync(_selectionWork, previous, snapshot, catalog, _rows.SelectedItem as ActorRow,
            _selection.Token);
    }

    private async Task ShowAsync(Task previousWork, CancellationTokenSource? previous, BrowserSnapshot snapshot,
        AssetBrowserCatalog catalog, ActorRow? row, CancellationToken token)
    {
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
            await using var lease = snapshot.AcquireLease();
            var entry = row.Item.Art;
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
            if (shown) ShowStatus("Data.Actors.Art", entry.OriginalPath);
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
            context.Window.ReportFailure(nameof(ActorsTabAdapter), failure);
            if (token.IsCancellationRequested) return;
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
        context.Window.ReportFailure(nameof(ActorsTabAdapter), failure);
    }

    private void ShowStatus(string resource, params object?[] args) =>
        context.Window.Localization.Bind(_status, TextBlock.TextProperty, resource, args);

    internal async Task ClearAsync()
    {
        _catalog = null;
        _snapshot = null;
        _rows.ItemsSource = null;
        var selection = _selection;
        _selection = null;
        selection?.Cancel();
        try { await _selectionWork; }
        finally { selection?.Dispose(); }
        _preview.Visibility = Visibility.Collapsed;
        if (_presenter is { } presenter) await presenter.ClearAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (!_closed)
        {
            _closed = true;
            _rows.SelectionChanged -= OnSelectionChanged;
        }
        await ClearAsync();
        if (_presenter is not { } presenter) return;
        presenter.SharedPresentationFailed -= OnPresentationFailed;
        await presenter.DisposeAsync();
        _presenter = null;
    }

    private sealed record ActorRow(AweGenOneActorArt Item)
    {
        public string Label => Item.ClassCode.Length == 0
            ? Item.EngineClass + " · " + Path.GetFileName(Item.Art.OriginalPath)
            : Item.EngineClass + " (" + Item.ClassCode + ") · " + Path.GetFileName(Item.Art.OriginalPath);
    }
}
