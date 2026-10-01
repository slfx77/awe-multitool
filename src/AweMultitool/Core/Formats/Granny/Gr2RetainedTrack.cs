// SPDX-License-Identifier: 0BSD
using System.Numerics;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>One exact source track binding; duplicates remain visible for explicit native admission.</summary>
/// <param name="BoneIndex">The unique original bone selected by exact name.</param>
/// <param name="SourceGroupIndex">The original group ordinal.</param>
/// <param name="SourceTrackIndex">The original transform-track ordinal within that group.</param>
/// <param name="GroupName">The exact matching skeleton name.</param>
/// <param name="TrackName">The exact matched bone name.</param>
/// <param name="GroupInitialPlacement">The existing reader's independent group placement, without root rebasing.</param>
/// <param name="Curve">Owned raw source, nonnull even for a matched all-empty track; null only on explicit refusal.</param>
/// <param name="Limitation">A retained raw-preparation refusal, which does not change compatibility preparation.</param>
/// <param name="GroupInitialFrame">Original group placement components and flags, before normalization.</param>
/// <param name="GroupInitialFrameLimitation">An explicit original placement retention refusal.</param>
internal sealed record Gr2RetainedTrack(int BoneIndex, int SourceGroupIndex, int SourceTrackIndex,
    string? GroupName, string TrackName, Matrix4x4 GroupInitialPlacement, SceneGranny2SrtCurve? Curve,
    string? Limitation, SceneGranny2Frame? GroupInitialFrame = null, string? GroupInitialFrameLimitation = null);
