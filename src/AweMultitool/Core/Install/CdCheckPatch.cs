using System.Globalization;
using System.Security.Cryptography;

namespace AweMultitool.Core.Install;

/// <summary>
///     Removes the disc check from the game's executables.
/// </summary>
/// <remarks>
///     Both builds open the routine that asks whether the CD is in the drive with the same prologue,
///     <c>sub esp, 0x28</c>. Overwriting those three bytes with <c>mov al, 1; ret</c> makes the routine
///     answer "yes" without running: three bytes, no relocations touched, no change in file size. The
///     two offsets differ only because the executables are separate links of the same code.
/// </remarks>
public static class CdCheckPatch
{
    /// <summary>Every known retail executable is exactly this long.</summary>
    public const long ExpectedLength = 1_019_904;

    /// <summary>Suffix of the backup written beside a file before it is patched.</summary>
    public const string BackupSuffix = ".orig";

    /// <summary>The disc check's prologue, <c>sub esp, 0x28</c>.</summary>
    public static ReadOnlySpan<byte> OriginalCode => [0x83, 0xEC, 0x28];

    /// <summary>The replacement, <c>mov al, 1</c> then <c>ret</c> — "the disc is present".</summary>
    public static ReadOnlySpan<byte> PatchedCode => [0xB0, 0x01, 0xC3];

    /// <summary>
    ///     The executables this patch knows, hashes measured from the 2001-10-01 retail PC build.
    /// </summary>
    public static IReadOnlyList<CdCheckTarget> Targets { get; } =
    [
        new(
            "Neutron.exe",
            0x5E860,
            "F5281076E1A2492F2D61F87AAE3F4544B6D0F535EBE33F9FBB6F78710FE1AEA8",
            "5A6384DBE2EDE47E18F946C3B3FE5C4B0814D6DF49CD8405DF427F8A93815378",
            true),
        new(
            "NeutronSW.exe",
            0x5E920,
            "0BBC2A37FD1C089CD475E4CA688D2BD33E59444C4F3629A9F9135CDF765976F5",
            "E6784AC86E80C2ECB8DE4A235EFE02F8F5DCF358AA7687AADC5577551967A6B3",
            false)
    ];

    /// <summary>Measures every known executable in <paramref name="gameDirectory" />.</summary>
    public static IReadOnlyList<CdCheckStatus> Inspect(string gameDirectory)
    {
        return [.. Targets.Select(target => Inspect(gameDirectory, target))];
    }

    /// <summary>Measures one executable without touching it.</summary>
    public static CdCheckStatus Inspect(string gameDirectory, CdCheckTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        var path = Path.Combine(gameDirectory, target.FileName);
        if (!File.Exists(path))
        {
            return new CdCheckStatus(target, path, CdCheckState.Missing, null);
        }

        var hash = ComputeSha256(path);
        return new CdCheckStatus(target, path, Classify(hash, target), hash);
    }

