// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Ase;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Resolves ASE texture references through the borrowed source policy without opening artist-machine paths.</summary>
internal sealed class AseModelTextures(ModelReadContext context, AseModelReadCache cache, CancellationToken cancellationToken)
{
    private readonly Dictionary<string, SceneTextureBinding> _bindings = new(StringComparer.Ordinal);
    internal List<SceneImage> Images { get; } = [];

    /// <summary>Uses the recovered class table first; unclaimed meshes request the literal material companion.</summary>
    /// <param name="material">The source material, whose bitmap path remains separately retained in native state.</param>
    /// <returns>An indexed binding, including an explicitly missing or ambiguous image, or null for an untextured source.</returns>
    internal SceneTextureBinding? Resolve(AseMaterial material)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var engineTexture = AseClassTable.Default.TextureFor(context.Item.Reference.Path);
        var name = engineTexture ?? material.DiffuseBitmap;
        if (string.IsNullOrWhiteSpace(name)) return null;
        var origin = engineTexture is null ? SceneImageOrigin.SourceReference : SceneImageOrigin.PlatformCompanion;
        var key = $"{origin}:{name}";
        if (_bindings.TryGetValue(key, out var existing)) return existing;
        // Artist drive paths are names to resolve inside the retained source, never filesystem authority.
        var normalized = name.Replace('\\', '/');
        var request = normalized[(normalized.LastIndexOf('/') + 1)..];
        var matches = ResolveAsync(normalized, request).AsTask().GetAwaiter().GetResult();
        cancellationToken.ThrowIfCancellationRequested();
        SceneImage image;
        if (matches.Count == 1) image = cache.ReadImage(matches[0], origin, cancellationToken);
        else
        {
            var reason = matches.Count == 0 ? $"No retained-source companion matches '{request}'." :
                $"Companion '{request}' is ambiguous across {matches.Count} source occurrences.";
            image = new SceneImage(name, new SceneImageSource("unknown", new SceneTextureDescriptor(), null,
                origin: origin, missingReason: reason));
        }
        var index = Images.IndexOf(image);
        if (index < 0) { index = Images.Count; Images.Add(image); }
        var binding = new SceneTextureBinding(index, 0);
        _bindings.Add(key, binding);
        return binding;
    }

    /// <summary>Honors a safe explicit source-relative path, then uses the existing basename companion policy.</summary>
    private async ValueTask<IReadOnlyList<ModelSourceItem>> ResolveAsync(string declared, string basename)
    {
        if (declared.Contains('/', StringComparison.Ordinal) && !declared.StartsWith('/') &&
            !declared.Contains(':', StringComparison.Ordinal) && !declared.Split('/').Contains("..", StringComparer.Ordinal))
        {
            var ownerPath = context.Item.Reference.Path;
            var separator = ownerPath.LastIndexOf('/');
            var path = AssetPath.Normalize((separator < 0 ? string.Empty : ownerPath[..(separator + 1)]) + declared);
            var directoryEnd = path.LastIndexOf('/');
            var exact = new List<ModelSourceItem>();
            await foreach (var entry in context.Item.Source.EnumerateAsync(
                directoryEnd < 0 ? null : path[..directoryEnd], cancellationToken).ConfigureAwait(false))
            {
                if (!context.Item.Source.PathComparer.Equals(entry.Reference.Path, path)) continue;
                if (exact.Count == 256) throw new NotSupportedException("ASE companion resolution exceeds 256 matching occurrences.");
                exact.Add(new ModelSourceItem(context.Item.Source, entry));
            }
            if (exact.Count > 0) return exact;
        }
        return await context.CompanionResolver(context.Item, basename, cancellationToken).ConfigureAwait(false);
    }
}
