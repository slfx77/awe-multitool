// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>Prepares Granny 1 texture slots and optional exact companion lighting without a model document.</summary>
/// <remarks>External texture resolution remains synchronous and borrowed; cancellation is checked around it.
/// The retained encoded-byte budget does not bound allocations made inside an external resolver.</remarks>
internal sealed class GrnMaterialPreparation
{
    private const long MaximumTextureBytes = 512L * 1024 * 1024;
    private readonly SceneSampler[] _samplers;
    private bool[] _repeatTextures;
    private bool _completed;

    /// <summary>Retains the completed indexed material, image-owner, and initial sampler arrays.</summary>
    /// <param name="materials">Ordinary Shared surfaces in original material order.</param>
    /// <param name="textures">Resolved image owners in original successful slot order.</param>
    /// <param name="samplers">Per-textured-material sampling, initially repeating until geometry determines wrap.</param>
    /// <param name="sourceImages">Optional owned encoded inspection candidates; null selects prepared conversion.</param>
    /// <param name="nativeStates">Optional original material and texture-slot mappings.</param>
    /// <param name="diagnostics">Optional explicit companion and projection limitations.</param>
    private GrnMaterialPreparation(SceneMaterial[] materials, ModelTexture[] textures, SceneSampler[] samplers,
        IReadOnlyList<SceneImage>? sourceImages = null, IReadOnlyList<SceneNativeState>? nativeStates = null,
        IReadOnlyList<SceneDiagnostic>? diagnostics = null)
    {
        Materials = materials;
        Textures = textures;
        _samplers = samplers;
        Samplers = Array.AsReadOnly(samplers);
        _repeatTextures = Enumerable.Repeat(true, materials.Length).ToArray();
        SourceImages = sourceImages;
        NativeStates = nativeStates ?? Array.Empty<SceneNativeState>();
        Diagnostics = diagnostics ?? Array.Empty<SceneDiagnostic>();
    }

    /// <summary>Gets ordinary surfaces using the existing factors and texture-only alpha policy.</summary>
    internal IReadOnlyList<SceneMaterial> Materials { get; }
    /// <summary>Gets resolved encoded images; embedded pixels take precedence over external names.</summary>
    internal IReadOnlyList<ModelTexture> Textures { get; }
    /// <summary>Gets initial sampling policies; the caller applies shared UV-bound wrap selection.</summary>
    internal IReadOnlyList<SceneSampler> Samplers { get; }
    /// <summary>Gets per-material wrap decisions, including untextured legacy material flags.</summary>
    internal IReadOnlyList<bool> RepeatTextures => _repeatTextures;

    /// <summary>Gets owned encoded candidates for inspection, or null for pixel-prepared conversion.</summary>
    internal IReadOnlyList<SceneImage>? SourceImages { get; }
    /// <summary>Gets source slot and candidate mappings, separate from resolved texture bindings.</summary>
    internal IReadOnlyList<SceneNativeState> NativeStates { get; }
    /// <summary>Gets explicit companion-resolution and compatibility-projection limitations.</summary>
    internal IReadOnlyList<SceneDiagnostic> Diagnostics { get; }
    /// <summary>Gets whether the preparation deliberately retains unresolved texture interpretation.</summary>
    internal bool IsInspection => SourceImages is not null;

    /// <summary>Retains immutable inspection images and state without creating legacy textures or candidate bindings.</summary>
    /// <param name="materials">Source surfaces in original material order.</param>
    /// <param name="images">Owned encoded candidates in source precedence order.</param>
    /// <param name="nativeStates">Owned slot and material mappings.</param>
    /// <returns>Inspection-only preparation with no selected texture or sampler.</returns>
    internal static GrnMaterialPreparation FromInspection(SceneMaterial[] materials, SceneImage[] images,
        SceneNativeState[] nativeStates) => new(materials, [], [], Array.AsReadOnly(images), Array.AsReadOnly(nativeStates));

