// SPDX-License-Identifier: 0BSD
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Adapts Granny's external-art precedence to retained asset sources, including virtual/archive occurrences.</summary>
/// <remarks>No artist-machine path is opened. Embedded precedence remains in the existing generation-specific builder.</remarks>
internal sealed class GrannyModelSourceTextures(ModelReadContext context, bool allowSiblingFallback, CancellationToken token)
{
    private readonly Dictionary<AssetReference, byte[]> _bytes = [];
    private readonly Dictionary<string, ModelTexture?> _textures = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, ModelSourceItem[]>? _looseByStem;
    private ModelSourceItem? _sibling;
    private bool _siblingResolved;
    private long _retainedBytes;
    private long _decodedBytes;
    internal List<SceneNativeState> NativeStates { get; } = [];
    internal List<SceneDiagnostic> Diagnostics { get; } = [];

    /// <summary>Uses an exact sibling canvas, then loose art, then the explicitly allowed single-texture sibling fallback.</summary>
    internal ModelTexture? Resolve(string name)
    {
        token.ThrowIfCancellationRequested();
        var stem = GrannyTextureLibrary.SourceStem(name);
        if (stem.Length == 0) return null;
        if (_textures.TryGetValue(stem, out var existing)) return existing;
        if (_textures.Count == 4096) throw new NotSupportedException("Granny external texture selection exceeds 4,096 names.");
        var sibling = SiblingContainer();
        var selected = sibling is null ? null : FromContainer(sibling, stem, false);
        if (selected is null)
        {
            var candidates = LooseCandidates(stem);
            foreach (var candidate in candidates)
            {
                token.ThrowIfCancellationRequested();
                try { selected = FromLoose(candidate, stem); }
                catch (Exception error) when (error is not NotSupportedException && LooseImageFile.IsDecodeFailure(error))
                {
                    Diagnose("awt.granny.companion-unreadable", $"Texture companion {candidate.Reference}: {error.Message}");
                }
                if (selected is not null) break;
            }
            if (candidates.Length > 1 && selected is not null)
                Diagnose("awt.granny.companion-precedence", $"Texture '{name}' has {candidates.Length} candidates. The existing direct-png/root/recursive precedence selected one; exact consumed occurrence and hash are retained.");
        }
        if (selected is null && allowSiblingFallback && sibling is not null)
        {
            selected = FromContainer(sibling, stem, true);
            if (selected is not null)
                Diagnose("awt.granny.companion-fallback", $"Texture '{name}' uses the largest canvas in its model's sibling container, under the existing single-texture fallback rule.");
        }
        if (selected is null)
            Diagnose("awt.granny.companion-missing", $"No decodable retained-source art matches '{name}'. Embedded decoding, when supported, remains governed by the model generation.");
        _textures.Add(stem, selected);
        return selected;
    }

    /// <summary>Finds only the model's actual sibling OMT; matching basenames in unrelated folders are not siblings.</summary>
    private ModelSourceItem? SiblingContainer()
    {
        if (_siblingResolved) return _sibling;
        var name = Path.GetFileNameWithoutExtension(context.Item.Reference.Path) + ".omt";
        var matches = context.CompanionResolver(context.Item, name, token).AsTask().GetAwaiter().GetResult();
        if (matches.Count > 256) throw new NotSupportedException("Granny sibling resolution exceeds 256 occurrences.");
        var expected = DirectoryName(context.Item.Reference.Path) + name;
        ModelSourceItem? selected = null;
        foreach (var item in matches)
        {
            token.ThrowIfCancellationRequested();
            if (!context.Item.Source.PathComparer.Equals(item.Reference.Path, expected)) continue;
            if (selected is not null && selected.Reference != item.Reference)
                throw new InvalidDataException($"Sibling texture container '{expected}' is ambiguous across source occurrences.");
            selected = item;
        }
        _sibling = selected;
        _siblingResolved = true;
        return _sibling;
    }

