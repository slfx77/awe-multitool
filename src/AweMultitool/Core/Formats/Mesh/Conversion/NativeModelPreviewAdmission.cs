using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Admits unlit ASE, Granny and OMT scenes represented by the shared native renderer.</summary>
/// <remarks>Opaque, cutout and straight-alpha blended materials retain their authored mode and cutoff.
/// Blended draws use the shared renderer's back-to-front primitive ordering, not per-triangle sorting;
/// intersecting transparent geometry therefore retains that rendering limitation. Additive materials
/// retain source-alpha/one blending in the shared effect pass without depth writes. Lit materials
/// still require the existing viewer. ASE playback retains absolute pose times and position
/// deltas; Granny playback retains complete skin bindings and selected skeletal or matrix clips.
/// Static primitives and omitted trailing poses share the mesh's explicit target clock through zero deltas.
/// Sky, camera-facing sprites and complete flipbooks use typed shared presentation and one playback owner.
/// Independent flipbook periods retain absolute presentation time across automatic clip-local loops;
/// authored animation intervals remain unchanged. Flipbook-only seek bars span the largest authored cycle,
/// an explicit control range that does not claim a common period for all groups.
/// Shared admission rejects transforms and deformation that cannot preserve these camera-dependent effects.</remarks>
internal static class NativeModelPreviewAdmission
{
    /// <summary>The versioned application admission policy, independent of renderer availability or visual parity.</summary>
    internal const string Profile = "awt-unlit-ase-granny-omt-v12";

    /// <summary>Copies the existing normalized model document without an interchange round trip.</summary>
    /// <param name="document">The existing game builder's output, including resolved texture bytes.</param>
    /// <param name="scene">Owned shared document only when the entire pilot policy is admitted.</param>
    /// <param name="reason">An explicit fallback reason, or null when admitted.</param>
    /// <param name="cancellationToken">Cancellation checked before admission and during the existing adapter.</param>
    /// <returns>Whether this document can be submitted to native preparation; device and resource admission remain separate.</returns>
    internal static bool TryAdapt(LegacyModelDocument document, [NotNullWhen(true)] out ModelDocument? scene,
        out string? reason, CancellationToken cancellationToken) =>
        TryAdaptCore(document, null, out scene, out reason, cancellationToken);

    /// <summary>Copies all authored scenes once and admits the explicitly requested roots for native preview.</summary>
    /// <param name="document">The unchanged game builder output, including every scene and resolved companion.</param>
    /// <param name="sceneIndex">The original scene ordinal, or zero for a source with implicit roots.</param>
    /// <param name="scene">The owned complete document on success, retaining its original scene order and default.</param>
    /// <param name="reason">An invalid selection or unsupported source behavior, or null when admitted.</param>
    /// <param name="cancellationToken">Cancellation checked before admission and during conversion.</param>
    /// <returns>Whether the requested scene can be prepared while retaining whole-document fidelity.</returns>
    /// <remarks>This opt-in does not change legacy automatic capture or export scene-union policy.
    /// Later selections can admit and measure the retained shared document without converting again.</remarks>
    /// <exception cref="OperationCanceledException">Admission or conversion is canceled.</exception>
    internal static bool TryAdapt(LegacyModelDocument document, int sceneIndex, [NotNullWhen(true)] out ModelDocument? scene,
        out string? reason, CancellationToken cancellationToken) =>
        TryAdaptCore(document, sceneIndex, out scene, out reason, cancellationToken);

    /// <summary>Applies one fidelity policy while keeping legacy callers outside explicit multiple-scene selection.</summary>
    /// <param name="document">The source whose complete content must satisfy native admission.</param>
    /// <param name="sceneIndex">An explicit ordinal, or null to retain the legacy single-scene restriction.</param>
    /// <param name="scene">The owned complete document on success.</param>
    /// <param name="reason">The unsupported behavior or selection on failure.</param>
    /// <param name="cancellationToken">Cancellation checked before policy evaluation and throughout conversion.</param>
    /// <returns>Whether the source and requested presentation are supported.</returns>
    private static bool TryAdaptCore(LegacyModelDocument document, int? sceneIndex, [NotNullWhen(true)] out ModelDocument? scene,
        out string? reason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        cancellationToken.ThrowIfCancellationRequested();
        scene = null;
        reason = null;
        if (document.SourceKind is not (ModelSourceKind.Ase or ModelSourceKind.Granny1 or ModelSourceKind.Granny2 or ModelSourceKind.Omt))
            reason = "This producer has no integrated native Models adapter.";
        else if (sceneIndex is null && document.Scenes.Count > 1)
            reason = "Multiple scene selection is not integrated in the native pilot.";
        else if (document.SourceKind == ModelSourceKind.Ase &&
                 (document.SkeletalAnimations.Count != 0 || document.Skins.Count != 0))
            reason = "The ASE producer does not define skeletal bindings.";
        else if (document.Materials.Any(static material => !material.Unlit))
            reason = "The native Models profile requires explicitly unlit materials.";
        else if (document.Materials.Any(static material => material.AlphaMode is not
                     (ModelAlphaMode.Opaque or ModelAlphaMode.Mask or ModelAlphaMode.Blend or ModelAlphaMode.Add)))
            reason = "An unknown alpha mode requires the existing material viewer.";
        else if (document.Meshes.Any(mesh => mesh.Primitives.Any(primitive =>
                     (uint)primitive.MaterialIndex >= (uint)document.Materials.Count &&
                     !(document.SourceKind == ModelSourceKind.Omt && primitive.MaterialIndex == -1))))
            reason = "Implicit fallback materials do not satisfy the native unlit admission policy.";
        else if (document.Materials.Any(material => material.TextureIndex is { } index &&
                     (uint)index >= (uint)document.Textures.Count))
            reason = "An unresolved texture reference cannot be silently omitted by the native pilot.";
        if (reason is not null) return false;
        if (!ModelNeutralSceneAdapter.TryAdaptForNative(document, sceneIndex ?? 0, out scene, out reason, cancellationToken)) return false;
        if (document.Animation is not null && scene.Animations.Count == 0)
        {
            scene = null;
            reason = "An authored animation without an instantiated morph domain cannot be presented as static geometry.";
            return false;
        }
        return true;
    }

