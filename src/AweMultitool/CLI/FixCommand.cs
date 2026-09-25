using System.CommandLine;
using AweMultitool.Core.Install;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>
///     Makes an installed copy of the game run on a modern Windows: removes the disc check and writes
///     the wrapper configuration and launcher it needs.
/// </summary>
/// <remarks>
///     Every step is safe to repeat. Nothing is overwritten that a player might have edited, no
///     executable is written without first confirming the exact bytes being replaced, and
///     <c>--restore</c> undoes the lot. See <c>docs/guides/windows-11.md</c> for what each piece does.
/// </remarks>
public static class FixCommand
{
    /// <summary>Creates the existing fix command with its unchanged options and defaults.</summary>
    /// <returns>The command that formats the common game setup operation's ordered outcomes.</returns>
    public static Command Create()
    {
        var gameDirectoryArgument = new Argument<string>("gamedir")
        {
            Description = "The installed game directory (the folder holding Neutron.exe)"
        };
        var cdCheckOption = new Option<bool>("--cd-check")
        {
            Description = "Only remove the disc check from the executables"
        };
        var launcherOption = new Option<bool>("--launcher")
        {
            Description = "Only write DDrawCompat.ini, controls.ini and the launcher"
        };
        var wrapperOption = new Option<string?>("--ddrawcompat")
        {
            Description = "DDrawCompat release zip, or a ddraw.dll, to install as part of the fix"
        };
        var hookOption = new Option<string?>("--jimmyhook")
        {
            Description = "JimmyHook dinput8.dll to install (controls, widescreen, Alt-Tab)"
        };
        var restoreOption = new Option<bool>("--restore")
        {
            Description = "Undo everything: put the executables back and remove the added files"
        };
        var dryRunOption = new Option<bool>("--dry-run")
        {
            Description = "Report what would happen and write nothing"
        };
        var forceOption = new Option<bool>("--force")
        {
            Description = "Patch an unrecognised build, and replace files that already exist"
        };

        var command = new Command(
            "fix", "Prepare an installed Jimmy Neutron: Boy Genius to run on Windows 11");
        command.Arguments.Add(gameDirectoryArgument);
        command.Options.Add(cdCheckOption);
        command.Options.Add(launcherOption);
        command.Options.Add(wrapperOption);
        command.Options.Add(hookOption);
        command.Options.Add(restoreOption);
        command.Options.Add(dryRunOption);
        command.Options.Add(forceOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(gameDirectoryArgument)!,
            new FixOptions(
                parseResult.GetValue(cdCheckOption),
                parseResult.GetValue(launcherOption),
                parseResult.GetValue(wrapperOption),
                parseResult.GetValue(hookOption),
                parseResult.GetValue(restoreOption),
                parseResult.GetValue(dryRunOption),
                parseResult.GetValue(forceOption)),
            cancellationToken)));

        return command;
    }

    /// <summary>Runs game setup and writes the existing terminal report to the process console.</summary>
    /// <param name="gameDirectory">The independent installed game folder.</param>
    /// <param name="options">The existing command-line step and replacement choices.</param>
    /// <param name="cancellationToken">Stops between complete file actions.</param>
    /// <returns>Zero when the selected sequence completes, or one after an expected file failure.</returns>
    /// <exception cref="OperationCanceledException">Cancellation stops the sequence after completed outcomes are reported.</exception>
    internal static int Execute(
        string gameDirectory, FixOptions options, CancellationToken cancellationToken = default) =>
        Execute(gameDirectory, options, AnsiConsole.Console, cancellationToken);

    /// <summary>Runs the common setup operation while formatting its outcomes through a borrowed console.</summary>
    /// <param name="gameDirectory">The independent installed game folder.</param>
    /// <param name="options">The unchanged command options, mapped directly to the portable request.</param>
    /// <param name="console">The output sink; this method does not replace or dispose it.</param>
    /// <param name="cancellationToken">Stops between complete file actions, preserving already reported outcomes.</param>
    /// <returns>Zero on completion, or one after reporting the first expected file failure.</returns>
    /// <exception cref="ArgumentNullException">Options or console are null.</exception>
    /// <exception cref="OperationCanceledException">The captured sequence was canceled.</exception>
    internal static int Execute(
        string gameDirectory, FixOptions options, IAnsiConsole console, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(console);
        cancellationToken.ThrowIfCancellationRequested();

        if (!Directory.Exists(gameDirectory))
        {
            console.MarkupLine(
                $"[red]Error:[/] Directory not found: {Markup.Escape(gameDirectory)}");
            return 1;
        }

        if (options.DryRun)
        {
            console.MarkupLine("[yellow]Dry run[/] — nothing will be written.");
        }

        var request = new GameSetupRequest(gameDirectory, options.CdCheck, options.Launcher,
            options.WrapperSource, options.HookSource, options.Restore, options.DryRun, options.Force)
        {
            StepCompleted = step => ReportStep(console, step, options.DryRun)
        };
        var outcome = AweOperations.SetupGameAsync(request, cancellationToken).GetAwaiter().GetResult();
        if (outcome.IsCanceled) throw new OperationCanceledException(cancellationToken);
        if (outcome.Error is { } error)
        {
            console.MarkupLine($"[red]Error:[/] {Markup.Escape(error.Message)}");
            return 1;
        }

        if (options.Restore)
        {
            console.MarkupLine(options.DryRun
                ? "\nDry run complete. The [grey].orig[/] backups are always kept."
                : "\nRestored. The [grey].orig[/] backups were kept.");
        }
        else
        {
            console.MarkupLine(options.DryRun
                ? "\nDry run complete. Re-run without [grey]--dry-run[/] to apply."
                : "\nDone. Launch the game through [green]Play Jimmy Neutron.bat[/].");
        }
        return 0;
    }

    /// <summary>Formats a completed file decision or the original optional-component notice.</summary>
    /// <param name="console">The borrowed output sink.</param>
    /// <param name="step">The ordered outcome produced by the shared operation entry point.</param>
    /// <param name="dryRun">Whether applied actions describe intent rather than writes.</param>
    private static void ReportStep(IAnsiConsole console, GameSetupStep step, bool dryRun)
    {
        switch (step.Kind)
        {
            case GameSetupStepKind.MissingWrapper:
                console.MarkupLine(
                    $"  [yellow]![/] {LauncherAssets.WrapperFileName} is not installed. Download DDrawCompat from");
                console.MarkupLine(
                    "    https://github.com/narzoul/DDrawCompat/releases and re-run with --ddrawcompat <zip>.");
                break;
            case GameSetupStepKind.MissingHook:
                console.MarkupLine(
                    $"  [yellow]![/] {LauncherAssets.HookFileName} (JimmyHook) is not installed, so controls.ini");
                console.MarkupLine(
                    "    will not be read. Build it with [grey]src/native/JimmyHook/build.ps1[/] and re-run");
                console.MarkupLine("    with --jimmyhook <path to dinput8.dll>.");
                break;
            case GameSetupStepKind.File:
                var appliedVerb = step.Action switch
                {
                    GameSetupAction.Write => "written",
                    GameSetupAction.Install => "installed",
                    GameSetupAction.Restore => "restored",
                    _ => "patched"
                };
                Report(console, step.FileName, step.Result!, dryRun, appliedVerb);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(step), step.Kind, "Unknown setup outcome kind.");
        }
    }

    /// <summary>
    ///     Prints one step. In a dry run the same outcome is phrased as intent rather than fact, so the
    ///     two modes read identically apart from the tense.
    /// </summary>
    /// <param name="console">The borrowed output sink.</param>
    /// <param name="fileName">The unchanged target file name.</param>
    /// <param name="result">The completed file decision.</param>
    /// <param name="dryRun">Whether writes are described as intended actions.</param>
    /// <param name="appliedVerb">
    ///     What this kind of step does when it acts — an executable is patched, a config file is
    ///     written. Only the call site knows which.
    /// </param>
    private static void Report(
        IAnsiConsole console, string fileName, InstallResult result, bool dryRun, string appliedVerb)
    {
        var (marker, verb) = result.Action switch
        {
            InstallAction.Applied => ("[green]+[/]", dryRun ? $"would be {appliedVerb}" : appliedVerb),
            InstallAction.AlreadyApplied => ("[grey]=[/]", "already done"),
            InstallAction.Removed => ("[green]-[/]", dryRun ? "would be removed" : "removed"),
            _ => ("[grey]-[/]", "skipped")
        };

        console.MarkupLine(
            $"  {marker} {Markup.Escape(fileName)}: {verb} [grey]({Markup.Escape(result.Detail)})[/]");
    }

    /// <summary>Which steps to run, and how.</summary>
    /// <param name="CdCheck">Remove the disc check.</param>
    /// <param name="Launcher">Write the configuration and launcher files.</param>
    /// <param name="WrapperSource">DDrawCompat zip or DLL to install, if any.</param>
    /// <param name="HookSource">JimmyHook dinput8.dll to install, if any.</param>
    /// <param name="Restore">Undo everything instead of applying it.</param>
    /// <param name="DryRun">Decide and report, but write nothing.</param>
    /// <param name="Force">Patch an unrecognised build, and replace existing files.</param>
    internal sealed record FixOptions(
        bool CdCheck,
        bool Launcher,
        string? WrapperSource,
        string? HookSource,
        bool Restore,
        bool DryRun,
        bool Force);
}
