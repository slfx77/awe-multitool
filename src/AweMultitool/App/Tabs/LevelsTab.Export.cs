using System.Globalization;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Workflows;
using Slfx77.Multitool.WinUI.Operations;
using Slfx77.Multitool.WinUI.Workflows;

namespace AweMultitool;

/// <summary>Exports captured levels or props through the shared job with explicit full-scene or static interchange assembly.</summary>
public sealed partial class LevelsTab
{
    private ExportJobPresenter<LevelExportRequest, LevelExportResult>? _levelExport;
    private readonly ExclusiveWorkflowOperation _levelExportActions;
    private readonly ExclusiveWorkflowOperation _levelDestinationActions;
    private long _levelExportRevision;

    /// <summary>Creates one shared native job owner and retains the default source-details inspector mode.</summary>
    /// <param name="context">The existing pane's borrowed window services.</param>
    private void InitializeLevelExport(WindowWorkflowContext context)
    {
        _levelExport = new ExportJobPresenter<LevelExportRequest, LevelExportResult>(new LevelExportOperation(),
            ExportProgress, ExportStatus, CancelExportButton, context.Window.Localization,
            static result => result.OutputPath is not null);
        ExportDestination.Initialize(context.Window.Localization, "Levels.Export.Destination");
        PanelSelector.SelectedItem = DetailsPanelItem;
        RefreshLevelExportAvailability();
    }

    /// <summary>Makes export reachable while the contextual inspector is initially collapsed.</summary>
    /// <param name="sender">The compact level toolbar command.</param><param name="args">The native activation event.</param>
    private void ShowExport_Click(object sender, RoutedEventArgs args)
    {
        if (_disposed) return;
        PanelSelector.SelectedItem = ExportPanelItem;
        Workspace.InspectorPanel.SetCollapsed(false);
    }

