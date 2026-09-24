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
    internal static SceneAnimationLayer[] CreateLayers(ModelDocument scene, double seconds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (!double.IsFinite(seconds) || seconds < 0 || seconds > float.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        var timeline = CreateTimeline(scene, cancellationToken);
        var layers = new SceneAnimationLayer[timeline.Clips.Count];
        timeline.Sample(seconds, layers, cancellationToken);
        return layers;
    }

    /// <summary>Applies the existing AWE duration interpretation to shared native playback and capture.</summary>
    /// <param name="scene">The exact normalized source, including independently indexed placed clips.</param>
    /// <param name="cancellationToken">Cancellation checked between source clips and channels.</param>
    /// <returns>An immutable Shared timeline; no timer, source, native object or serialized output is created.</returns>
    /// <exception cref="NotSupportedException">The source exceeds the bounded simultaneous clip selection.</exception>
    internal static SceneAnimationTimeline CreateTimeline(ModelDocument scene, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();
        if (scene.Animations.Count > SceneAnimationTimeline.MaximumClips)
            throw new NotSupportedException("The scene exceeds the simultaneous animation clip limit.");
        var clips = new SceneAnimationTimelineClip[scene.Animations.Count];
        for (var index = 0; index < clips.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var clip = scene.Animations[index];
            var duration = clip.DurationSeconds ?? 0;
            if (clip.DurationSeconds is null)
            {
                foreach (var track in clip.TransformTracks)
                { cancellationToken.ThrowIfCancellationRequested(); duration = Math.Max(duration, track.Times[^1]); }
                foreach (var track in clip.MatrixTracks)
                { cancellationToken.ThrowIfCancellationRequested(); duration = Math.Max(duration, track.Times[^1]); }
                foreach (var track in clip.MorphTracks)
                { cancellationToken.ThrowIfCancellationRequested(); duration = Math.Max(duration, track.Times[^1]); }
            }
            clips[index] = new SceneAnimationTimelineClip(index, duration > 0 ? duration : null, loop: duration > 0);
        }
        return new SceneAnimationTimeline(scene, clips, cancellationToken);
    }
}
