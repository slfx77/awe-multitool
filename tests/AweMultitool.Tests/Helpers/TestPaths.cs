[assembly: AssemblyFixture(typeof(TestPaths))]

namespace AweMultitool.Tests.Helpers;

/// <summary>
///     Locates the gitignored game-data corpus. Tests that need it skip when it is absent, so a clone
///     without <c>Sample/</c> still runs green.
/// </summary>
public sealed class TestPaths
{
    /// <summary>Corpus build directory name, following <c>Game (YYYY-M-D, Platform - Kind)</c>.</summary>
    public const string BuildName = "Jimmy Neutron Boy Genius (2001-10-2, PC - Final)";

    /// <summary>
    ///     Every build the corpus can hold, by the directory name it is staged under.
    /// </summary>
    /// <remarks>
    ///     Dates are the disc's primary volume descriptor, except for the three re-presses whose
    ///     <c>DATA1.CAB</c> predates it by more than a year: <i>The SpongeBob SquarePants Movie</i>
    ///     (mastered 2006-05-24, built 2004-09-03), <i>Nighty Nightmare</i> (2007-05-08 / 2006-07-13)
    ///     and <i>Operation Krabby Patty</i> (2003-03-10 / 2001-09-14). Those carry the build date, as
    ///     the SampleGenerator convention does for any disc whose master date misstates the build.
    /// </remarks>
    private static readonly (AweGame Game, string Name)[] KnownBuilds =
    [
        (AweGame.JimmyNeutron, BuildName),
        (AweGame.JimmyVsNegatron,
            "The Adventures of Jimmy Neutron vs Jimmy Negatron (2002-8-28, PC - Final)"),
        (AweGame.EmployeeOfTheMonth,
            "SpongeBob SquarePants Employee of the Month (2002-9-4, PC - Final)"),
        (AweGame.BattleForBikiniBottom,
            "SpongeBob SquarePants Battle for Bikini Bottom (2003-9-17, PC - Final)"),
        (AweGame.ScoobyDoo2, "Scooby-Doo 2 Monsters Unleashed (2004-2-24, PC - Final)"),
        (AweGame.Movie, "The SpongeBob SquarePants Movie (2004-9-3, PC - Final)"),
        (AweGame.LightsCameraPants,
            "SpongeBob SquarePants Lights Camera Pants (2005-9-16, PC - Final)"),
        (AweGame.NightyNightmare,
            "SpongeBob SquarePants Nighty Nightmare (2006-7-13, PC - Final)"),
        (AweGame.OperationKrabbyPatty,
            "SpongeBob SquarePants Operation Krabby Patty (2001-9-14, PC - Final)")
    ];

    private readonly Dictionary<AweGame, CorpusBuild> _builds = [];

    public TestPaths()
    {
        RepoRoot = FindUpwards("AweMultitool.slnx");
        var configuredSample = Environment.GetEnvironmentVariable("AWT_SAMPLE_DIRECTORY");
        SampleDirectory = string.IsNullOrWhiteSpace(configuredSample)
            ? Combine(RepoRoot, "Sample") : Path.GetFullPath(configuredSample);
        SampleBuildsDir = Combine(SampleDirectory, "Builds");
        BuildDir = SampleBuildsDir is null ? null : Path.Combine(SampleBuildsDir, BuildName);
        InstalledDir = BuildDir is null ? null : Path.Combine(BuildDir, "DATA1");

        if (SampleBuildsDir is null)
        {
            return;
        }

        foreach (var (game, name) in KnownBuilds)
        {
            _builds[game] = new CorpusBuild(game, name, Path.Combine(SampleBuildsDir, name));
        }
    }

    public string? RepoRoot { get; }

    /// <summary>The existing external corpus selected by AWT_SAMPLE_DIRECTORY, or the checkout's Sample directory.</summary>
    public string? SampleDirectory { get; }

    public string? SampleBuildsDir { get; }

    public string? BuildDir { get; }

    /// <summary>The extracted InstallShield payload — the game as installed.</summary>
    public string? InstalledDir { get; }

    public string? OmtDir => Combine(InstalledDir, "omt");

    public string? AseDir => Combine(InstalledDir, "ASE");

