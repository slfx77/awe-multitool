using Slfx77.Multitool.WinUI.Layout;
using System.Collections.ObjectModel;
using System.Security.Cryptography;
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Browsing;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Presentation.Scripts;
using Slfx77.Multitool.WinUI.Operations;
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
    private PanelWidthClamp? _panelClamp;
    private ExportJobPresenter<ScriptExportRequest>? _export;

    /// <summary>The borrowed source and window services assigned before this pane is loaded.</summary>
    /// <exception cref="InvalidOperationException">The pane has not been bound to its owning window.</exception>
    private WindowWorkflowContext Workflow => _workflowContext ??
        throw new InvalidOperationException("The pane has not been bound to its owning workflow.");

    private static readonly string[] TablePatterns = ["*.sb2", "*.sb3", "*.sd2", "*.sbt"];

    /// <summary>Where each followed link came from, so Back can retrace a chain.</summary>
    private readonly Stack<(GamScriptLevel Level, int Index)> _back = new();

    private readonly ObservableCollection<ListRow> _files = [];
    private readonly BrowserFilterController<ListRow> _itemFilter = new(ItemSearchFields);
    private bool _updatingItemProjection;
    private readonly CancellationTokenSource _scriptsLifetime = new();
    private readonly long _detailsVisibilityToken;

    private GamScriptCatalog? _catalog;
    private bool _constructed;
    private GamScriptLevel? _currentLevel;
    private ScriptTableRow? _currentTable;
    private bool _disposed;
    private SharedFolderBinding? _folder;
    private List<ScriptLineRow> _lineRows = [];
    private List<ScriptObjectRow> _objectRows = [];
    private string? _root;

    /// <summary>Creates retained script details and the shared owner for verified dialogue audio.</summary>
    public ScriptsTab()
    {
        InitializeComponent();
        _dialogueMedia = new Slfx77.Multitool.WinUI.Playback.NativeMediaSession(DialoguePlayback);
        _dialogueMedia.Failed += DialogueFailed;
        _detailsVisibilityToken = RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
            DetailsPane.SetPresentationActive(Visibility == Visibility.Visible && DetailsPane.Visibility == Visibility.Visible));
        FileList.ItemsSource = _files;
        ItemList.ItemsSource = _itemFilter.VisibleItems;

        Loaded += OnLoaded;
        _constructed = true;
    }

    /// <summary>Binds the window and shared navigation panels without replacing script, detail or playback controls.</summary>
    /// <param name="context">The borrowed workspace and native window services.</param>
    /// <exception cref="ArgumentNullException">The context is null.</exception>
    /// <exception cref="ObjectDisposedException">The pane is already disposed.</exception>
    /// <exception cref="InvalidOperationException">A different window context was already assigned.</exception>
    internal void BindWorkflow(WindowWorkflowContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ReferenceEquals(_workflowContext, context)) return;
        if (_workflowContext is not null)
            throw new InvalidOperationException("The pane is already bound to another workflow owner.");
        Slfx77.Multitool.WinUI.Localization.Localization.SetContext(this, context.Window.Localization);
        _workflowContext = context;
        _export = new ExportJobPresenter<ScriptExportRequest>(new ScriptExportOperation(),
            ExportProgress, ExportStatus, CancelExportButton, context.Window.Localization);
        FilesPanel.Initialize(FilesColumn, FilesSplitter, context.Window.Localization,
            "Gui.ScriptsTab.Files.Text", "Scripts.FilesPanel");
        ItemsPanel.Initialize(ItemsColumn, ItemsSplitter, context.Window.Localization,
            "Scripts.Items", "Scripts.ItemsPanel");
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

    /// <summary>Starts independent export and dialogue retirement, then preserves failures from both owners.</summary>
    /// <param name="completion">The shutdown marker already published to reentrant callers.</param>
    /// <returns>Completion after accepted writes, source scans, dialogue work and native controls retire.</returns>
    private async Task DisposeWorkflowAsync(TaskCompletionSource completion)
    {
        _disposed = true;
        Task exports;
        Task dialogue;
        try { exports = _export?.DisposeAsync().AsTask() ?? Task.CompletedTask; }
        catch (Exception exception) { exports = Task.FromException(exception); }
        try { dialogue = DisposeDialogueAudioAsync(); }
        catch (Exception exception) { dialogue = Task.FromException(exception); }
        var drain = Task.WhenAll(exports, dialogue);
        await drain.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (drain.Exception is { } failures) completion.TrySetException(failures.InnerExceptions);
        else if (drain.IsCanceled) completion.TrySetCanceled(CancellationToken.None);
        else completion.TrySetResult();
    }

    /// <summary>Initializes the retained details, width clamp and source binding once for a live pane.</summary>
    /// <param name="sender">The mounted Scripts pane.</param>
    /// <param name="e">The initial loaded notification; retired panes do not acquire owners.</param>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_disposed) return;

        try
        {
            PanelSelector.SelectedItem = DetailsPanelItem;
            _panelClamp = new PanelWidthClamp(ContentColumnsGrid, FilesColumn, DetailColumn, ItemsColumn);

            _folder = new SharedFolderBinding(
                Workflow, this, nameof(ScriptsTab), path => FolderText.Text = path, LoadAsync);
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
        // Parsed export inputs remain valid independently; only obsolete native presentation is cleared.
        _export?.ClearPresentation();
        using var scan = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _scriptsLifetime.Token);
        var token = scan.Token;
        BeginDialogueSource(cancellationToken);
        status.SetStatusResource("Status.ScriptsTabxaml.1");

        var (catalog, tables) = await Task.Run(() => Scan(root, token), token);
        token.ThrowIfCancellationRequested();
        if (_disposed || _folder?.IsCurrent(lease.Snapshot) != true) return;

        // Assigned together with the rows it describes, after the await: a second folder pick
        // during the scan must not leave _root naming a folder the listed rows did not come from —
        // the export pane computes paths relative to it.
        _root = root;
        _catalog = catalog;
        _dialogueRowsSnapshot = lease.Snapshot;
        _scriptPresentation = new ScriptsPresentation(catalog,
            tables.Select(table => new ScriptTablePresentationSource(table.Path, table.DisplayName, table.Table)),
            lease.Snapshot, lease.Snapshot.Generation);

        _back.Clear();
        BackButton.IsEnabled = false;
        _files.Clear();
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
                Summary = $"id '{entry.Level.LevelId}' · {entry.Level.Objects.Count} object(s), " +
                          $"{linkCounts.GetValueOrDefault(entry)} link(s)" +
                          (string.IsNullOrEmpty(directory) ? "" : $" · {directory}")
            });
        }

        foreach (var row in tables)
        {
            _files.Add(row);
        }

        ExportSelectedButton.IsEnabled = false;
        ExportAllButton.IsEnabled = _files.Count > 0;

        var failures = catalog.Failures.Count > 0 ? $", {catalog.Failures.Count} unreadable" : "";
        status.SetStatusResource("Status.ScriptsTabxaml.2", catalog.Levels.Count, tables.Count, catalog.Links.Count, failures);
    }

    private static (GamScriptCatalog Catalog, List<ScriptTableRow> Tables) Scan(string root, CancellationToken cancellationToken)
    {
        var catalog = GamScriptCatalog.Load(root, cancellationToken);
        var tables = new List<ScriptTableRow>();

        // IgnoreInaccessible: one permission-denied subdirectory must not empty the whole tab.
        var enumeration = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive
        };

        foreach (var file in TablePatterns
                     .SelectMany(pattern => Directory.GetFiles(root, pattern, enumeration))
                     .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var data = File.ReadAllBytes(file);

                // The save files sharing these extensions declare no lines and then carry bytes
                // anyway, which is how the sniffer turns them away.
                if (!ScriptTableFile.IsScriptTable(data))
                {
                    continue;
                }

                var table = ScriptTableFile.Parse(data, Path.GetFileName(file));
                var directory = Path.GetDirectoryName(Path.GetRelativePath(root, file));
                tables.Add(new ScriptTableRow
                {
                    Path = file,
                    Table = table,
                    Sha256 = Convert.ToHexStringLower(SHA256.HashData(data)),
                    DisplayName = Path.GetFileNameWithoutExtension(file),
                    Summary = $"{table.Lines.Count} line(s)" +
                              (string.IsNullOrEmpty(directory) ? "" : $" · {directory}")
                });
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // A table that will not read is skipped; the rest of the folder still lists.
            }
        }

        return (catalog, tables);
    }

    private void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            switch (FileList.SelectedItem)
            {
                case ScriptFileRow file:
                    ShowLevel(file.Entry);
                    break;
                case ScriptTableRow table:
                    ShowTable(table);
                    break;
                default:
                    // Ctrl+click deselects; a button that stays lit for a selection that no longer
                    // exists would click into a silent no-op.
                    ExportSelectedButton.IsEnabled = false;
                    return;
            }

            ExportSelectedButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(ScriptsTab), ex);
        }
    }

    /// <summary>Builds original entity rows and publishes them through the retained shared filter before showing the new file summary.</summary>
    /// <param name="entry">The selected parsed level, retained for indexed reference navigation.</param>
    private void ShowLevel(GamScriptLevel entry)
    {
        _currentLevel = entry;
        _currentTable = null;
        _lineRows = [];
        UiText.Bind(ItemsTitle, TextBlock.TextProperty, "Scripts.Objects");
        BackButton.IsEnabled = _back.Count > 0;

        var table = GamClassTable.ForFile(entry.Path);
        _objectRows = new List<ScriptObjectRow>(entry.Level.Objects.Count);
        for (var i = 0; i < entry.Level.Objects.Count; i++)
        {
            var entity = entry.Level.Objects[i];
            _objectRows.Add(new ScriptObjectRow
            {
                Index = i,
                Entity = entity,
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
        _currentLevel = null;
        _currentTable = row;
        _objectRows = [];
        UiText.Bind(ItemsTitle, TextBlock.TextProperty, "Scripts.Lines");

        // Back retraces entity chains; pressing it while reading a table would silently discard
        // the table for a .gam level. The stack survives — returning to a level re-enables it.
        BackButton.IsEnabled = false;

        _lineRows = new List<ScriptLineRow>(row.Table.Lines.Count);
        foreach (var line in row.Table.Lines)
        {
            _lineRows.Add(new ScriptLineRow
            {
                Line = line,
                DisplayName = line.Text.Length == 0 ? "(empty)" : line.Text,
                Summary = $"line {line.Index}"
            });
        }

        ReplaceItemSource(_lineRows);
        ShowTableDetails(row);
    }

    /// <summary>Applies the literal query to the existing item source without rebuilding script or dialogue rows.</summary>
    /// <param name="sender">The retained search field.</param><param name="e">Its native text-change notification.</param>
    private void Filter_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_constructed && !_disposed)
        {
            ApplyFilter();
        }
    }

    /// <summary>Retains the selected row and its details/player when eligible; exclusion restores file details and retires dialogue.</summary>
    /// <remarks>Unchanged projections do not reset native selection or reload the current dialogue session.</remarks>
    private void ApplyFilter()
    {
        var selected = ItemList.SelectedItem;
        UpdateItemProjection(() => _itemFilter.SetFilter(FilterBox.Text));
        if (selected is not null && !ReferenceEquals(ItemList.SelectedItem, selected))
            ShowCurrentFileDetails();
    }

    /// <summary>Supplies game-specific fields to the shared literal search implementation.</summary>
    /// <param name="row">The original entity or displayed line row.</param>
    /// <returns>Lazy fields in their original short-circuit order, without line index or summary metadata.</returns>
    private static IEnumerable<string> ItemSearchFields(ListRow row) => row is ScriptObjectRow entity
        ? ScriptSearchFields.ForObject(entity.Entity, row.DisplayName, row.Summary)
        : ScriptSearchFields.ForLine(row.DisplayName);

    /// <summary>Replaces borrowed rows after synchronously admitting the visible query, including a pending text-change notification.</summary>
    /// <param name="rows">The new file's original rows, or an empty sequence during source replacement.</param>
    /// <remarks>The caller publishes its new file details explicitly after replacement.</remarks>
    private void ReplaceItemSource(IEnumerable<ListRow> rows) =>
        UpdateItemProjection(() =>
        {
            if (!string.Equals(_itemFilter.Query, FilterBox.Text, StringComparison.Ordinal))
                _itemFilter.SetFilter(FilterBox.Text);
            _itemFilter.ReplaceItems(rows);
        });

    /// <summary>Suppresses transient native selection callbacks while the shared projection resets and the original eligible row is restored.</summary>
    /// <param name="update">A synchronous shared filter mutation; it must not change the source or navigation owner.</param>
    /// <remarks>Restoration compares original row objects, so equal labels from another source never inherit details or playback.</remarks>
    private void UpdateItemProjection(Action update)
    {
        var selected = ItemList.SelectedItem as ListRow;
        _updatingItemProjection = true;
        try
        {
            update();
            var retained = selected is not null && _itemFilter.VisibleItems.Contains(selected) ? selected : null;
            if (!ReferenceEquals(ItemList.SelectedItem, retained)) ItemList.SelectedItem = retained;
        }
        finally { _updatingItemProjection = false; }
    }

    /// <summary>Updates details for deliberate selection changes after any shared projection and selection restoration settle.</summary>
    /// <param name="sender">The retained object/line list.</param><param name="e">Its native selection notification.</param>
    private void ItemList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_disposed || _updatingItemProjection || _itemFilter.IsUpdating) return;
        try
        {
            switch (ItemList.SelectedItem)
            {
                case ScriptObjectRow entity:
                    ShowObjectDetails(entity);
                    break;
                case ScriptLineRow line:
                    ShowLineDetails(line);
                    break;
                default:
                    // A cleared selection — filtering, a jump landing nowhere — must not leave the
                    // previous entity's wiring on screen with its links still clickable.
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
        try
        {
            if (_back.Count == 0)
            {
                return;
            }

            var (level, index) = _back.Pop();
            BackButton.IsEnabled = _back.Count > 0;
            JumpTo(level, index, push: false);
        }
        catch (Exception ex)
        {
            Workflow.Window.ReportFailure(nameof(ScriptsTab), ex);
        }
    }

    /// <summary>
    ///     Moves the selection to an entity, switching level if the link crosses files. With
    ///     <paramref name="push" />, the place the user left is recorded for Back first.
    /// </summary>
    /// <param name="level">The original catalog level to navigate to.</param>
    /// <param name="index">The original entity-array index, or a negative value for the file summary.</param>
    /// <param name="push">Whether to retain the current entity location in the existing Back stack.</param>
    private void JumpTo(GamScriptLevel level, int index, bool push)
    {
        ScriptFileRow? row = null;
        var crossing = !ReferenceEquals(_currentLevel, level);
        if (crossing)
        {
            row = _files.OfType<ScriptFileRow>()
                .FirstOrDefault(file => ReferenceEquals(file.Entry, level));
            if (row is null)
            {
                // A jump that cannot land must not record a Back entry either.
                return;
            }
        }

        if (push && _currentLevel is not null)
        {
            var from = ItemList.SelectedItem is ScriptObjectRow current ? current.Index : -1;
            _back.Push((_currentLevel, from));
            BackButton.IsEnabled = true;
        }

        if (crossing)
        {
            // Selecting the file row rebuilds the object list synchronously via its handler; the
            // scroll is explicit because assigning SelectedItem alone never moves the viewport.
            FileList.SelectedItem = row;
            FileList.ScrollIntoView(row);
        }

        if (index < 0 || index >= _objectRows.Count)
        {
            ItemList.SelectedItem = null;
            return;
        }

        var target = _objectRows[index];
        if (!_itemFilter.VisibleItems.Contains(target))
        {
            // The target is filtered out; a jump the user cannot see is worse than losing the
            // filter. TextChanged lands on a later dispatcher turn, so the rebuild is called
            // directly — selecting a row the list does not hold silently selects nothing.
            FilterBox.Text = "";
            ApplyFilter();
        }

        ItemList.SelectedItem = target;
        ItemList.ScrollIntoView(target);
    }

    private void PanelSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_constructed)
        {
            return;
        }

        var showingDetails = ReferenceEquals(sender.SelectedItem, DetailsPanelItem);
        DetailsPane.Visibility = showingDetails ? Visibility.Visible : Visibility.Collapsed;
        DetailsPane.SetPresentationActive(showingDetails && Visibility == Visibility.Visible);
        ExportPane.Visibility = showingDetails ? Visibility.Collapsed : Visibility.Visible;
    }
}
