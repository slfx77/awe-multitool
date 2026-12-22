using AweMultitool.Core.Presentation.Scripts;
using Slfx77.Multitool.Core.Tables;
using Slfx77.Multitool.WinUI.Localization;
using Slfx77.Multitool.WinUI.Tables;

namespace AweMultitool;

/// <summary>
///     The Records page's middle table (a level's objects, a table's lines, a script's rows) in Shared's table, as
///     every tool draws a list.
/// </summary>
/// <remarks>
///     Each file's rows get their own binding, whose headings name what that file holds; the sort the user chose
///     carries over. The row the page shows in Details stays selected while the search hides it. Rows are borrowed.
///     Use on the window's UI thread.
/// </remarks>
internal sealed class ScriptItemTable : IDisposable
{
    private static readonly TableOptions Options = new() { Selection = TableSelection.One };

    private readonly ItemTable _view;
    private LocalizationController? _localization;
    private ItemTableBinding<ScriptItemRow>? _binding;
    private ScriptItemTableKind _kind = ScriptItemTableKind.TableLine;
    private IReadOnlyList<ScriptItemRow> _rows = [];
    private Predicate<ScriptItemRow>? _filter;
    private bool _disposed;

    /// <summary>Takes the page's table.</summary>
    /// <param name="view">The table in the page's markup.</param>
    internal ScriptItemTable(ItemTable view)
    {
        _view = view;
    }

    /// <summary>The selected row, kept while the search hides it; setting it tells nobody.</summary>
    internal ScriptItemRow? SelectedItem
    {
        get => _binding?.SelectedItem;
        set
        {
            if (_binding is { } binding && (value is null || binding.Projection.IsKnown(value)))
            {
                binding.SelectedItem = value;
            }
        }
    }

    /// <summary>How many rows the search leaves.</summary>
    internal int Count => _binding?.Projection.Count ?? 0;

    /// <summary>Raised after the user chose another row, or after <see cref="Select" />.</summary>
    internal event EventHandler? SelectionChanged;

    /// <summary>Raised after the search, a sort or another file changed the rows shown.</summary>
    internal event EventHandler? RowsShownChanged;

    /// <summary>Gives the table the window's display language; the headings show from here on.</summary>
    /// <param name="localization">The window's localization.</param>
    internal void Initialize(LocalizationController localization)
    {
        _localization = localization;
        Rebind();
    }

    /// <summary>Names the columns for what the next file holds.</summary>
    /// <param name="kind">Objects, definitions, script rows or table lines.</param>
    internal void SetKind(ScriptItemTableKind kind)
    {
        if (kind != _kind)
        {
            _kind = kind;
            Rebind();
        }
    }

    /// <summary>Lists another file's rows, none selected.</summary>
    /// <param name="rows">The file's rows in source order.</param>
    internal void SetRows(IReadOnlyList<ScriptItemRow> rows)
    {
        _rows = rows;
        Rebind();
    }

    /// <summary>Keeps the rows the page's search admits, or all of them.</summary>
    /// <param name="filter">The search, or null for every row.</param>
    internal void SetFilter(Predicate<ScriptItemRow>? filter)
    {
        _filter = filter;
        _binding?.Projection.SetPredicate(filter);
    }

    /// <summary>Whether the search leaves the row in the table.</summary>
    /// <param name="row">A row of the current file.</param>
    internal bool Shows(ScriptItemRow row) => _binding is { } binding && binding.Projection.IndexOfItem(row) >= 0;

    /// <summary>Selects the row at a position in the table as shown, as a click on it does.</summary>
    /// <param name="index">The row's position from the top.</param>
    /// <returns>Whether the table has that row.</returns>
    internal bool SelectAt(int index)
    {
        if (_binding is not { } binding || index < 0 || index >= binding.Projection.Count)
        {
            return false;
        }

        Select(binding.Projection.RowAt(index).Item);
        return true;
    }

    /// <summary>Selects a row and scrolls to it, as a click on it does.</summary>
    /// <param name="row">A row of the current file.</param>
    internal void Select(ScriptItemRow row)
    {
        if (_binding is not { } binding || !binding.Projection.IsKnown(row))
        {
            return;
        }

        binding.SelectedItem = row;
        binding.ShowSelected();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Releases the table; the rows stay with the page.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Release();
        _rows = [];
        SelectionChanged = null;
        RowsShownChanged = null;
    }

