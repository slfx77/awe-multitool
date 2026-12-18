using AweMultitool.Core.Presentation.Scripts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.WinUI.Tables;

namespace AweMultitool;

/// <summary>Composes source-specific script columns with the shared native table's sorting, sizing and filtering.</summary>
public sealed partial class ScriptsTab
{
    /// <summary>Assigns the retained header and list before enabling one shared projection owner.</summary>
    private void InitializeItemTable()
    {
        FileTableBehavior.SetHeader(ItemTableHost, ItemTableHeader);
        FileTableBehavior.SetItemsView(ItemTableHost, ItemList);
        FileTableBehavior.SetIsEnabled(ItemTableHost, true);
        FileTableBehavior.SetProjectionChangedHandler(ItemTableHost, RestoreItemTableSelection);
        FileTableBehavior.SetSource(ItemTableHost, Array.Empty<ScriptItemRow>());
    }

    /// <summary>Retains the logical selected row when shared sorting or visibility changes reset native selection.</summary>
    /// <remarks>A hidden selection continues to own its details and dialogue; revealing it restores the same row object.</remarks>
    private void RestoreItemTableSelection()
    {
        if (_disposed) return;
        UpdateItemProjection(static () => { });
        RefreshItemCount();
    }

    /// <summary>Passes the existing literal, case-insensitive search policy to the table's single projection.</summary>
    /// <remarks>Whitespace-only queries reveal every row. Nonblank queries remain untrimmed, and source-specific
    /// search fields retain their existing meaning rather than acquiring index or metadata search implicitly.</remarks>
    private void ApplyItemTableFilter()
    {
        var query = FilterBox.Query;
        FileTableBehavior.SetRowFilter(ItemTableHost, string.IsNullOrWhiteSpace(query) ? null :
            candidate => candidate is ListRow row && ItemSearchFields(row).Any(
                field => field.Contains(query, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Releases the table's borrowed source and callback during the existing pane teardown.</summary>
    private void RetireItemTable()
    {
        FileTableBehavior.SetProjectionChangedHandler(ItemTableHost, null);
        FileTableBehavior.SetIsEnabled(ItemTableHost, false);
    }

    /// <summary>Labels the retained columns for the parsed source without changing invariant sorting paths.</summary>
    /// <param name="kind">The source schema represented by the next complete row source.</param>
    private void SetItemTableKind(ScriptItemTableKind kind)
    {
        var (index, name, value, detail) = kind switch
        {
            ScriptItemTableKind.Entity => ("EntityIndex", "Tag", "ClassCode", "EngineClass"),
            ScriptItemTableKind.Definition => ("EntryIndex", "Key", "Value", "ResolvedValue"),
            ScriptItemTableKind.Script => ("ParsedIndex", "Text", "Verb", "RowKind"),
            _ => ("LineIndex", "Text", "Bytes", "Fields")
        };
        BindItemHeader(ItemIndexHeader, index);
        BindItemHeader(ItemNameHeader, name);
        BindItemHeader(ItemValueHeader, value);
        BindItemHeader(ItemDetailHeader, detail);
    }

    /// <summary>Binds both the visible caption and accessible name to the current shared localization context.</summary>
    /// <param name="header">The existing sortable header button.</param>
    /// <param name="suffix">The schema caption key below the Scripts.Table catalog prefix.</param>
    private static void BindItemHeader(Button header, string suffix)
    {
        var key = "Scripts.Table." + suffix;
        UiText.Bind(header, ContentControl.ContentProperty, key);
        UiText.Bind(header, AutomationProperties.NameProperty, key);
    }

    /// <summary>Localizes only presentation classifications while leaving authored detail cells unchanged.</summary>
    /// <param name="sender">The realized or recycled detail cell.</param>
    /// <param name="args">The original script row, or null when the native container is retired.</param>
    private void ItemDetail_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        var row = !_disposed ? args.NewValue as ScriptItemRow : null;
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
        if (key is not null)
        {
            UiText.Bind(sender, TextBlock.TextProperty, key);
            UiText.Bind(sender, ToolTipService.ToolTipProperty, key);
            UiText.Bind(sender, AutomationProperties.NameProperty, key);
        }
        else
        {
            var detail = row?.Columns.Detail ?? string.Empty;
            UiText.SetValue(sender, TextBlock.TextProperty, detail);
            UiText.SetValue(sender, ToolTipService.ToolTipProperty, detail);
            UiText.SetValue(sender, AutomationProperties.NameProperty, detail);
        }
    }
}
