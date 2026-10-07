using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using AweMultitool.Core.Install;

namespace AweMultitool.Tests.Core.Install;

/// <summary>
///     Covers the two things that can silently do nothing: installing a DLL built for the wrong
///     architecture, and shipping a controls.ini whose widescreen setting is not matched by the
///     DDrawCompat.ini beside it.
/// </summary>
public sealed class LauncherAssetsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("jimmy-assets-").FullName;

    public void Dispose()
    {
        Directory.Delete(_dir, true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    ///     The smallest thing the architecture check will accept or reject: MZ, an e_lfanew pointing at
    ///     a PE signature, and a machine word. Nothing else in the header is read.
    /// </summary>
    private static byte[] FakeDll(ushort machine)
    {
        var bytes = new byte[0x100];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(bytes, 0x3C);
        bytes[0x80] = (byte)'P';
        bytes[0x81] = (byte)'E';
        BitConverter.GetBytes(machine).CopyTo(bytes, 0x84);
        return bytes;
    }

    private string WriteFile(string name, byte[] bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void InstallsA32BitWrapper()
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir, "game")).FullName;
        var source = WriteFile("ddraw-src.dll", FakeDll(0x014C));

        var result = LauncherAssets.DeployWrapper(game, source, false, false, TestContext.Current.CancellationToken);

        Assert.Equal(InstallAction.Applied, result.Action);
        Assert.True(File.Exists(Path.Combine(game, LauncherAssets.WrapperFileName)));
    }

    [Theory]
    [InlineData((ushort)0x8664)] // x64
    [InlineData((ushort)0xAA64)] // ARM64
    public void RefusesADllBuiltForTheWrongArchitecture(ushort machine)
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir, "game")).FullName;
        var source = WriteFile("ddraw-src.dll", FakeDll(machine));

        var ex = Assert.Throws<InvalidDataException>(() => LauncherAssets.DeployWrapper(game, source, false, false, TestContext.Current.CancellationToken));

        Assert.Contains("32-bit", ex.Message, StringComparison.Ordinal);
        // The point of checking before writing: nothing lands in the game directory.
        Assert.False(File.Exists(Path.Combine(game, LauncherAssets.WrapperFileName)));
    }

    [Fact]
    public void RefusesSomethingThatIsNotADllAtAll()
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir, "game")).FullName;
        var source = WriteFile("readme.txt", Encoding.ASCII.GetBytes("not a dll"));

        Assert.Throws<InvalidDataException>(() => LauncherAssets.DeployHook(game, source, false, false, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Path.Combine(game, LauncherAssets.HookFileName)));
    }

    [Fact]
    public void TakesOnlyDdrawDllOutOfAReleaseZip()
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir, "game")).FullName;
        var zip = Path.Combine(_dir, "DDrawCompat.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var s = archive.CreateEntry("ddraw.dll").Open())
            {
                s.Write(FakeDll(0x014C));
            }

            using var readme = new StreamWriter(archive.CreateEntry("README.md").Open());
            readme.Write("# DDrawCompat");
        }

        var result = LauncherAssets.DeployWrapper(game, zip, false, false, TestContext.Current.CancellationToken);

        Assert.Equal(InstallAction.Applied, result.Action);
        Assert.Equal(
            [LauncherAssets.WrapperFileName],
            Directory.GetFiles(game).Select(f => Path.GetFileName(f)!).ToArray());
    }

    [Fact]
    public void RestoreRemovesBothDlls()
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir, "game")).FullName;
        LauncherAssets.DeployWrapper(game, WriteFile("a.dll", FakeDll(0x014C)), false, false, TestContext.Current.CancellationToken);
        LauncherAssets.DeployHook(game, WriteFile("b.dll", FakeDll(0x014C)), false, false, TestContext.Current.CancellationToken);
        LauncherAssets.WriteAll(game);

        LauncherAssets.RemoveAll(game);

        Assert.Empty(Directory.GetFiles(game));
    }

    /// <summary>
    ///     The one pairing a player cannot be expected to get right on their own: asking the engine for
    ///     848x480 without the wrapper offering that mode leaves the game with no renderer, because the
    ///     mode match is exact and unguarded. If the shipped defaults ever drift apart, this fails.
    /// </summary>
    [Fact]
    public void ShippedWidescreenDefaultsAgreeWithTheShippedWrapperConfig()
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir, "game")).FullName;
        LauncherAssets.WriteAll(game);

        var controls = File.ReadAllLines(Path.Combine(game, LauncherAssets.ControlsFileName));
        var wrapper = File.ReadAllText(Path.Combine(game, LauncherAssets.WrapperConfigFileName));

        static string? Setting(string[] lines, string key)
        {
            return lines
                .Select(l => l.Split(';')[0].Trim())
                .FirstOrDefault(l => l.StartsWith(key, StringComparison.OrdinalIgnoreCase) &&
                                     l.Contains('='))
                ?.Split('=')[1].Trim();
        }

        var widescreen = Setting(controls, "Widescreen");
        Assert.Equal("1", widescreen);

        var width = Setting(controls, "Width");
        Assert.NotNull(width);
        Assert.Contains($"{width}x480", wrapper, StringComparison.Ordinal);
    }

    private string WriteLauncherAndRead()
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir, "game")).FullName;
        LauncherAssets.WriteAll(game);
        return File.ReadAllText(Path.Combine(game, LauncherAssets.LauncherFileName));
    }

    /// <summary>
    ///     The launcher retries a failed startup, which it can only do if it waits for the game to
    ///     exit first. Drop the <c>/wait</c> and the batch races past the check, always finds the
    ///     previous run's log, and the whole retry becomes dead code that silently never fires.
    /// </summary>
    [Fact]
    public void LauncherWaitsForTheGameSoItCanSeeHowTheRunEnded()
    {
        var launcher = WriteLauncherAndRead();

        Assert.Matches(@"start\s+""""\s+/wait\s+""%GAMEDIR%\w+\.exe""", launcher);
    }

    /// <summary>
    ///     DDrawCompat names its log after the process it is loaded into, so the log the launcher
    ///     greps is only the right file for the executable the launcher starts. Point the launcher at
    ///     NeutronSW.exe without renaming the log and every run looks like a failure, which turns a
    ///     working game into four launches and an error message.
    /// </summary>
    [Fact]
    public void LauncherChecksTheLogBelongingToTheExecutableItStarts()
    {
        var launcher = WriteLauncherAndRead();

        var exe = Regex
            .Match(launcher, @"start\s+""""\s+/wait\s+""%GAMEDIR%(?<n>\w+)\.exe""").Groups["n"].Value;
        var log = Regex
            .Match(launcher, @"set\s+""LOG=%GAMEDIR%(?<n>[^""]+)\.log""").Groups["n"].Value;

        Assert.NotEmpty(exe);
        Assert.Equal($"DDrawCompat-{exe}", log);
    }

    /// <summary>
    ///     The retry decides whether the renderer came up by looking for a line DDrawCompat writes to
    ///     its log. That only works while the wrapper is actually logging: silence the log in
    ///     DDrawCompat.ini and the launcher can no longer tell a crash from a clean exit, so it stops
    ///     retrying — without any error, and without anything in the launcher having changed.
    /// </summary>
    [Fact]
    public void ShippedWrapperConfigLeavesLoggingOnForTheLauncherToRead()
    {
        var game = Directory.CreateDirectory(Path.Combine(_dir, "game")).FullName;
        LauncherAssets.WriteAll(game);

        var wrapper = File.ReadAllLines(Path.Combine(game, LauncherAssets.WrapperConfigFileName))
            .Select(l => l.Split('#')[0].Trim())
            .FirstOrDefault(l => l.StartsWith("LogLevel", StringComparison.OrdinalIgnoreCase));

        // Absent is fine — DDrawCompat's own default is "info", which logs.
        if (wrapper is not null)
        {
            var level = wrapper.Split('=')[1].Trim();
            Assert.NotEqual("none", level, StringComparer.OrdinalIgnoreCase);
        }
    }
}
