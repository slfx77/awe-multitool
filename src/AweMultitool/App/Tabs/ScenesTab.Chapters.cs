using Microsoft.UI.Xaml;
using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool;

/// <summary>Adapts chapter references to the retained native scene browser and its existing source owner.</summary>
public sealed partial class ScenesTab
{
    /// <summary>Shows native chapter details and applicable export controls without replacing the scene or inspector controls.</summary>
    /// <param name="chapter">Whether the current browser occurrence is a parsed chapter index.</param>
    private void SetChapterPresentation(bool chapter)
    {
        var wasChapter = ChapterPreview.Visibility == Visibility.Visible;
        if (chapter && !wasChapter)
        {
            _sceneInspectorSelection = PanelSelector.SelectedItem;
            PanelSelector.SelectedItem = ExportPanelItem;
        }
        else if (!chapter && wasChapter)
            PanelSelector.SelectedItem = _sceneInspectorSelection ?? DetailsPanelItem;
        ChapterPreview.Visibility = chapter ? Visibility.Visible : Visibility.Collapsed;
        Preview.Visibility = chapter ? Visibility.Collapsed : Visibility.Visible;
        Preview.SetPresentationActive(!chapter && Visibility == Visibility.Visible);
        DetailsPanelItem.Visibility = chapter ? Visibility.Collapsed : Visibility.Visible;
        LayersPanelItem.Visibility = chapter ? Visibility.Collapsed : Visibility.Visible;
        ChapterExportHelp.Visibility = chapter ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Opens only a unique current-domain scene reference, revealing its original row through visibility filters.</summary>
    /// <param name="target">The source-generation and chapter-row identity supplied by the shared document control.</param>
    private void NavigateChapterScene(InspectionTarget target)
    {
        if (_disposed || Workflow.IsClosing || _mapSource is not { } snapshot ||
            !Workflow.Workspace.Session.IsCurrent(snapshot) || snapshot.CancellationToken.IsCancellationRequested ||
            _chapterPresentation is not { } presentation ||
            !presentation.TryResolveScene(target, out var scene) || scene is null) return;
        var row = _browserItems.FirstOrDefault(item => ReferenceEquals(item.Scene, scene));
        if (row is null) return;
        if (!_sceneFilter.VisibleItems.Contains(row))
        {
            SearchToolbar.Query = string.Empty;
            _sceneTypes.SetSelected(scene.Generation.ToString(), true);
            ApplySceneFilter();
        }
        FileList.SelectedItem = row;
        FileList.ScrollIntoView(row);
    }
}
