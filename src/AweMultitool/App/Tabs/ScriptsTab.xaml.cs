using System.Globalization;
using Slfx77.Multitool.WinUI.Layout;
using Slfx77.Multitool.WinUI.Browsing;
using Slfx77.Multitool.Core.Operations;
using AweMultitool.Core.Localization;
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Operations;
using AweMultitool.Diagnostics;
using AweMultitool.Core.Presentation.Scripts;
using Slfx77.Multitool.WinUI.Operations;
using Slfx77.Multitool.WinUI.Tables;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AweMultitool;

/// <summary>
///     Browses the game's scripting layer. For the <c>.gam</c> games that is every placed entity with
///     the properties that wire them together — trigger chains, patrol routes, camera sequences —
///     navigable by following links. For the later games it is the decoded script and dialogue tables.
/// </summary>
public sealed partial class ScriptsTab : UserControl, IAsyncDisposable
{
    private WindowWorkflowContext? _workflowContext;
    private DataCatalogSession? _dataCatalog;
    private readonly DialoguePlaybackTrace? _dialogueTrace;
    private ExportJobPresenter<ScriptExportRequest, OperationAttempt<bool>>? _export;

    /// <summary>The borrowed source and window services assigned before this pane is loaded.</summary>
    /// <exception cref="InvalidOperationException">The pane has not been bound to its owning window.</exception>
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The pane has not been bound to its owning workflow.");

    /// <summary>Source-bound return locations for explicit references; ordinary row selection remains owned by this pane.</summary>
    private readonly ScriptReferenceNavigation _referenceNavigation = new();
    private readonly ScriptsBackHistory _backHistory;
    private readonly ScriptItemTable _itemTable;

    private List<ListRow> _files = [];
    private readonly BrowserFilterController<ListRow> _fileFilter = new(FileSearchFields);
    private string _itemsNoun = "Object";
    private readonly BrowserTypeFilterSelection _fileTypes = new();
    private ListRow? _selectedFile;
    private ListRow? _selectedItem;
    private bool _updatingFileProjection;
    private bool _updatingItemProjection;
    private readonly CancellationTokenSource _scriptsLifetime = new();
    private readonly PresentationActivity _detailsActivity;
    private readonly ScriptObjectRecordAdapter _objectRecord;
    private bool _detailsPresentationActive;

    private GamScriptCatalog? _catalog;
    private bool _constructed;
    private GamScriptLevel? _currentLevel;
    private ScriptTableRow? _currentTable;
    private Gen4TextFileRow? _currentText;
    private bool _disposed;
    private SharedFolderBinding? _folder;
    private List<ScriptLineRow> _lineRows = [];
    private List<ScriptObjectRow> _objectRows = [];
    private string? _root;

    /// <summary>Creates retained script details and the shared owner for verified dialogue audio.</summary>
    public ScriptsTab()
    {
        _scriptExportActions = new(RefreshScriptExportAvailability, RefreshScriptExportAvailability, ReportScriptCommandFailure);
        _voiceExportActions = new(RefreshDialogueExportAvailability, RefreshDialogueExportAvailability, ReportScriptCommandFailure);
        _destinationActions = new(static () => { }, static () => { }, ReportScriptCommandFailure);
        InitializeComponent();
        _backHistory = new ScriptsBackHistory(this, BackButton, GoBack);
        _objectRecord = new ScriptObjectRecordAdapter(ObjectRecordPane, DetailsPane, NavigateDocumentReference);
        RefreshFileTypes();
        _fileTypes.Changed += FileTypes_Changed;
        _detailsActivity = new PresentationActivity(DetailsPane, UpdateDetailsPresentation, UpdateDetailsPresentation);
        _contentsActivity = new PresentationActivity(ContentsPane, UpdateScriptContentsPresentation, UpdateScriptContentsPresentation);
        DetailsPane.SetPresentationActive(false);
        ContentsView.SetPresentationActive(false);
        FileList.ItemsSource = _fileFilter.VisibleItems;
        FileSearchToolbar.SearchChanged += FileSearch_Changed;
        FilterBox.SearchChanged += Filter_SearchChanged;
        _itemTable = CreateItemTable();
        _dialogueTrace = DialoguePlaybackTrace.Create(DialoguePreview, () => string.Create(CultureInfo.InvariantCulture,
            $"version={_dialogueVersion} source={DialoguePlaybackTrace.Identity(_dialogueRowsSnapshot)} generation={_dialogueRowsSnapshot?.Generation} line={(_selectedItem as ScriptLineRow)?.Line.Index} detailsActive={_detailsPresentationActive}"));

        Loaded += OnLoaded;
        _constructed = true;
    }