    public string? PngDir => Combine(InstalledDir, "png");

    public string? GamDir => Combine(InstalledDir, "gam");

    public bool HasCorpus => InstalledDir is not null && Directory.Exists(InstalledDir);

    /// <summary>Every build that is actually staged.</summary>
    public IReadOnlyList<CorpusBuild> Builds =>
        _builds.Values.Where(b => b.Exists).OrderBy(b => b.Game).ToArray();

    /// <summary>The three generation-2 games — the ones with <c>RMAC</c> scenes and a walk grid.</summary>
    public IReadOnlyList<CorpusBuild> Generation2 => BuildsFor(
        AweGame.EmployeeOfTheMonth, AweGame.BattleForBikiniBottom, AweGame.ScoobyDoo2);

    /// <summary>The two generation-3 games — <c>SCEN</c> scenes and loose media.</summary>
    public IReadOnlyList<CorpusBuild> Generation3 => BuildsFor(AweGame.Movie, AweGame.LightsCameraPants);

    /// <summary>The five games that ship obfuscated script tables.</summary>
    public IReadOnlyList<CorpusBuild> ScriptGames => BuildsFor(
        AweGame.EmployeeOfTheMonth, AweGame.BattleForBikiniBottom, AweGame.ScoobyDoo2,
        AweGame.Movie, AweGame.LightsCameraPants);

    /// <summary>The generation-4 game — Nighty Nightmare, whose entities are text and flat records.</summary>
    public IReadOnlyList<CorpusBuild> Generation4 => BuildsFor(AweGame.NightyNightmare);

    /// <summary>The two games that ship Granny 1 <c>.grn</c> models.</summary>
    public IReadOnlyList<CorpusBuild> GrannyGames => BuildsFor(
        AweGame.JimmyVsNegatron, AweGame.EmployeeOfTheMonth);

    /// <summary>The five games that ship Granny 2 <c>.gr2</c> models.</summary>
    public IReadOnlyList<CorpusBuild> Gr2Games => BuildsFor(
        AweGame.BattleForBikiniBottom, AweGame.ScoobyDoo2, AweGame.Movie,
        AweGame.LightsCameraPants, AweGame.NightyNightmare);

    /// <summary>
    ///     Pristine copies of the executables, kept beside the corpus. Tests that patch bytes work from
    ///     these rather than the installed copies, which may already be patched.
    /// </summary>
    public string? BackupsDir => Combine(SampleDirectory, "Backups");

    public bool HasBackups => BackupsDir is not null && Directory.Exists(BackupsDir);

    /// <summary>All <c>.omt</c> containers, including the stray one in the payload root.</summary>
    public IReadOnlyList<string> OmtFiles =>
        HasCorpus ? Directory.GetFiles(InstalledDir!, "*.omt", SearchOption.AllDirectories) : [];

    public IReadOnlyList<string> AseFiles =>
        AseDir is not null && Directory.Exists(AseDir)
            ? Directory.EnumerateFiles(AseDir)
                .Where(static path => Path.GetExtension(path).Equals(".ase", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.Ordinal)
                .ToArray()
            : [];

    public IReadOnlyList<string> GamFiles =>
        GamDir is not null && Directory.Exists(GamDir) ? Directory.GetFiles(GamDir, "*.gam") : [];

    /// <summary>The staged build for one game, or null when it is absent.</summary>
    public CorpusBuild? Build(AweGame game)
    {
        return _builds.TryGetValue(game, out var build) && build.Exists ? build : null;
    }

    /// <summary>Whether one game is staged.</summary>
    public bool Has(AweGame game)
    {
        return Build(game) is not null;
    }

    /// <summary>Whether every named game is staged.</summary>
    public bool HasAll(params AweGame[] games)
    {
        return games.All(Has);
    }

    private CorpusBuild[] BuildsFor(params AweGame[] games)
    {
        return games.Select(Build).OfType<CorpusBuild>().ToArray();
    }

    private static string? Combine(string? root, string child)
    {
        return root is null ? null : Path.Combine(root, child);
    }

    private static string? FindUpwards(string marker)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && directory is not null; i++, directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, marker)))
            {
                return directory.FullName;
            }
        }

        return null;
    }
}
