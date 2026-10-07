using AweMultitool.Core.Presentation.Maps;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Maps;
using Slfx77.Multitool.WinUI.Tables;

namespace AweMultitool;

/// <summary>Lists every original level object while the shared map retains inspection and history ownership.</summary>
public sealed partial class Gen4Tab
{
    /// <summary>Connects the retained native table to shared sorting and visibility-only search.</summary>
    private void InitializeObjectTable()
    {
        FileTableBehavior.SetHeader(ObjectTableHost, ObjectTableHeader);
        FileTableBehavior.SetItemsView(ObjectTableHost, ObjectList);
        FileTableBehavior.SetIsEnabled(ObjectTableHost, true);
        FileTableBehavior.SetProjectionChangedHandler(ObjectTableHost, RefreshObjectCount);
        FileTableBehavior.SetSource(ObjectTableHost, Array.Empty<Gen4ObjectRow>());
        BindGridHeader(ObjectNameHeader, "Catalog.Table.Name");
        BindGridHeader(ObjectClassHeader, "Gen4.Objects.Class");
        ObjectSearchToolbar.SearchChanged += ObjectSearch_Changed;
    }

    /// <summary>Replaces original occurrences after a completed render without changing the map's retained selection.</summary>
    private void ReplaceObjectSource()
    {
        FileTableBehavior.SetSource(ObjectTableHost,
            _mapPresentation?.Objects.ToList() ?? []);
        RefreshObjectCount();
    }

    /// <summary>Filters only the displayed object rows; export, inspection and marker visibility are independent.</summary>
    /// <param name="sender">The retained shared search toolbar.</param>
    /// <param name="args">Its committed search notification.</param>
    private void ObjectSearch_Changed(object? sender, EventArgs args)
    {
        if (_disposed) return;
        var query = ObjectSearchToolbar.Query;
        FileTableBehavior.SetRowFilter(ObjectTableHost,
            candidate => candidate is Gen4ObjectRow row && row.Matches(query));
    }

    /// <summary>Reports the visible count and all parsed objects without implying that each object has a map position.</summary>
    private void RefreshObjectCount()
    {
        if (_disposed) return;
        UiText.Bind(ObjectCountText, TextBlock.TextProperty, "Gen4.Objects.Count",
            ObjectList.Items.Count, _mapPresentation?.Objects.Count ?? 0);
    }

    /// <summary>Inspects an exact source occurrence using the map's existing selection, history and property presentation.</summary>
    /// <remarks>Activation changes neither the camera center nor marker visibility and does not manufacture hit evidence.</remarks>
    /// <param name="sender">The retained native list.</param>
    /// <param name="args">The original row activated by mouse or keyboard, independent of display order.</param>
    private void ObjectList_ItemClick(object sender, ItemClickEventArgs args)
    {
        if (_disposed || args.ClickedItem is not Gen4ObjectRow row ||
            _mapPresentation is not { } presentation ||
            !ReferenceEquals(row.Target.Domain, presentation.Domain) ||
            _mapSource is not { } snapshot || !Workflow.Workspace.Session.IsCurrent(snapshot)) return;
        var document = presentation.Document;
        var center = Preview.CaptureFocus()?.Point ?? document.Bounds.Center;
        Preview.TryRestoreFocus(new MapFocus(presentation.Domain, document.Coordinates, center, row.Target));
    }

    /// <summary>Binds complete object metadata to the window catalog even before a detached tooltip is opened.</summary>
    /// <param name="sender">The realized tooltip text.</param>
    /// <param name="args">The original object row, or null as a recycled container retires.</param>
    private void ObjectMetadata_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (_disposed || args.NewValue is not Gen4ObjectRow row)
        {
            UiText.SetValue(sender, TextBlock.TextProperty, string.Empty);
            return;
        }
        Workflow.Window.Localization.Bind(sender, TextBlock.TextProperty, "Gen4.Objects.Metadata",
            row.Name, row.ClassName, row.Code, row.OffsetLabel, row.PropertyCount);
    }

    /// <summary>Detaches the native table and search notifications before their retained source is released.</summary>
    private void RetireObjectTable()
    {
        ObjectSearchToolbar.SearchChanged -= ObjectSearch_Changed;
        FileTableBehavior.SetProjectionChangedHandler(ObjectTableHost, null);
        FileTableBehavior.SetSource(ObjectTableHost, Array.Empty<Gen4ObjectRow>());
        FileTableBehavior.SetIsEnabled(ObjectTableHost, false);
    }
}
