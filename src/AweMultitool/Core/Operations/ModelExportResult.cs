using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Core.Operations;

/// <summary>Reports the existing completed GLB path and exported triangle count without changing CLI accounting.</summary>
/// <param name="OutputPath">The absolute committed destination, or null when the existing writer reports no geometry.</param>
/// <param name="Triangles">The writer's exact triangle count; no-geometry results retain their original count.</param>
internal sealed record ModelExportResult(string? OutputPath, int Triangles)
{
    /// <summary>Gets resolved certified-writer fidelity and publication outcome, or null for an unchanged legacy/raw export.</summary>
    public ModelWriteResult? WriteResult { get; init; }
}
