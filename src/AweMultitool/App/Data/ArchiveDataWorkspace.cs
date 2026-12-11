using AweMultitool.Core.Browsing;
using AweMultitool.Core.Presentation.Dialogue;
using Microsoft.UI.Xaml;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Presentation.DataTabs;
using Slfx77.Multitool.WinUI.Data;

namespace AweMultitool;

/// <summary>Hosts archive metadata, the existing Records browser, and detected dialogue tables.</summary>
internal sealed class ArchiveDataWorkspace : IAsyncDisposable
{
    private readonly WindowWorkflowContext _context;
    private readonly FrameworkElement _records;
    private readonly DataCatalogSession _catalog = new();
    private readonly DialogueTabAdapter _dialogue;
    private readonly OverviewView _overview = new();
    private readonly DataTabHost _tabs = new();
    private BrowserSnapshot? _snapshot;
    private bool _ready;
    private bool _active;
    private bool _closed;

    internal ArchiveDataWorkspace(WindowWorkflowContext context, FrameworkElement records)
    {
        _context = context;
        _records = records;
        _dialogue = new DialogueTabAdapter(context);
        var localization = context.Window.Localization;
        _overview.Initialize(localization);
        _tabs.Initialize(localization);
        _tabs.SelectionChanged += OnTabChanged;
        SetTabs(false);
    }

    internal FrameworkElement View => _tabs;
    internal bool IsRetired => _catalog.IsRetired;

    internal async Task SetSourceAsync(BrowserSnapshot? snapshot)
    {
        if (snapshot?.Source is not IArchiveAssetSource) snapshot = null;
        if (_closed || ReferenceEquals(_snapshot, snapshot)) return;
        _snapshot = snapshot;
        _ready = false;
        _catalog.FollowSource(snapshot);
        _overview.Clear();
        await Task.WhenAll(_tabs.ResetSourceAsync(), _dialogue.ClearAsync());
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
            new(DataTabKeys.Records, DataTabKeys.CaptionKey(DataTabKeys.Records), () => _records)
        };
        if (hasDialogue)
            tabs.Add(new(DataTabKeys.Dialogue, DataTabKeys.CaptionKey(DataTabKeys.Dialogue), () => _dialogue.View, FillDialogueAsync));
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
                new(DocumentText.Resource("Fact.Records"), archive.Catalog.Count.ToString("N0", language.Culture))
            ]);
        }
        return Task.CompletedTask;
    }

    private async Task FillDialogueAsync(DataTabFillContext context)
    {
        if (_snapshot is not { Source: IArchiveAssetSource archive } snapshot) return;
        var result = await _catalog.GetAsync(snapshot, archive.SourcePath, context.Token);
        await _dialogue.ShowAsync(snapshot, archive.SourcePath, result, context.Token);
    }

    private void OnTabChanged(object? sender, string? key) => UpdateDialogueActivity();

    private void UpdateDialogueActivity() =>
        _dialogue.SetPresentationActive(_active && _tabs.SelectedKey == DataTabKeys.Dialogue);

    public async ValueTask DisposeAsync()
    {
        if (!_closed)
        {
            _closed = true;
            _snapshot = null;
            _tabs.SelectionChanged -= OnTabChanged;
        }
        await Task.WhenAll(_tabs.ResetSourceAsync(), _dialogue.DisposeAsync().AsTask(), _catalog.DisposeAsync().AsTask());
    }
}
