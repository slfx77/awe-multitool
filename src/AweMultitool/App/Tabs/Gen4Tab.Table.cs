using AweMultitool.Core.Browsing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.WinUI.Tables;

namespace AweMultitool;

/// <summary>Composes the retained generation-four catalog with Shared's native sorting, sizing and visibility projection.</summary>
public sealed partial class Gen4Tab
{
    /// <summary>Assigns the retained controls and one projection callback before publishing the first source.</summary>
    private void InitializeGridTable()
    {
        FileTableBehavior.SetHeader(GridTableHost, GridTableHeader);
        FileTableBehavior.SetItemsView(GridTableHost, FileList);
        FileTableBehavior.SetIsEnabled(GridTableHost, true);
        FileTableBehavior.SetProjectionChangedHandler(GridTableHost, RestoreGridTableSelection);
        FileTableBehavior.SetSource(GridTableHost, Array.Empty<Gen4LevelEntry>());
        BindGridHeader(GridNameHeader, "Catalog.Table.Name");
        BindGridHeader(GridKindHeader, "Catalog.Table.Kind");
        BindGridHeader(GridPathHeader, "Catalog.Table.Path");
    }

    /// <summary>Publishes original row references while leaving the complete export catalog and its order unchanged.</summary>
    /// <param name="entries">The current source's original catalog, including currently hidden levels.</param>
    private void ReplaceGridSource(IReadOnlyList<Gen4LevelEntry> entries)
    {
        var updating = _updatingGridProjection;
        _updatingGridProjection = true;
        try
        {
            ApplyGridTableFilter();
            FileTableBehavior.SetSource(GridTableHost, entries.ToList());
            SynchronizeGridSelection();
        }
        finally { _updatingGridProjection = updating; }
    }

    /// <summary>Restores a visible exact row after sorting or filtering without changing its map, details or export eligibility.</summary>
    private void RestoreGridTableSelection()
    {
        if (!_disposed) SynchronizeGridSelection();
    }

    /// <summary>Preserves literal ordinal case-insensitive search, whitespace-only match-all and the existing category decisions.</summary>
    private void ApplyGridTableFilter()
    {
        var query = SearchToolbar.Query;
        var matchAll = string.IsNullOrWhiteSpace(query);
        FileTableBehavior.SetRowFilter(GridTableHost, candidate => candidate is Gen4LevelEntry entry &&
            GridKindVisible(entry) && (matchAll || GridSearchFields(entry).Any(
                field => field?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)));
    }

    /// <summary>Releases borrowed rows and the projection callback during the pane's existing shutdown.</summary>
    private void RetireGridTable()
    {
        FileTableBehavior.SetProjectionChangedHandler(GridTableHost, null);
        FileTableBehavior.SetIsEnabled(GridTableHost, false);
    }

    /// <summary>Binds a sortable caption and its accessible name to the retained localization context.</summary>
    /// <param name="header">The retained header button.</param>
    /// <param name="key">The common application catalog key.</param>
    private static void BindGridHeader(Button header, string key)
    {
        UiText.Bind(header, ContentControl.ContentProperty, key);
        UiText.Bind(header, AutomationProperties.NameProperty, key);
    }

    /// <summary>Retains complete localized row metadata in the tooltip even when the narrow name column is truncated.</summary>
    /// <remarks>Popup content uses the explicit window context because it has no visual-tree localization owner.</remarks>
    /// <param name="sender">The realized or recycled metadata text.</param>
    /// <param name="args">The exact source row, or null while its tooltip retires.</param>
    private void GridMetadata_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (_disposed || args.NewValue is not Gen4LevelEntry entry)
        {
            UiText.SetValue(sender, TextBlock.TextProperty, string.Empty);
            return;
        }
        Workflow.Window.Localization.Bind(sender, TextBlock.TextProperty, entry.HasWalkGrid ? "Gen4.BrowserMarked" : "Gen4.BrowserEmpty",
            entry.ObjectCount, entry.PropertyCount);
    }

    /// <summary>Localizes the grid category in realized or recycled cells without changing its invariant sort key.</summary>
    /// <param name="sender">The native category cell.</param>
    /// <param name="args">The new original catalog row, or null while its container retires.</param>
    private void GridKind_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (_disposed || args.NewValue is not Gen4LevelEntry entry)
        {
            UiText.SetValue(sender, TextBlock.TextProperty, string.Empty);
            UiText.SetValue(sender, AutomationProperties.NameProperty, string.Empty);
            UiText.SetValue(sender, ToolTipService.ToolTipProperty, null);
            return;
        }
        var key = entry.HasWalkGrid ? "Gen4.FilterMarked" : "Gen4.FilterEmpty";
        UiText.Bind(sender, TextBlock.TextProperty, key);
        UiText.Bind(sender, AutomationProperties.NameProperty, key);
        UiText.Bind(sender, ToolTipService.ToolTipProperty, key);
    }
}
