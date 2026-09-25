using System.Globalization;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Operations;

/// <summary>Reserves standalone and embedded model destinations together through the existing portable naming policy.</summary>
internal static class ModelBatchExportLayout
{
    /// <summary>Plans the entire captured batch before publication, including collisions between shape names and loose models.</summary>
    /// <param name="sources">Immutable captured requests; returned targets retain their input order and exact handles.</param>
    /// <param name="inputRoot">The captured install root, or null for independent inputs.</param>
    /// <param name="outputRoot">The chosen output directory, which is never created during planning.</param>
    /// <returns>Immutable targets with distinct portable output names and original source requests.</returns>
    /// <exception cref="ArgumentException">A source is null or lacks a usable path or ordinal.</exception>
    /// <exception cref="InvalidDataException">A source cannot be represented beneath the captured root.</exception>
    /// <remarks>Ordinary model names retain GrannyExportLayout behavior. Shape ordinals participate in
    /// collision reservation before destination names are assigned, rather than being appended afterward.</remarks>
    internal static IReadOnlyList<ModelBatchExportTarget> Plan(IReadOnlyList<ModelPreviewRequest> sources,
        string? inputRoot, string outputRoot)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputRoot);
        var names = sources.Select(NamingSource).ToArray();
        var reserved = GrannyExportLayout.PlanSources(names, inputRoot)
            .GroupBy(plan => plan.SourcePath, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => new Queue<GrannyExportPlan>(group), StringComparer.Ordinal);
        var targets = new ModelBatchExportTarget[sources.Count];
        for (var index = 0; index < sources.Count; index++)
        {
            var plan = reserved[names[index]].Dequeue();
            targets[index] = new ModelBatchExportTarget(sources[index], plan.RelativeSourcePath,
                GrannyExportLayout.ModelPath(outputRoot, plan.RelativeSourcePath));
        }
        return Array.AsReadOnly(targets);
    }

    /// <summary>Supplies each embedded occurrence's naming identity without changing the physical reader request.</summary>
    /// <param name="source">The exact standalone or OMT request.</param>
    /// <returns>The original path, or a virtual path incorporating its original OMT directory ordinal.</returns>
    /// <exception cref="ArgumentException">The request has no path or carries a negative directory ordinal.</exception>
    private static string NamingSource(ModelPreviewRequest source)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(source.Path);
        if (source.Source != ModelSource.Shape || source.OmtDirectoryOrdinal is not { } ordinal) return source.Path;
        if (ordinal < 0) throw new ArgumentException("An OMT directory ordinal must be nonnegative.", nameof(source));
        return Path.ChangeExtension(source.Path, $"shape-{ordinal.ToString(CultureInfo.InvariantCulture)}.omt");
    }
}
