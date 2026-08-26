using System.CommandLine;
using AweMultitool.CLI;
using Spectre.Console;

namespace AweMultitool;

public static class Program
{
    /// <summary>
    /// Every CLI verb, in registration order. Adding a verb means adding its factory here and nowhere
    /// else — the name is picked up automatically by <see cref="IsCliMode"/>.
    /// </summary>
    private static readonly Func<Command>[] CliCommandFactories =
    [
        ArchiveCommand.Create,
        CarveCommand.Create,
        OmtCommand.Create,
        CanvasCommand.Create,
        AudioCommand.Create,
        MeshCommand.Create,
        AseCommand.Create,
        GamCommand.Create,
        ScriptCommand.Create,
        SceneCommand.Create,
        EntityCommand.Create,
        GrannyCommand.Create,
        CaptureCommand.Create,
        FixCommand.Create,
    ];

    private static readonly Lazy<HashSet<string>> CliCommandNames = new(
        static () => CliCommandFactories
            .Select(static factory => factory().Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase));

    [STAThread]
    public static int Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
#if WINDOWS_GUI
        if (!IsCliMode(args))
        {
            return GuiEntryPoint.Run(args);
        }
#endif
        return RunCli(args);
    }

    /// <summary>
    /// The GUI launches only when no verb and no explicit opt-out appears in the arguments, so
    /// <c>AweMultitool archive …</c> stays a console invocation.
    /// </summary>
    internal static bool IsCliMode(string[] args) =>
        args.Length > 0 && args.Any(argument =>
            argument.Equals("--no-gui", StringComparison.OrdinalIgnoreCase) ||
            argument.Equals("-n", StringComparison.OrdinalIgnoreCase) ||
            CliCommandNames.Value.Contains(argument));

    internal static RootCommand BuildRootCommand()
    {
        var rootCommand = new RootCommand("AWE Games asset extraction utilities");

        rootCommand.Options.Add(new Option<bool>("-n", "--no-gui")
        {
            Description = "Run in CLI mode without launching the GUI",
        });

        foreach (var commandFactory in CliCommandFactories)
        {
            rootCommand.Subcommands.Add(commandFactory());
        }

        return rootCommand;
    }

    private static int RunCli(string[] args)
    {
        AnsiConsole.Write(new FigletText("AWE Multitool").Color(Color.Aqua));
        return BuildRootCommand().Parse(args).Invoke();
    }
}