    /// <summary>Looks up one stem in the ordered catalog and validates only that requested name's match budget and occurrences.</summary>
    private ModelSourceItem[] LooseCandidates(string stem)
    {
        _looseByStem ??= IndexLooseAsync().AsTask().GetAwaiter().GetResult();
        token.ThrowIfCancellationRequested();
        if (!_looseByStem.TryGetValue(stem, out var candidates)) return [];
        if (candidates.Length > 256) throw new NotSupportedException("Granny texture selection exceeds 256 matching occurrences.");
        for (var index = 1; index < candidates.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            if (context.Item.Source.PathComparer.Equals(candidates[index - 1].Reference.Path, candidates[index].Reference.Path) &&
                candidates[index - 1].Reference != candidates[index].Reference)
                throw new InvalidDataException($"Texture '{candidates[index].Reference.Path}' is ambiguous across source occurrences.");
        }
        return candidates;
    }

    /// <summary>Bounds and orders catalog metadata once, then indexes stems without opening payloads or admitting unrequested matches.</summary>
    private async ValueTask<Dictionary<string, ModelSourceItem[]>> IndexLooseAsync()
    {
        var items = new List<ModelSourceItem>();
        var folder = DirectoryName(context.Item.Reference.Path);
        await foreach (var entry in context.Item.Source.EnumerateAsync(cancellationToken: token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            var path = entry.Reference.Path;
            if (!LooseImageIndex.Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) continue;
            if (!GrannyLooseImageOrder.Includes(path)) continue;
            if (!context.Item.Source.PathComparer.Equals(DirectoryName(path), folder) &&
                path.Contains("Elements/Interface/Actors/Cutouts/", StringComparison.OrdinalIgnoreCase)) continue;
            if (items.Count == 65536) throw new NotSupportedException("Granny loose-image catalog exceeds 65,536 entries.");
            items.Add(new ModelSourceItem(context.Item.Source, entry));
        }
        var groups = new Dictionary<string, List<ModelSourceItem>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in GrannyLooseImageOrder.Order(items, token))
        {
            token.ThrowIfCancellationRequested();
            var stem = GrannyTextureLibrary.SourceStem(item.Reference.Path);
            if (!groups.TryGetValue(stem, out var group))
            {
                group = [];
                groups.Add(stem, group);
            }
            group.Add(item);
        }
        var index = new Dictionary<string, ModelSourceItem[]>(groups.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (stem, group) in groups)
        {
            token.ThrowIfCancellationRequested();
            index.Add(stem, group.ToArray());
        }
        token.ThrowIfCancellationRequested();
        return index;
    }

    /// <summary>Gets the normalized virtual parent including its separator.</summary>
    private static string DirectoryName(string path) => path.LastIndexOf('/') is var index && index >= 0 ? path[..(index + 1)] : string.Empty;

    /// <summary>Decodes one original loose image through AWE's maintained decoder and PNG writer under explicit pixel admission.</summary>
    private ModelTexture FromLoose(ModelSourceItem item, string stem)
    {
        var bytes = Read(item);
        var (width, height) = DdsFile.IsDds(bytes)
            ? DdsDimensions(bytes, item.Reference.Path)
            : OrdinaryDimensions(bytes);
        ReservePixels(width, height);
        token.ThrowIfCancellationRequested();
        var image = LooseImageFile.Decode(bytes, item.Reference.Path);
        token.ThrowIfCancellationRequested();
        var any = false;
        var soft = false;
        for (var offset = 3; offset < image.Rgba.Length; offset += 4)
        {
            if ((offset & 65535) == 3) token.ThrowIfCancellationRequested();
            any |= image.Rgba[offset] < 255;
            soft |= image.Rgba[offset] is > 0 and < 255;
        }
        var png = ImageWriter.IsPng(bytes) ? bytes : ImageWriter.WritePngToMemory(image.Width, image.Height, image.Rgba);
        token.ThrowIfCancellationRequested();
        return new ModelTexture { Name = stem, PngBytes = png, Width = image.Width, Height = image.Height,
            HasTransparency = any, HasSoftAlpha = soft };
    }

