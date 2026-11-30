// SPDX-License-Identifier: 0BSD
using System.Text.Json.Nodes;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Copies prepared game textures into one bounded Shared image registry using adapter-supplied occurrence keys.</summary>
internal sealed class ModelAppearanceImages
{
    internal const long MaximumEncodedBytes = 512L * 1024 * 1024;
    internal const int MaximumEntries = 65536;
    internal const int MaximumIdentityCharacters = 16 * 1024 * 1024;
    private readonly List<SceneImage> _images = [];
    private readonly List<(bool HasTransparency, bool HasSoftAlpha)> _alpha = [];
    private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);
    private long _bytes;
    private long _characters;

    /// <summary>Exposes stable immutable image objects while registration remains private to one preparation worker.</summary>
    internal ModelAppearanceImages() => Images = _images.AsReadOnly();

    /// <summary>Gets prepared images in first-use order, independently owned from decoder output.</summary>
    internal IReadOnlyList<SceneImage> Images { get; }

    /// <summary>Finds an already registered exact recipe or occurrence without decoding it again.</summary>
    internal bool TryGet(string key, out int index) => _indices.TryGetValue(key, out index);

    /// <summary>Returns the first registered occurrence's source alpha classification.</summary>
    internal (bool HasTransparency, bool HasSoftAlpha) GetAlpha(int index) => _alpha[index];

    /// <summary>Copies one PNG and retains immutable authored mips after checking byte, entry and identity budgets.</summary>
    /// <param name="key">Adapter-defined identity; names are valid only when the format's established policy uses them.</param>
    /// <param name="texture">Borrowed decoder output which is never retained for future reads.</param>
    /// <param name="token">Cancellation checked before and after bounded image copying.</param>
    /// <returns>The stable first-occurrence image index.</returns>
    /// <exception cref="InvalidDataException">Prepared bytes, mip count or identity exceeds its supported budget.</exception>
    internal int Register(string key, ModelTexture texture, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_indices.TryGetValue(key, out var existing)) return existing;
        var characters = checked((long)key.Length + texture.Name.Length);
        if (_images.Count == MaximumEntries || characters > MaximumIdentityCharacters - _characters)
            throw new InvalidDataException("Prepared image count or identity text exceeds its registration budget.");
        if (texture.PngBytes.Length == 0 || texture.MipLevels.Count > 30)
            throw new InvalidDataException("Prepared images require a base PNG and at most thirty authored lower mips.");
        long bytes = texture.PngBytes.LongLength;
        foreach (var mip in texture.MipLevels)
        {
            token.ThrowIfCancellationRequested();
            if (mip is null) throw new InvalidDataException("Prepared mip levels cannot contain null entries.");
            bytes = checked(bytes + mip.ByteLength);
        }
        if (bytes > MaximumEncodedBytes - _bytes)
            throw new InvalidDataException("Prepared encoded images exceed the 512 MiB retention budget.");
        var image = new SceneImage(texture.Name, texture.PngBytes, SceneJson.Serialize(new JsonObject
        {
            ["aweSourceImage"] = new JsonObject
            {
                ["chunkId"] = texture.SourceChunkId,
                ["width"] = texture.Width,
                ["height"] = texture.Height,
                ["hasTransparency"] = texture.HasTransparency,
                ["hasSoftAlpha"] = texture.HasSoftAlpha
            }
        }), texture.MipLevels);
        token.ThrowIfCancellationRequested();
        var index = _images.Count;
        _images.Add(image);
        _alpha.Add((texture.HasTransparency, texture.HasSoftAlpha));
        _indices.Add(key, index);
        _bytes += bytes;
        _characters += characters;
        return index;
    }
}
