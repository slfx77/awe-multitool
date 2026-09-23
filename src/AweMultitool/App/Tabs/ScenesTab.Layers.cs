using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace AweMultitool;

/// <summary>The layer-selection pane and the renders it starts.</summary>
public sealed partial class ScenesTab
{
    private void ResetLayers()
    {
        _refillingLayers = true;
        try
        {
            _layerEntry = null;
            _layers.Clear();
            BackgroundCheckBox.IsChecked = true;
            BackgroundCheckBox.IsEnabled = false;
            ShowAllLayersButton.IsEnabled = false;
            HideAllLayersButton.IsEnabled = false;
            UiText.Bind(LayerSummary, TextBlock.TextProperty, "Scene.Select");
        }
        finally
        {
            _refillingLayers = false;
        }
    }

    /// <summary>Reconciles authored layer choices after rendering; localized labels remain bound to retained controls.</summary>
    /// <param name="render">The exact completed scene and its selected layer options.</param>
    private void PopulateLayers(SceneRender render)
    {
        _refillingLayers = true;
        try
        {
            _layers.Clear();
            var included = render.Options.IncludedBodyOffsets;
            foreach (var body in SceneBody.InDrawOrder(render.Document, render.Options.DepthOrder))
            {
                _layers.Add(new SceneLayerRow
                {
                    Body = body,
                    DisplayName = body.Art,
                    Summary = string.Empty,
                    IsIncluded = included is null || included.Contains(body.Record.Offset)
                });
            }

            _layerEntry = render.Entry;
            BackgroundCheckBox.IsChecked = render.Options.IncludeBackground;
            BackgroundCheckBox.IsEnabled = true;
            ShowAllLayersButton.IsEnabled = _layers.Count > 0;
            HideAllLayersButton.IsEnabled = _layers.Count > 0;
            UpdateLayerSummary();
        }
        finally
        {
            _refillingLayers = false;
        }
    }

