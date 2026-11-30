// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Concurrency;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;

namespace AweMultitool;

/// <summary>Adapts explicit Granny source choices to the existing Files preparation and shared native animation controls.</summary>
public sealed partial class ArchiveTab
{
    private static readonly IReadOnlyDictionary<string, string> NoModelAnimationOptions = ModelOptionBag.Copy(null);
    private readonly Grid _modelAnimationPanel = new() { ColumnSpacing = 8, RowSpacing = 4, Visibility = Visibility.Collapsed };
    private readonly ComboBox _modelAnimationMode = new() { MinWidth = 0, MaxWidth = 210, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly AutoSuggestBox _modelAnimationSearch = new()
    {
        MinWidth = 0,
        Visibility = Visibility.Collapsed,
        TextMemberPath = nameof(ArchiveAnimationCandidate.DisplayName),
        DisplayMemberPath = nameof(ArchiveAnimationCandidate.DisplayName)
    };
    private readonly TextBlock _modelAnimationHint = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private ArchiveCatalogEntry? _modelAnimationEntry;
    private BrowserSnapshot? _modelAnimationSnapshot;
    private ArchiveCatalogEntry? _modelAnimationSource;
    private string? _modelAnimationFormat;
    private IReadOnlyDictionary<string, string> _modelReaderOptions = NoModelAnimationOptions;
    private NativeSceneCameraState? _modelAnimationCamera;
    private bool _settingModelAnimation;
    private readonly LatestOnlyJob _modelAnimationSearchJob = new(maximumConcurrency: 1);

    /// <summary>Creates contextual native source controls; shared transport still owns clip selection and playback.</summary>
    private void InitializeModelAnimationControls()
    {
        _modelAnimationPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _modelAnimationPanel.ColumnDefinitions.Add(new ColumnDefinition());
        _modelAnimationPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _modelAnimationPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        AutomationProperties.SetAutomationId(_modelAnimationPanel, "Archive.Animation");
        AutomationProperties.SetAutomationId(_modelAnimationMode, "Archive.Animation.Mode");
        AutomationProperties.SetAutomationId(_modelAnimationSearch, "Archive.Animation.Source");
        UiText.Bind(_modelAnimationMode, AutomationProperties.NameProperty, "Archive.Animation.Label");
        UiText.Bind(_modelAnimationSearch, AutomationProperties.NameProperty, "Archive.Animation.Search");
        UiText.Bind(_modelAnimationSearch, AutoSuggestBox.PlaceholderTextProperty, "Archive.Animation.Search");
        UiText.Bind(_modelAnimationSearch, AutomationProperties.HelpTextProperty, "Archive.Animation.ChooseNote");
        UiText.Bind(_modelAnimationSearch, ToolTipService.ToolTipProperty, "Archive.Animation.ChooseNote");
        foreach (var key in new[] { "Models.Animation.BindPose", "Archive.Animation.Own", "Archive.Animation.Other" })
        {
            var item = new ComboBoxItem();
            AutomationProperties.SetAutomationId(item, key);
            _modelAnimationMode.Items.Add(item);
            // BindChoice is installed after the existing window localization owner is available.
            item.Tag = key;
        }
        _modelAnimationMode.SelectedIndex = 0;
        _modelAnimationMode.SelectionChanged += OnModelAnimationModeChanged;
        _modelAnimationSearch.TextChanged += OnModelAnimationSearchChanged;
        _modelAnimationSearch.QuerySubmitted += OnModelAnimationSubmitted;
        _modelAnimationPanel.Children.Add(_modelAnimationMode);
        Grid.SetColumn(_modelAnimationSearch, 1);
        _modelAnimationPanel.Children.Add(_modelAnimationSearch);
        Grid.SetRow(_modelAnimationHint, 1);
        Grid.SetColumnSpan(_modelAnimationHint, 2);
        _modelAnimationPanel.Children.Add(_modelAnimationHint);
    }

    /// <summary>Binds unopened native options through the existing live localization implementation.</summary>
    private void BindModelAnimationControls()
    {
        foreach (ComboBoxItem item in _modelAnimationMode.Items)
            Workflow.Window.Localization.BindChoice(item, (string)item.Tag);
    }

    /// <summary>Resets source choices only when original focus or source generation changes.</summary>
    /// <param name="entry">The new original focused record, or null when its source retires.</param>
    /// <param name="snapshot">The existing window generation, without acquiring another source owner.</param>
    private void SetModelAnimationContext(ArchiveCatalogEntry? entry, BrowserSnapshot? snapshot)
    {
        if (ReferenceEquals(entry, _modelAnimationEntry) && ReferenceEquals(snapshot, _modelAnimationSnapshot)) return;
        _modelAnimationSearchJob.Cancel();
        _modelAnimationEntry = entry;
        _modelAnimationSnapshot = snapshot;
        _modelAnimationSource = null;
        _modelAnimationFormat = null;
        _modelAnimationCamera = null;
        _modelReaderOptions = NoModelAnimationOptions;
        _settingModelAnimation = true;
        try
        {
            _modelAnimationMode.SelectedIndex = 0;
            _modelAnimationSearch.Text = string.Empty;
            _modelAnimationSearch.ItemsSource = null;
            _modelAnimationSearch.IsSuggestionListOpen = false;
            _modelAnimationSearch.Visibility = _modelAnimationHint.Visibility = Visibility.Collapsed;
            _modelAnimationPanel.Visibility = Visibility.Collapsed;
        }
        finally { _settingModelAnimation = false; }
    }

    /// <summary>Exposes Granny-only options after the existing reader has identified the actual source format.</summary>
    /// <param name="sourceFormat">The normalized document's invariant reader identifier.</param>
    private void ShowModelAnimationControls(string? sourceFormat)
    {
        _modelAnimationFormat = sourceFormat;
        _modelAnimationPanel.Visibility = ArchiveModelAnimationOptions.IsApplicable(sourceFormat)
            && _previewMode.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Captures the current camera before an explicit same-model animation recomposition.</summary>
    /// <param name="preserve">Whether the request changes only model animation options.</param>
    /// <returns>The last admitted same-model camera, including across rapid pending choices.</returns>
    private NativeSceneCameraState? CaptureModelAnimationCamera(bool preserve)
    {
        _modelAnimationCamera = preserve ? _nativeModelPresenter?.CaptureCameraState() ?? _modelAnimationCamera : null;
        return _modelAnimationCamera;
    }

    /// <summary>Applies a deliberate rest/own/external source choice without guessing an adjacent animation file.</summary>
    /// <param name="sender">The retained source-mode selector.</param><param name="args">The committed native selection event.</param>
    private void OnModelAnimationModeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_settingModelAnimation || _disposed || _modelAnimationEntry is not { } entry ||
            !ReferenceEquals(entry, _focused) || _modelAnimationSnapshot is not { } snapshot ||
            !ReferenceEquals(snapshot, CurrentSelectionSnapshot())) return;
        var external = _modelAnimationMode.SelectedIndex == 2;
        _modelAnimationSearch.Visibility = external ? Visibility.Visible : Visibility.Collapsed;
        _modelAnimationHint.Visibility = Visibility.Collapsed;
        _modelAnimationSearch.IsSuggestionListOpen = false;
        if (external)
        {
            RefreshModelAnimationSuggestions();
            if (_modelAnimationSource is not { } source) return;
            ApplyModelAnimationSource(source);
            return;
        }
        _modelReaderOptions = _modelAnimationMode.SelectedIndex == 1 ? ArchiveModelAnimationOptions.Own() : NoModelAnimationOptions;
        Track(PreviewAsync(entry, preserveModelCamera: true));
    }

