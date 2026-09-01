using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Why one reflected Granny texture can or cannot be exported by the managed app.</summary>
public enum GrannyTextureExportKind
{
    Decoded,
    ProprietaryBink,
    Unsupported,
}

/// <summary>
/// One export slot. Granny 2 retains the reflected one-based source ordinal even when a slot is
/// skipped; a built Granny 1 document uses its compact decoded-texture order.
/// </summary>
public sealed record GrannyTextureExportItem(
    int Ordinal,
    string? SourceName,
    int? Encoding,
    GrannyTextureExportKind Kind,
    ModelTexture? Texture);

/// <summary>Enumerates and writes Granny textures without invoking proprietary runtime callbacks.</summary>
public static class GrannyTextureExporter
{
    /// <summary>Every already-decoded texture in a Granny 1 document, in compact document order.</summary>
    public static IReadOnlyList<GrannyTextureExportItem> FromDocument(ModelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return [.. document.Textures.Select((texture, index) => new GrannyTextureExportItem(
            index + 1,
            texture.Name,
            Encoding: null,
            GrannyTextureExportKind.Decoded,
            texture))];
    }

    /// <summary>
    /// Every reflected Granny 2 texture. Raw and S3TC are decoded; encoding 3 is reported as
    /// proprietary Bink and deliberately left untouched; any other encoding is unsupported.
    /// </summary>
    public static IReadOnlyList<GrannyTextureExportItem> FromGranny2(Gr2TypeTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var sources = tree.RootObject["Textures"].ReadObjects();
        var result = new List<GrannyTextureExportItem>(sources.Count);
        for (var index = 0; index < sources.Count; index++)
        {
            var ordinal = index + 1;
            if (sources[index] is not { } source)
            {
                result.Add(new GrannyTextureExportItem(
                    ordinal, null, null, GrannyTextureExportKind.Unsupported, null));
                continue;
            }

            var sourceName = source["FromFileName"].ReadString();
            var encoding = source["Encoding"].ReadInt32();
            if (encoding == 3)
            {
                result.Add(new GrannyTextureExportItem(
                    ordinal, sourceName, encoding, GrannyTextureExportKind.ProprietaryBink, null));
                continue;
            }

            if (encoding is not (1 or 2))
            {
                result.Add(new GrannyTextureExportItem(
                    ordinal, sourceName, encoding, GrannyTextureExportKind.Unsupported, null));
                continue;
            }

            var texture = Gr2TextureDecoder.Decode(source, $"texture{ordinal}") ??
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
        string relativeSourcePath)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Kind != GrannyTextureExportKind.Decoded || item.Texture is not { } texture)
        {
            throw new ArgumentException("Only a decoded Granny texture can be written.", nameof(item));
        }

        var output = GrannyExportLayout.TexturePath(
            textureRoot, relativeSourcePath, item.Ordinal, item.SourceName);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllBytes(output, texture.PngBytes);
        return output;
    }
}
