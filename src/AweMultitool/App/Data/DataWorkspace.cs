using AweMultitool.Core.Presentation.Data;
using Microsoft.UI.Xaml;
using Slfx77.Multitool.Core.Presentation.DataTabs;
using Slfx77.Multitool.WinUI.Data;

namespace AweMultitool;

/// <summary>Mounts the source overview and the existing record browser in the shared Data workspace.</summary>
internal sealed class DataWorkspace : IAsyncDisposable
{
    private readonly DataTabHost _tabs = new();
    private readonly WindowWorkflowContext _context;
    private readonly ScriptsTab _records;
    private readonly DataCatalogSession _catalog;
    private readonly OverviewTabAdapter _overview;
    private bool _active;
    private bool _closed;

    internal DataWorkspace(WindowWorkflowContext context, ScriptsTab records, DataCatalogSession catalog)
    {
        _context = context;
        _records = records;
        _catalog = catalog;
        _overview = new OverviewTabAdapter(context.Window.Localization);
        _records.Visibility = Visibility.Collapsed;
        _tabs.Initialize(context.Window.Localization);
        _tabs.SelectionChanged += OnSelectionChanged;
        context.Workspace.Changed += OnSourceChanged;
        SetTabs();
    }

    internal FrameworkElement View => _tabs;
    internal bool IsRetired => _catalog.IsRetired;

    internal void SetPresentationActive(bool active)
    {
        _active = active;
        UpdateRecordsActivity();
    }

    private void SetTabs() => _tabs.SetTabs(AweDataTabPolicy.VisibleFor(_context.Workspace.Archive is not null)
        .Select(key => key == DataTabKeys.Overview
            ? new DataTabSpec(key, DataTabKeys.CaptionKey(key), () => _overview.View, FillOverviewAsync)
            : new DataTabSpec(key, DataTabKeys.CaptionKey(key), () => _records)));

    private void OnSelectionChanged(object? sender, string? key) => UpdateRecordsActivity();

    private void UpdateRecordsActivity() => _records.Visibility = _active && _tabs.SelectedKey == DataTabKeys.Records
        ? Visibility.Visible : Visibility.Collapsed;

    private async void OnSourceChanged(object? sender, EventArgs args)
    {
        var snapshot = _context.Workspace.Session.Current;
        _catalog.FollowSource(snapshot);
        _overview.Clear();
        try
        {
            await _tabs.ResetSourceAsync();
            if (_closed || !ReferenceEquals(snapshot, _context.Workspace.Session.Current)) return;
            SetTabs();
            UpdateRecordsActivity();
            if (_context.Workspace.Folder is not null) _tabs.MarkSourceReady();
        }
        catch (Exception failure)
        {
            if (!_closed && ReferenceEquals(snapshot, _context.Workspace.Session.Current))
                _context.Window.ReportFailure(nameof(DataWorkspace), failure);
        }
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

        await Task.WhenAll(_tabs.ResetSourceAsync(), _catalog.DisposeAsync().AsTask());
    }
}
