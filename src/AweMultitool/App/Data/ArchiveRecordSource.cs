using AweMultitool.Core.Browsing;
using AweMultitool.Core.Presentation.Archives;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.Core.Presentation;
using Slfx77.Multitool.Core.Records;
using Slfx77.Multitool.Core.Tables;
using Slfx77.Multitool.WinUI.Layout;
using Slfx77.Multitool.WinUI.Localization;
using Slfx77.Multitool.WinUI.Workspaces;

namespace AweMultitool;

/// <summary>The records of one open archive for Shared's Records page: by type, with check boxes and an Export page.</summary>
/// <remarks>Facts are the archive details the Files preview shows. Export writes the checked originals through the archive page.</remarks>
internal sealed class ArchiveRecordSource : IWorkspaceRecordSource
{
    private const string All = "all", Readable = "readable", Renamed = "renamed";
    private readonly BrowserSnapshot _snapshot;
    private readonly LocalizationController _localization;
    private readonly Func<IReadOnlyList<AssetReference>, Task<string>>? _export;
    private readonly List<WorkspaceRecord> _records = [];
    private readonly Dictionary<string, ArchiveCatalogEntry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _kinds = new(StringComparer.Ordinal);
    private readonly TextBlock _checked = new() { Style = (Style)Application.Current.Resources["ExplorePropertyValueStyle"] };
    private readonly TextBlock _state = PanelRow.Note(string.Empty);
    private readonly Button _exportButton = new() { Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
    private readonly Button _clear = new();
    private readonly CheckMenu _filters;
    private TableChecks<WorkspaceRecord>? _checks;

    /// <param name="snapshot">The window snapshot the archive belongs to.</param>
    /// <param name="entries">The archive's catalog, in archive order.</param>
    /// <param name="localization">The window's localization controller.</param>
    /// <param name="export">Writes checked originals and returns the status to show, or null when the archive offers no checks.</param>
    internal ArchiveRecordSource(BrowserSnapshot snapshot, IReadOnlyList<ArchiveCatalogEntry> entries, LocalizationController localization,
        Func<IReadOnlyList<AssetReference>, Task<string>>? export)
    {
        _snapshot = snapshot;
        _localization = localization;
        _export = export;
        _filters = new CheckMenu(localization,
        [
            new CheckMenuItem(Readable, catalog => catalog.GetString("Archive.ReadableOnly"), IsOn: false),
            new CheckMenuItem(Renamed, catalog => catalog.GetString("Archive.RenamedOnly"), IsOn: false)
        ], "Records.Filters");
        var app = localization.Language;
        foreach (var entry in entries)
        {
            var id = entry.Reference.Path;
            var kind = ArchiveAssetTypeHints.GetKindId(entry);
            _entries[id] = entry;
            _kinds[id] = kind;
            var document = ArchiveDetailsPresentation.Create(entry, snapshot, snapshot.Generation);
            var facts = document.Facts.Select(fact => new RecordField(fact.Name.Resolve(app), fact.Value.Resolve(app))).ToList();
            _records.Add(new WorkspaceRecord(id, entry.OriginalPath, string.Format(app.Culture, app.GetString("ArchiveRecords.Caption"), KindName(kind), entry.Length),
                [new RecordSection(app.GetString("ArchiveRecords.Facts"), facts)],
                new Dictionary<string, string> { [app.GetString("ArchiveRecords.Type")] = entry.OmtEntry?.Type ?? Path.GetExtension(entry.OriginalPath).TrimStart('.') }));
        }
        Families =
        [
            new(app.GetString("ArchiveRecords.Archive"), [new(All, app.GetString("ArchiveRecords.All"), _records.Count)]),
            new(app.GetString("ArchiveRecords.Types"), [.. _kinds.Values.GroupBy(kind => kind, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal).Select(group => new RecordTypeItem(group.Key, KindName(group.Key), group.Count()))])
        ];
        Pages = export is null ? [] : [new WorkspacePage("Export", "ArchiveRecords.Export", ExportPage())];
    }

    public IReadOnlyList<RecordTypeFamily> Families { get; }
    public string First => _records.Count > 0 ? _records[0].Id : All;
    public IReadOnlyList<string> Orders => [Text("ArchiveRecords.ByName"), Text("ArchiveRecords.ByIdentity")];
    public bool HasLinks => false;
    public bool HasChecks => _export is not null;
    public IReadOnlyList<WorkspacePage> Pages { get; }
    public UIElement ToolbarCommand => _filters;

    public IReadOnlyList<TableColumn<WorkspaceRecord>> Keys =>
    [
        new("size", Text("Fact.Size"), TableColumnKind.Bytes, record => _entries[record.Id].Length)
            { Width = double.NaN, Text = record => SizeText.Format(_entries[record.Id].Length, Shared()) },
        new("identity", Text("Archive.Details.Identity"), TableColumnKind.Text, record => record.Id) { Width = double.NaN },
        new("path", Text("Archive.Details.ExportPath"), TableColumnKind.Text, record => _entries[record.Id].ExportPath) { Width = double.NaN, Visible = false }
    ];

    public Task LoadAsync() => Task.CompletedTask;

    public string? TypeOf(string id) => _entries.ContainsKey(id) || id == All ? All : _kinds.ContainsValue(id) ? id : null;

    public string OrderColumn(string type, int order) => "identity";

    public string SearchHint(string type) => Text("ArchiveRecords.Search");

    public (string Name, int Count) Describe(string type) =>
        (type == All ? Text("ArchiveRecords.All") : KindName(type), type == All ? _records.Count : _kinds.Values.Count(kind => kind == type));

    public IReadOnlyList<string> Compared(string type) => [Text("ArchiveRecords.Type")];

    public Task<IReadOnlyList<WorkspaceRecord>> ReadAsync(string type) => Task.FromResult<IReadOnlyList<WorkspaceRecord>>(_records);

    public bool Shows(string type, WorkspaceRecord record)
    {
        var entry = _entries[record.Id];
        return (type == All || _kinds[record.Id] == type) && (!_filters.IsOn(Readable) || entry.CanRead) &&
            (!_filters.IsOn(Renamed) || entry.HasConflictingPath);
    }

    public void Attach(RecordTable<WorkspaceRecord> table, Action refilter)
    {
        _filters.Changed += (_, _) => refilter();
        if (_export is null) return;
        _checks = table.Binding.AttachChecks(_snapshot, record => _entries[record.Id].Reference);
        _checks.Changed += (_, _) => Count();
        Count();
    }

    private PanelSection ExportPage()
    {
        _localization.Bind(_exportButton, ContentControl.ContentProperty, "Archive.Export");
        _localization.Bind(_clear, ContentControl.ContentProperty, "Archive.ClearSelection");
        _clear.Click += (_, _) => _checks?.SelectNone();
        _exportButton.Click += async (_, _) =>
        {
            if (_checks is not { SelectedCount: > 0 } checks || _export is null) return;
            _exportButton.IsEnabled = false;
            try { _state.Text = await _export(checks.CaptureSelected()); }
            finally { Count(); }
        };
        return new PanelSection(Text("ArchiveRecords.OriginalRecords"), PanelRow.Entry(Text("ArchiveRecords.Checked"), _checked),
            new ResponsiveCommandPanel { Gap = WorkspaceMetrics.Gap, Children = { _exportButton, _clear } }, _state);
    }

    private void Count()
    {
        var count = _checks?.SelectedCount ?? 0;
        _checked.Text = string.Format(_localization.Language.Culture, Text(count == 1 ? "ArchiveRecords.OneRecord" : "ArchiveRecords.Records"), count);
        (_exportButton.IsEnabled, _clear.IsEnabled) = (count > 0, count > 0);
    }

    private string KindName(string kind) => Text("ArchiveRecords.Kind." + kind);

    private string Text(string key) => _localization.Language.GetString(key);

    private IStringCatalog Shared() => SharedStrings.Create(_localization.Language.Culture, _localization.Language.IsPseudoLocalized);
}
