// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Owned resolved clip channels and explicit unsupported-curve limitations without document mutation.</summary>
/// <param name="Animation">Prepared channels, or null when no supported channels are available.</param>
/// <param name="Limitations">Existing native-preview limitations in source traversal order.</param>
internal sealed record GrnAnimationPreparation(ModelSkeletalAnimation? Animation, IReadOnlyList<string> Limitations)
{
    private readonly IReadOnlyList<SceneGranny1SrtCurve?>? _srtSources;
    private readonly IReadOnlyList<string> _srtLimitations = Array.Empty<string>();

    /// <summary>Gets owned external sources in target bone/RT-node order, with null entries for unmatched or absent tracks.</summary>
    /// <remarks>A null list means no external preparation was requested or the complete raw-source preparation was refused.
    /// Inspect <see cref="SrtLimitations"/> to distinguish refusal. Immutable source objects are shared by record copies.</remarks>
    internal IReadOnlyList<SceneGranny1SrtCurve?>? SrtSources
    {
        get => _srtSources;
        init => _srtSources = value is null ? null : Array.AsReadOnly(value.ToArray());
    }

    /// <summary>Gets raw-source admission failures without changing legacy channel or browser limitations.</summary>
    internal IReadOnlyList<string> SrtLimitations
    {
        get => _srtLimitations;
        init => _srtLimitations = Array.AsReadOnly(value.ToArray());
    }

    /// <summary>Gets the selected external clip's original name, including when every mapped channel is absent.</summary>
    internal string? SrtClipName { get; init; }

    /// <summary>Gets the selected external clip's original duration without deriving it from only mapped target channels.</summary>
    internal float? SrtClipDurationSeconds { get; init; }
}
