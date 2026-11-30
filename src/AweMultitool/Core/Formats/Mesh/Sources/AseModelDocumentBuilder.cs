// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Mesh.Ase;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Copies parsed ASE data into Shared source contracts without welding, basis conversion or name merging.</summary>
/// <remarks>The reader owns revision admission and an independent raw-source census. This builder cannot recover
/// information omitted by a legacy parser. Unit policy and texture resolution are supplied by the caller.</remarks>
public static class AseModelDocumentBuilder
{
    /// <summary>Bounds retained geometry and morph-weight payload before allocating expanded corner data.</summary>
    public const long MaximumGeometryBytes = 512L * 1024 * 1024;

    /// <summary>Builds an independently owned document and source-index maps from immutable borrowed parser input.</summary>
    /// <param name="scene">The parsed scene; its arrays and object order are never changed.</param>
    /// <param name="units">The caller's explicit physical-unit declaration, including unknown inspection units.</param>
    /// <param name="resolveTexture">Optional resolver returning exact bindings into the supplied image and sampler lists.</param>
    /// <param name="images">Prepared immutable images; no bitmap is resolved by its basename here.</param>
    /// <param name="samplers">Prepared immutable sampler policies, retained in their supplied order.</param>
    /// <param name="cancellationToken">Cancels conversion without changing any source array or publishing a partial document.</param>
    /// <returns>The source-coordinate document and its exact object, primitive and material maps.</returns>
    /// <exception cref="InvalidDataException">Geometry, timing, material references or frame topology are inconsistent.</exception>
    /// <exception cref="NotSupportedException">Animated UVs or the retained-payload budget cannot be represented by this adapter.</exception>
    public static AseModelDocumentBuildResult Build(AseScene scene, SceneUnits units,
        Func<AseMaterial, SceneTextureBinding?>? resolveTexture = null,
        IReadOnlyList<SceneImage>? images = null, IReadOnlyList<SceneSampler>? samplers = null,
        CancellationToken cancellationToken = default) =>
        Build(scene, units, null, resolveTexture, images, samplers, cancellationToken);

    /// <summary>Builds source geometry with optional timing whose authored field presence was verified by the strict reader.</summary>
    /// <param name="scene">Borrowed parsed source values, including legacy fallback values when tags were absent.</param>
    /// <param name="units">The caller's explicit source-unit declaration.</param>
    /// <param name="timing">Optional independently proven metadata; null does not promote parser defaults to authored FPS.</param>
    /// <param name="resolveTexture">The existing exact texture-binding resolver.</param>
    /// <param name="images">The prepared immutable image domain.</param>
    /// <param name="samplers">The existing sampler declarations.</param>
    /// <param name="cancellationToken">Cancels validation and source conversion.</param>
    /// <returns>The original source geometry and animation tracks with metadata attached only to an existing clip.</returns>
    /// <remarks>Timing metadata does not remap keys or create clocks, frames, or clips. Legacy callers use the
    /// public overload and retain their prior metadata-free behavior.</remarks>
    internal static AseModelDocumentBuildResult Build(AseScene scene, SceneUnits units, SceneAnimationTiming? timing,
        Func<AseMaterial, SceneTextureBinding?>? resolveTexture, IReadOnlyList<SceneImage>? images,
        IReadOnlyList<SceneSampler>? samplers, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(units);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateBudget(scene, cancellationToken);
        if (scene.FrameSpeed <= 0 || scene.TicksPerFrame <= 0 || scene.LastFrame < scene.FirstFrame)
            throw new InvalidDataException("ASE scene timing requires positive rates and an ordered frame range.");

        var native = new List<SceneNativeState>();
        var materials = new List<SceneMaterial>();
        var materialMaps = new List<AseModelMaterialMapping>();
        var materialIndices = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < scene.Materials.Count; index++)
            AddMaterial(scene.Materials[index], [index], materials, materialMaps, materialIndices, native,
                resolveTexture, cancellationToken);

