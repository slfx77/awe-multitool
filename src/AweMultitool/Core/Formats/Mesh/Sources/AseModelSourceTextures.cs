using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Canvas;
using AweMultitool.Core.Formats.Images;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.IO;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Media.Images;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Applies existing ASE texture precedence to bounded metadata and exact occurrences in a borrowed asset source.</summary>
/// <remarks>One instance serves one synchronous appearance preparation. Artist paths supply a leaf stem only.
/// Seekable containers are read through bounded metadata and selected-canvas views, without copying their bodies.
/// Loose images use bounded temporary snapshots so decoding and complete-input provenance refer to identical bytes.</remarks>
internal sealed class AseModelSourceTextures(ModelSourceItem owner, CancellationToken token) : IAseTextureLibrary
{
    private readonly Dictionary<string, ModelTexture?> _looseTextures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(AssetReference Reference, long Offset, long Length), ModelTexture> _canvasTextures = [];
    private IReadOnlyList<ModelSourceItem>? _catalog;
    private Dictionary<string, List<ModelSourceItem>>? _loose;
    private List<AseSourceContainer>? _containers;
    private string _root = string.Empty;
    private long _encodedBytes;
    private long _decodedBytes;

    /// <summary>Per-companion findings retained in the prepared document rather than hidden by an untextured fallback.</summary>
    internal List<SceneDiagnostic> Diagnostics { get; } = [];
    /// <summary>Exact consumed occurrence identities, with byte hashes for complete loose-image reads.</summary>
    internal List<SceneNativeState> NativeStates { get; } = [];

    /// <inheritdoc />
    public ModelTexture? Resolve(string? bitmapReference, CancellationToken cancellationToken = default)
    {
        token.ThrowIfCancellationRequested();
        cancellationToken.ThrowIfCancellationRequested();
        var stem = Stem(bitmapReference);
        var result = stem is null ? null : LoadLoose(stem);
        cancellationToken.ThrowIfCancellationRequested();
        token.ThrowIfCancellationRequested();
        return result;
    }

