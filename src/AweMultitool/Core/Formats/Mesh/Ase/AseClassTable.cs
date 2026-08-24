using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>
/// Source-generated serialisation for the class table.
/// </summary>
/// <remarks>
/// The project disables reflection-based serialisation so the CLI stays trim-friendly, so the
/// resource needs a generated contract rather than the convenience overload.
/// </remarks>
[JsonSerializable(typeof(List<AseClassEntry>))]
internal sealed partial class AseClassTableContext : JsonSerializerContext;

/// <summary>One row of the table: which engine class owns a mesh, and which skin it wears.</summary>
public sealed class AseClassEntry
{
    /// <summary>The <c>.ASE</c> file name, in the case the disc uses.</summary>
    [JsonPropertyName("ase")]
    public string Ase { get; init; } = "";

    /// <summary>The C++ class that loads it, e.g. <c>C3DCarl</c>. Empty for unreferenced files.</summary>
    [JsonPropertyName("class")]
    public string Class { get; init; } = "";

    /// <summary>The PNG in <c>DATA1/png</c> the class binds, or empty.</summary>
    [JsonPropertyName("texture")]
    public string Texture { get; init; } = "";

    /// <summary>Where the row came from: <c>exe</c>, <c>gam</c>, or <c>orphan</c>.</summary>
    [JsonPropertyName("source")]
    public string Source { get; init; } = "";
}

/// <summary>
/// Which engine class owns each <c>.ASE</c> mesh, and which texture it wears.
/// </summary>
/// <remarks>
/// <para>
/// This is the game's own grouping, recovered from <c>Neutron.exe</c>. It matters because neither
/// fact is present in the mesh files. An <c>.ASE</c> names its texture with an absolute path from
/// the artist's machine — all 631 references in the corpus point at <c>D:\</c> or <c>H:\</c>, and 595
/// of them name <c>.bmp</c> files that never shipped — so the string can never resolve. The engine
/// ignores it: each class carries a PNG filename compiled in, loaded as <c>png\&lt;name&gt;</c>, and
/// registers its animations by name at construction.
/// </para>
/// <para>
/// The table therefore answers two separate questions at once: which files belong to one character
/// (<c>C3DCarl</c> owns six), and what that character is skinned with (<c>carl.png</c>, not the
/// <c>carl3.bmp</c> its material asks for).
/// </para>
/// <para>
/// Extracted by <c>tools/extract-ase-classes.py</c>, and cross-checked between two independent
/// passes over the binary — a Ghidra decompilation and a raw byte-pattern scan of the call sites —
/// which agreed on the file membership of 49 of the 51 classes both found. See
/// <c>docs/formats/ase-character-meshes.md</c>.
/// </para>
/// </remarks>
public sealed class AseClassTable
{
    private static readonly Lazy<AseClassTable> Shared = new(Load);

    private readonly Dictionary<string, AseClassEntry> _byFile;
    private readonly Dictionary<string, List<AseClassEntry>> _byClass;

    private AseClassTable(IReadOnlyList<AseClassEntry> entries)
    {
        Entries = entries;
        _byFile = entries.ToDictionary(e => e.Ase, StringComparer.OrdinalIgnoreCase);
        _byClass = entries
            .Where(e => e.Class.Length > 0)
            .GroupBy(e => e.Class, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
    }

    /// <summary>The table shipped with the tool.</summary>
    public static AseClassTable Default => Shared.Value;

    public IReadOnlyList<AseClassEntry> Entries { get; }

    /// <summary>Classes that own at least one mesh, with their files.</summary>
    public IReadOnlyDictionary<string, List<AseClassEntry>> ByClass => _byClass;

    /// <summary>Looks a row up by file name, with or without its directory.</summary>
    public AseClassEntry? Find(string aseFileNameOrPath) =>
        _byFile.GetValueOrDefault(Path.GetFileName(aseFileNameOrPath));

    /// <summary>The texture a mesh wears, or <see langword="null"/> when the table has none.</summary>
    public string? TextureFor(string aseFileNameOrPath)
    {
        var texture = Find(aseFileNameOrPath)?.Texture;
        return string.IsNullOrEmpty(texture) ? null : texture;
    }

    /// <summary>The engine class that owns a mesh, or <see langword="null"/> for an orphan.</summary>
    public string? ClassFor(string aseFileNameOrPath)
    {
        var owner = Find(aseFileNameOrPath)?.Class;
        return string.IsNullOrEmpty(owner) ? null : owner;
    }

    private static AseClassTable Load()
    {
        var assembly = typeof(AseClassTable).Assembly;
        var name = Array.Find(
            assembly.GetManifestResourceNames(),
            n => n.EndsWith("ase-classes.json", StringComparison.Ordinal));

        if (name is null)
        {
            return new AseClassTable([]);
        }

        using var stream = assembly.GetManifestResourceStream(name);
        if (stream is null)
        {
            return new AseClassTable([]);
        }

        var entries = JsonSerializer.Deserialize(stream, AseClassTableContext.Default.ListAseClassEntry) ?? [];
        return new AseClassTable(entries);
    }
}
