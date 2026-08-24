using AweMultitool.Core.Install;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.Core.Install;

/// <summary>
/// The synthetic cases build a file with the right length and the right three bytes in the right
/// place, so the whole decision path runs without the game present. The last test is the one that
/// needs the corpus: only a real executable proves the offsets and hashes are the real ones.
/// </summary>
public sealed class CdCheckPatchTests(TestPaths paths) : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("jimmy-cdcheck-").FullName;

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// A stand-in for the retail executable: correct length, the disc check's prologue at the right
    /// offset, and a target whose "original" hash is whatever this file happens to be.
    /// </summary>
    private (CdCheckTarget Target, string Path) MakeFake(string name = "Neutron.exe")
    {
        var real = CdCheckPatch.Targets[0];
        var path = Path.Combine(_dir, name);

        var bytes = new byte[CdCheckPatch.ExpectedLength];
        CdCheckPatch.OriginalCode.CopyTo(bytes.AsSpan((int)real.Offset));
        File.WriteAllBytes(path, bytes);

        var originalHash = CdCheckPatch.ComputeSha256(path);

        // Compute the patched hash the same way the real table was built: apply the edit, hash, undo.
        CdCheckPatch.PatchedCode.CopyTo(bytes.AsSpan((int)real.Offset));
        File.WriteAllBytes(path, bytes);
        var patchedHash = CdCheckPatch.ComputeSha256(path);

        CdCheckPatch.OriginalCode.CopyTo(bytes.AsSpan((int)real.Offset));
        File.WriteAllBytes(path, bytes);

        return (new CdCheckTarget(name, real.Offset, originalHash, patchedHash, Required: true), path);
    }

    [Fact]
    public void PatchesTheThreeBytesAndNothingElse()
    {
        var (target, path) = MakeFake();
        var before = File.ReadAllBytes(path);

        var result = CdCheckPatch.Apply(CdCheckPatch.Inspect(_dir, target));

        Assert.Equal(InstallAction.Applied, result.Action);
        var after = File.ReadAllBytes(path);
        Assert.Equal(before.Length, after.Length);

        var differing = Enumerable.Range(0, before.Length).Where(i => before[i] != after[i]).ToList();
        Assert.Equal([(int)target.Offset, (int)target.Offset + 1, (int)target.Offset + 2], differing);
        Assert.Equal(target.PatchedSha256, CdCheckPatch.ComputeSha256(path));
    }

    [Fact]
    public void WritesABackupBeforePatching()
    {
        var (target, path) = MakeFake();
        var original = File.ReadAllBytes(path);

        CdCheckPatch.Apply(CdCheckPatch.Inspect(_dir, target));

        Assert.Equal(original, File.ReadAllBytes(path + CdCheckPatch.BackupSuffix));
    }

    [Fact]
    public void NeverOverwritesAnExistingBackup()
    {
        var (target, path) = MakeFake();
        var backup = path + CdCheckPatch.BackupSuffix;
        File.WriteAllText(backup, "an older, more pristine copy");

        CdCheckPatch.Apply(CdCheckPatch.Inspect(_dir, target));

        Assert.Equal("an older, more pristine copy", File.ReadAllText(backup));
    }

    [Fact]
    public void SecondRunReportsAlreadyPatchedAndWritesNothing()
    {
        var (target, path) = MakeFake();
        CdCheckPatch.Apply(CdCheckPatch.Inspect(_dir, target));
        var afterFirst = File.ReadAllBytes(path);

        var second = CdCheckPatch.Apply(CdCheckPatch.Inspect(_dir, target));

        Assert.Equal(InstallAction.AlreadyApplied, second.Action);
        Assert.Equal(afterFirst, File.ReadAllBytes(path));
    }

    [Fact]
    public void RefusesAnUnknownBuildAndLeavesItAlone()
    {
        var (target, path) = MakeFake();
        // Same length and same prologue, but no longer either known hash.
        var bytes = File.ReadAllBytes(path);
        bytes[0x2000] = 0xFF;
        File.WriteAllBytes(path, bytes);

        var status = CdCheckPatch.Inspect(_dir, target);
        Assert.Equal(CdCheckState.Unknown, status.State);

        Assert.Throws<InvalidDataException>(() => CdCheckPatch.Apply(status));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + CdCheckPatch.BackupSuffix));
    }

    [Fact]
    public void ForcedPatchStillRefusesWhenTheBytesAreWrong()
    {
        var (target, path) = MakeFake();
        var bytes = File.ReadAllBytes(path);
        // Break the prologue itself: --force waives the hash allow-list, never this check.
        bytes[(int)target.Offset] = 0x90;
        File.WriteAllBytes(path, bytes);

        Assert.Throws<InvalidDataException>(
            () => CdCheckPatch.Apply(CdCheckPatch.Inspect(_dir, target), force: true));
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void DryRunDecidesWithoutWriting()
    {
        var (target, path) = MakeFake();
        var before = File.ReadAllBytes(path);

        var result = CdCheckPatch.Apply(CdCheckPatch.Inspect(_dir, target), dryRun: true);

        Assert.Equal(InstallAction.Applied, result.Action);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.False(File.Exists(path + CdCheckPatch.BackupSuffix));
    }

    [Fact]
    public void RestoreReturnsTheOriginalBytes()
    {
        var (target, path) = MakeFake();
        var original = File.ReadAllBytes(path);
        CdCheckPatch.Apply(CdCheckPatch.Inspect(_dir, target));

        var result = CdCheckPatch.Restore(CdCheckPatch.Inspect(_dir, target));

        Assert.Equal(InstallAction.Applied, result.Action);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.True(File.Exists(path + CdCheckPatch.BackupSuffix));
    }

    /// <summary>
    /// The one test that uses a real executable. The synthetic cases prove the logic; this proves the
    /// offsets and the published hashes describe the actual 2001 build.
    /// </summary>
    [Fact]
    public void RealExecutablesPatchToThePublishedHashes()
    {
        Assert.SkipUnless(paths.HasBackups, "Sample/Backups is not present.");

        foreach (var target in CdCheckPatch.Targets)
        {
            var source = Path.Combine(paths.BackupsDir!, target.FileName + CdCheckPatch.BackupSuffix);
            if (!File.Exists(source))
            {
                continue;
            }

            var working = Path.Combine(_dir, target.FileName);
            File.Copy(source, working, overwrite: true);
            File.Delete(Path.Combine(_dir, target.FileName + CdCheckPatch.BackupSuffix));

            var status = CdCheckPatch.Inspect(_dir, target);
            Assert.Equal(CdCheckState.Original, status.State);
            Assert.Equal(CdCheckPatch.ExpectedLength, new FileInfo(working).Length);

            CdCheckPatch.Apply(status);

            Assert.Equal(target.PatchedSha256, CdCheckPatch.ComputeSha256(working));
        }
    }
}
