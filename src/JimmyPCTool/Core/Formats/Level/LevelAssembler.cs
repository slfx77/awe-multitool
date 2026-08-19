using System.Numerics;
using JimmyPCTool.Core.Formats.Archives;
using JimmyPCTool.Core.Formats.Mesh.Ase;
using JimmyPCTool.Core.Formats.Mesh.Conversion;
using JimmyPCTool.Core.Formats.Mesh.Omt;
using JimmyPCTool.Core.Formats.Omt;

namespace JimmyPCTool.Core.Formats.Level;

/// <summary>What to include when assembling a level.</summary>
public sealed record LevelAssemblyOptions
{
    /// <summary>Draw the <c>BLOCKING_*</c> volumes the engine never renders.</summary>
    public bool IncludeCollision { get; init; }

    /// <summary>Place the world sprites the <c>.gam</c> declares — tree canopies, pickups, arrows.</summary>
    public bool IncludeSprites { get; init; } = true;

    /// <summary>
    /// Also place the editor icons carried by logic objects (patrol points, cameras, triggers).
    /// Useful for inspecting a level's scripting, but they were never visible in the game.
    /// </summary>
    public bool IncludeEditorIcons { get; init; }

    /// <summary>
    /// Place the 3D bodies of entities — the phone booth, doors, rocks, trash cans, characters.
    /// These come from properties when the object carries them (<c>OmtDatabase</c>/<c>OmtIndex</c>,
    /// <c>ASEFile</c>) and from the class table recovered from <c>Neutron.exe</c> otherwise.
    /// </summary>
    public bool IncludeEntityMeshes { get; init; } = true;

    /// <summary>Add the sky container the level's loader picks.</summary>
    public bool IncludeSky { get; init; } = true;
}

/// <summary>Outcome of assembling one level, including what could not be resolved.</summary>
public sealed class LevelAssemblyResult
{
    public required ModelDocument Document { get; init; }

    /// <summary>The entity file that was found, or <see langword="null"/> if the level has none.</summary>
    public string? EntityFilePath { get; init; }

    /// <summary>Objects declared by the entity file.</summary>
    public int EntityCount { get; init; }

    /// <summary>Sprite billboards actually placed.</summary>
    public int SpriteCount { get; init; }

    /// <summary>Entity 3D bodies actually placed.</summary>
    public int MeshCount { get; init; }

    /// <summary>The sky container merged in, or <see langword="null"/> for an interior.</summary>
    public string? SkyContainer { get; init; }

    /// <summary>Non-fatal problems: a missing sprite database, an index with no chunk behind it.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>
/// Assembles a playable level: the container's static geometry plus the entities its <c>.gam</c>
/// places.
/// </summary>
/// <remarks>
/// <para>
/// The two halves of a level live in different files. <c>level1.omt</c> holds the world geometry,
/// already in world coordinates; <c>Level1.gam</c> holds the entities, and the only geometry it can
/// resolve on its own is a sprite: <c>SpriteDatabase</c> names a sibling container and
/// <c>SpriteIndex</c> is a chunk id inside it. That is enough to restore the parts of a level that
/// are missing from the geometry alone — most visibly the tree canopies, which exist only as
/// billboards while the containers hold nothing but bare trunks.
/// </para>
/// <para>
/// Mapping the other ~90 entity classes to meshes needs the class table inside <c>Neutron.exe</c> and
/// is deliberately out of scope here.
/// </para>
/// </remarks>
public static class LevelAssembler
{
    /// <summary>
    /// Sprite databases holding editor markers rather than anything the player ever saw. Every logic
    /// object carries one, so they are a separate layer from the world sprites.
    /// </summary>
    private static readonly string[] EditorIconDatabases = ["icons.omt", "permanenticons.omt"];

