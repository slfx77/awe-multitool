using System.Numerics;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Bink;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Granny;

/// <summary>
///     Turns a Granny 1 file into a skinned <see cref="LegacyModelDocument" />: the skeleton becomes a node tree
///     and a shared skin, while every model-mesh binding becomes deformable geometry.
/// </summary>
/// <remarks>
///     The triangle list (<c>0901</c>) interleaves two views of each real face. Real triangle <c>i</c> is
///     six words: <c>6i, 6i+1, 6i+2</c> index the deformable <em>positions</em> (<c>0801</c>), and
///     <c>6i+3, 6i+4, 6i+5</c> index the <em>render vertices</em>. There are more render vertices than
///     positions — a hard edge or UV seam splits one position into several — and normals (<c>0802</c>) are
///     one per render vertex, so a corner takes its position and skin from the even index and its normal
///     from the odd one. <c>0e06.word0</c> declares the real-triangle count. Its entries are aligned to
///     those triangles and contain a sequence alone, one UV-index triplet, or two UV-index triplets
///     interleaved per corner; the dual variant's second channel is the normalized texture UV.
/// </remarks>
public static class GrnModelBuilder
{
    private const int Bone = 0x0506;
    private const int Strings = 0x0200;
    private const int TextureList = 0x0304;
    private const int Texture = 0x0301;
    private const int TexturePixels = 0x0303;
    private const int MeshList = 0x0602;
    private const int Mesh = 0x0601;
    private const int Positions = 0x0801;
    private const int Normals = 0x0802;
    private const int TexCoords = 0x0803;
    private const int Topology = 0x0901;
    private const int Skin = 0x0702;
    private const int SkinBoneGroup = 0x0c03;
    private const int SkinBone = 0x0c0a;
    private const int MaterialList = 0x0d01;
    private const int Material = 0x0d00;
    private const int MaterialColor = 0x0d02;
    private const int MaterialTexture = 0x0d03;
    private const int Surface = 0x0e02;
    private const int UvIndices = 0x0e06;
    private const int MetadataList = 0x0f03;
    private const int MetadataObject = 0x0f00;
    private const int MetadataProperty = 0x0f01;
    private const int MetadataValue = 0x0f02;
    private const int MetadataReference = 0x0f04;

    private const int Vec3Stride = 12;
    private const int UvHeader = 4; // 0803: dimension; 0e06: triangle count
    private const int UvStride = 12;
    private const int NoUvEntryStride = 4; // u32 sequence only
    private const int SingleUvEntryStride = 16; // u32 sequence + one u32[3] UV-index set
    private const int DualUvEntryStride = 28; // u32 sequence + two u32[3] UV-index sets
    private const int RawTextureHeader = 12;
    private const double MissingFingerprintCost = 1d;
    private const double InvalidMatchCost = 1e12d;

    private static readonly Matrix4x4 YUpMatrix = Matrix4x4.CreateRotationX(-MathF.PI / 2);