        long origin = (long)scene.FirstFrame * scene.TicksPerFrame;
        foreach (var obj in scene.Objects)
            foreach (var frame in obj.Frames)
                origin = Math.Min(origin, frame.TimeValue);
        var ticksPerSecond = (double)scene.FrameSpeed * scene.TicksPerFrame;
        native.Add(new SceneNativeState(new(SceneElementKind.Document), "awt.ase.scene", 1,
            new JsonObject
            {
                ["revision"] = scene.Revision,
                ["firstFrame"] = scene.FirstFrame,
                ["lastFrame"] = scene.LastFrame,
                ["frameSpeed"] = scene.FrameSpeed,
                ["ticksPerFrame"] = scene.TicksPerFrame,
                ["presentationOriginTicks"] = origin,
                ["timingEvidence"] = "Parser declarations; the source reader establishes which tags were authored.",
                ["interpolation"] = "Linear interpolation is an explicit preview assumption, not an ASE interpolation declaration.",
                ["lighting"] = "Unlit diffuse preview is an application convention; skipped ASE material declarations require independent admission.",
                ["parserBoundary"] = "Source coverage and whole-source native retention are the reader's responsibility."
            }.ToJsonString()));

        var nodes = new List<SceneNode>();
        var meshes = new List<SceneMesh>();
        var objectMaps = new List<AseModelObjectMapping>();
        var tracks = new List<SceneMorphTrack>();
        for (var objectIndex = 0; objectIndex < scene.Objects.Count; objectIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var obj = scene.Objects[objectIndex];
            ValidateObject(obj, scene.Materials, cancellationToken);
            var target = new SceneElementRef(SceneElementKind.Node, objectIndex);
            native.Add(new SceneNativeState(target, "awt.ase.object", 1, new JsonObject
            {
                ["objectIndex"] = objectIndex,
                ["materialRef"] = obj.MaterialRef,
                ["nodeTransform"] = Matrix(obj.NodeTransform),
                ["transformUse"] = "Reference only: ASE mesh vertices already contain world-space positions.",
                ["frameTicks"] = Integers(obj.Frames.Select(frame => frame.TimeValue))
            }.ToJsonString()));

            int? meshIndex = null;
            var runs = new List<AseModelPrimitiveMapping>();
            if (obj.Frames.Count > 0 && obj.Frames[0].Faces.Length > 0)
            {
                meshIndex = meshes.Count;
                var frame = obj.Frames[0];
                SceneAttributeStream[] pointAttributes = [VectorAttribute(
                    "ase.points", "ase.source-position", SceneAttributeDomain.Point, frame.Vertices)];
                var primitives = new List<ScenePrimitive>();
                for (var start = 0; start < frame.Faces.Length;)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var end = start + 1;
                    while (end < frame.Faces.Length && frame.Faces[end].MaterialId == frame.Faces[start].MaterialId)
                        end++;
                    var materialIndex = ResolveMaterial(scene.Materials, obj.MaterialRef,
                        frame.Faces[start].MaterialId, materialIndices);
                    runs.Add(new(primitives.Count, start, end - start, frame.Faces[start].MaterialId, materialIndex));
                    primitives.Add(BuildPrimitive(obj, start, end - start, materialIndex, pointAttributes,
                        cancellationToken));
                    start = end;
                }
                var defaults = new float[obj.Frames.Count];
                defaults[0] = 1;
                meshes.Add(new SceneMesh(obj.Name, primitives, morphWeights: defaults));
                if (obj.Frames.Count > 1)
                    tracks.Add(BuildTrack(objectIndex, obj.Frames, origin, ticksPerSecond));
            }

