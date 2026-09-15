namespace AweMultitool.Core.CommandLine;

/// <summary>Describes the opt-in native Models route without changing existing CLI verbs or capture commands.</summary>
internal sealed record ViewerParityOptions(string SourcePath, string ReportPath,
    bool AnimateOwnAnimation = false, string? AnimationPath = null)
{
    /// <summary>Parses an explicit model, optional Granny clip selection and a fresh JSONL report destination.</summary>
    /// <param name="args">The existing source/report arguments, optionally followed by --animate or --animation file.</param>
    /// <returns>Absolute paths suitable for the Windows-only interactive route; no source is read here.</returns>
    /// <exception cref="ArgumentException">Options are missing, duplicated, incompatible or target an input as the report.</exception>
    internal static ViewerParityOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        const string usage = "Usage: --viewer-parity source.ase|source.grn|source.gr2 --report fresh-report.jsonl [--animate | --animation clip.gr2]";
        if (args.Length < 4 || args[0] != "--viewer-parity" || args[2] != "--report" ||
            string.IsNullOrWhiteSpace(args[1]) || string.IsNullOrWhiteSpace(args[3]))
            throw new ArgumentException(usage);
        var extension = Path.GetExtension(args[1]);
        var ase = extension.Equals(".ase", StringComparison.OrdinalIgnoreCase);
        if (!ase && !extension.Equals(".grn", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".gr2", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException(usage);
        var animate = false;
        string? animation = null;
        if (args.Length != 4)
        {
            if (ase) throw new ArgumentException("ASE animations are selected by their source file.");
            if (args.Length == 5 && args[4] == "--animate") animate = true;
            else if (args.Length == 6 && args[4] == "--animation" && !string.IsNullOrWhiteSpace(args[5]))
                animation = Path.GetFullPath(args[5]);
            else throw new ArgumentException(usage);
        }
        var source = Path.GetFullPath(args[1]);
        var report = Path.GetFullPath(args[3]);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(source, report, comparison) || string.Equals(animation, report, comparison))
            throw new ArgumentException("The report destination must differ from every input.");
        return new ViewerParityOptions(source, report, animate, animation);
    }
}