    /// <summary>Filters captured metadata only; typing never opens a candidate or alters playback.</summary>
    /// <param name="sender">The existing native search box.</param><param name="args">Distinguishes typing from committed suggestion text.</param>
    private void OnModelAnimationSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (!_settingModelAnimation && !_disposed && args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            RefreshModelAnimationSuggestions();
    }

    /// <summary>Supplies at most fifty original occurrences with an explicit truncated-result hint.</summary>
    private void RefreshModelAnimationSuggestions()
        => Track(UpdateModelAnimationSuggestionsAsync());

    /// <summary>Searches bounded source metadata on the shared latest-only worker and rejects stale text or source results.</summary>
    /// <returns>Completion after the current result is published or obsolete work is canceled.</returns>
    private async Task UpdateModelAnimationSuggestionsAsync()
    {
        if (_source is not { } source || _modelAnimationFormat is not { } format ||
            _modelAnimationSnapshot is not { } snapshot || !ReferenceEquals(snapshot, CurrentSelectionSnapshot())) return;
        var query = _modelAnimationSearch.Text;
        var entry = _modelAnimationEntry;
        try
        {
            await _modelAnimationSearchJob.RunAsync(token =>
                ArchiveModelAnimationOptions.FindCandidates(source, format, query, 51, token), candidates =>
            {
                if (_disposed || !ReferenceEquals(source, _source) || !ReferenceEquals(entry, _modelAnimationEntry) ||
                    !ReferenceEquals(snapshot, CurrentSelectionSnapshot()) || _modelAnimationSearch.Text != query ||
                    _modelAnimationMode.SelectedIndex != 2) return;
                _modelAnimationSearch.ItemsSource = candidates.Take(50).Select(static candidate => new ArchiveAnimationCandidate(candidate)).ToArray();
                _modelAnimationHint.Visibility = candidates.Count > 50 ? Visibility.Visible : Visibility.Collapsed;
                UiText.Bind(_modelAnimationHint, TextBlock.TextProperty, "Archive.Animation.Refine");
            }, snapshot.CancellationToken);
        }
        catch (OperationCanceledException) when (snapshot.CancellationToken.IsCancellationRequested)
        {
            // Retired source results have no remaining presentation owner.
        }
        catch (Exception failure)
        {
            if (_disposed || !ReferenceEquals(snapshot, CurrentSelectionSnapshot()) ||
                !ReferenceEquals(entry, _modelAnimationEntry) || _modelAnimationSearch.Text != query) return;
            _modelAnimationSearch.ItemsSource = null;
            _modelAnimationHint.Visibility = Visibility.Visible;
            UiText.SetValue(_modelAnimationHint, TextBlock.TextProperty, failure.Message);
        }
    }

