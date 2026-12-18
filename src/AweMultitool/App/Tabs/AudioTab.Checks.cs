using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Audio;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AweMultitool;

/// <summary>Connects shared bank and leaf checks to exact audio occurrences without changing playback focus.</summary>
public sealed partial class AudioTab
{
    private AudioCheckSelection? _checks;

    /// <summary>Whether checked actions still address this pane's current, uncanceled source catalog.</summary>
    private bool HasCurrentChecks => !_disposed && _checks is { } checks &&
        !checks.Snapshot.CancellationToken.IsCancellationRequested && _folder?.IsCurrent(checks.Snapshot) == true;

    /// <summary>Checks the exact retained bank and selection owner before reading or changing export rules.</summary>
    /// <param name="group">The bank presentation captured by a check callback.</param>
    /// <param name="checks">The selection owner captured when the presentation was bound.</param>
    /// <returns>Whether the same bank still belongs to the current, uncanceled source catalog.</returns>
    private bool IsCurrentCheckGroup(AudioContainerRow group, AudioCheckSelection checks) =>
        ReferenceEquals(_checks, checks) && HasCurrentChecks &&
        _groupRows.TryGetValue(group.Presentation, out var current) && ReferenceEquals(current, group);

    /// <summary>Binds the retained bank header, live rows and newly recovered rows to the current selection owner.</summary>
    /// <param name="group">The current bank whose row handles have already been registered.</param>
    private void BindAudioChecks(AudioContainerRow group)
    {
        if (_checks is not { } checks) return;
        group.Presentation.BindExportGroupCheck(
            () => IsCurrentCheckGroup(group, checks) ? checks.GetState(group.Source) : false,
            value =>
            {
                if (!IsCurrentCheckGroup(group, checks)) return;
                checks.SetChecked(group.Source, value);
                RefreshAudioChecks();
            });
        foreach (var item in group.Items)
        {
            item.ArtworkSnapshot = checks.Snapshot;
            item.BindExportCheck(
                () => IsCurrentCheckGroup(group, checks) &&
                    checks.Contains(group.Source, item.Reference) && checks.IsChecked(group.Source, item.Reference),
                value =>
                {
                    if (!IsCurrentCheckGroup(group, checks) ||
                        !checks.Contains(group.Source, item.Reference)) return;
                    checks.SetChecked(group.Source, item.Reference, value);
                    RefreshAudioChecks();
                });
        }
    }

    /// <summary>Refreshes adapter bindings and the complete checked count without mutating gallery focus or visibility.</summary>
    private void RefreshAudioChecks()
    {
        var current = HasCurrentChecks;
        foreach (var group in _all)
        {
            group.Presentation.CanCheck = current;
            group.Presentation.RefreshExportCheck();
            foreach (var item in group.Items) item.RefreshExportCheck();
        }
        var count = current ? _checks!.SelectedCount : 0;
        ExportCheckedButton.IsEnabled = count > 0 && !_exportActions.IsBusy;
        ClearChecksButton.IsEnabled = current && _all.Count > 0;
        UiText.Bind(SearchToolbar.Results.CheckedStatus, TextBlock.TextProperty, "AudioBrowser.CheckedCount", count);
        RefreshSelectVisible();
    }

    /// <summary>The sounds the list shows now, with their banks.</summary>
    private IEnumerable<(AudioSource Source, AudioRef Reference)> VisibleSounds() =>
        _groups.VisibleItems.SelectMany(presentation =>
        {
            var group = _groupRows[presentation];
            return group.Filter.VisibleItems.Select(item => (group.Source, item.Reference));
        });

    /// <summary>Shows whether none, some or all of the shown sounds are checked.</summary>
    private void RefreshSelectVisible()
    {
        var box = SearchToolbar.Results.SelectVisible;
        int shown = 0, on = 0;
        if (HasCurrentChecks)
        {
            foreach (var (source, reference) in VisibleSounds())
            {
                shown++;
                if (_checks!.IsChecked(source, reference)) on++;
            }
        }
        box.IsChecked = on == 0 ? false : on == shown ? true : null;
        box.IsEnabled = !_disposed && shown > 0;
    }

    /// <summary>Checks the shown sounds, or clears them when all are checked; hidden checks and playback stay.</summary>
    /// <param name="sender">The results' Select visible box.</param>
    /// <param name="args">The native command activation.</param>
    private void CheckVisible_Click(object sender, RoutedEventArgs args)
    {
        if (!HasCurrentChecks)
        {
            RefreshSelectVisible();
            return;
        }
        var visible = VisibleSounds().ToArray();
        var check = !visible.All(sound => _checks!.IsChecked(sound.Source, sound.Reference));
        _checks!.SetChecked(visible, check);
        RefreshAudioChecks();
    }

    /// <summary>Clears both visible and hidden bank/occurrence rules without changing the selected preview.</summary>
    /// <param name="sender">The browser's clear-checks command.</param>
    /// <param name="args">The native command activation.</param>
    private void ClearChecks_Click(object sender, RoutedEventArgs args)
    {
        if (!HasCurrentChecks) return;
        _checks!.Clear();
        RefreshAudioChecks();
    }

    /// <summary>Captures exact checked occurrences before the picker and retains their source throughout the export job.</summary>
    /// <param name="sender">The explicit checked-export command, separate from selected-sound export.</param>
    /// <param name="args">The native command activation.</param>
    private async void ExportChecked_Click(object sender, RoutedEventArgs args)
    {
        if (_disposed || Workflow.IsClosing || _exportActions.IsBusy) return;
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            if (!HasCurrentChecks) return;
            var checks = _checks!;
            var items = checks.CaptureSelected();
            await RunAudioExportAsync(items, status, checks.Snapshot);
        }
        catch (OperationCanceledException) when (!HasCurrentChecks)
        {
            // The retired catalog no longer owns status or an admissible checked export.
            return;
        }
        catch (Exception error) when (!_disposed) { status.ReportFailure(nameof(AudioTab), error); }
    }
}
