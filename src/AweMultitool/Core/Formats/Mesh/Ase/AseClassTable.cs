using System.Text.Json;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>
///     Which engine class owns each <c>.ASE</c> mesh, and which texture it wears.
/// </summary>
/// <remarks>
///     <para>
///         This is the game's own grouping, recovered from <c>Neutron.exe</c>. It matters because neither
///         fact is present in the mesh files. An <c>.ASE</c> names its texture with an absolute path from
///         the artist's machine — all 631 references in the corpus point at <c>D:\</c> or <c>H:\</c>, and 595
///         of them name <c>.bmp</c> files that never shipped — so the string can never resolve. The engine
///         ignores it: each class carries a PNG filename compiled in, loaded as <c>png\&lt;name&gt;</c>, and
///         registers its animations by name at construction.
///     </para>
///     <para>
///         The table therefore answers two separate questions at once: which files belong to one character
///         (<c>C3DCarl</c> owns six), and what that character is skinned with (<c>carl.png</c>, not the
///         <c>carl3.bmp</c> its material asks for).
///     </para>
///     <para>
///         Extracted by <c>tools/extract-ase-classes.py</c>, and cross-checked between two independent
///         passes over the binary — a Ghidra decompilation and a raw byte-pattern scan of the call sites —
///         which agreed on the file membership of 49 of the 51 classes both found. See
///         <c>docs/formats/ase-character-meshes.md</c>.
///     </para>
/// </remarks>
public sealed class AseClassTable
{
    private static readonly Lazy<AseClassTable> Shared = new(Load);
    private readonly Dictionary<string, List<AseClassEntry>> _byClass;

    private readonly Dictionary<string, AseClassEntry> _byFile;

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
    public AseClassEntry? Find(string aseFileNameOrPath)
    {
        return _byFile.GetValueOrDefault(Path.GetFileName(aseFileNameOrPath));
    }

    /// <summary>The texture a mesh wears, or <see langword="null" /> when the table has none.</summary>
    public string? TextureFor(string aseFileNameOrPath)
    {
        var texture = Find(aseFileNameOrPath)?.Texture;
        return string.IsNullOrEmpty(texture) ? null : texture;
    }

    /// <summary>The engine class that owns a mesh, or <see langword="null" /> for an orphan.</summary>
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