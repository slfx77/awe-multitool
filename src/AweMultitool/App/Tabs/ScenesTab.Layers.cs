using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool;

/// <summary>The layer-selection pane and the renders it starts.</summary>
public sealed partial class ScenesTab
{
    /// <summary>Clears retired layer identities and restores default depth order without starting a composition.</summary>
    private void ResetLayers()
    {
        _refillingLayers = true;
        try
        {
            _layerEntry = null;
            _layerOffsets.Clear();
            _layerSelection.ReplaceOptions([]);
            BackgroundCheckBox.IsChecked = true;
            BackgroundCheckBox.IsEnabled = false;
            DepthOrderCombo.SelectedIndex = 0;
            DepthOrderCombo.IsEnabled = false;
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
            _layerOffsets.Clear();
            var options = new List<LayerSelectionOption>();
            var included = render.Options.IncludedBodyOffsets;
            foreach (var body in SceneBody.InDrawOrder(render.Document, render.Options.DepthOrder))
            {
                var offset = body.Record.Offset;
                var identity = offset.ToString(CultureInfo.InvariantCulture);
                _layerOffsets.Add(identity, offset);
                options.Add(new LayerSelectionOption(identity,
                    body.Art.Length == 0 ? DocumentText.Resource("Scene.UnnamedLayer") : DocumentText.Raw(body.Art),
                    isSelected: included is null || included.Contains(offset),
                    description: DocumentText.Resource("Scene.LayerMetadata", body.Depth,
                        offset.ToString("X", CultureInfo.InvariantCulture))));
            }

            _layerSelection.ReplaceOptions(options);
            _layerEntry = render.Entry;
            BackgroundCheckBox.IsChecked = render.Options.IncludeBackground;
            BackgroundCheckBox.IsEnabled = true;
            DepthOrderCombo.SelectedIndex = render.Options.DepthOrder == SceneDepthOrder.SmallestInFront ? 1 : 0;
            DepthOrderCombo.IsEnabled = true;
        }
        finally
        {
            _refillingLayers = false;
        }
    }

    /// <summary>Copies selected stable identities back to original body offsets for the existing compositor and export snapshot.</summary>
    /// <returns>The current depth order, background choice and exact included offsets; all selected retains the compositor's null convention.</returns>
    private SceneCompositorOptions CurrentLayerOptions()
    {
        if (_selected is null || !ReferenceEquals(_layerEntry, _selected))
        {
            return new SceneCompositorOptions();
        }

        var included = _layerSelection.SelectedIds.Select(identity => _layerOffsets[identity]).ToHashSet();

        return new SceneCompositorOptions
        {
            DepthOrder = CurrentDepthOrder(),
            IncludeBackground = BackgroundCheckBox.IsChecked == true,
            IncludedBodyOffsets = included.Count == _layerOffsets.Count ? null : included
        };
    }

    /// <summary>Reads the same depth choice for preview, selected export and full-scene batch export.</summary>
    /// <returns>The invariant selected order, retaining largest-in-front when the choices are reset or unavailable.</returns>
    private SceneDepthOrder CurrentDepthOrder() =>
        DepthOrderCombo.SelectedItem is ComboBoxItem { Tag: nameof(SceneDepthOrder.SmallestInFront) }
            ? SceneDepthOrder.SmallestInFront : SceneDepthOrder.LargestInFront;

    /// <summary>Recomposes a user background choice; programmatic resets remain suppressed by the existing refill guard.</summary>
    /// <param name="sender">The independent background checkbox.</param>
    /// <param name="e">The native checked-state notification.</param>
    private async void Background_Changed(object sender, RoutedEventArgs e) =>
        await RecomposeForLayerChangeAsync();

    /// <summary>Recomposes a user depth choice with the current layers and background; initialization and resets stay suppressed.</summary>
    /// <param name="sender">The native depth-order selector.</param>
    /// <param name="e">The completed selection change, independent of localized option captions.</param>
    private async void DepthOrder_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        await RecomposeForLayerChangeAsync();

    /// <summary>Recomposes only after the shared native checklist commits a user selection gesture.</summary>
    /// <param name="sender">The retained shared layer control.</param>
    /// <param name="e">The completed user-selection notification, excluding programmatic or language synchronization.</param>
    private async void Layers_UserSelectionChanged(object? sender, EventArgs e) =>
        await RecomposeForLayerChangeAsync();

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

            Preview.Clear();
            ResetDetails();
            ReplaceCurrent(null);
            status.ReportFailure(nameof(ScenesTab), ex);
        }
    }
}
