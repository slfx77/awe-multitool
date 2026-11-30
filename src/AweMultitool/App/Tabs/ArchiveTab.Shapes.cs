// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.WinUI.Layout;

namespace AweMultitool;

/// <summary>Chooses exact shapes inside a focused OMT container without changing browser focus or export checks.</summary>
public sealed partial class ArchiveTab
{
    private readonly ComboBox _modelShapes = new()
    {
        MinWidth = 0,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Top,
        Visibility = Visibility.Collapsed,
        DisplayMemberPath = nameof(ArchiveModelShapeChoice.Caption)
    };
    private PresentationActivity? _modelShapeActivity;
    private ArchiveCatalogEntry? _modelShapeEntry;
    private BrowserSnapshot? _modelShapeSnapshot;
    private ArchiveModelShapeCatalog? _modelShapeCatalog;
    private ArchiveModelShapeChoice[] _modelShapeChoices = [];
    private int? _modelShapeOrdinal;
    private bool _settingModelShape;

    /// <summary>Creates one native, virtualized selector in the existing contextual preview header.</summary>
    private void InitializeModelShapeControls()
    {
        AutomationProperties.SetAutomationId(_modelShapes, "Archive.Model.Shape");
        UiText.Bind(_modelShapes, AutomationProperties.NameProperty, "Archive.Shape.Label");
        UiText.Bind(_modelShapes, AutomationProperties.HelpTextProperty, "Archive.Shape.Help");
        UiText.Bind(_modelShapes, ComboBox.PlaceholderTextProperty, "Archive.Shape.Choose");
        _modelShapes.SelectionChanged += OnModelShapeChanged;
        _modelShapeActivity = new PresentationActivity(_modelShapes, DismissModelShapePopup);
    }

    /// <summary>Clears metadata and the selected ordinal only when the original focused record or source generation changes.</summary>
    /// <param name="entry">The current original catalog record, or null when the source retires.</param>
    /// <param name="snapshot">The existing browser generation; this control acquires no source ownership.</param>
    private void SetModelShapeContext(ArchiveCatalogEntry? entry, BrowserSnapshot? snapshot)
    {
        if (ReferenceEquals(entry, _modelShapeEntry) && ReferenceEquals(snapshot, _modelShapeSnapshot)) return;
        _modelShapeEntry = entry;
        _modelShapeSnapshot = snapshot;
        _modelShapeCatalog = null;
        _modelShapeChoices = [];
        _modelShapeOrdinal = null;
        _settingModelShape = true;
        try
        {
            _modelShapes.SelectedIndex = -1;
            _modelShapes.ItemsSource = null;
            UiText.SetValue(_modelShapes, ToolTipService.ToolTipProperty, null);
            DismissModelShapeControls();
        }
        finally { _settingModelShape = false; }
    }

    /// <summary>Reads bounded directory metadata under the existing preview lease and requests a choice when several shapes exist.</summary>
    /// <param name="source">The original borrowed browser catalog.</param>
    /// <param name="entry">The exact focused outer occurrence.</param>
    /// <param name="snapshot">The browser generation retained by the calling preview.</param>
    /// <param name="version">The preview revision captured before discovery.</param>
    /// <param name="token">The existing source and preview cancellation lifetime.</param>
    /// <returns>Whether an exact shape is selected and model preparation may proceed.</returns>
    private async Task<bool> PrepareModelShapeSelectionAsync(AssetBrowserCatalog source, ArchiveCatalogEntry entry,
        BrowserSnapshot snapshot, int version, CancellationToken token)
    {
        if (_modelShapeCatalog is null)
        {
            var catalog = await ArchiveModelShapeDiscovery.ListAsync(source, entry.Reference, token);
            token.ThrowIfCancellationRequested();
            if (!IsModelPreviewCurrent(entry, snapshot, version)) return false;
            _modelShapeCatalog = catalog;
            _modelShapeOrdinal = catalog.Shapes.Count == 1 ? catalog.Shapes[0].Ordinal : null;
            SetModelShapeChoices(catalog);
        }
        token.ThrowIfCancellationRequested();
        if (!IsModelPreviewCurrent(entry, snapshot, version)) return false;
        ShowModelShapeControls();
        if (_modelShapeOrdinal is not null) return true;
        UiText.Bind(_previewStatus, TextBlock.TextProperty,
            _modelShapeCatalog.Shapes.Count == 0 ? "Archive.Shape.None" : "Archive.Shape.Choose");
        return false;
    }

