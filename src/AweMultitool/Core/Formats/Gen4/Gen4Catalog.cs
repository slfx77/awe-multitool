namespace AweMultitool.Core.Formats.Gen4;

/// <summary>
///     Every generation-4 entity file under a game install, mirroring <c>SceneCatalog</c>: the level
///     files, the <c>.def</c> class descriptions and the <c>.txt</c> scripts.
/// </summary>
/// <remarks>
///     Level files are extensionless, so they cannot be found by extension. They live inside directories
///     named <c>Levelfile</c> — a name Nighty Nightmare spells four ways across its eight game areas — so
///     the directory is matched without regard to case and the extensionless, non-empty files inside it
///     are the candidates. The header sniff in <see cref="LevelFile.IsLevelFile" /> is what confirms one.
/// </remarks>
public static class Gen4Catalog
{
    private const string LevelfileDirectory = "Levelfile";

    /// <summary>The <c>Levelfile</c> directories under a root, however each area spells them.</summary>
    public static IReadOnlyList<string> LevelfileDirectories(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!Directory.Exists(root))
        {
            return [];
        }

        var directories = Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
            .Where(directory => string.Equals(
                Path.GetFileName(directory), LevelfileDirectory, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Array.Sort(directories, StringComparer.OrdinalIgnoreCase);
        return directories;
    }

    /// <summary>The candidate level files: the extensionless, non-empty binaries in those directories.</summary>
    public static IReadOnlyList<string> Levelfiles(string root)
    {
        var files = new List<string>();
        foreach (var directory in LevelfileDirectories(root))
        {
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                if (Path.GetExtension(file).Length == 0 && new FileInfo(file).Length > 0)
                {
                    files.Add(file);
                }
            }
        }

        files.Sort(StringComparer.OrdinalIgnoreCase);
        return files;
    }

    /// <summary>Every <c>.def</c> class description under a root, in path order.</summary>
    public static IReadOnlyList<string> Defs(string root)
    {
        return Files(root, ".def");
    }

    /// <summary>Every <c>.txt</c> under a root — a mix of scripts and prose the reader tells apart.</summary>
    public static IReadOnlyList<string> Scripts(string root)
    {
        return Files(root, ".txt");
    }

    private static string[] Files(string root, string extension)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!Directory.Exists(root))
        {
            return [];
        }

        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(file => string.Equals(Path.GetExtension(file), extension, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        return files;
    }
}