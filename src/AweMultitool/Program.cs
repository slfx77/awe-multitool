using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using AweMultitool.CLI;
using Spectre.Console;

namespace AweMultitool;

public static class Program
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>
    ///     Every CLI verb, in registration order. Adding a verb means adding its factory here and nowhere
    ///     else — the name is picked up automatically by <see cref="IsCliMode" />.
    /// </summary>
    private static readonly Func<Command>[] CliCommandFactories =
    [
        ArchiveCommand.Create,
        ArchiveBrowseCommand.Create,
        CarveCommand.Create,
        OmtCommand.Create,
        CanvasCommand.Create,
        AudioCommand.Create,
        MeshCommand.Create,
        AseCommand.Create,
        GamCommand.Create,
        ScriptCommand.Create,
        DialogueAudioCommand.Create,
        SceneCommand.Create,
        EntityCommand.Create,
        GrannyCommand.Create,
        CaptureCommand.Create,
        GenerateActorThumbnailsCommand.Create,
        CapabilitiesCommand.Create,
        PreferencesCommand.Create,
        FixCommand.Create
    ];

    private static readonly Lazy<HashSet<string>> CliCommandNames = new(static () => CliCommandFactories
        .Select(static factory => factory().Name)
        .ToHashSet(StringComparer.OrdinalIgnoreCase));

    [STAThread]
    public static int Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length > 0 && args[0] == "--viewer-parity")
        {
            try
            {
#if WINDOWS_GUI
                var options = Core.CommandLine.ViewerParityOptions.Parse(args);
                return GuiEntryPoint.Run(args, options);
#else
                _ = Core.CommandLine.ViewerParityOptions.Parse(args);
                Console.Error.WriteLine(Strings.GetString("Cli.Root.ViewerParityRequiresTheWindowsGUIBuild"));
                return 1;
#endif
            }
            catch (ArgumentException exception)
            {
                Console.Error.WriteLine(exception.Message);
                return 1;
            }
        }
#if WINDOWS_GUI
        if (!IsCliMode(args))
        {
            return GuiEntryPoint.Run(args);
        }
#endif
        return RunCli(args);
    }

    /// <summary>
    ///     The GUI launches only when no verb and no explicit opt-out appears in the arguments, so
    ///     <c>AweMultitool archive …</c> stays a console invocation.
    /// </summary>
    internal static bool IsCliMode(string[] args)
    {
        return args.Length > 0 && args.Any(argument =>
            argument.Equals("--no-gui", StringComparison.OrdinalIgnoreCase) ||
            argument.Equals("-n", StringComparison.OrdinalIgnoreCase) ||
            CliCommandNames.Value.Contains(argument));
    }

    internal static RootCommand BuildRootCommand()
    {
        var rootCommand = new RootCommand(Strings.GetString("Cli.Root.Description"));

        rootCommand.Options.Add(new Option<bool>("-n", "--no-gui")
        {
            Description = Strings.GetString("Cli.Root.RunInCLIModeWithoutLaunchingThe")
        });

        foreach (var commandFactory in CliCommandFactories)
        {
            rootCommand.Subcommands.Add(commandFactory());
        }

        return rootCommand;
    }

    /// <summary>Keeps structured reports free of the banner used by existing human-readable commands.</summary>
    private static int RunCli(string[] args)
    {
        var parsed = BuildRootCommand().Parse(args);
        if (parsed.CommandResult.Command.Name is not ("dialogue-audio" or "archive-browse" or "capabilities") &&
            !(parsed.CommandResult.Command.Name is "formats" or "info" or "dump" or "validate" or "fidelity" or "convert" or "package" &&
              parsed.CommandResult.Parent is System.CommandLine.Parsing.CommandResult { Command.Name: "mesh" }))
            AnsiConsole.Write(new FigletText("AWE Multitool").Color(Color.Aqua));
        return parsed.Invoke();
    }
}
