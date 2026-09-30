// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Retains raw external SRT sources alongside existing channels through the already validated target binding.</summary>
internal static class GrnSrtAnimationPreparation
{
    /// <summary>Copies mapped raw sources without changing the source palette, hierarchy, self-animation or legacy channels.</summary>
    /// <param name="legacy">The completed original channel preparation and its existing limitations.</param>
    /// <param name="skeleton">Target-bone-order raw binds and unchanged split-joint preparation.</param>
    /// <param name="clip">The decoded selected external clip with source-local track identities.</param>
    /// <param name="trackOfBone">The existing exact-name/parent mapping; minus one denotes an unmatched target.</param>
    /// <param name="cancellationToken">Cancels between retained bones and before publishing the complete snapshot.</param>
    /// <returns>A preparation retaining all mapped sources or explicit raw-domain failures, independently of legacy channels.</returns>
    /// <exception cref="ArgumentNullException">A required preparation or mapping is null.</exception>
    /// <exception cref="OperationCanceledException">Preparation is canceled; no partial snapshot is returned.</exception>
    internal static GrnAnimationPreparation Attach(GrnAnimationPreparation legacy, GrnSkeletonPreparation skeleton,
        GrnClip clip, IReadOnlyList<int> trackOfBone, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(legacy);
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(trackOfBone);
        cancellationToken.ThrowIfCancellationRequested();
        var limitations = new List<string>();
        if (!float.IsFinite(clip.Duration) || clip.Duration < 0)
            limitations.Add("Granny 1 external SRT preparation requires a finite nonnegative source clip duration.");
        var binds = skeleton.RawBindFrames;
        SceneGranny1SrtCurve?[]? sources = null;
        if (binds is null || binds.Count != skeleton.Rest.Length || trackOfBone.Count != skeleton.Rest.Length)
        {
            limitations.Add("Granny 1 external SRT preparation requires one retained raw bind and mapping slot per target bone.");
        }
        else
        {
            sources = new SceneGranny1SrtCurve?[binds.Count];
            for (var bone = 0; bone < sources.Length; bone++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var track = trackOfBone[bone];
                if (track == -1) continue;
                if (track < 0 || track >= clip.Tracks.Count)
                {
                    limitations.Add($"Granny 1 target bone {bone} has an invalid external SRT track reference.");
                    continue;
                }
                try
                {
                    sources[bone] = GrnSrtCurvePreparation.Create(clip.Tracks[track], binds[bone], cancellationToken);
                }
                catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or ArithmeticException)
                {
                    limitations.Add($"Granny 1 target bone {bone}, source track {track}: {exception.Message}");
                }
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return legacy with
        {
            SrtSources = limitations.Count == 0 ? sources : null,
            SrtLimitations = limitations,
            SrtClipName = clip.Name,
            SrtClipDurationSeconds = clip.Duration
        };
    }
}
