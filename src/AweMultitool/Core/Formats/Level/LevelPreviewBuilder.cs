using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Omt;

namespace AweMultitool.Core.Formats.Level;

/// <summary>Prepares an explicit level scenario or individual OMT prop without creating viewer/export bytes.</summary>
internal static class LevelPreviewBuilder
{
    /// <summary>Runs the existing game builders under the caller's retained source lifetime.</summary>
    /// <param name="path">The selected OMT container.</param>
    /// <param name="scenario">The explicit entity population, or null for an independent container.</param>
    /// <param name="shapeId">One prop chunk, or null to assemble the level.</param>
    /// <param name="options">The caller's exact layer and story choices.</param>
    /// <param name="cancellationToken">Checked around each synchronous parser; the caller drains parsing before releasing its source.</param>
    /// <returns>Owned normalized geometry, images and assembly diagnostics.</returns>
    /// <exception cref="InvalidDataException">The selected shape is absent from its container.</exception>
    internal static LevelAssemblyResult Build(string path, LevelScenario? scenario, int? shapeId,
        LevelAssemblyOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LevelAssemblyResult result;
        if (shapeId is { } id)
        {
            if (scenario is not null) throw new ArgumentException("A prop cannot also select a level scenario.", nameof(scenario));
            using var source = OmSceneSource.Open(path, cancellationToken: cancellationToken);
            var shape = source.Entries.SingleOrDefault(entry =>
                entry.Directory == OmtFile.ShapeType && entry.Id == id) ??
                throw new InvalidDataException($"OMT shape {id} is absent from {Path.GetFileName(path)}.");
            result = new LevelAssemblyResult
            {
                Document = OmSceneBuilder.BuildShape(source, shape, shape.Name, options.IncludeCollision,
                    sourceIdentity: Path.GetFullPath(path), cancellationToken),
                MeshCount = 1
            };
        }
        else result = scenario is null ? LevelAssembler.Build(path, options, cancellationToken) :
            LevelAssembler.Build(scenario, options, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }
}