    private void Rebind()
    {
        if (_disposed || _localization is not { } localization)
        {
            return;
        }

        var sort = _binding?.Sort ?? TableSort.None;
        Release();
        var binding = _view.Bind(Columns(localization), new Rows(_rows), Options, localization);
        _binding = binding;
        binding.SelectionChanged += OnRowSelected;
        binding.Projection.ProjectionChanged += OnProjectionChanged;
        binding.Projection.SetPredicate(_filter);
        if (sort.ColumnId is not null)
        {
            binding.SetSort(sort);
        }

        RowsShownChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Release()
    {
        if (_binding is { } binding)
        {
            binding.SelectionChanged -= OnRowSelected;
            binding.Projection.ProjectionChanged -= OnProjectionChanged;
            _binding = null;
            _view.Unbind();
        }
    }

    // The four columns keep their places; their headings say what the file's rows are.
    private TableColumn<ScriptItemRow>[] Columns(LocalizationController localization)
    {
        var (index, name, value, detail) = _kind switch
        {
            ScriptItemTableKind.Entity => ("EntityIndex", "Tag", "ClassCode", "EngineClass"),
            ScriptItemTableKind.Definition => ("EntryIndex", "Key", "Value", "ResolvedValue"),
            ScriptItemTableKind.Script => ("ParsedIndex", "Text", "Verb", "RowKind"),
            _ => ("LineIndex", "Text", "Bytes", "Fields")
        };
        return
        [
            new TableColumn<ScriptItemRow>("index", "Scripts.Table." + index, TableColumnKind.Number, static row => row.Columns.SourceIndex)
            {
                Width = 116, MinWidth = 112, AlignStart = true, Text = static row => row.SourceIndexText
            },
            new TableColumn<ScriptItemRow>("name", "Scripts.Table." + name, TableColumnKind.Text, static row => row.Columns.Name)
            {
                Width = 2, Star = true, MinWidth = 100
            },
            new TableColumn<ScriptItemRow>("value", "Scripts.Table." + value, TableColumnKind.Text, static row => row.ValueSortKey)
            {
                Width = 1, Star = true, MinWidth = 100, Text = static row => row.Columns.Value
            },
            new TableColumn<ScriptItemRow>("detail", "Scripts.Table." + detail, TableColumnKind.Text, static row => row.DetailSortKey)
            {
                Width = 1, Star = true, MinWidth = 128, Text = row => Detail(row, localization)
            }
        ];
    }

    // A classification reads in the display language; a detail the game wrote stays as written.
    private static string Detail(ScriptItemRow row, LocalizationController localization)
    {
        var key = row switch
        {
            { Columns.Kind: ScriptItemTableKind.Entity, Columns.Detail.Length: 0 } => "Scripts.Table.Unregistered",
            { Columns.Kind: ScriptItemTableKind.Script } => row.Columns.Detail switch
            {
                "label" => "Scripts.Table.Label",
                "command" => "Scripts.Table.NonLabel",
                _ => "Scripts.Table.PlainText"
            },
            _ => null
        };
        return key is null ? row.Columns.Detail : localization.Language.GetString(key);
    }

    private void OnRowSelected(object? sender, ScriptItemRow? row)
    {
        if (!_disposed)
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnProjectionChanged(object? sender, EventArgs args)
    {
        if (!_disposed)
        {
            RowsShownChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>One file's rows as the table's flat rows.</summary>
    private sealed class Rows(IReadOnlyList<ScriptItemRow> rows) : ITableRows<ScriptItemRow>
    {
        public IReadOnlyList<ScriptItemRow> Roots { get; } = rows;

        public event EventHandler? RowsChanged { add { } remove { } }

        public bool CanExpand(ScriptItemRow row) => false;

        public ValueTask<IReadOnlyList<ScriptItemRow>> ChildrenAsync(ScriptItemRow row, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<ScriptItemRow>>([]);

        public bool CanCheck(ScriptItemRow row) => false;

        public string? CheckBlockedReason(ScriptItemRow row) => null;

        public TableStatus? Status(ScriptItemRow row) => null;
    }
}
