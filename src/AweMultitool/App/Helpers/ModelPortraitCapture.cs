// SPDX-License-Identifier: 0BSD
using System.Numerics;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;

namespace AweMultitool;

/// <summary>Composes one native portrait recipe for gallery artwork and explicit CLI captures.</summary>
/// <remarks>Each returned request has private pose measurement state and is used for one capture at a time.
/// Source interpretation remains in the application binding; measurement and camera framing are shared.</remarks>
internal static class ModelPortraitCapture
{
    private const long Mebibyte = 1024L * 1024;

    /// <summary>Creates transparent artwork at the selected first clip or rest, with a verified face region when available.</summary>
    /// <param name="width">The bounded output width in pixels.</param>
    /// <param name="height">The bounded output height in pixels.</param>
    /// <param name="scene">The exact normalized document used by the capture and optional anatomical binding.</param>
    /// <param name="clipIndex">An explicitly selected clip, or null for the rest pose.</param>
    /// <param name="portrait">An optional source-resolved facial and shoulder binding for that exact scene.</param>
    /// <param name="timeSeconds">The nonnegative selected clip time; thumbnail artwork uses zero.</param>
    /// <param name="animationLayers">Optional source timeline sample; null retains the existing selected-clip behavior.</param>
    /// <returns>The complete pixel recipe, with explicit native payload limits.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The clip index or time is invalid.</exception>
    internal static NativeSceneCaptureRequest CreateRequest(int width, int height, ModelDocument scene, int? clipIndex,
        PortraitAnatomyBinding? portrait, double timeSeconds = 0, IReadOnlyList<SceneAnimationLayer>? animationLayers = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (clipIndex is { } selected && (uint)selected >= (uint)scene.Animations.Count)
            throw new ArgumentOutOfRangeException(nameof(clipIndex));
        if (!double.IsFinite(timeSeconds) || timeSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(timeSeconds));
        (PortraitRegion Region, Vector3 Facing, Vector3 Up)? measured = null;
        var appearance = new NativeSceneAppearance(new CameraPose(new(0, 0, -5), Vector3.UnitZ, Vector3.UnitY),
            CameraLens.Orthographic(2, .01f, 100), new Vector3(.04f), Vector3.UnitY, 1, Vector3.One);
        return new NativeSceneCaptureRequest(width, height, appearance)
        {
            BackgroundAlpha = 0,
            ClipIndex = clipIndex,
            AnimationLayers = animationLayers,
            TimeSeconds = timeSeconds,
            LoopClip = false,
            MeasureBounds = portrait is null ? null : (pose, token) =>
            {
                measured = portrait.MeasureFrame(pose, token);
                return new ScenePresentationWorkspace(scene, pose.SceneIndex, token).MeasurePreviewBounds(pose, token);
            },
            FrameCamera = (bounds, aspect) => measured is { } region
                ? PortraitFraming.Create(bounds ?? throw new InvalidDataException("The actor has no frameable geometry."),
                    region.Facing, region.Up, aspect, .01, region.Region,
                    PortraitFramingOrientation.CharacterFacingRight)
                : FrameFullModel(bounds, aspect),
            Preparation = new NativeScenePreparationOptions(256 * Mebibyte, 16 * (int)Mebibyte, 256 * Mebibyte),
            Limits = new NativeSceneLimits(256 * (ulong)Mebibyte, 512 * (ulong)Mebibyte, 32 * (ulong)Mebibyte),
            MaximumTargetBytes = 32 * Mebibyte,
            MaximumReadbackBytes = 64 * Mebibyte
        };
    }

    /// <summary>Uses the shared object preset for the full-model fallback without inventing anatomical landmarks.</summary>
    /// <param name="bounds">The actual selected-pose framing bounds produced by native capture.</param>
    /// <param name="aspect">The physical output aspect ratio.</param>
    /// <returns>A Y-up orthographic isometric camera showing the explicit -Z front toward the image's lower-left.</returns>
    /// <exception cref="InvalidDataException">No frameable indexed geometry remains.</exception>
    private static CameraFrame FrameFullModel(Bounds3? bounds, float aspect) =>
        PortraitFraming.Create(bounds ?? throw new InvalidDataException("The native model has no frameable indexed geometry."),
            -Vector3.UnitZ, Vector3.UnitY, aspect, .01, region: null,
            orientation: PortraitFramingOrientation.ObjectFrontLowerLeft);

}