    /// <summary>
    ///     Patches one executable in place, backing it up first.
    /// </summary>
    /// <param name="status">A fresh measurement of the file, from <see cref="Inspect(string, CdCheckTarget)" />.</param>
    /// <param name="force">Waive the hash allow-list for a build that is not recognised.</param>
    /// <param name="dryRun">Decide and report, but write nothing.</param>
    /// <remarks>
    ///     The check that the three bytes about to be overwritten really are the disc check's prologue is
    ///     unconditional: <paramref name="force" /> waives the hash allow-list only, never that. An
    ///     existing backup is never overwritten, so re-running after a hand edit cannot destroy the one
    ///     pristine copy on disk.
    /// </remarks>
    /// <exception cref="InvalidDataException">
    ///     The build is unrecognised and <paramref name="force" /> is not set, the bytes at the offset are
    ///     not the prologue, or the patched file did not hash to the expected value.
    /// </exception>
    public static InstallResult Apply(CdCheckStatus status, bool force = false, bool dryRun = false)
    {
        ArgumentNullException.ThrowIfNull(status);

        switch (status.State)
        {
            case CdCheckState.Missing:
                return new InstallResult(InstallAction.Skipped, "not present");

            case CdCheckState.Patched:
                return new InstallResult(InstallAction.AlreadyApplied, "patched build");

            case CdCheckState.Unknown when !force:
                throw new InvalidDataException(
                    $"'{status.FilePath}' hashes to {status.Sha256}, which is neither the retail nor " +
                    "the patched build this tool knows. Nothing was written. Pass --force to patch it anyway.");
        }

        // Read-only, and before the backup, so a mismatch leaves the directory exactly as it was.
        VerifyCode(status, OriginalCode);

        var backupPath = status.FilePath + BackupSuffix;
        var backupExisted = File.Exists(backupPath);
        var build = status.State == CdCheckState.Original ? "retail build" : "unrecognised build, forced";
        var backupNote = backupExisted
            ? $"backup {Path.GetFileName(backupPath)} kept"
            : $"backed up to {Path.GetFileName(backupPath)}";

        if (dryRun)
        {
            return new InstallResult(InstallAction.Applied, $"{build}, {backupNote}");
        }

        if (!backupExisted)
        {
            File.Copy(status.FilePath, backupPath);
        }

        WriteCode(status.FilePath, status.Target.Offset, PatchedCode);

        // Only a recognised build has a known destination hash to land on.
        if (status.State == CdCheckState.Original)
        {
            var hash = ComputeSha256(status.FilePath);
            if (!Matches(hash, status.Target.PatchedSha256))
            {
                WriteCode(status.FilePath, status.Target.Offset, OriginalCode);
                throw new InvalidDataException(
                    $"'{status.FilePath}' hashed to {hash} after patching, expected " +
                    $"{status.Target.PatchedSha256}. The three bytes were put back.");
            }
        }

        return new InstallResult(InstallAction.Applied, $"{build}, {backupNote}");
    }

    /// <summary>
    ///     Puts the backup back over the executable, keeping the backup.
    /// </summary>
    /// <param name="status">A fresh measurement of the file.</param>
    /// <param name="dryRun">Decide and report, but write nothing.</param>
    public static InstallResult Restore(CdCheckStatus status, bool dryRun = false)
    {
        ArgumentNullException.ThrowIfNull(status);

        if (status.State == CdCheckState.Missing)
        {
            return new InstallResult(InstallAction.Skipped, "not present");
        }

        var backupPath = status.FilePath + BackupSuffix;
        if (!File.Exists(backupPath))
        {
            return status.State == CdCheckState.Original
                ? new InstallResult(InstallAction.AlreadyApplied, "retail build")
                : new InstallResult(
                    InstallAction.Skipped,
                    $"no {Path.GetFileName(backupPath)} to restore from");
        }

        if (status.State == CdCheckState.Original)
        {
            return new InstallResult(InstallAction.AlreadyApplied, "retail build");
        }

        if (!dryRun)
        {
            File.Copy(backupPath, status.FilePath, true);
        }

        return new InstallResult(
            InstallAction.Applied, $"restored from {Path.GetFileName(backupPath)}");
    }

    /// <summary>The uppercase hex SHA-256 of a file.</summary>
    public static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static bool Matches(string hash, string expected)
    {
        return hash.Equals(expected, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Places a measured file against the two hashes known for it. Anything else is
    ///     <see cref="CdCheckState.Unknown" /> — a build this tool has never seen, which
    ///     <see cref="Apply" /> refuses to touch without <c>force</c>.
    /// </summary>
    private static CdCheckState Classify(string hash, CdCheckTarget target)
    {
        if (Matches(hash, target.OriginalSha256))
        {
            return CdCheckState.Original;
        }

        return Matches(hash, target.PatchedSha256) ? CdCheckState.Patched : CdCheckState.Unknown;
    }

    private static void VerifyCode(CdCheckStatus status, ReadOnlySpan<byte> expected)
    {
        Span<byte> found = stackalloc byte[expected.Length];
        using (var file = File.OpenRead(status.FilePath))
        {
            file.Position = status.Target.Offset;
            file.ReadExactly(found);
        }

        if (!found.SequenceEqual(expected))
        {
            throw new InvalidDataException(
                $"'{status.FilePath}' holds {Format(found)} at 0x{status.Target.Offset:X}, expected " +
                $"{Format(expected)}. Nothing was written.");
        }
    }

    private static void WriteCode(string path, long offset, ReadOnlySpan<byte> code)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
        file.Position = offset;
        file.Write(code);
    }

    private static string Format(ReadOnlySpan<byte> bytes)
    {
        return string.Join(' ', bytes.ToArray().Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
    }
}