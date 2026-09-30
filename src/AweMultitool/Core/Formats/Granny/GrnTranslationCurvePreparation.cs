// SPDX-License-Identifier: 0BSD

using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Admits the qualified Granny 1 type-one absolute position policy without altering rotation or SRT composition.</summary>
internal static class GrnTranslationCurvePreparation
{
    /// <summary>Retains raw degree and position controls, or records one explicit reason that the source cannot be admitted.</summary>
    /// <param name="source">Original decoded position knots and vectors.</param>
    /// <param name="node">The mapped target node used in diagnostics.</param>
    /// <param name="limitations">Prepared model limitations that prevent exact native admission.</param>
    /// <param name="token">Cancels validation and control copying before publication.</param>
    /// <param name="curve">The owned source curve, or null when an unqualified policy was refused.</param>
    /// <returns>Whether the unchanged source controls have an executable qualified numeric policy.</returns>
    internal static bool TryCreate(GrnBoneCurves source, int node, ICollection<string> limitations,
        CancellationToken token, out SceneGrannyCurve? curve)
    {
        token.ThrowIfCancellationRequested();
        curve = null;
        if (source.CurveType != 1 || source.PositionDegree > 2)
        {
            limitations.Add($"Granny 1 type-{source.CurveType} degree-{source.PositionDegree} position curve at node {node} is unsupported.");
            return false;
        }
        var times = source.PositionTimes;
        if (times.Count == 0 || times.Count != source.Positions.Count || times.Count > SceneGrannyCurve.MaximumControlPointCount)
        {
            limitations.Add($"Granny 1 position curve at node {node} has an invalid or oversized control count.");
            return false;
        }
        for (var index = 0; index < times.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var position = source.Positions[index];
            if (!float.IsFinite(times[index]) || (index > 0 && times[index] <= times[index - 1]) ||
                !float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z))
            {
                limitations.Add($"Granny 1 position curve at node {node} requires finite controls and strictly increasing knots; repeated-knot RT evaluation is not qualified.");
                return false;
            }
        }
        var duration = source.PositionDegree == 2 ? times[^1] - times[0] : 0;
        if (!float.IsFinite(duration) || (source.PositionDegree == 2 && times.Count > 1 && duration <= 0))
        {
            limitations.Add($"Granny 1 quadratic position curve at node {node} has an unrepresentable terminal knot span.");
            return false;
        }
        var controls = new float[times.Count * 3];
        for (var index = 0; index < times.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var value = source.Positions[index];
            controls[index * 3] = value.X;
            controls[index * 3 + 1] = value.Y;
            controls[index * 3 + 2] = value.Z;
        }
        var owned = new SceneGrannyCurve((int)source.PositionDegree, 3, times, controls, duration,
            source.PositionDegree == 0 ? SceneGrannyKnotSelection.FirstAtOrAfter : SceneGrannyKnotSelection.FirstAfter);
        token.ThrowIfCancellationRequested();
        curve = owned;
        return true;
    }
}
