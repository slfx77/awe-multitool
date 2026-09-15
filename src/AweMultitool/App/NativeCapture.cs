using System.Numerics;
using System.Runtime.InteropServices;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.WinUI.Direct3D12.Scenes;

namespace AweMultitool;

/// <summary>Renders an admitted scene to a PNG through Shared's native offscreen capture.</summary>
/// <remarks>
///     Admission, framing and pose conventions match the GUI's native viewer and the web capture it
///     replaces: <see cref="NativeModelPreviewAdmission"/> decides what the native renderer supports, and
///     <see cref="CaptureCameraPolicy"/> reproduces the viewer's cameras. The first clip is sampled at the
///     requested absolute time, looping at its authored duration like the viewer's animation mixer.
/// </remarks>
internal static class NativeCapture
{
    /// <summary>The bundled viewer's background, #12161f, in linear light.</summary>
    private static readonly Vector3 Background = new(SrgbToLinear(0x12), SrgbToLinear(0x16), SrgbToLinear(0x1f));

    /// <summary>Captures one admitted scene and writes the PNG.</summary>
    /// <param name="scene">A scene accepted by <see cref="NativeModelPreviewAdmission.TryAdapt"/>.</param>
    /// <param name="isLevel">Whether automatic framing uses the level view.</param>
    /// <param name="pose">An explicit copied camera, or null for automatic framing at the sampled pose.</param>
    /// <param name="width">Validated output width.</param>
    /// <param name="height">Validated output height.</param>
    /// <param name="outputPath">Validated PNG path.</param>
    /// <param name="animationTime">Validated absolute animation time.</param>
    /// <param name="overwrite">Whether an existing file may be replaced.</param>
    /// <param name="cancellationToken">Command cancellation.</param>
    /// <returns>Completion after the PNG is written.</returns>
    internal static async Task RunAsync(SceneDocument scene, bool isLevel, CapturePose? pose, int width, int height,
        string outputPath, double animationTime, bool overwrite, CancellationToken cancellationToken)
    {
        var aspect = width / (float)height;
        // Lighting and background only; the frame policy below supplies the rendered camera.
        var initial = CaptureCameraPolicy.Framed(null, isLevel, aspect);
        var appearance = new NativeSceneAppearance(initial.Pose, initial.Lens, Background, Vector3.UnitY, 1, Vector3.One);
        var request = new NativeSceneCaptureRequest(width, height, appearance)
        {
            ClipIndex = scene.Animations.Count > 0 ? 0 : null,
            TimeSeconds = animationTime,
            FrameCamera = pose is null
                ? (bounds, frameAspect) => CaptureCameraPolicy.Framed(bounds, isLevel, frameAspect)
                : (bounds, frameAspect) => CaptureCameraPolicy.Explicit(
                    pose.X, pose.Y, pose.Z, pose.Yaw, pose.Pitch, pose.Fov, bounds, frameAspect)
        };

        var capture = new NativeSceneCapture();
        await using (capture.ConfigureAwait(false))
        {
            var image = await capture.CaptureAsync(_ => Task.FromResult(new NativeSceneInput(scene, 0)), request,
                cancellationToken).ConfigureAwait(false);
            var pixels = MemoryMarshal.TryGetArray(image.Pixels, out var segment) &&
                         segment.Offset == 0 && segment.Count == segment.Array!.Length
                ? segment.Array
                : image.Pixels.ToArray();
            var png = ImageWriter.WritePngToMemory(image.Width, image.Height, pixels);
            var fullOutputPath = Path.GetFullPath(outputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullOutputPath)!);
            await using var output = new FileStream(fullOutputPath, overwrite ? FileMode.Create : FileMode.CreateNew,
                FileAccess.Write, FileShare.None, bufferSize: 81920, useAsync: true);
            await output.WriteAsync(png, cancellationToken).ConfigureAwait(false);
        }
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
