using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Preserves the capture viewer's simultaneous unit-weight, independently looping clips.</summary>
internal static class CaptureAnimationPolicy
{
    /// <summary>Samples every original clip's clock at the requested capture time without merging identities.</summary>
    /// <param name="scene">The validated normalized scene.</param>
    /// <param name="seconds">Finite nonnegative absolute capture time representable as Float32.</param>
    /// <param name="cancellationToken">Cancellation checked between clips.</param>
    /// <returns>Owned layers in source order; empty means rest geometry with an independent effect clock.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The time cannot be represented by the scene sampler.</exception>
    internal static SceneAnimationLayer[] CreateLayers(SceneDocument scene, double seconds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (!double.IsFinite(seconds) || seconds < 0 || seconds > float.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        cancellationToken.ThrowIfCancellationRequested();
        var layers = new SceneAnimationLayer[scene.Animations.Count];
        for (var index = 0; index < layers.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var clip = scene.Animations[index];
            var duration = clip.DurationSeconds ?? 0;
            if (clip.DurationSeconds is null)
            {
                foreach (var track in clip.TransformTracks) duration = Math.Max(duration, track.Times[^1]);
                foreach (var track in clip.MatrixTracks) duration = Math.Max(duration, track.Times[^1]);
                foreach (var track in clip.MorphTracks) duration = Math.Max(duration, track.Times[^1]);
            }
            layers[index] = new SceneAnimationLayer(index, duration > 0 ? (float)(seconds % duration) : (float)seconds);
        }
        return layers;
    }
}
