// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Presentation.Maps;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Worlds;
using Slfx77.Multitool.WinUI.Documents;

namespace AweMultitool;

/// <summary>Presents original chapter indexes and routes their resolved scene links to Maps.</summary>
internal sealed class AweWorldChapterPane : IAsyncDisposable
{
    private readonly Button _chapterButton = new() { Visibility = Visibility.Collapsed };
    private readonly ComboBox _chapterPicker = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StructuredDetailsView _chapterDetails = new() { Height = 305 };
    private readonly TextBlock _chapterFailures = new() { TextWrapping = TextWrapping.Wrap, MaxHeight = 90 };
    private readonly Flyout _chapterFlyout = new();
    private readonly AweWorldMapExportPanel _chapterExport;
    private readonly WindowWorkflowContext _context;
    private readonly Func<WorldEntry, CancellationToken, Task<bool>> _openScene;
    private AweWorldSource? _source;

    internal AweWorldChapterPane(WindowWorkflowContext context, Func<WorldEntry, CancellationToken, Task<bool>> openScene)
    {
        _context = context;
        _openScene = openScene;
        _chapterExport = new AweWorldMapExportPanel(context);
        var localization = context.Window.Localization;
        localization.Bind(_chapterButton, ContentControl.ContentProperty, "Maps.ChapterIndexes");
        localization.Bind(_chapterPicker, AutomationProperties.NameProperty, "Maps.ChapterIndexes");
        AutomationProperties.SetAutomationId(_chapterButton, "Maps.Chapters.Open");
        AutomationProperties.SetAutomationId(_chapterPicker, "Maps.Chapters.Index");
        AutomationProperties.SetAutomationId(_chapterDetails, "Maps.Chapters.Details");
        var failurePanel = new Expander { Content = _chapterFailures };
        localization.Bind(failurePanel, Expander.HeaderProperty, "Scenes.ChapterFailures");
        _chapterFailures.RegisterPropertyChangedCallback(TextBlock.TextProperty,
            (_, _) => failurePanel.Visibility = _chapterFailures.Text.Length == 0
                ? Visibility.Collapsed : Visibility.Visible);
        failurePanel.Visibility = Visibility.Collapsed;
        var export = new Expander { Content = _chapterExport.View };
        localization.Bind(export, Expander.HeaderProperty, "Maps.ChapterExport");
        _chapterFlyout.Content = new StackPanel
        {
            MaxWidth = 520,
            Spacing = 8,
            Children = { _chapterPicker, _chapterDetails, failurePanel, export }
        };
        _chapterButton.Click += OnOpenChapters;
        _chapterPicker.SelectionChanged += OnChapterChanged;
        _chapterFlyout.Closed += OnChaptersClosed;
    }

    internal FrameworkElement View => _chapterButton;

    internal void Follow(AweWorldSource? source)
    {
        _source = source;
        _chapterFlyout.Hide();
        _chapterDetails.Clear();
        _chapterPicker.Items.Clear();
        var catalog = source?.Catalog;
        if (catalog is not null)
        {
            foreach (var chapter in catalog.Chapters)
            {
                _chapterPicker.Items.Add(new ComboBoxItem
                {
                    Tag = chapter,
                    Content = Path.GetRelativePath(source!.Root, chapter.Path)
                });
            }
        }
        _chapterFailures.Text = string.Join(Environment.NewLine, (catalog?.ChapterFailures ?? [])
            .Select(static failure => $"{failure.Path}: {failure.Message}"));
        _chapterButton.Visibility = (_chapterPicker.Items.Count > 0 || _chapterFailures.Text.Length > 0)
            ? Visibility.Visible : Visibility.Collapsed;
        _chapterPicker.Visibility = _chapterPicker.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _chapterDetails.Visibility = _chapterPicker.Visibility;
    }

    private void OnOpenChapters(object sender, RoutedEventArgs args)
    {
        _chapterDetails.SetPresentationActive(true);
        if (_chapterPicker.SelectedIndex < 0 && _chapterPicker.Items.Count > 0)
            _chapterPicker.SelectedIndex = 0;
        _chapterFlyout.ShowAt(_chapterButton);
    }

    private void OnChaptersClosed(object? sender, object args) => _chapterDetails.SetPresentationActive(false);

    private void OnChapterChanged(object sender, SelectionChangedEventArgs args)
    {
        _chapterDetails.Clear();
        var source = _source;
        var chapter = (_chapterPicker.SelectedItem as ComboBoxItem)?.Tag as ChapterSource;
        _chapterExport.Follow(source, chapter);
        if (chapter is not null && source?.Catalog?.ChapterLinks is { } links)
            _chapterDetails.SetDocument(links.File(chapter), OpenChapterScene, sourceCancellation: source.Snapshot.CancellationToken);
    }

    private async void OpenChapterScene(InspectionTarget target)
    {
        var source = _source;
        if (source is null || !_context.Workspace.Session.IsCurrent(source.Snapshot) ||
            source.Catalog is not { ChapterLinks: { } links } catalog ||
            !links.TryResolveScene(target, out var scene) || catalog.EntryForScene(scene!) is not { } entry) return;
        _chapterFlyout.Hide();
        try { await _openScene(entry, source.Snapshot.CancellationToken); }
        catch (OperationCanceledException) { }
        catch (Exception failure) { _context.Window.ReportFailure(nameof(AweWorldChapterPane), failure); }
    }

    public async ValueTask DisposeAsync()
    {
        _chapterButton.Click -= OnOpenChapters;
        _chapterPicker.SelectionChanged -= OnChapterChanged;
        _chapterFlyout.Closed -= OnChaptersClosed;
        _chapterFlyout.Hide();
        _chapterDetails.Dispose();
        await _chapterExport.DisposeAsync();
        _source = null;
    }
}
