using Xunit;

[assembly: AssemblyFixture(typeof(AweMultitool.Tests.Helpers.TestPaths))]

namespace AweMultitool.Tests.Helpers;

/// <summary>
/// Locates the gitignored game-data corpus. Tests that need it skip when it is absent, so a clone
/// without <c>Sample/</c> still runs green.
/// </summary>
public sealed class TestPaths
{
    /// <summary>Corpus build directory name, following <c>Game (YYYY-M-D, Platform - Kind)</c>.</summary>
    public const string BuildName = "Jimmy Neutron Boy Genius (2001-10-1, PC - Final)";

    public TestPaths()
    {
        RepoRoot = FindUpwards("AweMultitool.slnx");
        SampleBuildsDir = RepoRoot is null ? null : Path.Combine(RepoRoot, "Sample", "Builds");
        BuildDir = SampleBuildsDir is null ? null : Path.Combine(SampleBuildsDir, BuildName);
        InstalledDir = BuildDir is null ? null : Path.Combine(BuildDir, "DATA1");
    }

    public string? RepoRoot { get; }

    public string? SampleBuildsDir { get; }

    public string? BuildDir { get; }

    /// <summary>The extracted InstallShield payload — the game as installed.</summary>
    public string? InstalledDir { get; }

    public string? OmtDir => Combine(InstalledDir, "omt");

    public string? AseDir => Combine(InstalledDir, "ASE");

    public string? PngDir => Combine(InstalledDir, "png");

    public string? GamDir => Combine(InstalledDir, "gam");

    public bool HasCorpus => InstalledDir is not null && Directory.Exists(InstalledDir);

    /// <summary>
    /// Pristine copies of the executables, kept beside the corpus. Tests that patch bytes work from
    /// these rather than the installed copies, which may already be patched.
    /// </summary>
    public string? BackupsDir => RepoRoot is null ? null : Path.Combine(RepoRoot, "Sample", "Backups");

    public bool HasBackups => BackupsDir is not null && Directory.Exists(BackupsDir);

    /// <summary>All <c>.omt</c> containers, including the stray one in the payload root.</summary>
    public IReadOnlyList<string> OmtFiles =>
        HasCorpus ? Directory.GetFiles(InstalledDir!, "*.omt", SearchOption.AllDirectories) : [];

    public IReadOnlyList<string> AseFiles =>
        AseDir is not null && Directory.Exists(AseDir) ? Directory.GetFiles(AseDir, "*.ASE") : [];

    public IReadOnlyList<string> GamFiles =>
        GamDir is not null && Directory.Exists(GamDir) ? Directory.GetFiles(GamDir, "*.gam") : [];

    private static string? Combine(string? root, string child) =>
        root is null ? null : Path.Combine(root, child);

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
