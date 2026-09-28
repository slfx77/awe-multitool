namespace AweMultitool.Core.Operations;

/// <summary>Captures one level occurrence and output format before GUI selection or source changes.</summary>
internal sealed class Gen4LevelExportRequest
{
    /// <summary>Retains paths and options without borrowing mutable preview state.</summary>
    /// <param name="sourcePath">The captured original level path.</param>
    /// <param name="outputRoot">The independently selected output folder.</param>
    /// <param name="relativePath">The original source-relative name; the selected format determines its extension.</param>
    /// <param name="format">PNG preserves the established walk-grid operation; text and JSON export level metadata.</param>
    /// <exception cref="ArgumentException">A path is absent or the format is unknown.</exception>
    public Gen4LevelExportRequest(string sourcePath, string outputRoot, string relativePath,
        SceneExportFormat format = SceneExportFormat.Png)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourcePath);
        ArgumentException.ThrowIfNullOrEmpty(outputRoot);
        ArgumentException.ThrowIfNullOrEmpty(relativePath);
        if (format is not (SceneExportFormat.Png or SceneExportFormat.Text or SceneExportFormat.Json))
            throw new ArgumentOutOfRangeException(nameof(format));
        SourcePath = sourcePath;
        OutputRoot = outputRoot;
        RelativePath = relativePath;
        Format = format;
    }

    public string SourcePath { get; }
    public string OutputRoot { get; }
    public string RelativePath { get; }
    public SceneExportFormat Format { get; }
}
