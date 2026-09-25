using AweMultitool.Core.Install;
using AweMultitool.Core.Operations;

namespace AweMultitool.Tests.Core.Install;

/// <summary>Exercises captured setup requests against synthetic files, including partial writes and safe cancellation.</summary>
public sealed class GameSetupOperationTests
{
    /// <summary>Supplied DLLs do not narrow default steps; original executable bytes remain in the protected backup.</summary>
    /// <returns>Completion after the registered operation installs the complete synthetic setup.</returns>
    [Fact]
    public async Task SuppliedWrapperRetainsDefaultPatchAndLauncherSteps()
    {
        using var fixture = new GameSetupFixture();
        var token = TestContext.Current.CancellationToken;
        var original = await fixture.CreateExecutableAsync(token);
        var wrapper = await fixture.CreateDllAsync("supplied.dll", 0x14c, token);
        var result = await AweOperations.SetupGameAsync(new(fixture.GameDirectory, WrapperSource: wrapper, Force: true), token);

        Assert.True(result.Succeeded);
        Assert.Equal("Neutron.exe", result.Steps[0].FileName);
        Assert.Equal(GameSetupAction.Patch, result.Steps[0].Action);
        Assert.Contains(result.Steps, step => step.Kind == GameSetupStepKind.MissingHook);
        Assert.DoesNotContain(result.Steps, step => step.Kind == GameSetupStepKind.MissingWrapper);
        Assert.Equal(original, await File.ReadAllBytesAsync(fixture.Executable + ".orig", token));
        Assert.Equal(CdCheckPatch.PatchedCode.ToArray(), (await File.ReadAllBytesAsync(fixture.Executable, token))
            .AsSpan(checked((int)CdCheckPatch.Targets[0].Offset), 3).ToArray());
        Assert.True(File.Exists(Path.Combine(fixture.GameDirectory, LauncherAssets.WrapperFileName)));
        Assert.True(File.Exists(Path.Combine(fixture.GameDirectory, LauncherAssets.LauncherFileName)));
    }

    /// <summary>A complete dry run can inspect unknown forced bytes and DLLs without creating backups or support files.</summary>
    /// <returns>Completion after verifying the original installation is byte-identical.</returns>
    [Fact]
    public async Task DryRunLeavesEveryInstallationByteUnchanged()
    {
        using var fixture = new GameSetupFixture();
        var token = TestContext.Current.CancellationToken;
        var original = await fixture.CreateExecutableAsync(token);
        var hook = await fixture.CreateDllAsync("hook.dll", 0x14c, token);
        var result = await new GameSetupOperation().ExecuteAsync(new(fixture.GameDirectory,
            HookSource: hook, Force: true, DryRun: true), token);

        Assert.True(result.Succeeded);
        Assert.True(result.Request.DryRun);
        Assert.Contains(result.Steps, step => step.Action == GameSetupAction.Install);
        Assert.Contains(result.Steps, step => step.Action == GameSetupAction.Write);
        Assert.Equal(fixture.Executable, Assert.Single(Directory.GetFiles(fixture.GameDirectory)));
        Assert.Equal(original, await File.ReadAllBytesAsync(fixture.Executable, token));
    }

    /// <summary>Explicit launcher-only mode leaves executable bytes alone while still honoring supplied wrapper inputs.</summary>
    /// <returns>Completion after inspecting the resulting independent file actions.</returns>
    [Fact]
    public async Task NarrowStepFlagsStillInstallSuppliedFiles()
    {
        using var fixture = new GameSetupFixture();
        var token = TestContext.Current.CancellationToken;
        var original = await fixture.CreateExecutableAsync(token);
        var wrapper = await fixture.CreateDllAsync("wrapper.dll", 0x14c, token);
        var result = await new GameSetupOperation().ExecuteAsync(new(fixture.GameDirectory,
            Launcher: true, WrapperSource: wrapper), token);

        Assert.True(result.Succeeded);
        Assert.DoesNotContain(result.Steps, step => step.Action == GameSetupAction.Patch);
        Assert.Equal(GameSetupAction.Install, result.Steps[0].Action);
        Assert.Equal(original, await File.ReadAllBytesAsync(fixture.Executable, token));
        Assert.False(File.Exists(fixture.Executable + ".orig"));
    }

    /// <summary>A rejected later DLL preserves earlier patch and wrapper outcomes while preventing subsequent configuration writes.</summary>
    /// <returns>Completion after the operation reports the real architecture rejection.</returns>
    [Fact]
    public async Task LaterFailureKeepsEarlierSuccessfulChangesAndResults()
    {
        using var fixture = new GameSetupFixture();
        var token = TestContext.Current.CancellationToken;
        var original = await fixture.CreateExecutableAsync(token);
        var wrapper = await fixture.CreateDllAsync("wrapper.dll", 0x14c, token);
        var hook = await fixture.CreateDllAsync("wrong-hook.dll", 0x8664, token);
        var result = await new GameSetupOperation().ExecuteAsync(new(fixture.GameDirectory,
            WrapperSource: wrapper, HookSource: hook, Force: true), token);

        Assert.False(result.Succeeded);
        Assert.IsType<InvalidDataException>(result.Error);
        Assert.Equal(2, result.Steps.Count);
        Assert.Equal(GameSetupAction.Install, result.Steps[1].Action);
        Assert.Equal(original, await File.ReadAllBytesAsync(fixture.Executable + ".orig", token));
        Assert.True(File.Exists(Path.Combine(fixture.GameDirectory, LauncherAssets.WrapperFileName)));
        Assert.False(File.Exists(Path.Combine(fixture.GameDirectory, LauncherAssets.HookFileName)));
        Assert.False(File.Exists(Path.Combine(fixture.GameDirectory, LauncherAssets.LauncherFileName)));
    }

