using AweMultitool.Core.Browsing;
using AweMultitool.Core.Presentation.Data;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.WinUI.Data;
using Slfx77.Multitool.WinUI.Localization;

namespace AweMultitool;

internal sealed class OverviewTabAdapter : IDisposable
{
    private readonly LocalizationController _localization;
    private (string Folder, ScriptBrowserCatalogResult Catalog)? _current;

    internal OverviewTabAdapter(LocalizationController localization)
    {
        _localization = localization;
        View.Initialize(localization);
        localization.Language.Changed += OnLanguageChanged;
    }

    internal OverviewView View { get; } = new();

    internal void Show(string folder, ScriptBrowserCatalogResult catalog)
    {
        _current = (folder, catalog);
        View.SetGroups(SourceOverviewPresentation.Groups(catalog));
        ShowFacts(folder, catalog);
    }

    internal void Clear()
    {
        _current = null;
        View.Clear();
    }

    private void ShowFacts(string folder, ScriptBrowserCatalogResult catalog) => View.SetFacts(
    [
        new(DocumentText.Resource("Data.Overview.Source"), folder),
        new(DocumentText.Resource("Data.Overview.SourceKind"), _localization.Language.GetString("Data.Overview.Folder")),
        new(DocumentText.Resource("Data.Overview.Examined"), catalog.FilesExamined.ToString("N0", _localization.Language.Culture))
    ]);

    private void OnLanguageChanged(object? sender, EventArgs args)
    {
        if (_current is { } value) ShowFacts(value.Folder, value.Catalog);
    }

    public void Dispose() => _localization.Language.Changed -= OnLanguageChanged;
}
