using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Script;

namespace AweMultitool.Core.Operations;

/// <summary>Retains parsed script data and its original output plan independently of the browsing source.</summary>
internal sealed class ScriptExportRequest
{
    /// <summary>Captures a parsed GAM level for the existing JSON writer.</summary>
    /// <param name="level">The retained parsed level, unchanged until this write completes.</param>
    /// <param name="outputPath">An exact destination, or the chosen output directory when a source path is supplied.</param>
    /// <param name="root">The original GUI scan root; null uses the source filename.</param>
    /// <param name="sourcePath">Optional GUI source path whose relative layout is resolved during execution.</param>
    public ScriptExportRequest(GamLevel level, string outputPath, string? root = null, string? sourcePath = null)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(outputPath);
        Level = level;
        OutputPath = outputPath;
        Root = root;
        SourcePath = sourcePath;
    }

    /// <summary>Captures a parsed table for decoded text or the existing structured JSON representation.</summary>
    /// <param name="table">The retained decoded table, including its authored field and line order.</param>
    /// <param name="outputPath">An exact destination, or the GUI output directory when a source path is supplied.</param>
    /// <param name="asJson">Whether to write structured JSON instead of decoded plain text.</param>
    /// <param name="root">The original GUI scan root.</param>
    /// <param name="sourcePath">Optional GUI source path used to retain the install's relative directory shape.</param>
    public ScriptExportRequest(ScriptTable table, string outputPath, bool asJson = false,
        string? root = null, string? sourcePath = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(outputPath);
        Table = table;
        OutputPath = outputPath;
        AsJson = asJson;
        Root = root;
        SourcePath = sourcePath;
    }

    /// <summary>Captures the CLI's completely assembled TSV text for its exact requested file.</summary>
    /// <param name="text">The header and ordered rows, already formatted by the common table serializer.</param>
    /// <param name="outputPath">The exact TSV destination.</param>
    public ScriptExportRequest(string text, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(outputPath);
        Text = text;
        OutputPath = outputPath;
    }

    /// <summary>Captures a parsed generation-4 definition or script for the existing entity text writer.</summary>
    /// <param name="source">The decoded occurrence, retained unchanged without reopening its source path.</param>
    /// <param name="outputPath">An exact destination, or the selected GUI output directory when a source path is supplied.</param>
    /// <param name="root">The captured GUI scan root; null retains only the source filename.</param>
    /// <param name="sourcePath">Optional original GUI source path used to preserve relative directories and format-specific suffixes.</param>
    public ScriptExportRequest(Gen4TextSource source, string outputPath, string? root = null, string? sourcePath = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(outputPath);
        Gen4Text = source;
        OutputPath = outputPath;
        Root = root;
        SourcePath = sourcePath;
    }

    /// <summary>Copies a captured request without changing its payload or source identity, replacing only its planned destination.</summary>
    /// <param name="source">The original request whose source remains borrowed.</param>
    /// <param name="destination">The complete batch-reserved output path.</param>
    private ScriptExportRequest(ScriptExportRequest source, string destination)
    {
        Level = source.Level;
        Table = source.Table;
        Gen4Text = source.Gen4Text;
        Text = source.Text;
        OutputPath = source.OutputPath;
        AsJson = source.AsJson;
        Root = source.Root;
        SourcePath = source.SourcePath;
        PlannedDestination = destination;
    }

    /// <summary>Retains the exact captured input and report labels while assigning a collision-free batch destination.</summary>
    /// <param name="destination">The completed output plan; no file is opened or reserved on disk.</param>
    /// <returns>An independent immutable request borrowing the same parsed source.</returns>
    internal ScriptExportRequest WithDestination(string destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        return new ScriptExportRequest(this, destination);
    }

    public GamLevel? Level { get; }
    public ScriptTable? Table { get; }
    /// <summary>The captured generation-4 occurrence, or null for the existing GAM, table and merged-text requests.</summary>
    public Gen4TextSource? Gen4Text { get; }
    public string? Text { get; }
    public string OutputPath { get; }
    public bool AsJson { get; }
    public string? Root { get; }
    public string? SourcePath { get; }
    /// <summary>The optional exact destination assigned before batch execution, independent of source labels.</summary>
    internal string? PlannedDestination { get; }
}
