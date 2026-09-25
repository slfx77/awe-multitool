using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Omt;

namespace AweMultitool.Core.Operations;

/// <summary>Captures an assembled level or exact prop export independently of the current preview.</summary>
/// <param name="SourcePath">The original OMT path used for source identity and companion resolution.</param>
/// <param name="Scenario">The selected entity population, or null for the existing implicit-scenario policy.</param>
/// <param name="Options">The captured collision, entity, sky and story options.</param>
/// <param name="OutputDirectory">The captured destination; no directory is created for empty geometry.</param>
/// <param name="Stem">The caller's planned GLB filename stem.</param>
/// <param name="ShapeId">An optional original prop ID; it must agree with an accompanying ordinal.</param>
/// <param name="ShapeOrdinal">An optional exact all-entry OMT directory position, before filtering or sorting.</param>
/// <param name="Overwrite">Whether atomic publication may replace an existing output.</param>
/// <param name="BorrowedSource">An optional already-open source that the caller retains and serializes until completion.</param>
/// <remarks>Props cannot also select a scenario. The operation never owns or retires a borrowed source.
/// Inputs opened by the operation are closed after encoding and publication, including failure or cancellation.</remarks>
internal sealed record LevelExportRequest(
    string SourcePath,
    LevelScenario? Scenario,
    LevelAssemblyOptions Options,
    string OutputDirectory,
    string Stem,
    int? ShapeId = null,
    int? ShapeOrdinal = null,
    bool Overwrite = true,
    OmSceneSource? BorrowedSource = null)
{
    /// <summary>Exports complete placed scenes, actor clips and viewer metadata instead of the historical static interchange assembly.</summary>
    /// <remarks>The default preserves existing CLI output. Full output retains independent clips and presentation tags;
    /// ordinary glTF viewers are not guaranteed to reproduce simultaneous loops, billboards or additive effects.</remarks>
    public bool PreserveScene { get; init; }

    /// <summary>Observes the immutable assembly summary before encoding and publication, on the operation worker.</summary>
    /// <remarks>Use this for existing pre-write CLI reporting. The observer must marshal native updates itself;
    /// its exceptions propagate without being reclassified or followed by publication.</remarks>
    public Action<LevelExportSummary>? Assembled { get; init; }
}
