using System.CommandLine;
using AweMultitool.Core.Install;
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

    internal static int Execute(
        string gameDirectory, FixOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();

        var (cdCheck, launcher, wrapperSource, hookSource, restore, dryRun, force) = options;

        if (!Directory.Exists(gameDirectory))
        {
            AnsiConsole.MarkupLine(
                $"[red]Error:[/] Directory not found: {Markup.Escape(gameDirectory)}");
            return 1;
        }

        // No step selected means every step; naming one narrows it to that one. Only the step
        // flags narrow: --ddrawcompat and --jimmyhook supply a file for a step that would run
        // anyway, so "fix <dir> --ddrawcompat <zip>" is a complete install rather than a
        // wrapper-only one.
        var all = !cdCheck && !launcher && !restore;

        if (dryRun)
        {
            AnsiConsole.MarkupLine("[yellow]Dry run[/] — nothing will be written.");
        }

        try
        {
            if (restore)
            {
                return RestoreInstall(gameDirectory, dryRun);
            }

            if (all || cdCheck)
            {
                PatchExecutables(gameDirectory, force, dryRun);
            }

            if (wrapperSource is not null)
            {
                Report(
                    LauncherAssets.WrapperFileName,
                    LauncherAssets.DeployWrapper(gameDirectory, wrapperSource, force, dryRun),
                    dryRun,
                    "installed");
            }
            else if (all && !File.Exists(Path.Combine(gameDirectory, LauncherAssets.WrapperFileName)))
            {
                AnsiConsole.MarkupLine(
                    $"  [yellow]![/] {LauncherAssets.WrapperFileName} is not installed. Download DDrawCompat from");
                AnsiConsole.MarkupLine(
                    "    https://github.com/narzoul/DDrawCompat/releases and re-run with --ddrawcompat <zip>.");
            }

            if (hookSource is not null)
            {
                Report(
                    LauncherAssets.HookFileName,
                    LauncherAssets.DeployHook(gameDirectory, hookSource, force, dryRun),
                    dryRun,
                    "installed");
            }
            else if (all && !File.Exists(Path.Combine(gameDirectory, LauncherAssets.HookFileName)))
            {
                AnsiConsole.MarkupLine(
                    $"  [yellow]![/] {LauncherAssets.HookFileName} (JimmyHook) is not installed, so controls.ini");
                AnsiConsole.MarkupLine(
                    "    will not be read. Build it with [grey]src/native/JimmyHook/build.ps1[/] and re-run");
                AnsiConsole.MarkupLine("    with --jimmyhook <path to dinput8.dll>.");
            }

            if (all || launcher)
            {
                foreach (var (fileName, result) in LauncherAssets.WriteAll(gameDirectory, force, dryRun))
                {
                    Report(fileName, result, dryRun, "written");
                }
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException
                                       or UnauthorizedAccessException or FileNotFoundException)
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(ex.Message)}");
            return 1;
        }

        AnsiConsole.MarkupLine(dryRun
            ? "\nDry run complete. Re-run without [grey]--dry-run[/] to apply."
            : "\nDone. Launch the game through [green]Play Jimmy Neutron.bat[/].");
        return 0;
    }

    private static void PatchExecutables(string gameDirectory, bool force, bool dryRun)
    {
        foreach (var status in CdCheckPatch.Inspect(gameDirectory))
        {
            if (status.State == CdCheckState.Missing && !status.Target.Required)
            {
                continue;
            }

            Report(status.Target.FileName, CdCheckPatch.Apply(status, force, dryRun), dryRun);
        }
    }

    private static int RestoreInstall(string gameDirectory, bool dryRun)
    {
        foreach (var status in CdCheckPatch.Inspect(gameDirectory))
        {
            if (status.State == CdCheckState.Missing && !status.Target.Required)
            {
                continue;
            }

            Report(status.Target.FileName, CdCheckPatch.Restore(status, dryRun), dryRun, "restored");
        }

        foreach (var (fileName, result) in LauncherAssets.RemoveAll(gameDirectory, dryRun))
        {
            Report(fileName, result, dryRun);
        }

        AnsiConsole.MarkupLine(dryRun
            ? "\nDry run complete. The [grey].orig[/] backups are always kept."
            : "\nRestored. The [grey].orig[/] backups were kept.");
        return 0;
    }

    /// <summary>
    ///     Prints one step. In a dry run the same outcome is phrased as intent rather than fact, so the
    ///     two modes read identically apart from the tense.
    /// </summary>
    /// <param name="appliedVerb">
    ///     What this kind of step does when it acts — an executable is patched, a config file is
    ///     written. Only the call site knows which.
    /// </param>
    private static void Report(
        string fileName, InstallResult result, bool dryRun, string appliedVerb = "patched")
    {
        var (marker, verb) = result.Action switch
        {
            InstallAction.Applied => ("[green]+[/]", dryRun ? $"would be {appliedVerb}" : appliedVerb),
            InstallAction.AlreadyApplied => ("[grey]=[/]", "already done"),
            InstallAction.Removed => ("[green]-[/]", dryRun ? "would be removed" : "removed"),
            _ => ("[grey]-[/]", "skipped")
        };

        AnsiConsole.MarkupLine(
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