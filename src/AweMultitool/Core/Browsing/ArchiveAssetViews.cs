using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>A non-exportable route into an outer file while browsing a narrower asset type.</summary>
internal enum OmtBrowserAction { None, OpenContainer, ChooseShape }

/// <summary>Projects one catalog into the four asset tabs without changing source identities or export checks.</summary>
internal sealed class ArchiveAssetViews
{
    // Remember exclusions, so kinds discovered later inside OMT containers start visible.
    private readonly Dictionary<string, string[]> _hidden = new(StringComparer.Ordinal);
    private IReadOnlyList<BrowserTypeFilterOption> _available = [];
    private int _looseOmtCount;

    internal string Current { get; private set; } = "Files";
    internal BrowserTypeFilterSelection Types { get; } = new();

    // An outer OMT is still an ordinary, checkable archive in Files. Only its secondary tile
    // appears in the type views. Classification must never open the payload or discover children.
    internal static OmtBrowserAction OmtAction(ArchiveCatalogEntry entry, CabinetOmtCatalog? cabinet)
    {
        if (entry.OmtEntry is not null || !entry.OriginalPath.EndsWith(".omt", StringComparison.OrdinalIgnoreCase))
            return OmtBrowserAction.None;
        if (entry.IsLooseFile) return OmtBrowserAction.ChooseShape;
        return cabinet?.CanOpenContainer(entry) == true ? OmtBrowserAction.OpenContainer : OmtBrowserAction.None;
    }

    internal bool IncludesOmtAction(OmtBrowserAction action, bool includeFolders) => action switch
    {
        OmtBrowserAction.OpenContainer => includeFolders && Current != "Files",
        OmtBrowserAction.ChooseShape => Current == "Models" && Types.IsSelected("Omt"),
        _ => false
    };

    internal void SetEntries(IReadOnlyCollection<ArchiveCatalogEntry> entries, bool newSource)
    {
        _available = ArchiveAssetTypeHints.CreateOptions(entries);
        _looseOmtCount = entries.Count(entry => entry.IsLooseFile && OmtAction(entry, null) == OmtBrowserAction.ChooseShape);
        if (newSource) _hidden.Clear();
        Types.ReplaceOptions(Options(), resetSelection: newSource);
    }

    internal void Select(string view)
    {
        if (Current == view) return;
        _hidden[Current] = Types.Options.Where(option => !Types.IsSelected(option.Id))
            .Select(option => option.Id).ToArray();
        Current = view;
        Types.ReplaceOptions(Options(), resetSelection: true);
        if (_hidden.TryGetValue(view, out var hidden))
            foreach (var id in hidden)
                if (Types.IsSelected(id)) Types.SetSelected(id, false);
    }

    private IEnumerable<BrowserTypeFilterOption> Options()
    {
        var files = _available.Where(option => Current switch
        {
            "Files" => true,
            "Models" => option.Id == "Model",
            "Textures" => option.Id is "Image" or "Texture",
            "Audio" => option.Id == "Audio",
            _ => throw new InvalidOperationException("Unknown asset view.")
        });
        // The distinct filter ID cannot inadvertently admit other archives or the checkable file tile.
        return Current == "Models" && _looseOmtCount > 0
            ? files.Append(new BrowserTypeFilterOption("Omt", "Browser.AssetType.Archive", _looseOmtCount))
            : files;
    }
}
