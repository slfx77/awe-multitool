using System.Globalization;
using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Core.Browsing;

/// <summary>Supplies canvas search fields and header filters to the shared browser projection.</summary>
/// <remarks>These rules read metadata only. They do not decode pixels, recover entries, select previews or plan exports.</remarks>
public static class CanvasBrowserFilter
{
    /// <summary>Returns the existing canvas browser's invariant searchable fields.</summary>
    /// <param name="reference">The exact source occurrence and its header facts.</param>
    /// <param name="displayName">The shown filename or authored container name.</param>
    /// <returns>Name, complete source path, relative directory, decimal chunk identifier and hexadecimal offset.</returns>
    /// <exception cref="ArgumentNullException">The reference or display name is null.</exception>
    public static IEnumerable<string?> SearchFields(CanvasRef reference, string displayName)
    {
        ArgumentNullException.ThrowIfNull(reference);
        ArgumentNullException.ThrowIfNull(displayName);
        return [displayName, reference.SourcePath, reference.RelativeDirectory,
            reference.ChunkId.ToString(CultureInfo.InvariantCulture),
            string.Create(CultureInfo.InvariantCulture, $"0x{reference.Offset:X}")];
    }

    /// <summary>Combines bit depth, longest-edge size and declared transparency without reading the source.</summary>
    /// <param name="reference">The occurrence whose optional header is examined.</param>
    /// <param name="depthSelection">The existing any/8/16/24/32-bit selector index; other values retain any-depth behavior.</param>
    /// <param name="sizeSelection">The existing any/tiny/sprite/large selector index, with boundaries at 16 and 128 pixels.</param>
    /// <param name="transparentOnly">Requires a declared transparency mechanism when true.</param>
    /// <returns>Whether all selected header filters match. Missing headers match only applicable unrestricted filters.</returns>
    /// <exception cref="ArgumentNullException">The reference is null.</exception>
    public static bool Matches(CanvasRef reference, int depthSelection, int sizeSelection, bool transparentOnly)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var depthMatches = depthSelection switch
        {
            1 => reference.Info?.Depth == 8,
            2 => reference.Info?.Depth == 16,
            3 => reference.Info?.Depth == 24,
            4 => reference.Info?.Depth == 32,
            _ => true
        };
        return depthMatches && MatchesSize(reference.Info, sizeSelection) &&
               (!transparentOnly || reference.Info?.HasTransparency == true);
    }

    /// <summary>Matches the longest declared edge while retaining the browser's unknown-header and selector fallback rules.</summary>
    /// <param name="info">The optional parsed canvas header.</param>
    /// <param name="selection">The existing size selector index.</param>
    /// <returns>True for unrestricted size or a matching known header.</returns>
    private static bool MatchesSize(CanvasInfo? info, int selection)
    {
        if (selection == 0) return true;
        if (info is null) return false;
        var longest = Math.Max(info.Width, info.Height);
        return selection switch
        {
            1 => longest <= 16,
            2 => longest is > 16 and <= 128,
            3 => longest > 128,
            _ => true
        };
    }
}
