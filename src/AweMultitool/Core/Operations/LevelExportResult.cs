namespace AweMultitool.Core.Operations;

/// <summary>Returns lightweight assembly facts and the actual GLB publication outcome.</summary>
/// <param name="Summary">The captured source counts and ordered diagnostics.</param>
/// <param name="Export">The existing writer's committed path and exact exported triangle count.</param>
internal sealed record LevelExportResult(LevelExportSummary Summary, ModelExportResult Export)
{
    /// <summary>Gets the committed path, or null when the existing writer found no drawable geometry.</summary>
    public string? OutputPath => Export.OutputPath;

    /// <summary>Gets the writer's exact exported count, which can differ from pre-write assembly counts.</summary>
    public int Triangles => Export.Triangles;
}