    /// <summary>Switches retained inspector content without changing the scene, camera or original source selection.</summary>
    /// <param name="sender">The shared responsive selector.</param><param name="args">The native selection event.</param>
    private void PanelSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_constructed || _disposed) return;
        var details = ReferenceEquals(sender.SelectedItem, DetailsPanelItem);
        SourceDetails.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
        ExportPane.Visibility = details ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Admits one captured source export before the destination picker or portable writer can yield.</summary>
    /// <param name="sender">The explicit GLB export command.</param><param name="args">The native activation event.</param>
    private async void ExportGlb_Click(object sender, RoutedEventArgs args)
    {
        if (_disposed || Workflow.IsClosing || _levelExportActions.IsBusy || SelectedLevel is not { } selected) return;
        var revision = ++_levelExportRevision;
        var status = Workflow.CaptureStatus(() => !_disposed && revision == _levelExportRevision);
        await _levelExportActions.RunAsync(() => ExportSelectedLevelAsync(selected, revision, status));
    }

    /// <summary>Retains destination picking under pane shutdown without replacing the current source or preview.</summary>
    /// <param name="sender">The shared destination's browse command.</param>
    /// <param name="args">The native activation event.</param>
    private async void BrowseExportDestination_Click(object sender, RoutedEventArgs args)
    {
        if (_disposed || Workflow.IsClosing) return;
        await _levelDestinationActions.RunAsync(() => ExportDestination.PickAsync(Workflow.Window.PickFolderAsync,
            () => !_disposed && !Workflow.IsClosing));
    }

    /// <summary>Retains the initiating snapshot through picking, assembly, writing and final lease cleanup.</summary>
    /// <param name="selected">The exact level or prop captured before shared admission updates native controls.</param>
    /// <param name="revision">The exact admitted export identity, invalidated only by reload or shutdown.</param>
    /// <param name="status">The pane's captured publication authority, narrowed to the initiating source below.</param>
    /// <returns>Completion after the existing operation and input lease have fully retired.</returns>
    private async Task ExportSelectedLevelAsync(LevelEntry selected, long revision, IWindowWorkflowServices status)
    {
        try
        {
            if (_levelExport is not { } export) return;
            await using var lease = _folder?.AcquireCurrent();
            if (lease is null || !CanExportLevelSource(lease.Snapshot, revision)) return;
            var snapshot = lease.Snapshot;
            status = WindowWorkflowContext.CaptureStatus(status, () => CanExportLevelSource(snapshot, revision));
            var options = new LevelAssemblyOptions
            {
                IncludeCollision = CollisionCheckBox.IsChecked == true,
                IncludeSprites = SpritesCheckBox.IsChecked == true,
                IncludeEntityMeshes = SpritesCheckBox.IsChecked == true,
                IncludeEditorIcons = IconsCheckBox.IsChecked == true,
                IncludeSky = SkyCheckBox.IsChecked == true,
                StoryProgress = SelectedStoryProgress
            };
            var overwrite = OverwriteExportBox.IsChecked == true;
            var preserveScene = PreserveSceneExportBox.IsChecked == true;
            var stem = LevelExportStem(selected);
            var path = selected.Path;
            var scenario = selected.Scenario;
            int? shapeId = selected.Kind == ContainerKind.Prop ? selected.ShapeId : null;
            var shapeOrdinal = selected.ShapeOrdinal;
            var name = selected.DisplayName;
            var folder = await ExportDestination.CaptureAsync(Workflow.Window.PickFolderAsync,
                () => CanExportLevelSource(snapshot, revision));
            if (folder is null || !CanExportLevelSource(snapshot, revision)) return;
            LevelExportSummary? assembled = null;
            var request = new LevelExportRequest(path, scenario, options, folder, stem,
                shapeId, shapeOrdinal, overwrite) { PreserveScene = preserveScene, Assembled = summary => assembled = summary };
            var captions = new ExportStatusText<LevelExportRequest, LevelExportResult>(
                _ => DocumentText.Resource("Levels.Export.Running", name),
                _ => DocumentText.Resource("Levels.Export.Running", name),
                (result, _) => LevelExportTerminal(result));
            ExportResult.Clear();
            var presentation = await export.RunAsync(
                new SequentialOperationRequest<LevelExportRequest, LevelExportResult>([request]), captions,
                cancellationToken: snapshot.CancellationToken);
            if (CanExportLevelSource(snapshot, revision))
            {
                var results = presentation.Operation.Results;
                var completed = results.Count > 0 ? results[^1].Result : null;
                ExportResult.SetDocument(CreateLevelExportDetails(snapshot, request, completed?.Summary ?? assembled,
                    completed?.OutputPath, completed?.Triangles, presentation.Operation.ExecutionFailure,
                    presentation.Operation.CancellationRequested), sourceCancellation: snapshot.CancellationToken);
                PublishLevelExportStatus(status, presentation.Operation);
            }
            presentation.ThrowIfUnreportedFailure();
        }
        catch (OperationCanceledException) { /* Original source or explicit export cancellation. */ }
        catch (Exception error) when (!_disposed)
        {
            if (revision == _levelExportRevision)
                UiText.Bind(ExportStatus, TextBlock.TextProperty, "Levels.Export.Failed", error.Message);
            Report(error, status);
        }
    }

    /// <summary>Reports live owner callbacks or independent destination picking; retired failures remain with the shared owner.</summary>
    /// <param name="error">The original workflow or presentation failure.</param>
    private void ReportLevelExportCommandFailure(Exception error) =>
        Report(error, _workflowContext is { IsClosing: false } context
            ? context.CaptureStatus(() => !_disposed) : null);

    /// <summary>Derives a deterministic output stem from the captured scenario or exact original prop occurrence.</summary>
    /// <param name="entry">The selected catalog record before any picker yields.</param>
    /// <returns>A stem sanitized by the existing portable destination policy when the operation executes.</returns>
    private static string LevelExportStem(LevelEntry entry)
    {
        if (entry.Kind != ContainerKind.Prop) return entry.Scenario?.EntityStem ?? Path.GetFileNameWithoutExtension(entry.Path);
        var stem = Path.GetFileNameWithoutExtension(entry.Path) + "_shape_" + entry.ShapeId.ToString(CultureInfo.InvariantCulture);
        return entry.ShapeOrdinal is { } ordinal ? stem + "_entry_" + ordinal.ToString(CultureInfo.InvariantCulture) : stem;
    }

    /// <summary>Rejects source replacement during picking without tying an admitted export to later preview changes.</summary>
    /// <param name="snapshot">The exact source retained by the initiating lease.</param>
    /// <param name="revision">The admitted export and catalog lifetime.</param>
    /// <returns>Whether this captured source may still publish or admit its planned export.</returns>
    private bool CanExportLevelSource(BrowserSnapshot snapshot, long revision) => !_disposed && !Workflow.IsClosing &&
        revision == _levelExportRevision && snapshot.CancellationToken == _catalogSourceCancellation &&
        !snapshot.CancellationToken.IsCancellationRequested && _folder?.IsCurrent(snapshot) == true;

    /// <summary>Updates export admission without disabling preview layers, story choices or selection.</summary>
    private void RefreshLevelExportAvailability()
    {
        if (!_constructed || _disposed) return;
        ExportGlbButton.IsEnabled = !_levelExportActions.IsBusy && _levelExport is not null && SelectedLevel is not null &&
            _catalogStatus is not null && !_catalogSourceCancellation.IsCancellationRequested;
        OverwriteExportBox.IsEnabled = !_levelExportActions.IsBusy;
        PreserveSceneExportBox.IsEnabled = !_levelExportActions.IsBusy;
        if (SelectedLevel is { } selected)
            UiText.Bind(ExportSelection, TextBlock.TextProperty, "Levels.Export.Selection", selected.DisplayName);
        else UiText.Bind(ExportSelection, TextBlock.TextProperty, "Levels.Export.NoSelection");
    }

    /// <summary>Cancels source-owned export work and revokes old results on explicit reload or source replacement.</summary>
    private void RetireLevelExport()
    {
        ++_levelExportRevision;
        _levelExport?.Cancel();
        _levelExport?.ClearPresentation();
        ExportResult.Clear();
    }

    /// <summary>Requests cancellation while the shared job and initiating source lease finish their admitted work.</summary>
    /// <param name="sender">The retained cancellation command.</param><param name="args">The activation event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs args)
    {
        if (_disposed) return;
        try { _levelExport?.Cancel(); }
        catch (Exception error) { Report(error, Workflow.CaptureStatus(() => !_disposed)); }
    }

    /// <summary>Formats terminal publication separately from assembly warnings and native presentation failures.</summary>
    /// <param name="result">The fully retired shared operation result.</param>
    /// <returns>An immutable localized caption that never claims an empty assembly was written.</returns>
    private static DocumentText LevelExportTerminal(OperationJobResult<LevelExportRequest, LevelExportResult> result)
    {
        if (result.ExecutionFailure is { } error) return DocumentText.Resource("Levels.Export.Failed", error.Message);
        var written = result.Results.Count > 0 ? result.Results[^1].Result : null;
        if (written?.OutputPath is { } path)
            return DocumentText.Resource("Levels.Export.Written", path, written.Summary.Warnings.Count);
        if (result.CancellationRequested) return DocumentText.Resource("Levels.Export.Canceled");
        return DocumentText.Resource("Levels.Export.Empty");
    }

    /// <summary>Retains a resource-based footer message for the initiating source through later language changes.</summary>
    /// <param name="status">The original source and export publication authority.</param>
    /// <param name="result">The exact retired operation result shown by the native presenter.</param>
    private static void PublishLevelExportStatus(IWindowWorkflowServices status,
        OperationJobResult<LevelExportRequest, LevelExportResult> result)
    {
        if (result.ExecutionFailure is { } error)
        {
            status.SetStatusResource("Levels.Export.Failed", error.Message);
            return;
        }
        var written = result.Results.Count > 0 ? result.Results[^1].Result : null;
        if (written?.OutputPath is { } path)
        {
            status.SetStatusResource("Levels.Export.Written", path, written.Summary.Warnings.Count);
            return;
        }
        status.SetStatusResource(result.CancellationRequested ? "Levels.Export.Canceled" : "Levels.Export.Empty");
    }

    /// <summary>Copies captured options, exact source identity, assembly diagnostics and the final output path.</summary>
    /// <param name="snapshot">The initiating source marker retained until this presentation is complete.</param>
    /// <param name="request">The immutable path, scenario, occurrence, layer and output plan.</param>
    /// <param name="summary">Available assembly metadata, including when writing later failed.</param>
    /// <param name="outputPath">The completed output path, or null when no write was confirmed.</param>
    /// <param name="writtenTriangles">The writer's exact exported triangle count, when it returned normally.</param>
    /// <param name="error">The original execution failure, when present.</param>
    /// <param name="canceled">Whether cancellation was requested before job retirement.</param>
    /// <returns>A metadata-only structured report that follows display-language changes in place.</returns>
    private static StructuredDocument CreateLevelExportDetails(BrowserSnapshot snapshot, LevelExportRequest request,
        LevelExportSummary? summary, string? outputPath, int? writtenTriangles, Exception? error, bool canceled)
    {
        var options = request.Options;
        List<DocumentProperty> facts =
        [
            ExportFact("Levels.Export.Source", DocumentText.Raw(request.SourcePath)),
            ExportFact("Levels.Export.Destination", DocumentText.Raw(outputPath ?? request.OutputDirectory)),
            ExportFact("Levels.Export.Overwrite", ExportBoolean(request.Overwrite)),
            ExportFact("Levels.Export.PreserveScene", ExportBoolean(request.PreserveScene)),
            ExportFact("Levels.Export.Entities", ExportBoolean(options.IncludeSprites || options.IncludeEntityMeshes)),
            ExportFact("Levels.Export.Icons", ExportBoolean(options.IncludeEditorIcons)),
            ExportFact("Levels.Export.Collision", ExportBoolean(options.IncludeCollision)),
            ExportFact("Levels.Export.Sky", ExportBoolean(options.IncludeSky)),
            ExportFact("Levels.Export.Story", options.StoryProgress is { } story
                ? DocumentText.Resource("Levels.Export.Count", story) : DocumentText.Resource("Levels.Export.WholeStory"))
        ];
        if (request.Scenario is { } scenario)
            facts.Add(ExportFact("Levels.Export.Scenario", DocumentText.Raw(scenario.EntityFilePath)));
        if (request.ShapeId is { } id) facts.Add(ExportFact("Levels.Export.ShapeId", DocumentText.Resource("Levels.Export.Count", id)));
        if (request.ShapeOrdinal is { } ordinal)
            facts.Add(ExportFact("Levels.Export.ShapeOrdinal", DocumentText.Resource("Levels.Export.Count", ordinal)));
        if (outputPath is not null && writtenTriangles is { } triangles)
            facts.Add(ExportFact("Levels.Export.WrittenTriangles", DocumentText.Resource("Levels.Export.Count", triangles)));
        List<DocumentSection> sections = [];
        if (summary is not null)
        {
            facts.Add(ExportFact("Levels.Export.Triangles", DocumentText.Resource("Levels.Export.Count", summary.TriangleCount)));
            facts.Add(ExportFact("Levels.Export.Shapes", DocumentText.Resource("Levels.Export.Count", summary.ShapeCount)));
            facts.Add(ExportFact("Levels.Export.Materials", DocumentText.Resource("Levels.Export.Count", summary.MaterialCount)));
            facts.Add(ExportFact("Levels.Export.Textures", DocumentText.Resource("Levels.Export.Count", summary.TextureCount)));
            facts.Add(ExportFact("Levels.Export.EntityCount", DocumentText.Resource("Levels.Export.Count", summary.EntityCount)));
            facts.Add(ExportFact("Levels.Export.SpriteCount", DocumentText.Resource("Levels.Export.Count", summary.SpriteCount)));
            facts.Add(ExportFact("Levels.Export.MeshCount", DocumentText.Resource("Levels.Export.Count", summary.MeshCount)));
            if (request.PreserveScene)
                facts.Add(ExportFact("Levels.Export.AnimationCount", DocumentText.Resource("Levels.Export.Count", summary.AnimationCount)));
            if (summary.SkyContainer is { } sky)
                facts.Add(ExportFact("Levels.Export.SkySource", DocumentText.Raw(sky)));
            if (summary.Warnings.Count > 0)
                sections.Add(new DocumentSection(DocumentText.Resource("Levels.Export.Warnings"), [], summary.Warnings.Select(DocumentText.Raw)));
        }
        if (error is not null)
            sections.Add(new DocumentSection(DocumentText.Resource("Levels.Export.Error"), [], [DocumentText.Raw(error.Message)]));
        var noteKey = request.PreserveScene ? "Levels.Export.PreserveSceneHelp" : "Levels.Export.Interchange";
        if (canceled) noteKey = "Levels.Export.Canceled";
        return new StructuredDocument(new InspectionDomain(snapshot, snapshot.Generation, request,
                typeof(LevelExportOperation), request, 0), DocumentText.Resource("Levels.Export.Result"),
            facts: facts, sections: sections,
            note: DocumentText.Resource(noteKey));
    }

    /// <summary>Creates one display-only localized field while retaining raw source values unchanged.</summary>
    /// <param name="key">The application label key.</param><param name="value">The copied metadata value.</param>
    /// <returns>An immutable structured fact.</returns>
    private static DocumentProperty ExportFact(string key, DocumentText value) => new(DocumentText.Resource(key), value);

    /// <summary>Creates a live-localized value for one captured layer or overwrite option.</summary>
    /// <param name="value">The option captured before destination picking.</param><returns>A yes or no expression.</returns>
    private static DocumentText ExportBoolean(bool value) => DocumentText.Resource(value ? "Levels.Export.Yes" : "Levels.Export.No");
}
