using AweMultitool.Core.Browsing;
using AweMultitool.Core.Presentation.Data;
using AweMultitool.Core.Presentation.Dialogue;
using Microsoft.UI.Xaml;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Presentation.DataTabs;
using Slfx77.Multitool.WinUI.Data;
using Slfx77.Multitool.WinUI.Workspaces;

namespace AweMultitool;

/// <summary>Hosts archive metadata, the existing Records browser, and detected dialogue tables.</summary>
internal sealed class ArchiveDataWorkspace : IAsyncDisposable
{
    private readonly WindowWorkflowContext _context;
    private readonly Microsoft.UI.Xaml.Controls.Border _records = new();
    private readonly Func<IReadOnlyList<AssetReference>, Task<string>> _export;
    private RecordsPage? _recordsPage;
    private readonly DataCatalogSession _catalog = new();
    private readonly DialogueTabAdapter _dialogue;
    private readonly OverviewView _overview = new();
    private readonly DataTabHost _tabs = new();
    private BrowserSnapshot? _snapshot;
    private readonly UnusedContentPage _unused;
    private readonly Microsoft.UI.Xaml.Controls.Border _unusedPlace = UnusedContentPage.CreatePlace();
    private bool _ready;
    private bool _active;
    private bool _closed;

    internal ArchiveDataWorkspace(WindowWorkflowContext context, UnusedContentPage unused,
        Func<IReadOnlyList<AssetReference>, Task<string>> export)
    {
        _context = context;
        _export = export;
        _unused = unused;
        _dialogue = new DialogueTabAdapter(context);
        var localization = context.Window.Localization;
        _overview.Initialize(localization);
        _tabs.Initialize(localization);
        _tabs.SelectionChanged += OnTabChanged;
        SetTabs(false);
    }

    internal FrameworkElement View => _tabs;

    /// <summary>Opens the named tab when the open archive has it.</summary>
    internal bool Select(string key) => _tabs.TrySelect(key);
    internal bool IsRetired => _catalog.IsRetired;

    internal async Task SetSourceAsync(BrowserSnapshot? snapshot)
    {
        if (snapshot?.Source is not IArchiveAssetSource) snapshot = null;
        if (_closed || ReferenceEquals(_snapshot, snapshot)) return;
        _snapshot = snapshot;
        _ready = false;
        _catalog.FollowSource(snapshot);
        _overview.Clear();
        await Task.WhenAll(_tabs.ResetSourceAsync(), _dialogue.ClearAsync(), RetireRecordsAsync().AsTask());
        if (_closed || !ReferenceEquals(_snapshot, snapshot)) return;
        SetTabs(false);
        _ready = snapshot is not null;
        await DiscoverIfActiveAsync();
    }

    internal Task SetPresentationActiveAsync(bool active)
    {
        _active = active;
        UpdateDialogueActivity();
        return DiscoverIfActiveAsync();
    }

    private async Task DiscoverIfActiveAsync()
    {
        if (_closed || !_active || !_ready || _tabs.IsSourceReady ||
            _snapshot is not { Source: IArchiveAssetSource archive } snapshot)
            return;

        _tabs.MarkSourceReady();
        try
        {
            var result = await _catalog.GetAsync(snapshot, archive.SourcePath, snapshot.CancellationToken);
            if (!_closed && ReferenceEquals(_snapshot, snapshot) && _context.Workspace.Session.IsCurrent(snapshot))
            {
                var binaryDialogue = result.Tables.Count(AweDialogueCatalog.HasAuthoredLines);
                var dialogue = binaryDialogue + result.PlainTextDialogue.Count(AweDialogueCatalog.HasAuthoredLines);
                _overview.SetGroups(
                [
                    new OverviewGroup(DocumentText.Resource("Data.Overview.Tables"),
                    [
                        new OverviewCount(DocumentText.Resource("Data.Overview.ScriptTables"), result.Tables.Count - binaryDialogue),
                        new OverviewCount(DocumentText.Resource("Data.Overview.DialogueTables"), dialogue)
                    ])
                ]);
                SetTabs(dialogue != 0);
            }
        }
        catch (OperationCanceledException) when (snapshot.CancellationToken.IsCancellationRequested) { }
        catch (Exception failure)
        {
            if (!_closed && ReferenceEquals(_snapshot, snapshot))
                _context.Window.ReportFailure(nameof(ArchiveDataWorkspace), failure);
        }
    }

