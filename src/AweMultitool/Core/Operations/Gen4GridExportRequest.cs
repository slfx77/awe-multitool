using AweMultitool.Core.Formats.Gen4;

namespace AweMultitool.Core.Operations;

/// <summary>Captures a grid source and its destination without retaining GUI state.</summary>
internal sealed class Gen4GridExportRequest
{
    /// <summary>Captures a file for the GUI's existing parse and expected-failure policy.</summary>
    /// <param name="sourcePath">The level file selected before admission.</param>
    /// <param name="outputRoot">The independently selected export directory.</param>
    /// <param name="relativePath">The original source-relative path, whose extension becomes .png.</param>
    public Gen4GridExportRequest(string sourcePath, string outputRoot, string relativePath)
    {
        ArgumentNullException.ThrowIfNull(sourcePath);
        ArgumentNullException.ThrowIfNull(outputRoot);
        ArgumentNullException.ThrowIfNull(relativePath);
        SourcePath = sourcePath;
        OutputRoot = outputRoot;
        RelativePath = relativePath;
    }

    /// <summary>Borrows an already parsed CLI document and its existing planned output path.</summary>
    /// <param name="document">The document already used for CLI reporting; keep its grid unchanged through execution.</param>
    /// <param name="destination">The path produced by the CLI's existing naming rules.</param>
    public Gen4GridExportRequest(LevelDocument document, string destination)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(destination);
        Document = document;
        Destination = destination;
    }

    /// <summary>Gets the captured file path, or null for a prepared document.</summary>
    public string? SourcePath { get; }
    /// <summary>Gets the GUI's output root.</summary>
    public string? OutputRoot { get; }
    /// <summary>Gets the GUI's source-relative name.</summary>
    public string? RelativePath { get; }
    /// <summary>Gets the borrowed parsed CLI document.</summary>
    public LevelDocument? Document { get; }
    /// <summary>Gets the CLI's planned destination.</summary>
    public string? Destination { get; }
}
