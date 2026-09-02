using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AweMultitool.Core.Formats.Level;

/// <summary>Source-generated serialisation for the entity class table.</summary>
[JsonSerializable(typeof(GamClassData))]
internal sealed partial class GamClassTableContext : JsonSerializerContext;

/// <summary>The two generation-one games, which share the <c>.gam</c> format but not its meaning.</summary>
public enum GamGame
{
    /// <summary>Jimmy Neutron: Boy Genius (2001), <c>Neutron.exe</c>.</summary>
    JimmyNeutron,

    /// <summary>Jimmy Neutron vs. Jimmy Negatron (2002), <c>Neutron2.exe</c>.</summary>
    JimmyNegatron,
}

/// <summary>The embedded resource's shape.</summary>
public sealed class GamClassData
{
    /// <summary>Short game key, <c>jn1</c> or <c>jn2</c>.</summary>
    [JsonPropertyName("game")]
    public string Game { get; init; } = "jn1";

    [JsonPropertyName("title")]
    public string Title { get; init; } = "";

    /// <summary>The game executable, which is how an install is told apart from its sibling.</summary>
    [JsonPropertyName("executable")]
    public string Executable { get; init; } = "";

    [JsonPropertyName("classes")]
    public List<GamClassEntry>? Classes { get; init; }

    /// <summary>Level container stem (lower case) to sky container file name.</summary>
    [JsonPropertyName("levelSkies")]
    public Dictionary<string, string>? LevelSkies { get; init; }

    /// <summary>
    /// Entity-file stem (lower case) to the container its loader opens. Only the sequel needs this:
    /// it reuses one container across several entity files, so the <c>&lt;stem&gt;.omt</c> beside
    /// <c>&lt;stem&gt;.gam</c> pairing that holds in the first game is not enough.
    /// </summary>
    [JsonPropertyName("levelContainers")]
    public Dictionary<string, string>? LevelContainers { get; init; }
}

/// <summary>One entity class: its <c>.gam</c> fourCC and the art its constructor compiles in.</summary>
public sealed class GamClassEntry
{
    /// <summary>The fourCC as it appears in a <c>.gam</c> file, e.g. <c>3PHO</c>.</summary>
    [JsonPropertyName("code")]
    public string Code { get; init; } = "";

    /// <summary>The C++ class registered for the code, e.g. <c>C3DPhoneBooth</c>.</summary>
    [JsonPropertyName("class")]
    public string Class { get; init; } = "";

    /// <summary>Constructor address in the game executable, for the evidence trail.</summary>
    [JsonPropertyName("ctor")]
    public string Ctor { get; init; } = "";

    /// <summary>The OMT container the constructor loads its shape from, if any.</summary>
    [JsonPropertyName("omt")]
    public string? Omt { get; init; }

    /// <summary>The <c>3DSh</c> chunk id inside <see cref="Omt"/>.</summary>
    [JsonPropertyName("omtIndex")]
    public int? OmtIndex { get; init; }

    /// <summary>
    /// The first <c>.ASE</c> the constructor registers. A fallback only: classes present in the
    /// ASE class table should resolve their base mesh through it instead, because the first
    /// registered animation is rarely the rest pose.
    /// </summary>
    [JsonPropertyName("ase")]
    public string? Ase { get; init; }

    /// <summary>
    /// Every <c>.ASE</c> the constructor registers. The sequel has no ASE class table of its own,
    /// so this is what its rest-pose search runs over.
    /// </summary>
    [JsonPropertyName("aseFiles")]
    public List<string>? AseFiles { get; init; }

    /// <summary>
    /// The Granny mesh holding the class's bind pose — the sequel moved its characters to Granny,
    /// so for those classes this is the body and <see cref="Ase"/> is a prop.
    /// </summary>
    [JsonPropertyName("grn")]
    public string? Grn { get; init; }

    /// <summary>Every Granny mesh the constructor binds: the bind pose plus its animations.</summary>
    [JsonPropertyName("grnFiles")]
    public List<string>? GrnFiles { get; init; }

    /// <summary>The sprite container the constructor compiles in, if any.</summary>
    [JsonPropertyName("sprite")]
    public string? Sprite { get; init; }

    /// <summary>The <c>Canv</c> chunk id inside <see cref="Sprite"/>.</summary>
    [JsonPropertyName("spriteIndex")]
    public int? SpriteIndex { get; init; }

    /// <summary>
    /// Whether the class raises the editor-only byte at <c>object+0xd0</c> in its constructor, which
    /// makes the level loader hide every instance of it. These are the markers the designers saw and
    /// the player did not: triggers, patrol points, camera nodes, checkpoints, load and start points.
    /// </summary>
    [JsonPropertyName("editorOnly")]
    public bool EditorOnly { get; init; }

    /// <summary>
    /// Whether the class installs its own canvas and never reads the row's <c>SpriteDatabase</c> —
    /// the atoms and the leaves, whose rows carry a stale editor icon instead.
    /// </summary>
    [JsonPropertyName("ignoresGamSprite")]
    public bool IgnoresGamSprite { get; init; }

    /// <summary>
    /// A property the class's own <c>CreateSprite</c> tests before showing its sprite, beyond the
    /// engine-wide <c>InitiallyVisible</c> check — <c>InitallyActive</c> on pickups (the game's own
    /// spelling), <c>Activated</c> on light objects.
    /// </summary>
    [JsonPropertyName("spriteGate")]
    public string? SpriteGate { get; init; }

