// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>Groups recursive ASE sources within their original sibling directories without merging same-named characters.</summary>
internal sealed class AseDirectoryCatalog
{
    private readonly Dictionary<string, AseCompanionIndex> _companions;

    /// <summary>Retains the completed source groups and their directory-scoped donor resolvers.</summary>
    private AseDirectoryCatalog(List<AseCompanionIndex.AseCharacter> characters,
        Dictionary<string, AseCompanionIndex> companions)
    {
        Characters = characters.AsReadOnly();
        _companions = companions;
    }

    /// <summary>Gets every discovered character with its exact base and animation paths.</summary>
    public IReadOnlyList<AseCompanionIndex.AseCharacter> Characters { get; }

    /// <summary>Discovers each ASE directory and applies the existing character and donor policy independently.</summary>
    /// <param name="root">The caller's already-admitted source root; installed-game exclusions remain with the caller.</param>
    /// <param name="cancellationToken">Cancels recursive enumeration and admission between sibling groups.</param>
    /// <returns>A catalog whose same-named models in different directories retain separate identities and companions.</returns>
    /// <exception cref="IOException">The source cannot be enumerated.</exception>
    /// <exception cref="InvalidDataException">One sibling directory has ambiguous case-insensitive ASE filenames.</exception>
    public static AseDirectoryCatalog Read(string root, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        cancellationToken.ThrowIfCancellationRequested();
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var directories = new HashSet<string>(comparer);
        foreach (var path in Directory.EnumerateFiles(Path.GetFullPath(root), "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Path.GetExtension(path).Equals(".ase", StringComparison.OrdinalIgnoreCase))
                directories.Add(Path.GetDirectoryName(path)!);
        }

        var characters = new List<AseCompanionIndex.AseCharacter>();
        var companions = new Dictionary<string, AseCompanionIndex>(comparer);
        foreach (var directory in directories.Order(StringComparer.OrdinalIgnoreCase).ThenBy(static path => path, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var index = new AseCompanionIndex(directory, AseClassTable.Default);
            foreach (var character in index.GroupCharacters())
            {
                cancellationToken.ThrowIfCancellationRequested();
                characters.Add(character);
            }
            companions.Add(directory, index);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new AseDirectoryCatalog(characters, companions);
    }

    /// <summary>Finds the borrowed donor resolver belonging to the selected model or animation's own directory.</summary>
    /// <param name="path">The selected physical ASE path, preserving its original spelling.</param>
    /// <returns>The original sibling resolver, or null when the path's directory was not part of this catalog.</returns>
    public AseCompanionIndex? FindCompanions(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        return directory is not null && _companions.TryGetValue(directory, out var index) ? index : null;
    }
}
