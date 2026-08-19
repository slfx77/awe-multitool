using System.IO.Compression;
using System.Reflection;

namespace JimmyPCTool.Core.Install;

/// <summary>
/// Writes the support files a modern install needs beside the game: the wrapper's configuration,
/// the launcher, and the control/widescreen settings.
/// </summary>
/// <remarks>
/// The three text files are embedded rather than generated so that what ships is exactly the
/// configuration that was measured working, comments and all. Each one is only ever created, never
/// overwritten, unless the caller forces it — a player's edited copy is worth more than the default.
/// </remarks>
public static class LauncherAssets
{
    /// <summary>Name the launcher takes in the game directory. The space is deliberate.</summary>
    public const string LauncherFileName = "Play Jimmy Neutron.bat";

    /// <summary>The wrapper's configuration file.</summary>
    public const string WrapperConfigFileName = "DDrawCompat.ini";

    /// <summary>Controls, widescreen and focus settings, read by the JimmyHook proxy.</summary>
    public const string ControlsFileName = "controls.ini";

    /// <summary>The DirectDraw wrapper itself, which this tool never ships.</summary>
    public const string WrapperFileName = "ddraw.dll";

    private static readonly (string Resource, string FileName)[] TextAssets =
    [
        ("PlayJimmyNeutron.bat", LauncherFileName),
        ("DDrawCompat.ini", WrapperConfigFileName),
        ("controls.ini", ControlsFileName),
    ];

    /// <summary>Writes every support file that is missing from <paramref name="gameDirectory"/>.</summary>
    /// <param name="gameDirectory">The folder holding Neutron.exe.</param>
    /// <param name="force">Overwrite files that already exist.</param>
    /// <param name="dryRun">Decide and report, but write nothing.</param>
    public static IReadOnlyList<(string FileName, InstallResult Result)> WriteAll(
        string gameDirectory, bool force = false, bool dryRun = false)
    {
        var results = new List<(string, InstallResult)>(TextAssets.Length);

        foreach (var (resource, fileName) in TextAssets)
        {
            var path = Path.Combine(gameDirectory, fileName);
            if (File.Exists(path) && !force)
            {
                results.Add((fileName, new InstallResult(
                    InstallAction.Skipped, "already present, left as it is (--force to replace)")));
                continue;
            }

            if (!dryRun)
            {
                File.WriteAllText(path, ReadResource(resource));
            }

            results.Add((fileName, new InstallResult(
                InstallAction.Applied, "from the verified default")));
        }

        return results;
    }

    /// <summary>Removes the files <see cref="WriteAll"/> writes, plus the wrapper.</summary>
    public static IReadOnlyList<(string FileName, InstallResult Result)> RemoveAll(
        string gameDirectory, bool dryRun = false)
    {
        var results = new List<(string, InstallResult)>();

        foreach (var fileName in TextAssets.Select(a => a.FileName).Append(WrapperFileName))
        {
            var path = Path.Combine(gameDirectory, fileName);
            if (!File.Exists(path))
            {
                results.Add((fileName, new InstallResult(InstallAction.Skipped, "not present")));
                continue;
            }

            if (!dryRun)
            {
                File.Delete(path);
            }

            results.Add((fileName, new InstallResult(InstallAction.Removed, "deleted")));
        }

        return results;
    }

    /// <summary>
    /// Copies DDrawCompat's <c>ddraw.dll</c> into the game directory, from either the release zip or
    /// a loose DLL.
    /// </summary>
    /// <remarks>
    /// DDrawCompat is third-party and is never redistributed with this tool; the caller supplies a
    /// copy they downloaded. Only <c>ddraw.dll</c> is taken out of a zip — nothing else in the
    /// archive belongs next to the game.
    /// </remarks>
    /// <exception cref="FileNotFoundException"><paramref name="source"/> does not exist.</exception>
    /// <exception cref="InvalidDataException">A zip was given that holds no <c>ddraw.dll</c>.</exception>
    public static InstallResult DeployWrapper(
        string gameDirectory, string source, bool force = false, bool dryRun = false)
    {
        if (!File.Exists(source))
        {
            throw new FileNotFoundException($"'{source}' does not exist.", source);
        }

        var destination = Path.Combine(gameDirectory, WrapperFileName);
        if (File.Exists(destination) && !force)
        {
            return new InstallResult(
                InstallAction.Skipped, "already present, left as it is (--force to replace)");
        }

        if (source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = ZipFile.OpenRead(source);
            var entry = archive.Entries.FirstOrDefault(e =>
                string.Equals(e.Name, WrapperFileName, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException(
                    $"'{source}' contains no {WrapperFileName}. Expected a DDrawCompat release zip.");

            if (!dryRun)
            {
                entry.ExtractToFile(destination, overwrite: true);
            }

            return new InstallResult(
                InstallAction.Applied, $"extracted {WrapperFileName} from {Path.GetFileName(source)}");
        }

        if (!dryRun)
        {
            File.Copy(source, destination, overwrite: true);
        }

        return new InstallResult(InstallAction.Applied, $"copied from {Path.GetFileName(source)}");
    }

    private static string ReadResource(string name)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = Array.Find(
            assembly.GetManifestResourceNames(),
            n => n.EndsWith("." + name, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Embedded resource '{name}' is missing.");

        using var stream = assembly.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
