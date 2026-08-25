using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AweMultitool.Core.Formats.Level;

/// <summary>Source-generated serialisation for the entity class table.</summary>
[JsonSerializable(typeof(GamClassData))]
internal sealed partial class GamClassTableContext : JsonSerializerContext;

/// <summary>The embedded resource's shape.</summary>
public sealed class GamClassData
{
    [JsonPropertyName("classes")]
    public List<GamClassEntry> Classes { get; init; } = [];

    /// <summary>Level container stem (lower case) to sky container file name.</summary>
    [JsonPropertyName("levelSkies")]
    public Dictionary<string, string> LevelSkies { get; init; } = [];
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

    /// <summary>Constructor address in <c>Neutron.exe</c>, for the evidence trail.</summary>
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
}

/// <summary>
/// The engine's own mapping from <c>.gam</c> entity class codes to compiled-in art, recovered from
/// <c>Neutron.exe</c> by <c>tools/extract-gam-classes.py</c>.
/// </summary>
/// <remarks>
/// A <c>.gam</c> object never names its mesh. Sprites resolve through <c>SpriteDatabase</c>
/// properties, but everything with a 3D body — the phone booth, rocks, trash cans, the characters —
/// gets it from its C++ class. This table carries the three facts that live only in the binary:
/// code to class name, class to OMT container and shape id, and each level's sky container.
/// </remarks>
public sealed class GamClassTable
{
    private static readonly Lazy<GamClassTable> Shared = new(Load);

    private readonly Dictionary<string, GamClassEntry> _byCode;
    private readonly Dictionary<string, string> _levelSkies;

    private GamClassTable(GamClassData data)
    {
        _byCode = data.Classes
            .Where(static entry => entry.Code.Length > 0)
            .ToDictionary(static entry => entry.Code, StringComparer.Ordinal);
        _levelSkies = new Dictionary<string, string>(data.LevelSkies, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The table shipped as an embedded resource.</summary>
    public static GamClassTable Default => Shared.Value;

    /// <summary>All known classes.</summary>
    public IReadOnlyCollection<GamClassEntry> Entries => _byCode.Values;

    /// <summary>Looks a class up by its <c>.gam</c> fourCC.</summary>
    public GamClassEntry? Find(string code) =>
        _byCode.TryGetValue(code, out var entry) ? entry : null;

    /// <summary>
    /// The sky container a level's loader picks, or <see langword="null"/> for interiors.
    /// </summary>
    /// <remarks>
    /// The three-way loaders switch on the SCENE story counter (below 250 day, 250–319 dusk, 320+
    /// night; getter <c>0x44df50</c>); the table carries their daytime default, except
    /// <c>level4c</c>, whose content is gated 460–480 so only its night arm ever runs. Eight
    /// levels hard-code <c>nightsky.omt</c> with no branch, and interiors and the VR rooms load no
    /// sky at all.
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

    private static GamClassTable Load()
    {
        using var stream = Assembly.GetExecutingAssembly()
            .GetManifestResourceStream("AweMultitool.Assets.gam-classes.json")
            ?? throw new InvalidOperationException("Embedded resource gam-classes.json is missing.");
        var data = JsonSerializer.Deserialize(stream, GamClassTableContext.Default.GamClassData)
            ?? throw new InvalidOperationException("Embedded resource gam-classes.json is empty.");
        return new GamClassTable(data);
    }
}
