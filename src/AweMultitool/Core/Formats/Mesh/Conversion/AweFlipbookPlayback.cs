using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Applies AWE's existing native transport interval policy to original and reimported flipbooks.</summary>
internal static class AweFlipbookPlayback
{
    /// <summary>Adds a presentation-only clock when needed without altering authored animation intervals or frame periods.</summary>
    /// <param name="name">The source label used only for a synthesized presentation clip.</param>
    /// <param name="maximumPeriodMs">The largest finite positive source frame-group period, or zero without flipbooks.</param>
    /// <param name="animations">Owned clips; a synthesized clock is appended only when this collection is empty.</param>
    /// <param name="cancellationToken">Cancellation checked before admission and for each existing clip.</param>
    /// <returns>An unsupported native-clock reason, or null when the original independent periods can play.</returns>
    internal static string? Prepare(string name, float maximumPeriodMs, List<SceneAnimation> animations,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (maximumPeriodMs <= 0) return null;
        var interval = (float)(maximumPeriodMs / 1000d);
        if (!float.IsFinite(interval) || interval <= 0)
            return "A flipbook period must be representable by the native clock.";
        if (animations.Count == 0)
        {
            animations.Add(new SceneAnimation(name, [], SceneJson.Serialize(new JsonObject
            {
                ["aweFlipbookPlayback"] = new JsonObject
                {
                    ["version"] = 2,
                    ["maximumPeriodMs"] = maximumPeriodMs,
                    ["intervalPolicy"] = "maximum-authored-flipbook-period",
                    ["clock"] = "absolute-presentation-seconds",
                    ["intervalWrap"] = "clip-local-only"
                }
            }), durationSeconds: interval));
            return null;
        }
        foreach (var animation in animations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (animation.DurationSeconds is not { } duration || !float.IsFinite(duration) || duration <= 0)
                return "An existing animation requires a finite positive authored interval for native playback.";
        }
        return null;
    }
}
