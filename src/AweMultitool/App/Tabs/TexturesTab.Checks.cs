using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.WinUI.Controls;

namespace AweMultitool;

/// <summary>Connects source and gallery checks to the shared catalog without changing preview focus.</summary>
public sealed partial class TexturesTab
{
    private CanvasCheckSelection? _checks;
    private CanvasSource? _galleryCheckSource;
    private CancellationTokenRegistration _checkRetirement;

    /// <summary>Whether check commands still refer to this pane's exact current source opening.</summary>
    private bool HasCurrentChecks => !_disposed && _checks is { } checks &&
        !checks.Snapshot.CancellationToken.IsCancellationRequested && _folder?.IsCurrent(checks.Snapshot) == true;

    /// <summary>Creates a catalog adapter and retires its check bindings when the window replaces the source.</summary>
    /// <param name="snapshot">The source that supplied the current container and loose-file catalog.</param>
    private void InitializeTextureChecks(BrowserSnapshot snapshot)
    {
        var checks = new CanvasCheckSelection(snapshot, _catalogue);
        _checks = checks;
        _checkRetirement = snapshot.CancellationToken.Register(() => DispatcherQueue.TryEnqueue(() =>
        {
            if (!_disposed && ReferenceEquals(_checks, checks)) ResetTextureChecks();
        }));
        RefreshTextureChecks();
    }

    /// <summary>Releases callbacks from old gallery tiles while retaining their source's selection rules.</summary>
    private void DetachGalleryChecks()
    {
        foreach (var item in _items) item.ClearExportCheck();
        _galleryCheckSource = null;
    }

    /// <summary>Retires the entire catalog's bindings without modifying previews or already admitted exports.</summary>
    private void ResetTextureChecks()
    {
        _checkRetirement.Dispose();
        DetachGalleryChecks();
        _checks = null;
        foreach (var row in _sources.OfType<CanvasSourceRow>()) row.RefreshExportCheck(false, false);
        ExportCheckedButton.IsEnabled = false;
        ClearChecksButton.IsEnabled = false;
        SearchToolbar.Results.SelectVisible.IsEnabled = false;
        SearchToolbar.Results.SelectVisible.IsChecked = false;
        if (!_disposed) UiText.Bind(SearchToolbar.Results.CheckedStatus, TextBlock.TextProperty, "CanvasBrowser.CheckedCount", 0);
    }

    /// <summary>Rebinds refreshed live and recovered handles while preserving recursive rules and exact exclusions.</summary>
    /// <param name="source">The original registered container or loose-file group.</param>
    /// <param name="references">The complete current membership from the newly opened source.</param>
    /// <param name="items">The new native tile adapters, not yet exposed to the gallery.</param>
    private void BindTextureChecks(CanvasSource source, IReadOnlyList<CanvasRef> references,
        IReadOnlyList<CanvasGalleryItem> items)
    {
        if (_checks is not { } checks || !HasCurrentChecks) return;
        checks.SetItems(source, references);
        DetachGalleryChecks();
        _galleryCheckSource = source;
        foreach (var item in items)
        {
            item.BindExportCheck(
                () => ReferenceEquals(_checks, checks) && HasCurrentChecks &&
                    checks.Contains(source, item.Reference) && checks.IsChecked(source, item.Reference),
                value => ChangeTextureChecks(current =>
                {
                    if (!ReferenceEquals(current, checks) || !checks.Contains(source, item.Reference)) return;
                    checks.SetChecked(source, item.Reference, value);
                }));
        }
    }

