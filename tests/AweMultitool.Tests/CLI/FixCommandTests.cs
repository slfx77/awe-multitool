using System.CommandLine;
using System.CommandLine.Parsing;
using AweMultitool.CLI;
using AweMultitool.Tests.Core.Install;
using Spectre.Console;

namespace AweMultitool.Tests.CLI;

/// <summary>Preserves fix command flags, terminal codes and text while execution moves to the shared GUI/CLI operation.</summary>
public sealed class FixCommandTests
{
    /// <summary>The original command and every option retain their names and conservative default values.</summary>
    [Fact]
    public void ExistingFlagsAndDefaultSelectionRemainCompatible()
    {
        var parsed = Program.BuildRootCommand().Parse(["fix", "installation"]);
        Assert.Empty(parsed.Errors);
        Assert.Equal("fix", parsed.CommandResult.Command.Name);
        Assert.Equal("installation", parsed.GetValue<string>("gamedir"));
        Assert.False(Value<bool>(parsed, "--cd-check"));
        Assert.False(Value<bool>(parsed, "--launcher"));
        Assert.False(Value<bool>(parsed, "--restore"));
        Assert.False(Value<bool>(parsed, "--dry-run"));
        Assert.False(Value<bool>(parsed, "--force"));
        Assert.Null(Value<string?>(parsed, "--ddrawcompat"));
        Assert.Null(Value<string?>(parsed, "--jimmyhook"));
        var explicitOptions = FixCommand.Create().Parse(["installation", "--cd-check", "--launcher",
            "--restore", "--dry-run", "--force", "--ddrawcompat", "chosen.zip", "--jimmyhook", "hook.dll"]);
        Assert.Empty(explicitOptions.Errors);
        Assert.True(Value<bool>(explicitOptions, "--restore"));
        Assert.True(Value<bool>(explicitOptions, "--force"));
        Assert.Equal("chosen.zip", Value<string>(explicitOptions, "--ddrawcompat"));
        Assert.Equal("hook.dll", Value<string>(explicitOptions, "--jimmyhook"));
        Assert.NotEmpty(FixCommand.Create().Parse([]).Errors);
    }

    /// <summary>Dry-run output remains phrased as intent and leaves the complete installation untouched.</summary>
    [Fact]
    public void LauncherDryRunPreservesExactTextAndWritesNothing()
    {
        using var fixture = new GameSetupFixture();
        var captured = Capture(console => FixCommand.Execute(fixture.GameDirectory,
            new(false, true, null, null, false, true, false), console, TestContext.Current.CancellationToken));

        Assert.Equal(0, captured.Code);
        Assert.Equal("Dry run — nothing will be written.\n" +
            "  + Play Jimmy Neutron.bat: would be written (from the verified default)\n" +
            "  + DDrawCompat.ini: would be written (from the verified default)\n" +
            "  + controls.ini: would be written (from the verified default)\n\n" +
            "Dry run complete. Re-run without --dry-run to apply.\n", captured.Text);
        Assert.Empty(Directory.GetFiles(fixture.GameDirectory));
    }

    /// <summary>A missing path still returns one before printing a dry-run heading and safely displays literal brackets.</summary>
    [Fact]
    public void MissingDirectoryKeepsFailureConvention()
    {
        using var fixture = new GameSetupFixture();
        var absent = Path.Combine(fixture.GameDirectory, "absent[folder]");
        var captured = Capture(console => FixCommand.Execute(absent,
            new(false, false, null, null, false, true, false), console, TestContext.Current.CancellationToken));

        Assert.Equal(1, captured.Code);
        Assert.Equal($"Error: Directory not found: {absent}\n", captured.Text);
        Assert.False(Directory.Exists(absent));
    }

    /// <summary>A later rejected input prints completed work and an error without falsely printing the success footer.</summary>
    /// <returns>Completion after creating only a supplied synthetic input outside the installation.</returns>
    [Fact]
    public async Task LaterFailureKeepsCompletedStepAndFailureExitCode()
    {
        using var fixture = new GameSetupFixture();
        var token = TestContext.Current.CancellationToken;
        var supplied = await fixture.CreateDllAsync("valid-wrapper.dll", 0x14c, token);
        var missing = Path.Combine(fixture.GameDirectory, "missing-hook.dll");
        var captured = Capture(console => FixCommand.Execute(fixture.GameDirectory,
            new(false, true, supplied, missing, false, false, false), console, token));

        Assert.Equal(1, captured.Code);
        Assert.Equal("  + ddraw.dll: installed (copied from valid-wrapper.dll)\n" +
            $"Error: '{missing}' does not exist.\n", captured.Text);
        Assert.DoesNotContain("Done.", captured.Text, StringComparison.Ordinal);
    }

    /// <summary>Pre-canceled invocation retains the original exception behavior before output or writes.</summary>
    [Fact]
    public void PreCanceledCommandDoesNotReportOrWrite()
    {
        using var fixture = new GameSetupFixture();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        using var writer = new StringWriter();
        var console = ConsoleFor(writer);
        Assert.Throws<OperationCanceledException>(() => FixCommand.Execute(fixture.GameDirectory,
            new(false, true, null, null, false, false, false), console, canceled.Token));
        Assert.Empty(writer.ToString());
        Assert.Empty(Directory.GetFiles(fixture.GameDirectory));
    }

    /// <summary>Looks up a real registered option without depending on argument positions.</summary>
    /// <typeparam name="T">The option's existing parsed type.</typeparam>
    /// <param name="parsed">The command-line parser result.</param><param name="name">The invariant CLI option name.</param>
    /// <returns>The parsed option value.</returns>
    private static T? Value<T>(ParseResult parsed, string name) =>
        parsed.GetValue((Option<T>)parsed.CommandResult.Command.Options.Single(option => option.Name == name));

    /// <summary>Captures a borrowed console without replacing global process output.</summary>
    /// <param name="execute">The actual command formatter and operation.</param>
    /// <returns>The terminal code and normalized plain-text output.</returns>
    private static (int Code, string Text) Capture(Func<IAnsiConsole, int> execute)
    {
        using var writer = new StringWriter();
        var code = execute(ConsoleFor(writer));
        return (code, writer.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    /// <summary>Disables console styling and wrapping for exact command-text comparisons.</summary>
    /// <param name="writer">The borrowed output sink.</param><returns>An independent plain console.</returns>
    private static IAnsiConsole ConsoleFor(TextWriter writer)
    {
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(writer),
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors
        });
        console.Profile.Width = 2048;
        return console;
    }
}
