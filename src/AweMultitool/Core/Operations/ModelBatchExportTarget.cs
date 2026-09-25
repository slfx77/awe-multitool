using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Operations;

/// <summary>Retains one captured model occurrence and its collision-reserved output identity.</summary>
/// <param name="Source">The immutable reader request, including any original OMT directory ordinal.</param>
/// <param name="RelativeSourcePath">The planned relative naming identity used for per-item diagnostics.</param>
/// <param name="TargetPath">The portable contained GLB destination; planning does not create it.</param>
internal sealed record ModelBatchExportTarget(ModelPreviewRequest Source, string RelativeSourcePath, string TargetPath);