    /// <inheritdoc />
    public ModelTexture? ResolveForMesh(string aseFileNameOrPath, string? materialBitmap,
        string? surfaceFileNameOrPath = null, CancellationToken cancellationToken = default)
    {
        token.ThrowIfCancellationRequested();
        cancellationToken.ThrowIfCancellationRequested();
        var named = AseClassTable.Default.TextureFor(aseFileNameOrPath) ??
            (surfaceFileNameOrPath is null ? null : AseClassTable.Default.TextureFor(surfaceFileNameOrPath));
        ModelTexture? result;
        if (named is not null) result = LoadLoose(Stem(named)!);
        else
        {
            var bitmap = Stem(materialBitmap);
            result = bitmap is null ? null : LoadLoose(bitmap) ?? LoadAnchored(Stem(aseFileNameOrPath)!, bitmap);
        }
        cancellationToken.ThrowIfCancellationRequested();
        token.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Loads only the first ordered loose candidate; a failed class binding cannot fall through to unrelated bitmap artwork.</summary>
    /// <param name="stem">The existing case-insensitive image stem.</param><returns>The prepared image or explicit missing fallback.</returns>
    private ModelTexture? LoadLoose(string stem)
    {
        if (_looseTextures.TryGetValue(stem, out var cached)) return cached;
        if (_looseTextures.Count == 4096) throw new NotSupportedException("ASE preview exceeds 4,096 requested texture names.");
        EnsureCatalog();
        _loose ??= IndexLoose();
        ModelTexture? result = null;
        if (_loose.TryGetValue(stem, out var candidates))
        {
            var selected = candidates[0];
            RequireUnambiguous(candidates, selected);
            try
            {
                var remaining = checked(AseModelReadCache.MaximumCompanionBytes - (int)_encodedBytes);
                if (selected.Length > remaining)
                    throw new NotSupportedException("ASE prepared textures exceed the aggregate 128 MiB encoded-input budget.");
                using var input = selected.OpenReadAsync(token).AsTask().GetAwaiter().GetResult();
                using var snapshot = SeekableInputSnapshot.Create(input, remaining, token);
                _encodedBytes += snapshot.Length;
                ReserveLoosePixels(snapshot.Stream, selected.Reference.Path);
                snapshot.Stream.Position = 0;
                result = CanvasTexture.From(LooseImageFile.EncodeStream(snapshot.Stream, selected.Reference.Path, token), stem);
                Remember(selected, null, snapshot.Length, snapshot.Sha256);
            }
            catch (Exception failure) when (failure is not NotSupportedException && LooseImageFile.IsDecodeFailure(failure))
            {
                Diagnose("awt.ase.companion-unreadable", $"Texture companion {selected.Reference}: {failure.Message}");
            }
        }
        if (result is null) Diagnose("awt.ase.companion-missing", $"No decodable retained-source loose image matches '{stem}'.");
        _looseTextures.Add(stem, result);
        return result;
    }

    /// <summary>Indexes admitted loose-image metadata in the same direct-png, root and recursive order as the disk library.</summary>
    /// <returns>Ordered candidates without opening their payloads.</returns>
    private Dictionary<string, List<ModelSourceItem>> IndexLoose()
    {
        var items = new List<ModelSourceItem>();
        foreach (var item in _catalog!)
        {
            token.ThrowIfCancellationRequested();
            var path = item.Reference.Path;
            if (!IsWithinRoot(path) || !LooseImageIndex.Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) ||
                !GrannyLooseImageOrder.Includes(path[_root.Length..])) continue;
            items.Add(item);
        }
        var result = new Dictionary<string, List<ModelSourceItem>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in GrannyLooseImageOrder.Order(items, token, _root))
        {
            token.ThrowIfCancellationRequested();
            var stem = Stem(item.Reference.Path)!;
            if (!result.TryGetValue(stem, out var group)) { group = []; result.Add(stem, group); }
            group.Add(item);
        }
        return result;
    }

    /// <summary>Decodes the bitmap only from an ordered container that also owns the original mesh's named shape.</summary>
    /// <param name="shape">The original mesh stem.</param><param name="bitmap">The unclaimed material bitmap stem.</param>
    /// <returns>The first anchored texture or null; an ambiguous selected occurrence is rejected.</returns>
    private ModelTexture? LoadAnchored(string shape, string bitmap)
    {
        EnsureCatalog();
        _containers ??= IndexContainers();
        foreach (var container in _containers)
        {
            token.ThrowIfCancellationRequested();
            var shapes = container.Entries.Where(entry => entry.Directory == OmtFile.ShapeType &&
                entry.Name.Equals(shape, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (shapes.Length == 0) continue;
            var canvases = container.Entries.Where(entry => entry.Directory == OmtFile.CanvasType &&
                entry.Name.Equals(bitmap, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (canvases.Length == 0) continue;
            RequireUnambiguous(_catalog!, container.Item);
            if (shapes.Length > 1 || canvases.Length > 1)
                throw new InvalidDataException($"ASE shape-anchored texture '{bitmap}' is ambiguous in {container.Item.Reference}.");
            var canvas = canvases[0];
            var key = (container.Item.Reference, canvas.Offset, canvas.Size);
            if (_canvasTextures.TryGetValue(key, out var cached)) return cached;
            if (_canvasTextures.Count == 4096) throw new NotSupportedException("ASE preview exceeds 4,096 selected canvas occurrences.");
            try
            {
                using var input = AseSourceTextureInput.Open(container.Item, token);
                var payload = new BorrowedBinaryReader(input.Stream, token).Slice(canvas.Offset, canvas.Size);
                if (!OmCvDecoder.TryReadInfo(payload, out var info))
                    throw new InvalidDataException("The selected ASE companion canvas has no valid image header.");
                ReservePixels(info.Width, info.Height);
                var texture = CanvasTexture.From(OmtTextureSource.Encode(payload, canvas.Name), canvas.Name, canvas.Id);
                token.ThrowIfCancellationRequested();
                _canvasTextures.Add(key, texture);
                Remember(container.Item, canvas.Offset, canvas.Size, null);
                return texture;
            }
            catch (Exception failure) when (failure is not NotSupportedException && LooseImageFile.IsDecodeFailure(failure))
            {
                Diagnose("awt.ase.companion-unreadable", $"Anchored texture {container.Item.Reference}/{canvas.Name}: {failure.Message}");
                // The disk library does not substitute artwork from a later container after its selected home failed.
                return null;
            }
        }
        return null;
    }

    /// <summary>Reads only shape/canvas names and ranges, retaining no container handles or payload arrays between calls.</summary>
    /// <returns>Bounded metadata in the disk library's case-insensitive container order.</returns>
    private List<AseSourceContainer> IndexContainers()
    {
        var result = new List<AseSourceContainer>();
        var count = 0;
        var names = 0L;
        var entries = 0;
        foreach (var item in _catalog!.Where(item => IsWithinRoot(item.Reference.Path) &&
                     Path.GetExtension(item.Reference.Path).Equals(".omt", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(item => item.Reference.Path, StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            if (++count > 256) throw new NotSupportedException("ASE texture lookup exceeds 256 source containers.");
            IReadOnlyList<ArchiveEntry> directory;
            try
            {
                using var input = AseSourceTextureInput.Open(item, token);
                directory = OmtFile.ReadOriginalNames(input.Stream, token).Entries;
            }
            catch (Exception failure) when (failure is IOException or InvalidDataException)
            {
                Diagnose("awt.ase.container-unreadable", $"Texture container {item.Reference}: {failure.Message}");
                continue;
            }
            var selected = new List<ArchiveEntry>();
            foreach (var entry in directory)
            {
                token.ThrowIfCancellationRequested();
                if (++entries > 65536 || (names += entry.Name.Length) > 16 * 1024 * 1024)
                    throw new NotSupportedException("ASE container metadata exceeds its entry or name budget.");
                if (entry.Directory is OmtFile.ShapeType or OmtFile.CanvasType) selected.Add(entry);
            }
            result.Add(new AseSourceContainer(item, selected));
        }
        return result;
    }

    /// <summary>Builds a bounded metadata-only catalog and anchors resolution inside the original model's installed subtree.</summary>
    private void EnsureCatalog()
    {
        if (_catalog is not null) return;
        _catalog = ReadCatalogAsync().AsTask().GetAwaiter().GetResult();
        var directory = Parent(owner.Reference.Path);
        _root = Parent(directory.TrimEnd('/'));
        var ancestor = directory;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var png = ancestor + "png/";
            if (_catalog.Any(item => PrefixEquals(item.Reference.Path, png))) { _root = ancestor; break; }
            if (ancestor.Length == 0) break;
            ancestor = Parent(ancestor.TrimEnd('/'));
        }
    }

    /// <summary>Enumerates names and immutable occurrence references without opening any source payload.</summary>
    /// <returns>Only candidate loose images and containers, under an explicit aggregate source-catalog bound.</returns>
    private async ValueTask<IReadOnlyList<ModelSourceItem>> ReadCatalogAsync()
    {
        var result = new List<ModelSourceItem>();
        var count = 0;
        long characters = 0;
        await foreach (var entry in owner.Source.EnumerateAsync(cancellationToken: token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            if (++count > 65536 || (characters += entry.Reference.Path.Length) > 16 * 1024 * 1024)
                throw new NotSupportedException("ASE source texture catalog exceeds its entry or path budget.");
            var extension = Path.GetExtension(entry.Reference.Path);
            if (extension.Equals(".omt", StringComparison.OrdinalIgnoreCase) ||
                LooseImageIndex.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
                result.Add(new ModelSourceItem(owner.Source, entry));
        }
        return result;
    }

    /// <summary>Rejects multiple exact path occurrences before selecting or opening an ambiguous payload.</summary>
    /// <param name="candidates">Admitted source occurrences.</param><param name="selected">The preferred pathname.</param>
    private void RequireUnambiguous(IEnumerable<ModelSourceItem> candidates, ModelSourceItem selected)
    {
        foreach (var reference in candidates.Select(candidate => candidate.Reference))
        {
            token.ThrowIfCancellationRequested();
            if (StringComparer.OrdinalIgnoreCase.Equals(reference.Path, selected.Reference.Path) &&
                reference != selected.Reference)
                throw new InvalidDataException($"ASE texture companion '{selected.Reference.Path}' is ambiguous across source occurrences.");
        }
    }

    /// <summary>Admits all frames consumed by the unchanged image encoder before any pixel buffers are allocated.</summary>
    /// <param name="input">The caller-owned stable seekable snapshot at its first byte.</param><param name="name">Diagnostic source path.</param>
    private void ReserveLoosePixels(Stream input, string name)
    {
        Span<byte> header = stackalloc byte[148];
        token.ThrowIfCancellationRequested();
        var read = input.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        token.ThrowIfCancellationRequested();
        input.Position = 0;
        if (DdsFile.IsDds(header[..read]))
        {
            var info = DdsFile.ReadInfo(header[..read], name);
            ReservePixels(info.Width, info.Height);
            return;
        }
        var remaining = 512L * 1024 * 1024 - _decodedBytes;
        if (remaining <= 0)
            throw new NotSupportedException("ASE prepared textures exceed the aggregate 512 MiB decoded-pixel budget.");
        var frames = ImageFrameDecoder.InspectFrames(input,
            new ImageFramePolicy(Array.MaxLength / 4, int.MaxValue, 4096, remaining), token);
        if (!frames.IsComplete || frames.FrameCount == 0)
            throw new NotSupportedException($"ASE texture preparation requires a complete bounded frame layout: {frames.Diagnostic}");
        // Shared census admits the complete frame set plus two full canvases for decoder scratch and returned pixels.
        // This is decoded pixel storage, not a claim that codec metadata or encoded PNG buffers use no additional memory.
        _decodedBytes = checked(_decodedBytes + ((long)frames.FrameCount + 2) * frames.Width * frames.Height * 4);
    }

    /// <summary>Charges aggregate full-resolution RGBA allocation independently of encoded input and prepared PNG budgets.</summary>
    /// <param name="width">Positive declared width.</param><param name="height">Positive declared height.</param>
    private void ReservePixels(int width, int height)
    {
        var remaining = 512L * 1024 * 1024 - _decodedBytes;
        if (width <= 0 || height <= 0 || width > remaining / 4 / height)
            throw new NotSupportedException("ASE prepared textures exceed the aggregate 512 MiB decoded-pixel budget.");
        _decodedBytes += 4L * width * height;
    }

    /// <summary>Records the actual occurrence and range consumed, without claiming a digest for unread container regions.</summary>
    /// <param name="item">Exact selected occurrence.</param><param name="offset">Canvas byte offset, or null for a whole loose image.</param>
    /// <param name="length">Consumed payload extent.</param><param name="sha256">Whole loose-image digest when all bytes were read.</param>
    private void Remember(ModelSourceItem item, long? offset, long length, string? sha256) =>
        NativeStates.Add(new SceneNativeState(new(SceneElementKind.Document), "awt.ase.preview-texture", 1,
            new JsonObject
            {
                ["path"] = item.Reference.Path,
                ["sourceId"] = item.Reference.SourceId,
                ["occurrence"] = item.Reference.OccurrenceId,
                ["offset"] = offset,
                ["length"] = length,
                ["sha256"] = sha256
            }.ToJsonString(), new SceneSourceLocation(item.Reference.ToString(),
                byteOffset: offset ?? 0, byteLength: length, assetReference: item.Reference)));

    /// <summary>Retains bounded contextual failures without changing the source's existing missing-texture fallback.</summary>
    /// <param name="code">Invariant diagnostic identity.</param><param name="message">Source-specific detail.</param>
    private void Diagnose(string code, string message)
    {
        if (Diagnostics.Count == 2048) throw new NotSupportedException("ASE companion diagnostics exceed 2,048 rows.");
        Diagnostics.Add(new SceneDiagnostic(code, DocumentText.Raw(message)));
    }

    /// <summary>Checks the captured virtual install prefix without treating it as a physical path.</summary>
    private bool IsWithinRoot(string path) => PrefixEquals(path, _root);

    /// <summary>Uses the retained source's case semantics for a directory prefix already ending in a separator.</summary>
    private bool PrefixEquals(string path, string prefix) => path.Length >= prefix.Length &&
        owner.Source.PathComparer.Equals(path[..prefix.Length], prefix);

    /// <summary>Returns a normalized virtual parent including its trailing separator.</summary>
    private static string Parent(string path) => path.LastIndexOf('/') is var end && end >= 0 ? path[..(end + 1)] : string.Empty;

    /// <summary>Uses either artist path separator only to extract the existing basename stem.</summary>
    private static string? Stem(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var normalized = path.Replace('\\', '/');
        var stem = Path.GetFileNameWithoutExtension(normalized);
        return stem.Length == 0 ? null : stem;
    }
}
