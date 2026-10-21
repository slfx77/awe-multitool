// SPDX-License-Identifier: 0BSD
using System.Numerics;
using Slfx77.Multitool.Core.Presentation;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Frames complete normalized geometry when no verified portrait region is available.</summary>
internal static class ModelPortraitFraming
{
    /// <summary>Uses one qualified source front and role while retaining full-model framing without invented anatomy.</summary>
    /// <param name="scene">Already interpreted source identity and normalized coordinate evidence.</param>
    /// <param name="bounds">Complete posed geometry bounds.</param>
    /// <param name="aspect">Positive output width divided by height.</param>
    /// <param name="isCharacter">An independently qualified caller role, preserved for unrelated sources.</param>
    /// <returns>The existing full-model fallback or the source-qualified character frame.</returns>
    internal static CameraFrame CreateFullModel(ModelDocument scene, Bounds3? bounds, float aspect, bool isCharacter = false)
    {
        if (ModelSourceFacing.Resolve(scene) is not { } axes)
        {
            return CreateFullModel(bounds, aspect, isCharacter);
        }
        return PortraitFraming.Create(bounds ?? throw new InvalidDataException("The native model has no frameable indexed geometry."),
            axes.Facing, axes.Up, aspect, .01, region: null, PortraitFramingOrientation.CharacterFacingRight);
    }

    /// <summary>Uses the explicit character or prop orientation without inventing anatomy or changing the source pose.</summary>
    /// <param name="bounds">Bounds of the complete posed model in normalized document coordinates.</param>
    /// <param name="aspect">The positive finite output width divided by height.</param>
    /// <param name="isCharacter">A qualified character faces right; props and unqualified models face lower-left.</param>
    /// <returns>The shared orthographic full-model frame using the adapter's existing negative-Z front and positive-Y up.</returns>
    /// <exception cref="InvalidDataException">The model has no frameable indexed geometry.</exception>
    /// <exception cref="ArgumentException">The supplied bounds or aspect cannot define a finite camera.</exception>
    /// <exception cref="ArithmeticException">Float32 cannot represent the required full-model frame.</exception>
    /// <remarks>Role does not establish a face, gaze or game-specific facing axis. Verified anatomy retains its separate
    /// measured-axis path. Work and storage remain constant through the existing shared eight-corner framing operation.</remarks>
    internal static CameraFrame CreateFullModel(Bounds3? bounds, float aspect, bool isCharacter = false) =>
        PortraitFraming.Create(bounds ?? throw new InvalidDataException("The native model has no frameable indexed geometry."),
            -Vector3.UnitZ, Vector3.UnitY, aspect, .01, region: null,
            orientation: isCharacter ? PortraitFramingOrientation.CharacterFacingRight
                : PortraitFramingOrientation.ObjectFrontLowerLeft);
}
