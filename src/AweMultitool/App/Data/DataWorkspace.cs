using AweMultitool.Core.Presentation.Data;
using AweMultitool.Core.Presentation.Dialogue;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Presentation.DataTabs;
using Slfx77.Multitool.WinUI.Data;
using Slfx77.Multitool.WinUI.Direct3D12;

namespace AweMultitool;

/// <summary>Mounts the applicable tabs in the Shared Data workspace.</summary>
internal sealed class DataWorkspace : IAsyncDisposable
{
    private readonly DataTabHost _tabs = new();
    private readonly WindowWorkflowContext _context;
    private readonly ScriptsTab _records;
    private readonly DataCatalogSession _catalog;
    private readonly OverviewTabAdapter _overview;
    private readonly DialogueTabAdapter _dialogue;
    private readonly ActorsTabAdapter _actors;
    private readonly ReportsTabAdapter _reports;
    private readonly UnusedContentPage _unused;
    private readonly Border _unusedPlace = UnusedContentPage.CreatePlace();
    private bool _active;
    private bool _hasDialogue;
    private bool _hasActors;
    private bool _closed;

    internal DataWorkspace(WindowWorkflowContext context, ScriptsTab records, UnusedContentPage unused,
        DataCatalogSession catalog, ApplicationThumbnailCache thumbnailCache)
    {
        _context = context;
        _records = records;
        _unused = unused;
        _catalog = catalog;
        _overview = new OverviewTabAdapter(context.Window.Localization);
        _dialogue = new DialogueTabAdapter(context);
        _actors = new ActorsTabAdapter(context, thumbnailCache);
        _reports = new ReportsTabAdapter(context);
        _records.Visibility = Visibility.Collapsed;
        _tabs.Initialize(context.Window.Localization);
        _tabs.SelectionChanged += OnSelectionChanged;
        context.Workspace.Changed += OnSourceChanged;
        SetTabs();
    }

    internal FrameworkElement View => _tabs;

    /// <summary>Opens the named tab when the open source has it.</summary>
    internal bool Select(string key) => _tabs.TrySelect(key);
    internal bool IsRetired => _catalog.IsRetired;
    internal bool NativeResourcesRetired => _actors.NativeResourcesRetired;

    internal void EnableNativePreview(Direct3D12Graphics graphics) => _actors.EnableNativePreview(graphics);

    internal void SetPresentationActive(bool active)
    {
        _active = active;
        UpdatePresentation();
    }

    private void SetTabs() => _tabs.SetTabs(DataTabPolicy.Order(
            AweDataTabPolicy.VisibleFor(_context.Workspace.Archive is not null, _hasDialogue, _hasActors)
                .Append(DataTabKeys.Unused).Distinct(), DataTabKeys.StandardOrder)
        .Select(key => key switch
        {
            DataTabKeys.Unused => new DataTabSpec(key, DataTabKeys.CaptionKey(key), () => _unusedPlace),
            DataTabKeys.Overview => new DataTabSpec(key, DataTabKeys.CaptionKey(key), () => _overview.View, FillOverviewAsync),
            DataTabKeys.Dialogue => new DataTabSpec(key, DataTabKeys.CaptionKey(key), () => _dialogue.View, FillDialogueAsync),
            DataTabKeys.Actors => new DataTabSpec(key, DataTabKeys.CaptionKey(key), () => _actors.View, FillActorsAsync),
            DataTabKeys.Reports => new DataTabSpec(key, DataTabKeys.CaptionKey(key), () => _reports.View, FillReportsAsync),
            _ => new DataTabSpec(key, DataTabKeys.CaptionKey(key), () => _records)
        }));

    private void OnSelectionChanged(object? sender, string? key) => UpdatePresentation();

