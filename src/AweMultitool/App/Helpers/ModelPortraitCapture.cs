// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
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
    /// <param name="isCharacter">Explicit source registration for character-facing full-model fallback; measured anatomy remains authoritative.</param>
    /// <returns>The complete pixel recipe, with explicit native payload limits.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The clip index or time is invalid.</exception>
    internal static NativeSceneCaptureRequest CreateRequest(int width, int height, ModelDocument scene, int? clipIndex,
        PortraitAnatomyBinding? portrait, double timeSeconds = 0, IReadOnlyList<SceneAnimationLayer>? animationLayers = null,
        bool isCharacter = false)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (clipIndex is { } selected && (uint)selected >= (uint)scene.Animations.Count)
            throw new ArgumentOutOfRangeException(nameof(clipIndex));
        if (!double.IsFinite(timeSeconds) || timeSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(timeSeconds));
        (PortraitRegion Region, Vector3 Facing, Vector3 Up)? measured = null;
        var bfbbRegion = portrait is null ? BfbbPortraitBinding.ResolveNodes(scene) : null;
        var headRegion = portrait is null && bfbbRegion is null ? GrnEomPortraitBinding.ResolveNodes(scene) : null;
        var previewLight = ModelSourceFacing.ResolvePreviewLightDirection(scene);
        // Match the approved EOM preview's complete studio light, not just its direction.
        // Every other source retains the existing thumbnail illumination.
        var appearance = new NativeSceneAppearance(new CameraPose(new(0, 0, -5), Vector3.UnitZ, Vector3.UnitY),
            CameraLens.Orthographic(2, .01f, 100), new Vector3(.04f),
            previewLight ?? Vector3.UnitY, previewLight.HasValue ? .75f : 1,
            previewLight.HasValue ? new Vector3(.2f) : Vector3.One);
        return new NativeSceneCaptureRequest(width, height, appearance)
        {
            BackgroundAlpha = 0,
            ClipIndex = clipIndex,
            AnimationLayers = animationLayers,
            TimeSeconds = timeSeconds,
            LoopClip = false,
            MeasureBounds = portrait is null && headRegion is null && bfbbRegion is null ? null : (pose, token) =>
            {
                measured = portrait is not null ? portrait.MeasureFrame(pose, token)
                    : bfbbRegion is not null ? BfbbPortraitBinding.MeasureFrame(pose, bfbbRegion, token)
                    : GrnEomPortraitBinding.MeasureFrame(pose, headRegion!, token);
                return new ScenePresentationWorkspace(scene, pose.SceneIndex, token).MeasurePreviewBounds(pose, token);
            },
            FrameCamera = (bounds, aspect) => measured is { } region
                ? PortraitFraming.Create(bounds ?? throw new InvalidDataException("The actor has no frameable geometry."),
                    region.Facing, region.Up, aspect, .01, region.Region,
                    PortraitFramingOrientation.CharacterFacingRight)
                : ModelPortraitFraming.CreateFullModel(scene, bounds, aspect, isCharacter),
            Preparation = new NativeScenePreparationOptions(256 * Mebibyte, 16 * (int)Mebibyte, 256 * Mebibyte),
            Limits = new NativeSceneLimits(256 * (ulong)Mebibyte, 512 * (ulong)Mebibyte, 32 * (ulong)Mebibyte),
            MaximumTargetBytes = 32 * Mebibyte,
            MaximumReadbackBytes = 64 * Mebibyte
        };
    }

}
