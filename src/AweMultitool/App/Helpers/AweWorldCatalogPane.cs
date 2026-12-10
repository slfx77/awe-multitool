using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Presentation.Maps;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Worlds;
using Slfx77.Multitool.WinUI.Direct3D12;
using Slfx77.Multitool.WinUI.Documents;
using Slfx77.Multitool.WinUI.Worlds;

namespace AweMultitool;

/// <summary>Mounts the Shared Maps host on the window's retained folder and native graphics owners.</summary>
internal sealed class AweWorldCatalogPane : IAsyncDisposable, IWorldViewerPanelProvider
{
    private readonly WorldViewerHost _host = new() { Visibility = Visibility.Collapsed };
    private readonly StructuredDetailsView _sourceDetails = new();
    private readonly SharedFolderBinding _folder;
    private readonly WindowWorkflowContext _context;
    private Task? _retirement;

    internal AweWorldCatalogPane(WindowWorkflowContext context)
    {
        _context = context;
        AutomationProperties.SetAutomationId(_sourceDetails, "Maps.Level.SourceDetails");
        _host.SetPanelProvider(this);
        _host.SetPresentationActive(false);
        // Retire even a hidden preview before the binding admits the next folder.
        context.Workspace.Changed += OnSourceChanged;
        _folder = new SharedFolderBinding(context, _host, nameof(WorldViewerHost), static _ => { }, (folder, _, token) =>
        {
            token.ThrowIfCancellationRequested();
            var snapshot = context.Workspace.Session.Current ?? throw new InvalidOperationException("The Maps source was replaced.");
            return _host.SetSourceAsync(new AweWorldSource(snapshot, folder, new LevelAssemblyOptions()), token);
        });
    }

    internal FrameworkElement View => _host;
    internal bool IsRetired => _folder.IsRetired && _retirement is { IsCompletedSuccessfully: true };
    internal void SetPresentationActive(bool active)
    {
        _host.SetPresentationActive(active);
        _sourceDetails.SetPresentationActive(active);
    }

    internal void SetGraphics(Direct3D12Graphics graphics) => _host.SetScenePresenterFactory(_ =>
        _host.Scene ?? new AweWorldScenePresenter(graphics, _context.Window, ShowSourceRecord));

    public FrameworkElement? GetPanel(WorldViewerPanelSlot slot, WorldViewerMode mode, WorldEntry? entry) => null;

    public FrameworkElement? GetInspectionContent(WorldViewerSelectionEventArgs selection)
    {
        if (selection.Target is not null && selection.Mode == WorldViewerMode.Scene3D &&
            _host.Scene is AweWorldScenePresenter scene && scene.TryReadSourceRecord(out var source, out var token))
        {
            ShowSourceRecord(source!, token);
            return _sourceDetails;
        }

        _sourceDetails.Clear();
        return null;
    }

    private void ShowSourceRecord(StructuredDocument document, CancellationToken token) =>
        _sourceDetails.SetDocument(document, sourceCancellation: token);

    private void OnSourceChanged(object? sender, EventArgs args)
    {
        _sourceDetails.Clear();
        _host.ClearSource();
    }

    public ValueTask DisposeAsync()
    {
        _context.Workspace.Changed -= OnSourceChanged;
        if (_retirement is not { IsCompletedSuccessfully: true })
        {
            _retirement = RetireAsync();
        }
        return new ValueTask(_retirement);
    }

    private async Task RetireAsync()
    {
        await Task.WhenAll(_folder.DisposeAsync().AsTask(), _host.DisposeAsync().AsTask());
        _sourceDetails.Dispose();
    }
}
