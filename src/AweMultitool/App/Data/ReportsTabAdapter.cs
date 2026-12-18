using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Presentation.Reports;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Core.Presentation.Reports;
using Slfx77.Multitool.WinUI.Operations;
using Slfx77.Multitool.WinUI.Reports;
using Slfx77.Multitool.WinUI.Workspaces;

namespace AweMultitool;

/// <summary>Supplies generated AWE Reports and captures their output folder, format and cancellation on export.</summary>
internal sealed class ReportsTabAdapter : IAsyncDisposable
{
    private readonly WindowWorkflowContext _context;
    private readonly ReportsView _reports;
    private readonly OutputFolderControl _folder = new() { ShowsLabel = false };
    private readonly ComboBox _format = new();
    private readonly CheckBox _overwrite = new();
    private readonly Button _cancel = new() { Visibility = Visibility.Collapsed };
    private readonly ProgressBar _progress = new() { Visibility = Visibility.Collapsed };
    private IReadOnlyDictionary<string, AweFileReport> _files = new Dictionary<string, AweFileReport>();
    private CancellationTokenSource? _job;
    private bool _disposed;

    internal ReportsTabAdapter(WindowWorkflowContext context)
    {
        _context = context;
        var localization = context.Window.Localization;
        _reports = new ReportsView(localization, ExportAsync, useReader: true) { ExportFocusedWhenUnchecked = true };
        _folder.Initialize(localization, "AWE.Reports.Output");
        _folder.BrowseRequested += OnPickFolder;
        AutomationProperties.SetAutomationId(_format, "AWE.Reports.Format");
        localization.Bind(_format, AutomationProperties.NameProperty, "Data.Reports.Format");
        foreach (var key in new[] { "Data.Reports.Text", "Data.Reports.Json" })
        {
            var item = new ComboBoxItem();
            localization.BindChoice(item, key);
            _format.Items.Add(item);
        }
        _format.SelectedIndex = 0;
        _format.Width = 177;
        AutomationProperties.SetAutomationId(_overwrite, "AWE.Reports.Overwrite");
        localization.Bind(_overwrite, ContentControl.ContentProperty, "Data.Reports.Overwrite");
        AutomationProperties.SetAutomationId(_cancel, "AWE.Reports.Cancel");
        localization.Bind(_cancel, ContentControl.ContentProperty, "Data.Reports.Cancel");
        _cancel.Click += OnCancel;
        AutomationProperties.SetAutomationId(_progress, "AWE.Reports.Progress");

        var output = new OutputBar { IsAtTop = true };
        output.Show(localization, static catalog => catalog.GetString("Data.Reports.Output"), _folder, _format, _overwrite, _cancel);
        _reports.Options = output;
        View = new Grid();
        View.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        View.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        View.Children.Add(_reports);
        Grid.SetRow(_progress, 1);
        View.Children.Add(_progress);
    }

    internal Grid View { get; }
    internal void SetPresentationActive(bool active) => _reports.SetPresentationActive(active);

    internal async Task ShowAsync(BrowserSnapshot snapshot, string folder, ScriptBrowserCatalogResult catalog, CancellationToken token)
    {
        var files = await Task.Run(() => AweReportCatalog.Build(folder, catalog), token);
        token.ThrowIfCancellationRequested();
        if (!_context.Workspace.Session.IsCurrent(snapshot)) return;

        _files = files.ToDictionary(file => file.Entry.Key, StringComparer.Ordinal);
        await _reports.SetReportsAsync(snapshot, files.Select(static file => file.Entry).ToArray());
    }

    internal Task ClearAsync()
    {
        _files = new Dictionary<string, AweFileReport>();
        return _reports.SetReportsAsync(null, []);
    }

    private async void OnPickFolder(object sender, RoutedEventArgs args)
    {
        try { await _folder.PickAsync(() => _context.Window.PickFolderAsync(), () => !_disposed && !_context.IsClosing); }
        catch (Exception failure) { _context.Window.ReportFailure(nameof(ReportsTabAdapter), failure); }
    }

    private void OnCancel(object sender, RoutedEventArgs args) => _job?.Cancel();

    private async Task ExportAsync(BrowserSnapshot snapshot, IReadOnlyList<ReportEntry> entries, CancellationToken token)
    {
        var captured = entries.Select(entry => _files[entry.Key]).ToArray();
        var json = _format.SelectedIndex == 1;
        var overwrite = _overwrite.IsChecked == true;
        bool IsCurrent() => !_disposed && !token.IsCancellationRequested && _context.Workspace.Session.IsCurrent(snapshot);
        var output = await _folder.CaptureAsync(() => _context.Window.PickFolderAsync(), IsCurrent);
        if (output is null || !IsCurrent()) return;

        using var job = CancellationTokenSource.CreateLinkedTokenSource(token);
        _job = job;
        var jobToken = job.Token;
        var status = _context.CaptureSourceStatus(snapshot);
        var count = captured.Length;
        _progress.Maximum = count;
        _progress.Value = 0;
        _progress.Visibility = _cancel.Visibility = Visibility.Visible;
        try
        {
            var paths = await Task.Run(() => ScriptExportDestinations.PlanPaths(
                captured.Select(file => OutputPath(output, file, json)).ToArray(), cancellationToken: jobToken), jobToken);
            for (var index = 0; index < count; index++)
            {
                jobToken.ThrowIfCancellationRequested();
                var file = captured[index];
                var path = paths[index];
                await Task.Run(() => StagedStreamExport.WriteGeneratedAsync(path,
                    (stream, cancellation) => WriteAsync(file, json, stream, cancellation), overwrite,
                    cancellationToken: jobToken), jobToken);
                _progress.Value = index + 1;
            }

            status.SetStatusResource("Data.Reports.Written", count, output);
        }
        finally
        {
            _job = null;
            _progress.Visibility = _cancel.Visibility = Visibility.Collapsed;
        }
    }

    private static string OutputPath(string folder, AweFileReport file, bool json)
    {
        var relative = json && (file.JsonTable is not null || file.JsonLevel is not null)
            ? Path.ChangeExtension(file.Entry.Key, ".json") : file.RelativeOutput;
        var path = Path.GetFullPath(relative, folder);
        var fromFolder = Path.GetRelativePath(folder, path);
        if (Path.IsPathRooted(fromFolder) || fromFolder == ".." ||
            fromFolder.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new IOException("A report's source path is outside the selected output directory.");
        }

        return path;
    }

    private static Task WriteAsync(AweFileReport file, bool json, Stream stream, CancellationToken token)
    {
        if (json && file.JsonTable is { } table) return ScriptTableExport.WriteJsonAsync(table, stream, token);
        if (json && file.JsonLevel is { } level) return GamJsonWriter.WriteToAsync(level, stream, token);
        ReportContent.WriteUtf8(file.Entry, stream, token);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            _folder.BrowseRequested -= OnPickFolder;
            _cancel.Click -= OnCancel;
            _job?.Cancel();
        }

        return _reports.DisposeAsync();
    }
}
