using System.IO.Compression;
using System.Reflection;

namespace AweMultitool.Core.Install;

/// <summary>
///     Writes the support files a modern install needs beside the game: the wrapper's configuration,
///     the launcher, and the control/widescreen settings.
/// </summary>
/// <remarks>
///     The three text files are embedded rather than generated so that what ships is exactly the
///     configuration that was measured working, comments and all. Each one is only ever created, never
///     overwritten, unless the caller forces it — a player's edited copy is worth more than the default.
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

    /// <summary>
    ///     The JimmyHook proxy, built from <c>src/native/JimmyHook</c>. Named for the DLL it stands in
    ///     for: OMT2.dll imports <c>DirectInput8Create</c>, so the loader resolves this copy from the
    ///     game directory before anything the game does.
    /// </summary>
    public const string HookFileName = "dinput8.dll";

    /// <summary>PE machine type for 32-bit x86. Both the game and everything beside it are x86.</summary>
    private const ushort ImageFileMachineI386 = 0x014C;

    private static readonly (string Resource, string FileName)[] TextAssets =
    [
        ("PlayJimmyNeutron.bat", LauncherFileName),
        ("DDrawCompat.ini", WrapperConfigFileName),
        ("controls.ini", ControlsFileName)
    ];

    /// <summary>Writes every support file that is missing from <paramref name="gameDirectory" />.</summary>
    /// <param name="gameDirectory">The folder holding Neutron.exe.</param>
    /// <param name="force">Overwrite files that already exist.</param>
    /// <param name="dryRun">Decide and report, but write nothing.</param>
    public static IReadOnlyList<(string FileName, InstallResult Result)> WriteAll(
        string gameDirectory, bool force = false, bool dryRun = false) =>
        [.. WriteSteps(gameDirectory, force, dryRun, CancellationToken.None)];

    /// <summary>Writes support files one at a time so completed outcomes survive a later failure.</summary>
    /// <param name="gameDirectory">The independent destination folder.</param>
    /// <param name="force">Whether existing support files may be replaced.</param>
    /// <param name="dryRun">Whether writes are replaced by inspection-only decisions.</param>
    /// <param name="cancellationToken">Cancels before each file and after the final completed decision.</param>
    /// <returns>Each file's completed outcome in the original launcher, wrapper-config and controls order.</returns>
    /// <exception cref="OperationCanceledException">Cancellation is observed between file writes.</exception>
    internal static IEnumerable<(string FileName, InstallResult Result)> WriteSteps(
        string gameDirectory, bool force, bool dryRun, CancellationToken cancellationToken)
    {
        foreach (var (resource, fileName) in TextAssets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = Path.Combine(gameDirectory, fileName);
            if (File.Exists(path) && !force)
            {
                yield return (fileName, new InstallResult(
                    InstallAction.Skipped, "already present, left as it is (--force to replace)"));
                continue;
            }

            if (!dryRun)
            {
                File.WriteAllText(path, ReadResource(resource));
            }

            yield return (fileName, new InstallResult(
                InstallAction.Applied, "from the verified default"));
        }
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>Removes the files <see cref="WriteAll" /> writes, plus both DLLs.</summary>
    public static IReadOnlyList<(string FileName, InstallResult Result)> RemoveAll(
        string gameDirectory, bool dryRun = false) =>
        [.. RemoveSteps(gameDirectory, dryRun, CancellationToken.None)];

    /// <summary>Removes support files one at a time without removing executable backups.</summary>
    /// <param name="gameDirectory">The independent game directory.</param>
    /// <param name="dryRun">Whether removals are replaced by inspection-only decisions.</param>
    /// <param name="cancellationToken">Cancels before each file and after the final completed decision.</param>
    /// <returns>Each completed removal or skip, retaining the original support-file and DLL order.</returns>
    /// <exception cref="OperationCanceledException">Cancellation is observed between removals.</exception>
    internal static IEnumerable<(string FileName, InstallResult Result)> RemoveSteps(
        string gameDirectory, bool dryRun, CancellationToken cancellationToken)
    {
        foreach (var fileName in TextAssets.Select(a => a.FileName)
                     .Append(WrapperFileName).Append(HookFileName))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = Path.Combine(gameDirectory, fileName);
            if (!File.Exists(path))
            {
                yield return (fileName, new InstallResult(InstallAction.Skipped, "not present"));
                continue;
            }

            if (!dryRun)
            {
                File.Delete(path);
            }

            yield return (fileName, new InstallResult(InstallAction.Removed, "deleted"));
        }
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>
    ///     Copies DDrawCompat's <c>ddraw.dll</c> into the game directory, from either the release zip or
    ///     a loose DLL.
    /// </summary>
    /// <remarks>
    ///     DDrawCompat is third-party and is never redistributed with this tool; the caller supplies a
    ///     copy they downloaded. Only <c>ddraw.dll</c> is taken out of a zip — nothing else in the
    ///     archive belongs next to the game.
    /// </remarks>
    /// <exception cref="FileNotFoundException"><paramref name="source" /> does not exist.</exception>
    /// <exception cref="InvalidDataException">A zip was given that holds no <c>ddraw.dll</c>.</exception>
    public static InstallResult DeployWrapper(
        string gameDirectory, string source, bool force = false, bool dryRun = false)
    {
        return DeployDll(gameDirectory, source, WrapperFileName, "a DDrawCompat release zip", force, dryRun);
    }

    /// <summary>
    ///     Copies the JimmyHook proxy into the game directory. Built by
    ///     <c>src/native/JimmyHook/build.ps1</c>; not shipped inside this tool, which is x64 and so
    ///     cannot even load it.
    /// </summary>
    public static InstallResult DeployHook(
        string gameDirectory, string source, bool force = false, bool dryRun = false)
    {
        return DeployDll(gameDirectory, source, HookFileName, "a JimmyHook build", force, dryRun);
    }

    /// <summary>
    ///     Installs one 32-bit DLL beside the game, from either a loose file or a release zip.
    /// </summary>
    /// <remarks>
    ///     The bytes are read and checked before anything is written. Copying an x64 build of either
    ///     DLL is an easy mistake and a silent one — the game simply ignores a DLL it cannot load, so
    ///     the symptom is "the fix did nothing" rather than an error. Refusing it here turns that into
    ///     a sentence.
    /// </remarks>
    private static InstallResult DeployDll(string gameDirectory, string source, string fileName,
        string expected, bool force, bool dryRun)
    {
        if (!File.Exists(source))
        {
            throw new FileNotFoundException($"'{source}' does not exist.", source);
        }

        var destination = Path.Combine(gameDirectory, fileName);
        if (File.Exists(destination) && !force)
        {
            return new InstallResult(
                InstallAction.Skipped, "already present, left as it is (--force to replace)");
        }

        byte[] bytes;
        string detail;
        if (source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = ZipFile.OpenRead(source);
            var entry = archive.Entries.FirstOrDefault(e =>
                            string.Equals(e.Name, fileName, StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidDataException(
                            $"'{source}' contains no {fileName}. Expected {expected}.");

            using var stream = entry.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            bytes = buffer.ToArray();
            detail = $"extracted {fileName} from {Path.GetFileName(source)}";
        }
        else
        {
            bytes = File.ReadAllBytes(source);
            detail = $"copied from {Path.GetFileName(source)}";
        }

        RequireX86(bytes, source, fileName);

        if (!dryRun)
        {
            File.WriteAllBytes(destination, bytes);
        }

        return new InstallResult(InstallAction.Applied, detail);
    }

    /// <summary>
    ///     Throws unless <paramref name="bytes" /> is a 32-bit x86 PE image.
    /// </summary>
    /// <exception cref="InvalidDataException">Not a PE file, or built for the wrong architecture.</exception>
    private static void RequireX86(byte[] bytes, string source, string fileName)
    {
        // MZ header -> e_lfanew at 0x3C -> "PE\0\0" -> COFF header, whose first field is the
        // machine type.
        const int PeOffsetLocation = 0x3C;
        var name = Path.GetFileName(source);

        if (bytes.Length < PeOffsetLocation + 4 || bytes[0] != 'M' || bytes[1] != 'Z')
        {
            throw new InvalidDataException($"'{name}' is not a Windows DLL.");
        }

        var peOffset = BitConverter.ToInt32(bytes, PeOffsetLocation);
        if (peOffset < 0 || peOffset + 6 > bytes.Length ||
            bytes[peOffset] != 'P' || bytes[peOffset + 1] != 'E')
        {
            throw new InvalidDataException($"'{name}' is not a Windows DLL.");
        }

        var machine = BitConverter.ToUInt16(bytes, peOffset + 4);
        if (machine != ImageFileMachineI386)
        {
            throw new InvalidDataException(
                $"'{name}' is a {DescribeMachine(machine)} build. The game is 32-bit and can only " +
                $"load a 32-bit {fileName}.");
        }
    }

    private static string DescribeMachine(ushort machine)
    {
        return machine switch
        {
            0x8664 => "64-bit x64",
            0xAA64 => "64-bit ARM64",
            0x01C4 => "32-bit ARM",
            _ => $"0x{machine:X4}"
        };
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