    private void UpdatePresentation()
    {
        _records.Visibility = _active && _tabs.SelectedKey == DataTabKeys.Records ? Visibility.Visible : Visibility.Collapsed;
        _dialogue.SetPresentationActive(_active && _tabs.SelectedKey == DataTabKeys.Dialogue);
        _actors.SetPresentationActive(_active && _tabs.SelectedKey == DataTabKeys.Actors);
        _reports.SetPresentationActive(_active && _tabs.SelectedKey == DataTabKeys.Reports);
        if (_active && _tabs.SelectedKey == DataTabKeys.Unused) _unused.ShowIn(_unusedPlace, _context.Workspace.Folder);
    }

    private async void OnSourceChanged(object? sender, EventArgs args)
    {
        var snapshot = _context.Workspace.Session.Current;
        _catalog.FollowSource(snapshot);
        _overview.Clear();
        _hasDialogue = false;
        _hasActors = _context.Workspace.Folder is { } root && AweGenOneActors.MayHaveActors(root);
        try
        {
            await Task.WhenAll(_tabs.ResetSourceAsync(), _dialogue.ClearAsync(), _actors.ClearAsync(), _reports.ClearAsync());
            if (_closed || !ReferenceEquals(snapshot, _context.Workspace.Session.Current)) return;
            SetTabs();
            UpdatePresentation();
            if (snapshot is not null && _context.Workspace.Folder is { } folder)
            {
                _tabs.MarkSourceReady();
                var catalog = await _catalog.GetAsync(snapshot, folder, snapshot.CancellationToken);
                if (!_closed && _context.Workspace.Session.IsCurrent(snapshot) &&
                    AweDialogueCatalog.HasDialogue(catalog))
                {
                    _hasDialogue = true;
                    SetTabs();
                }
            }
        }
        catch (OperationCanceledException) when (snapshot?.CancellationToken.IsCancellationRequested == true) { }
        catch (Exception failure)
        {
            if (!_closed && ReferenceEquals(snapshot, _context.Workspace.Session.Current))
                _context.Window.ReportFailure(nameof(DataWorkspace), failure);
        }
    }

    private async Task FillDialogueAsync(DataTabFillContext context)
    {
        if (_context.Workspace is not { Folder: { } folder } source || source.Session.Current is not { } snapshot) return;
        var catalog = await _catalog.GetAsync(snapshot, folder, context.Token);
        await _dialogue.ShowAsync(snapshot, folder, catalog, context.Token);
    }

    private Task FillActorsAsync(DataTabFillContext context) => _context.Workspace.Session.Current is { } snapshot
        ? _actors.FillAsync(snapshot, context)
        : Task.CompletedTask;

    private async Task FillReportsAsync(DataTabFillContext context)
    {
        if (_context.Workspace is not { Folder: { } folder } source || source.Session.Current is not { } snapshot) return;
        var catalog = await _catalog.GetAsync(snapshot, folder, context.Token);
        await _reports.ShowAsync(snapshot, folder, catalog, context.Token);
    }

    private async Task FillOverviewAsync(DataTabFillContext context)
    {
        if (_context.Workspace is not { Folder: { } folder } source || source.Session.Current is not { } snapshot) return;
        var catalog = await _catalog.GetAsync(snapshot, folder, context.Token);
        context.Token.ThrowIfCancellationRequested();
        if (!_closed && source.Session.IsCurrent(snapshot))
        {
            _overview.Show(folder, catalog);
            _context.CaptureSourceStatus(snapshot).SetStatusResource("Scripts.CatalogFound", catalog.Catalog.Levels.Count,
                catalog.Tables.Count, catalog.TextFiles.Count, catalog.Catalog.Links.Count, catalog.UnreadableFiles);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_closed)
        {
            _closed = true;
            _context.Workspace.Changed -= OnSourceChanged;
            _tabs.SelectionChanged -= OnSelectionChanged;
            _overview.Dispose();
        }

        await Task.WhenAll(_tabs.ResetSourceAsync(), _catalog.DisposeAsync().AsTask(), _dialogue.DisposeAsync().AsTask(),
            _actors.DisposeAsync().AsTask(), _reports.DisposeAsync().AsTask());
    }
}