            for (var frameIndex = 0; frameIndex < obj.Frames.Count; frameIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var frame = obj.Frames[frameIndex];
                native.Add(new SceneNativeState(target, "awt.ase.frame", 1, new JsonObject
                {
                    ["frameIndex"] = frameIndex,
                    ["timeValue"] = frame.TimeValue,
                    ["vertexCount"] = frame.Vertices.Length,
                    ["faceCount"] = frame.Faces.Length,
                    ["textureVertexCount"] = frame.TexCoords.Length,
                    ["textureFaceCount"] = frame.TexFaces.Length,
                    ["hasRawTextureCoordinates"] = frame.SourceTexCoords.Length > 0,
                    ["hasAuthoredFaceNormals"] = frame.FaceNormals.Length > 0,
                    ["cornerNormalReferenceCount"] = frame.CornerNormalVertexIndices.Length,
                    ["textureCoordinateInterpretation"] = "TexCoords is the parser's portable (u,1-v) form; SourceTexCoords retains original UVW when supplied.",
                    ["rawPointPayload"] = "Little-endian float32 XYZ in original point order, including unused points.",
                    ["normalMorphInterpretation"] = "Typed normal deltas subtract the base float32 normal. Exact original normals are retained independently."
                }.ToJsonString(), rawBytes: Encode(frame.Vertices)));
                AddFrameVectors(native, target, "awt.ase.frame.corner-normals", frameIndex, frame.CornerNormals);
                AddFrameVectors(native, target, "awt.ase.frame.face-normals", frameIndex, frame.FaceNormals);
                AddFrameVectors(native, target, "awt.ase.frame.uvw", frameIndex, frame.SourceTexCoords);
                if (frame.CornerNormalVertexIndices.Length > 0)
                    native.Add(new SceneNativeState(target, "awt.ase.frame.normal-point-indices", 1,
                        new JsonObject { ["frameIndex"] = frameIndex, ["encoding"] = "int32-le" }.ToJsonString(),
                        rawBytes: Encode(frame.CornerNormalVertexIndices)));
            }
            nodes.Add(new SceneNode(obj.Name, Matrix4x4.Identity, meshIndex: meshIndex));
            objectMaps.Add(new(objectIndex, objectIndex, meshIndex, runs));
        }

        SceneAnimation[] animations = tracks.Count == 0 ? [] :
        [new SceneAnimation(scene.Name, tracks, extrasJson: new JsonObject
        {
            ["sourceTicksPerSecond"] = ticksPerSecond, ["sourceOriginTicks"] = origin,
            ["interpolationProvenance"] = "Assumed", ["interpolation"] = "Linear between authored mesh snapshots."
        }.ToJsonString(), timing: timing)];
        var document = new ModelDocument("ase", scene.Name,
            [new SceneDefinition(scene.Name, Enumerable.Range(0, nodes.Count))], nodes, meshes,
            materials, images, samplers, animations, sourceIdentity: scene.SourceIdentity,
            units: units, sourceBasis: new SceneSourceBasis(Vector3.UnitZ, Vector3.UnitY,
                SceneHandedness.RightHanded, provenance: SceneValueProvenance.ReverseEngineered,
                evidence: "AseSceneBuilder.ToGltf maps (x,y,z) to (x,z,-y): source +Z is up and +Y maps to presentation -Z. This reader leaves source coordinates unchanged."),
            nativeStates: native);
        SceneValidation.ValidateStructure(document, cancellationToken);
        return new(document, objectMaps, materialMaps);
    }

    /// <summary>Copies a material occurrence before its children and retains original unclamped scalars.</summary>
    private static void AddMaterial(AseMaterial material, int[] path, List<SceneMaterial> materials,
        List<AseModelMaterialMapping> maps, Dictionary<string, int> indices, List<SceneNativeState> native,
        Func<AseMaterial, SceneTextureBinding?>? resolveTexture, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (path.Length > 64) throw new InvalidDataException("ASE submaterial nesting exceeds 64 levels.");
        var index = materials.Count;
        indices.Add(string.Join('/', path), index);
        maps.Add(new(path, index));
        var binding = resolveTexture?.Invoke(material);
        var multiply = new SceneBlendEquation(
            new SceneBlendTerm(Vector4.Zero, Vector4.One, SceneBlendInput.DestinationColor),
            SceneBlendTerm.Zero, clamp: false);
        SceneTextureLayer[] layers = binding is { } texture ?
        [new(SceneTextureLayerRole.BaseColor, texture, SceneTextureSwizzle.Identity, multiply, multiply,
            Vector4.One, Vector4.One)] : [];
        var source = new SceneMaterialSource(new Vector4(material.Diffuse, 1f - material.Transparency),
            true, SceneLightingModel.Lambert, layers);
        materials.Add(SceneMaterial.FromSource(material.Name, source));
        native.Add(new SceneNativeState(new(SceneElementKind.Material, index), "awt.ase.material", 1,
            new JsonObject
            {
                ["sourcePath"] = Integers(path),
                ["diffuse"] = Vector(material.Diffuse),
                ["transparency"] = material.Transparency,
                ["diffuseBitmap"] = material.DiffuseBitmap,
                ["submaterialCount"] = material.SubMaterials.Count,
                ["opacityInterpretation"] = "1 minus original ASE transparency; original scalar remains above."
            }.ToJsonString()));
        for (var child = 0; child < material.SubMaterials.Count; child++)
            AddMaterial(material.SubMaterials[child], [.. path, child], materials, maps, indices, native,
                resolveTexture, cancellationToken);
    }

    /// <summary>Resolves exact material-list ordinals without the legacy out-of-range submaterial fallback.</summary>
    private static int? ResolveMaterial(IReadOnlyList<AseMaterial> materials, int materialRef, int materialId,
        Dictionary<string, int> indices)
    {
        if (materialRef == -1) return null;
        var material = materials[materialRef];
        if (material.SubMaterials.Count == 0) return indices[materialRef.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        if ((uint)materialId >= (uint)material.SubMaterials.Count)
            throw new InvalidDataException("ASE face references an unavailable submaterial.");
        if (material.SubMaterials[materialId].SubMaterials.Count > 0)
            throw new NotSupportedException("An ASE face does not provide a second nested submaterial selector.");
        return indices[$"{materialRef}/{materialId}"];
    }

    /// <summary>Splits corners only to retain differing normal and texture references, never by comparing positions.</summary>
    private static ScenePrimitive BuildPrimitive(AseGeometryObject obj, int firstFace, int faceCount,
        int? materialIndex, IReadOnlyList<SceneAttributeStream> pointAttributes, CancellationToken cancellationToken)
    {
        var rest = obj.Frames[0];
        var cornerCount = checked(faceCount * 3);
        var vertices = new SceneVertex[cornerCount];
        var points = new int[cornerCount];
        var textureIndices = new int[cornerCount];
        var sourceMaterials = new int[faceCount];
        var sourceFaces = new int[faceCount];
        var hasNormals = rest.CornerNormals.Length > 0;
        for (var faceIndex = 0; faceIndex < faceCount; faceIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourceFace = firstFace + faceIndex;
            var face = rest.Faces[sourceFace];
            sourceMaterials[faceIndex] = face.MaterialId;
            sourceFaces[faceIndex] = sourceFace;
            for (var corner = 0; corner < 3; corner++)
            {
                var index = faceIndex * 3 + corner;
                var point = Corner(face, corner);
                var textureIndex = rest.TexFaces.Length == 0 ? -1 : Corner(rest.TexFaces[sourceFace], corner);
                points[index] = point;
                textureIndices[index] = textureIndex;
                vertices[index] = new(rest.Vertices[point], hasNormals ? rest.CornerNormals[NormalIndex(rest, sourceFace, corner)] : Vector3.Zero,
                    Vector4.One, textureIndex < 0 ? Vector2.Zero : rest.TexCoords[textureIndex]);
            }
        }
        var targets = new List<SceneMorphTarget>();
        var attributes = new List<SceneAttributeStream>(pointAttributes)
        {
            IntegerAttribute("ase.face-index", "ase.source-face-index", SceneAttributeDomain.Face, sourceFaces),
            IntegerAttribute("ase.material-id", "ase.source-material-id", SceneAttributeDomain.Face, sourceMaterials),
            IntegerAttribute("ase.texture-index", "ase.source-texture-index", SceneAttributeDomain.FaceCorner, textureIndices)
        };
        for (var frameIndex = 0; frameIndex < obj.Frames.Count; frameIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var frame = obj.Frames[frameIndex];
            var positions = new Vector3[cornerCount];
            var deltas = hasNormals ? new Vector3[cornerCount] : null;
            var normals = hasNormals ? new Vector3[cornerCount] : null;
            for (var corner = 0; corner < cornerCount; corner++)
            {
                if ((corner & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
                positions[corner] = frame.Vertices[points[corner]];
                if (normals is not null && deltas is not null)
                {
                    normals[corner] = frame.CornerNormals[NormalIndex(frame, firstFace + corner / 3, corner % 3)];
                    deltas[corner] = normals[corner] - vertices[corner].Normal;
                }
            }
            targets.Add(new SceneMorphTarget($"frame-{frameIndex}", [], deltas, absolutePositions: positions));
            if (frameIndex == 0 && normals is not null)
                attributes.Add(VectorAttribute($"ase.frame.{frameIndex}.normals", "ase.source-corner-normal",
                    SceneAttributeDomain.FaceCorner, normals));
            if (frameIndex == 0 && frame.FaceNormals.Length > 0)
                attributes.Add(VectorAttribute($"ase.frame.{frameIndex}.face-normals", "ase.source-face-normal",
                    SceneAttributeDomain.Face, frame.FaceNormals.AsSpan(firstFace, faceCount)));
            if (frameIndex == 0 && frame.CornerNormalVertexIndices.Length > 0)
                attributes.Add(IntegerAttribute($"ase.frame.{frameIndex}.normal-vertex-indices", "ase.source-normal-vertex-index",
                    SceneAttributeDomain.FaceCorner, points));
            if (frameIndex == 0 && frame.SourceTexCoords.Length > 0 && frame.TexFaces.Length > 0)
            {
                var rawUv = new Vector3[cornerCount];
                for (var corner = 0; corner < cornerCount; corner++)
                    rawUv[corner] = frame.SourceTexCoords[textureIndices[corner]];
                attributes.Add(VectorAttribute($"ase.frame.{frameIndex}.uvw", "ase.source-texture-coordinate",
                    SceneAttributeDomain.FaceCorner, rawUv));
            }
        }
        return new ScenePrimitive(obj.Name, vertices, Enumerable.Range(0, cornerCount), materialIndex,
            morphTargets: targets, normalMode: hasNormals ? SceneNormalMode.Vertex : SceneNormalMode.Flat)
        {
            PointIndices = new ScenePointIndices(rest.Vertices.Length, points),
            Faces = new SceneFaceList(Enumerable.Repeat(3, faceCount), Enumerable.Range(0, cornerCount)),
            Attributes = attributes,
            NormalProvenance = new(hasNormals ? SceneNormalProvenanceKind.Authored : SceneNormalProvenanceKind.Flat)
        };
    }

    /// <summary>Retains authored tick order as one-hot absolute-target samples with explicitly assumed interpolation.</summary>
    private static SceneMorphTrack BuildTrack(int nodeIndex, IReadOnlyList<AseMeshFrame> frames,
        long origin, double ticksPerSecond)
    {
        var times = new float[frames.Count];
        var weights = new float[checked(frames.Count * frames.Count)];
        for (var index = 0; index < frames.Count; index++)
        {
            times[index] = (float)((frames[index].TimeValue - origin) / ticksPerSecond);
            if (!float.IsFinite(times[index]) || times[index] < 0 || index > 0 && times[index] <= times[index - 1])
                throw new NotSupportedException("ASE tick values do not retain distinct ordered presentation times in float seconds.");
            weights[index * frames.Count + index] = 1;
        }
        return new SceneMorphTrack(nodeIndex, frames.Count, times, weights, SceneInterpolation.Linear);
    }

    /// <summary>Rejects mismatched frame topology and changing UV domains without repairing or sorting snapshots.</summary>
    private static void ValidateObject(AseGeometryObject obj, IReadOnlyList<AseMaterial> materials,
        CancellationToken cancellationToken)
    {
        if (obj.MaterialRef < -1 || obj.MaterialRef >= materials.Count)
            throw new InvalidDataException("ASE object references an unavailable material.");
        for (var frameIndex = 0; frameIndex < obj.Frames.Count; frameIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var frame = obj.Frames[frameIndex];
            var rest = obj.Frames[0];
            if (frameIndex > 0 && frame.TimeValue <= obj.Frames[frameIndex - 1].TimeValue)
                throw new InvalidDataException("ASE mesh snapshots require strictly increasing authored ticks; no sorting is performed.");
            if (frame.Vertices.Length != rest.Vertices.Length || !frame.Faces.AsSpan().SequenceEqual(rest.Faces))
                throw new InvalidDataException("ASE animation changes point count, triangle topology or face material identity.");
            if (frame.CornerNormals.Length != 0 && frame.CornerNormals.Length != checked(frame.Faces.Length * 3) ||
                (frame.CornerNormals.Length == 0) != (rest.CornerNormals.Length == 0) ||
                frame.FaceNormals.Length != 0 && frame.FaceNormals.Length != frame.Faces.Length ||
                frame.CornerNormalVertexIndices.Length != 0 && frame.CornerNormalVertexIndices.Length != frame.CornerNormals.Length)
                throw new InvalidDataException("ASE normal arrays do not match their authored face and corner domains.");
            if (frame.TexFaces.Length != 0 && frame.TexFaces.Length != frame.Faces.Length ||
                frame.SourceTexCoords.Length != 0 && frame.SourceTexCoords.Length != frame.TexCoords.Length)
                throw new InvalidDataException("ASE texture arrays do not match their authored domains.");
            if (frameIndex > 0 && (!frame.TexFaces.AsSpan().SequenceEqual(rest.TexFaces) ||
                !frame.TexCoords.AsSpan().SequenceEqual(rest.TexCoords) ||
                !frame.SourceTexCoords.AsSpan().SequenceEqual(rest.SourceTexCoords)))
                throw new NotSupportedException("ASE animated texture coordinates require a separate UV animation adapter.");
            for (var faceIndex = 0; faceIndex < frame.Faces.Length; faceIndex++)
            {
                if ((faceIndex & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
                for (var corner = 0; corner < 3; corner++)
                {
                    var point = Corner(frame.Faces[faceIndex], corner);
                    if ((uint)point >= (uint)frame.Vertices.Length)
                        throw new InvalidDataException("ASE triangle references an unavailable point.");
                    if (frame.TexFaces.Length > 0 && (uint)Corner(frame.TexFaces[faceIndex], corner) >= (uint)frame.TexCoords.Length)
                        throw new InvalidDataException("ASE triangle references an unavailable texture coordinate.");
                    if (frame.CornerNormalVertexIndices.Length > 0)
                        _ = NormalIndex(frame, faceIndex, corner);
                }
            }
        }
    }

    /// <summary>Estimates retained expanded payload and rejects excessive domains before any geometry allocation.</summary>
    private static void ValidateBudget(AseScene scene, CancellationToken cancellationToken)
    {
        long bytes = 0;
        foreach (var frames in scene.Objects.Select(static obj => obj.Frames))
        {
            cancellationToken.ThrowIfCancellationRequested();
            bytes = checked(bytes + 4L * frames.Count * frames.Count);
            foreach (var frame in frames)
            {
                bytes = checked(bytes + 12L * frame.Vertices.Length + 240L * frame.Faces.Length);
                if (bytes > MaximumGeometryBytes)
                    throw new NotSupportedException("ASE expanded source geometry exceeds the 512 MiB retained payload budget.");
            }
        }
    }

    /// <summary>Returns the ordered point reference from one triangle corner.</summary>
    private static int Corner(AseFace face, int corner) => corner switch { 0 => face.A, 1 => face.B, _ => face.C };

    /// <summary>Returns the ordered texture reference from one triangle corner.</summary>
    private static int Corner(AseTextureFace face, int corner) => corner switch { 0 => face.A, 1 => face.B, _ => face.C };

    /// <summary>Matches normal declarations to face points, retaining occurrence order when a face repeats a point.</summary>
    /// <remarks>ASE normal records need not appear in ABC order. The full original sequence remains in native state.</remarks>
    private static int NormalIndex(AseMeshFrame frame, int faceIndex, int corner)
    {
        if (frame.CornerNormalVertexIndices.Length == 0) return faceIndex * 3 + corner;
        var face = frame.Faces[faceIndex];
        var point = Corner(face, corner);
        var occurrence = 0;
        for (var previous = 0; previous < corner; previous++)
            if (Corner(face, previous) == point) occurrence++;
        for (var sourceCorner = 0; sourceCorner < 3; sourceCorner++)
        {
            var index = faceIndex * 3 + sourceCorner;
            if (frame.CornerNormalVertexIndices[index] == point && occurrence-- == 0) return index;
        }
        throw new InvalidDataException("ASE authored normal references do not match the face's point occurrences.");
    }

    /// <summary>Copies exact float32 vector bits into a typed source attribute.</summary>
    private static SceneAttributeStream VectorAttribute(string name, string semantic, SceneAttributeDomain domain,
        ReadOnlySpan<Vector3> values) => new(name, semantic, domain, SceneAttributeComponentType.Float32, 3,
            values.Length, Encode(values));

    /// <summary>Copies exact int32 references into a typed source attribute.</summary>
    private static SceneAttributeStream IntegerAttribute(string name, string semantic, SceneAttributeDomain domain,
        ReadOnlySpan<int> values) => new(name, semantic, domain, SceneAttributeComponentType.Int32, 1,
            values.Length, Encode(values));

    /// <summary>Copies integer references into explicitly little-endian native storage.</summary>
    private static byte[] Encode(ReadOnlySpan<int> values)
    {
        var bytes = new byte[checked(values.Length * 4)];
        for (var index = 0; index < values.Length; index++)
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(index * 4), values[index]);
        return bytes;
    }

    /// <summary>Encodes vectors without coordinate changes and rejects nonfinite source components.</summary>
    private static byte[] Encode(ReadOnlySpan<Vector3> values)
    {
        var bytes = new byte[checked(values.Length * 12)];
        for (var index = 0; index < values.Length; index++)
        {
            var value = values[index];
            if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
                throw new InvalidDataException("ASE source vectors must be finite.");
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(index * 12), value.X);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(index * 12 + 4), value.Y);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(index * 12 + 8), value.Z);
        }
        return bytes;
    }

    /// <summary>Retains one complete source vector table without assigning unused rows to a false geometry domain.</summary>
    private static void AddFrameVectors(List<SceneNativeState> native, SceneElementRef target, string kind,
        int frameIndex, ReadOnlySpan<Vector3> values)
    {
        if (values.Length == 0) return;
        native.Add(new SceneNativeState(target, kind, 1, new JsonObject
        {
            ["frameIndex"] = frameIndex,
            ["count"] = values.Length,
            ["encoding"] = "float32-le-xyz"
        }.ToJsonString(), rawBytes: Encode(values)));
    }

    /// <summary>Creates source-index JSON without reflection-based serialization or mutable shared nodes.</summary>
    private static JsonArray Integers(IEnumerable<int> values) => new(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());

    /// <summary>Creates exact component metadata for one source color.</summary>
    private static JsonArray Vector(Vector3 value) => new(value.X, value.Y, value.Z);

    /// <summary>Retains the complete original reference matrix in row-major order without applying it.</summary>
    private static JsonArray Matrix(Matrix4x4 value) => new(value.M11, value.M12, value.M13, value.M14,
        value.M21, value.M22, value.M23, value.M24, value.M31, value.M32, value.M33, value.M34,
        value.M41, value.M42, value.M43, value.M44);
}
