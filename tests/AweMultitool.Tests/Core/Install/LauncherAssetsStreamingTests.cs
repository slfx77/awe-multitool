using System.IO.Compression;
using System.Security.Cryptography;
using AweMultitool.Core.Install;

namespace AweMultitool.Tests.Core.Install;

/// <summary>Exercises bounded DLL deployment and staged publication using only synthetic installation fixtures.</summary>
public sealed class LauncherAssetsStreamingTests
{
    /// <summary>Loose and compressed inputs preserve every byte without a whole-DLL managed allocation.</summary>
    /// <param name="zipped">Whether the supplied source is a release-style ZIP with duplicate basenames.</param>
    /// <returns>Completion after exact output hashing and exclusive input reopening.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LargeDllStreamsExactBytesWithBoundedAllocation(bool zipped)
    {
        using var fixture = new GameSetupFixture();
        var token = TestContext.Current.CancellationToken;
        var source = await fixture.CreateDllAsync("supplied.dll", 0x14c, token);
        LauncherAssets.DeployWrapper(fixture.GameDirectory, source, true, false, token);
        using (var file = File.Open(source, FileMode.Open, FileAccess.Write, FileShare.None))
            file.SetLength(8L * 1024 * 1024);
        var expectedHash = await HashAsync(source, token);
        var selected = source;
        if (zipped)
        {
            selected = Path.ChangeExtension(source, ".zip");
            await using var archive = await ZipFile.OpenAsync(selected, ZipArchiveMode.Create, token);
            await using (var entry = await archive.CreateEntry("x86/DDRAW.DLL").OpenAsync(token))
            await using (var input = File.OpenRead(source))
                await input.CopyToAsync(entry, token);
            await using var ignored = await archive.CreateEntry("later/ddraw.dll").OpenAsync(token);
            await ignored.WriteAsync("not the first matching entry"u8.ToArray(), token);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = LauncherAssets.DeployWrapper(fixture.GameDirectory, selected, true, false, token);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.Current.TestOutputHelper?.WriteLine($"DLL deployment: zipped={zipped}, sourceBytes={8L * 1024 * 1024}, allocatedCallerBytes={allocated}.");

        Assert.Equal(InstallAction.Applied, result.Action);
        Assert.InRange(allocated, 0, 1024 * 1024);
        var destination = Path.Combine(fixture.GameDirectory, LauncherAssets.WrapperFileName);
        Assert.Equal(8L * 1024 * 1024, new FileInfo(destination).Length);
        Assert.Equal(expectedHash, await HashAsync(destination, token));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(fixture.GameDirectory)));
        using var exclusive = File.Open(selected, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>Failed architecture or truncated-header validation cannot replace an existing forced destination.</summary>
    /// <param name="failure">The invalid original source shape.</param>
    /// <returns>Completion after verifying preserved output and released source ownership.</returns>
    [Theory]
    [InlineData("x64")]
    [InlineData("signature")]
    [InlineData("truncated")]
    public async Task InvalidForcedInputPreservesDestination(string failure)
    {
        using var fixture = new GameSetupFixture();
        var token = TestContext.Current.CancellationToken;
        var source = await fixture.CreateDllAsync("invalid.dll", failure == "x64" ? (ushort)0x8664 : (ushort)0x14c, token);
        if (failure == "signature") await File.WriteAllTextAsync(source, "not a DLL", token);
        if (failure == "truncated")
        {
            using var file = File.Open(source, FileMode.Open, FileAccess.Write, FileShare.None);
            file.SetLength(0x84);
        }
        var destination = Path.Combine(fixture.GameDirectory, LauncherAssets.WrapperFileName);
        await File.WriteAllTextAsync(destination, "existing installation", token);

        var error = Assert.Throws<InvalidDataException>(() =>
            LauncherAssets.DeployWrapper(fixture.GameDirectory, source, true, false, token));

        Assert.Contains(failure == "x64" ? "32-bit" : "not a Windows DLL", error.Message, StringComparison.Ordinal);
        Assert.Equal("existing installation", await File.ReadAllTextAsync(destination, token));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(fixture.GameDirectory)));
        using var exclusive = File.Open(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>Cancellation before work or after the first real staged write preserves old output and removes partial staging.</summary>
    /// <param name="beforeCopy">Whether cancellation precedes capture instead of following an observed staged write.</param>
    /// <returns>Completion after the unchanged destination and source release are observed.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanceledForcedDeploymentPreservesDestination(bool beforeCopy)
    {
        using var fixture = new GameSetupFixture();
        var token = TestContext.Current.CancellationToken;
        var source = await fixture.CreateDllAsync("supplied.dll", 0x14c, token);
        using (var file = File.Open(source, FileMode.Open, FileAccess.Write, FileShare.None)) file.SetLength(200_003);
        var destination = Path.Combine(fixture.GameDirectory, LauncherAssets.WrapperFileName);
        await File.WriteAllTextAsync(destination, "existing installation", token);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        long written = 0;
        if (beforeCopy) await cancellation.CancelAsync();

        var error = Assert.ThrowsAny<OperationCanceledException>(() => LauncherAssets.DeployWrapper(
            fixture.GameDirectory, source, true, false, bytes =>
            {
                written = bytes;
                cancellation.Cancel();
            }, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        if (beforeCopy) Assert.Equal(0, written);
        else Assert.InRange(written, 1, 65_536);
        Assert.Equal("existing installation", await File.ReadAllTextAsync(destination, token));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(fixture.GameDirectory)));
        using var exclusive = File.Open(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.CanWrite);
    }

    /// <summary>The original source closes before forced self-replacement; dry-run and non-force behavior remain unchanged.</summary>
    /// <returns>Completion after validating exact self-deployment, skip and dry-run outcomes.</returns>
    [Fact]
    public async Task SelfDeploymentSkipAndDryRunPreserveExistingContracts()
    {
        using var fixture = new GameSetupFixture();
        var token = TestContext.Current.CancellationToken;
        var source = await fixture.CreateDllAsync("hook.dll", 0x14c, token);
        LauncherAssets.DeployHook(fixture.GameDirectory, source, false, false, token);
        var destination = Path.Combine(fixture.GameDirectory, LauncherAssets.HookFileName);
        var expected = await File.ReadAllBytesAsync(destination, token);

        Assert.Equal(InstallAction.Applied, LauncherAssets.DeployHook(fixture.GameDirectory, destination, true, false, token).Action);
        Assert.Equal(expected, await File.ReadAllBytesAsync(destination, token));
        await File.WriteAllTextAsync(source, "invalid but skipped", token);
        Assert.Equal(InstallAction.Skipped, LauncherAssets.DeployHook(fixture.GameDirectory, source, false, false, token).Action);
        Assert.Equal(expected, await File.ReadAllBytesAsync(destination, token));
        var valid = await fixture.CreateDllAsync("valid.dll", 0x14c, token);
        Assert.Equal(InstallAction.Applied, LauncherAssets.DeployHook(fixture.GameDirectory, valid, true, true, token).Action);
        Assert.Equal(InstallAction.Applied, LauncherAssets.DeployWrapper(fixture.GameDirectory, valid, false, true, token).Action);
        Assert.Equal(expected, await File.ReadAllBytesAsync(destination, token));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(fixture.GameDirectory)));
        var missing = Path.Combine(fixture.GameDirectory, "missing");
        Assert.Equal(InstallAction.Applied, LauncherAssets.DeployWrapper(missing, valid, false, true, token).Action);
        Assert.False(Directory.Exists(missing));
        Assert.Throws<DirectoryNotFoundException>(() => LauncherAssets.DeployWrapper(missing, valid, false, false, token));
        Assert.False(Directory.Exists(missing));
    }

    /// <summary>Changing the original after capture cannot alter bytes already admitted for staged publication.</summary>
    /// <returns>Completion after both changed original and exact unchanged output are verified.</returns>
    [Fact]
    public async Task StagedBytesRemainTheValidatedSnapshotWhenOriginalChanges()
    {
        using var fixture = new GameSetupFixture();
        var token = TestContext.Current.CancellationToken;
        var source = await fixture.CreateDllAsync("supplied.dll", 0x14c, token);
        var expected = await File.ReadAllBytesAsync(source, token);
        var observed = false;

        var result = LauncherAssets.DeployWrapper(fixture.GameDirectory, source, false, false, _ =>
        {
            observed = true;
            using var original = File.Open(source, FileMode.Open, FileAccess.Write, FileShare.None);
            original.WriteByte(0);
        }, token);

        Assert.True(observed);
        Assert.Equal(InstallAction.Applied, result.Action);
        Assert.Equal(expected, await File.ReadAllBytesAsync(Path.Combine(fixture.GameDirectory, LauncherAssets.WrapperFileName), token));
        Assert.Equal(0, (await File.ReadAllBytesAsync(source, token))[0]);
    }

    /// <summary>A destination collision is reported without leaving the staged DLL behind.</summary>
    /// <returns>Completion after verifying the existing directory and absence of temporary output files.</returns>
    [Fact]
    public async Task PublicationFailureRetiresStaging()
    {
        using var fixture = new GameSetupFixture();
        var token = TestContext.Current.CancellationToken;
        var source = await fixture.CreateDllAsync("supplied.dll", 0x14c, token);
        var destination = Path.Combine(fixture.GameDirectory, LauncherAssets.WrapperFileName);
        Directory.CreateDirectory(destination);

        var error = Record.Exception(() => LauncherAssets.DeployWrapper(fixture.GameDirectory, source, true, false, token));
        Assert.True(error is IOException or UnauthorizedAccessException,
            $"Expected an I/O or access-denial publication failure, observed {error?.GetType().FullName ?? "no exception"}.");

        Assert.True(Directory.Exists(destination));
        Assert.Empty(Directory.GetFiles(fixture.GameDirectory));
    }

    /// <summary>Hashes fixture and destination streams without allocating the complete synthetic DLL.</summary>
    /// <param name="path">A fixture-owned file.</param>
    /// <param name="cancellationToken">Cancels the bounded hash reads.</param>
    /// <returns>The exact SHA-256 bytes.</returns>
    private static async Task<byte[]> HashAsync(string path, CancellationToken cancellationToken)
    {
        await using var input = File.OpenRead(path);
        return await SHA256.HashDataAsync(input, cancellationToken);
    }
}
