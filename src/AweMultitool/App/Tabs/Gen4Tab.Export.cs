using Slfx77.Multitool.WinUI.Operations;
using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Browsing;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool;

public sealed partial class Gen4Tab
{
    /// <summary>Retains an explicitly chosen output folder without starting an export.</summary>
    /// <param name="sender">The shared destination input.</param><param name="e">The browse command.</param>
    private async void ExportDestination_BrowseRequested(object sender, RoutedEventArgs e)
    {
        if (_disposed || _workflowContext is not { IsClosing: false } context) return;
        try
        {
            await Track(async () =>
            {
                await ExportDestination.PickAsync(() => context.Window.PickFolderAsync(),
                    () => !_disposed && !context.IsClosing);
            });
        }
        catch (Exception error)
        {
            if (!_disposed && !context.IsClosing) context.Window.ReportFailure(nameof(Gen4Tab), error);
        }
    }

    /// <summary>Captures a selected level, format and source before opening the export destination picker.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_mapSource is not { } snapshot || !CanExportSource(snapshot, _catalogGeneration)) return;
        var generation = _catalogGeneration;
        var format = ExportFormat;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureSourceStatus(snapshot),
            () => CanExportSource(snapshot, generation));
        try
        {
            if (_selected is not { } entry || !IsExportable(entry, format))
            {
                return;
            }

            var folder = await ExportDestination.CaptureAsync(() => Workflow.Window.PickFolderAsync(),
                () => CanExportSource(snapshot, generation));
            if (folder is not null && CanExportSource(snapshot, generation))
            {
                await ExportAsync([entry], folder, format, snapshot, generation, status);
            }
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(Gen4Tab), ex);
        }
    }

    /// <summary>Captures eligible levels and the output format before opening the destination picker.</summary>
    /// <param name="sender">The existing workflow export action.</param>
    /// <param name="e">The native activation event.</param>
    private async void ExportAll_Click(object sender, RoutedEventArgs e)
    {
        if (_mapSource is not { } snapshot || !CanExportSource(snapshot, _catalogGeneration)) return;
        var generation = _catalogGeneration;
        var format = ExportFormat;
        var status = WindowWorkflowContext.CaptureStatus(Workflow.CaptureSourceStatus(snapshot),
            () => CanExportSource(snapshot, generation));
        try
        {
            var entries = _entries.Where(entry => IsExportable(entry, format)).ToList();
            if (entries.Count == 0)
            {
                return;
            }

            var folder = await ExportDestination.CaptureAsync(() => Workflow.Window.PickFolderAsync(),
                () => CanExportSource(snapshot, generation));
            if (folder is not null && CanExportSource(snapshot, generation))
            {
                await ExportAsync(entries, folder, format, snapshot, generation, status);
            }
        }
        catch (Exception ex)
        {
            status.ReportFailure(nameof(Gen4Tab), ex);
        }
    }

    /// <summary>Retains the captured source through the shared job and presents completion only for the current export.</summary>
    /// <param name="entries">Level entries captured by the initiating workflow action.</param>
    /// <param name="folder">The independently selected output folder.</param>
    /// <param name="format">The format chosen before the picker opened, independent of later control changes.</param>
    /// <param name="snapshot">The original catalog source whose lease survives processing.</param>
    /// <param name="generation">The catalog revision that supplied the captured entries.</param>
    /// <param name="status">The initiating source's status service, without recapturing a replacement source.</param>
    /// <returns>Completion after export and restoration of the existing workflow controls.</returns>
    private async Task ExportAsync(IReadOnlyList<Gen4LevelEntry> entries, string folder,
        SceneExportFormat format, BrowserSnapshot snapshot, long generation,
        Slfx77.Multitool.WinUI.Workflows.IWindowWorkflowServices status)
    {
        if (!CanExportSource(snapshot, generation)) return;
        var export = _export ?? throw new InvalidOperationException("The grid export presenter has not been bound to its window.");
        var revision = ++_exportRevision;
        status = WindowWorkflowContext.CaptureStatus(status, () => !_disposed && revision == _exportRevision);
        BrowserLease? inputOwner = snapshot.AcquireLease();
        _exportUiActive = true;
        try
        {
            ExportSelectedButton.IsEnabled = false;
            ExportAllButton.IsEnabled = false;
            if (_disposed || revision != _exportRevision) return;
            var requests = entries.Select(entry => new Gen4LevelExportRequest(entry.Path, folder, entry.RelativePath, format));
            var execution = export.RunAsync(new SequentialOperationRequest<Gen4LevelExportRequest, OperationAttempt<bool>>(requests),
                RecoverableExportStatus.Create<Gen4LevelExportRequest, bool>(static written => written,
                    static request => request.RelativePath),
                inputOwner: inputOwner, cancellationToken: snapshot.CancellationToken);
            inputOwner = null;
            var presentation = await execution;
            if (_disposed || Workflow.IsClosing) return;
            presentation.ThrowIfUnreportedFailure(static error =>
                error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException);
            if (revision == _exportRevision) status.SetStatus(ExportStatus.Text);
        }
        catch (Exception error)
        {
            status.ReportFailure(nameof(Gen4Tab), error);
        }
        finally
        {
            if (inputOwner is not null) await inputOwner.DisposeAsync();
            if (!_disposed && !Workflow.IsClosing && revision == _exportRevision)
            {
                _exportUiActive = false;
                RefreshExportAvailability();
            }
        }
    }

    /// <summary>Gets the invariant format tag while localized captions can change without resetting the selection.</summary>
    private SceneExportFormat ExportFormat => (ExportFormatBox.SelectedItem as ComboBoxItem)?.Tag switch
    {
        "Text" => SceneExportFormat.Text,
        "Json" => SceneExportFormat.Json,
        _ => SceneExportFormat.Png
    };

    /// <summary>Updates retained export actions when the selected representation changes.</summary>
    /// <param name="sender">The native format picker.</param>
    /// <param name="e">The selection event, including initialization before the pane is constructed.</param>
    private void ExportFormat_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_constructed || _disposed) return;
        RefreshExportAvailability();
    }

    /// <summary>Keeps PNG eligibility and its captions while enabling metadata for levels without a marked grid.</summary>
    private void RefreshExportAvailability()
    {
        if (_disposed) return;
        var format = ExportFormat;
        ExportSelectedButton.IsEnabled = !_exportUiActive && _selected is { } entry && IsExportable(entry, format);
        ExportAllButton.IsEnabled = !_exportUiActive && _entries.Any(item => IsExportable(item, format));
        UiText.Bind(ExportSelectedButton, Button.ContentProperty, format == SceneExportFormat.Png
            ? "Gui.Gen4Tab.ExportSelectedButton.Content" : "Gen4.ExportSelectedMetadata");
        UiText.Bind(ExportAllButton, Button.ContentProperty, format == SceneExportFormat.Png
            ? "Gui.Gen4Tab.ExportAllButton.Content" : "Gen4.ExportAllMetadata");
    }

    /// <summary>Determines whether the selected representation applies to a captured level.</summary>
    /// <param name="entry">The original level metadata from the source catalog.</param>
    /// <param name="format">The representation captured by the action.</param>
    /// <returns>Metadata always applies; PNG requires the existing marked-grid flag.</returns>
    private static bool IsExportable(Gen4LevelEntry entry, SceneExportFormat format) =>
        format != SceneExportFormat.Png || entry.HasWalkGrid;

    /// <summary>Rejects picker results after source replacement, catalog reload or window retirement.</summary>
    /// <param name="snapshot">The source captured before the destination picker.</param>
    /// <param name="generation">Its catalog revision, independent of format or selection changes.</param>
    /// <returns>Whether the captured source can still admit a job.</returns>
    private bool CanExportSource(BrowserSnapshot snapshot, long generation) =>
        !_disposed && !Workflow.IsClosing && _root is not null && generation == _catalogGeneration &&
        ReferenceEquals(_mapSource, snapshot) && Workflow.Workspace.Session.IsCurrent(snapshot);

    /// <summary>Requests cancellation without releasing admitted inputs or hiding terminal accounting early.</summary>
    /// <param name="sender">The existing cancel button.</param>
    /// <param name="e">The native activation event.</param>
    private void CancelExport_Click(object sender, RoutedEventArgs e) => _export?.Cancel();
}
