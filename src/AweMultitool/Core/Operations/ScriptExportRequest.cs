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

    public GamLevel? Level { get; }
    public ScriptTable? Table { get; }
    public string? Text { get; }
    public string OutputPath { get; }
    public bool AsJson { get; }
    public string? Root { get; }
    public string? SourcePath { get; }
}
