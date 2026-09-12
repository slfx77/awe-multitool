namespace AweMultitool.Core.CommandLine;

/// <summary>Describes the opt-in native Models route without changing existing CLI verbs or capture commands.</summary>
internal sealed record ViewerParityOptions(string SourcePath, string ReportPath)
{
    /// <summary>Parses one explicit ASE file and a fresh JSONL report destination; performs no file I/O.</summary>
    /// <param name="args">Exactly <c>--viewer-parity source.ase --report output.jsonl</c>.</param>
    /// <returns>Absolute paths suitable for the Windows-only interactive route.</returns>
    /// <exception cref="ArgumentException">Options are missing, duplicated, or name a non-ASE source.</exception>
    internal static ViewerParityOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Length != 4 || args[0] != "--viewer-parity" || args[2] != "--report" ||
            string.IsNullOrWhiteSpace(args[1]) || string.IsNullOrWhiteSpace(args[3]) ||
            !Path.GetExtension(args[1]).Equals(".ase", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Usage: --viewer-parity source.ase --report fresh-report.jsonl");
        var source = Path.GetFullPath(args[1]);
        var report = Path.GetFullPath(args[3]);
        if (string.Equals(source, report, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new ArgumentException("The report destination must differ from the source.");
        return new ViewerParityOptions(source, report);
    }
}