    /// <summary>Supplies plain data items to the native virtualized list and selects only the sole admitted shape.</summary>
    /// <param name="catalog">The completed bounded directory census for the current outer occurrence.</param>
    private void SetModelShapeChoices(ArchiveModelShapeCatalog catalog)
    {
        var strings = Workflow.Window.Localization.Language.Catalog;
        _modelShapeChoices = catalog.Shapes.Select(shape => new ArchiveModelShapeChoice(shape, strings)).ToArray();
        _settingModelShape = true;
        try
        {
            _modelShapes.ItemsSource = _modelShapeChoices;
            _modelShapes.SelectedIndex = _modelShapeChoices.Length == 1 ? 0 : -1;
            RefreshModelShapeTooltip();
        }
        finally { _settingModelShape = false; }
    }

    /// <summary>Refreshes existing caption bindings without changing selection, fetching a source or rebuilding the active scene.</summary>
    private void RefreshModelShapeCaptions()
    {
        if (_localization is null) return;
        var strings = _localization.Language.Catalog;
        foreach (var choice in _modelShapeChoices) choice.RefreshCaption(strings);
        RefreshModelShapeTooltip();
    }

    /// <summary>Exposes the selected shape's complete name and occurrence metadata when the visible caption is clipped.</summary>
    private void RefreshModelShapeTooltip() => UiText.SetValue(_modelShapes, ToolTipService.ToolTipProperty,
        (_modelShapes.SelectedItem as ArchiveModelShapeChoice)?.Caption);

    /// <summary>Shows shape choices only for the same current outer occurrence in native-preview mode.</summary>
    private void ShowModelShapeControls()
    {
        _modelShapes.Visibility = !_disposed && _previewMode.SelectedIndex == 0 &&
            _modelShapeCatalog is { Shapes.Count: > 0 } && ReferenceEquals(_focused, _modelShapeEntry) &&
            _modelShapeSnapshot is { } snapshot && ReferenceEquals(snapshot, CurrentSelectionSnapshot()) &&
            !snapshot.CancellationToken.IsCancellationRequested ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Previews only a chosen catalog item; labels, signed IDs and typed text never replace its raw ordinal.</summary>
    /// <param name="sender">The retained native shape selector.</param>
    /// <param name="args">A committed keyboard or pointer selection.</param>
    private void OnModelShapeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_settingModelShape || _disposed || _previewMode.SelectedIndex != 0 ||
            _modelShapes.SelectedItem is not ArchiveModelShapeChoice choice || !_modelShapeChoices.Contains(choice) ||
            _modelShapeEntry is not { } entry || !ReferenceEquals(entry, _focused) ||
            _modelShapeSnapshot is not { } snapshot || !ReferenceEquals(snapshot, CurrentSelectionSnapshot()) ||
            snapshot.CancellationToken.IsCancellationRequested || _modelShapeOrdinal == choice.Shape.Ordinal) return;
        _modelShapeOrdinal = choice.Shape.Ordinal;
        RefreshModelShapeTooltip();
        Track(PreviewAsync(entry));
    }

    /// <summary>Closes transient native UI when its preview or containing pane is hidden.</summary>
    private void DismissModelShapePopup() => _modelShapes.IsDropDownOpen = false;

    /// <summary>Hides contextual controls while retaining the current directory metadata and explicit shape choice.</summary>
    private void DismissModelShapeControls()
    {
        DismissModelShapePopup();
        _modelShapes.Visibility = Visibility.Collapsed;
    }

    /// <summary>Detaches native notifications and releases metadata after preview cancellation during pane retirement.</summary>
    private void DisposeModelShapeControls()
    {
        _modelShapeActivity?.Dispose();
        _modelShapes.SelectionChanged -= OnModelShapeChanged;
        SetModelShapeContext(null, null);
    }
}
