using AweMultitool.Core.Formats.Scene;
using Microsoft.UI.Xaml;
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
                    DisplayName = body.Art.Length == 0 ? "(unnamed layer)" : body.Art,
                    Summary = $"depth {body.Depth:G9} · record 0x{body.Record.Offset:X}",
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

    private static bool SameOptions(SceneCompositorOptions left, SceneCompositorOptions right)
    {
        if (left.DepthOrder != right.DepthOrder || left.IncludeBackground != right.IncludeBackground)
        {
            return false;
        }

        return left.IncludedBodyOffsets is null
            ? right.IncludedBodyOffsets is null
            : right.IncludedBodyOffsets is not null &&
              left.IncludedBodyOffsets.SetEquals(right.IncludedBodyOffsets);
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
        if (!_constructed || _refillingLayers || _selected is not { } entry ||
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
            await _renderJob.RunAsync(
                token => Compose(entry, root, options, token),
                render => ShowComposite(render));
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(_selected, entry))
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
