using System.Globalization;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Core.Browsing;

/// <summary>Discovers the existing level, prop and sky catalog without creating a viewer or decoding geometry.</summary>
public static class LevelBrowserCatalog
{
    /// <summary>Supplies the three existing browser categories and their unfiltered catalog counts to Shared presentation.</summary>
    /// <param name="entries">The retained source rows; no container is opened or decoded.</param>
    /// <returns>Level, prop and sky options, including zero counts so source changes retain each category decision.</returns>
    /// <exception cref="ArgumentNullException">The catalog is null.</exception>
    public static IReadOnlyList<BrowserTypeFilterOption> CreateTypeFilterOptions(IEnumerable<LevelEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var counts = new Dictionary<ContainerKind, long>();
        foreach (var kind in entries.Select(entry => entry.Kind)) counts[kind] = counts.GetValueOrDefault(kind) + 1;
        return
        [
            new(nameof(ContainerKind.Level), "Gui.LevelsTab.Levels.Text", counts.GetValueOrDefault(ContainerKind.Level)),
            new(nameof(ContainerKind.Prop), "Gui.LevelsTab.Filter.Props", counts.GetValueOrDefault(ContainerKind.Prop)),
            new(nameof(ContainerKind.Sky), "Gui.LevelsTab.Filter.Skies", counts.GetValueOrDefault(ContainerKind.Sky))
        ];
    }

    /// <summary>Reads container directories from the installed game and retains every classified scenario and prop occurrence.</summary>
    /// <param name="openedRoot">The opened folder, resolved through the existing installed-game root policy.</param>
    /// <param name="token">Cancellation observed before scanning, during directory reads and before returning the catalog.</param>
    /// <returns>Levels, then props, then skies, each ordered by display name using ordinal case-insensitive comparison.</returns>
    /// <exception cref="ArgumentNullException">The opened root is null.</exception>
    /// <exception cref="OperationCanceledException">The source lifetime is canceled.</exception>
    /// <exception cref="IOException">The root cannot be enumerated; unreadable individual containers are skipped.</exception>
    /// <exception cref="UnauthorizedAccessException">Directory or container access is denied.</exception>
    public static IReadOnlyList<LevelEntry> Scan(string openedRoot, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(openedRoot);
        token.ThrowIfCancellationRequested();
        // The disc root also holds installer payloads; the installed root avoids duplicate containers.
        var root = GameTextureLibrary.FindInstalledRoot(openedRoot, token);
        var entries = new List<LevelEntry>();
        foreach (var file in Directory.EnumerateFiles(root, "*.omt", SearchOption.AllDirectories))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var stream = File.OpenRead(file);
                var chunks = OmtFile.Read(stream, token).Entries;
                var shapeChunks = chunks.Where(static chunk => chunk.Directory == OmtFile.ShapeType).ToList();
                if (shapeChunks.Count == 0) continue;
                entries.AddRange(Classify(file, chunks, shapeChunks, token));
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException)
            {
                // Preserve the catalog's tolerance for an unreadable individual container.
            }
        }

        var result = entries.OrderBy(static entry => entry.Kind)
            .ThenBy(static entry => entry.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
        token.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Exposes catalog labels and original source identities to the shared browser's literal text search.</summary>
    /// <param name="entry">The existing row, borrowed without reading its source or changing its scenario.</param>
    /// <returns>Display text, path, kind, group, scenario stems and entity path, plus invariant shape count and nonnegative shape id.</returns>
    /// <exception cref="ArgumentNullException">The row is null.</exception>
    public static IEnumerable<string?> SearchFields(LevelEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return [entry.DisplayName, entry.Summary, entry.Path, entry.Kind.ToString(), entry.Group,
            entry.Scenario?.ContainerStem, entry.Scenario?.EntityStem, entry.Scenario?.EntityFilePath,
            entry.ShapeId >= 0 ? entry.ShapeId.ToString(CultureInfo.InvariantCulture) : null,
            entry.ShapeCount.ToString(CultureInfo.InvariantCulture)];
    }

    /// <summary>Classifies a geometry container and expands an unplaced art kit into one row per shape.</summary>
    /// <param name="file">The original container path.</param>
    /// <param name="chunks">Its complete directory metadata, including texture entries.</param>
    /// <param name="shapeChunks">The ordered shape directory occurrences with their authored identifiers.</param>
    /// <param name="token">Cancels companion scenario discovery under the current source lifetime.</param>
    /// <returns>Explicit level scenarios, one whole sky, or separate props when no entity file places the shapes.</returns>
    /// <remarks>Scenario pairings take precedence over sky classification. A kit without a scenario has no shared world placement.</remarks>
    private static IEnumerable<LevelEntry> Classify(
        string file, IReadOnlyList<ArchiveEntry> chunks, List<ArchiveEntry> shapeChunks, CancellationToken token)
    {
        var stem = Path.GetFileNameWithoutExtension(file);
        var textures = chunks.Count(static chunk => chunk.Directory == OmtFile.CanvasType);
        var shapeCount = EnglishCount.Of(shapeChunks.Count, "shape", "shapes");
        var textureCount = EnglishCount.Of(textures, "texture", "textures");
        var scenarios = LevelAssembler.Scenarios(file, token);
        if (scenarios.Count > 0)
        {
            return scenarios.Select(scenario => new LevelEntry
            {
                Path = file,
                Scenario = scenario,
                DisplayName = scenario.EntityStem,
                ShapeCount = shapeChunks.Count,
                Kind = ContainerKind.Level,
                Summary = string.Equals(scenario.EntityStem, stem, StringComparison.OrdinalIgnoreCase)
                    ? $"{shapeCount}, {textureCount}"
                    : $"scenario on {stem}.omt · {shapeCount}, {textureCount}"
            });
        }

        if (GamClassTable.ForFile(file).IsSkyContainer(stem))
        {
            return
            [
                new LevelEntry
                {
                    Path = file,
                    DisplayName = stem,
                    ShapeCount = shapeChunks.Count,
                    Kind = ContainerKind.Sky,
                    Summary = $"sky · {textureCount}"
                }
            ];
        }

        return chunks.Select(static (chunk, ordinal) => (Chunk: chunk, Ordinal: ordinal))
            .Where(static occurrence => occurrence.Chunk.Directory == OmtFile.ShapeType)
            .Select(occurrence => new LevelEntry
            {
                Path = file,
                DisplayName = $"{stem} · {occurrence.Chunk.Name}",
                ShapeCount = 1,
                Kind = ContainerKind.Prop,
                ShapeId = occurrence.Chunk.Id,
                ShapeOrdinal = occurrence.Ordinal,
                Summary = $"prop from {stem}.omt"
            });
    }
}