    public static LevelAssemblyResult Build(string omtPath, LevelAssemblyOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(omtPath);
        options ??= new LevelAssemblyOptions();

        var name = Path.GetFileNameWithoutExtension(omtPath);
        var data = File.ReadAllBytes(omtPath);
        var document = OmSceneBuilder.BuildScene(data, name, options.IncludeCollision);
        var warnings = new List<string>();

        string? sky = null;
        if (options.IncludeSky)
        {
            sky = AddSky(omtPath, name, document, warnings);
        }

        var entityPath = FindSibling(omtPath, name + ".gam");
        var wantsEntities = options.IncludeSprites || options.IncludeEditorIcons || options.IncludeEntityMeshes;
        if (entityPath is null || !wantsEntities)
        {
            document.RecomputeTriangleCount();
            return new LevelAssemblyResult
            {
                Document = document,
                EntityFilePath = entityPath,
                SkyContainer = sky,
                Warnings = warnings,
            };
        }

        var level = GamFile.Parse(File.ReadAllBytes(entityPath), Path.GetFileName(entityPath));
        var placer = new EntityPlacer(omtPath, document, options);
        foreach (var entity in level.Objects)
        {
            placer.Place(entity);
        }

        warnings.AddRange(placer.Warnings);
        document.RecomputeTriangleCount();

        return new LevelAssemblyResult
        {
            Document = document,
            EntityFilePath = entityPath,
            EntityCount = level.Objects.Count,
            SpriteCount = placer.PlacedSprites,
            MeshCount = placer.PlacedMeshes,
            SkyContainer = sky,
            Warnings = warnings,
        };
    }

    /// <summary>
    /// Merges the sky container the level's loader picks, flagged so a viewer can keep it centred
    /// on the camera and out of the level's framing.
    /// </summary>
    /// <remarks>
    /// Which sky belongs to which level exists only in <c>Neutron.exe</c>: each loader pushes its
    /// sky container next to its own. Outdoor loaders choose between night, dusk and day at
    /// runtime; <see cref="GamClassTable"/> carries the daytime default.
    /// </remarks>
    private static string? AddSky(
        string omtPath, string levelStem, ModelDocument document, List<string> warnings)
    {
        var skyName = GamClassTable.Default.SkyFor(levelStem);
        if (skyName is null)
        {
            return null;
        }

        var skyPath = FindSibling(omtPath, skyName);
        if (skyPath is null)
        {
            warnings.Add($"Sky container '{skyName}' was not found beside the level.");
            return null;
        }

        ModelDocument skyDocument;
        try
        {
            skyDocument = OmSceneBuilder.BuildScene(File.ReadAllBytes(skyPath), "sky");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            warnings.Add($"Sky container '{skyName}' could not be read: {ex.Message}");
            return null;
        }

        var template = MergeDocument(document, skyDocument);
        var parentIndex = document.Nodes.Count;
        document.Nodes.Add(new ModelNode { Name = "sky", Sky = true });
        document.Scenes[0].RootNodeIndices.Add(parentIndex);
        foreach (var child in template)
        {
            var childIndex = document.Nodes.Count;
            document.Nodes.Add(new ModelNode
            {
                Name = child.Name,
                MeshIndex = child.MeshIndex,
                Transform = child.Transform,
            });
            document.Nodes[parentIndex].ChildNodeIndices.Add(childIndex);
        }

        return skyName;
    }

    /// <summary>A mesh-bearing node of a merged document, ready to instance under a placement.</summary>
    private readonly record struct TemplateNode(string Name, int MeshIndex, Matrix4x4 Transform);

    /// <summary>
    /// Appends another document's meshes, materials and textures to <paramref name="target"/>,
    /// returning its root nodes as instancing templates.
    /// </summary>
    /// <remarks>
    /// Every index is rebased. The source is consumed: its material objects are reused with their
    /// texture indices rewritten, so a source must not be merged twice.
    /// </remarks>
    private static List<TemplateNode> MergeDocument(ModelDocument target, ModelDocument source)
    {
        var textureOffset = target.Textures.Count;
        target.Textures.AddRange(source.Textures);

        var materialOffset = target.Materials.Count;
        foreach (var material in source.Materials)
        {
            if (material.TextureIndex is { } textureIndex)
            {
                material.TextureIndex = textureIndex + textureOffset;
            }

            target.Materials.Add(material);
        }

        var meshOffset = target.Meshes.Count;
        foreach (var mesh in source.Meshes)
        {
            var rebased = new ModelMesh { Name = mesh.Name };
            foreach (var primitive in mesh.Primitives)
            {
                rebased.Primitives.Add(new ModelPrimitive
                {
                    Name = primitive.Name,
                    MaterialIndex = primitive.MaterialIndex >= 0
                        ? primitive.MaterialIndex + materialOffset
                        : -1,
                    Vertices = primitive.Vertices,
                    Indices = primitive.Indices,
                    MorphTargets = primitive.MorphTargets,
                });
            }

            target.Meshes.Add(rebased);
        }

        var template = new List<TemplateNode>();
        foreach (var rootIndex in source.Scenes.SelectMany(static s => s.RootNodeIndices))
        {
            var node = source.Nodes[rootIndex];
            if (node.MeshIndex is { } meshIndex)
            {
                template.Add(new TemplateNode(node.Name, meshIndex + meshOffset, node.Transform));
            }
        }

        return template;
    }