    /// <summary>Accepts only an exact listed occurrence; typed paths never grant authority to open another source.</summary>
    /// <param name="sender">The retained native source search.</param><param name="args">The original suggestion selected by click or keyboard.</param>
    private void OnModelAnimationSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (_disposed || _settingModelAnimation || _modelAnimationMode.SelectedIndex != 2) return;
        if (args.ChosenSuggestion is ArchiveAnimationCandidate candidate) ApplyModelAnimationSource(candidate.Entry);
        else
        {
            _modelAnimationHint.Visibility = Visibility.Visible;
            UiText.Bind(_modelAnimationHint, TextBlock.TextProperty, "Archive.Animation.SelectSuggestion");
        }
    }

    /// <summary>Snapshots exact source/occurrence options before starting the normal cancellable preview operation.</summary>
    /// <param name="source">The chosen original animation record; its bytes are validated by the existing reader.</param>
    private void ApplyModelAnimationSource(ArchiveCatalogEntry source)
    {
        if (_source is not { } catalog || _modelAnimationEntry is not { } entry ||
            !ReferenceEquals(entry, _focused) || _modelAnimationSnapshot is not { } snapshot ||
            !ReferenceEquals(snapshot, CurrentSelectionSnapshot())) return;
        try
        {
            _modelReaderOptions = ArchiveModelAnimationOptions.FromSource(catalog, source.Reference, snapshot.CancellationToken);
            _modelAnimationSource = source;
            _modelAnimationHint.Visibility = Visibility.Collapsed;
            _modelAnimationSearch.IsSuggestionListOpen = false;
            Track(PreviewAsync(entry, preserveModelCamera: true));
        }
        catch (OperationCanceledException) when (snapshot.CancellationToken.IsCancellationRequested)
        {
            // Source replacement cancels this choice before a preview can adopt it.
        }
        catch (Exception failure)
        {
            _modelAnimationHint.Visibility = Visibility.Visible;
            UiText.SetValue(_modelAnimationHint, TextBlock.TextProperty, failure.Message);
        }
    }

    /// <summary>Closes transient source controls when their owning preview is hidden or retired.</summary>
    private void DismissModelAnimationControls()
    {
        _modelAnimationSearchJob.Cancel();
        _modelAnimationSearch.IsSuggestionListOpen = false;
        _modelAnimationMode.IsDropDownOpen = false;
        _modelAnimationPanel.Visibility = Visibility.Collapsed;
    }
}