    /// <summary>Binds an authored layer name or its localized fallback without changing inclusion state.</summary>
    /// <param name="sender">The realized or recycled native name label.</param>
    /// <param name="args">The current source row, or null during retirement.</param>
    private void SceneLayerName_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args) =>
        BindLayerName(sender, TextBlock.TextProperty, !_disposed ? args.NewValue as SceneLayerRow : null);

    /// <summary>Binds depth and record metadata through the shared live language owner.</summary>
    /// <param name="sender">The realized or recycled metadata label.</param>
    /// <param name="args">The current source row, or null during retirement.</param>
    private void SceneLayerSummary_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args) =>
        BindLayerMetadata(sender, TextBlock.TextProperty, !_disposed ? args.NewValue as SceneLayerRow : null);

    /// <summary>Exposes the same live name and metadata to assistive technology without rebuilding layer controls.</summary>
    /// <param name="sender">The retained inclusion checkbox.</param>
    /// <param name="args">The current source row, or null during retirement.</param>
    private void SceneLayer_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        var row = !_disposed ? args.NewValue as SceneLayerRow : null;
        BindLayerName(sender, AutomationProperties.NameProperty, row);
        BindLayerMetadata(sender, AutomationProperties.HelpTextProperty, row);
    }

    /// <summary>Preserves authored art identifiers while localizing only the unnamed-layer fallback.</summary>
    /// <param name="target">The native label or checkbox.</param><param name="property">Its display or accessibility property.</param>
    /// <param name="row">The exact source occurrence, or null to clear its retired binding.</param>
    private static void BindLayerName(DependencyObject target, DependencyProperty property, SceneLayerRow? row)
    {
        if (row is not null && row.Body.Art.Length == 0)
            UiText.Bind(target, property, "Scene.UnnamedLayer");
        else
            UiText.SetValue(target, property, row?.Body.Art ?? string.Empty);
    }

    /// <summary>Formats display depth in the selected culture while retaining the original hexadecimal record identity.</summary>
    /// <param name="target">The native summary or checkbox.</param><param name="property">Its display or accessibility property.</param>
    /// <param name="row">The exact source occurrence, or null to clear its retired binding.</param>
    private static void BindLayerMetadata(DependencyObject target, DependencyProperty property, SceneLayerRow? row)
    {
        if (row is null)
            UiText.SetValue(target, property, string.Empty);
        else
            UiText.Bind(target, property, "Scene.LayerMetadata", row.Body.Depth,
                row.Body.Record.Offset.ToString("X", CultureInfo.InvariantCulture));
    }

    private SceneCompositorOptions CurrentLayerOptions()
    {
        if (_selected is null || !ReferenceEquals(_layerEntry, _selected))
        {
            return new SceneCompositorOptions();
        }

        var included = _layers.Where(layer => layer.IsIncluded)
            .Select(layer => layer.RecordOffset)
            .ToHashSet();

        return new SceneCompositorOptions
        {
            IncludeBackground = BackgroundCheckBox.IsChecked == true,
            IncludedBodyOffsets = included.Count == _layers.Count ? null : included
        };
    }

    private async void Background_Changed(object sender, RoutedEventArgs e) =>
        await RecomposeForLayerChangeAsync();

    private async void Layer_Changed(object sender, RoutedEventArgs e)
    {
        // Click is a user gesture, unlike Checked/Unchecked, which can fire when a recycled item
        // template first realizes its bound value. Set the row explicitly because Click can still
        // run before the two-way x:Bind has copied the new value back.
        if (sender is CheckBox { DataContext: SceneLayerRow row } checkBox)
        {
            row.IsIncluded = checkBox.IsChecked == true;
        }

        await RecomposeForLayerChangeAsync();
    }

    private async void ShowAllLayers_Click(object sender, RoutedEventArgs e)
    {
        SetAllLayers(true);
        await RecomposeForLayerChangeAsync();
    }

    private async void HideAllLayers_Click(object sender, RoutedEventArgs e)
    {
        SetAllLayers(false);
        await RecomposeForLayerChangeAsync();
    }

    private void SetAllLayers(bool included)
    {
        _refillingLayers = true;
        try
        {
            foreach (var layer in _layers)
            {
                layer.IsIncluded = included;
            }
        }
        finally
        {
            _refillingLayers = false;
        }

        UpdateLayerSummary();
    }

    /// <summary>Recomposes the selected scene through the current render job and retains source/selection authority for errors.</summary>
    /// <returns>Completion after current publication, supersession, or reporting an observed rendering failure.</returns>
    private async Task RecomposeForLayerChangeAsync()
    {
        if (!_constructed || _disposed || Workflow.IsClosing || _refillingLayers || _selected is not { } entry ||
            !ReferenceEquals(_layerEntry, entry) || _root is not { } root)
        {
            return;
        }

        var revision = ++_renderStatusRevision;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureCurrentSourceStatus(),
            () => !_disposed && revision == _renderStatusRevision && ReferenceEquals(_selected, entry));
        try
        {
            var options = CurrentLayerOptions();
            _current = null;
            UpdateLayerSummary();
            Preview.SetLoading(true);
            await Track(RenderMapAsync(entry, root, options));
        }
        catch (OperationCanceledException) when (_disposed || _mapSource?.CancellationToken.IsCancellationRequested == true) { return; }
        catch (Exception ex)
        {
            if (_disposed || Workflow.IsClosing || !ReferenceEquals(_selected, entry))
            {
                return;
            }

            _current = null;
            Preview.Clear();
            ResetDetails();
            status.ReportFailure(nameof(ScenesTab), ex);
        }
    }

    private void UpdateLayerSummary()
    {
        var included = _layers.Count(layer => layer.IsIncluded);
        UiText.Bind(LayerSummary, TextBlock.TextProperty,
            _layers.Count == 1 ? "Scene.LayerCount" : "Scene.LayersCount", included, _layers.Count);
    }
}