    /// <summary>
    /// How the class un-hides itself at runtime, or <see langword="null"/> when it never does. This
    /// is what makes <see cref="EditorOnly"/> a starting state rather than a verdict — the loader
    /// hides these at load and the game shows them again, so the player does see them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>storyGate</c>: the class reads the counter its <c>RequiredTask</c> names and shows itself
    /// when <c>ExactLevel</c> matches or <c>RequiredLevel</c> is reached. <c>C3DArrow</c> alone —
    /// the bobbing markers over doors that can be entered.
    /// </para>
    /// <para>
    /// <c>activation</c>: another object shows it. The first game's <c>C3DCheckPoint</c> hides
    /// itself when passed and un-hides the next one in the chain, so exactly one flag stands lit at
    /// a time. Which one is a runtime question no static view can answer, so they are placed the way
    /// every other conditional variant is: all at once, and thinned by the story filter where it
    /// applies.
    /// </para>
    /// </remarks>
    [JsonPropertyName("selfShows")]
    public string? SelfShows { get; init; }
}

/// <summary>
/// The engine's own mapping from <c>.gam</c> entity class codes to compiled-in art, recovered from
/// the game executable by the scripts under <c>tools/reverse-engineering</c>.
/// </summary>
/// <remarks>
/// <para>
/// A <c>.gam</c> object never names its mesh. Sprites resolve through <c>SpriteDatabase</c>
/// properties, but everything with a 3D body — the phone booth, rocks, trash cans, the characters —
/// gets it from its C++ class. This table carries the facts that live only in the binary: code to
/// class name, class to art, which classes are editor-only, and each level's sky container.
/// </para>
/// <para>
/// The two generation-one games share the <c>.gam</c> format and almost nothing else about it: of
/// the sequel's 87 placed classes only 53 share a code with the original, and a shared code can
/// carry different art. A table is therefore chosen per install rather than shipped as one — see
/// <see cref="ForFile"/>.
/// </para>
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
    private readonly Dictionary<string, string> _levelSkies;
    private readonly Dictionary<string, string> _levelContainers;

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

    /// <summary>The first game's table. Prefer <see cref="ForFile"/>, which picks per install.</summary>
    public static GamClassTable Default => BoyGenius.Value;

    /// <summary>Which game this table describes.</summary>
    public GamGame Game { get; }

    /// <summary>The game's title, for display.</summary>
    public string Title { get; }

    /// <summary>All known classes.</summary>
    public IReadOnlyCollection<GamClassEntry> Entries => _byCode.Values;

    /// <summary>The table for the game a file belongs to.</summary>
    public static GamClassTable ForFile(string path) =>
        For(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".");

    /// <summary>
    /// The table for the game installed at or above a directory.
    /// </summary>
    /// <remarks>
    /// The executable settles it, so the walk looks for one. A staged copy that holds only the data
    /// directories still identifies itself: only the sequel ships <c>grn/</c>, because only the
    /// sequel uses Granny. Anything else is read as the first game, which is what every caller
    /// assumed before the sequel was supported.
    /// </remarks>
    public static GamClassTable For(string directory) =>
        ByRoot.GetOrAdd(Path.GetFullPath(directory), static resolved => Detect(resolved));

    /// <summary>Looks a class up by its <c>.gam</c> fourCC.</summary>
    public GamClassEntry? Find(string code) =>
        _byCode.TryGetValue(code, out var entry) ? entry : null;

    /// <summary>
    /// Whether the class's instances are editor markers the running game hides. See
    /// <see cref="GamClassEntry.EditorOnly"/>.
    /// </summary>
    public bool IsEditorOnly(string code) => Find(code)?.EditorOnly == true;

    /// <summary>
    /// The sky container a level's loader picks, or <see langword="null"/> for interiors.
    /// </summary>
    /// <remarks>
    /// The three-way loaders switch on the SCENE story counter (below 250 day, 250–319 dusk, 320+
    /// night; getter <c>0x44df50</c> in the first game, <c>0x483bf0</c> in the sequel). The table
    /// carries their daytime default, except <c>level4c</c>, whose content is gated 460–480 so only
    /// its night arm ever runs. Interiors and the VR rooms load no sky at all.
    /// </remarks>
    public string? SkyFor(string levelStem) =>
        _levelSkies.TryGetValue(levelStem, out var sky) ? sky : null;

    /// <summary>
    /// Whether a container is one of the skies a level loader picks, by file name or stem. These
    /// are drawn around the camera rather than standing in the world, so they are not levels.
    /// </summary>
    public bool IsSkyContainer(string fileNameOrStem) =>
        _levelSkies.Values.Any(sky =>
            string.Equals(sky, fileNameOrStem, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(
                Path.GetFileNameWithoutExtension(sky),
                Path.GetFileNameWithoutExtension(fileNameOrStem),
                StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The entity-file stems whose loader opens this container, in file-name order. Empty when the
    /// table records no loader for it, which is every level of the first game — there the entity
    /// file simply shares the container's name.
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
    /// The container file named by one entity file's loader, or <see langword="null"/> when this
    /// game uses the first game's implicit same-stem convention.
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
