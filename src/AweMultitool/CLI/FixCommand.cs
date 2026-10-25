using System.Globalization;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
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
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Creates the existing fix command with its unchanged options and defaults.</summary>
    /// <returns>The command that formats the common game setup operation's ordered outcomes.</returns>
    public static Command Create()
    {
        var gameDirectoryArgument = new Argument<string>("gamedir")
        {
            Description = Strings.GetString("Cli.Fix.GameDirectory.Description")
        };
        var cdCheckOption = new Option<bool>("--cd-check")
        {
            Description = Strings.GetString("Cli.Fix.CdCheck.Description")
        };
        var launcherOption = new Option<bool>("--launcher")
        {
            Description = Strings.GetString("Cli.Fix.Launcher.Description")
        };
        var wrapperOption = new Option<string?>("--ddrawcompat")
        {
            Description = Strings.GetString("Cli.Fix.Wrapper.Description")
        };
        var hookOption = new Option<string?>("--jimmyhook")
        {
            Description = Strings.GetString("Cli.Fix.Hook.Description")
        };
        var restoreOption = new Option<bool>("--restore")
        {
            Description = Strings.GetString("Cli.Fix.Restore.Description")
        };
        var dryRunOption = new Option<bool>("--dry-run")
        {
            Description = Strings.GetString("Cli.Fix.DryRun.Description")
        };
        var forceOption = new Option<bool>("--force")
        {
            Description = Strings.GetString("Cli.Fix.Force.Description")
        };

        var command = new Command(
            "fix", Strings.GetString("Cli.Fix.Description"));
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
                string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Fix.ErrorDirectoryNotFound"), Markup.Escape(gameDirectory)));
            return 1;
        }

        if (options.DryRun)
        {
            console.MarkupLine(Strings.GetString("Cli.Fix.DryRunNothingWillBeWritten"));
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
            console.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Fix.Error"), Markup.Escape(error.Message)));
            return 1;
        }

        if (options.Restore)
        {
            console.MarkupLine(options.DryRun
                ? Strings.GetString("Cli.Fix.DryRunCompleteTheOrigBackupsAre")
                : Strings.GetString("Cli.Fix.RestoredTheOrigBackupsWereKept"));
        }
        else
        {
            console.MarkupLine(options.DryRun
                ? Strings.GetString("Cli.Fix.DryRunCompleteReRunWithoutDry")
                : Strings.GetString("Cli.Fix.DoneLaunchTheGameThroughPlayJimmy"));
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
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Fix.IsNotInstalledDownloadDDrawCompatFrom"), LauncherAssets.WrapperFileName));
                console.MarkupLine(
                    Strings.GetString("Cli.Fix.HttpsGithubComNarzoulDDrawCompatReleasesAnd"));
                break;
            case GameSetupStepKind.MissingHook:
                console.MarkupLine(
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Fix.JimmyHookIsNotInstalledSoControlsIni"), LauncherAssets.HookFileName));
                console.MarkupLine(
                    Strings.GetString("Cli.Fix.WillNotBeReadBuildItWith"));
                console.MarkupLine(Strings.GetString("Cli.Fix.WithJimmyhookPathToDinput8Dll"));
                break;
            case GameSetupStepKind.File:
                var appliedVerb = step.Action switch
                {
                    GameSetupAction.Write => Strings.GetString("Cli.Fix.Written"),
                    GameSetupAction.Install => Strings.GetString("Cli.Fix.Installed"),
                    GameSetupAction.Restore => Strings.GetString("Cli.Fix.Restored"),
                    _ => Strings.GetString("Cli.Fix.Patched")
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
            InstallAction.Applied => ("[green]+[/]", dryRun ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Fix.WouldBe"), appliedVerb) : appliedVerb),
            InstallAction.AlreadyApplied => ("[grey]=[/]", Strings.GetString("Cli.Fix.AlreadyDone")),
            InstallAction.Removed => ("[green]-[/]", dryRun ? Strings.GetString("Cli.Fix.WouldBeRemoved") : Strings.GetString("Cli.Fix.Removed")),
            _ => ("[grey]-[/]", Strings.GetString("Cli.Fix.Skipped"))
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
