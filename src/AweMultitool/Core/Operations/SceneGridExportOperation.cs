// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Scene;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Operations;

/// <summary>Publishes authored scene grids through one portable renderer and Shared's staged PNG writer.</summary>
internal sealed class SceneGridExportOperation : IExecutableOperation<SceneGridExportRequest, SceneGridExportResult>
{
    /// <summary>Prepares and publishes ordered scene-grid outputs off the native caller's thread.</summary>
    /// <param name="request">The captured input ownership and destination family.</param>
    /// <param name="cancellationToken">Cancels source admission, record processing, raster generation, and publication.</param>
    /// <returns>The completed outputs; an empty result means no nondefault grid or tile map was present.</returns>
    /// <remarks>Errors and cancellation stop later outputs without deleting earlier publications. Borrowed documents remain open; independently opened documents retire before completion.</remarks>
    public Task<SceneGridExportResult> ExecuteAsync(SceneGridExportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => WriteAsync(request, cancellationToken), cancellationToken);
    }

    /// <summary>Retains the original document while each record is decoded and its PNG is published.</summary>
    /// <param name="request">A borrowed scene or source-bound document opener.</param>
    /// <param name="cancellationToken">The independent export lifetime.</param>
    /// <returns>The complete ordered publication results.</returns>
    private static async Task<SceneGridExportResult> WriteAsync(SceneGridExportRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Scene is { } borrowed)
            return await WriteDocumentAsync(borrowed, request, cancellationToken).ConfigureAwait(false);

        var openScene = request.OpenScene ?? throw new InvalidOperationException("The scene export request has no input.");
        await using var owned = await openScene(cancellationToken).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(owned);
        return await WriteDocumentAsync(owned, request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Preserves original record order, malformed/default-grid skips, and repeated tile-map overwrites.</summary>
    /// <param name="scene">The original document, retained by its existing owner.</param>
    /// <param name="request">The captured output family.</param>
    /// <param name="cancellationToken">Cancellation before parsing, raster allocation, and publication.</param>
    /// <returns>One result per successful publication, including identical tile-map destinations.</returns>
    private static async Task<SceneGridExportResult> WriteDocumentAsync(SceneDocument scene,
        SceneGridExportRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var outputs = new List<SceneGridExportOutput>();
        var gridIndex = 0;
        foreach (var record in scene.Records)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(record.Code, "GRID", StringComparison.Ordinal))
            {
                var grid = ReadGrid(record);
                if (grid is null || grid.IsDefault) continue;
                request.Attempting?.Invoke(SceneGridExportKind.WalkGrid);
                var path = Path.Combine(request.OutputDirectory,
                    $"{request.FileStem}.grid{gridIndex++}.png");
                await WritePngAsync(path, grid.Side, grid.Side, grid.Cells, cancellationToken).ConfigureAwait(false);
                outputs.Add(new SceneGridExportOutput(path, SceneGridExportKind.WalkGrid, record.Offset));
            }
            else if (SceneTileMap.TryParse(record) is { } map)
            {
                request.Attempting?.Invoke(SceneGridExportKind.TileMap);
                var path = Path.Combine(request.OutputDirectory, $"{request.FileStem}.tilemap.png");
                await WritePngAsync(path, map.Width, map.Height, map.Cells, cancellationToken).ConfigureAwait(false);
                outputs.Add(new SceneGridExportOutput(path, SceneGridExportKind.TileMap, record.Offset));
            }
        }
        return new SceneGridExportResult(outputs);
    }

    /// <summary>Retains the existing silent skip for malformed authored walk-grid records.</summary>
    /// <param name="record">The original GRID occurrence.</param>
    /// <returns>The decoded grid or null when its stored extent is malformed.</returns>
    private static SceneWalkGrid? ReadGrid(SceneRecord record)
    {
        try
        {
            return SceneWalkGrid.Parse(record);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Maps stored cells to the existing scene palette and publishes only a complete PNG.</summary>
    /// <param name="path">The planned output path.</param>
    /// <param name="width">The original width in cells.</param>
    /// <param name="height">The original height in cells.</param>
    /// <param name="cells">The borrowed row-major cell values.</param>
    /// <param name="cancellationToken">Cancellation during raster generation, encoding, and staged publication.</param>
    /// <returns>Completion after publication, with no subsequent cancellation check.</returns>
    private static Task WritePngAsync(string path, int width, int height, IReadOnlyList<byte> cells,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rgba = new byte[checked(width * height * 4)];
        for (var index = 0; index < cells.Count && index < width * height; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            var (red, green, blue) = Color(cells[index]);
            rgba[index * 4] = red;
            rgba[index * 4 + 1] = green;
            rgba[index * 4 + 2] = blue;
            rgba[index * 4 + 3] = cells[index] == 0 ? (byte)0 : (byte)255;
        }
        return PngExporter.SavePngAsync(new DecodedImage(width, height, rgba), path,
            cancellationToken: cancellationToken);
    }

    /// <summary>Preserves scene-grid colors, including opaque black for unknown nonzero cells.</summary>
    /// <param name="cell">The original stored cell value.</param>
    /// <returns>The established RGB color, independent of cell transparency.</returns>
    private static (byte Red, byte Green, byte Blue) Color(byte cell) => cell switch
    {
        1 => (0x4C, 0xAF, 0x50),
        2 => (0xFF, 0xC1, 0x07),
        3 => (0xF4, 0x43, 0x36),
        4 => (0x21, 0x96, 0xF3),
        _ => (0x00, 0x00, 0x00)
    };
}