    /// <summary>Frames ordinary indexed rest geometry first, or standalone non-sky effects when no ordinary geometry exists.</summary>
    /// <param name="scene">The exact shared document submitted to rendering.</param>
    /// <param name="cancellationToken">Cancellation checked while validating, sampling, and measuring.</param>
    /// <returns>Finite world bounds in the existing model builder's right-handed Y-up coordinates.</returns>
    /// <remarks>Ordinary geometry retains priority. Standalone effect bounds cover every authored flipbook frame
    /// and billboard rotation; sky geometry and unrelated scenes never supply a framing target.</remarks>
    /// <exception cref="InvalidDataException">The selected scene contains no drawable indexed geometry.</exception>
    internal static Bounds3 Measure(ModelDocument scene, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return Measure(scene, scene.DefaultSceneIndex, cancellationToken);
    }

    /// <summary>Measures one requested scene's indexed rest geometry without including unrelated scene roots.</summary>
    /// <param name="scene">The complete shared document retained by the current preview.</param>
    /// <param name="sceneIndex">The exact original scene index requested by the viewer.</param>
    /// <param name="cancellationToken">Cancellation during validation, sampling and measurement.</param>
    /// <returns>Finite world bounds with ordinary geometry preferred over standalone non-sky effects.</returns>
    /// <exception cref="ArgumentNullException">The document is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The requested scene index does not exist.</exception>
    /// <exception cref="InvalidDataException">The source is malformed or the selected scene has no frameable indexed geometry.</exception>
    /// <exception cref="OperationCanceledException">Measurement is canceled.</exception>
    internal static Bounds3 Measure(ModelDocument scene, int sceneIndex, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        SceneValidation.ValidatePose(scene, cancellationToken);
        if ((uint)sceneIndex >= (uint)scene.Scenes.Count)
            throw new ArgumentOutOfRangeException(nameof(sceneIndex), sceneIndex, "The requested scene does not exist in the source.");
        return new ScenePresentationWorkspace(scene, sceneIndex, cancellationToken)
            .MeasureRestPreviewBounds(128L * 1024 * 1024, cancellationToken) ??
            throw new InvalidDataException("The native model scene has no indexed geometry outside sky subtrees.");
    }

    /// <summary>Frames model coordinates using shared camera mathematics and an explicit application orbit policy.</summary>
    /// <param name="bounds">Measured indexed geometry bounds, without an inferred game-unit conversion.</param>
    /// <param name="aspect">Positive actual viewport width divided by height.</param>
    /// <returns>The initial camera consumed unchanged by the shared native mouse controller.</returns>
    internal static CameraNavigationState Frame(Bounds3 bounds, float aspect) =>
        FrameCore(bounds, aspect, new Vector3(0.45f, 0.28f, -0.85f), Vector3.UnitY);

    /// <summary>Faces the qualified character toward screen-left in a fresh viewer, without changing retained cameras or thumbnails.</summary>
    /// <param name="scene">Already interpreted source and normalized axes.</param><param name="bounds">Actual visible bounds.</param>
    /// <param name="aspect">Positive viewport width divided by height.</param>
    /// <returns>The left-facing perspective camera on the qualified facial side, or the unchanged ordinary model default.</returns>
    internal static CameraNavigationState Frame(ModelDocument scene, Bounds3 bounds, float aspect)
    {
        if (ModelSourceFacing.Resolve(scene) is not { } axes)
        {
            return Frame(bounds, aspect);
        }
        var portrait = PortraitFraming.Create(bounds, axes.Facing, axes.Up, aspect, .01, region: null,
            PortraitFramingOrientation.CharacterFacingRight);
        // Mirror only the eye's lateral offset across the measured front/up plane. The source and right-facing
        // thumbnail recipe retain their original axes; this preset is used only when creating a fresh viewer camera.
        var side = Vector3.Normalize(Vector3.Cross(axes.Facing, axes.Up));
        var direction = Vector3.Reflect(-portrait.Pose.Forward, side);
        return FrameCore(bounds, aspect, direction, axes.Up);
    }

    /// <summary>Applies the existing radius-scaled perspective lens and navigation limits to explicit display axes.</summary>
    private static CameraNavigationState FrameCore(Bounds3 bounds, float aspect, Vector3 direction, Vector3 up)
    {
        var frame = CameraFraming.Perspective(bounds, direction, up,
            MathF.PI / 3, aspect, minimumRadius: 0.01);
        // Dolly changes distance without changing the lens. Keep a broad, explicitly bounded clipping
        // interval instead of inheriting the initial tight framing interval.
        var radius = Math.Max(bounds.Radius, 0.01);
        var distance = Vector3.Distance(frame.Pose.Position, bounds.Center);
        var maximumDistance = Math.Max(distance * 20d, radius * 40d);
        var lens = CameraLens.Perspective(frame.Lens.VerticalExtent, (float)(radius * 0.001),
            (float)(maximumDistance + radius * 2));
        return new CameraNavigationState(frame.Pose.Position, bounds.Center, up, lens,
            new CameraNavigationLimits(radius * 0.01, maximumDistance,
                (float)(radius * 0.01), (float)(radius * 40)));
    }
}
