using System.Text.RegularExpressions;
using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool;

/// <summary>One entry in the Textures tab's source list: a container, or the loose-file group.</summary>
/// <remarks>
///     Flat rather than expandable — the images live in the gallery beside this list, not underneath their
///     container — so the chevron stays hidden and <see cref="ListRow" /> is the right base.
/// </remarks>
public sealed partial class CanvasSourceRow : ListRow
{
    /// <summary>Null on the synthetic "everything" row.</summary>
    public CanvasSource? Source { get; init; }

    public required IReadOnlyList<CanvasRef> Items { get; init; }

    /// <summary>
    ///     Orders canvases so numbered runs read as sequences.
    /// </summary>
    /// <remarks>
    ///     An ordinal sort interleaves <c>1600</c>–<c>1609</c> with <c>16a</c>–<c>16z</c>, and scatters
    ///     the animation runs the art is full of — <c>collect01</c>…<c>collect31</c>, <c>gopher01</c>…
    ///     Splitting the trailing number out and comparing it numerically lays those out as contiguous
    ///     flipbooks, which is most of what makes a gallery of 340 tiles readable.
    /// </remarks>
    public static IReadOnlyList<CanvasRef> Sorted(IEnumerable<CanvasRef> items) =>
    [
        .. items
            .Select(item => (Item: item, Split: SplitTrailingNumber(item.Name)))
            .OrderBy(pair => pair.Split.Stem, StringComparer.OrdinalIgnoreCase)
            .ThenBy(pair => pair.Split.Number)
            .ThenBy(pair => pair.Item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(pair => pair.Item)
    ];

    private static (string Stem, long Number) SplitTrailingNumber(string name)
    {
        var match = TrailingNumber().Match(name);
        return match.Success && long.TryParse(match.Groups[2].Value, out var number)
            ? (match.Groups[1].Value, number)
            : (name, -1);
    }

    [GeneratedRegex(@"^(.*?)(\d+)$")]
    private static partial Regex TrailingNumber();
}