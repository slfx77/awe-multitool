// SPDX-License-Identifier: 0BSD
using System.Collections.ObjectModel;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Core.Operations;

/// <summary>Captures explicit Granny animation choices for a retained source conversion request.</summary>
internal static class GrannyConversionSelection
{
    /// <summary>Copies CLI or adapter choices without inferring an animation or dropping an explicit false value.</summary>
    /// <param name="ownAnimation">An explicit own-clip choice, or null when the caller omitted that option.</param>
    /// <param name="animationSource">A retained source-relative path or companion name, never a physical path.</param>
    /// <param name="animationOccurrence">An exact occurrence token, or null to require a unique match.</param>
    /// <returns>An immutable option snapshot; absent choices remain absent.</returns>
    /// <remarks>The reader validates applicability and resolves companions under the caller's source lease.</remarks>
    internal static IReadOnlyDictionary<string, string> CaptureOptions(bool? ownAnimation,
        string? animationSource, string? animationOccurrence)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        if (ownAnimation is { } own)
            options.Add(GrannyModelSourceOptions.OwnAnimationOption, own ? "true" : "false");
        if (animationSource is not null)
            options.Add(GrannyModelSourceOptions.AnimationSourceOption, animationSource);
        if (animationOccurrence is not null)
            options.Add(GrannyModelSourceOptions.AnimationOccurrenceOption, animationOccurrence);
        return new ReadOnlyDictionary<string, string>(options);
    }

    /// <summary>Captures only defaults actually admitted by the completed retained-source preparation for conversion.</summary>
    /// <param name="options">The explicit choices made before preparation; these always take precedence.</param>
    /// <param name="prepared">The successful source-relative appearance preparation, including optional-idle fallback.</param>
    /// <returns>An immutable conversion snapshot; raw source dumps continue using the original explicit options.</returns>
    internal static IReadOnlyDictionary<string, string> CapturePreparedAppearance(
        IReadOnlyDictionary<string, string> options, ModelThumbnailPreparation prepared)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(prepared);
        var captured = new Dictionary<string, string>(options, StringComparer.Ordinal);
        if (!captured.ContainsKey(GrannyModelSourceOptions.OwnAnimationOption) &&
            !captured.ContainsKey(GrannyModelSourceOptions.AnimationSourceOption) &&
            !captured.ContainsKey(GrannyModelSourceOptions.AnimationOccurrenceOption))
        {
            if (prepared.IdleBinding is { } idle)
            {
                captured.Add(GrannyModelSourceOptions.AnimationSourceOption, "./" + AssetPath.Normalize(idle.AnimationPath));
            }
            else
            {
                captured.Add(GrannyModelSourceOptions.OwnAnimationOption, "false");
            }
        }
        if (!captured.ContainsKey(GrannyModelSourceOptions.BfbbOutfitSourceOption) &&
            !captured.ContainsKey(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption) &&
            prepared.InitialAppearanceBinding?.InitialOutfitPath is { } outfit)
        {
            captured.Add(GrannyModelSourceOptions.BfbbOutfitSourceOption, "./" + AssetPath.Normalize(outfit));
        }
        return new ReadOnlyDictionary<string, string>(captured);
    }

    /// <summary>Preserves the same animation choice for thumbnail and source-export requests.</summary>
    /// <param name="physicalRoot">The already retained source root.</param>
    /// <param name="request">The immutable source-default, bind-pose, own-clip or external-clip choice.</param>
    /// <returns>Exact retained-source options; an omitted choice remains omitted.</returns>
    /// <exception cref="ArgumentException">An explicit bind pose conflicts with a selected clip.</exception>
    internal static IReadOnlyDictionary<string, string> CapturePhysicalSelection(string physicalRoot, ModelPreviewRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ExplicitBindPose && (request.AnimateOwnAnimation || request.AnimationPath is not null))
        {
            throw new ArgumentException("Bind pose cannot be combined with an animation selection.", nameof(request));
        }
        bool? own = null;
        if (request.AnimateOwnAnimation)
        {
            own = true;
        }
        else if (request.ExplicitBindPose)
        {
            own = false;
        }
        return CapturePhysicalSelection(physicalRoot, own, request.AnimationPath);
    }

    /// <summary>Captures the GUI's selected physical clip as an exact path within its retained folder source.</summary>
    /// <param name="physicalRoot">The folder owned by the retained source, including a directly opened model's folder.</param>
    /// <param name="ownAnimation">True for the own clip, false for explicit bind pose, or null for source-default selection.</param>
    /// <param name="animationPath">The explicitly selected physical clip, or null for bind pose or the own clip.</param>
    /// <returns>Immutable source-relative options that cannot be redirected by a later UI selection.</returns>
    /// <exception cref="ArgumentException">The selected clip is outside the retained root or conflicts with the own clip.</exception>
    /// <remarks>The leading dot segment distinguishes an exact root file from basename companion lookup.
    /// This method performs no file reads and does not extend the source's ownership to an external file.</remarks>
    internal static IReadOnlyDictionary<string, string> CapturePhysicalSelection(string physicalRoot,
        bool? ownAnimation, string? animationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(physicalRoot);
        if (ownAnimation == true && animationPath is not null)
        {
            throw new ArgumentException("Own animation and an external animation cannot be selected together.", nameof(animationPath));
        }
        if (animationPath is null) return CaptureOptions(ownAnimation, null, null);
        ArgumentException.ThrowIfNullOrWhiteSpace(animationPath);
        var relative = AssetPath.Normalize(Path.GetRelativePath(Path.GetFullPath(physicalRoot), Path.GetFullPath(animationPath)));
        if (relative.Length == 0)
            throw new ArgumentException("The selected animation must identify a file inside the retained source.", nameof(animationPath));
        return CaptureOptions(ownAnimation, "./" + relative, null);
    }
}
