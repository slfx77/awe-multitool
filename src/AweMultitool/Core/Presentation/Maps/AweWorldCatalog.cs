using System.Globalization;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Presentation.Scenes;
using Slfx77.Multitool.Core.Worlds;

namespace AweMultitool.Core.Presentation.Maps;

/// <summary>Lists the installed game's level, scene, and walk-grid sources in one Shared world catalog.</summary>
internal sealed class AweWorldCatalog
{
    private const string Levels = "levels";
    private const string Props = "props";
    private const string Skies = "skies";
    private const string Scenes = "scenes";
    private const string WalkGrids = "walk-grids";

    private readonly Dictionary<WorldEntry, object> _sources = [];

    private AweWorldCatalog(string root, object sourceIdentity, long generation, CancellationToken cancellationToken)
    {
        foreach (var level in LevelBrowserCatalog.Scan(root, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relativePath = Path.GetRelativePath(root, level.Path);
            var group = level.Kind switch
            {
                ContainerKind.Prop => Props,
                ContainerKind.Sky => Skies,
                _ => Levels
            };
            var occurrence = level.ShapeOrdinal?.ToString(CultureInfo.InvariantCulture)
                ?? (level.Scenario is { } scenario ? Path.GetRelativePath(root, scenario.EntityFilePath) : string.Empty);
            var id = $"{group}:{relativePath}:{occurrence}";
            var kind = level.Kind == ContainerKind.Level ? WorldEntryKind.Level : WorldEntryKind.Other;
            _sources.Add(new WorldEntry(id, level.DisplayName, kind, group, WorldCapabilities.Scene3D,
                generation) { Detail = relativePath, ContentCount = level.ShapeCount }, level);
        }

        var sceneCatalog = SceneBrowserCatalog.Scan(root, cancellationToken);
        Chapters = sceneCatalog.Chapters;
        ChapterFailures = sceneCatalog.ChapterFailures;
        if (Chapters.Count != 0)
            ChapterLinks = new ChapterPresentation(Chapters, sceneCatalog.Scenes, root, sourceIdentity,
                generation, cancellationToken);

        foreach (var scene in sceneCatalog.Scenes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _sources.Add(new WorldEntry($"{Scenes}:{scene.RelativePath}", scene.Stem, WorldEntryKind.Other, Scenes,
                WorldCapabilities.Map2D, generation) { Detail = scene.RelativePath }, scene);
        }

        foreach (var grid in Gen4BrowserCatalog.Scan(root, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var capabilities = grid.HasCompleteWalkGrid ? WorldCapabilities.Map2D : WorldCapabilities.None;
            _sources.Add(new WorldEntry($"{WalkGrids}:{grid.RelativePath}", grid.DisplayName, WorldEntryKind.Other,
                WalkGrids, capabilities, generation)
                { Detail = grid.RelativePath, ContentCount = grid.ObjectCount }, grid);
        }

        var occupiedGroups = _sources.Keys.Select(static entry => entry.GroupId).ToHashSet(StringComparer.Ordinal);
        var groups = new List<WorldCatalogGroup>();
        if (occupiedGroups.Contains(Levels) || occupiedGroups.Contains(Props) || occupiedGroups.Contains(Skies))
        {
            groups.Add(new(Levels, "3D Levels", labelResourceKey: "View.Levels"));
            AddGroup(Props, "Props", "Gui.LevelsTab.Filter.Props", Levels);
            AddGroup(Skies, "Skies", "Gui.LevelsTab.Filter.Skies", Levels);
        }
        AddGroup(Scenes, "2D Scenes", "View.Scenes");
        AddGroup(WalkGrids, "Walk Grids", "View.Grids");
        Catalog = new WorldCatalog(generation, groups, _sources.Keys.ToArray());
        GameTitle = _sources.Count == 0 && Chapters.Count == 0 ? null : AweInstallTitle.Detect(root, cancellationToken);

        void AddGroup(string id, string label, string key, string? parent = null)
        {
            if (occupiedGroups.Contains(id))
            {
                groups.Add(new WorldCatalogGroup(id, label, parent, key));
            }
        }
    }

    internal WorldCatalog Catalog { get; }
    internal string? GameTitle { get; }
    internal IReadOnlyList<ChapterSource> Chapters { get; }
    internal IReadOnlyList<ChapterReadFailure> ChapterFailures { get; }
    internal ChapterPresentation? ChapterLinks { get; }

    /// <summary>Scans the existing source catalogs before publishing any entry from this generation.</summary>
    internal static AweWorldCatalog Scan(string root, object sourceIdentity, long generation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new AweWorldCatalog(root, sourceIdentity, generation, cancellationToken);
    }

    /// <summary>Resolves the exact catalog entry and refuses other generations even when an ID was reused.</summary>
    internal object? Resolve(WorldEntry entry) => _sources.GetValueOrDefault(entry);
    internal WorldEntry? EntryForScene(SceneEntry scene) =>
        _sources.FirstOrDefault(pair => ReferenceEquals(pair.Value, scene)).Key;
    internal T[] EntriesOfType<T>() => _sources.Values.OfType<T>().ToArray();
}
