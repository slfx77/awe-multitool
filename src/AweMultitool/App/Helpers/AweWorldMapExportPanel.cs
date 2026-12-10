using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Presentation.Maps;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.WinUI.Operations;

namespace AweMultitool;

/// <summary>Uses the original scene and walk-grid exporters from the active Shared Maps entry.</summary>
internal sealed class AweWorldMapExportPanel : IAsyncDisposable
{
    private readonly WindowWorkflowContext _context;
    private readonly OutputFolderControl _folder = new();
    private readonly ComboBox _format = new();
    private readonly ComboBoxItem _grids;
    private readonly Button _selected = new();
    private readonly Button _all = new();
    private readonly Button _cancel = new() { Visibility = Visibility.Collapsed };
    private readonly ProgressBar _progress = new() { Visibility = Visibility.Collapsed };
    private AweWorldSource? _source;
    private object? _entry;
    private CancellationTokenSource? _current;
    private Task? _job;
    private bool _disposed;

    internal AweWorldMapExportPanel(WindowWorkflowContext context)
    {
        _context = context;
        var localization = context.Window.Localization;
        _folder.Initialize(localization, "Maps.Export.Destination");
        _folder.BrowseRequested += OnPickFolder;
        AutomationProperties.SetAutomationId(_format, "Maps.Export.Format");
        localization.Bind(_format, ComboBox.HeaderProperty, "Export.SceneFormat.Label");
        localization.Bind(_format, AutomationProperties.NameProperty, "Export.SceneFormat.Label");
        foreach (var format in new[] { SceneExportFormat.Png, SceneExportFormat.Text, SceneExportFormat.Json })
        {
            _format.Items.Add(CreateFormat(format));
        }

        _grids = CreateFormat(SceneExportFormat.Grids);
        _format.SelectedIndex = 0;
        _format.SelectionChanged += OnFormatChanged;
        BindButton(_selected, "Maps.Export.Selected", "Gui.ScenesTab.ExportSelectedButton.Content", OnExport);
        BindButton(_all, "Maps.Export.All", "Gui.ScenesTab.ExportAllButton.Content", OnExport);
        BindButton(_cancel, "Maps.Export.Cancel", "Gui.Gen4Tab.CancelExportButton.Content", OnCancel);
        AutomationProperties.SetAutomationId(_progress, "Maps.Export.Progress");
        View = new StackPanel { Spacing = 8, Children = { _format, _folder, _selected, _all, _cancel, _progress } };
        RefreshCommands();
    }

    internal StackPanel View { get; }
    internal Func<SceneCompositorOptions>? SceneOptions { get; init; }

    internal void Follow(AweWorldSource? source, object? entry)
    {
        _source = source;
        _entry = entry;
        _format.Visibility = entry is ChapterSource ? Visibility.Collapsed : Visibility.Visible;
        if (entry is SceneEntry)
        {
            if (!_format.Items.Contains(_grids)) _format.Items.Add(_grids);
        }
        else if (_format.Items.Contains(_grids))
        {
            if (ReferenceEquals(_format.SelectedItem, _grids)) _format.SelectedIndex = 0;
            _format.Items.Remove(_grids);
        }

        RefreshCommands();
    }

    private ComboBoxItem CreateFormat(SceneExportFormat format)
    {
        var item = new ComboBoxItem { Tag = format };
        _context.Window.Localization.BindChoice(item, $"Export.SceneFormat.{format}");
        return item;
    }

    private void BindButton(Button button, string id, string key, RoutedEventHandler click)
    {
        AutomationProperties.SetAutomationId(button, id);
        _context.Window.Localization.Bind(button, ContentControl.ContentProperty, key);
        button.Click += click;
    }

    private SceneExportFormat Format => (_format.SelectedItem as ComboBoxItem)?.Tag is SceneExportFormat format
        ? format : SceneExportFormat.Png;

    private void OnFormatChanged(object sender, SelectionChangedEventArgs args) => RefreshCommands();
    private void OnCancel(object sender, RoutedEventArgs args) => _current?.Cancel();

    private async void OnPickFolder(object sender, RoutedEventArgs args)
    {
        try { await _folder.PickAsync(_context.Window.PickFolderAsync, () => !_disposed && !_context.IsClosing); }
        catch (Exception failure) { _context.Window.ReportFailure(nameof(AweWorldMapExportPanel), failure); }
    }