    private void SetTabs(bool hasDialogue)
    {
        var tabs = new List<DataTabSpec>
        {
            new(DataTabKeys.Overview, DataTabKeys.CaptionKey(DataTabKeys.Overview), () => _overview, FillOverviewAsync),
            new(DataTabKeys.Records, DataTabKeys.CaptionKey(DataTabKeys.Records), () => _records, FillRecordsAsync)
        };
        if (hasDialogue)
            tabs.Add(new(DataTabKeys.Dialogue, DataTabKeys.CaptionKey(DataTabKeys.Dialogue), () => _dialogue.View, FillDialogueAsync));
        tabs.Add(new(DataTabKeys.Unused, DataTabKeys.CaptionKey(DataTabKeys.Unused), () => _unusedPlace));
        _tabs.SetTabs(tabs);
        UpdateDialogueActivity();
    }

    private Task FillOverviewAsync(DataTabFillContext context)
    {
        context.Token.ThrowIfCancellationRequested();
        if (_snapshot?.Source is IArchiveAssetSource archive)
        {
            var language = _context.Window.Localization.Language;
            _overview.SetFacts(
            [
                new(DocumentText.Resource("Data.Overview.Source"), archive.SourcePath),
                SourceOverviewPresentation.Detected(archive.Kind, language),
                new(DocumentText.Resource("Fact.Records"), archive.Catalog.Count.ToString("N0", language.Culture))
            ]);
        }
        return Task.CompletedTask;
    }

    private async Task FillRecordsAsync(DataTabFillContext context)
    {
        if (_snapshot is not { Source: IArchiveAssetSource archive } snapshot || _recordsPage is not null) return;
        var export = archive is InstallShieldAssetSource ? null : _export;
        var page = await RecordsPage.CreateAsync(new ArchiveRecordSource(snapshot, archive.Catalog, _context.Window.Localization, export),
            _context.Window.Localization);
        if (_closed || !ReferenceEquals(_snapshot, snapshot) || context.Token.IsCancellationRequested)
        {
            await page.DisposeAsync();
            return;
        }
        _recordsPage = page;
        _records.Child = page.View;
    }

    private ValueTask RetireRecordsAsync()
    {
        var page = _recordsPage;
        _recordsPage = null;
        _records.Child = null;
        return page?.DisposeAsync() ?? ValueTask.CompletedTask;
    }

    private async Task FillDialogueAsync(DataTabFillContext context)
    {
        if (_snapshot is not { Source: IArchiveAssetSource archive } snapshot) return;
        var result = await _catalog.GetAsync(snapshot, archive.SourcePath, context.Token);
        await _dialogue.ShowAsync(snapshot, archive.SourcePath, result, context.Token);
    }

    private void OnTabChanged(object? sender, string? key) => UpdateDialogueActivity();

    private void UpdateDialogueActivity()
    {
        _dialogue.SetPresentationActive(_active && _tabs.SelectedKey == DataTabKeys.Dialogue);
        if (_active && _tabs.SelectedKey == DataTabKeys.Unused) _unused.ShowIn(_unusedPlace, _snapshot?.Source is IArchiveAssetSource { Kind: ArchiveSourceKind.Omt } archive ? archive.SourcePath : null);
    }

    public async ValueTask DisposeAsync()
    {
        if (!_closed)
        {
            _closed = true;
            _snapshot = null;
            _tabs.SelectionChanged -= OnTabChanged;
        }
        await Task.WhenAll(_tabs.ResetSourceAsync(), _dialogue.DisposeAsync().AsTask(), _catalog.DisposeAsync().AsTask(),
            RetireRecordsAsync().AsTask());
    }
}