    /// <summary>Reads declared DDS dimensions without entering its pixel decoder.</summary>
    private static (int Width, int Height) DdsDimensions(byte[] bytes, string name)
    {
        var info = DdsFile.ReadInfo(bytes, name);
        return (info.Width, info.Height);
    }

    /// <summary>Reads declared ordinary-image dimensions without entering its pixel decoder.</summary>
    private static (int Width, int Height) OrdinaryDimensions(byte[] bytes)
    {
        var info = SixLabors.ImageSharp.Image.Identify(bytes);
        return (info.Width, info.Height);
    }

    /// <summary>Retains the existing exact-canvas and optional largest-canvas interpretation on a borrowed source occurrence.</summary>
    private ModelTexture? FromContainer(ModelSourceItem item, string stem, bool fallback)
    {
        var bytes = Read(item);
        using var input = new MemoryStream(bytes, writable: false);
        var canvases = CanvasCatalog.ReadLive(item.Reference.Path, input, token);
        var matches = canvases.Where(canvas => canvas.Name.Equals(stem, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length > 1) throw new InvalidDataException($"Texture canvas '{stem}' is ambiguous in {item.Reference}.");
        var selected = matches.FirstOrDefault() ?? (fallback ? canvases.OrderByDescending(canvas => canvas.Length).FirstOrDefault() : null);
        if (selected is null) return null;
        if (selected.Info is { } info) ReservePixels(info.Width, info.Height);
        else throw new InvalidDataException($"Texture canvas '{selected.Name}' has no valid dimensions.");
        using var payload = new MemoryStream(bytes, selected.Offset, selected.Length, writable: false);
        var encoded = OmtTextureSource.Encode(payload, selected.Name, token);
        token.ThrowIfCancellationRequested();
        return CanvasTexture.From(encoded, selected.Name, selected.ChunkId);
    }

    /// <summary>Admits aggregate decoded RGBA before allocation; prepared source and PNG allocations remain separately bounded.</summary>
    private void ReservePixels(int width, int height)
    {
        var remaining = 512L * 1024 * 1024 - _decodedBytes;
        if (width <= 0 || height <= 0 || width > remaining / 4 / height)
            throw new NotSupportedException("Granny external images exceed the aggregate 512 MiB decoded-pixel budget.");
        _decodedBytes += 4L * width * height;
    }

    /// <summary>Opens a companion once, retaining its original bytes, digest and complete source occurrence.</summary>
    private byte[] Read(ModelSourceItem item)
    {
        token.ThrowIfCancellationRequested();
        if (_bytes.TryGetValue(item.Reference, out var bytes)) return bytes;
        using var input = item.OpenReadAsync(token).AsTask().GetAwaiter().GetResult();
        bytes = AseModelSourceReader.ReadBytes(input, checked(AseModelReadCache.MaximumCompanionBytes - (int)_retainedBytes), token);
        _retainedBytes += bytes.Length;
        _bytes.Add(item.Reference, bytes);
        NativeStates.Add(new SceneNativeState(new(SceneElementKind.Document), "awt.granny.companion", 1,
            new JsonObject { ["path"] = item.Reference.Path, ["sourceId"] = item.Reference.SourceId,
                ["occurrence"] = item.Reference.OccurrenceId, ["length"] = bytes.Length,
                ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(bytes)),
                ["retention"] = "Original consumed companion identity and digest; image interpretation uses the existing Granny appearance rules." }.ToJsonString(),
            new SceneSourceLocation(item.Reference.ToString(), assetReference: item.Reference)));
        return bytes;
    }

    /// <summary>Bounds unresolved companion and precedence reporting rather than silently dropping findings.</summary>
    private void Diagnose(string code, string message)
    {
        if (Diagnostics.Count == 2048) throw new NotSupportedException("Granny companion diagnostics exceed 2,048 rows.");
        Diagnostics.Add(new SceneDiagnostic(code, DocumentText.Raw(message)));
    }
}
