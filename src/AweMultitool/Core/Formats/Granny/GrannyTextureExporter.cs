using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Granny.Textures;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Enumerates and writes Granny textures without invoking proprietary runtime callbacks.</summary>
public static class GrannyTextureExporter
{
    /// <summary>Every already-decoded texture in a Granny 1 document, in compact document order.</summary>
    public static IReadOnlyList<GrannyTextureExportItem> FromDocument(LegacyModelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return
        [
            .. document.Textures.Select((texture, index) => new GrannyTextureExportItem(
                index + 1,
                texture.Name,
                null,
                GrannyTextureExportKind.Decoded,
                texture))
        ];
    }

    /// <summary>
    ///     Every reflected Granny 2 texture. Implemented raw, S3TC and Bink revisions are decoded;
    ///     other Bink revisions retain their existing classification and other encodings are unsupported.
    /// </summary>
    /// <param name="tree">The reflected Granny 2 texture table.</param>
    /// <param name="cancellationToken">Job cancellation observed between textures and through every decoded level.</param>
    /// <returns>Prepared PNG items and explicit unsupported classifications in original order.</returns>
    public static IReadOnlyList<GrannyTextureExportItem> FromGranny2(Gr2TypeTree tree, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tree);
        cancellationToken.ThrowIfCancellationRequested();
        var sources = tree.RootObject["Textures"].ReadObjects();
        var result = new List<GrannyTextureExportItem>(sources.Count);
        for (var index = 0; index < sources.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ordinal = index + 1;
            if (sources[index] is not { } source)
            {
                result.Add(new GrannyTextureExportItem(
                    ordinal, null, null, GrannyTextureExportKind.Unsupported, null));
                continue;
            }

            var sourceName = source["FromFileName"].ReadString();
            var encoding = source["Encoding"].ReadInt32();
            if (encoding == 3 && !Gr2BinkTextureDecoder.IsSupported(source["SubFormat"].ReadInt32()))
            {
                result.Add(new GrannyTextureExportItem(
                    ordinal, sourceName, encoding, GrannyTextureExportKind.ProprietaryBink, null));
                continue;
            }

            if (encoding is not (1 or 2 or 3))
            {
                result.Add(new GrannyTextureExportItem(
                    ordinal, sourceName, encoding, GrannyTextureExportKind.Unsupported, null));
                continue;
            }

            var texture = Gr2TextureDecoder.Decode(source, $"texture{ordinal}", cancellationToken: cancellationToken) ??
                          throw new InvalidDataException(
                              $"Texture {ordinal} uses supported encoding {encoding} but did not decode.");
            result.Add(new GrannyTextureExportItem(
                ordinal, sourceName, encoding, GrannyTextureExportKind.Decoded, texture));
        }

        return result;
    }

    /// <summary>Writes one decoded item to its safe, ordinal-bearing PNG destination.</summary>
    public static string Write(
        GrannyTextureExportItem item,
        string textureRoot,
        string relativeSourcePath) =>
        WriteAsync(item, textureRoot, relativeSourcePath, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>Publishes one prepared texture through the shared PNG writer, retaining its ordinal and source-relative name.</summary>
    /// <param name="item">A decoded texture whose PNG memory remains stable through completion.</param>
    /// <param name="textureRoot">The explicit output root.</param>
    /// <param name="relativeSourcePath">The captured model identity used by existing output planning.</param>
    /// <param name="cancellationToken">The independent job token, checked before publication.</param>
    /// <returns>The committed PNG path; unsupported textures remain errors for the caller's existing classification.</returns>
    internal static async Task<string> WriteAsync(GrannyTextureExportItem item, string textureRoot,
        string relativeSourcePath, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Kind != GrannyTextureExportKind.Decoded || item.Texture is not { } texture)
        {
            throw new ArgumentException("Only a decoded Granny texture can be written.", nameof(item));
        }

        var output = GrannyExportLayout.TexturePath(
            textureRoot, relativeSourcePath, item.Ordinal, item.SourceName);
        await PngExporter.SaveEncodedAsync(texture.PngBytes, output, overwrite: true, cancellationToken)
            .ConfigureAwait(false);
        return output;
    }
}
