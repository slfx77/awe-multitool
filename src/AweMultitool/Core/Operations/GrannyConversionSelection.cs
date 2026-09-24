// SPDX-License-Identifier: 0BSD
using System.Collections.ObjectModel;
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

    /// <summary>Captures the GUI's selected physical clip as an exact path within its retained folder source.</summary>
    /// <param name="physicalRoot">The folder owned by the retained source, including a directly opened model's folder.</param>
    /// <param name="ownAnimation">Whether the existing animation selector chose the model's own clip.</param>
    /// <param name="animationPath">The explicitly selected physical clip, or null for bind pose or the own clip.</param>
    /// <returns>Immutable source-relative options that cannot be redirected by a later UI selection.</returns>
    /// <exception cref="ArgumentException">The selected clip is outside the retained root or conflicts with the own clip.</exception>
    /// <remarks>The leading dot segment distinguishes an exact root file from basename companion lookup.
    /// This method performs no file reads and does not extend the source's ownership to an external file.</remarks>
    internal static IReadOnlyDictionary<string, string> CapturePhysicalSelection(string physicalRoot,
        bool ownAnimation, string? animationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(physicalRoot);
        if (ownAnimation && animationPath is not null)
            throw new ArgumentException("Own animation and an external animation cannot be selected together.", nameof(animationPath));
        if (animationPath is null) return CaptureOptions(ownAnimation, null, null);
        ArgumentException.ThrowIfNullOrWhiteSpace(animationPath);
        var relative = AssetPath.Normalize(Path.GetRelativePath(Path.GetFullPath(physicalRoot), Path.GetFullPath(animationPath)));
        if (relative.Length == 0)
            throw new ArgumentException("The selected animation must identify a file inside the retained source.", nameof(animationPath));
        return CaptureOptions(ownAnimation, "./" + relative, null);
    }
}
