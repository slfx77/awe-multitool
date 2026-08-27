using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>
/// Resolves the texture a Granny model names — a <c>.bmp</c> path in its string pool — to a decoded
/// <see cref="ModelTexture"/>.
/// </summary>
/// <remarks>
/// The model's own internal texture is RAD Bink-compressed and cannot be decoded here, but the game
/// ships the source art beside it: Employee of the Month a sibling <c>&lt;model&gt;.omt</c> container,
/// Jimmy vs Negatron a loose image under <c>png/</c>. Both are read through the same texture-source
/// seam every other mesh path uses.
/// </remarks>
public sealed class GrannyTextureLibrary
{
    private readonly Lazy<Dictionary<string, string>> _loose;

    public GrannyTextureLibrary(string installRoot)
    {
        ArgumentNullException.ThrowIfNull(installRoot);
        _loose = new Lazy<Dictionary<string, string>>(() =>
            Directory.Exists(installRoot) ? LooseImageIndex.ByStem(installRoot) : []);
    }

    /// <summary>The texture a model names, resolved to art on disc, or null when it is not found.</summary>
    public ModelTexture? Resolve(string modelPath, string textureName)
    {
        ArgumentNullException.ThrowIfNull(modelPath);
        ArgumentNullException.ThrowIfNull(textureName);

        var stem = Path.GetFileNameWithoutExtension(textureName);
        if (stem.Length == 0)
        {
            return null;
        }

        // The sibling container is the model's own texture, so its single canvas is taken even when
        // its name does not match the stem the mesh recorded.
        var sibling = SiblingOmt(modelPath);
        if (sibling is not null && FromContainer(sibling, stem, allowFallback: true) is { } fromSibling)
        {
            return fromSibling;
        }

        if (_loose.Value.TryGetValue(stem, out var loosePath))
        {
            try
            {
                return CanvasTexture.From(LooseImageFile.Encode(loosePath), stem);
            }
            catch (Exception ex) when (LooseImageFile.IsDecodeFailure(ex))
            {
                return null;
            }
        }

        return null;
    }

    private static string? SiblingOmt(string modelPath)
    {
        var directory = Path.GetDirectoryName(modelPath);
        if (directory is null || !Directory.Exists(directory))
        {
            return null;
        }

        var wanted = Path.GetFileNameWithoutExtension(modelPath) + ".omt";
        return Directory.EnumerateFiles(directory)
            .FirstOrDefault(file => string.Equals(
                Path.GetFileName(file), wanted, StringComparison.OrdinalIgnoreCase));
    }

    private static ModelTexture? FromContainer(string omtPath, string stem, bool allowFallback)
    {
        byte[] data;
        try
        {
            data = File.ReadAllBytes(omtPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        IReadOnlyList<CanvasRef> canvases;
        try
        {
            canvases = CanvasCatalog.ReadLive(omtPath, data);
        }
        catch (InvalidDataException)
        {
            return null;
        }

        if (canvases.Count == 0)
        {
            return null;
        }

        var pick = canvases.FirstOrDefault(canvas =>
            string.Equals(canvas.Name, stem, StringComparison.OrdinalIgnoreCase));
        if (pick is null && allowFallback)
        {
            // The sibling container is the model's own art, so its largest canvas is the texture.
            pick = canvases.OrderByDescending(canvas => canvas.Length).First();
        }

        if (pick is null)
        {
            return null;
        }

        try
        {
            return CanvasTexture.From(
                OmtTextureSource.Encode(data.AsSpan(pick.Offset, pick.Length), pick.Name),
                pick.Name,
                pick.ChunkId);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
        {
            return null;
        }
    }
}
