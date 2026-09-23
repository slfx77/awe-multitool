using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;

namespace AweMultitool.Core.Formats.Level;

/// <summary>
///     The engine's own mapping from <c>.gam</c> entity class codes to compiled-in art, recovered from
///     the game executable by the scripts under <c>tools/reverse-engineering</c>.
/// </summary>
/// <remarks>
///     <para>
///         A <c>.gam</c> object never names its mesh. Sprites resolve through <c>SpriteDatabase</c>
///         properties, but everything with a 3D body — the phone booth, rocks, trash cans, the characters —
///         gets it from its C++ class. This table carries the facts that live only in the binary: code to
///         class name, class to art, which classes are editor-only, and each level's sky container.
///     </para>
///     <para>
///         The two generation-one games share the <c>.gam</c> format and almost nothing else about it: of
///         the sequel's 87 placed classes only 53 share a code with the original, and a shared code can
///         carry different art. A table is therefore chosen per install rather than shipped as one — see
///         <see cref="ForFile" />.
///     </para>
/// </remarks>
public sealed class GamClassTable
{
    private static readonly Lazy<GamClassTable> BoyGenius =
        new(() => Load("AweMultitool.Assets.gam-classes.json", GamGame.JimmyNeutron));

    private static readonly Lazy<GamClassTable> Negatron =
        new(() => Load("AweMultitool.Assets.gam-classes-jn2.json", GamGame.JimmyNegatron));

    private static readonly ConcurrentDictionary<string, GamClassTable> ByRoot =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, GamClassEntry> _byCode;
    private readonly Dictionary<string, string> _levelContainers;
    private readonly Dictionary<string, string> _levelSkies;

    private GamClassTable(GamClassData data, GamGame game)
    {
        Game = game;
        Title = data.Title;

        // A property the asset omits deserialises as null rather than as its initialiser, and only
        // the sequel's table carries levelContainers.
        _byCode = (data.Classes ?? [])
            .Where(static entry => entry.Code.Length > 0)
            .ToDictionary(static entry => entry.Code, StringComparer.Ordinal);
        _levelSkies = new Dictionary<string, string>(
            data.LevelSkies ?? [], StringComparer.OrdinalIgnoreCase);
        _levelContainers = new Dictionary<string, string>(
            data.LevelContainers ?? [], StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The first game's table. Prefer <see cref="ForFile" />, which picks per install.</summary>
    public static GamClassTable Default => BoyGenius.Value;

    /// <summary>Which game this table describes.</summary>
    public GamGame Game { get; }

    /// <summary>The game's title, for display.</summary>
    public string Title { get; }

    /// <summary>All known classes.</summary>
    public IReadOnlyCollection<GamClassEntry> Entries => _byCode.Values;

    /// <summary>The table for the game a file belongs to.</summary>
    public static GamClassTable ForFile(string path)
    {
        return For(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".");
    }

    /// <summary>
    ///     The table for the game installed at or above a directory.
    /// </summary>
    /// <remarks>
    ///     The executable settles it, so the walk looks for one. A staged copy that holds only the data
    ///     directories still identifies itself: only the sequel ships <c>grn/</c>, because only the
    ///     sequel uses Granny. Anything else is read as the first game, which is what every caller
    ///     assumed before the sequel was supported.
    /// </remarks>
    public static GamClassTable For(string directory)
    {
        return ByRoot.GetOrAdd(Path.GetFullPath(directory), static resolved => Detect(resolved));
    }

    /// <summary>Looks a class up by its <c>.gam</c> fourCC.</summary>
    public GamClassEntry? Find(string code)
    {
        return _byCode.TryGetValue(code, out var entry) ? entry : null;
    }

    /// <summary>
    ///     Whether the class's instances are editor markers the running game hides. See
    ///     <see cref="GamClassEntry.EditorOnly" />.
    /// </summary>
    public bool IsEditorOnly(string code)
    {
        return Find(code)?.EditorOnly == true;
    }

    /// <summary>
    ///     The sky container a level's loader picks, or <see langword="null" /> for interiors.
    /// </summary>
    /// <remarks>
    ///     The three-way loaders switch on the SCENE story counter (below 250 day, 250–319 dusk, 320+
    ///     night; getter <c>0x44df50</c> in the first game, <c>0x483bf0</c> in the sequel). The table
    ///     carries their daytime default, except <c>level4c</c>, whose content is gated 460–480 so only
    ///     its night arm ever runs. Interiors and the VR rooms load no sky at all.
    /// </remarks>
    public string? SkyFor(string levelStem)
    {
        return _levelSkies.TryGetValue(levelStem, out var sky) ? sky : null;
    }

    /// <summary>
    ///     Whether a container is one of the skies a level loader picks, by file name or stem. These
    ///     are drawn around the camera rather than standing in the world, so they are not levels.
    /// </summary>
    public bool IsSkyContainer(string fileNameOrStem)
    {
        return _levelSkies.Values.Any(sky =>
            string.Equals(sky, fileNameOrStem, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(
                Path.GetFileNameWithoutExtension(sky),
                Path.GetFileNameWithoutExtension(fileNameOrStem),
                StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     The entity-file stems whose loader opens this container, in file-name order. Empty when the
    ///     table records no loader for it, which is every level of the first game — there the entity
    ///     file simply shares the container's name.
    /// </summary>
    public IReadOnlyList<string> EntityStemsFor(string containerFileNameOrStem)
    {
        var stem = Path.GetFileNameWithoutExtension(containerFileNameOrStem);

        return _levelContainers
            .Where(pair => string.Equals(
                Path.GetFileNameWithoutExtension(pair.Value), stem, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Key)
            .OrderBy(static key => key, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    ///     The container file named by one entity file's loader, or <see langword="null" /> when this
    ///     game uses the first game's implicit same-stem convention.
    /// </summary>
    public string? ContainerForEntity(string entityFileNameOrStem)
    {
        var stem = Path.GetFileNameWithoutExtension(entityFileNameOrStem);
        return _levelContainers.TryGetValue(stem, out var container) ? container : null;
    }

    private static GamClassTable Detect(string directory)
    {
        var current = new DirectoryInfo(directory);

        // Four levels is the deepest a caller starts below an install: a container in omt/ opened
        // from a disc image staged under its own folder.
        for (var depth = 0; depth < 4 && current is not null; depth++, current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "Neutron2.exe")))
            {
                return Negatron.Value;
            }

            if (File.Exists(Path.Combine(current.FullName, "Neutron.exe")))
            {
                return BoyGenius.Value;
            }

            if (Directory.Exists(Path.Combine(current.FullName, "grn")))
            {
                return Negatron.Value;
            }
        }

        return BoyGenius.Value;
    }

    private static GamClassTable Load(string resource, GamGame game)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
                           ?? throw new InvalidOperationException($"Embedded resource {resource} is missing.");
        var data = JsonSerializer.Deserialize(stream, GamClassTableContext.Default.GamClassData)
                   ?? throw new InvalidOperationException($"Embedded resource {resource} is empty.");

        return new GamClassTable(data, game);
    }
}