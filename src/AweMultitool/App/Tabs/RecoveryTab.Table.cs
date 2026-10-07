using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.WinUI.Tables;

namespace AweMultitool;

/// <summary>Connects retained recovery occurrences to one shared native table without changing scan or export ownership.</summary>
public sealed partial class RecoveryTab
{
    /// <summary>The gallery's retained native selection owner, shared by List and Thumbnail layouts.</summary>
    private GridView ResultList => RecoveryGallery.ItemsView;

    /// <summary>Assigns the retained header and list before enabling shared sorting, column resizing and cell copying.</summary>
    private void InitializeResultTable()
    {
        RecoveryGallery.ViewMode = BrowserViewMode.List;
        AutomationProperties.SetAutomationId(ResultList, "Recovery.Results");
        ResultList.SelectionChanged += ResultList_SelectionChanged;
        RecoveryGallery.ViewModeChanged += OnResultViewModeChanged;
        FileTableBehavior.SetHeader(ResultTableHost, ResultTableHeader);
        FileTableBehavior.SetItemsView(ResultTableHost, ResultList);
        FileTableBehavior.SetIsEnabled(ResultTableHost, true);
        FileTableBehavior.SetProjectionChangedHandler(ResultTableHost, RestoreResultSelection);
        FileTableBehavior.SetSource(ResultTableHost, Array.Empty<RecoveryAssetRow>());
    }

    /// <summary>Retains horizontal table access while letting thumbnail tiles wrap to the current browser width.</summary>
    /// <param name="sender">The retained shared gallery.</param><param name="e">The completed mode change.</param>
    private void OnResultViewModeChanged(object? sender, EventArgs e)
    {
        var list = RecoveryGallery.ViewMode == BrowserViewMode.List;
        ResultTableHost.MinWidth = list ? 1000 : 0;
        ResultHorizontalScroll.HorizontalScrollMode = list ? ScrollMode.Enabled : ScrollMode.Disabled;
        ResultHorizontalScroll.HorizontalScrollBarVisibility = list ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        if (!list) ResultHorizontalScroll.ChangeView(0, null, null, disableAnimation: true);
        RestoreResultSelection();
    }

    /// <summary>Replaces a scan's display rows while preserving their original order for Export All.</summary>
    /// <param name="rows">The complete original result sequence, including failed sources and hidden candidates.</param>
    /// <remarks>New scans retire logical selection before publication; sorting never mutates this source list.</remarks>
    private void ReplaceResultRows(List<RecoveryAssetRow> rows)
    {
        UpdateResultProjection(() =>
        {
            _rows = rows;
            _selected = null;
            ApplyResultTableFilter();
            FileTableBehavior.SetSource(ResultTableHost, rows);
        });
    }

    /// <summary>Applies the existing literal query to invariant scan metadata through the table's single projection.</summary>
    /// <remarks>Whitespace-only queries reveal every row; other queries remain untrimmed and case-insensitive.</remarks>
    private void ApplyResultTableFilter()
    {
        var query = SearchToolbar.Query;
        FileTableBehavior.SetRowFilter(ResultTableHost, string.IsNullOrWhiteSpace(query) ? null :
            candidate => candidate is RecoveryAssetRow row && row.SearchFields.Any(
                field => field?.Contains(query, StringComparison.OrdinalIgnoreCase) == true));
    }

    /// <summary>Suppresses transient native selection changes while source or visibility updates publish.</summary>
    /// <param name="update">The shared source/filter mutation, or an empty action after projection publication.</param>
    private void UpdateResultProjection(Action update)
    {
        var wasProjecting = _projecting;
        _projecting = true;
        try
        {
            update();
            var retained = _selected is not null && ResultList.Items.Contains(_selected) ? _selected : null;
            if (!ReferenceEquals(ResultList.SelectedItem, retained)) ResultList.SelectedItem = retained;
        }
        finally { _projecting = wasProjecting; }
    }

    /// <summary>Restores the exact logical candidate after sorting, filtering or localized cell updates.</summary>
    /// <remarks>Hidden rows keep their existing details and selected-export target until a deliberate new selection.</remarks>
    private void RestoreResultSelection()
    {
        if (_disposed) return;
        UpdateResultProjection(static () => { });
    }

    /// <summary>Releases shared projection subscriptions while the scan owner retains responsibility for source handles.</summary>
    private void RetireResultTable()
    {
        ResultList.SelectionChanged -= ResultList_SelectionChanged;
        RecoveryGallery.ViewModeChanged -= OnResultViewModeChanged;
        FileTableBehavior.SetProjectionChangedHandler(ResultTableHost, null);
        FileTableBehavior.SetIsEnabled(ResultTableHost, false);
    }
}
