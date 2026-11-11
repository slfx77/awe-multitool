using System.Numerics;
using System.Runtime.ExceptionServices;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;
using Slfx77.Multitool.Media.Images;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;

namespace AweMultitool;

/// <summary>Renders an admitted scene to a PNG through Shared's native offscreen capture.</summary>
/// <remarks>
///     <see cref="NativeCaptureAdmission"/> preserves capture-specific capability requirements, and
///     <see cref="CaptureCameraPolicy"/> reproduces the viewer's cameras. All admitted clips are
///     blended through Shared at their independently looping times, like the existing capture viewer.
///     An exported AWE timeline retains its declared selections, intervals and weights instead of those defaults.
///     Explicit portrait capture instead shares the gallery policy and samples only the first prepared clip or rest.
/// </remarks>
internal static class NativeCapture
{
    /// <summary>The bundled viewer's background, #12161f, in linear light.</summary>
    private static readonly Vector3 Background = new(SrgbToLinear(0x12), SrgbToLinear(0x16), SrgbToLinear(0x1f));

    /// <summary>Captures one admitted scene and writes the PNG.</summary>
    /// <param name="scene">A scene accepted by <see cref="NativeCaptureAdmission"/>.</param>
    /// <param name="isLevel">Whether automatic framing uses the level view.</param>
    /// <param name="pose">An explicit copied camera, or null for automatic framing at the sampled pose.</param>
    /// <param name="width">Validated output width.</param>
    /// <param name="height">Validated output height.</param>
    /// <param name="outputPath">Validated PNG path.</param>
    /// <param name="animationTime">Validated absolute animation time.</param>
    /// <param name="overwrite">Whether an existing file may be replaced.</param>
    /// <param name="cancellationToken">Command cancellation.</param>
    /// <returns>Completion after the PNG is written.</returns>
    internal static Task RunAsync(ModelDocument scene, bool isLevel, CapturePose? pose, int width, int height,
        string outputPath, double animationTime, bool overwrite, CancellationToken cancellationToken)
    {
        var aspect = width / (float)height;
        // Lighting and background only; the frame policy below supplies the rendered camera.
        var initial = CaptureCameraPolicy.Framed(scene, null, isLevel, aspect);
        var appearance = new NativeSceneAppearance(initial.Pose, initial.Lens, Background, Vector3.UnitY, 1, Vector3.One);
        var boundsPolicy = new CaptureSceneBounds(scene, scene.DefaultSceneIndex, cancellationToken);
        var request = new NativeSceneCaptureRequest(width, height, appearance)
        {
            AnimationLayers = CaptureAnimationPolicy.CreateLayers(scene, animationTime, cancellationToken),
            TimeSeconds = animationTime,
            MeasureBounds = boundsPolicy.Measure,
            FrameFromRestPose = pose is not null,
            FrameCamera = pose is null
                ? (bounds, frameAspect) => CaptureCameraPolicy.Framed(scene, bounds, isLevel, frameAspect)
                : (bounds, frameAspect) => CaptureCameraPolicy.Explicit(
                    pose.X, pose.Y, pose.Z, pose.Yaw, pose.Pitch, pose.Fov, bounds, frameAspect)
        };

        return CaptureAsync(scene, scene.DefaultSceneIndex, request, outputPath, overwrite, cancellationToken);
    }

    /// <summary>Replays the exact camera, selected clip and independent effects clock copied from a native viewport.</summary>
    /// <param name="scene">The scene admitted with the copied state and ordinary source options.</param>
    /// <param name="state">The source-relative scene identity, selected pose and complete rendering state.</param>
    /// <param name="outputPath">The validated PNG destination.</param>
    /// <param name="overwrite">Whether the completed PNG may replace an existing file.</param>
    /// <param name="cancellationToken">Command cancellation.</param>
    /// <returns>Completion after native retirement and successful PNG commit.</returns>
    /// <exception cref="ArgumentException">A copied scene or clip identity is absent from the source.</exception>
    internal static Task RunAsync(ModelDocument scene, SceneCaptureState state, string outputPath, bool overwrite,
        CancellationToken cancellationToken)
    {
        if (NativeCaptureAdmission.ValidateState(scene, state) is { } failure)
            throw new ArgumentException(failure, nameof(state));
        return CaptureAsync(scene, state.SceneIndex, NativeSceneCaptureRequest.FromState(state), outputPath,
            overwrite, cancellationToken);
    }

