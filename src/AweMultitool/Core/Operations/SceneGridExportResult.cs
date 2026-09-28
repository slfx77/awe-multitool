// SPDX-License-Identifier: 0BSD
namespace AweMultitool.Core.Operations;

/// <summary>Retains every completed grid publication in source-record order.</summary>
internal sealed class SceneGridExportResult
{
    /// <summary>Captures completed outputs without exposing the operation's mutable list.</summary>
    /// <param name="outputs">The completed publications, including repeated tile-map destinations.</param>
    internal SceneGridExportResult(IEnumerable<SceneGridExportOutput> outputs)
    {
        Outputs = Array.AsReadOnly(outputs.ToArray());
        WalkGridCount = Outputs.Count(static output => output.Kind == SceneGridExportKind.WalkGrid);
        TileMapCount = Outputs.Count - WalkGridCount;
    }

    /// <summary>Gets the ordered completed publications, preserving source offsets and repeated destinations.</summary>
    public IReadOnlyList<SceneGridExportOutput> Outputs { get; }

    /// <summary>Gets the number of authored walk grids written, excluding malformed and default grids.</summary>
    public int WalkGridCount { get; }

    /// <summary>Gets the number of tile maps written, including earlier writes later replaced by another map.</summary>
    public int TileMapCount { get; }
}
