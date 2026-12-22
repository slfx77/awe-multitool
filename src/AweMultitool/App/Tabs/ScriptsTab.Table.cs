using AweMultitool.Core.Presentation.Scripts;

namespace AweMultitool;

/// <summary>Connects the page to its middle table, which Shared's table draws.</summary>
public sealed partial class ScriptsTab
{
    /// <summary>Wraps the markup's table once, before the window gives the page its display language.</summary>
    /// <returns>The table's owner.</returns>
    private ScriptItemTable CreateItemTable()
    {
        var table = new ScriptItemTable(ItemRows);
        table.SelectionChanged += ItemTable_SelectionChanged;
        table.RowsShownChanged += ItemTable_RowsShownChanged;
        return table;
    }

    /// <summary>Counts the rows again after the search, a sort or another file changed them.</summary>
    /// <param name="sender">The table's owner.</param>
    /// <param name="args">Nothing.</param>
    private void ItemTable_RowsShownChanged(object? sender, EventArgs args)
    {
        if (!_disposed)
        {
            RefreshItemCount();
        }
    }

    /// <summary>Passes the existing literal, case-insensitive search policy to the table.</summary>
    /// <remarks>Whitespace-only queries reveal every row. Nonblank queries remain untrimmed, and source-specific
    /// search fields retain their existing meaning rather than acquiring index or metadata search implicitly.</remarks>
    private void ApplyItemTableFilter()
    {
        var query = FilterBox.Query;
        _itemTable.SetFilter(string.IsNullOrWhiteSpace(query) ? null :
            row => ItemSearchFields(row).Any(field => field.Contains(query, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Releases the table during the existing pane teardown.</summary>
    private void RetireItemTable() => _itemTable.Dispose();

    /// <summary>Names the table's columns for the parsed source.</summary>
    /// <param name="kind">The source schema represented by the next complete row source.</param>
    private void SetItemTableKind(ScriptItemTableKind kind) => _itemTable.SetKind(kind);
}