    /// <summary>
    /// Finds a file the level refers to by bare name.
    /// </summary>
    /// <remarks>
    /// The game splits its data by type — <c>DATA1/omt/level1.omt</c> beside <c>DATA1/gam/Level1.gam</c>
    /// — so a sibling lookup has to climb one level and search. The final enumeration also covers
    /// case: the shipped names disagree between the two directories (<c>level1.omt</c> against
    /// <c>Level1.gam</c>), which a case-sensitive filesystem would otherwise miss.
    /// </remarks>
    internal static string? FindSibling(string fromPath, string fileName)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(fromPath));
        if (directory is null)
        {
            return null;
        }

        var direct = Path.Combine(directory, fileName);
        if (File.Exists(direct))
        {
            return direct;
        }

        var parent = Path.GetDirectoryName(directory);
        if (parent is null)
        {
            return null;
        }

        try
        {
            return Directory
                .EnumerateFiles(parent, "*" + Path.GetExtension(fileName), SearchOption.AllDirectories)
                .FirstOrDefault(path =>
                    string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Places an entity's visible body: a sprite billboard when the object declares one, and a 3D
    /// mesh otherwise — resolved through properties first and the class table second.
    /// </summary>
    private sealed class EntityPlacer(string omtPath, ModelDocument document, LevelAssemblyOptions options)
    {
        /// <summary>One shared quad per sprite, with the aspect ratio its texture wants.</summary>
        private readonly record struct SpriteQuad(int MeshIndex, float Aspect);

        private readonly Dictionary<string, byte[]?> _databases = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SpriteQuad> _quads = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<TemplateNode>?> _meshTemplates = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _warnings = [];
        private readonly HashSet<string> _reported = new(StringComparer.Ordinal);
        private GameTextureLibrary? _textures;
        private AseCompanionIndex? _companions;

        public int PlacedSprites { get; private set; }

        public int PlacedMeshes { get; private set; }

        public IReadOnlyList<string> Warnings => _warnings;

        public void Place(GamObject entity)
        {
            if (TryPlaceSprite(entity))
            {
                return;
            }

            if (options.IncludeEntityMeshes)
            {
                TryPlaceMesh(entity);
            }
        }

        private bool TryPlaceSprite(GamObject entity)
        {
            var database = entity.GetText("SpriteDatabase");
            if (string.IsNullOrEmpty(database) || entity.Get("SpriteIndex") is null)
            {
                return false;
            }

            var isEditorIcon = EditorIconDatabases.Contains(database, StringComparer.OrdinalIgnoreCase);
            if (isEditorIcon ? !options.IncludeEditorIcons : !options.IncludeSprites)
            {
                // The object's art is a sprite; that the layer is hidden does not make it a mesh.
                return true;
            }

            var chunkId = entity.GetWord("SpriteIndex") ?? -1;
            if (chunkId < 0)
            {
                // -1 is the designer's "no sprite"; it appears on objects whose art is a mesh.
                return false;
            }

            // SpriteSize is the quad's height in world units, measured about the entity's position:
            // a tree canopy of 500 sits centred just above its 350-unit trunk. Width follows the
            // texture's aspect, which is 1:1 for all but a handful of sprites.
            var height = entity.GetWord("SpriteSize") ?? 0;
            if (height <= 0)
            {
                return false;
            }

            var quad = ResolveQuad(database, chunkId);
            if (quad.MeshIndex < 0)
            {
                return false;
            }

            var position = entity.Position;
            var transform =
                Matrix4x4.CreateScale(height * quad.Aspect, height, 1f) *
                Matrix4x4.CreateTranslation(position.X, position.Y, -position.Z);

            var nodeIndex = document.Nodes.Count;
            document.Nodes.Add(new ModelNode
            {
                Name = $"{entity.Tag} [{entity.ClassCode}]",
                MeshIndex = quad.MeshIndex,
                Transform = transform,
                Billboard = ModelBillboard.Axial,
            });
            document.Scenes[0].RootNodeIndices.Add(nodeIndex);
            PlacedSprites++;
            return true;
        }

        /// <summary>
        /// Places an entity's 3D body.
        /// </summary>
        /// <remarks>
        /// Resolution order mirrors the engine: an explicit <c>OmtDatabase</c>/<c>OmtIndex</c> or
        /// <c>ASEFile</c> property wins, then the class's compiled-in container, then the class's
        /// <c>.ASE</c> mesh. Classes with none of these are logic objects with no body.
        /// </remarks>
        private void TryPlaceMesh(GamObject entity)
        {
            var template = ResolveMeshTemplate(entity);
            if (template is not { Count: > 0 })
            {
                return;
            }

            // The engine's world flips Z relative to glTF, which negates the sense of rotations
            // about the X and Y axes but not Z. Almost every entity only rotates about Y.
            var rotation = entity.RotationDegrees * (MathF.PI / 180f);
            var position = entity.Position;
            var transform =
                Matrix4x4.CreateRotationZ(rotation.Z) *
                Matrix4x4.CreateRotationX(-rotation.X) *
                Matrix4x4.CreateRotationY(-rotation.Y) *
                Matrix4x4.CreateTranslation(position.X, position.Y, -position.Z);

            var parentIndex = document.Nodes.Count;
            document.Nodes.Add(new ModelNode
            {
                Name = $"{entity.Tag} [{entity.ClassCode}]",
                Transform = transform,
            });
            document.Scenes[0].RootNodeIndices.Add(parentIndex);

            foreach (var child in template)
            {
                var childIndex = document.Nodes.Count;
                document.Nodes.Add(new ModelNode
                {
                    Name = child.Name,
                    MeshIndex = child.MeshIndex,
                    Transform = child.Transform,
                });
                document.Nodes[parentIndex].ChildNodeIndices.Add(childIndex);
            }

            PlacedMeshes++;
        }

        private List<TemplateNode>? ResolveMeshTemplate(GamObject entity)
        {
            var database = entity.GetText("OmtDatabase");
            if (!string.IsNullOrEmpty(database))
            {
                return ShapeTemplate(database, entity.GetWord("OmtIndex") ?? -1);
            }

            var aseFile = entity.GetText("ASEFile");
            if (!string.IsNullOrEmpty(aseFile))
            {
                return AseTemplate(aseFile, entity.GetText("PNGFile"));
            }

            var entry = GamClassTable.Default.Find(entity.ClassCode);
            if (entry is null)
            {
                return null;
            }

            if (entry.Omt is not null)
            {
                return ShapeTemplate(entry.Omt, entry.OmtIndex ?? -1);
            }

            return AseTemplateForClass(entry);
        }

        /// <summary>Returns the shared template for a class's <c>.ASE</c> body.</summary>
        /// <remarks>
        /// The class table lists every mesh a class registers, but only one of them carries the
        /// surface (see <see cref="AseCompanionIndex"/>), so candidates are tried until one has
        /// texture coordinates. The rest pose is the shortest <c>…stop</c> name: preferring merely
        /// <em>a</em> stop file placed Jimmy as <c>jimscooterstop</c> — a pose stream with no
        /// surface at all — instead of <c>jimstop</c>.
        /// </remarks>
        private List<TemplateNode>? AseTemplateForClass(GamClassEntry entry)
        {
            var key = $"class:{entry.Code}";
            if (_meshTemplates.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var template = BuildClassAseTemplate(entry);
            _meshTemplates[key] = template;
            return template;
        }

        private List<TemplateNode>? BuildClassAseTemplate(GamClassEntry entry)
        {
            foreach (var candidate in CandidateMeshesFor(entry))
            {
                var path = FindSibling(omtPath, candidate);
                if (path is null)
                {
                    continue;
                }

                try
                {
                    var scene = AseParser.ParseFile(path);
                    var hasSurface = scene.Objects.Any(static o =>
                        o.Frames.Count > 0 && o.Frames[0].TexCoords.Length > 0);
                    if (!hasSurface)
                    {
                        continue;
                    }

                    _textures ??= GameTextureLibrary.ForFile(omtPath);
                    return MergeDocument(document, AseSceneBuilder.Build(scene, _textures));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException)
                {
                    Warn($"Mesh '{candidate}' could not be read: {ex.Message}");
                }
            }

            // No candidate carries a surface of its own (Sheen's early-design meshes, say):
            // fall back to the first one, borrowing a donor surface where the index finds one.
            var fallback = CandidateMeshesFor(entry).FirstOrDefault();
            return fallback is null ? null : AseTemplate(fallback, null);
        }

        /// <summary>A class's meshes, most-likely rest pose first.</summary>
        private static IEnumerable<string> CandidateMeshesFor(GamClassEntry entry)
        {
            if (AseClassTable.Default.ByClass.TryGetValue(entry.Class, out var rows) && rows.Count > 0)
            {
                return rows
                    .Select(static row => row.Ase)
                    .OrderBy(static ase =>
                        Path.GetFileNameWithoutExtension(ase)
                            .EndsWith("stop", StringComparison.OrdinalIgnoreCase)
                            ? 0
                            : 1)
                    .ThenBy(static ase => ase.Length);
            }

            return entry.Ase is null ? [] : [entry.Ase];
        }

        /// <summary>Returns the shared template for a container shape, merging it on first use.</summary>
        private List<TemplateNode>? ShapeTemplate(string database, int chunkId)
        {
            var key = $"omt:{database}#{chunkId}";
            if (_meshTemplates.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var template = BuildShapeTemplate(database, chunkId);
            _meshTemplates[key] = template;
            return template;
        }

        private List<TemplateNode>? BuildShapeTemplate(string database, int chunkId)
        {
            var container = LoadDatabase(database);
            if (container is null)
            {
                return null;
            }

            try
            {
                ModelDocument shapeDocument;
                if (chunkId < 0)
                {
                    // No compiled-in id means the class shows the whole container (the camel, the
                    // Yokian ship) — they hold exactly the shapes the object needs.
                    shapeDocument = OmSceneBuilder.BuildScene(container, database);
                }
                else
                {
                    var entry = OmtFile.GetFileList(container)
                        .FirstOrDefault(e => e.Directory == OmtFile.ShapeType && e.Id == chunkId);
                    if (entry is null)
                    {
                        Warn($"Container '{database}' has no shape with chunk id {chunkId}.");
                        return null;
                    }

                    shapeDocument = OmSceneBuilder.BuildShape(container, entry, entry.Name);
                }

                return MergeDocument(document, shapeDocument);
            }
            catch (InvalidDataException ex)
            {
                Warn($"Container '{database}' could not be read: {ex.Message}");
                return null;
            }
        }

        /// <summary>Returns the shared template for an <c>.ASE</c> mesh, merging it on first use.</summary>
        private List<TemplateNode>? AseTemplate(string fileName, string? pngFile)
        {
            var key = $"ase:{fileName}";
            if (_meshTemplates.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var template = BuildAseTemplate(fileName, pngFile);
            _meshTemplates[key] = template;
            return template;
        }

        private List<TemplateNode>? BuildAseTemplate(string fileName, string? pngFile)
        {
            var path = FindSibling(omtPath, fileName);
            if (path is null)
            {
                Warn($"Mesh '{fileName}' was not found beside the level.");
                return null;
            }

            try
            {
                var scene = AseParser.ParseFile(path);
                _textures ??= GameTextureLibrary.ForFile(omtPath);

                // A pose stream carries no surface of its own; borrow a topology-matching sibling's.
                AseScene? donor = null;
                if (!scene.Objects.Any(static o => o.Frames.Count > 0 && o.Frames[0].TexCoords.Length > 0))
                {
                    _companions ??= new AseCompanionIndex(Path.GetDirectoryName(path) ?? ".");
                    donor = _companions.FindDonor(scene, path);
                }

                var aseDocument = AseSceneBuilder.Build(scene, _textures, donor);

                // Doors placed through an ASEFile property name their texture in a sibling PNGFile
                // property rather than in the mesh; honour it when the mesh resolved nothing.
                if (aseDocument.Textures.Count == 0 && !string.IsNullOrEmpty(pngFile))
                {
                    var texture = _textures.Resolve(pngFile);
                    if (texture is not null)
                    {
                        aseDocument.Textures.Add(texture);
                        foreach (var material in aseDocument.Materials)
                        {
                            material.TextureIndex ??= 0;
                        }
                    }
                }

                return MergeDocument(document, aseDocument);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException)
            {
                Warn($"Mesh '{fileName}' could not be read: {ex.Message}");
                return null;
            }
        }

        /// <summary>Returns the shared unit quad for one sprite, building it on first use.</summary>
        private SpriteQuad ResolveQuad(string database, int chunkId)
        {
            var key = $"{database.ToLowerInvariant()}#{chunkId}";
            if (_quads.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var quad = BuildQuad(database, chunkId);
            _quads[key] = quad;
            return quad;
        }

        private SpriteQuad BuildQuad(string database, int chunkId)
        {
            var missing = new SpriteQuad(-1, 1f);

            var container = LoadDatabase(database);
            if (container is null)
            {
                return missing;
            }

            ArchiveEntry? entry;
            try
            {
                entry = OmtFile.GetFileList(container)
                    .FirstOrDefault(e => e.Directory == OmtFile.CanvasType && e.Id == chunkId);
            }
            catch (InvalidDataException ex)
            {
                Warn($"Sprite database '{database}' could not be read: {ex.Message}");
                return missing;
            }

            if (entry is null)
            {
                Warn($"Sprite database '{database}' has no canvas with chunk id {chunkId}.");
                return missing;
            }

            ModelTexture texture;
            try
            {
                texture = CanvasTexture.Create(container, entry);
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
            {
                Warn($"Sprite '{entry.Name}' in '{database}' failed to decode: {ex.Message}");
                return missing;
            }

            var textureIndex = document.Textures.Count;
            document.Textures.Add(texture);

            var materialIndex = document.Materials.Count;
            document.Materials.Add(new RenderMaterial
            {
                Name = $"sprite_{entry.Name}",
                BaseColor = Vector4.One,
                TextureIndex = textureIndex,
                DoubleSided = true,
                Unlit = true,
                // Sprites are colour-keyed cut-outs. Alpha testing keeps depth writes on, where
                // blending would make hundreds of overlapping canopies sort against each other.
                AlphaMode = texture.HasTransparency ? ModelAlphaMode.Mask : ModelAlphaMode.Opaque,
            });

            var meshIndex = document.Meshes.Count;
            var mesh = new ModelMesh { Name = $"sprite_{entry.Name}" };
            mesh.Primitives.Add(BuildUnitQuad(entry.Name, materialIndex));
            document.Meshes.Add(mesh);

            var aspect = texture.Height > 0 ? (float)texture.Width / texture.Height : 1f;
            return new SpriteQuad(meshIndex, aspect);
        }

        /// <summary>
        /// A 1×1 quad centred on the origin, facing +Z.
        /// </summary>
        /// <remarks>
        /// Unit-sized so that every placement of the same sprite shares one mesh and differs only by
        /// its node transform — which is also what lets the viewer spin each copy to face the camera
        /// independently.
        /// </remarks>
        private static ModelPrimitive BuildUnitQuad(string name, int materialIndex)
        {
            var normal = new Vector3(0f, 0f, 1f);
            ModelVertex Corner(float x, float y, float u, float v) =>
                new(new Vector3(x, y, 0f), normal, Vector4.One, new Vector2(u, v));

            return new ModelPrimitive
            {
                Name = $"sprite_{name}",
                MaterialIndex = materialIndex,
                Vertices =
                [
                    Corner(-0.5f, -0.5f, 0f, 1f),
                    Corner(0.5f, -0.5f, 1f, 1f),
                    Corner(0.5f, 0.5f, 1f, 0f),
                    Corner(-0.5f, 0.5f, 0f, 0f),
                ],
                Indices = [0, 1, 2, 0, 2, 3],
            };
        }

        private byte[]? LoadDatabase(string fileName)
        {
            if (_databases.TryGetValue(fileName, out var cached))
            {
                return cached;
            }

            byte[]? data = null;
            var path = FindSibling(omtPath, fileName);
            if (path is null)
            {
                Warn($"Sprite database '{fileName}' was not found beside the level.");
            }
            else
            {
                try
                {
                    data = File.ReadAllBytes(path);
                }
                catch (IOException ex)
                {
                    Warn($"Sprite database '{fileName}' could not be opened: {ex.Message}");
                }
            }

            _databases[fileName] = data;
            return data;
        }

        /// <summary>Records a warning once. A missing database would otherwise repeat per entity.</summary>
        private void Warn(string message)
        {
            if (_reported.Add(message))
            {
                _warnings.Add(message);
            }
        }
    }
}
