// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Level;

/// <summary>Prepares a placed Granny body and its verified installation-local idle for the shared level timeline.</summary>
internal static class LevelGrannySceneBuilder
{
    /// <summary>Uses an authored IDLE registration while preserving the selected body's geometry and model-art resolver.</summary>
    /// <param name="model">The already parsed model, borrowed only until this method returns.</param>
    /// <param name="modelPath">The exact body occurrence whose installation supplies registration evidence.</param>
    /// <param name="displayName">The body's presentation label, independent of source identity.</param>
    /// <param name="resolveTexture">The existing model texture resolver, never retained by the completed scene.</param>
    /// <param name="cancellationToken">Cancels evidence reads, bounded clip reads, preparation and publication.</param>
    /// <param name="resolveMaterial">Optional borrowed resolver for the body's exact OMT material registrations.</param>
    /// <returns>An owned scene and an explicit rest-pose warning when a verified automatic idle is unusable.
    /// Missing or ambiguous registration retains the rest pose without selecting a guessed clip.</returns>
    /// <remarks>The source clip's complete channels and timing feed the caller's existing simultaneous timeline.
    /// No playback clock, source handle or mutable parser object is retained. A failed automatic animation retries
    /// the ordinary rest builder outside the recovery catch, so an invalid model cannot become a successful fallback.</remarks>
    /// <exception cref="OperationCanceledException">The preparation is canceled before publication.</exception>
    /// <exception cref="InvalidDataException">The body cannot be prepared even without automatic animation.</exception>
    /// <exception cref="NotSupportedException">The body's native representation or retention budget is unsupported.</exception>
    internal static (ModelDocument? Scene, string? Warning) Build(GrannyFile model, string modelPath,
        string displayName, Func<string, ModelTexture?>? resolveTexture, CancellationToken cancellationToken,
        Func<string, GrnOmtMaterialBinding?>? resolveMaterial = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(displayName);
        cancellationToken.ThrowIfCancellationRequested();
        var identity = Path.GetFullPath(modelPath);
        var binding = GamClassTable.FindVerifiedIdleForModel(identity, cancellationToken: cancellationToken);
        string? warning = null;
        if (binding is not null)
        {
            // The verified lookup admits only a local .grn filename from this exact model's class membership.
            var animationPath = Path.Combine(Path.GetDirectoryName(identity)!, binding.Registration.File);
            try
            {
                var bytes = SourceFileRead.ReadAllBytes(animationPath, GrannyModelLoader.MaximumSourceBytes,
                    cancellationToken: cancellationToken);
                if (!GrannyFile.IsGranny(bytes))
                    throw new InvalidDataException("The registered idle is not a Granny 1 container.");
                var animation = GrannyFile.Parse(bytes, Path.GetFileName(animationPath));
                cancellationToken.ThrowIfCancellationRequested();
                var scene = GrnModelAppearanceBuilder.Build(model, animation, displayName, resolveTexture,
                    identity, animationPath, resolveMaterial: resolveMaterial, cancellationToken: cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (scene is not null && !scene.Animations.Any(static clip =>
                        clip.TransformTracks.Count > 0 || clip.MatrixTracks.Count > 0))
                    throw new InvalidDataException("The registered idle has no usable channels matching the body.");
                return (scene, null);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                InvalidDataException or FormatException or NotSupportedException or ArgumentException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                warning = $"Registered idle '{binding.Registration.File}' for '{Path.GetFileName(identity)}' " +
                    $"could not be prepared; using the rest pose: {exception.Message}";
            }
        }
        var rest = GrnModelAppearanceBuilder.Build(model, displayName, resolveTexture, sourceIdentity: identity,
            cancellationToken: cancellationToken, resolveMaterial: resolveMaterial);
        cancellationToken.ThrowIfCancellationRequested();
        return (rest, warning);
    }
}
