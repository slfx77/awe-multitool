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

    /// <summary>Every scene under a root, in path order, without reading scene or art payloads.</summary>
    /// <param name="root">The original installation root used for relative paths and companion lookup.</param>
    /// <param name="cancellationToken">Cancellation observed before lookup, during directory enumeration and after sorting.</param>
    /// <returns>Original scene occurrences in ordinal case-insensitive path order, or no entries for a missing root.</returns>
    /// <exception cref="ArgumentNullException">The root is null.</exception>
    /// <exception cref="OperationCanceledException">The source lifetime is canceled, including for empty or missing roots.</exception>
    public static IReadOnlyList<SceneEntry> Scan(string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(root))
        {
            return [];
        }

        var artByDirectory = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<SceneEntry>();

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsSceneExtension(file)) continue;
            var stem = Path.GetFileNameWithoutExtension(file);
            var generation = GenerationOf(file);
            var art = generation == SceneGeneration.Generation2
                ? FindSceneArt(root, Path.GetDirectoryName(file)!, artByDirectory, cancellationToken)
                : null;

            entries.Add(new SceneEntry
            {
                Path = file,
                Stem = stem,
                RelativePath = Path.GetRelativePath(root, file),
                Generation = generation,
                ArtContainer = art is null ? null : ContainerFor(art, stem)
            });
        }

        entries.Sort(static (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Path, right.Path));
        cancellationToken.ThrowIfCancellationRequested();
        return entries;
    }

    /// <summary>Every chapter index under a root, in the established case-insensitive path order.</summary>
    /// <param name="root">The original installation root, including indexes directly beneath it.</param>
    /// <returns>The original matching paths, or no paths for a missing root.</returns>
    public static IReadOnlyList<string> ScanChapters(string root) => ScanChapters(root, CancellationToken.None);

    /// <summary>Enumerates only chapter candidates without buffering unrelated paths and observes source cancellation.</summary>
    /// <param name="root">The original installation root searched by the existing extension policy.</param>
    /// <param name="cancellationToken">Cancellation before lookup, for every enumerated path and after sorting.</param>
    /// <returns>Original .loc paths in the same case-insensitive order, including duplicate filenames in different directories.</returns>
    /// <exception cref="ArgumentNullException">The root is null.</exception>
    /// <exception cref="OperationCanceledException">The source lifetime ends, including for an empty or missing root.</exception>
    public static IReadOnlyList<string> ScanChapters(string root, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(root)) return [];
        var files = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(Path.GetExtension(file), ChapterExtension, StringComparison.OrdinalIgnoreCase))
                files.Add(file);
        }
        files.Sort(StringComparer.OrdinalIgnoreCase);
        cancellationToken.ThrowIfCancellationRequested();
        return files;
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
    ///     <c>.sb4</c> and <c>.sb5</c> to generation 3. <see cref="SceneFile.Parse(byte[], string)" /> reads the real
    ///     generation off the file and is what a caller should trust.
    /// </remarks>
    public static SceneGeneration GenerationOf(string path)
    {
        return Path.GetExtension(path).ToUpperInvariant() is ".SB4" or ".SB5"
            ? SceneGeneration.Generation3
            : SceneGeneration.Generation2;
    }

    /// <summary>
    ///     The scene-art directory nearest a scene, matched without regard to case: the games disagree on it —
    ///     <c>eotm/sceneart</c> against <c>bfbb/Sceneart</c> — and a hardcoded spelling silently finds
    ///     nothing on one of them.
    /// </summary>
    /// <remarks>
    ///     The search starts at the scene's own directory and climbs no higher than the opened folder, as the
    ///     <c>scene</c> command climbs from its input. A folder opened above the installation (an extracted disc whose
    ///     install sits in <c>DATA1</c>) therefore still finds the art the game keeps beside its install root, while a
    ///     Sceneart directory elsewhere in the tree never serves a scene outside it. Each directory is read once per scan.
    /// </remarks>
    /// <param name="root">The opened folder, the highest directory inspected.</param>
    /// <param name="directory">The directory holding the scene, at or below <paramref name="root" />.</param>
    /// <param name="found">Directories already inspected in this scan, each with its Sceneart child or null.</param>
    /// <param name="cancellationToken">Cancellation checked for every directory, including directories with no art.</param>
    /// <returns>The nearest case-insensitive Sceneart child, or null when no directory up to the root has one.</returns>
    private static string? FindSceneArt(string root, string directory, Dictionary<string, string?> found,
        CancellationToken cancellationToken)
    {
        var top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        while (true)
        {
            if (!found.TryGetValue(current, out var art))
            {
                art = SceneArtChild(current, cancellationToken);
                found.Add(current, art);
            }

            if (art is not null || string.Equals(current, top, StringComparison.OrdinalIgnoreCase) ||
                Path.GetDirectoryName(current) is not { } parent)
            {
                return art;
            }

            current = Path.TrimEndingDirectorySeparator(parent);
        }
    }

    /// <summary>The case-insensitive Sceneart child of one directory.</summary>
    /// <param name="root">The directory whose immediate children are inspected.</param>
    /// <param name="cancellationToken">Cancellation checked for every child directory.</param>
    /// <returns>The first case-insensitive Sceneart child, or null when none exists.</returns>
    private static string? SceneArtChild(string root, CancellationToken cancellationToken)
    {
        foreach (var directory in Directory.EnumerateDirectories(root))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(Path.GetFileName(directory), SceneArtDirectory, StringComparison.OrdinalIgnoreCase))
                return directory;
        }
        cancellationToken.ThrowIfCancellationRequested();
        return null;
    }

    private static string? ContainerFor(string artDirectory, string stem)
    {
        var candidate = Path.Combine(artDirectory, stem + ".omt");
        return File.Exists(candidate) ? candidate : null;
    }
}