    private async void OnExport(object sender, RoutedEventArgs args)
    {
        if (_disposed || _current is not null || _source is not { } source || _entry is null) return;
        var all = ReferenceEquals(sender, _all);
        var format = Format;
        var items = _entry switch
        {
            SceneEntry scene => all ? CatalogScenesAndChapters(source) : [scene],
            ChapterSource chapter => all ? CatalogScenesAndChapters(source) : [chapter],
            Gen4LevelEntry grid => all ? source.EntriesOfType<Gen4LevelEntry>().Where(item => CanExportGrid(item, format))
                .Cast<object>().ToArray() : [grid],
            _ => Array.Empty<object>()
        };
        if (items.Length == 0) return;

        var selectedOptions = SceneOptions?.Invoke() ?? new SceneCompositorOptions();
        var options = all ? new SceneCompositorOptions { DepthOrder = selectedOptions.DepthOrder } : selectedOptions;
        using var work = CancellationTokenSource.CreateLinkedTokenSource(source.Snapshot.CancellationToken);
        _current = work;
        RefreshCommands();
        _job = ExportAsync(source, items, options, format, all, work.Token);
        try { await _job; }
        finally
        {
            _job = null;
            _current = null;
            RefreshCommands();
        }
    }

    private static object[] CatalogScenesAndChapters(AweWorldSource source) =>
        source.EntriesOfType<SceneEntry>().Cast<object>().Concat(source.Catalog?.Chapters ?? []).ToArray();

    private async Task ExportAsync(AweWorldSource source, object[] entries, SceneCompositorOptions options,
        SceneExportFormat format, bool batching, CancellationToken token)
    {
        var status = _context.CaptureSourceStatus(source.Snapshot);
        try
        {
            await using var lease = source.Snapshot.AcquireLease();
            var folder = await _folder.CaptureAsync(_context.Window.PickFolderAsync,
                () => !_disposed && !token.IsCancellationRequested && _context.Workspace.Session.IsCurrent(source.Snapshot));
            if (folder is null) return;

            _progress.Maximum = entries.Length;
            _progress.Value = 0;
            _progress.Visibility = Visibility.Visible;
            var written = 0;
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var success = entry switch
                    {
                        SceneEntry scene => await new SceneExportOperation().ExecuteAsync(
                            new SceneExportRequest(scene, source.Root, folder, options, requireDrawableArt: batching,
                                skipExpectedFailures: batching, useRelativeLayout: true, format: format), token),
                        ChapterSource chapter => await new SceneBrowserExportOperation().ExecuteAsync(
                            new SceneBrowserExportRequest(chapter, source.Root, folder), token),
                        Gen4LevelEntry grid => await new Gen4LevelExportOperation().ExecuteAsync(
                            new Gen4LevelExportRequest(grid.Path, folder, grid.RelativePath, format), token),
                        _ => false
                    };
                    if (success) written++;
                }
                catch (Exception failure) when (batching && failure is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    status.ReportFailure(nameof(AweWorldMapExportPanel), failure);
                }

                _progress.Value++;
            }

            status.SetStatusResource("Maps.Export.Written", written, entries.Length, folder);
        }
        catch (OperationCanceledException) { }
        catch (Exception failure) { status.ReportFailure(nameof(AweWorldMapExportPanel), failure); }
        finally { _progress.Visibility = Visibility.Collapsed; }
    }

    private void RefreshCommands()
    {
        var ready = !_disposed && _current is null && _source is not null &&
            _entry is SceneEntry or Gen4LevelEntry or ChapterSource;
        _selected.IsEnabled = ready && (_entry is not Gen4LevelEntry grid || CanExportGrid(grid, Format));
        _all.IsEnabled = ready;
        _cancel.Visibility = _current is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static bool CanExportGrid(Gen4LevelEntry grid, SceneExportFormat format) =>
        format != SceneExportFormat.Png || grid.HasWalkGrid;

    public async ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            _folder.BrowseRequested -= OnPickFolder;
            _format.SelectionChanged -= OnFormatChanged;
            _selected.Click -= OnExport;
            _all.Click -= OnExport;
            _cancel.Click -= OnCancel;
            _current?.Cancel();
        }
        await (_job ?? Task.CompletedTask);
    }
}
