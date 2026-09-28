using System.ComponentModel;
using AweMultitool.Core.Browsing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.WinUI.Browsing;

namespace AweMultitool;

/// <summary>Connects shared bank and leaf checks to exact audio occurrences without changing playback focus.</summary>
public sealed partial class AudioTab
{
    private AudioCheckSelection? _checks;
    private bool _updatingChecks;

    /// <summary>Whether checked actions still address this pane's current, uncanceled source catalog.</summary>
    private bool HasCurrentChecks => !_disposed && _checks is { } checks &&
        !checks.Snapshot.CancellationToken.IsCancellationRequested && _folder?.IsCurrent(checks.Snapshot) == true;

    /// <summary>Binds retained live and newly recovered rows to the current selection owner.</summary>
    /// <param name="group">The current bank whose row handles have already been registered.</param>
    private void BindAudioChecks(AudioContainerRow group)
    {
        if (_checks is not { } checks) return;
        foreach (var item in group.Items)
        {
            item.ArtworkSnapshot = checks.Snapshot;
            item.BindExportCheck(
                () => ReferenceEquals(_checks, checks) && HasCurrentChecks &&
                    checks.Contains(group.Source, item.Reference) && checks.IsChecked(group.Source, item.Reference),
                value =>
                {
                    if (!ReferenceEquals(_checks, checks) || !HasCurrentChecks ||
                        !checks.Contains(group.Source, item.Reference)) return;
                    checks.SetChecked(group.Source, item.Reference, value);
                    RefreshAudioChecks();
                });
        }
    }

    /// <summary>Applies a bank checkbox to every known and subsequently discovered sound in that bank.</summary>
    /// <param name="sender">The retained shared header, independent of its expansion button.</param>
    /// <param name="args">The changed native header property.</param>
    private void OnBankCheckChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_updatingChecks || args.PropertyName != nameof(ThumbnailGroup.IsChecked) || !HasCurrentChecks ||
            sender is not ThumbnailGroup presentation || !_groupRows.TryGetValue(presentation, out var group) ||
            presentation.IsChecked is not { } value) return;
        _checks!.SetChecked(group.Source, value);
        RefreshAudioChecks();
    }

    /// <summary>Refreshes adapter bindings and the complete checked count without mutating gallery focus or visibility.</summary>
    private void RefreshAudioChecks()
    {
        var current = HasCurrentChecks;
        _updatingChecks = true;
        try
        {
            foreach (var group in _all)
            {
                group.Presentation.CanCheck = current;
                group.Presentation.IsChecked = current ? _checks!.GetState(group.Source) : false;
                foreach (var item in group.Items) item.RefreshExportCheck();
            }
        }
        finally { _updatingChecks = false; }
        var count = current ? _checks!.SelectedCount : 0;
        ExportCheckedButton.IsEnabled = count > 0;
        ClearChecksButton.IsEnabled = current && _all.Count > 0;
        if (count == 0) UiText.Bind(CheckedSummary, TextBlock.TextProperty, "AudioBrowser.NoChecked");
        else UiText.Bind(CheckedSummary, TextBlock.TextProperty, "AudioBrowser.CheckedCount", count);
    }

    /// <summary>Checks the visible sound rows without replacing hidden checks or starting preview playback.</summary>
    /// <param name="sender">The browser's check-visible command.</param>
    /// <param name="args">The native command activation.</param>
    private void CheckVisible_Click(object sender, RoutedEventArgs args)
    {
        if (!HasCurrentChecks) return;
        var visible = _groups.VisibleItems.SelectMany(presentation =>
        {
            var group = _groupRows[presentation];
            return group.Filter.VisibleItems.Select(item => (Source: group.Source, Reference: item.Reference));
        });
        _checks!.SetChecked(visible, true);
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
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            if (!HasCurrentChecks) return;
            await using var lease = _folder?.AcquireCurrent();
            if (lease is null || !ReferenceEquals(lease.Snapshot, _checks!.Snapshot)) return;
            var items = _checks.CaptureSelected();
            await ExportAsync(items, lease.Snapshot);
        }
        catch (OperationCanceledException) when (!HasCurrentChecks)
        {
            // The retired catalog no longer owns status or an admissible checked export.
            return;
        }
        catch (Exception error) { status.ReportFailure(nameof(AudioTab), error); }
    }
}
