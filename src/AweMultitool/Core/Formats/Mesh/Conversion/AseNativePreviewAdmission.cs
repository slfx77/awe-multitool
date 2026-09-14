using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Admits unlit rigid and exact-pose morph ASE scenes supported by the shared native renderer.</summary>
/// <remarks>Opaque, cutout and straight-alpha blended materials retain their authored mode and cutoff.
/// Blended draws use the shared renderer's back-to-front primitive ordering, not per-triangle sorting;
/// intersecting transparent geometry therefore retains that rendering limitation. Additive and lit
/// materials still require the existing viewer. Morph playback retains absolute ASE pose times and
/// position deltas; skeletal deformation and native node extensions remain separate capabilities.</remarks>
internal static class AseNativePreviewAdmission
{
    /// <summary>The versioned application admission policy, independent of renderer availability or visual parity.</summary>
    internal const string Profile = "awt-ase-unlit-morph-alpha-v3";

    /// <summary>Copies the existing normalized ASE document without an interchange round trip.</summary>
    /// <param name="document">The existing game builder's output, including resolved texture bytes.</param>
    /// <param name="scene">Owned shared document only when the entire pilot policy is admitted.</param>
    /// <param name="reason">An explicit fallback reason, or null when admitted.</param>
    /// <param name="cancellationToken">Cancellation checked before admission and during the existing adapter.</param>
    /// <returns>Whether this document can be submitted to native preparation; device and resource admission remain separate.</returns>
    internal static bool TryAdapt(ModelDocument document, [NotNullWhen(true)] out SceneDocument? scene,
        out string? reason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        cancellationToken.ThrowIfCancellationRequested();
        scene = null;
        reason = null;
        if (document.SourceKind != ModelSourceKind.Ase) reason = "Only ASE is admitted by this native pilot.";
        else if (document.Scenes.Count > 1) reason = "Multiple scene selection is not integrated in the native pilot.";
        else if (document.SkeletalAnimations.Count != 0 || document.Skins.Count != 0)
            reason = "Skins and skeletal animation remain on the existing viewer until native playback parity is verified.";
        else if (document.Materials.Any(static material => !material.Unlit))
            reason = "The native Models profile requires explicitly unlit materials.";
        else if (document.Materials.Any(static material => material.AlphaMode is not
                     (ModelAlphaMode.Opaque or ModelAlphaMode.Mask or ModelAlphaMode.Blend)))
            reason = "Additive or unknown alpha modes require the existing material viewer.";
        else if (document.Meshes.Any(mesh => mesh.Primitives.Any(primitive =>
                     (uint)primitive.MaterialIndex >= (uint)document.Materials.Count)))
            reason = "Implicit fallback materials do not satisfy the native unlit admission policy.";
        else if (document.Materials.Any(material => material.TextureIndex is { } index &&
                     (uint)index >= (uint)document.Textures.Count))
            reason = "An unresolved texture reference cannot be silently omitted by the native pilot.";
        if (reason is not null) return false;
        if (!AseNeutralSceneAdapter.TryAdapt(document, out scene, out reason, cancellationToken)) return false;
        if (document.Animation is not null && scene.Animations.Count == 0)
        {
            scene = null;
            reason = "An authored animation without an instantiated morph domain cannot be presented as static geometry.";
            return false;
        }
        return true;
    }

    /// <summary>Measures the selected indexed rest pose through the shared evaluator with a bounded scratch payload.</summary>
    /// <param name="scene">The exact shared document submitted to rendering.</param>
    /// <param name="cancellationToken">Cancellation checked while validating, sampling, and measuring.</param>
    /// <returns>Finite world bounds in the existing ASE builder's right-handed Y-up coordinates.</returns>
    /// <exception cref="InvalidDataException">The selected scene contains no drawable indexed geometry.</exception>
    internal static Bounds3 Measure(SceneDocument scene, CancellationToken cancellationToken)
    {
        var evaluator = new ScenePoseEvaluator(scene, cancellationToken);
        var pose = evaluator.CreateWorkspace(0, 128L * 1024 * 1024, cancellationToken);
        evaluator.EvaluateRest(pose, cancellationToken);
        return ScenePoseBounds.Measure(pose, cancellationToken) ??
            throw new InvalidDataException("The native ASE scene has no indexed geometry.");
    }

    /// <summary>Frames ASE coordinates using shared camera mathematics and an explicit application orbit policy.</summary>
    /// <param name="bounds">Measured indexed geometry bounds, without an inferred game-unit conversion.</param>
    /// <param name="aspect">Positive actual viewport width divided by height.</param>
    /// <returns>The initial camera consumed unchanged by the shared native mouse controller.</returns>
    internal static CameraNavigationState Frame(Bounds3 bounds, float aspect)
    {
        var frame = CameraFraming.Perspective(bounds, new Vector3(0.45f, 0.28f, -0.85f), Vector3.UnitY,
            MathF.PI / 3, aspect, minimumRadius: 0.01);
        // Dolly changes distance without changing the lens. Keep a broad, explicitly bounded clipping
        // interval instead of inheriting the initial tight framing interval.
        var radius = Math.Max(bounds.Radius, 0.01);
        var distance = Vector3.Distance(frame.Pose.Position, bounds.Center);
        var maximumDistance = Math.Max(distance * 20d, radius * 40d);
        var lens = CameraLens.Perspective(frame.Lens.VerticalExtent, (float)(radius * 0.001),
            (float)(maximumDistance + radius * 2));
        return new CameraNavigationState(frame.Pose.Position, bounds.Center, Vector3.UnitY, lens,
            new CameraNavigationLimits(radius * 0.01, maximumDistance,
                (float)(radius * 0.01), (float)(radius * 40)));
    }
}