    /// <summary>Resolves original texture slots and prepares surfaces using the existing Granny 1 presentation rules.</summary>
    /// <param name="sources">Joined material factors and original texture slot indices.</param>
    /// <param name="textures">Borrowed original texture records and optional metadata names.</param>
    /// <param name="resolveTexture">Optional synchronous resolver used only after embedded candidates fail.</param>
    /// <param name="cancellationToken">Cancels between records, decoder calls, and materials.</param>
    /// <returns>Indexed prepared surfaces, resolved textures, and initial sampler policies.</returns>
    /// <exception cref="NotSupportedException">The entry count, embedded decoded extent, or retained bytes exceed preparation limits.</exception>
    /// <exception cref="OperationCanceledException">Preparation is canceled.</exception>
    internal static GrnMaterialPreparation Prepare(IReadOnlyList<GrnMaterialSource> sources,
        IReadOnlyList<GrnTextureSource> textures, Func<string, ModelTexture?>? resolveTexture,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(textures);
        cancellationToken.ThrowIfCancellationRequested();
        if (sources.Count > 65_536 || textures.Count > 65_536)
            throw new NotSupportedException("Granny 1 material preparation exceeds its 65,536-entry limit.");
        var preparedTextures = new List<ModelTexture>();
        var preparedMaterials = new List<SceneMaterial>(sources.Count);
        var samplers = new List<SceneSampler>();
        var textureIndices = Enumerable.Repeat<int?>(null, textures.Count).ToArray();
        long retainedBytes = 0;
        for (var slot = 0; slot < textures.Count; slot++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = textures[slot];
            var name = source.FileName is { } embeddedName ? Path.GetFileNameWithoutExtension(embeddedName) : null;
            ModelTexture? texture = null;
            foreach (var pixels in source.PixelRecords)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AdmitEmbeddedPixels(pixels);
                texture = GrnModelBuilder.DecodeRawTexture(pixels,
                    string.IsNullOrEmpty(name) ? $"texture{slot + 1}" : name);
                cancellationToken.ThrowIfCancellationRequested();
                if (texture is not null) break;
            }
            if (texture is null && source.FileName is { } fileName)
            {
                texture = resolveTexture?.Invoke(fileName);
                cancellationToken.ThrowIfCancellationRequested();
                if (texture is not null && textures.Count > 1 &&
                    !string.Equals(Path.GetFileNameWithoutExtension(fileName),
                        Path.GetFileNameWithoutExtension(texture.Name), StringComparison.OrdinalIgnoreCase))
                    texture = null;
            }
            if (texture is null) continue;
            retainedBytes = checked(retainedBytes + texture.PngBytes.LongLength);
            foreach (var mip in texture.MipLevels)
            {
                cancellationToken.ThrowIfCancellationRequested();
                retainedBytes = checked(retainedBytes + mip.ByteLength);
            }
            if (retainedBytes > MaximumTextureBytes)
                throw new NotSupportedException("Granny 1 retained images exceed the 512 MiB preparation limit.");
            textureIndices[slot] = preparedTextures.Count;
            preparedTextures.Add(GrannyPreparationCopy.Texture(texture));
        }
        for (var slot = 0; slot < sources.Count; slot++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = sources[slot];
            SceneTextureBinding? binding = null;
            var alpha = SceneAlphaMode.Opaque;
            if (source.TextureSlot is { } textureSlot && textureIndices[textureSlot] is { } textureIndex)
            {
                var texture = preparedTextures[textureIndex];
                binding = new SceneTextureBinding(textureIndex, samplers.Count);
                samplers.Add(new SceneSampler(SceneTextureWrap.Repeat, SceneTextureWrap.Repeat,
                    texture.MipLevels.Count > 0 ? SceneTextureFilter.LinearMipmapLinear : SceneTextureFilter.Automatic));
                if (texture.HasSoftAlpha) alpha = SceneAlphaMode.Blend;
                else if (texture.HasTransparency) alpha = SceneAlphaMode.Mask;
            }
            preparedMaterials.Add(new SceneMaterial(sources.Count == 1 ? "granny" : $"granny_material{slot + 1}",
                source.BaseColor, binding, alpha, doubleSided: true, unlit: true));
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new GrnMaterialPreparation([.. preparedMaterials], [.. preparedTextures], [.. samplers]);
    }