    /// <summary>Binds the window and shared navigation panels without replacing script, detail or playback controls.</summary>
    /// <param name="context">The borrowed workspace and native window services.</param>
    /// <exception cref="ArgumentNullException">The context is null.</exception>
    /// <exception cref="ObjectDisposedException">The pane is already disposed.</exception>
    /// <exception cref="InvalidOperationException">A different window context was already assigned.</exception>
    internal void BindWorkflow(WindowWorkflowContext context, DataCatalogSession catalog)
    {
        ArgumentNullException.ThrowIfNull(context);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ReferenceEquals(_workflowContext, context)) return;
        if (_workflowContext is not null)
            throw new InvalidOperationException("The pane is already bound to another workflow owner.");
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext(this, context.Window.Localization);
        _workflowContext = context;
        _dataCatalog = catalog;
        _objectRecord.Bind(context.Window.Localization);
        ExportDestination.Initialize(context.Window.Localization, "Scripts.Export.Destination");
        _itemTable.Initialize(context.Window.Localization);
        SetItemTableKind(ScriptItemTableKind.TableLine);
        ContentsView.Initialize(context.Window.Localization, "Scripts.Contents");
        ContentsView.Failed += OnScriptContentsFailed;
        FileSearchToolbar.InitializeSearch(context.Window.Localization);
        FileSearchToolbar.SetSearchCaption(static catalog => catalog.GetString("Scripts.SearchFiles"));
        FileTypeFilters.Initialize(_fileTypes, context.Window.Localization, "Scripts.Filter.Kinds");
        FilterBox.InitializeSearch(context.Window.Localization);
        SetItemsNoun("Object");
        DialoguePreview.Initialize(context.Window.Localization,
            DocumentText.Resource("Gui.ScriptsTab.Dialogueaudio.Text"), "Dialogue");
        _export = new ExportJobPresenter<ScriptExportRequest, OperationAttempt<bool>>(
            new RecoverableOperation<ScriptExportRequest, bool>(new ScriptExportOperation(),
                static error => error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException),
            ExportProgress, ExportStatus, CancelExportButton, context.Window.Localization,
            static result => result.IsSuccess && result.Value);
        _tsvExport = new ExportJobPresenter<ScriptTableTsvRequest, bool>(new ScriptTableTsvOperation(),
            ExportProgress, ExportStatus, CancelExportButton, context.Window.Localization, static written => written);
        _voiceExport = new ExportJobPresenter<DialogueAudioRequest, DialogueAudioResult>(new DialogueAudioOperation(),
            DialogueExportProgress, DialogueExportStatus, CancelDialogueExportButton, context.Window.Localization,
            static result => !string.IsNullOrEmpty(result.FilePath));
        context.Window.Localization.BindChoice(TableTextItem, "Scripts.Export.TableText");
        context.Window.Localization.BindChoice(TableJsonItem, "Scripts.Export.TableJson");
        Workspace.Initialize(context.Window.Localization, "Gui.ScriptsTab.Files.Text",
            "Gui.ScriptsTab.DetailsPanelItem.Text", "Scripts", "Scripts.Items");
        Workspace.InspectorPanel.CollapsedChanged += OnDetailsPanelCollapsedChanged;
    }

    /// <summary>Publishes one shutdown marker before retiring exports, dialogue reads and native ownership.</summary>
    /// <returns>The same asynchronous teardown for repeated or reentrant disposal requests.</returns>
    public ValueTask DisposeAsync()
    {
        if (_dialogueDisposal is not null) return new ValueTask(_dialogueDisposal);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dialogueDisposal = completion.Task;
        _ = DisposeWorkflowAsync(completion);
        return new ValueTask(_dialogueDisposal);
    }

    /// <summary>Starts export, contents and dialogue retirement, then preserves failures from every owner.</summary>
    /// <param name="completion">The shutdown marker already published to reentrant callers.</param>
    /// <returns>Completion after accepted writes, source scans, dialogue work and native controls retire.</returns>
    private async Task DisposeWorkflowAsync(TaskCompletionSource completion)
    {
        _disposed = true;
        _backHistory.Dispose();
        _referenceNavigation.Bind(null);
        Task cancellation;
        Task exports;
        Task dialogue;
        Task contents;
        try { cancellation = _scriptsLifetime.CancelAsync(); }
        catch (Exception exception) { cancellation = Task.FromException(exception); }
        try { exports = DisposeScriptExportsAsync(); }
        catch (Exception exception) { exports = Task.FromException(exception); }
        try { contents = DisposeScriptContentsAsync(); }
        catch (Exception exception) { contents = Task.FromException(exception); }
        try { dialogue = DisposeDialogueAudioAsync(); }
        catch (Exception exception) { dialogue = Task.FromException(exception); }
        var drain = Task.WhenAll(cancellation, exports, dialogue, contents);
        await drain.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        List<Exception> failures = drain.Exception?.InnerExceptions.ToList() ?? [];
        try { _scriptsLifetime.Dispose(); }
        catch (Exception exception) { failures.Add(exception); }
        if (failures.Count > 0) completion.TrySetException(failures);
        else if (drain.IsCanceled) completion.TrySetCanceled(CancellationToken.None);
        else completion.TrySetResult();
    }

    /// <summary>Initializes the retained details and source binding once for a live pane.</summary>
    /// <param name="sender">The mounted Scripts pane.</param>
    /// <param name="e">The initial loaded notification; retired panes do not acquire owners.</param>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_disposed) return;

        try
        {
            PanelSelector.SelectedItem = DetailsPanelItem;

            _folder = new SharedFolderBinding(
                Workflow, this, nameof(ScriptsTab), path => FolderText.Text = path, LoadAsync, cancelLoad: _scriptsLifetime.Cancel);
            _folder.Sync();
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(ScriptsTab), ex);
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
            Workflow.Window.ReportFailure(nameof(ScriptsTab), ex);
        }
    }

    /// <summary>Tracks a source scan so window teardown can cancel and drain its lease.</summary>
    /// <param name="root">The source folder requested by the window binding.</param>
    /// <param name="cancellationToken">The corresponding source snapshot lifetime.</param>
    /// <param name="status">Status authority captured when the source load was admitted.</param>
    /// <returns>The scan observed by the folder binding and retained for shutdown.</returns>
    private Task LoadAsync(string root, Slfx77.Multitool.WinUI.Workflows.IWindowWorkflowServices status, CancellationToken cancellationToken)
    {
        var task = LoadCoreAsync(root, status, cancellationToken);
        TrackDialogue(task);
        return task;
    }

    /// <summary>Publishes script rows only while their exact source and pane owner remain current.</summary>
    /// <param name="root">The source folder to scan.</param>
    /// <param name="cancellationToken">The snapshot lifetime, independent of the temporary scan token.</param>
    /// <param name="status">The initiating source's retained status authority.</param>
    private async Task LoadCoreAsync(string root, Slfx77.Multitool.WinUI.Workflows.IWindowWorkflowServices status, CancellationToken cancellationToken)
    {
        if (_disposed) return;
        await using var lease = _folder?.AcquireCurrent();
        if (lease is null || lease.Snapshot.CancellationToken != cancellationToken) return;
        using var scan = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _scriptsLifetime.Token);
        var token = scan.Token;
        BeginDialogueSource(cancellationToken);
        status.SetStatusResource("Status.ScriptsTabxaml.1");

        ClearScriptCatalog();
        var discovered = await _dataCatalog!.GetAsync(lease.Snapshot, root, token);
        var catalog = discovered.Catalog;
        token.ThrowIfCancellationRequested();
        if (_disposed || _folder?.IsCurrent(lease.Snapshot) != true) return;

        var tables = discovered.Tables.Select(source => CreateTableRow(source, root)).ToList();

        // Assigned together with the rows it describes, after the await: a second folder pick
        // during the scan must not leave _root naming a folder the listed rows did not come from —
        // the export pane computes paths relative to it.
        _root = root;
        _catalog = catalog;
        _dialogueRowsSnapshot = lease.Snapshot;
        _scriptPresentation = new ScriptsPresentation(catalog,
            tables.Select(table => new ScriptTablePresentationSource(table.Path, table.DisplayName, table.Table)),
            lease.Snapshot, lease.Snapshot.Generation);
        _textPresentation = new Gen4TextPresentation(discovered.TextFiles, lease.Snapshot, lease.Snapshot.Generation);

        _referenceNavigation.Bind(_scriptPresentation);
        BackButton.IsEnabled = false;
        _files = [];
        ReplaceItemSource(Array.Empty<ListRow>());
        _objectRows = [];
        _lineRows = [];
        _currentLevel = null;
        _currentTable = null;
        ResetDetails();

        var linkCounts = catalog.Links
            .GroupBy(link => link.SourceLevel)
            .ToDictionary(group => group.Key, group => group.Count());

        foreach (var entry in catalog.Levels)
        {
            // The relative directory keeps same-named levels apart when the root spans more than
            // one install — both Jimmy titles ship a Level1.gam.
            var directory = Path.GetDirectoryName(Path.GetRelativePath(root, entry.Path));
            _files.Add(new ScriptFileRow
            {
                Entry = entry,
                DisplayName = entry.Stem,
                Summary = $"id '{entry.Level.LevelId}' · " +
                          $"{EnglishCount.Of(entry.Level.Objects.Count, "object", "objects")}, " +
                          $"{EnglishCount.Of(linkCounts.GetValueOrDefault(entry), "link", "links")}" +
                          (string.IsNullOrEmpty(directory) ? "" : $" · {directory}")
            });
        }

        foreach (var row in tables)
        {
            _files.Add(row);
        }
        _files.AddRange(discovered.TextFiles.Select(source => new Gen4TextFileRow
        {
            Source = source,
            RelativePath = Path.GetRelativePath(root, source.Path),
            DisplayName = Path.GetFileName(source.Path),
            Summary = Path.GetRelativePath(root, source.Path)
        }));
        FileDiagnostics.Text = string.Join(Environment.NewLine, discovered.TextFailures.Select(failure =>
            $"{Path.GetRelativePath(root, failure.Path)}: {failure.Message}"));
        FileFailures.Visibility = discovered.TextFailures.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        RefreshFileTypes();
        UpdateFileProjection(() => _fileFilter.ReplaceItems(_files));
        RefreshScriptExportAvailability();

        status.SetStatusResource("Scripts.CatalogFound", catalog.Levels.Count, tables.Count,
            discovered.TextFiles.Count, catalog.Links.Count, discovered.UnreadableFiles);
    }

    /// <summary>Retires visible source identities and export admission while obsolete jobs drain their retained leases.</summary>
    private void ClearScriptCatalog()
    {
        ClearScriptContents();
        _selectedFile = null;
        _selectedItem = null;
        _currentLevel = null;
        _currentTable = null;
        _currentText = null;
        _textPresentation = null;
        _catalog = null;
        _root = null;
        _files = [];
        _objectRows = [];
        _lineRows = [];
        _referenceNavigation.Bind(null);
        FileDiagnostics.Text = string.Empty;
        FileFailures.Visibility = Visibility.Collapsed;
        BackButton.IsEnabled = false;
        RefreshFileTypes();
        UpdateFileProjection(() => _fileFilter.ReplaceItems(_files));
        ReplaceItemSource(Array.Empty<ListRow>());
        RefreshScriptExportAvailability();
    }

    /// <summary>Adapts one parsed portable table to the existing native row without reading its source again.</summary>
    /// <param name="source">Decoded text and the hash of the same admitted raw bytes.</param>
    /// <param name="root">The captured source root used only to describe the relative directory.</param>
    /// <returns>The existing application row consumed by export and verified dialogue matching.</returns>
    private static ScriptTableRow CreateTableRow(ScriptTableSource source, string root)
    {
        var directory = Path.GetDirectoryName(Path.GetRelativePath(root, source.Path));
        return new ScriptTableRow
        {
            Path = source.Path,
            Table = source.Table,
            Sha256 = source.Sha256,
            DisplayName = Path.GetFileNameWithoutExtension(source.Path),
            Summary = EnglishCount.Of(source.Table.Lines.Count, "line", "lines") +
                (string.IsNullOrEmpty(directory) ? "" : $" · {directory}")
        };
    }

    /// <summary>Provides original names, metadata and source identity to the shared literal file search.</summary>
    /// <param name="row">The borrowed level or decoded table row.</param>
    /// <returns>Display fields followed by original game identity, without decoding or navigating.</returns>
    private static IEnumerable<string?> FileSearchFields(ListRow row)
    {
        yield return row.DisplayName;
        yield return row.Summary;
        if (row is ScriptFileRow file)
        {
            yield return file.Entry.Path;
            yield return file.Entry.Level.LevelId;
        }
        else if (row is ScriptTableRow table)
        {
            yield return table.Path;
            yield return table.Table.Kind.ToString();
            yield return table.Sha256;
        }
        else if (row is Gen4TextFileRow text)
        {
            yield return text.Source.Path;
        }
    }

    /// <summary>Refreshes shared category counts without resetting visibility choices or reopening any source.</summary>
    private void RefreshFileTypes() => _fileTypes.ReplaceOptions(ScriptBrowserCatalog.CreateTypeFilterOptions(
        _catalog?.Levels.Count ?? 0, _files.OfType<ScriptTableRow>().Select(row => row.Table.Kind)).Concat(
        [
            new BrowserTypeFilterOption("Gen4Definitions", "Scripts.FilterDefinitions",
                _files.OfType<Gen4TextFileRow>().Count(row => row.Source.Definition is not null)),
            new BrowserTypeFilterOption("Gen4Scripts", "Scripts.FilterGen4Scripts",
                _files.OfType<Gen4TextFileRow>().Count(row => row.Source.Script is not null))
        ]));

    /// <summary>Limits file visibility through shared type decisions, independently of exports and preview focus.</summary>
    /// <param name="row">The original catalog row.</param><returns>Whether its category is enabled.</returns>
    private bool FileKindVisible(ListRow row) => row switch
    {
        ScriptFileRow => _fileTypes.IsSelected("Levels"),
        ScriptTableRow { Table.Kind: ScriptTableKind.Dialogue } => _fileTypes.IsSelected(nameof(ScriptTableKind.Dialogue)),
        ScriptTableRow => _fileTypes.IsSelected(nameof(ScriptTableKind.Script)),
        Gen4TextFileRow { Source.Definition: not null } => _fileTypes.IsSelected("Gen4Definitions"),
        Gen4TextFileRow => _fileTypes.IsSelected("Gen4Scripts"),
        _ => true
    };

    /// <summary>Applies shared file search while retaining the selected parsed file and active details.</summary>
    private void ApplyFileFilter()
    {
        if (!_constructed || _disposed) return;
        UpdateFileProjection(() => _fileFilter.SetFilter(FileSearchToolbar.Query, FileKindVisible));
    }

    /// <summary>Suppresses native reset callbacks and restores the original visible file row without reparsing or playback changes.</summary>
    /// <param name="update">A synchronous mutation of the existing shared projection.</param>
    private void UpdateFileProjection(Action update)
    {
        _updatingFileProjection = true;
        try
        {
            update();
            FileList.SelectedItem = _selectedFile is not null && _fileFilter.VisibleItems.Contains(_selectedFile)
                ? _selectedFile : null;
        }
        finally { _updatingFileProjection = false; }
        FileFooter.Visibility = _files.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        UiText.Bind(FileCount, TextBlock.TextProperty, "Scripts.FilesShown", _fileFilter.VisibleItems.Count, _files.Count);
    }

    /// <summary>Names what the middle table lists, in its search field and in the count under it.</summary>
    /// <param name="noun">Object, Line or Row.</param>
    private void SetItemsNoun(string noun)
    {
        _itemsNoun = noun;
        FilterBox.SetSearchCaption(catalog => catalog.GetString("Scripts.Search." + noun));
        RefreshItemCount();
    }

    /// <summary>Counts the table's shown rows under it.</summary>
    private void RefreshItemCount()
    {
        var count = _itemTable.Count;
        ItemFooter.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        UiText.Bind(ItemCount, TextBlock.TextProperty, "Scripts.Count." + _itemsNoun + (count == 1 ? ".One" : ".Many"), count);
    }

    /// <summary>Refreshes file visibility after shared search input.</summary>
    /// <param name="sender">The retained toolbar.</param><param name="args">The query notification.</param>
    private void FileSearch_Changed(object? sender, EventArgs args) => ApplyFileFilter();

    /// <summary>Refreshes file visibility after shared category decisions or counts change.</summary>
    /// <param name="sender">The retained category-selection owner.</param><param name="args">Its committed state notification.</param>
    private void FileTypes_Changed(object? sender, EventArgs args) => ApplyFileFilter();

    /// <summary>Follows deliberate file selection while projection resets preserve the logical preview identity.</summary>
    /// <param name="sender">The retained file list.</param><param name="e">The native selection change.</param>
    private void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_constructed || _disposed || _updatingFileProjection || _fileFilter.IsUpdating) return;
        _selectedFile = FileList.SelectedItem as ListRow;
        try
        {
            UpdateScriptContentsSelection();
            switch (_selectedFile)
            {
                case ScriptFileRow file:
                    ShowLevel(file.Entry);
                    break;
                case ScriptTableRow table:
                    ShowTable(table);
                    break;
                case Gen4TextFileRow text:
                    ShowGen4Text(text);
                    break;
                default:
                    _currentLevel = null;
                    _currentTable = null;
                    _currentText = null;
                    _objectRows = [];
                    _lineRows = [];
                    ReplaceItemSource(Array.Empty<ListRow>());
                    ResetDetails();
                    BackButton.IsEnabled = false;
                    RefreshScriptExportAvailability();
                    return;
            }

            RefreshScriptExportAvailability();
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(ScriptsTab), ex);
        }
    }

    /// <summary>Builds original entity rows and publishes them through the retained shared table before showing the new file summary.</summary>
    /// <param name="entry">The selected parsed level, retained for indexed reference navigation.</param>
    private void ShowLevel(GamScriptLevel entry)
    {
        _currentText = null;
        _currentLevel = entry;
        _currentTable = null;
        _lineRows = [];
        UiText.Bind(ItemsTitle, TextBlock.TextProperty, "Scripts.Objects");
        SetItemsNoun("Object");
        SetItemTableKind(ScriptItemTableKind.Entity);
        BackButton.IsEnabled = _referenceNavigation.CanGoBack;

        var table = GamClassTable.ForFile(entry.Path);
        _objectRows = new List<ScriptObjectRow>(entry.Level.Objects.Count);
        for (var i = 0; i < entry.Level.Objects.Count; i++)
        {
            var entity = entry.Level.Objects[i];
            _objectRows.Add(new ScriptObjectRow
            {
                Index = i,
                Entity = entity,
                Columns = ScriptItemTableProjection.ForEntity(i, entity, table.Find(entity.ClassCode)?.Class),
                DisplayName = entity.Tag,
                Summary = $"#{i} · {entity.ClassCode} · {table.Find(entity.ClassCode)?.Class ?? "unregistered"}"
            });
        }

        ReplaceItemSource(_objectRows);
        ShowLevelDetails(entry);
    }

    /// <summary>Builds original table rows without adding metadata to their searchable display text.</summary>
    /// <param name="row">The selected parsed table; entity navigation history remains retained but unavailable here.</param>
    private void ShowTable(ScriptTableRow row)
    {
        _currentText = null;
        _currentLevel = null;
        _currentTable = row;
        _objectRows = [];
        UiText.Bind(ItemsTitle, TextBlock.TextProperty, "Scripts.Lines");
        SetItemsNoun("Line");
        SetItemTableKind(ScriptItemTableKind.TableLine);

        // Back retraces entity chains; pressing it while reading a table would silently discard
        // the table for a .gam level. The stack survives — returning to a level re-enables it.
        BackButton.IsEnabled = false;

        _lineRows = new List<ScriptLineRow>(row.Table.Lines.Count);
        foreach (var line in row.Table.Lines)
        {
            _lineRows.Add(new ScriptLineRow
            {
                Line = line,
                Columns = ScriptItemTableProjection.ForLine(line),
                DisplayName = line.Text.Length == 0 ? "(empty)" : line.Text,
                Summary = $"line {line.Index}"
            });
        }

        ReplaceItemSource(_lineRows);
        ShowTableDetails(row);
    }

    /// <summary>Shows authored definition entries or parsed nonblank script rows without collapsing duplicate values.</summary>
    /// <param name="row">The exact parsed file occurrence retained by the current catalog.</param>
    private void ShowGen4Text(Gen4TextFileRow row)
    {
        _currentText = row;
        _currentLevel = null;
        _currentTable = null;
        _objectRows = [];
        _lineRows = [];
        BackButton.IsEnabled = false;
        UiText.Bind(ItemsTitle, TextBlock.TextProperty,
            row.Source.Definition is not null ? "Scripts.Gen4.AuthoredRows" : "Scripts.Gen4.ParsedRows");
        SetItemsNoun("Row");
        SetItemTableKind(row.Source.Definition is not null ? ScriptItemTableKind.Definition : ScriptItemTableKind.Script);
        var rows = new List<Gen4TextItemRow>();
        if (row.Source.Definition is { } definition)
        {
            for (var index = 0; index < definition.Entries.Count; index++)
            {
                var property = definition.Entries[index];
                rows.Add(new Gen4TextItemRow
                {
                    Source = row.Source,
                    Index = index,
                    DisplayName = property.Key,
                    Summary = property.Value,
                    Columns = ScriptItemTableProjection.ForDefinition(index, property.Key, property.Value, definition.Resolved[property.Key])
                });
            }
        }
        else if (row.Source.Script is { } script)
        {
            for (var index = 0; index < script.Lines.Count; index++)
                rows.Add(new Gen4TextItemRow
                {
                    Source = row.Source,
                    Index = index,
                    DisplayName = script.Lines[index].Raw,
                    Summary = string.Empty,
                    Columns = ScriptItemTableProjection.ForScript(index, script.Lines[index])
                });
        }
        ReplaceItemSource(rows);
        ShowGen4FileDetails(row);
    }

    /// <summary>Selects a listed file by name, and optionally one of its rows, as clicks on them do.</summary>
    /// <param name="name">The file's name as the Files list shows it.</param>
    /// <param name="item">The position of a row in the middle table, or null for none.</param>
    /// <returns>Whether the file, and the row when one is asked for, are shown.</returns>
    internal bool SelectFile(string name, int? item)
    {
        var row = _fileFilter.VisibleItems.FirstOrDefault(file => file.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return false;
        }

        if (!ReferenceEquals(FileList.SelectedItem, row))
        {
            FileList.SelectedItem = row;
        }

        return item is not { } index || _itemTable.SelectAt(index);
    }

    /// <summary>Localizes realized Gen4 file captions while preserving older row metadata and original relative paths.</summary>
    /// <param name="sender">The shared row being realized or recycled.</param>
    /// <param name="args">The original parsed file row, or null after container retirement.</param>
    private void FileSummary_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (!_disposed && args.NewValue is Gen4TextFileRow text)
            UiText.Bind(sender, BrowserRowView.SummaryProperty,
                text.Source.Definition is not null ? "Scripts.Gen4.DefinitionSummary" : "Scripts.Gen4.ScriptSummary",
                text.Source.Definition?.Entries.Count ?? text.Source.Script!.Lines.Count, text.RelativePath);
        else
            UiText.SetValue(sender, BrowserRowView.SummaryProperty, (args.NewValue as ListRow)?.Summary ?? string.Empty);
    }

    /// <summary>Applies the literal query to the existing item source without rebuilding script or dialogue rows.</summary>
    /// <param name="sender">The shared item-search toolbar.</param><param name="e">Its query-change notification.</param>
    private void Filter_SearchChanged(object? sender, EventArgs e)
    {
        if (_constructed && !_disposed)
        {
            ApplyFilter();
        }
    }

    /// <summary>Changes item visibility without retiring the focused entity, dialogue line or active native player.</summary>
    private void ApplyFilter() => UpdateItemProjection(ApplyItemTableFilter);

    /// <summary>Supplies the existing game-specific fields to the native table's literal search predicate.</summary>
    /// <param name="row">The original entity or displayed line row.</param>
    /// <returns>Lazy fields in their original short-circuit order, without line index or summary metadata.</returns>
    private static IEnumerable<string> ItemSearchFields(ListRow row) => row switch
    {
        ScriptObjectRow entity => ScriptSearchFields.ForObject(entity.Entity, row.DisplayName, row.Summary),
        Gen4TextItemRow { Source.Definition: not null } => [row.DisplayName, row.Summary],
        _ => ScriptSearchFields.ForLine(row.DisplayName)
    };

    /// <summary>Replaces borrowed rows after synchronously admitting the visible query, including a pending text-change notification.</summary>
    /// <param name="rows">The new file's original rows, or an empty sequence during source replacement.</param>
    /// <remarks>The caller publishes its new file details explicitly after replacement.</remarks>
    private void ReplaceItemSource(IEnumerable<ListRow> rows) =>
        UpdateItemProjection(() =>
        {
            _selectedItem = null;
            ApplyItemTableFilter();
            _itemTable.SetRows(rows.Cast<ScriptItemRow>().ToList());
        });

    /// <summary>Suppresses transient native selection callbacks while the shared projection resets and the original eligible row is restored.</summary>
    /// <param name="update">A synchronous shared row-source or filter mutation, or an empty action to restore selection after publication.</param>
    /// <remarks>Restoration compares original row objects, so equal labels from another source never inherit details or playback.</remarks>
    private void UpdateItemProjection(Action update)
    {
        var wasUpdating = _updatingItemProjection;
        _updatingItemProjection = true;
        try
        {
            update();
            // Shared's table keeps a selected row the search hides, so the page only hands over its own choice.
            var retained = _selectedItem as ScriptItemRow;
            if (!ReferenceEquals(_itemTable.SelectedItem, retained)) _itemTable.SelectedItem = retained;
        }
        finally { _updatingItemProjection = wasUpdating; }
    }

    /// <summary>Updates details for deliberate selection changes after any shared projection and selection restoration settle.</summary>
    /// <param name="sender">The retained object/line list.</param><param name="e">Its native selection notification.</param>
    private void ItemTable_SelectionChanged(object? sender, EventArgs e)
    {
        if (_disposed || _updatingItemProjection) return;
        ListRow? selected = _itemTable.SelectedItem;
        if (ReferenceEquals(_selectedItem, selected)) return;
        _selectedItem = selected;
        try
        {
            switch (_selectedItem)
            {
                case ScriptObjectRow entity:
                    ShowObjectDetails(entity);
                    break;
                case ScriptLineRow line:
                    ShowLineDetails(line);
                    break;
                case Gen4TextItemRow text:
                    ShowGen4ItemDetails(text);
                    break;
                default:
                    // A deliberate deselection retires the previous entity or dialogue detail.
                    ShowCurrentFileDetails();
                    return;
            }
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(ScriptsTab), ex);
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        GoBack();
    }

    // The page's Back button and the title bar's both come here.
    private void GoBack()
    {
        try
        {
            if (_disposed || _dialogueRowsSnapshot is not { } snapshot ||
                _folder?.IsCurrent(snapshot) != true || snapshot.CancellationToken.IsCancellationRequested ||
                !_referenceNavigation.TryBack(out var level, out var index) || level is null) return;
            BackButton.IsEnabled = _referenceNavigation.CanGoBack;
            JumpTo(level, index);
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(ScriptsTab), ex);
        }
    }

    /// <summary>
    ///     Moves an already admitted reference or Back destination into view, switching files when needed.
    /// </summary>
    /// <param name="level">The original catalog level to navigate to.</param>
    /// <param name="index">The original entity-array index, or a negative value for the file summary.</param>
    private void JumpTo(GamScriptLevel level, int index)
    {
        var row = _files.OfType<ScriptFileRow>()
            .FirstOrDefault(file => ReferenceEquals(file.Entry, level));
        if (row is null) return;
        var crossing = !ReferenceEquals(_currentLevel, level);

        // Reference navigation reveals its file even when the target remains in the current level.
        // Restoring the same logical row through the filter guard keeps its existing object identities.
        if (!_fileFilter.VisibleItems.Contains(row))
        {
            FileSearchToolbar.Query = string.Empty;
            _fileTypes.SetSelected("Levels", true);
            ApplyFileFilter();
        }
        if (crossing) FileList.SelectedItem = row;
        FileList.ScrollIntoView(row);

        if (index < 0 || index >= _objectRows.Count)
        {
            UpdateItemProjection(() => _selectedItem = null);
            ShowCurrentFileDetails();
            return;
        }

        var target = _objectRows[index];
        if (!_itemTable.Shows(target))
        {
            // Explicit navigation reveals the target before selecting it.
            FilterBox.Query = "";
            ApplyFilter();
        }

        _itemTable.Select(target);
    }

    /// <summary>Switches retained details, original contents and exports, stopping dialogue when its presentation is hidden.</summary>
    /// <param name="sender">The existing inspector selector.</param>
    /// <param name="args">The native selected-panel notification.</param>
    private void PanelSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_constructed)
        {
            return;
        }

        var showingDetails = ReferenceEquals(sender.SelectedItem, DetailsPanelItem);
        // The adapter shows the object record or the shared details view, whichever holds the selection.
        _objectRecord.SetDetailsPanelSelected(showingDetails);
        ContentsPane.Visibility = ReferenceEquals(sender.SelectedItem, ContentsPanelItem) ? Visibility.Visible : Visibility.Collapsed;
        ExportPane.Visibility = ReferenceEquals(sender.SelectedItem, ExportPanelItem) ? Visibility.Visible : Visibility.Collapsed;
        UpdateDetailsPresentation();
        UpdateScriptContentsPresentation();
    }

    /// <summary>Retires dialogue hidden by the shared inspector without replacing its retained details.</summary>
    /// <param name="sender">The shared inspector whose collapse state just changed.</param>
    /// <param name="args">The completed native collapse transition.</param>
    private void OnDetailsPanelCollapsedChanged(object? sender, EventArgs args)
    {
        if (!_disposed) UpdateDetailsPresentation();
    }

    /// <summary>Retires hidden dialogue and prepares the retained selected line paused when its actual details become visible again.</summary>
    private void UpdateDetailsPresentation()
    {
        if (_disposed) return;
        var active = _detailsActivity.IsActive;
        DetailsPane.SetPresentationActive(active);
        if (_detailsPresentationActive == active) return;
        _detailsPresentationActive = active;
        if (!active) ResetDialogueAudio();
        else if (_selectedItem is ScriptLineRow line) TrackDialogue(ShowDialogueAudioAsync(line));
    }
}