    /// <summary>Refreshes all group aggregates and the complete checked count without changing filters or preview selection.</summary>
    private void RefreshTextureChecks()
    {
        var current = HasCurrentChecks;
        foreach (var row in _sources.OfType<CanvasSourceRow>())
            row.RefreshExportCheck(current && row.Source is { } source ? _checks!.GetState(source) : false,
                current && row.Source is not null);
        foreach (var item in _items) item.RefreshExportCheck();
        var count = current ? _checks!.SelectedCount : 0;
        RefreshExportAvailability();
        ClearChecksButton.IsEnabled = current && _catalogue.Count > 0;
        UiText.Bind(SearchToolbar.Results.CheckedStatus, TextBlock.TextProperty, "CanvasBrowser.CheckedCount", count);
        var box = SearchToolbar.Results.SelectVisible;
        var on = current && _galleryCheckSource is { } shown
            ? _gallery.Count(item => _checks!.Contains(shown, item.Reference) && _checks.IsChecked(shown, item.Reference))
            : 0;
        box.IsEnabled = current && _galleryCheckSource is not null && _gallery.Count > 0;
        box.IsChecked = on == 0 ? false : on == _gallery.Count ? true : null;
    }

    /// <summary>Applies one native check action under the current source and contains event-handler failures.</summary>
    /// <param name="change">The exact source or occurrence mutation; it does not own scheduling or source lifetime.</param>
    private void ChangeTextureChecks(Action<CanvasCheckSelection> change)
    {
        if (!HasCurrentChecks) return;
        var status = Workflow.CaptureCurrentSourceStatus();
        try
        {
            change(_checks!);
            RefreshTextureChecks();
        }
        catch (OperationCanceledException) when (!HasCurrentChecks) { ResetTextureChecks(); }
        catch (Exception error) { status.ReportFailure(nameof(TexturesTab), error); }
    }

    /// <summary>Applies the initial mixed state while the pane is alive, including the attached null default.</summary>
    /// <param name="sender">The newly loaded or recycled native group checkbox.</param>
    /// <param name="args">The native loaded event.</param>
    private void SourceCheck_Loaded(object sender, RoutedEventArgs args)
    {
        if (_disposed) return;
        if (sender is CheckBox box) box.IsChecked = (bool?)CheckBoxState.GetValue(box);
    }

    /// <summary>Checks a source and its known or later discovered images independently of source-list selection.</summary>
    /// <param name="sender">The native group checkbox with a one-way aggregate binding.</param>
    /// <param name="args">The user activation event.</param>
    private void SourceCheck_Click(object sender, RoutedEventArgs args)
    {
        if (sender is CheckBox { DataContext: CanvasSourceRow { Source: { } source } } box)
            ChangeTextureChecks(checks => checks.SetChecked(source, box.IsChecked == true));
    }

    /// <summary>Checks the shown images, or clears them when all are checked; hidden checks and previews stay.</summary>
    /// <param name="sender">The results' Select visible box.</param>
    /// <param name="args">The native activation event.</param>
    private void CheckVisible_Click(object sender, RoutedEventArgs args)
    {
        if (_galleryCheckSource is { } source && HasCurrentChecks)
        {
            var check = !_gallery.All(item => _checks!.Contains(source, item.Reference) && _checks.IsChecked(source, item.Reference));
            ChangeTextureChecks(checks => checks.SetChecked(_gallery.Select(item => (source, item.Reference)), check));
        }
        else RefreshTextureChecks();
    }

    /// <summary>Clears rules and exclusions across every source, including hidden or temporarily undiscovered images.</summary>
    /// <param name="sender">The clear-checks command.</param>
    /// <param name="args">The native activation event.</param>
    private void ClearChecks_Click(object sender, RoutedEventArgs args) => ChangeTextureChecks(static checks => checks.Clear());

    /// <summary>Captures checked occurrences once each before opening the existing export destination picker.</summary>
    /// <param name="sender">The checked-export command, separate from preview selection.</param>
    /// <param name="args">The native activation event.</param>
    private async void ExportChecked_Click(object sender, RoutedEventArgs args)
    {
        if (!HasCurrentChecks || Workflow.IsClosing || _exportActions.IsBusy) return;
        var status = Workflow.CaptureCurrentSourceStatus();
        try { await RunTextureExportAsync(_checks!.CaptureSelected()); }
        catch (OperationCanceledException) when (!HasCurrentChecks) { ResetTextureChecks(); }
        catch (Exception error) { status.ReportFailure(nameof(TexturesTab), error); }
    }
}
