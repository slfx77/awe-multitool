using AweMultitool.Core.Browsing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.WinUI.Tables;

namespace AweMultitool;

/// <summary>Composes scene and chapter metadata with the shared table's projection and native interactions.</summary>
public sealed partial class ScenesTab
{
    /// <summary>Assigns one retained header and list before enabling shared sorting, sizing and cell copying.</summary>
    private void InitializeSceneTable()
    {
        FileTableBehavior.SetHeader(SceneTableHost, SceneTableHeader);
        FileTableBehavior.SetItemsView(SceneTableHost, FileList);
        FileTableBehavior.SetIsEnabled(SceneTableHost, true);
        FileTableBehavior.SetProjectionChangedHandler(SceneTableHost, RestoreSceneTableSelection);
        FileTableBehavior.SetSource(SceneTableHost, Array.Empty<SceneBrowserItem>());
    }

    /// <summary>Restores the same visible occurrence after sorting without restarting its map or chapter presentation.</summary>
    /// <remarks>A hidden logical selection retains its preview, layer choices and selected-export target.</remarks>
    private void RestoreSceneTableSelection()
    {
        if (!_disposed) SynchronizeSceneSelection();
    }

    /// <summary>Preserves the original literal search fields and generation choices in one shared display projection.</summary>
    /// <remarks>Whitespace-only queries reveal all types currently selected; other queries remain untrimmed and
    /// case-insensitive. Source and export order remain in the original complete catalog.</remarks>
    private void ApplySceneTableFilter()
    {
        var query = SearchToolbar.Query;
        FileTableBehavior.SetRowFilter(SceneTableHost, candidate => candidate is SceneBrowserItem item &&
            SceneGenerationVisible(item) && (string.IsNullOrWhiteSpace(query) ||
                SceneBrowserItem.SearchFields(item).Any(field =>
                    field?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)));
    }

    /// <summary>Releases projection callbacks and borrowed rows without changing source or export ownership.</summary>
    private void RetireSceneTable()
    {
        FileTableBehavior.SetProjectionChangedHandler(SceneTableHost, null);
        FileTableBehavior.SetIsEnabled(SceneTableHost, false);
    }

    /// <summary>Localizes the kind cell while retaining invariant generation values for sorting.</summary>
    /// <param name="sender">The realized or recycled kind cell.</param>
    /// <param name="args">The original scene/chapter occurrence, or null when its container is retired.</param>
    private void SceneKind_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (_disposed || args.NewValue is not SceneBrowserItem item)
        {
            UiText.SetValue(sender, TextBlock.TextProperty, string.Empty);
            UiText.SetValue(sender, ToolTipService.ToolTipProperty, string.Empty);
            UiText.SetValue(sender, AutomationProperties.NameProperty, string.Empty);
            return;
        }
        var key = item.Chapter is null ? "Scene.BrowserGeneration" : "Scenes.Table.Chapter";
        var count = item.Chapter?.Chapter.Scenes.Count ?? (int)item.Scene!.Generation;
        UiText.Bind(sender, TextBlock.TextProperty, key, count);
        UiText.Bind(sender, ToolTipService.ToolTipProperty, key, count);
        UiText.Bind(sender, AutomationProperties.NameProperty, key, count);
    }
}
