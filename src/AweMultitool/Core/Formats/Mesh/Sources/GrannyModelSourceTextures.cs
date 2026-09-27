// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Media;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Adapts Granny's external-art precedence to retained asset sources, including virtual/archive occurrences.</summary>
/// <remarks>No artist-machine path is opened. Embedded precedence remains in the existing generation-specific builder.</remarks>
internal sealed class GrannyModelSourceTextures(ModelReadContext context, bool allowSiblingFallback, CancellationToken token) : IDisposable
{
    /// <summary>The aggregate owned encoded-image limit, separate from the original companion read cache.</summary>
    internal const int MaximumInspectedImageBytes = AseModelReadCache.MaximumCompanionBytes;
    /// <summary>The maximum distinct external image occurrences retained by one model inspection.</summary>
    internal const int MaximumInspectedImages = 4096;
    private readonly Dictionary<AssetReference, byte[]> _bytes = [];
    private readonly Dictionary<string, IReadOnlyList<SceneImage>> _inspections = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(AssetReference Reference, int CanvasOrdinal), SceneImage> _inspectedImages = [];
    private IReadOnlyList<CanvasRef>? _siblingCanvases;
    private GrannySiblingTextureSource? _siblingSource;
    private bool _disposed;
    private long _inspectedImageBytes;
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
        ObjectDisposedException.ThrowIf(_disposed, this);
        try { return ResolveCore(name); }
        catch (Exception failure)
        {
            DisposeAfterFailure(failure);
            throw;
        }
    }

    /// <summary>Resolves appearance while its outer scope retires any retained sibling on failure.</summary>
    private ModelTexture? ResolveCore(string name)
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

    /// <summary>Retains every permitted encoded candidate in resolution order without selecting a decoder winner.</summary>
    /// <param name="name">The source texture reference; only the existing normalized basename policy is used.</param>
    /// <returns>Owned images ordered as exact sibling canvas, loose occurrences, then permitted largest sibling canvas.</returns>
    /// <remarks>Malformed image headers remain encoded candidates with unknown metadata and an explicit diagnostic.
    /// Alpha interpretation and decoder success remain unresolved. Returned images own their bytes;
    /// the resolver keeps its sibling stream until this scope retires.</remarks>
    /// <exception cref="NotSupportedException">A name, catalog, candidate, or encoded-byte budget is exceeded.</exception>
    /// <exception cref="InvalidDataException">A matching source path or canvas name is ambiguous.</exception>
    /// <exception cref="OperationCanceledException">The read's cancellation token was canceled.</exception>
    internal IReadOnlyList<SceneImage> Inspect(string name)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try { return InspectCore(name); }
        catch (Exception failure)
        {
            DisposeAfterFailure(failure);
            throw;
        }
    }

    /// <summary>Collects encoded candidates while its outer scope owns sibling retirement on failure.</summary>
    private IReadOnlyList<SceneImage> InspectCore(string name)
    {
        token.ThrowIfCancellationRequested();
        var stem = GrannyTextureLibrary.SourceStem(name);
        if (_inspections.TryGetValue(stem, out var existing)) return existing;
        if (_inspections.Count == 4096) throw new NotSupportedException("Granny external texture inspection exceeds 4,096 names.");
        var result = new List<SceneImage>();
        if (stem.Length != 0)
        {
            var sibling = SiblingContainer();
            var exact = -1;
            var largest = -1;
            if (sibling is not null)
            {
                _siblingCanvases ??= ReadSiblingCanvases(sibling);
                if (_siblingCanvases.Count > 65536)
                    throw new NotSupportedException("Granny sibling canvas catalog exceeds 65,536 entries.");
                for (var ordinal = 0; ordinal < _siblingCanvases.Count; ordinal++)
                {
                    token.ThrowIfCancellationRequested();
                    var canvas = _siblingCanvases[ordinal];
                    if (canvas.Name.Equals(stem, StringComparison.OrdinalIgnoreCase))
                    {
                        if (exact >= 0) throw new InvalidDataException($"Texture canvas '{stem}' is ambiguous in {sibling.Reference}.");
                        exact = ordinal;
                    }
                    if (largest < 0 || canvas.Length > _siblingCanvases[largest].Length) largest = ordinal;
                }
                if (exact >= 0) result.Add(InspectCanvas(sibling, exact));
            }
            foreach (var candidate in LooseCandidates(stem))
            {
                token.ThrowIfCancellationRequested();
                var image = InspectLoose(candidate);
                if (!result.Contains(image)) result.Add(image);
            }
            if (allowSiblingFallback && sibling is not null && largest >= 0 && exact < 0)
                result.Add(InspectCanvas(sibling, largest));
        }
        if (result.Count == 0)
            Diagnose("awt.granny.companion-missing", $"No retained-source art candidate matches '{name}'. No decoder success or alpha interpretation has been inferred.");
        token.ThrowIfCancellationRequested();
        var retained = result.AsReadOnly();
        _inspections.Add(stem, retained);
        return retained;
    }

    /// <summary>Indexes the retained sibling once through the existing metadata-only canvas catalog.</summary>
    private IReadOnlyList<CanvasRef> ReadSiblingCanvases(ModelSourceItem item)
    {
        var source = SiblingSource(item);
        var canvases = CanvasCatalog.ReadLive(item.Reference.Path, source.Rewind(), token);
        token.ThrowIfCancellationRequested();
        return canvases;
    }

    /// <summary>Retains one exact source stream and records the unchanged complete-companion digest once.</summary>
    /// <remarks>The compatibility digest reads the entire sibling once with bounded working memory;
    /// subsequent cataloging and decoding use ranges. Only unknown-length forward-only inputs need
    /// the existing bounded whole-input fallback, whose bytes still consume the companion cache budget.</remarks>
    private GrannySiblingTextureSource SiblingSource(ModelSourceItem item)
    {
        if (_siblingSource is not null) return _siblingSource;
        var source = GrannySiblingTextureSource.Open(item,
            checked(AseModelReadCache.MaximumCompanionBytes - (int)_retainedBytes), token);
        _siblingSource = source;
        _retainedBytes += source.RetainedBytes;
        NativeStates.Add(new SceneNativeState(new(SceneElementKind.Document), "awt.granny.companion", 1,
            new JsonObject { ["path"] = item.Reference.Path, ["sourceId"] = item.Reference.SourceId,
                ["occurrence"] = item.Reference.OccurrenceId, ["length"] = source.Length,
                ["sha256"] = source.Sha256,
                ["retention"] = "Original consumed companion identity and digest; image interpretation uses the existing Granny appearance rules." }.ToJsonString(),
            new SceneSourceLocation(item.Reference.ToString(), assetReference: item.Reference)));
        return source;
    }

    /// <summary>Owns one loose occurrence without converting its bytes or asserting decoded opacity.</summary>
    private SceneImage InspectLoose(ModelSourceItem item)
    {
        token.ThrowIfCancellationRequested();
        var key = (item.Reference, -1);
        if (_inspectedImages.TryGetValue(key, out var existing)) return existing;
        RequireImageSlot();
        if (item.Length is { } length) RequireImageBytes(length);
        var bytes = Read(item);
        RequireImageBytes(bytes.Length);
        var metadata = GrannyEncodedImageMetadata.Loose(bytes, item.Reference.Path);
        return RetainImage(key, Path.GetFileName(item.Reference.Path), metadata, bytes,
            new SceneSourceLocation(item.Reference.ToString(), byteOffset: 0, byteLength: bytes.Length,
                assetReference: item.Reference), new JsonObject
            {
                ["candidateKind"] = "loose", ["sourceExtension"] = Path.GetExtension(item.Reference.Path)
            });
    }

    /// <summary>Owns an exact full canvas payload, retaining its ordinal even when labels or byte ranges repeat.</summary>
    private SceneImage InspectCanvas(ModelSourceItem item, int ordinal)
    {
        token.ThrowIfCancellationRequested();
        var key = (item.Reference, ordinal);
        if (_inspectedImages.TryGetValue(key, out var existing)) return existing;
        RequireImageSlot();
        var canvas = _siblingCanvases![ordinal];
        RequireImageBytes(canvas.Length);
        var reader = new BorrowedBinaryReader(SiblingSource(item).Rewind(), token).Slice(canvas.Offset, canvas.Length);
        var payload = new byte[canvas.Length];
        for (var offset = 0; offset < payload.Length;)
        {
            token.ThrowIfCancellationRequested();
            var count = Math.Min(65536, payload.Length - offset);
            reader.Read(offset, payload.AsSpan(offset, count));
            offset += count;
        }
        token.ThrowIfCancellationRequested();
        var metadata = GrannyEncodedImageMetadata.Canvas(payload, canvas.Info);
        return RetainImage(key, canvas.Name, metadata, payload,
            new SceneSourceLocation(item.Reference.ToString(),
                string.Create(CultureInfo.InvariantCulture, $"canvas:{ordinal}"), canvas.Offset, canvas.Length, item.Reference),
            new JsonObject { ["candidateKind"] = "sibling-canvas", ["canvasOrdinal"] = ordinal,
                ["chunkId"] = canvas.ChunkId, ["canvasOffset"] = canvas.Offset, ["canvasLength"] = canvas.Length });
    }

    /// <summary>Copies a pre-admitted encoded candidate once and publishes its immutable source identity and header diagnostics.</summary>
    private SceneImage RetainImage((AssetReference Reference, int CanvasOrdinal) key, string name,
        GrannyEncodedImageMetadata metadata, ReadOnlySpan<byte> bytes, SceneSourceLocation location, JsonObject extras)
    {
        token.ThrowIfCancellationRequested();
        extras["selection"] = "candidate; decoder success and material alpha interpretation unresolved";
        extras["headerIssue"] = metadata.Issue;
        if (metadata.Issue is not null)
            Diagnose("awt.granny.companion-header", $"Texture candidate {location.SourceIdentity} ({location.ElementIdentity ?? "loose"}): {metadata.Issue}");
        var original = new SceneImagePayload(metadata.Container, bytes, MaximumInspectedImageBytes);
        token.ThrowIfCancellationRequested();
        var image = new SceneImage(name, new SceneImageSource(metadata.Container, metadata.Descriptor, original, location,
            origin: SceneImageOrigin.PlatformCompanion), extras.ToJsonString());
        _inspectedImageBytes += bytes.Length;
        _inspectedImages.Add(key, image);
        return image;
    }

    /// <summary>Rejects another distinct candidate before opening or copying its payload.</summary>
    private void RequireImageSlot()
    {
        if (_inspectedImages.Count == MaximumInspectedImages)
            throw new NotSupportedException("Granny external inspection exceeds 4,096 encoded image occurrences.");
    }

    /// <summary>Rejects the next immutable payload copy before allocating it, separately from the companion input cache.</summary>
    private void RequireImageBytes(long length)
    {
        if (length < 0 || length > MaximumInspectedImageBytes - _inspectedImageBytes)
            throw new NotSupportedException("Granny external inspection exceeds the aggregate 128 MiB copied-image budget.");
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

    /// <summary>Retains loose-image interpretation while sharing cancellable PNG encoding and alpha analysis under explicit pixel admission.</summary>
    private ModelTexture FromLoose(ModelSourceItem item, string stem)
    {
        var bytes = Read(item);
        var (width, height) = DdsFile.IsDds(bytes)
            ? DdsDimensions(bytes, item.Reference.Path)
            : OrdinaryDimensions(bytes, token);
        ReservePixels(width, height);
        token.ThrowIfCancellationRequested();
        var image = LooseImageFile.Decode(bytes, item.Reference.Path, token);
        token.ThrowIfCancellationRequested();
        var alpha = ImageAlphaAnalyzer.Analyze(image.Rgba, token);
        var png = ImageWriter.IsPng(bytes) ? bytes :
            PngExporter.Encode(new DecodedImage(image.Width, image.Height, image.Rgba), token);
        token.ThrowIfCancellationRequested();
        return new ModelTexture { Name = stem, PngBytes = png, Width = image.Width, Height = image.Height,
            HasTransparency = alpha.HasTransparency, HasSoftAlpha = alpha.HasSoftAlpha };
    }

    /// <summary>Reads declared DDS dimensions without entering its pixel decoder.</summary>
    private static (int Width, int Height) DdsDimensions(byte[] bytes, string name)
    {
        var info = DdsFile.ReadInfo(bytes, name);
        return (info.Width, info.Height);
    }

    /// <summary>Reads declared ordinary-image dimensions with source cancellation before pixel admission.</summary>
    private static (int Width, int Height) OrdinaryDimensions(byte[] bytes, CancellationToken cancellationToken)
    {
        using var input = new MemoryStream(bytes, writable: false);
        var info = SixLabors.ImageSharp.Image.IdentifyAsync(input, cancellationToken).GetAwaiter().GetResult();
        return (info.Width, info.Height);
    }

    /// <summary>Retains the existing exact-canvas and optional largest-canvas interpretation on a borrowed source occurrence.</summary>
    private ModelTexture? FromContainer(ModelSourceItem item, string stem, bool fallback)
    {
        _siblingCanvases ??= ReadSiblingCanvases(item);
        CanvasRef? exact = null;
        CanvasRef? largest = null;
        foreach (var canvas in _siblingCanvases)
        {
            token.ThrowIfCancellationRequested();
            if (canvas.Name.Equals(stem, StringComparison.OrdinalIgnoreCase))
            {
                if (exact is not null) throw new InvalidDataException($"Texture canvas '{stem}' is ambiguous in {item.Reference}.");
                exact = canvas;
            }
            if (largest is null || canvas.Length > largest.Length) largest = canvas;
        }
        var selected = exact ?? (fallback ? largest : null);
        if (selected is null) return null;
        if (selected.Length > AseModelReadCache.MaximumCompanionBytes)
            throw new NotSupportedException("Granny external canvas exceeds the 128 MiB encoded-leaf budget.");
        if (selected.Info is { } info) ReservePixels(info.Width, info.Height);
        else throw new InvalidDataException($"Texture canvas '{selected.Name}' has no valid dimensions.");
        var payload = new BorrowedBinaryReader(SiblingSource(item).Rewind(), token).Slice(selected.Offset, selected.Length);
        var encoded = OmtTextureSource.Encode(payload, selected.Name);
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

    /// <summary>Retires the sibling stream and any prepared file after synchronous companion work ends.</summary>
    /// <remarks>Owned output, native provenance and diagnostics remain available after retirement.</remarks>
    public void Dispose()
    {
        _disposed = true;
        _siblingSource?.Dispose();
    }

    /// <summary>Retires owned input on failed admission, hashing, decoding or cancellation without hiding cleanup failures.</summary>
    private void DisposeAfterFailure(Exception failure)
    {
        try { Dispose(); }
        catch (Exception cleanupFailure) { throw new AggregateException(failure, cleanupFailure); }
    }

    /// <summary>Bounds unresolved companion and precedence reporting rather than silently dropping findings.</summary>
    private void Diagnose(string code, string message)
    {
        if (Diagnostics.Count == 2048) throw new NotSupportedException("Granny companion diagnostics exceed 2,048 rows.");
        Diagnostics.Add(new SceneDiagnostic(code, DocumentText.Raw(message)));
    }
}