    /// <summary>Captures supported authored face or head-region anatomy through the model gallery's native framing request.</summary>
    /// <param name="scene">The exact admitted prepared document retaining its authored anatomy and selected source clips.</param>
    /// <param name="width">Validated output width.</param>
    /// <param name="height">Validated output height.</param>
    /// <param name="outputPath">Validated PNG destination.</param>
    /// <param name="animationTime">The nonnegative source-clip sample and presentation time.</param>
    /// <param name="overwrite">Whether a successful PNG may replace an existing file.</param>
    /// <param name="cancellationToken">Command cancellation through binding, rendering and output.</param>
    /// <returns>Completion after native retirement and the PNG commit.</returns>
    /// <exception cref="ArgumentNullException">The scene is null.</exception>
    /// <exception cref="NotSupportedException">The source has no supported authored portrait anatomy.</exception>
    /// <exception cref="InvalidDataException">Present authored anatomy is malformed or cannot define a posed face frame.</exception>
    /// <exception cref="OperationCanceledException">The command is canceled.</exception>
    /// <remarks>Only clip zero is sampled when the prepared source has clips; no other clip is blended and no idle
    /// animation is inferred. Sources without selected clips use their rest pose.</remarks>
    internal static Task RunPortraitAsync(ModelDocument scene, int width, int height, string outputPath,
        double animationTime, bool overwrite, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        var portrait = ModelPortraitBinding.TryCreate(scene, cancellationToken);
        if (portrait is null && GrnEomPortraitBinding.ResolveNodes(scene, cancellationToken) is null)
            throw new NotSupportedException("--portrait requires supported Granny 1/2 authored face or head-region anatomy; this source has no supported binding.");
        int? clipIndex = scene.Animations.Count > 0 ? 0 : null;
        var request = ModelPortraitCapture.CreateRequest(width, height, scene, clipIndex, portrait, animationTime);
        return CaptureAsync(scene, scene.DefaultSceneIndex, request, outputPath, overwrite, cancellationToken);
    }

    /// <summary>Checks the native shader's imported material capabilities before auto capture commits to a renderer.</summary>
    /// <param name="scene">The imported shared document.</param>
    /// <param name="state">An optional copied scene selection.</param>
    /// <param name="cancellationToken">The command or source preparation lifetime.</param>
    /// <exception cref="NotSupportedException">An authored material capability requires the existing viewer.</exception>
    internal static void ValidateImportedMaterials(ModelDocument scene, SceneCaptureState? state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ValidateImportedMaterials(scene, state?.SceneIndex ?? scene.DefaultSceneIndex, cancellationToken);
    }

    /// <summary>Checks imported material capabilities only for draws reached from the requested scene roots.</summary>
    /// <param name="scene">The complete immutable imported document.</param>
    /// <param name="sceneIndex">The exact original scene index requested by the viewer.</param>
    /// <param name="cancellationToken">The current source and scene preparation lifetime.</param>
    /// <exception cref="ArgumentNullException">The document is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The requested scene index does not exist.</exception>
    /// <exception cref="InvalidDataException">The document contains malformed source data.</exception>
    /// <exception cref="NotSupportedException">A material used by the selected scene requires the existing viewer.</exception>
    /// <exception cref="OperationCanceledException">Validation is canceled.</exception>
    /// <remarks>Material admission reads source declarations and selected placements, not evaluated material values.
    /// Shared capture validates its actual prepared pose before decoding images or acquiring a GPU device;
    /// this preflight keeps capability fallback early without allocating a separate pose workspace.</remarks>
    internal static void ValidateImportedMaterials(ModelDocument scene, int sceneIndex, CancellationToken cancellationToken)
    {
        NativeSceneMaterialAdmission.Validate(scene, sceneIndex, cancellationToken);
        SceneValidation.ValidatePose(scene, cancellationToken);
    }

    /// <summary>Shares GPU ownership, failure propagation and PNG commit for legacy framing and copied native state.</summary>
    /// <param name="scene">The immutable source held through capture.</param>
    /// <param name="sceneIndex">The admitted selected scene.</param>
    /// <param name="request">The complete native rendering request.</param>
    /// <param name="outputPath">The PNG destination.</param>
    /// <param name="overwrite">Whether successful output may replace an existing file.</param>
    /// <param name="cancellationToken">Cancellation observed through native rendering and output.</param>
    /// <returns>Completion after every native owner retires and the PNG commits.</returns>
    /// <exception cref="ModelSourceRetirementException">Native cleanup is incomplete; retain its exact owner ahead of the original source until an explicit retry succeeds.</exception>
    private static async Task CaptureAsync(ModelDocument scene, int sceneIndex, NativeSceneCaptureRequest request,
        string outputPath, bool overwrite, CancellationToken cancellationToken)
    {
        var capture = new NativeSceneCapture();
        DecodedImage? image = null;
        Exception? captureFailure = null;
        try
        {
            image = await capture.CaptureAsync(_ => Task.FromResult(new NativeSceneInput(scene, sceneIndex)), request,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            captureFailure = failure;
        }
        try { await capture.DisposeAsync().ConfigureAwait(false); }
        catch (Exception cleanupFailure)
        {
            // The caller must retain the render owner ahead of any original source while GPU retirement is uncertain.
            throw new ModelSourceRetirementException(captureFailure is null ? cleanupFailure.Message :
                "Native capture and owner retirement both failed.", capture, cleanupFailure, captureFailure);
        }
        if (captureFailure is not null) ExceptionDispatchInfo.Capture(captureFailure).Throw();

        // Complete native retirement before opening output, and keep rendering failures visible if
        // cleanup also fails. The returned pixels own their memory independently of the renderer.
        await PngExporter.SavePngAsync(image!, outputPath, overwrite, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Decodes one sRGB byte.</summary>
    /// <param name="value">Encoded channel.</param>
    /// <returns>Linear channel.</returns>
    private static float SrgbToLinear(byte value)
    {
        var c = value / 255f;
        return c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
    }
}
