using System.Buffers.Binary;
using System.IO.Compression;
using System.Reflection;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Operations;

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
        string gameDirectory, string source, bool force = false, bool dryRun = false) =>
        DeployWrapper(gameDirectory, source, force, dryRun, CancellationToken.None);

    /// <summary>Validates and stages one supplied wrapper with cancellation before publication.</summary>
    /// <param name="gameDirectory">The caller-selected installation directory.</param>
    /// <param name="source">The loose DLL or release ZIP; no download is performed.</param>
    /// <param name="force">Whether a completed output may replace an existing wrapper.</param>
    /// <param name="dryRun">Validate the supplied bytes without changing installation files.</param>
    /// <param name="cancellationToken">Cancels source capture, staged copying and prepublication work.</param>
    /// <returns>The existing applied or skipped result and source description.</returns>
    public static InstallResult DeployWrapper(string gameDirectory, string source, bool force, bool dryRun,
        CancellationToken cancellationToken) =>
        DeployDll(gameDirectory, source, WrapperFileName, "a DDrawCompat release zip", force, dryRun, null, cancellationToken);

    /// <summary>Observes real staged-copy progress without changing source selection or publication policy.</summary>
    /// <param name="gameDirectory">The independently owned destination directory.</param>
    /// <param name="source">The original supplied DLL or ZIP.</param>
    /// <param name="force">Whether complete output may replace the destination.</param>
    /// <param name="dryRun">Whether only source validation is requested.</param>
    /// <param name="progress">Shared's synchronous cumulative staged-byte observer; a failure prevents publication.</param>
    /// <param name="cancellationToken">Cancels the same production capture and publication path.</param>
    /// <returns>The unchanged deployment result after the staged writer completes.</returns>
    /// <remarks>This internal seam makes mid-copy cancellation tests deterministic by forwarding Shared's existing observer unchanged.</remarks>
    internal static InstallResult DeployWrapper(string gameDirectory, string source, bool force, bool dryRun,
        Action<long> progress, CancellationToken cancellationToken) =>
        DeployDll(gameDirectory, source, WrapperFileName, "a DDrawCompat release zip", force, dryRun, progress, cancellationToken);

    /// <summary>
    ///     Copies the JimmyHook proxy into the game directory. Built by
    ///     <c>src/native/JimmyHook/build.ps1</c>; not shipped inside this tool, which is x64 and so
    ///     cannot even load it.
    /// </summary>
    public static InstallResult DeployHook(
        string gameDirectory, string source, bool force = false, bool dryRun = false) =>
        DeployHook(gameDirectory, source, force, dryRun, CancellationToken.None);

    /// <summary>Validates and stages the supplied x86 hook with cancellation before publication.</summary>
    /// <param name="gameDirectory">The caller-selected installation directory.</param>
    /// <param name="source">The supplied loose hook or ZIP.</param>
    /// <param name="force">Whether a completed output may replace the installed hook.</param>
    /// <param name="dryRun">Validate without changing installation files.</param>
    /// <param name="cancellationToken">Cancels source capture and staged publication.</param>
    /// <returns>The existing applied or skipped result.</returns>
    public static InstallResult DeployHook(string gameDirectory, string source, bool force, bool dryRun,
        CancellationToken cancellationToken) =>
        DeployDll(gameDirectory, source, HookFileName, "a JimmyHook build", force, dryRun, null, cancellationToken);

    /// <summary>
    ///     Installs one 32-bit DLL beside the game, from either a loose file or a release zip.
    /// </summary>
    /// <remarks>
    ///     The complete source is captured through Shared's bounded temporary snapshot before validation;
    ///     only a completed staged copy changes the installation. Temporary disk I/O replaces whole-DLL
    ///     managed buffers, including ZIP inflation and dry-run validation. Copying an x64 build of either
    ///     DLL is an easy mistake and a silent one — the game simply ignores a DLL it cannot load, so
    ///     the symptom is "the fix did nothing" rather than an error. Refusing it here turns that into
    ///     a sentence.
    /// </remarks>
    private static InstallResult DeployDll(string gameDirectory, string source, string fileName,
        string expected, bool force, bool dryRun, Action<long>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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

        using var snapshot = CaptureDll(source, fileName, expected, out var detail, cancellationToken);
        RequireX86(snapshot.Stream, source, fileName, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!dryRun)
        {
            if (!Directory.Exists(gameDirectory))
                throw new DirectoryNotFoundException($"Directory not found: {gameDirectory}");
            snapshot.Stream.Position = 0;
            StagedStreamExport.WriteAsync(snapshot.Stream, destination, snapshot.Length, overwrite: force,
                progress: progress, cancellationToken: cancellationToken).GetAwaiter().GetResult();
        }
        return new InstallResult(InstallAction.Applied, detail);
    }

    /// <summary>Captures the complete selected input and closes its original handle before destination replacement.</summary>
    /// <param name="source">The supplied loose file or ZIP.</param>
    /// <param name="fileName">The existing case-insensitive ZIP basename selector.</param>
    /// <param name="expected">The existing missing-entry diagnostic description.</param>
    /// <param name="detail">The unchanged source description for the completed result.</param>
    /// <param name="cancellationToken">Cancels bounded source copying and hashing.</param>
    /// <returns>The sole owner of the immutable input; the caller disposes it after validation and publication.</returns>
    private static SeekableInputSnapshot CaptureDll(string source, string fileName, string expected,
        out string detail, CancellationToken cancellationToken)
    {
        if (source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = ZipFile.OpenRead(source);
            var entry = archive.Entries.FirstOrDefault(e =>
                            string.Equals(e.Name, fileName, StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidDataException(
                            $"'{source}' contains no {fileName}. Expected {expected}.");

            using var stream = entry.Open();
            detail = $"extracted {fileName} from {Path.GetFileName(source)}";
            return CaptureExact(stream, entry.Length, cancellationToken);
        }
        using var input = File.OpenRead(source);
        detail = $"copied from {Path.GetFileName(source)}";
        return CaptureExact(input, input.Length, cancellationToken);
    }

    /// <summary>Retains exact-length source admission without allocating the declared payload size.</summary>
    /// <param name="input">The original borrowed loose-file or ZIP-entry cursor.</param>
    /// <param name="length">The captured original or declared expanded length.</param>
    /// <param name="cancellationToken">Cancels between Shared's bounded reads and writes.</param>
    /// <returns>An owned snapshot of exactly the admitted extent.</returns>
    private static SeekableInputSnapshot CaptureExact(Stream input, long length, CancellationToken cancellationToken)
    {
        SeekableInputSnapshot snapshot;
        try { snapshot = SeekableInputSnapshot.Create(input, length, cancellationToken); }
        catch (NotSupportedException error)
        {
            throw new IOException("The supplied DLL exceeded its captured length.", error);
        }
        if (snapshot.Length == length) return snapshot;
        snapshot.Dispose();
        throw new EndOfStreamException("The supplied DLL ended before its captured length.");
    }

    /// <summary>
    ///     Applies the existing x86 header checks using only bounded reads from the immutable snapshot.
    /// </summary>
    /// <param name="input">The borrowed read-only snapshot, positioned at zero.</param>
    /// <param name="source">The original path used by unchanged diagnostics.</param>
    /// <param name="fileName">The installed DLL name used by the architecture diagnostic.</param>
    /// <param name="cancellationToken">Cancels before and after bounded header reads.</param>
    /// <exception cref="InvalidDataException">Not a PE file, or built for the wrong architecture.</exception>
    private static void RequireX86(Stream input, string source, string fileName, CancellationToken cancellationToken)
    {
        // MZ header -> e_lfanew at 0x3C -> "PE\0\0" -> COFF header, whose first field is the
        // machine type.
        const int PeOffsetLocation = 0x3C;
        var name = Path.GetFileName(source);

        cancellationToken.ThrowIfCancellationRequested();
        Span<byte> header = stackalloc byte[PeOffsetLocation + 4];
        if (input.Length < header.Length)
            throw new InvalidDataException($"'{name}' is not a Windows DLL.");
        input.ReadExactly(header);
        cancellationToken.ThrowIfCancellationRequested();
        if (header[0] != 'M' || header[1] != 'Z')
        {
            throw new InvalidDataException($"'{name}' is not a Windows DLL.");
        }

        var peOffset = BinaryPrimitives.ReadInt32LittleEndian(header[PeOffsetLocation..]);
        if (peOffset < 0 || peOffset > input.Length - 6)
            throw new InvalidDataException($"'{name}' is not a Windows DLL.");
        input.Position = peOffset;
        Span<byte> coff = stackalloc byte[6];
        input.ReadExactly(coff);
        cancellationToken.ThrowIfCancellationRequested();
        if (coff[0] != 'P' || coff[1] != 'E')
        {
            throw new InvalidDataException($"'{name}' is not a Windows DLL.");
        }

        var machine = BinaryPrimitives.ReadUInt16LittleEndian(coff[4..]);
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
