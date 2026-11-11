using System.Numerics;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Reproduces the bundled viewer's capture cameras with Shared camera types.</summary>
/// <remarks>
///     Existing capture commands and copied viewer poses keep their compositions when the native renderer
///     replaces the web page. The conventions are those of <c>Assets/mesh-viewer.html</c>: a 50° vertical
///     field of view for automatic framing, <c>frameModel</c>'s view directions and distance, clipping at
///     1/500 and 100 times the framing radius, and <c>setCameraPose</c>'s three.js <c>YXZ</c> yaw/pitch.
///     Source-qualified actors instead use the fresh native viewer's automatic frame so their measured front is visible.
///     Coordinates are the model builders' right-handed Y-up space.
/// </remarks>
internal static class CaptureCameraPolicy
{
    /// <summary>The viewer camera's field of view, used whenever no explicit pose supplies one.</summary>
    internal const double DefaultFieldOfViewDegrees = 50;

    // Unqualified models retain the legacy -Z view; levels keep a high three-quarter view.
    private static readonly Vector3 ModelView = new(0.45f, 0.28f, -0.85f);
    private static readonly Vector3 LevelView = new(0.6f, 0.45f, 0.6f);

    /// <summary>Uses the native viewer's measured facial side for qualified sources and preserves other capture defaults.</summary>
    /// <param name="scene">The prepared document retaining its original source evidence.</param>
    /// <param name="bounds">Complete posed bounds, or null before measurable geometry is available.</param>
    /// <param name="isLevel">Whether the capture retains the level framing policy.</param>
    /// <param name="aspect">Output width divided by height.</param>
    /// <returns>The qualified viewer frame or the unchanged legacy capture frame.</returns>
    internal static CameraFrame Framed(ModelDocument scene, Bounds3? bounds, bool isLevel, float aspect)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return !isLevel && bounds is not null && ModelSourceFacing.Resolve(scene) is not null
            ? NativeModelPreviewAdmission.Frame(scene, bounds, aspect).CreateFrame(aspect, 1)
            : Framed(bounds, isLevel, aspect);
    }

    /// <summary>Frames posed bounds the way the viewer frames a newly loaded model or level.</summary>
    /// <param name="bounds">Posed bounds, or null when the scene has no measurable geometry.</param>
    /// <param name="isLevel">Whether to use the level view direction.</param>
    /// <param name="aspect">Output width divided by height.</param>
    /// <returns>A perspective frame looking at the bounds center.</returns>
    internal static CameraFrame Framed(Bounds3? bounds, bool isLevel, float aspect)
    {
        var (center, radius) = Sphere(bounds);
        var fieldOfView = DefaultFieldOfViewDegrees * Math.PI / 180;
        var distance = radius / Math.Tan(fieldOfView / 2) * 1.15;
        // The viewer offsets by the unnormalized direction; keep that exact distance.
        var view = isLevel ? LevelView : ModelView;
        var eye = new Vector3((float)(center.X + distance * view.X), (float)(center.Y + distance * view.Y),
            (float)(center.Z + distance * view.Z));
        return new CameraFrame(CameraPose.LookAt(eye, center, Vector3.UnitY), Lens(fieldOfView, radius), aspect);
    }

    /// <summary>Replays a pose copied from the viewer.</summary>
    /// <param name="x">Eye X in world units.</param>
    /// <param name="y">Eye Y in world units.</param>
    /// <param name="z">Eye Z in world units.</param>
    /// <param name="yawDegrees">Rotation about +Y; zero looks along -Z.</param>
    /// <param name="pitchDegrees">Rotation about the camera's X axis; positive looks up.</param>
    /// <param name="fieldOfViewDegrees">Vertical field of view in (0,180).</param>
    /// <param name="bounds">Rest bounds that retain the clipping interval from the viewer's initial load framing.</param>
    /// <param name="aspect">Output width divided by height.</param>
    /// <returns>A perspective frame with the copied position and orientation.</returns>
    internal static CameraFrame Explicit(double x, double y, double z, double yawDegrees, double pitchDegrees,
        double fieldOfViewDegrees, Bounds3? bounds, float aspect)
    {
        var yaw = yawDegrees * Math.PI / 180;
        var pitch = pitchDegrees * Math.PI / 180;
        // three.js Euler(pitch, yaw, 0, 'YXZ') applied to the camera's -Z forward and +Y up.
        var forward = new Vector3((float)(-Math.Sin(yaw) * Math.Cos(pitch)), (float)Math.Sin(pitch),
            (float)(-Math.Cos(yaw) * Math.Cos(pitch)));
        var up = new Vector3((float)(Math.Sin(yaw) * Math.Sin(pitch)), (float)Math.Cos(pitch),
            (float)(Math.Cos(yaw) * Math.Sin(pitch)));
        var pose = new CameraPose(new Vector3((float)x, (float)y, (float)z), forward, up);
        var (_, radius) = Sphere(bounds);
        return new CameraFrame(pose, Lens(fieldOfViewDegrees * Math.PI / 180, radius), aspect);
    }

    /// <summary>Returns the viewer's bounding sphere, with its minimum radius for empty scenes.</summary>
    /// <param name="bounds">Posed bounds, or null.</param>
    /// <returns>Center and positive radius.</returns>
    private static (Vector3 Center, double Radius) Sphere(Bounds3? bounds) =>
        bounds is null ? (Vector3.Zero, 1e-4) : (bounds.Center, Math.Max(bounds.Radius, 1e-4));

    /// <summary>Builds the viewer's perspective lens for a framing radius.</summary>
    /// <param name="fieldOfViewRadians">Vertical field of view.</param>
    /// <param name="radius">Positive framing radius.</param>
    /// <returns>A lens clipping at radius/500 and radius*100.</returns>
    private static CameraLens Lens(double fieldOfViewRadians, double radius) =>
        CameraLens.Perspective((float)fieldOfViewRadians, (float)(radius / 500), (float)(radius * 100));
}