    /// <summary>A failure inside support-file creation retains the earlier individual write instead of losing the whole group.</summary>
    /// <returns>Completion after the second support path is rejected as a directory.</returns>
    [Fact]
    public async Task ConfigurationFailureRetainsCompletedIndividualFile()
    {
        using var fixture = new GameSetupFixture();
        Directory.CreateDirectory(Path.Combine(fixture.GameDirectory, LauncherAssets.WrapperConfigFileName));
        var result = await new GameSetupOperation().ExecuteAsync(new(fixture.GameDirectory, Launcher: true),
            TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Error);
        Assert.Equal(LauncherAssets.LauncherFileName, Assert.Single(result.Steps).FileName);
        Assert.True(File.Exists(Path.Combine(fixture.GameDirectory, LauncherAssets.LauncherFileName)));
        Assert.False(File.Exists(Path.Combine(fixture.GameDirectory, LauncherAssets.ControlsFileName)));
    }

    /// <summary>Canceling after a completed write stops the next file while retaining the durable result and unchanged options.</summary>
    /// <returns>Completion after between-file cancellation has settled.</returns>
    [Fact]
    public async Task CancellationRetainsCompletedFileWithoutStartingNext()
    {
        using var fixture = new GameSetupFixture();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var request = new GameSetupRequest(fixture.GameDirectory, Launcher: true)
        {
            StepCompleted = _ => cancellation.Cancel()
        };
        var result = await new GameSetupOperation().ExecuteAsync(request, cancellation.Token);

        Assert.True(result.IsCanceled);
        Assert.False(result.Succeeded);
        Assert.Null(result.Error);
        Assert.Equal(LauncherAssets.LauncherFileName, Assert.Single(result.Steps).FileName);
        Assert.True(File.Exists(Path.Combine(fixture.GameDirectory, LauncherAssets.LauncherFileName)));
        Assert.False(File.Exists(Path.Combine(fixture.GameDirectory, LauncherAssets.WrapperConfigFileName)));
    }

    /// <summary>Cancellation before admission leaves the installation untouched and produces no completed file decisions.</summary>
    /// <returns>The explicit canceled result without any background write.</returns>
    [Fact]
    public async Task PreCanceledOperationDoesNotTouchInstallation()
    {
        using var fixture = new GameSetupFixture();
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        var result = await new GameSetupOperation().ExecuteAsync(new(fixture.GameDirectory, Launcher: true), canceled.Token);

        Assert.True(result.IsCanceled);
        Assert.Empty(result.Steps);
        Assert.Empty(Directory.GetFiles(fixture.GameDirectory));
    }

    /// <summary>A failed result observer stops subsequent writes without being mislabeled as a file-processing failure.</summary>
    /// <returns>Completion after the original observer exception escapes and the completed output remains.</returns>
    [Fact]
    public async Task ObserverFailureStopsNextFileAndPreservesItsException()
    {
        using var fixture = new GameSetupFixture();
        var failure = new IOException("result sink failed");
        var request = new GameSetupRequest(fixture.GameDirectory, Launcher: true)
        {
            StepCompleted = _ => throw failure
        };
        var caught = await Assert.ThrowsAsync<IOException>(() => new GameSetupOperation().ExecuteAsync(request,
            TestContext.Current.CancellationToken));

        Assert.Same(failure, caught);
        Assert.True(File.Exists(Path.Combine(fixture.GameDirectory, LauncherAssets.LauncherFileName)));
        Assert.False(File.Exists(Path.Combine(fixture.GameDirectory, LauncherAssets.WrapperConfigFileName)));
    }

    /// <summary>Restore overrides supplied setup options, restores original bytes and retains the exact backup.</summary>
    /// <returns>Completion after the complete apply/restore lifecycle on a synthetic installation.</returns>
    [Fact]
    public async Task RestoreTakesPrecedenceAndKeepsBackup()
    {
        using var fixture = new GameSetupFixture();
        var token = TestContext.Current.CancellationToken;
        var original = await fixture.CreateExecutableAsync(token);
        Assert.True((await new GameSetupOperation().ExecuteAsync(new(fixture.GameDirectory, Force: true), token)).Succeeded);
        var result = await new GameSetupOperation().ExecuteAsync(new(fixture.GameDirectory, CdCheck: true,
            Launcher: true, WrapperSource: "missing-do-not-open.dll", Restore: true), token);

        Assert.True(result.Succeeded);
        Assert.Equal(GameSetupAction.Restore, result.Steps[0].Action);
        Assert.Equal(original, await File.ReadAllBytesAsync(fixture.Executable, token));
        Assert.Equal(original, await File.ReadAllBytesAsync(fixture.Executable + ".orig", token));
        Assert.Equal(2, Directory.GetFiles(fixture.GameDirectory).Length);
    }
}