    /// <summary>Projects proven companion lighting declarations before completing the existing UV policy.</summary>
    /// <param name="sources">Original material slots in this preparation's order.</param>
    /// <param name="textures">Original texture slots retaining independent registration names.</param>
    /// <param name="resolveMaterial">Optional borrowed exact-name resolver, invoked synchronously and never retained.</param>
    /// <param name="token">Cancels before and after callbacks and before publishing the derived preparation.</param>
    /// <returns>This instance when no resolver exists, otherwise a preparation owning copied material evidence.</returns>
    /// <exception cref="InvalidOperationException">The original UV policy is already complete.</exception>
    /// <exception cref="InvalidDataException">Source slots or returned named bindings contradict this preparation.</exception>
    /// <exception cref="NotSupportedException">Combined native-state bytes or JSON characters exceed their separate 16 MiB limits.</exception>
    /// <remarks>The JSON character budget includes existing inspection mappings; the raw-byte budget includes all existing native rows.</remarks>
    internal GrnMaterialPreparation WithCompanionMaterials(IReadOnlyList<GrnMaterialSource> sources,
        IReadOnlyList<GrnTextureSource> textures, Func<string, GrnOmtMaterialBinding?>? resolveMaterial,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(textures);
        token.ThrowIfCancellationRequested();
        if (resolveMaterial is null)
        {
            return this;
        }
        if (_completed)
        {
            throw new InvalidOperationException("Granny material wrap policy is already complete.");
        }
        if (sources.Count != Materials.Count)
        {
            throw new InvalidDataException("Granny companion projection requires the original material-slot count.");
        }
        var materials = Materials.ToArray();
        var states = NativeStates.ToList();
        var diagnostics = Diagnostics.ToList();
        const long maximumNativeExtent = 16L * 1024 * 1024;
        long retainedBytes = NativeStates.Sum(static state => (long)state.RawByteLength);
        long retainedCharacters = NativeStates.Sum(static state => (long)state.PayloadJson.Length);
        if (retainedBytes > maximumNativeExtent || retainedCharacters > maximumNativeExtent)
        {
            throw new NotSupportedException("Existing Granny native state exceeds the 16 MiB raw-byte or JSON-character limit.");
        }
        for (var index = 0; index < sources.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var slot = sources[index].TextureSlot;
            if (slot is { } value && (uint)value >= (uint)textures.Count)
            {
                throw new InvalidDataException("A Granny material references an absent original texture slot.");
            }
            var name = slot is { } textureIndex ? textures[textureIndex].RegistrationName : null;
            if (name is null)
            {
                diagnostics.Add(GrnCompanionMaterialProjection.Diagnostic("registration-missing",
                    "No original Granny registration name identifies a companion material. Existing unlit compatibility presentation is retained; authored lighting remains unknown."));
                continue;
            }
            var binding = resolveMaterial(name);
            token.ThrowIfCancellationRequested();
            if (binding is null)
            {
                diagnostics.Add(GrnCompanionMaterialProjection.Diagnostic("binding-missing",
                    "The exact Granny registration name has no resolved companion material. Existing compatibility presentation is retained without inferring authored lighting."));
                continue;
            }
            if (!string.Equals(name, binding.Material.Name, StringComparison.Ordinal))
            {
                throw new InvalidDataException("The companion resolver returned a different material registration name.");
            }
            if (binding.OriginalBytes.Length > maximumNativeExtent - retainedBytes)
            {
                throw new NotSupportedException("Granny companion native material copies exceed the 16 MiB aggregate limit.");
            }
            retainedBytes += binding.OriginalBytes.Length;
            var state = GrnCompanionMaterialProjection.Capture(binding, name, index);
            if (state.PayloadJson.Length > maximumNativeExtent - retainedCharacters)
            {
                throw new NotSupportedException("Granny companion native-state JSON exceeds the 16 MiB character limit.");
            }
            retainedCharacters += state.PayloadJson.Length;
            states.Add(state);
            materials[index] = GrnCompanionMaterialProjection.Project(materials[index], binding, diagnostics);
        }
        token.ThrowIfCancellationRequested();
        return new GrnMaterialPreparation(materials, Textures.ToArray(), (SceneSampler[])_samplers.Clone(),
            SourceImages, states.AsReadOnly(), diagnostics.AsReadOnly());
    }

    /// <summary>Applies the shared existing UV-bound wrap policy once after all geometry is prepared.</summary>
    /// <param name="geometry">Completed model bindings in presentation order.</param>
    /// <param name="cancellationToken">Cancels UV traversal before wrap decisions are published.</param>
    /// <exception cref="InvalidOperationException">Wrap preparation already completed.</exception>
    internal void Complete(IEnumerable<GrnGeometryPreparation> geometry, CancellationToken cancellationToken = default)
    {
        if (_completed) throw new InvalidOperationException("Granny material preparation is already complete.");
        var repeats = ModelTextureWrapPolicy.Evaluate(Materials.Count, geometry.Select(static mesh =>
            (mesh.MaterialIndex, mesh.Vertices.Select(static vertex => vertex.TexCoord))), cancellationToken);
        var samplers = (SceneSampler[])_samplers.Clone();
        for (var index = 0; index < Materials.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Materials[index].Texture is not { } binding) continue;
            var wrap = repeats[index] ? SceneTextureWrap.Repeat : SceneTextureWrap.ClampToEdge;
            samplers[binding.SamplerIndex] = samplers[binding.SamplerIndex] with { WrapU = wrap, WrapV = wrap };
        }
        cancellationToken.ThrowIfCancellationRequested();
        samplers.CopyTo(_samplers, 0);
        _repeatTextures = repeats;
        _completed = true;
    }

    /// <summary>Rejects excessive declared RGBA output before invoking supported embedded texture decoders.</summary>
    /// <param name="record">Borrowed original pixel bytes; unknown encodings retain the decoder's ordinary fallback.</param>
    /// <exception cref="NotSupportedException">A supported embedded image declares more than 512 MiB of RGBA pixels.</exception>
    private static void AdmitEmbeddedPixels(GrannyRecord record)
    {
        var bytes = record.Payload.Span;
        if (bytes.Length < 12 || LittleEndian.U32(bytes, 8) is not (0 or 4 or 5)) return;
        var width = LittleEndian.U32(bytes, 0);
        var height = LittleEndian.U32(bytes, 4);
        if (height > 0 && width > MaximumTextureBytes / 4 / height)
            throw new NotSupportedException("Granny 1 embedded RGBA exceeds the 512 MiB preparation limit.");
    }
}