    private static readonly ModelTrs YUpTrs = new(
        Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2), Vector3.One);

    /// <summary>
    ///     Builds a skinned document, or returns null when the file carries no mesh.
    /// </summary>
    /// <param name="resolveTexture">
    ///     Given the texture name the model records, returns a decoded texture, or null. A slot's own
    ///     internal pixels — raw RGBA or the observed single-frame Granny 1 BIKi profile — always win;
    ///     the resolver covers only slots whose payload is absent or undecodable. For a multi-texture
    ///     model, a resolver's differently named fallback is rejected so one material cannot silently
    ///     receive another's art.
    /// </param>
    /// <param name="animate">
    ///     When set and the file is self-contained — it carries its own animation tracks, one per bone
    ///     alongside the mesh — the model plays that animation. A model whose animations live in separate
    ///     sibling files stays at its bind pose unless the explicit two-file overload is used.
    /// </param>
    /// <param name="sourceIdentity">Optional exact source identity supplied by a file/session owner.</param>
    public static LegacyModelDocument? Build(
        GrannyFile grn,
        string name,
        Func<string, ModelTexture?>? resolveTexture = null,
        bool animate = false,
        string? sourceIdentity = null) =>
        BuildCore(grn, name, resolveTexture, animate, sourceIdentity, null, null);

    /// <summary>Builds the model with one explicitly selected Granny 1 clip using authored bone identities and absolute channels.</summary>
    /// <param name="grn">The source of geometry, hierarchy, skin palettes and inverse binds.</param>
    /// <param name="animation">The separately selected source of animation controls and bone metadata.</param>
    /// <param name="name">The model display name, independent of the selected clip label.</param>
    /// <param name="resolveTexture">The existing model texture resolver; animation files do not replace model art.</param>
    /// <param name="sourceIdentity">The exact model identity retained for inspection.</param>
    /// <param name="animationSourceIdentity">The exact separate animation identity retained for inspection and export.</param>
    /// <returns>The skinned animated model, or null when the model has no drawable geometry.</returns>
    /// <exception cref="InvalidDataException">The clip or its name/hierarchy binding is malformed or incompatible.</exception>
    public static LegacyModelDocument? Build(GrannyFile grn, GrannyFile animation, string name,
        Func<string, ModelTexture?>? resolveTexture = null, string? sourceIdentity = null,
        string? animationSourceIdentity = null)
    {
        ArgumentNullException.ThrowIfNull(animation);
        return BuildCore(grn, name, resolveTexture, false, sourceIdentity, animation, animationSourceIdentity);
    }

    /// <summary>Builds existing geometry and bind transforms before attaching the selected self-contained or external clip.</summary>
    /// <param name="grn">The model's parsed source.</param><param name="name">The model label.</param>
    /// <param name="resolveTexture">The model's external art resolver.</param><param name="animate">Whether to use the model's own clip.</param>
    /// <param name="sourceIdentity">The model provenance.</param><param name="animation">An explicit external clip, or null.</param>
    /// <param name="animationSourceIdentity">The separate clip provenance.</param>
    /// <returns>A fully prepared document, or null when geometry is absent.</returns>
    private static LegacyModelDocument? BuildCore(GrannyFile grn, string name, Func<string, ModelTexture?>? resolveTexture,
        bool animate, string? sourceIdentity, GrannyFile? animation, string? animationSourceIdentity)
    {
        ArgumentNullException.ThrowIfNull(grn);
        var body = grn.Body;
        if (body is null)
        {
            return null;
        }

        var bones = body.OfCode(Bone).ToArray();
        if (bones.Length == 0 || !TryReadModelTables(body, bones.Length, out var sources))
        {
            return null;
        }

        var document = new LegacyModelDocument
        {
            Name = name, SourceKind = ModelSourceKind.Granny1, SourceIdentity = sourceIdentity,
            AnimationSourceIdentity = animationSourceIdentity
        };
        var identities = GrnSkeletonIdentityMap.Read(body, bones.Length);
        var (skin, rootBone, restTrs) = BuildSkeleton(document, bones, identities?.BoneNames);
        document.Skins.Add(skin);

        BuildMaterials(document, sources.Materials, sources.Textures, resolveTexture);

        var meshNodes = new List<int>(sources.Meshes.Length);
        for (var index = 0; index < sources.Meshes.Length; index++)
        {
            var source = sources.Meshes[index];
            var meshName = sources.Meshes.Length == 1 ? name : $"{name}_mesh{source.MeshId}";
            var mesh = BuildMesh(meshName, source.PositionRecord, source.NormalRecord,
                source.PrimaryTexCoordRecord, source.SecondaryTexCoordRecord, source.TopologyRecord,
                source.UvIndexRecord, source.SkinRecord, bones.Length, source.SkinBones,
                source.MaterialIndex);
            if (mesh is null)
            {
                return null;
            }

            document.Meshes.Add(mesh);
            document.Nodes.Add(new ModelNode
            {
                Name = sources.Meshes.Length == 1 ? "mesh" : $"mesh{source.MeshId}",
                MeshIndex = index,
                SkinIndex = 0
            });
            meshNodes.Add(document.Nodes.Count - 1);
        }

        // The skeleton is authored Z-up (3ds Max). Rather than bake the Z-up→Y-up turn into the
        // vertices — which is only right at the bind pose — parent the whole rig under a rotation
        // node, so the correction rides through every animated frame.
        var yup = new ModelNode { Name = "yup", Transform = YUpMatrix, LocalTrs = YUpTrs };
        yup.ChildNodeIndices.Add(rootBone);
        document.Nodes.Add(yup);
        var yupNode = document.Nodes.Count - 1;

        var scene = new ModelScene { Name = name };
        scene.RootNodeIndices.Add(yupNode);
        scene.RootNodeIndices.AddRange(meshNodes);
        document.Scenes.Add(scene);
        document.ApplyTextureWrapFromUvBounds();

        if (animation is not null)
        {
            var clip = GrnAnimation.Decode(animation, Path.GetFileNameWithoutExtension(animation.Name))
                ?? throw new InvalidDataException("The selected Granny 1 source has no usable animation clip.");
            var mapping = GrnExternalAnimationBinding.Resolve(grn, animation, clip);
            AttachAnimation(document, restTrs, clip, mapping, bindRelative: false);
        }
        else if (animate)
        {
            AttachSelfAnimation(document, restTrs, grn, name, identities);
        }

        document.RecomputeTriangleCount();
        return document;
    }

    /// <summary>
    ///     Joins Granny's parallel geometry, binding, surface, material and texture tables. The geometry
    ///     groups are not in model-mesh order: each traversal-ordered <c>0c03</c> binding names a one-based
    ///     <c>0601</c> geometry ID, owns its palette, and shares its zero-based binding ordinal with
    ///     <c>0e02.word0</c>.
    /// </summary>
    private static bool TryReadModelTables(GrannySection body, int boneCount, out ModelSources sources)
    {
        sources = null!;
        if (!TryDirectChildrenOfCode(body, MeshList, Mesh, out var geometryIndices) || geometryIndices.Length == 0 ||
            !TryReadMaterials(body, out var materials) ||
            !TryReadTextures(body, out var textures))
        {
            return false;
        }

        if (materials.Any(material => material.TextureSlot is { } slot &&
                                      (uint)slot >= (uint)textures.Length))
        {
            return false;
        }

        var bindings = body.Records
            .Select((record, index) => (record, index))
            .Where(static item => item.record.Code == SkinBoneGroup)
            .ToArray();
        if (bindings.Length != geometryIndices.Length)
        {
            return false;
        }

        var geometrySeen = new bool[geometryIndices.Length];
        var surfaces = new (GrannyRecord UvIndices, int MaterialIndex)?[bindings.Length];
        for (var index = 0; index < body.Records.Count; index++)
        {
            var record = body.Records[index];
            if (record.Code != Surface)
            {
                continue;
            }

            if (record.Payload.Length < 8)
            {
                return false;
            }

            var modelSlot = LittleEndian.U32(record.Payload.Span, 0);
            var materialId = LittleEndian.U32(record.Payload.Span, 4);
            var uvStreams = DescendantIndices(body, index, UvIndices);
            if (modelSlot >= (uint)surfaces.Length || materialId == 0 ||
                materialId > (uint)materials.Length || surfaces[(int)modelSlot] is not null ||
                uvStreams.Length != 1)
            {
                return false;
            }

            surfaces[(int)modelSlot] = (body.Records[uvStreams[0]], (int)materialId - 1);
        }

        if (surfaces.Any(static surface => surface is null))
        {
            return false;
        }

        var meshes = new MeshSource[bindings.Length];
        for (var modelSlot = 0; modelSlot < bindings.Length; modelSlot++)
        {
            var (binding, bindingIndex) = bindings[modelSlot];
            if (binding.Payload.Length < 4)
            {
                return false;
            }

            var geometryId = LittleEndian.U32(binding.Payload.Span, 0);
            if (geometryId == 0 || geometryId > (uint)geometryIndices.Length || geometrySeen[(int)geometryId - 1])
            {
                return false; // the binding table must be a permutation of every geometry
            }

            geometrySeen[(int)geometryId - 1] = true;
            var geometryIndex = geometryIndices[(int)geometryId - 1];
            var positions = DescendantIndices(body, geometryIndex, Positions);
            var normals = DescendantIndices(body, geometryIndex, Normals);
            var texCoords = DescendantIndices(body, geometryIndex, TexCoords);
            var topology = DescendantIndices(body, geometryIndex, Topology);
            var skin = DescendantIndices(body, geometryIndex, Skin);
            var skinBones = DecodeSkinBonePalette(
                DescendantIndices(body, bindingIndex, SkinBone).Select(index => body.Records[index]), boneCount);
            if (positions.Length != 1 || normals.Length > 1 || texCoords.Length > 2 ||
                topology.Length != 1 || skin.Length != 1 || skinBones.Length == 0 ||
                skinBones.Any(static bone => bone < 0))
            {
                return false;
            }

            var surface = surfaces[modelSlot]!.Value;
            meshes[modelSlot] = new MeshSource(
                modelSlot + 1,
                body.Records[positions[0]],
                normals.Length == 1 ? body.Records[normals[0]] : null,
                texCoords.Length > 0 ? body.Records[texCoords[0]] : null,
                texCoords.Length > 1 ? body.Records[texCoords[1]] : null,
                body.Records[topology[0]],
                surface.UvIndices,
                body.Records[skin[0]],
                skinBones,
                surface.MaterialIndex);
        }

        sources = new ModelSources(meshes, materials, textures);
        return true;
    }

    private static bool TryReadMaterials(GrannySection body, out MaterialSource[] materials)
    {
        materials = [];
        if (!TryDirectChildrenOfCode(body, MaterialList, Material, out var materialIndices) ||
            materialIndices.Length == 0)
        {
            return false;
        }

        materials = new MaterialSource[materialIndices.Length];
        for (var slot = 0; slot < materialIndices.Length; slot++)
        {
            var index = materialIndices[slot];
            var colors = DescendantIndices(body, index, MaterialColor);
            var textureLinks = DescendantIndices(body, index, MaterialTexture);
            if (colors.Length + textureLinks.Length != 1 || colors.Length > 1 || textureLinks.Length > 1)
            {
                return false;
            }

            if (colors.Length == 1)
            {
                var payload = body.Records[colors[0]].Payload.Span;
                if (payload.Length < 16)
                {
                    return false;
                }

                var color = new Vector4(
                    LittleEndian.F32(payload, 0), LittleEndian.F32(payload, 4),
                    LittleEndian.F32(payload, 8), LittleEndian.F32(payload, 12));
                materials[slot] = new MaterialSource(IsFinite(color) ? color : Vector4.One, null);
                continue;
            }

            var link = body.Records[textureLinks[0]].Payload.Span;
            if (link.Length < 12 || LittleEndian.U32(link, 0) != 0 || LittleEndian.U32(link, 8) != 1)
            {
                return false;
            }

            var textureId = LittleEndian.U32(link, 4);
            if (textureId == 0 || textureId > int.MaxValue)
            {
                return false;
            }

            materials[slot] = new MaterialSource(Vector4.One, (int)textureId - 1);
        }

        return true;
    }

    private static bool TryReadTextures(GrannySection body, out TextureSource[] textures)
    {
        textures = [];
        var textureRoots = body.Records
            .Select((record, index) => (record, index))
            .Where(static item => item.record.Code == TextureList)
            .ToArray();
        if (textureRoots.Length == 0)
        {
            return true;
        }

        if (textureRoots.Length != 1 ||
            !TryDirectChildren(body, textureRoots[0].index, Texture, out var textureIndices))
        {
            return false;
        }

        if (textureIndices.Length == 0)
        {
            return true;
        }

        var hasStrings = TryReadStrings(body, out var strings);
        var hasObjects = TryDirectChildrenOfCode(
            body, MetadataList, MetadataObject, out var metadataObjects);
        var hasMetadata = hasStrings && hasObjects;

        textures = new TextureSource[textureIndices.Length];
        for (var slot = 0; slot < textureIndices.Length; slot++)
        {
            var textureIndex = textureIndices[slot];
            var references = DescendantIndices(body, textureIndex, MetadataReference);
            string? fileName = null;
            if (hasMetadata && references.Length == 1 && body.Records[references[0]].Payload.Length >= 4)
            {
                var objectId = LittleEndian.U32(body.Records[references[0]].Payload.Span, 0);
                if (objectId > 0 && objectId <= (uint)metadataObjects.Length)
                {
                    fileName = ReadMetadataString(
                        body, metadataObjects[(int)objectId - 1], strings, "__FileName");
                }
            }

            textures[slot] = new TextureSource(
                string.IsNullOrWhiteSpace(fileName) ? null : fileName,
                DescendantIndices(body, textureIndex, TexturePixels)
                    .Select(index => body.Records[index])
                    .ToArray());
        }

        return true;
    }

    private static void BuildMaterials(
        LegacyModelDocument document,
        IReadOnlyList<MaterialSource> sources,
        IReadOnlyList<TextureSource> textures,
        Func<string, ModelTexture?>? resolveTexture)
    {
        var textureIndices = Enumerable.Repeat<int?>(null, textures.Count).ToArray();
        for (var slot = 0; slot < textures.Count; slot++)
        {
            var source = textures[slot];
            var name = source.FileName is { } embeddedName
                ? Path.GetFileNameWithoutExtension(embeddedName)
                : null;

            // The model's own 0303 pixels are authoritative: they are the art the engine ships,
            // bound by slot, immune to stale or swapped __FileName metadata. san_model.grn records
            // its two names crosswise, so resolving by name dressed the glass dome in the body
            // atlas and left the body the dome's flat colour. External art resolves only for a
            // slot whose payload is absent or undecodable.
            ModelTexture? texture = null;
            foreach (var pixels in source.PixelRecords)
            {
                texture = DecodeRawTexture(
                    pixels,
                    string.IsNullOrEmpty(name) ? $"texture{slot + 1}" : name);
                if (texture is not null)
                {
                    break;
                }
            }

            if (texture is null && source.FileName is { } fileName)
            {
                texture = resolveTexture?.Invoke(fileName);
                if (texture is not null && textures.Count > 1 &&
                    !string.Equals(
                        Path.GetFileNameWithoutExtension(fileName),
                        Path.GetFileNameWithoutExtension(texture.Name),
                        StringComparison.OrdinalIgnoreCase))
                {
                    texture = null; // a sibling-container fallback selected another material's canvas
                }
            }

            if (texture is null)
            {
                continue;
            }

            textureIndices[slot] = document.Textures.Count;
            document.Textures.Add(texture);
        }

        for (var slot = 0; slot < sources.Count; slot++)
        {
            var source = sources[slot];
            var material = new RenderMaterial
            {
                Name = sources.Count == 1 ? "granny" : $"granny_material{slot + 1}",
                BaseColor = source.BaseColor,
                DoubleSided = true, // the two representations disagree on winding; sidestep it
                Unlit = true
            };

            if (source.TextureSlot is { } textureSlot && textureIndices[textureSlot] is { } textureIndex)
            {
                var texture = document.Textures[textureIndex];
                material.TextureIndex = textureIndex;
                if (texture.HasSoftAlpha)
                {
                    material.AlphaMode = ModelAlphaMode.Blend;
                }
                else if (texture.HasTransparency)
                {
                    material.AlphaMode = ModelAlphaMode.Mask;
                }
            }

            document.Materials.Add(material);
        }
    }

    /// <summary>Decodes a Granny <c>0303</c> raw or single-frame BIKi texture.</summary>
    internal static ModelTexture? DecodeRawTexture(GrannyRecord record, string name)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(name);
        var payload = record.Payload.Span;
        if (payload.Length < RawTextureHeader)
        {
            return null;
        }

        var width = LittleEndian.U32(payload, 0);
        var height = LittleEndian.U32(payload, 4);
        var format = LittleEndian.U32(payload, 8);
        return format switch
        {
            0 => DecodeUncompressedTexture(payload, name, width, height),
            4 => DecodeBinkTexture(record.Payload[RawTextureHeader..], name, width, height, false),
            5 => DecodeBinkTexture(record.Payload[RawTextureHeader..], name, width, height, true),
            _ => null
        };
    }

    private static ModelTexture? DecodeUncompressedTexture(
        ReadOnlySpan<byte> payload, string name, uint width, uint height)
    {
        var pixelBytes = (long)width * height * 4;
        if (width == 0 || height == 0 || width > int.MaxValue || height > int.MaxValue ||
            pixelBytes > int.MaxValue || payload.Length != RawTextureHeader + pixelBytes)
        {
            return null;
        }

        return CreateTexture(
            name,
            (int)width,
            (int)height,
            payload[RawTextureHeader..].ToArray());
    }

    private static ModelTexture? DecodeBinkTexture(
        ReadOnlyMemory<byte> payload,
        string name,
        uint outerWidth,
        uint outerHeight,
        bool expectsAlpha)
    {
        try
        {
            var image = BinkTextureDecoder.Decode(
                payload, outerWidth, outerHeight, expectsAlpha);
            if (image.Width != outerWidth || image.Height != outerHeight ||
                image.HasAlpha != expectsAlpha)
            {
                return null;
            }

            return CreateTexture(name, image.Width, image.Height, image.Rgba);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static ModelTexture CreateTexture(string name, int width, int height, byte[] rgba)
    {
        var hasTransparency = false;
        var hasSoftAlpha = false;
        for (var index = 3; index < rgba.Length; index += 4)
        {
            var alpha = rgba[index];
            hasTransparency |= alpha < byte.MaxValue;
            hasSoftAlpha |= alpha is > 0 and < byte.MaxValue;
        }

        return new ModelTexture
        {
            Name = name,
            PngBytes = ImageWriter.WritePngToMemory(width, height, rgba),
            Width = width,
            Height = height,
            HasTransparency = hasTransparency,
            HasSoftAlpha = hasSoftAlpha
        };
    }

    internal static bool TryReadStrings(GrannySection body, out string[] strings)
    {
        strings = [];
        var pools = body.Records.Where(static record => record.Code == Strings).ToArray();
        if (pools.Length != 1 || pools[0].Payload.Length < 8)
        {
            return false;
        }

        var payload = pools[0].Payload.Span;
        var count = LittleEndian.U32(payload, 0);
        var byteLength = LittleEndian.U32(payload, 4);
        if (count > int.MaxValue || byteLength > int.MaxValue || count > byteLength ||
            8L + byteLength > payload.Length)
        {
            return false;
        }

        var blob = payload.Slice(8, (int)byteLength);
        var result = new List<string>((int)count);
        var start = 0;
        for (var index = 0; index < blob.Length && result.Count < (int)count; index++)
        {
            if (blob[index] != 0)
            {
                continue;
            }

            result.Add(Windows1252.GetString(blob[start..index]));
            start = index + 1;
        }

        if (result.Count != (int)count || start != blob.Length)
        {
            return false;
        }

        strings = [.. result];
        return true;
    }

    internal static string? ReadMetadataString(
        GrannySection body, int objectIndex, string[] strings, string key)
    {
        var properties = DescendantIndices(body, objectIndex, MetadataProperty);
        string? result = null;
        foreach (var propertyIndex in properties)
        {
            var property = body.Records[propertyIndex];
            if (property.Payload.Length < 4)
            {
                continue;
            }

            var keyIndex = LittleEndian.U32(property.Payload.Span, 0);
            if (keyIndex >= (uint)strings.Length ||
                !string.Equals(strings[(int)keyIndex], key, StringComparison.Ordinal))
            {
                continue;
            }

            var values = DescendantIndices(body, propertyIndex, MetadataValue);
            if (values.Length != 1 || body.Records[values[0]].Payload.Length < 8)
            {
                return null;
            }

            var valueIndex = LittleEndian.U32(body.Records[values[0]].Payload.Span, 4);
            if (valueIndex >= (uint)strings.Length || result is not null)
            {
                return null;
            }

            result = strings[(int)valueIndex];
        }

        return result;
    }

    internal static bool TryDirectChildrenOfCode(
        GrannySection body, int parentCode, int childCode, out int[] children)
    {
        children = [];
        var parents = body.Records
            .Select((record, index) => (record, index))
            .Where(item => item.record.Code == parentCode)
            .ToArray();
        return parents.Length == 1 && TryDirectChildren(body, parents[0].index, childCode, out children);
    }

    internal static bool TryDirectChildren(
        GrannySection body, int parentIndex, int childCode, out int[] children)
    {
        children = [];
        if ((uint)parentIndex >= (uint)body.Records.Count || body.Records[parentIndex].DescendantCount < 0)
        {
            return false;
        }

        var end = (long)parentIndex + 1 + body.Records[parentIndex].DescendantCount;
        if (end > body.Records.Count)
        {
            return false;
        }

        var result = new List<int>();
        for (var index = parentIndex + 1; index < end;)
        {
            var record = body.Records[index];
            if (record.Code == childCode)
            {
                result.Add(index);
            }

            var next = (long)index + 1 + record.DescendantCount;
            if (record.DescendantCount < 0 || next > end || next <= index)
            {
                return false;
            }

            index = (int)next;
        }

        children = [.. result];
        return true;
    }

    private static int[] DescendantIndices(GrannySection body, int parentIndex, int code)
    {
        if ((uint)parentIndex >= (uint)body.Records.Count || body.Records[parentIndex].DescendantCount < 0)
        {
            return [];
        }

        var end = (long)parentIndex + body.Records[parentIndex].DescendantCount;
        if (end >= body.Records.Count)
        {
            return [];
        }

        var result = new List<int>();
        for (var index = parentIndex + 1; index <= end; index++)
        {
            if (body.Records[index].Code == code)
            {
                result.Add(index);
            }
        }

        return [.. result];
    }

    /// <summary>Preserves authored binds with split rotation/translation and scale/shear nodes, retaining optional source joint names.</summary>
    /// <param name="document">The owned model receiving indexed skeleton nodes.</param>
    /// <param name="bones">The source's complete ordered 0506 records.</param>
    /// <param name="jointNames">Optional authored names parallel to the source bone palette; copied independently.</param>
    /// <returns>The skin palette, selected root and authored transform components used by animation binding.</returns>
    private static (ModelSkin Skin, int RootBone, ModelTrs[] Trs) BuildSkeleton(
        LegacyModelDocument document, GrannyRecord[] bones, IReadOnlyList<string>? jointNames)
    {
        var (scaleShear, world, parent, trs, legacyScaleShear, legacyWorld) = ReadBones(bones);

        // A Granny local transform is scale/shear * rotation * translation. glTF cannot animate a
        // matrix node, so split each bone into an animated rotation/translation node and a static
        // scale/shear child. In row-vector order the child's world transform is exactly
        // scale/shear * rotation * translation, preserving the authored bind matrix without trying
        // to approximate a shear as three scale values.
        for (var b = 0; b < bones.Length; b++)
        {
            var animated = Matrix4x4.CreateFromQuaternion(trs[b].Rotation) *
                           Matrix4x4.CreateTranslation(trs[b].Translation);
            document.Nodes.Add(new ModelNode { Name = $"bone{b}", Transform = animated, LocalTrs = trs[b] });
        }

        var scaleShearNode = new int[bones.Length];
        for (var b = 0; b < bones.Length; b++)
        {
            scaleShearNode[b] = document.Nodes.Count;
            document.Nodes.Add(new ModelNode { Name = $"bone{b}_scaleShear", Transform = scaleShear[b],
                LegacyExportTransform = legacyScaleShear is not null && legacyScaleShear[b] != scaleShear[b]
                    ? legacyScaleShear[b] : null });
            document.Nodes[b].ChildNodeIndices.Add(scaleShearNode[b]);
        }

        for (var b = 0; b < bones.Length; b++)
        {
            if (parent[b] >= 0 && parent[b] < bones.Length)
            {
                document.Nodes[scaleShearNode[parent[b]]].ChildNodeIndices.Add(b);
            }
        }

        var inverseBind = new Matrix4x4[bones.Length];
        var legacyInverseBind = legacyWorld is null ? null : new Matrix4x4[bones.Length];
        var joints = new int[bones.Length];
        for (var b = 0; b < bones.Length; b++)
        {
            joints[b] = scaleShearNode[b];
            // Preserve the exact affine column rather than rounding M44 through a 4x4 cofactor inverse.
            inverseBind[b] = SceneAffineTransform.TryInvert(world[b], out var inverse) ? inverse : Matrix4x4.Identity;
            if (legacyInverseBind is not null)
                legacyInverseBind[b] = SceneAffineTransform.TryInvert(legacyWorld![b], out var legacyInverse)
                    ? legacyInverse : Matrix4x4.Identity;
        }

        var rootBone = Array.FindIndex(parent, p => p < 0);
        var skin = new ModelSkin
        {
            Name = "skeleton",
            JointNames = jointNames is null ? null : Array.AsReadOnly(jointNames.ToArray()),
            JointNodeIndices = joints,
            InverseBindMatrices = inverseBind,
            LegacyExportInverseBindMatrices = legacyInverseBind is not null &&
                !legacyInverseBind.AsSpan().SequenceEqual(inverseBind) ? legacyInverseBind : null,
            SkeletonRootNodeIndex = rootBone < 0 ? 0 : rootBone
        };
        return (skin, rootBone < 0 ? 0 : rootBone, trs);
    }

    /// <summary>Reads exact bind transforms and separately retains the historical export approximation when needed.</summary>
    /// <param name="bones">Validated source bone payloads in authored index order.</param>
    /// <returns>Original local/world transforms, parents and animated TRS, plus optional compatibility matrices.</returns>
    private static (Matrix4x4[] ScaleShear, Matrix4x4[] World, int[] Parent, ModelTrs[] Trs,
        Matrix4x4[]? LegacyScaleShear, Matrix4x4[]? LegacyWorld) ReadBones(
        GrannyRecord[] bones)
    {
        var scaleShear = new Matrix4x4[bones.Length];
        var local = new Matrix4x4[bones.Length];
        Matrix4x4[]? legacyScaleShear = null;
        Matrix4x4[]? legacyLocal = null;
        var parent = new int[bones.Length];
        var trs = new ModelTrs[bones.Length];

        for (var b = 0; b < bones.Length; b++)
        {
            var span = bones[b].Payload.Span;
            var parentIndex = (int)LittleEndian.U32(span, 0);
            parent[b] = parentIndex == b ? -1 : parentIndex; // a bone whose parent is itself is a root

            var position = new Vector3(LittleEndian.F32(span, 4), LittleEndian.F32(span, 8),
                LittleEndian.F32(span, 12));
            var orientation = NormalizeOrIdentity(new Quaternion(
                LittleEndian.F32(span, 16), LittleEndian.F32(span, 20),
                LittleEndian.F32(span, 24), LittleEndian.F32(span, 28)));
            scaleShear[b] = new Matrix4x4(
                LittleEndian.F32(span, 32), LittleEndian.F32(span, 36), LittleEndian.F32(span, 40), 0,
                LittleEndian.F32(span, 44), LittleEndian.F32(span, 48), LittleEndian.F32(span, 52), 0,
                LittleEndian.F32(span, 56), LittleEndian.F32(span, 60), LittleEndian.F32(span, 64), 0,
                0, 0, 0, 1);

            // Compose scale-shear, then orientation, then position (row-vector convention).
            local[b] = scaleShear[b] * Matrix4x4.CreateFromQuaternion(orientation) *
                       Matrix4x4.CreateTranslation(position);
            trs[b] = new ModelTrs(position, orientation, Vector3.One);
            var legacy = GrannyBindCompatibility.ScaleShear(scaleShear[b]);
            if (legacy != scaleShear[b])
            {
                legacyScaleShear ??= (Matrix4x4[])scaleShear.Clone();
                legacyLocal ??= (Matrix4x4[])local.Clone();
            }
            if (legacyScaleShear is not null)
            {
                legacyScaleShear[b] = legacy;
                legacyLocal![b] = legacy * Matrix4x4.CreateFromQuaternion(orientation) *
                                  Matrix4x4.CreateTranslation(position);
            }
        }

        return (scaleShear, ResolveWorldTransforms(local, parent), parent, trs, legacyScaleShear,
            legacyLocal is null ? null : ResolveWorldTransforms(legacyLocal, parent));
    }

    /// <summary>Resolves the source hierarchy identically for exact binds and the separate compatibility projection.</summary>
    /// <param name="local">One local transform per source bone.</param>
    /// <param name="parent">Source parent identities, including existing malformed-parent handling.</param>
    /// <returns>World transforms retaining the existing repeated-node cutoff for malformed cycles.</returns>
    private static Matrix4x4[] ResolveWorldTransforms(Matrix4x4[] local, int[] parent)
    {
        // Parent records are usually before their children, but the indices define the hierarchy;
        // do not make file order an undocumented correctness requirement.
        var world = new Matrix4x4[local.Length];
        var state = new byte[local.Length];
        for (var b = 0; b < local.Length; b++)
        {
            ResolveWorld(b, local, parent, world, state);
        }

        return world;
    }

    /// <summary>Resolves a bone after its parent while retaining the existing repeated-node cycle cutoff.</summary>
    /// <param name="bone">The source bone index to resolve.</param>
    /// <param name="local">Original or explicitly projected local matrices.</param>
    /// <param name="parent">Source parent indices, including malformed references.</param>
    /// <param name="world">World-matrix cache populated during traversal.</param>
    /// <param name="state">Per-bone states: unseen, visiting or complete.</param>
    /// <returns>The cached or newly composed world matrix.</returns>
    private static Matrix4x4 ResolveWorld(int bone, Matrix4x4[] local, int[] parent, Matrix4x4[] world, byte[] state)
    {
        if (state[bone] == 2)
        {
            return world[bone];
        }

        if (state[bone] == 1)
        {
            return local[bone]; // malformed cycle: stop it at the repeated node
        }

        state[bone] = 1;
        var p = parent[bone];
        world[bone] = (uint)p < (uint)local.Length
            ? local[bone] * ResolveWorld(p, local, parent, world, state)
            : local[bone];
        state[bone] = 2;
        return world[bone];
    }

    /// <summary>
    ///     Plays a self-contained file's own animation: such a file carries one <c>0x1204</c> track per bone
    ///     beside the mesh. The tracks are <em>not</em> in bone order, though — track <c>k</c> does not drive
    ///     bone <c>k</c>. Valid C02 and B00 references resolve track header IDs to exact bone identities.
    ///     Sources with no C02 table retain the existing global first-transform fingerprint assignment as
    ///     a compatibility fallback. Malformed present tables never select that fallback. Rotation and
    ///     translation remain bind-relative; scale/shear targets the existing raw child.
    /// </summary>
    /// <param name="document">The skinned model with the builder's RT-parent and matrix-child hierarchy.</param>
    /// <param name="rest">The bind TRS values indexed by source bone.</param>
    /// <param name="grn">The self-contained source supplying one track per bone.</param>
    /// <param name="name">The clip name retained for native playback and export.</param>
    internal static void AttachSelfAnimation(LegacyModelDocument document, ModelTrs[] rest, GrannyFile grn, string name)
        => AttachSelfAnimation(document, rest, grn, name,
            grn.Body is { } body ? GrnSkeletonIdentityMap.Read(body, rest.Length) : null);

    /// <summary>Attaches the source's own clip using object identities or the preserved absent-table compatibility path.</summary>
    /// <param name="document">The existing split-joint model.</param>
    /// <param name="rest">Bind transforms in source bone order.</param>
    /// <param name="grn">The same file supplying animation channels.</param>
    /// <param name="name">The retained clip label.</param>
    /// <param name="identities">The decoded map, or null only when the file contains no C02 table.</param>
    private static void AttachSelfAnimation(LegacyModelDocument document, ModelTrs[] rest, GrannyFile grn, string name,
        GrnSkeletonIdentityMap? identities)
    {
        var clip = GrnAnimation.Decode(grn, name);
        if (clip is null || clip.Tracks.Count != rest.Length)
        {
            return; // not self-contained — the tracks do not line up one per bone with this skeleton
        }

        var trackOfBone = identities?.MatchTracks(clip) ?? MatchTracksToBones(rest, clip.Tracks);
        AttachAnimation(document, rest, clip, trackOfBone, bindRelative: true);
    }

    /// <summary>Publishes resolved channels on the existing split joints without changing skin weights, hierarchy or inverse binds.</summary>
    /// <param name="document">The model owning the original RT-parent and raw scale/shear-child nodes.</param>
    /// <param name="rest">Model rest values in source bone order.</param><param name="clip">The decoded selected clip.</param>
    /// <param name="trackOfBone">Validated track indices, with -1 retaining an unmatched model bone's rest channels.</param>
    /// <param name="bindRelative">The historical self-contained policy; external clips instead retain absolute authored controls.</param>
    /// <remarks>External first keys define the selected pose and are never subtracted or replaced with the model bind pose.</remarks>
    private static void AttachAnimation(LegacyModelDocument document, ModelTrs[] rest, GrnClip clip,
        int[] trackOfBone, bool bindRelative)
    {
        var animation = new ModelSkeletalAnimation { Name = clip.Name, Duration = clip.Duration };
        for (var bone = 0; bone < rest.Length; bone++)
        {
            if (trackOfBone[bone] < 0)
            {
                continue;
            }

            var curves = clip.Tracks[trackOfBone[bone]];
            if (curves.Orientations.Count > 0)
            {
                var rotations = new Quaternion[curves.Orientations.Count];
                for (var k = 0; k < rotations.Length; k++)
                {
                    rotations[k] = bindRelative
                        ? BindRelativeRotation(rest[bone].Rotation, curves.Orientations[0], curves.Orientations[k])
                        : NormalizeOrIdentity(curves.Orientations[k]);
                }

                animation.Tracks.Add(new ModelBoneTrack(
                    bone, curves.OrientationTimes, null, rotations, null));
            }

            if (curves.Positions.Count > 0 && (!bindRelative || HasVectorMotion(curves.Positions)))
            {
                var translations = new Vector3[curves.Positions.Count];
                for (var k = 0; k < translations.Length; k++)
                {
                    translations[k] = bindRelative
                        ? rest[bone].Translation + (curves.Positions[k] - curves.Positions[0])
                        : curves.Positions[k];
                }

                animation.Tracks.Add(new ModelBoneTrack(
                    bone, curves.PositionTimes, translations, null, null));
            }

            AddScaleShearTrack(document, animation, curves, document.Skins[0].JointNodeIndices[bone]);
        }

        if (animation.Tracks.Count > 0 || animation.MatrixTracks.Count > 0)
        {
            document.SkeletalAnimations.Add(animation);
        }
    }

    /// <summary>Retains full scale/shear controls on the existing matrix child of an animated bone.</summary>
    /// <param name="document">The model receiving explicit unsupported-curve diagnostics.</param>
    /// <param name="animation">The clip receiving a native and exportable matrix track.</param>
    /// <param name="curves">Decoded controls and their independent source timeline.</param>
    /// <param name="matrixNode">The skin palette's raw scale/shear child, never its TRS parent.</param>
    /// <remarks>
    ///     Constants are exact regardless of degree. Nonconstant degree-zero and degree-one curves
    ///     use the existing next-knot matrix policies; higher-degree curves remain unsupported.
    ///     The Granny 1 degree-field interpretation is source-inferred, not a runtime parity claim.
    ///     Matrices are authored absolute scale/shear, unlike the bind-relative RT channels above.
    /// </remarks>
    private static void AddScaleShearTrack(
        LegacyModelDocument document, ModelSkeletalAnimation animation, GrnBoneCurves curves, int matrixNode)
    {
        var matrices = curves.ScaleShearMatrices;
        if (matrices.Count == 0)
            return;
        var first = matrices[0];
        var constant = matrices.All(matrix => matrix.Equals(first));
        if (!constant && curves.ScaleShearDegree > 1)
        {
            document.NativePreviewLimitations.Add(
                $"Granny 1 varying degree-{curves.ScaleShearDegree} scale/shear curve at node {matrixNode} is unsupported.");
            return;
        }
        animation.MatrixTracks.Add(new ModelMatrixTrack(
            matrixNode, curves.ScaleTimes, matrices,
            constant || curves.ScaleShearDegree == 0
                ? ModelKeyframeInterpolation.StepNext
                : ModelKeyframeInterpolation.Linear));
    }

    /// <summary>
    ///     Matches each bone to the track that animates it — the one whose first orientation is the bone's
    ///     bind. Quaternion magnitude is not rotation, so both sides are normalized; first translation
    ///     disambiguates the many identity-rotation helper bones. A global minimum-cost assignment avoids a
    ///     locally cheap pair consuming the only correct track for another bone.
    /// </summary>
    internal static int[] MatchTracksToBones(ModelTrs[] rest, IReadOnlyList<GrnBoneCurves> tracks)
    {
        if (rest.Length == 0 || tracks.Count != rest.Length)
        {
            return Enumerable.Repeat(-1, rest.Length).ToArray();
        }

        var lengths = rest.Select(static transform => transform.Translation.Length())
            .Where(static length => float.IsFinite(length) && length > 1e-5f)
            .Order()
            .ToArray();
        var positionScale = lengths.Length == 0 ? 1f : MathF.Max(1e-5f, lengths[lengths.Length / 2]);
        var inversePositionScaleSquared = 1d / ((double)positionScale * positionScale);

        var costs = new double[rest.Length, tracks.Count];
        for (var bone = 0; bone < rest.Length; bone++)
        {
            for (var track = 0; track < tracks.Count; track++)
            {
                var curves = tracks[track];
                var rotationCost = curves.Orientations.Count > 0
                    ? OrientationDistance(rest[bone].Rotation, curves.Orientations[0])
                    : MissingFingerprintCost;
                var positionCost = MissingFingerprintCost;
                if (curves.Positions.Count > 0)
                {
                    var firstPosition = curves.Positions[0];
                    var distance = IsFinite(rest[bone].Translation) && IsFinite(firstPosition)
                        ? Vector3.DistanceSquared(rest[bone].Translation, firstPosition)
                        : float.PositiveInfinity;
                    positionCost = float.IsFinite(distance)
                        ? Math.Min(InvalidMatchCost, distance * inversePositionScaleSquared)
                        : InvalidMatchCost;
                }

                costs[bone, track] = Math.Min(InvalidMatchCost, rotationCost + positionCost);
            }
        }

        return MinimumCostAssignment(costs);
    }

    private static int[] MinimumCostAssignment(double[,] costs)
    {
        var count = costs.GetLength(0);
        var rowPotential = new double[count + 1];
        var columnPotential = new double[count + 1];
        var rowOfColumn = new int[count + 1];
        var previousColumn = new int[count + 1];

        for (var row = 1; row <= count; row++)
        {
            rowOfColumn[0] = row;
            var column0 = 0;
            var minimum = Enumerable.Repeat(double.PositiveInfinity, count + 1).ToArray();
            var used = new bool[count + 1];
            do
            {
                used[column0] = true;
                var row0 = rowOfColumn[column0];
                var delta = double.PositiveInfinity;
                var column1 = 0;
                for (var column = 1; column <= count; column++)
                {
                    if (used[column])
                    {
                        continue;
                    }

                    var current = costs[row0 - 1, column - 1] - rowPotential[row0] - columnPotential[column];
                    if (current < minimum[column])
                    {
                        minimum[column] = current;
                        previousColumn[column] = column0;
                    }

                    if (minimum[column] < delta)
                    {
                        delta = minimum[column];
                        column1 = column;
                    }
                }

                for (var column = 0; column <= count; column++)
                {
                    if (used[column])
                    {
                        rowPotential[rowOfColumn[column]] += delta;
                        columnPotential[column] -= delta;
                    }
                    else
                    {
                        minimum[column] -= delta;
                    }
                }

                column0 = column1;
            } while (rowOfColumn[column0] != 0);

            do
            {
                var column1 = previousColumn[column0];
                rowOfColumn[column0] = rowOfColumn[column1];
                column0 = column1;
            } while (column0 != 0);
        }

        var result = new int[count];
        for (var column = 1; column <= count; column++)
        {
            result[rowOfColumn[column] - 1] = column - 1;
        }

        return result;
    }

    private static double OrientationDistance(Quaternion a, Quaternion b)
    {
        if (!IsFinite(a) || !IsFinite(b))
        {
            return 1d;
        }

        var length = Math.Sqrt(a.LengthSquared() * b.LengthSquared());
        if (!double.IsFinite(length) || length <= 1e-12d)
        {
            return 1d;
        }

        var dot = Math.Min(1d, Math.Abs(Quaternion.Dot(a, b)) / length);
        return 1d - dot;
    }

    /// <summary>
    ///     Applies a track's motion relative to its first key while preserving the bone's authored bind.
    ///     <see cref="Quaternion" /> multiplication reverses <see cref="Matrix4x4" /> row-vector order, so
    ///     the operands here correspond to matrix <c>bind * inverse(start) * current</c>.
    /// </summary>
    internal static Quaternion BindRelativeRotation(Quaternion bind, Quaternion start, Quaternion current)
    {
        return NormalizeOrIdentity(
            NormalizeOrIdentity(current) * Quaternion.Inverse(NormalizeOrIdentity(start)) *
            NormalizeOrIdentity(bind));
    }

    private static Quaternion NormalizeOrIdentity(Quaternion value)
    {
        return IsFinite(value) && value.LengthSquared() > 1e-12f ? Quaternion.Normalize(value) : Quaternion.Identity;
    }

    private static bool IsFinite(Quaternion value)
    {
        return float.IsFinite(value.X) && float.IsFinite(value.Y) &&
               float.IsFinite(value.Z) && float.IsFinite(value.W);
    }

    private static bool IsFinite(Vector3 value)
    {
        return float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    }

    private static bool IsFinite(Vector4 value)
    {
        return float.IsFinite(value.X) && float.IsFinite(value.Y) &&
               float.IsFinite(value.Z) && float.IsFinite(value.W);
    }

    private static bool HasVectorMotion(IReadOnlyList<Vector3> values)
    {
        for (var i = 1; i < values.Count; i++)
        {
            if (Vector3.DistanceSquared(values[0], values[i]) > 1e-10f)
            {
                return true;
            }
        }

        return false;
    }

    private static ModelMesh? BuildMesh(
        string name, GrannyRecord positions, GrannyRecord? normals,
        GrannyRecord? primaryTexCoords, GrannyRecord? secondaryTexCoords,
        GrannyRecord topology, GrannyRecord uvIndices,
        GrannyRecord? skin, int boneCount, IReadOnlyList<int> skinBones, int materialIndex)
    {
        var pos = positions.Payload.Span;
        var nrm = normals is not null ? normals.Payload.Span : default;
        var idx = topology.Payload.Span;
        var e06 = uvIndices.Payload.Span;

        var positionCount = pos.Length / Vec3Stride;
        var normalCount = nrm.Length / Vec3Stride;
        var topologyCapacity = idx.Length / 24;
        var declaredTriangles = e06.Length >= UvHeader ? LittleEndian.U32(e06, 0) : 0;
        var uvBytes = e06.Length >= UvHeader ? e06.Length - UvHeader : 0;
        var uvEntryStride = declaredTriangles > 0 && declaredTriangles <= int.MaxValue &&
                            uvBytes % declaredTriangles == 0
            ? uvBytes / (int)declaredTriangles
            : 0;
        if (uvEntryStride is not (NoUvEntryStride or SingleUvEntryStride or DualUvEntryStride))
        {
            uvEntryStride = 0;
        }

        var realTriangles = uvEntryStride == 0 ? 0 : (int)declaredTriangles;
        var texCoords = uvEntryStride == DualUvEntryStride ? secondaryTexCoords : primaryTexCoords;
        var uv = texCoords is not null ? texCoords.Payload.Span : default;
        var uvCount = uv.Length >= UvHeader ? (uv.Length - UvHeader) / UvStride : 0;
        if (positionCount == 0 || realTriangles == 0 || realTriangles > topologyCapacity)
        {
            return null;
        }

        var bindings = ParseSkin(skin, positionCount, boneCount, skinBones);

        var map = new Dictionary<(int RenderVertex, int Uv), int>();
        var vertices = new List<ModelVertex>();
        var vertexSkins = new List<ModelVertexSkin>();
        var indices = new List<int>();

        for (var i = 0; i < realTriangles; i++)
        {
            var triangle = new int[3];
            var ok = true;
            for (var j = 0; j < 3; j++)
            {
                // Each real-triangle corner names both a deformable position (the even index) and a render
                // vertex (the odd, partner index). Position drives the skin; the render vertex carries the
                // normal, one per render vertex in 0802 — there are more render vertices than positions
                // (hard edges and UV seams split a position into several), so a normal read by position
                // index is the wrong one, which shades the model as a mass of black facets.
                var position = (int)LittleEndian.U32(idx, i * 24 + j * 4);
                var renderVertex = (int)LittleEndian.U32(idx, i * 24 + 12 + j * 4);
                // Four models interleave a second UV channel per corner:
                // {sequence, uv0[0], uv1[0], uv0[1], uv1[1], uv0[2], uv1[2]}. The second channel
                // is the normalized texture-atlas UV; the first is auxiliary/projected data.
                var texel = -1;
                if (uvEntryStride != NoUvEntryStride)
                {
                    var uvCornerStride = uvEntryStride == DualUvEntryStride ? 8 : 4;
                    var uvChannelOffset = uvEntryStride == DualUvEntryStride ? 4 : 0;
                    texel = (int)LittleEndian.U32(
                        e06, UvHeader + i * uvEntryStride + 4 + uvChannelOffset + j * uvCornerStride);
                }

                if ((uint)position >= (uint)positionCount)
                {
                    ok = false;
                    break;
                }

                if (!map.TryGetValue((renderVertex, texel), out var vertex))
                {
                    vertex = vertices.Count;
                    map[(renderVertex, texel)] = vertex;
                    vertices.Add(new ModelVertex(
                        Vec3(pos, position * Vec3Stride),
                        (uint)renderVertex < (uint)normalCount
                            ? Vec3(nrm, renderVertex * Vec3Stride)
                            : Vector3.UnitZ,
                        Vector4.One,
                        (uint)texel < (uint)uvCount
                            ? Vec2(uv, UvHeader + texel * UvStride)
                            : Vector2.Zero));
                    vertexSkins.Add(bindings[position]);
                }

                triangle[j] = vertex;
            }

            if (ok)
            {
                indices.Add(triangle[0]);
                indices.Add(triangle[1]);
                indices.Add(triangle[2]);
            }
        }

        if (indices.Count == 0)
        {
            return null;
        }

        var mesh = new ModelMesh { Name = name };
        mesh.Primitives.Add(new ModelPrimitive
        {
            Name = name,
            MaterialIndex = materialIndex,
            Vertices = [.. vertices],
            Indices = [.. indices],
            VertexSkin = vertexSkins
        });
        return mesh;
    }

    /// <summary>
    ///     The <c>0c0a</c> array is the skin's bone palette. Its first word names a <c>0506</c> bone;
    ///     <c>0702</c> influences address slots in this array rather than bones directly. Its owning
    ///     <c>0c03.word0</c> is a one-based <c>0601</c> geometry reference, not model-mesh order.
    /// </summary>
    internal static int[] ReadSkinBonePalette(GrannySection body, int geometryId, int boneCount)
    {
        for (var index = 0; index < body.Records.Count; index++)
        {
            var record = body.Records[index];
            if (record.Code == SkinBoneGroup && record.Payload.Length >= 4 &&
                LittleEndian.U32(record.Payload.Span, 0) == (uint)geometryId)
            {
                return DecodeSkinBonePalette(body.Subtree(index).Where(static child => child.Code == SkinBone),
                    boneCount);
            }
        }

        return [];
    }

    internal static int[] DecodeSkinBonePalette(IEnumerable<GrannyRecord> records, int boneCount)
    {
        return records.Select(record =>
        {
            if (record.Payload.Length < 4)
            {
                return -1;
            }

            var bone = (int)LittleEndian.U32(record.Payload.Span, 0);
            return (uint)bone < (uint)boneCount ? bone : -1;
        }).ToArray();
    }

    /// <summary>
    ///     Parses the per-position skin bindings — <c>0702</c> is
    ///     <c>
    ///         {count, maxPaletteSlot,
    ///         maxInfluences}
    ///     </c>
    ///     , then an influence count and that many <c>{paletteSlot, weight}</c> pairs
    ///     per position. glTF permits four influences, so the strongest four are retained and normalized;
    ///     an explicitly unweighted vertex is attached to the identity root instead of emitting an invalid
    ///     zero-sum binding.
    /// </summary>
    internal static ModelVertexSkin[] ParseSkin(
        GrannyRecord? skin, int positionCount, int boneCount, IReadOnlyList<int>? bonePalette = null)
    {
        var bindings = new ModelVertexSkin[positionCount];
        var fallbackBone = skin is not null && skin.Payload.Length >= 12 &&
                           LittleEndian.U32(skin.Payload.Span, 0) == 0
            ? MapSkinBone(0, boneCount, bonePalette)
            : 0;
        Array.Fill(bindings, new ModelVertexSkin(
            new Vector4(fallbackBone, 0, 0, 0), new Vector4(1, 0, 0, 0)));
        if (skin is null || skin.Payload.Length < 12)
        {
            return bindings;
        }

        var span = skin.Payload.Span;
        var offset = 12;
        Span<float> joints = stackalloc float[4];
        Span<float> weights = stackalloc float[4];
        for (var v = 0; v < positionCount; v++)
        {
            if (offset + 4 > span.Length)
            {
                break;
            }

            var influences = LittleEndian.U32(span, offset);
            offset += 4;
            if (influences > (uint)((span.Length - offset) / 8))
            {
                break;
            }

            var decoded = new List<(int Bone, float Weight)>((int)Math.Min(influences, 8u));
            for (var k = 0u; k < influences; k++)
            {
                var paletteSlot = (int)LittleEndian.U32(span, offset);
                var weight = LittleEndian.F32(span, offset + 4);
                offset += 8;
                if (float.IsFinite(weight) && weight > 0f)
                {
                    var bone = MapSkinBone(paletteSlot, boneCount, bonePalette);
                    decoded.Add((bone, weight));
                }
            }

            var complete = decoded
                .GroupBy(static influence => influence.Bone)
                .Select(static group => (Bone: group.Key, Weight: group.Sum(static influence => influence.Weight)))
                .Where(static influence => float.IsFinite(influence.Weight) && influence.Weight > 0f)
                .ToArray();
            var strongest = complete
                .OrderByDescending(static influence => influence.Weight)
                .Take(4)
                .ToArray();
            var total = strongest.Sum(static influence => influence.Weight);
            if (!float.IsFinite(total) || total <= 1e-8f)
            {
                continue;
            }

            joints.Clear();
            weights.Clear();
            for (var k = 0; k < strongest.Length; k++)
            {
                joints[k] = strongest[k].Bone;
                weights[k] = strongest[k].Weight / total;
            }

            bindings[v] = new ModelVertexSkin(
                new Vector4(joints[0], joints[1], joints[2], joints[3]),
                new Vector4(weights[0], weights[1], weights[2], weights[3]))
            {
                AllInfluences = complete.Length > 4 ? CompleteInfluences(complete) : null
            };
        }

        return bindings;
    }

    /// <summary>Normalizes the complete mapped binding before the legacy exporter selects four joints.</summary>
    /// <param name="influences">All finite positive, merged palette entries in first-occurrence order.</param>
    /// <returns>An owned read-only binding whose full weight sum is one.</returns>
    private static System.Collections.ObjectModel.ReadOnlyCollection<ModelVertexInfluence> CompleteInfluences(
        (int Bone, float Weight)[] influences)
    {
        var total = influences.Sum(static influence => (double)influence.Weight);
        return Array.AsReadOnly(influences.Select(influence =>
            new ModelVertexInfluence(influence.Bone, (float)(influence.Weight / total))).ToArray());
    }

    private static int MapSkinBone(int paletteSlot, int boneCount, IReadOnlyList<int>? bonePalette)
    {
        if (bonePalette is { Count: > 0 })
        {
            return (uint)paletteSlot < (uint)bonePalette.Count &&
                   (uint)bonePalette[paletteSlot] < (uint)boneCount
                ? bonePalette[paletteSlot]
                : 0;
        }

        return (uint)paletteSlot < (uint)boneCount ? paletteSlot : 0;
    }

    private static Vector3 Vec3(ReadOnlySpan<byte> span, int offset)
    {
        return new Vector3(LittleEndian.F32(span, offset), LittleEndian.F32(span, offset + 4),
            LittleEndian.F32(span, offset + 8));
    }


    private static Vector2 Vec2(ReadOnlySpan<byte> span, int offset)
    {
        return new Vector2(LittleEndian.F32(span, offset), LittleEndian.F32(span, offset + 4));
    }

    private sealed record ModelSources(
        MeshSource[] Meshes,
        MaterialSource[] Materials,
        TextureSource[] Textures);

    private sealed record MeshSource(
        int MeshId,
        GrannyRecord PositionRecord,
        GrannyRecord? NormalRecord,
        GrannyRecord? PrimaryTexCoordRecord,
        GrannyRecord? SecondaryTexCoordRecord,
        GrannyRecord TopologyRecord,
        GrannyRecord UvIndexRecord,
        GrannyRecord SkinRecord,
        int[] SkinBones,
        int MaterialIndex);

    private sealed record MaterialSource(Vector4 BaseColor, int? TextureSlot);

    private sealed record TextureSource(string? FileName, GrannyRecord[] PixelRecords);
}
