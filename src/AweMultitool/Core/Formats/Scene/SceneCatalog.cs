using System.Collections.Immutable;

namespace AweMultitool.Core.Formats.Scene;

/// <summary>
///     Every scene and chapter index under a game install, mirroring <c>CanvasCatalog</c>.
/// </summary>
/// <remarks>
///     The two generations name their art differently, and this is where that difference is settled
///     once. A generation-2 body carries a bare canvas name resolved inside the container beside its
///     scene; a generation-3 body carries a path relative to the install root. Everything downstream —
///     the CLI census, and the compositor after it — asks the catalogue rather than deciding for
///     itself.
/// </remarks>
public static class SceneCatalog
{
    /// <summary>The chapter index generation 3 ships beside its scenes.</summary>
    public const string ChapterExtension = ".loc";

    /// <summary>The directory a generation-2 scene's canvases live in.</summary>
    private const string SceneArtDirectory = "Sceneart";

    /// <summary>The five extensions the five games use for one format.</summary>
    public static readonly ImmutableArray<string> Extensions =
        [".scn", ".scn3", ".stoo", ".sb4", ".sb5"];

    /// <summary>Every scene under a root, in path order.</summary>
    public static IReadOnlyList<SceneEntry> Scan(string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!Directory.Exists(root))
        {
            return [];
        }

        var art = FindSceneArt(root);
        var entries = new List<SceneEntry>();

        foreach (var file in Files(root, Extensions))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stem = Path.GetFileNameWithoutExtension(file);
            var generation = GenerationOf(file);

            entries.Add(new SceneEntry
            {
                Path = file,
                Stem = stem,
                RelativePath = Path.GetRelativePath(root, file),
                Generation = generation,
                ArtContainer = generation == SceneGeneration.Generation2 && art is not null
                    ? ContainerFor(art, stem)
                    : null
            });
        }

        return entries;
    }

    /// <summary>Every chapter index under a root, in path order.</summary>
    public static IReadOnlyList<string> ScanChapters(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return Directory.Exists(root) ? Files(root, [ChapterExtension]) : [];
    }

    /// <summary>Whether an extension is one the scene reader handles.</summary>
    public static bool IsSceneExtension(string path)
    {
        return Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Which generation wrote a file, from its extension.
    /// </summary>
    /// <remarks>
    ///     The extension is enough here and the bytes are not consulted, because the two generations
    ///     never share one: <c>.scn</c>, <c>.scn3</c> and <c>.stoo</c> belong to generation 2 and
    ///     <c>.sb4</c> and <c>.sb5</c> to generation 3. <see cref="SceneFile.Parse" /> reads the real
    ///     generation off the file and is what a caller should trust.
    /// </remarks>
    public static SceneGeneration GenerationOf(string path)
    {
        return Path.GetExtension(path).ToUpperInvariant() is ".SB4" or ".SB5"
            ? SceneGeneration.Generation3
            : SceneGeneration.Generation2;
    }

    private static string[] Files(string root, IEnumerable<string> extensions)
    {
        var wanted = extensions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Where(file => wanted.Contains(Path.GetExtension(file)))
            .ToArray();
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        return files;
    }

    /// <summary>
    ///     The scene-art directory, matched without regard to case: the games disagree on it —
    ///     <c>eotm/sceneart</c> against <c>bfbb/Sceneart</c> — and a hardcoded spelling silently finds
    ///     nothing on one of them.
    /// </summary>
    private static string? FindSceneArt(string root)
    {
        return Directory.EnumerateDirectories(root).FirstOrDefault(directory =>
            string.Equals(
                Path.GetFileName(directory), SceneArtDirectory, StringComparison.OrdinalIgnoreCase));
    }

    private static string? ContainerFor(string artDirectory, string stem)
    {
        var candidate = Path.Combine(artDirectory, stem + ".omt");
        return File.Exists(candidate) ? candidate : null;
    }
}