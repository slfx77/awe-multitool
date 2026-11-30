using System.Globalization;
using System.Numerics;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Media.IO;

namespace AweMultitool.Core.Formats.Level;

/// <summary>
///     Assembles a playable level: the container's static geometry plus the entities its <c>.gam</c>
///     places.
/// </summary>
/// <remarks>
///     <para>
///         The two halves of a level live in different files. <c>level1.omt</c> holds the world geometry,
///         already in world coordinates; <c>Level1.gam</c> holds the entities, and the only geometry it can
///         resolve on its own is a sprite: <c>SpriteDatabase</c> names a sibling container and
///         <c>SpriteIndex</c> is a chunk id inside it. That is enough to restore the parts of a level that
///         are missing from the geometry alone — most visibly the tree canopies, which exist only as
///         billboards while the containers hold nothing but bare trunks.
///     </para>
///     <para>
///         Mapping the other entity classes to meshes uses the game-specific class tables recovered from
///         <c>Neutron.exe</c> and <c>Neutron2.exe</c>; the two games share bytes but not class meaning.
///     </para>
/// </remarks>
public static class LevelAssembler
{
    /// <summary>
    ///     Sprite databases holding editor markers rather than anything the player ever saw. Every logic
    ///     object carries one, so they are a separate layer from the world sprites.
    /// </summary>
    private static readonly string[] EditorIconDatabases = ["icons.omt", "permanenticons.omt"];

    /// <summary>Every shipped entity-file scenario whose loader opens this container.</summary>
    public static IReadOnlyList<LevelScenario> Scenarios(string omtPath)
        => Scenarios(omtPath, CancellationToken.None);

    /// <summary>Every shipped entity-file scenario, with cancellable companion discovery.</summary>
    /// <param name="omtPath">The container whose registered entity files are resolved.</param>
    /// <param name="cancellationToken">Cancels discovery before and between filesystem candidates.</param>
    /// <returns>The registered scenarios in their existing loader-table order.</returns>
    /// <exception cref="OperationCanceledException">Discovery is canceled before publishing its result.</exception>
    public static IReadOnlyList<LevelScenario> Scenarios(string omtPath, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(omtPath);
        cancellationToken.ThrowIfCancellationRequested();

        var containerPath = Path.GetFullPath(omtPath);
        var containerStem = Path.GetFileNameWithoutExtension(containerPath);
        var table = GamClassTable.ForFile(containerPath);
        var mappedStems = table.EntityStemsFor(containerStem);

        if (mappedStems.Count > 0)
        {
            var scenarios = mappedStems
                .Select(stem => FindSibling(containerPath, stem + ".gam", cancellationToken))
                .Where(static path => path is not null)
                .Select(path => new LevelScenario(containerPath, path!))
                .DistinctBy(static scenario => scenario.EntityFilePath, StringComparer.OrdinalIgnoreCase)
                .ToList();
            cancellationToken.ThrowIfCancellationRequested();
            return scenarios;
        }

        // The sequel's recovered loader table is authoritative. A same-stem file that is absent
        // from it is not a level pairing: promotion.omt is unrelated to Promotion.gam, whose loader
        // opens Bonus01.omt. The first game has no mapping table and uses the same-stem convention.
        if (table.Game == GamGame.JimmyNegatron ||
            FindSibling(containerPath, containerStem + ".gam", cancellationToken) is not { } entityPath)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return [];
        }

        cancellationToken.ThrowIfCancellationRequested();
        return [new LevelScenario(containerPath, entityPath)];
    }

    /// <summary>
    ///     Finds one scenario by entity-file stem. With no requested stem, returns the sole scenario or
    ///     throws when selecting implicitly would discard another valid population.
    /// </summary>
    public static LevelScenario? FindScenario(string omtPath, string? entityStem = null)
        => FindScenario(omtPath, entityStem, CancellationToken.None);

    /// <summary>Resolves the same scenario selection while carrying the assembly lifetime through discovery.</summary>
    /// <param name="omtPath">The container whose registered entity pairing is resolved.</param>
    /// <param name="entityStem">An explicit entity-file stem, or null to require the sole scenario.</param>
    /// <param name="cancellationToken">Cancels companion discovery between filesystem candidates.</param>
    /// <returns>The selected scenario, or null when no matching scenario exists.</returns>
    /// <exception cref="OperationCanceledException">Companion discovery is canceled.</exception>
    /// <exception cref="InvalidOperationException">Implicit selection would discard another registered scenario.</exception>
    public static LevelScenario? FindScenario(string omtPath, string? entityStem, CancellationToken cancellationToken)
    {
        var scenarios = Scenarios(omtPath, cancellationToken);
        if (entityStem is not null)
        {
            var requested = Path.GetFileNameWithoutExtension(entityStem);
            return scenarios.FirstOrDefault(scenario =>
                string.Equals(scenario.EntityStem, requested, StringComparison.OrdinalIgnoreCase));
        }

        return scenarios.Count switch
        {
            0 => null,
            1 => scenarios[0],
            _ => throw new InvalidOperationException(
                $"{Path.GetFileName(omtPath)} has {scenarios.Count} entity scenarios " +
                $"({string.Join(", ", scenarios.Select(static scenario => scenario.EntityStem))}); " +
                "select one explicitly.")
        };
    }

    /// <summary>
    ///     The story-progress values at which this level's population changes: every gate an entity in
    ///     its selected <c>.gam</c> declares. Empty when the level has no entity file.
    /// </summary>
    /// <remarks>
    ///     Offered so a viewer can present a scenario picker whose every step changes something,
    ///     rather than a slider that is inert between gates. Zero is always included as the start of
    ///     the story when any entity is gated at all.
    /// </remarks>
    public static IReadOnlyList<int> StoryGates(string omtPath)
        => StoryGates(omtPath, CancellationToken.None);

    /// <summary>Discovers story gates for the sole registered scenario with cancellable entity reads.</summary>
    /// <param name="omtPath">The container whose entity pairing is resolved.</param>
    /// <param name="cancellationToken">Cancels discovery before reading or between entity rows.</param>
    /// <returns>Sorted story gates, or an empty list when no entity scenario exists.</returns>
    public static IReadOnlyList<int> StoryGates(string omtPath, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(omtPath);
        cancellationToken.ThrowIfCancellationRequested();
        var scenario = FindScenario(omtPath, null, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return scenario is not null ? StoryGates(scenario, cancellationToken) : [];
    }

    /// <summary>The story-progress values at which this explicit scenario's population changes.</summary>
    public static IReadOnlyList<int> StoryGates(LevelScenario scenario)
        => StoryGates(scenario, CancellationToken.None);

    /// <summary>Reads one scenario's GAM through a bounded file stream and collects its authored story gates.</summary>
    /// <param name="scenario">The explicit registered container/entity pairing.</param>
    /// <param name="cancellationToken">Cancels file reads and gate collection.</param>
    /// <returns>Sorted nonnegative gates, including zero when any gate exists.</returns>
    /// <exception cref="InvalidDataException">The entity file is invalid or exceeds GAM admission limits.</exception>
    /// <exception cref="OperationCanceledException">The source or operation lifetime is canceled.</exception>
    public static IReadOnlyList<int> StoryGates(LevelScenario scenario, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        cancellationToken.ThrowIfCancellationRequested();
        scenario = ValidateScenario(scenario, cancellationToken);

        var level = GamFile.ParseFile(scenario.EntityFilePath, cancellationToken: cancellationToken);
        var gates = new SortedSet<int>();
        foreach (var entity in level.Objects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var key in (ReadOnlySpan<string>)["RequiredLevel", "ExactLevel", "RemoveLevel"])
            {
                if (entity.GetWord(key) is { } gate && gate >= 0)
                {
                    gates.Add(gate);
                }
            }
        }

        if (gates.Count > 0)
        {
            gates.Add(0);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return [.. gates];
    }

    /// <summary>Assembles a level through one retained OMT source and releases its input handles before returning.</summary>
    /// <param name="omtPath">The container used to resolve its registered entity scenario and companions.</param>
    /// <param name="options">Layer and entity-resolution options; null uses their existing defaults.</param>
    /// <param name="cancellationToken">Cancels bounded OMT reads and entity placement.</param>
    /// <returns>An independently owned scene with the original entity and warning conventions.</returns>
    public static LevelAssemblyResult Build(string omtPath, LevelAssemblyOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(omtPath);
        cancellationToken.ThrowIfCancellationRequested();
        var scenario = FindScenario(omtPath, null, cancellationToken);
        using var source = OmSceneSource.Open(omtPath, cancellationToken: cancellationToken);
        return BuildCore(source, scenario, options, null, cancellationToken);
    }

    /// <summary>Assembles one explicitly selected container/entity scenario through bounded source reads.</summary>
    /// <param name="scenario">A registered container/entity pairing.</param>
    /// <param name="options">Layer and entity-resolution options.</param>
    /// <param name="cancellationToken">Cancels source reads and entity placement.</param>
    /// <returns>A scene that owns its converted data independently of the input files.</returns>
    public static LevelAssemblyResult Build(LevelScenario scenario, LevelAssemblyOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        cancellationToken.ThrowIfCancellationRequested();
        scenario = ValidateScenario(scenario, cancellationToken);
        using var source = OmSceneSource.Open(scenario.ContainerPath, cancellationToken: cancellationToken);
        return BuildCore(source, scenario, options, null, cancellationToken);
    }

    /// <summary>Reuses a caller's retained container across scenario exports without reopening or copying it.</summary>
    /// <param name="source">The borrowed OMT source, which remains open.</param>
    /// <param name="scenario">A registered pairing for this container, or null for its implicit sole scenario.</param>
    /// <param name="options">Layer and entity-resolution options.</param>
    /// <param name="cancellationToken">Cancels bounded reads and entity placement.</param>
    /// <returns>An independently owned assembled scene.</returns>
    /// <exception cref="ArgumentException">The supplied scenario belongs to a different container.</exception>
    public static LevelAssemblyResult Build(OmSceneSource source, LevelScenario? scenario,
        LevelAssemblyOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        scenario = scenario is null
            ? FindScenario(source.Path, null, cancellationToken)
            : ValidateScenario(scenario, cancellationToken);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (scenario is not null && !string.Equals(source.Path, Path.GetFullPath(scenario.ContainerPath), comparison))
            throw new ArgumentException("The scenario belongs to a different OMT container.", nameof(scenario));
        return BuildCore(source, scenario, options, null, cancellationToken);
    }

    /// <summary>Prepares a complete Shared level through the same entity rules as the public legacy assembly route.</summary>
    /// <param name="omtPath">The retained primary container to open for this preparation.</param>
    /// <param name="scenario">An explicit registered entity population, or null for the sole matching scenario.</param>
    /// <param name="options">The exact layer, collision and story choices already used by level assembly.</param>
    /// <param name="cancellationToken">Cancels source reads, placement and owned result publication.</param>
    /// <returns>Complete composition, source mappings and simultaneous animation timeline with no retained input handles.</returns>
    /// <remarks>Native Levels consumes this route without changing public Build. The returned timeline is its
    /// single playback owner; selecting only the first clip would omit other placed animation.</remarks>
    /// <exception cref="ArgumentException">The scenario belongs to another container.</exception>
    /// <exception cref="NotSupportedException">A source template or bounded composition cannot preserve its behavior.</exception>
    internal static LevelPreviewResult Prepare(string omtPath, LevelScenario? scenario, LevelAssemblyOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(omtPath);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        using var source = OmSceneSource.Open(omtPath, cancellationToken: cancellationToken);
        return Prepare(source, scenario, options, cancellationToken);
    }

    /// <summary>Composes a complete Shared level from a caller's retained OMT occurrence without reopening or retiring it.</summary>
    /// <param name="source">The borrowed container whose original directory and bounded cursors remain authoritative.</param>
    /// <param name="scenario">An explicit registered pairing for this source, or null to resolve its sole scenario.</param>
    /// <param name="options">The exact layer, collision and story choices used by the existing placement rules.</param>
    /// <param name="cancellationToken">The operation lifetime, linked with the source lifetime before companion discovery.</param>
    /// <returns>Owned geometry, exact composition mappings and its complete simultaneous animation timeline.</returns>
    /// <remarks>The caller retains source ownership on success, failure and cancellation. The linked lifetime
    /// covers scenario resolution, bounded source reads, placement and final composition; the result retains no input handles.</remarks>
    /// <exception cref="ArgumentException">The scenario is unregistered or belongs to another container.</exception>
    /// <exception cref="InvalidOperationException">Implicit selection would discard another registered scenario.</exception>
    /// <exception cref="NotSupportedException">A source template or composition cannot preserve its behavior within its bounds.</exception>
    /// <exception cref="OperationCanceledException">The operation or source lifetime is canceled before publication.</exception>
    internal static LevelPreviewResult Prepare(OmSceneSource source, LevelScenario? scenario, LevelAssemblyOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, source.SourceCancellationToken);
        cancellationToken = lifetime.Token;
        cancellationToken.ThrowIfCancellationRequested();
        scenario = scenario is null
            ? FindScenario(source.Path, null, cancellationToken)
            : ValidateScenario(scenario, cancellationToken);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (scenario is not null && !string.Equals(source.Path, Path.GetFullPath(scenario.ContainerPath), comparison))
            throw new ArgumentException("The scenario belongs to a different OMT container.", nameof(scenario));
        var composition = new LevelSceneComposition(source.Path, scenario?.EntityFilePath, cancellationToken);
        var assembled = BuildCore(source, scenario, options, composition, cancellationToken);
        return composition.Complete(assembled);
    }

    /// <summary>Resolves an explicit pairing through cancellable discovery and requires its registered entity path.</summary>
    /// <param name="scenario">The caller's explicit container and entity-file pairing.</param>
    /// <param name="cancellationToken">Cancels companion discovery between filesystem candidates.</param>
    /// <returns>The registered scenario with its resolved entity-file path.</returns>
    /// <exception cref="ArgumentException">The supplied entity file is not the registered pairing.</exception>
    /// <exception cref="OperationCanceledException">Companion discovery is canceled.</exception>
    private static LevelScenario ValidateScenario(LevelScenario scenario, CancellationToken cancellationToken)
    {
        var resolved = FindScenario(scenario.ContainerPath, scenario.EntityStem, cancellationToken);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        if (resolved is null || !string.Equals(
                Path.GetFullPath(resolved.EntityFilePath),
                Path.GetFullPath(scenario.EntityFilePath),
                comparison))
        {
            throw new ArgumentException(
                $"{Path.GetFileName(scenario.EntityFilePath)} is not a registered entity scenario " +
                $"for {Path.GetFileName(scenario.ContainerPath)}.", nameof(scenario));
        }

        return resolved;
    }

    /// <summary>Converts the retained primary geometry and resolves each companion without retaining whole archives.</summary>
    private static LevelAssemblyResult BuildCore(
        OmSceneSource source, LevelScenario? scenario, LevelAssemblyOptions? options, LevelSceneComposition? composition,
        CancellationToken cancellationToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, source.SourceCancellationToken);
        cancellationToken = lifetime.Token;
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new LevelAssemblyOptions();
        var omtPath = source.Path;
        var name = Path.GetFileNameWithoutExtension(omtPath);
        LegacyModelDocument document;
        if (composition is null)
            document = OmSceneBuilder.BuildScene(source, name, options.IncludeCollision,
                sourceIdentity: omtPath, cancellationToken: cancellationToken);
        else
        {
            composition.Add("terrain", OmtModelAppearanceBuilder.BuildScene(source, name, options.IncludeCollision,
                omtPath, cancellationToken), Matrix4x4.Identity);
            // BuildCore retains its existing result/counter carrier. Direct terrain, mesh templates and
            // sprites never enter this empty legacy document or use it as composition input.
            document = new LegacyModelDocument
            {
                Name = name,
                SourceKind = ModelSourceKind.Omt,
                SourceIdentity = omtPath
            };
            document.Scenes.Add(new ModelScene { Name = document.Name });
        }
        var warnings = new List<string>();

        string? sky = null;
        if (options.IncludeSky)
        {
            sky = AddSky(omtPath, scenario?.EntityStem ?? name, document, warnings, composition, cancellationToken);
        }

        var entityPath = scenario?.EntityFilePath;
        var wantsEntities = options.IncludeSprites || options.IncludeEditorIcons || options.IncludeEntityMeshes;
        if (entityPath is null || !wantsEntities)
        {
            document.RecomputeTriangleCount();
            cancellationToken.ThrowIfCancellationRequested();
            return new LevelAssemblyResult
            {
                Document = document,
                Scenario = scenario,
                EntityFilePath = entityPath,
                SkyContainer = sky,
                Warnings = warnings
            };
        }

        cancellationToken.ThrowIfCancellationRequested();
        var level = GamFile.ParseFile(entityPath, cancellationToken: cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        using var placer = new EntityPlacer(omtPath, document, options, source, composition, cancellationToken);
        foreach (var entity in level.Objects)
        {
            placer.Place(entity);
        }

        warnings.AddRange(placer.Warnings);
        document.RecomputeTriangleCount();
        cancellationToken.ThrowIfCancellationRequested();

        return new LevelAssemblyResult
        {
            Document = document,
            Scenario = scenario,
            EntityFilePath = entityPath,
            EntityCount = level.Objects.Count,
            SpriteCount = placer.PlacedSprites,
            MeshCount = placer.PlacedMeshes,
            SkyContainer = sky,
            Warnings = warnings
        };
    }

    /// <summary>
    ///     Merges the sky container the level's loader picks, flagged so a viewer can keep it centred
    ///     on the camera and out of the level's framing.
    /// </summary>
    /// <remarks>
    ///     Which sky belongs to which level exists only in <c>Neutron.exe</c>: each loader pushes its
    ///     sky container next to its own. Outdoor loaders choose between night, dusk and day at
    ///     runtime; <see cref="GamClassTable" /> carries the daytime default.
    /// </remarks>
    private static string? AddSky(
        string omtPath, string levelStem, LegacyModelDocument document, List<string> warnings, LevelSceneComposition? composition,
        CancellationToken cancellationToken)
    {
        var skyName = GamClassTable.ForFile(omtPath).SkyFor(levelStem);
        if (skyName is null)
        {
            return null;
        }

        var skyPath = FindSibling(omtPath, skyName, cancellationToken);
        if (skyPath is null)
        {
            warnings.Add($"Sky container '{skyName}' was not found beside the level.");
            return null;
        }

        LegacyModelDocument skyDocument;
        try
        {
            using var source = OmSceneSource.Open(skyPath, cancellationToken: cancellationToken);
            if (composition is not null)
            {
                composition.Add("sky", OmtModelAppearanceBuilder.BuildScene(source, "sky", sourceIdentity: skyPath,
                    cancellationToken: cancellationToken), Matrix4x4.Identity, new SceneNodePresentation(isSky: true));
                return skyName;
            }
            skyDocument = OmSceneBuilder.BuildScene(source, "sky", cancellationToken: cancellationToken);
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
        foreach (var child in template.RigidNodes)
        {
            var childIndex = document.Nodes.Count;
            document.Nodes.Add(new ModelNode
            {
                Name = child.Name,
                MeshIndex = child.MeshIndex,
                Transform = child.Transform
            });
            document.Nodes[parentIndex].ChildNodeIndices.Add(childIndex);
        }

        return skyName;
    }

    /// <summary>
    ///     Appends another document's meshes, materials and textures to <paramref name="target" />,
    ///     returning its root nodes as instancing templates.
    /// </summary>
    /// <remarks>
    ///     Every index is rebased. Materials and mesh records are cloned so the source remains a stable
    ///     template that can be instantiated repeatedly without mutation.
    /// </remarks>
    private static MeshTemplate MergeDocument(LegacyModelDocument target, LegacyModelDocument source)
    {
        if (source.Skins.Count > 0)
        {
            ValidateSkinnedSource(source);
            if (source.SkeletalAnimations.Count > 0)
            {
                throw new NotSupportedException(
                    $"Skinned level template '{source.Name}' carries animation clips; " +
                    "per-placement clip aggregation is not implemented.");
            }
        }

        var textureOffset = target.Textures.Count;
        target.Textures.AddRange(source.Textures);
        target.Diagnostics.AddRange(source.Diagnostics);

        var materialOffset = target.Materials.Count;
        foreach (var material in source.Materials)
        {
            target.Materials.Add(new RenderMaterial
            {
                Name = material.Name,
                BaseColor = material.BaseColor,
                TextureIndex = material.TextureIndex is { } textureIndex
                    ? textureIndex + textureOffset
                    : null,
                AlphaMode = material.AlphaMode,
                AlphaCutoff = material.AlphaCutoff,
                DoubleSided = material.DoubleSided,
                RepeatTexture = material.RepeatTexture,
                Unlit = material.Unlit
            });
        }

        var meshOffset = target.Meshes.Count;
        foreach (var mesh in source.Meshes)
        {
            var rebased = new ModelMesh
            {
                Name = mesh.Name,
                // The prop keeps its own clip's timing once it is merged into the level, so the
                // school flag waves at the rate it was authored at rather than a shared default.
                FrameTimes = mesh.FrameTimes ?? source.Animation?.FrameTimes
            };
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
                    VertexSkin = primitive.VertexSkin,
                    MorphTargets = primitive.MorphTargets,
                    ExtrasJson = primitive.ExtrasJson
                });
            }

            target.Meshes.Add(rebased);
        }

        if (source.Skins.Count > 0)
        {
            // Mesh/material resources are shared, but a skin names concrete joint nodes. Each
            // entity placement therefore instantiates this graph and gets freshly rebased skins.
            return new MeshTemplate([], source, meshOffset);
        }

        var rigidNodes = new List<TemplateNode>();
        foreach (var rootIndex in source.Scenes.SelectMany(static s => s.RootNodeIndices))
        {
            Flatten(source, rootIndex, Matrix4x4.Identity, meshOffset, rigidNodes);
        }

        return new MeshTemplate(rigidNodes, null, meshOffset);
    }

    /// <summary>Preflights graph/index invariants before a target document is mutated.</summary>
    private static void ValidateSkinnedSource(LegacyModelDocument source)
    {
        for (var nodeIndex = 0; nodeIndex < source.Nodes.Count; nodeIndex++)
        {
            var node = source.Nodes[nodeIndex];
            if (node.MeshIndex is { } meshIndex && (uint)meshIndex >= (uint)source.Meshes.Count)
            {
                throw new InvalidDataException($"Node {nodeIndex} references missing mesh {meshIndex}.");
            }

            if (node.SkinIndex is { } skinIndex)
            {
                if ((uint)skinIndex >= (uint)source.Skins.Count)
                {
                    throw new InvalidDataException($"Node {nodeIndex} references missing skin {skinIndex}.");
                }

                if (node.Transform != Matrix4x4.Identity)
                {
                    throw new InvalidDataException(
                        $"Skinned mesh node {nodeIndex} has a non-identity transform whose bind semantics are undefined.");
                }
            }

            foreach (var child in node.ChildNodeIndices)
            {
                if ((uint)child >= (uint)source.Nodes.Count)
                {
                    throw new InvalidDataException($"Node {nodeIndex} references missing child {child}.");
                }
            }
        }

        foreach (var skin in source.Skins)
        {
            if (skin.JointNodeIndices.Length != skin.InverseBindMatrices.Length)
            {
                throw new InvalidDataException($"Skin '{skin.Name}' has mismatched joint and bind counts.");
            }

            if (skin.JointNodeIndices.Any(index => (uint)index >= (uint)source.Nodes.Count) ||
                (skin.SkeletonRootNodeIndex is { } root && (uint)root >= (uint)source.Nodes.Count))
            {
                throw new InvalidDataException($"Skin '{skin.Name}' references a missing node.");
            }
        }

        foreach (var root in SourceRoots(source))
        {
            if ((uint)root >= (uint)source.Nodes.Count)
            {
                throw new InvalidDataException($"Scene references missing root node {root}.");
            }
        }
    }

    private static List<int> SourceRoots(LegacyModelDocument source)
    {
        if (source.Scenes.Count > 0)
        {
            return source.Scenes.SelectMany(static scene => scene.RootNodeIndices).Distinct().ToList();
        }

        var children = source.Nodes.SelectMany(static node => node.ChildNodeIndices).ToHashSet();
        return Enumerable.Range(0, source.Nodes.Count).Where(index => !children.Contains(index)).ToList();
    }

    /// <summary>
    ///     Collects every mesh in a source document as one flat template, each node carrying the
    ///     transform its whole ancestry gives it.
    /// </summary>
    /// <remarks>
    ///     A level places rigid props by transform, so their reusable template is flat even when the
    ///     source groups meshes beneath transform-only nodes. Skinned documents bypass this method and
    ///     retain their complete graph.
    /// </remarks>
    private static void Flatten(
        LegacyModelDocument source, int nodeIndex, Matrix4x4 inherited, int meshOffset, List<TemplateNode> template)
    {
        var node = source.Nodes[nodeIndex];
        var transform = node.Transform * inherited;

        if (node.MeshIndex is { } meshIndex)
        {
            template.Add(new TemplateNode(node.Name, meshIndex + meshOffset, transform));
        }

        foreach (var childIndex in node.ChildNodeIndices)
        {
            Flatten(source, childIndex, transform, meshOffset, template);
        }
    }

    /// <summary>
    ///     Finds a file the level refers to by bare name.
    /// </summary>
    /// <param name="fromPath">The source file whose directory and parent tree are searched.</param>
    /// <param name="fileName">The companion's bare filename, whose extension filters recursive enumeration.</param>
    /// <param name="cancellationToken">Cancels before lookup, between yielded candidates and before returning.</param>
    /// <returns>The direct file or first recursive match, or null for missing or inaccessible companions.</returns>
    /// <exception cref="OperationCanceledException">Discovery is canceled, including when no companion exists.</exception>
    /// <remarks>
    ///     The game splits its data by type — <c>DATA1/omt/level1.omt</c> beside <c>DATA1/gam/Level1.gam</c>
    ///     — so a sibling lookup has to climb one level and search. The final enumeration also covers
    ///     case: the shipped names disagree between the two directories (<c>level1.omt</c> against
    ///     <c>Level1.gam</c>), which a case-sensitive filesystem would otherwise miss.
    ///     Cancellation cannot interrupt an individual filesystem enumeration step through nonmatching files.
    /// </remarks>
    internal static string? FindSibling(string fromPath, string fileName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(Path.GetFullPath(fromPath));
        if (directory is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }

        var direct = Path.Combine(directory, fileName);
        if (File.Exists(direct))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return direct;
        }

        var parent = Path.GetDirectoryName(directory);
        if (parent is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var path in Directory.EnumerateFiles(
                         parent, "*" + Path.GetExtension(fileName), SearchOption.AllDirectories))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return path;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>A mesh-bearing node of a merged document, ready to instance under a placement.</summary>
    private readonly record struct TemplateNode(string Name, int MeshIndex, Matrix4x4 Transform);

    /// <summary>
    ///     One cached complete Shared template for native composition, or the existing merged rigid/skinned
    ///     resources for public legacy assembly.
    /// </summary>
    private sealed class MeshTemplate(
        IReadOnlyList<TemplateNode> rigidNodes,
        LegacyModelDocument? skinnedSource,
        int meshOffset, ModelDocument? sharedSource = null)
    {
        public IReadOnlyList<TemplateNode> RigidNodes { get; } = rigidNodes;

        public LegacyModelDocument? SkinnedSource { get; } = skinnedSource;

        public int MeshOffset { get; } = meshOffset;

        /// <summary>The complete immutable template for the opt-in composition path; no graph is flattened.</summary>
        public ModelDocument? SharedSource { get; } = sharedSource;

        /// <summary>The number of mesh-bearing nodes in the retained shared, skinned or rigid template.</summary>
        public int Count
        {
            get
            {
                if (SharedSource is { } shared)
                    return shared.Nodes.Count(static node => node.MeshIndex is not null);
                if (SkinnedSource is { } source)
                    return source.Nodes.Count(static node => node.MeshIndex is not null);
                return RigidNodes.Count;
            }
        }

        public IEnumerable<int> MeshIndices => SkinnedSource is { } source
            ? source.Nodes
                .Where(static node => node.MeshIndex is not null)
                .Select(node => node.MeshIndex!.Value + MeshOffset)
            : RigidNodes.Select(static node => node.MeshIndex);
    }

    /// <summary>
    ///     Places an entity's visible body: a sprite billboard when the object declares one, and a 3D
    ///     mesh otherwise — resolved through properties first and the class table second.
    /// </summary>
    private sealed class EntityPlacer(string omtPath, LegacyModelDocument document, LevelAssemblyOptions options,
        OmSceneSource primarySource, LevelSceneComposition? composition, CancellationToken cancellationToken) : IDisposable
    {
        /// <summary>
        ///     Frames in the atom pickup's idle spin: <c>sprites.omt</c> canvases 0–7, the
        ///     <c>bneu0000</c>–<c>bneu0007</c> loop. The class also binds canvases 8–12
        ///     (<c>neut0009</c>–<c>neut0013</c>), but those are the collection burst — the atom
        ///     shattering into sparkles — played once on pickup, which a level view never shows.
        /// </summary>
        private const int AtomFrameCount = 8;

        /// <summary>One spin revolution: 16384 angle units at 20 units per millisecond.</summary>
        private const float AtomCycleMs = 16384f / 20f;

        /// <summary>The class table of the game this level belongs to, not whichever shipped first.</summary>
        private readonly GamClassTable _classes = GamClassTable.ForFile(omtPath);

        private readonly Dictionary<string, OmSceneSource?> _databases = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, MeshTemplate?> _meshTemplates = new(StringComparer.OrdinalIgnoreCase);
        // Composed ASE appearances have independent texture/opacity recipes. The legacy cache remains unchanged.
        private readonly Dictionary<(string FileName, AseAppearanceOptions Appearance), MeshTemplate?> _aseTemplates =
            new(AseTemplateRecipeComparer.Instance);
        private readonly Dictionary<string, SpriteQuad> _quads = new(StringComparer.Ordinal);
        private readonly HashSet<string> _reported = new(StringComparer.Ordinal);

        private readonly Dictionary<MeshTemplate, float> _templateBottoms =
            new(ReferenceEqualityComparer.Instance);

        private readonly List<string> _warnings = [];
        private int _atomGroups;
        private int _entityOrdinal;
        private string _placementIdentity = string.Empty;
        private AseCompanionIndex? _companions;
        private readonly LevelFloorQuery _floor = new(primarySource, cancellationToken);
        private GrannyTextureLibrary? _grannyTextures;

        private GameTextureLibrary? _textures;

        public int PlacedSprites { get; private set; }

        public int PlacedMeshes { get; private set; }

        public IReadOnlyList<string> Warnings => _warnings;

        /// <summary>Places a visible entity using the cached templates and retained companion sources.</summary>
        public void Place(GamObject entity)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (composition is not null)
                _placementIdentity = string.Create(CultureInfo.InvariantCulture,
                    $"entity:{_entityOrdinal++}:{entity.Tag} [{entity.ClassCode}]");
            if (!LevelEntityVisibility.PassesStoryGate(entity, options.StoryProgress))
            {
                return;
            }

            if (LevelEntityVisibility.HiddenAtSpawn(entity) && !options.IncludeEditorIcons)
            {
                return;
            }

            if (TryPlacePickupAtom(entity) || TryPlaceSprite(entity))
            {
                return;
            }

            if (options.IncludeEntityMeshes)
            {
                TryPlaceMesh(entity);
            }
        }

        /// <summary>
        ///     Places a Neutron pickup with the art its class draws, not the art its object declares.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         The 294 <c>C3DNeutron</c> and 70 <c>C3DRedNeutron</c> collectibles declare
        ///         <c>icons.omt</c> chunk 4 — their <em>editor placement icon</em>, which lands them in the
        ///         hidden editor layer and makes every atom in the game disappear. The game never draws
        ///         that icon: both constructors (<c>0x4329a0</c>, <c>0x43c370</c>) bind
        ///         <c>sprites.omt</c> canvases 0–12 — the <c>bneu</c> spin loop plus the collection
        ///         burst — at half opacity, and the red variant is the same art tinted (1.0, 0.2, 0.2).
        ///     </para>
        ///     <para>
        ///         The frames are placed as one node per frame, stacked on the entity, each tagged with its
        ///         place in the cycle so the viewer can play the spin. The cycle time comes from the sprite
        ///         base's <c>update_logic</c> at <c>0x441f70</c>: 20 angle units per millisecond around the
        ///         engine's 16384-unit circle is 819 ms per revolution.
        ///     </para>
        /// </remarks>
        private bool TryPlacePickupAtom(GamObject entity)
        {
            var tint = entity.ClassCode switch
            {
                "3NEU" => new Vector4(1f, 1f, 1f, 0.5f),
                "3RED" => new Vector4(1f, 0.2f, 0.2f, 0.5f),
                _ => default
            };

            if (tint == default)
            {
                return false;
            }

            if (!options.IncludeSprites)
            {
                // A pickup is a world sprite; a hidden layer must not re-surface it as an icon.
                return true;
            }

            var height = entity.GetWord("SpriteSize") ?? 100;
            var position = entity.Position;

            var placed = 0;
            for (var frame = 0; frame < AtomFrameCount; frame++)
            {
                var quad = ResolveQuad("sprites.omt", frame, tint);
                if (quad.MeshIndex < 0)
                {
                    continue;
                }

                if (composition is not null)
                {
                    composition.AddSpriteNode($"{entity.Tag} [{entity.ClassCode}] f{frame}", quad.MeshIndex,
                        Matrix4x4.CreateScale(height * quad.Aspect, height, 1f) *
                        Matrix4x4.CreateTranslation(position.X, position.Y, -position.Z),
                        new ModelFlipbook(_atomGroups, frame, AtomFrameCount, AtomCycleMs));
                    placed++;
                    continue;
                }

                var nodeIndex = document.Nodes.Count;
                document.Nodes.Add(new ModelNode
                {
                    Name = $"{entity.Tag} [{entity.ClassCode}] f{frame}",
                    MeshIndex = quad.MeshIndex,
                    Transform =
                        Matrix4x4.CreateScale(height * quad.Aspect, height, 1f) *
                        Matrix4x4.CreateTranslation(position.X, position.Y, -position.Z),
                    Billboard = ModelBillboard.Axial,
                    Flipbook = new ModelFlipbook(_atomGroups, frame, AtomFrameCount, AtomCycleMs)
                });
                document.Scenes[0].RootNodeIndices.Add(nodeIndex);
                placed++;
            }

            if (placed > 0)
            {
                _atomGroups++;
                PlacedSprites++;
            }

            return true;
        }

        /// <summary>
        ///     The colour an entity paints its sprite with, or white when it declares none.
        /// </summary>
        /// <remarks>
        ///     Several classes register <c>Red</c>, <c>Green</c> and <c>Blue</c> float properties and
        ///     tint their art with them — <c>C3DBalloon</c>'s constructor at <c>0x40f710</c> is the
        ///     clearest case, registering the three with defaults 1.0, 0.1, 0.1 next to its
        ///     <c>sprites.omt</c> binding. Every balloon in the game shares one grey balloon canvas and
        ///     differs only in these numbers, so ignoring them renders the lot white. 147 entities
        ///     across <c>3BAL</c>, <c>3BUT</c>, <c>3LIO</c>, <c>3STE</c> and <c>3ANI</c> carry them.
        ///     <c>Alpha</c> rides along where a class registers it.
        /// </remarks>
        private static Vector4 SpriteTint(GamObject entity)
        {
            var red = entity.GetReal("Red");
            var green = entity.GetReal("Green");
            var blue = entity.GetReal("Blue");
            if (red is null && green is null && blue is null)
            {
                return Vector4.One;
            }

            return new Vector4(
                Math.Clamp(red ?? 1f, 0f, 1f),
                Math.Clamp(green ?? 1f, 0f, 1f),
                Math.Clamp(blue ?? 1f, 0f, 1f),
                Math.Clamp(entity.GetReal("Alpha") ?? 1f, 0f, 1f));
        }

        /// <summary>
        ///     Whether the sprite belongs in the editor layer rather than the world.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         The engine decides this per class, not per container. <c>CEditor::ResetLevel</c>
        ///         (<c>0x46e570</c> in the first game, <c>0x4a8ad0</c> in the sequel) hides every object
        ///         whose constructor raised the byte at <c>object+0xd0</c>, and the editor branch that would
        ///         spare them is dead code in both shipped executables. A class that re-shows itself in its
        ///         own <c>CreateSprite</c> is exempt — that is what <c>spriteGate</c> records, and the
        ///         property it names is then checked by the ordinary spawn rules.
        ///     </para>
        ///     <para>
        ///         Raising the byte is a starting state, not a verdict: a class that shows itself again
        ///         afterwards is world art. <c>C3DPickupItem</c> does it in <c>CreateSprite</c> — that is
        ///         what <c>spriteGate</c> records — while arrows do it from their story gate and the first
        ///         game's checkpoints do it by chaining, which is what <c>selfShows</c> records. Arrows mark
        ///         the doors the player can enter; checkpoint flags stand one at a time.
        ///     </para>
        ///     <para>
        ///         The container name is kept as a second test because it is how the first game's markers
        ///         were found originally, and because it still catches a row that names an icon database
        ///         while its class does not raise the byte.
        ///     </para>
        /// </remarks>
        private bool IsEditorMarker(GamObject entity, string database)
        {
            if (_classes.Find(entity.ClassCode) is
                { EditorOnly: true, SpriteGate: null, SelfShows: null })
            {
                return true;
            }

            return EditorIconDatabases.Contains(database, StringComparer.OrdinalIgnoreCase);
        }

        private bool TryPlaceSprite(GamObject entity)
        {
            var database = entity.GetText("SpriteDatabase");
            if (string.IsNullOrEmpty(database) || entity.Get("SpriteIndex") is null)
            {
                return false;
            }

            if (_classes.Find(entity.ClassCode)?.IgnoresGamSprite == true)
            {
                // The class installs its own canvas and never reads the row: the row's value is a
                // stale editor marker. Not a sprite, and not a reason to look for a mesh either.
                return true;
            }

            var isEditorIcon = IsEditorMarker(entity, database);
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

            var quad = ResolveQuad(database, chunkId, SpriteTint(entity));
            if (quad.MeshIndex < 0)
            {
                return false;
            }

            var position = entity.Position;
            var transform =
                Matrix4x4.CreateScale(height * quad.Aspect, height, 1f) *
                Matrix4x4.CreateTranslation(position.X, position.Y, -position.Z);

            if (composition is not null)
            {
                composition.AddSpriteNode($"{entity.Tag} [{entity.ClassCode}]", quad.MeshIndex, transform);
                PlacedSprites++;
                return true;
            }

            var nodeIndex = document.Nodes.Count;
            document.Nodes.Add(new ModelNode
            {
                Name = $"{entity.Tag} [{entity.ClassCode}]",
                MeshIndex = quad.MeshIndex,
                Transform = transform,
                Billboard = ModelBillboard.Axial
            });
            document.Scenes[0].RootNodeIndices.Add(nodeIndex);
            PlacedSprites++;
            return true;
        }

        /// <summary>
        ///     Places an entity's 3D body.
        /// </summary>
        /// <remarks>
        ///     Resolution order mirrors the engine: an explicit <c>OmtDatabase</c>/<c>OmtIndex</c> or
        ///     <c>ASEFile</c> property wins, then the class's compiled-in container, then the class's
        ///     <c>.ASE</c> mesh. Classes with none of these are logic objects with no body.
        /// </remarks>
        private void TryPlaceMesh(GamObject entity)
        {
            var template = ResolveMeshTemplate(entity);
            if (template is not { Count: > 0 })
            {
                return;
            }

            // Two negations that mostly cancel. OMediaElement::compute_hxform applies the entity's
            // angles *negated* — rotate(Y, -angley), then X, then Z — and glTF then mirrors Z,
            // which flips the sense of rotations about X and Y but leaves Z alone. Net result: X
            // and Y keep the authored sign, Z takes the opposite one, and the order is Y, X, Z.
            // Verified against the engine's own sources and against level1's DOORGRILL2, whose
            // grill only fills the tunnel mouth at the sign below.
            var rotation = entity.RotationDegrees * (MathF.PI / 180f);
            var position = entity.Position;
            var transform =
                Matrix4x4.CreateRotationY(rotation.Y) *
                Matrix4x4.CreateRotationX(rotation.X) *
                Matrix4x4.CreateRotationZ(-rotation.Z) *
                Matrix4x4.CreateTranslation(position.X, position.Y + GroundLift(template, position), -position.Z);

            if (composition is not null)
            {
                composition.Add(_placementIdentity, template.SharedSource ??
                    throw new InvalidOperationException("Shared placement requires a complete prepared template."), transform);
                PlacedMeshes++;
                return;
            }

            var parentIndex = document.Nodes.Count;
            document.Nodes.Add(new ModelNode
            {
                Name = $"{entity.Tag} [{entity.ClassCode}]",
                Transform = transform
            });
            document.Scenes[0].RootNodeIndices.Add(parentIndex);

            InstantiateTemplate(template, parentIndex);

            PlacedMeshes++;
        }

        /// <summary>Instantiates either flattened rigid nodes or one fresh copy of a skinned graph.</summary>
        private void InstantiateTemplate(MeshTemplate template, int parentIndex)
        {
            if (template.SkinnedSource is not { } source)
            {
                foreach (var child in template.RigidNodes)
                {
                    var childIndex = document.Nodes.Count;
                    document.Nodes.Add(new ModelNode
                    {
                        Name = child.Name,
                        MeshIndex = child.MeshIndex,
                        Transform = child.Transform
                    });
                    document.Nodes[parentIndex].ChildNodeIndices.Add(childIndex);
                }

                return;
            }

            var nodeOffset = document.Nodes.Count;
            var skinOffset = document.Skins.Count;

            // All source nodes are cloned in source order, so the map is a checked constant offset.
            for (var sourceIndex = 0; sourceIndex < source.Nodes.Count; sourceIndex++)
            {
                var node = source.Nodes[sourceIndex];
                document.Nodes.Add(new ModelNode
                {
                    Name = node.Name,
                    MeshIndex = node.MeshIndex is { } meshIndex
                        ? meshIndex + template.MeshOffset
                        : null,
                    SkinIndex = node.SkinIndex is { } skinIndex
                        ? skinIndex + skinOffset
                        : null,
                    Transform = node.Transform,
                    LocalTrs = node.LocalTrs,
                    Billboard = node.Billboard,
                    Sky = node.Sky,
                    Flipbook = node.Flipbook
                });
            }

            for (var sourceIndex = 0; sourceIndex < source.Nodes.Count; sourceIndex++)
            {
                foreach (var child in source.Nodes[sourceIndex].ChildNodeIndices)
                {
                    document.Nodes[nodeOffset + sourceIndex].ChildNodeIndices.Add(nodeOffset + child);
                }
            }

            foreach (var skin in source.Skins)
            {
                document.Skins.Add(new ModelSkin
                {
                    Name = skin.Name,
                    JointNodeIndices = skin.JointNodeIndices.Select(index => nodeOffset + index).ToArray(),
                    JointNames = skin.JointNames is null ? null : Array.AsReadOnly(skin.JointNames.ToArray()),
                    InverseBindMatrices = [.. skin.InverseBindMatrices],
                    SkeletonRootNodeIndex = skin.SkeletonRootNodeIndex is { } root
                        ? nodeOffset + root
                        : null
                });
            }

            foreach (var root in SourceRoots(source))
            {
                document.Nodes[parentIndex].ChildNodeIndices.Add(nodeOffset + root);
            }
        }

        /// <summary>
        ///     How far up an entity must move so its body is not buried in the floor. Zero when it
        ///     already stands clear.
        /// </summary>
        /// <remarks>
        ///     A character's Biped origin sits at the hips, with the feet 65 units below it, and the
        ///     designers dropped spawn points at roughly floor height — Jimmy enters
        ///     <c>level1b</c> at 27 with the lab floor at −1, which draws him shin-deep in it. The
        ///     engine never shows that pose because its walkers settle onto the ground on the first
        ///     tick. Raising is the only correction made: an entity spawned in mid-air is left there
        ///     rather than dropped, since a wrong drop is far more visible than a wrong hover.
        /// </remarks>
        private float GroundLift(MeshTemplate template, Vector3 position)
        {
            if (_floor.FindFloorBelow(position) is not { } floor)
            {
                return 0f;
            }

            var feet = position.Y + TemplateBottom(template);
            var lift = floor - feet;

            return lift > 0f ? lift : 0f;
        }

        /// <summary>The template's lowest vertex, relative to the entity origin.</summary>
        /// <remarks>
        ///     Computed before the entity's rotation, which is overwhelmingly about Y alone and leaves
        ///     the height of the lowest point unchanged.
        /// </remarks>
        private float TemplateBottom(MeshTemplate template)
        {
            if (_templateBottoms.TryGetValue(template, out var cached))
            {
                return cached;
            }

            if (template.SharedSource is { } shared)
            {
                var preparedBottom = LevelSceneComposition.MeasureRestBottom(shared, cancellationToken);
                _templateBottoms[template] = preparedBottom;
                return preparedBottom;
            }

            var bottom = 0f;
            if (template.SkinnedSource is not { } source)
            {
                foreach (var child in template.RigidNodes)
                {
                    foreach (var primitive in document.Meshes[child.MeshIndex].Primitives)
                    {
                        foreach (var vertex in primitive.Vertices)
                        {
                            bottom = MathF.Min(
                                bottom, Vector3.Transform(vertex.Position, child.Transform).Y);
                        }
                    }
                }
            }
            else
            {
                var world = SourceWorldTransforms(source);
                for (var nodeIndex = 0; nodeIndex < source.Nodes.Count; nodeIndex++)
                {
                    var node = source.Nodes[nodeIndex];
                    if (node.MeshIndex is not { } sourceMeshIndex)
                    {
                        continue;
                    }

                    var mesh = document.Meshes[template.MeshOffset + sourceMeshIndex];
                    var skin = node.SkinIndex is { } skinIndex ? source.Skins[skinIndex] : null;
                    foreach (var primitive in mesh.Primitives)
                    {
                        for (var vertexIndex = 0; vertexIndex < primitive.Vertices.Length; vertexIndex++)
                        {
                            var position = skin is not null &&
                                           primitive.VertexSkin is { } bindings &&
                                           vertexIndex < bindings.Count
                                ? BindPosition(
                                    primitive.Vertices[vertexIndex].Position,
                                    bindings[vertexIndex], skin, world)
                                : Vector3.Transform(
                                    primitive.Vertices[vertexIndex].Position,
                                    world[nodeIndex]);
                            bottom = MathF.Min(bottom, position.Y);
                        }
                    }
                }
            }

            _templateBottoms[template] = bottom;
            return bottom;
        }

        private static Matrix4x4[] SourceWorldTransforms(LegacyModelDocument source)
        {
            var world = new Matrix4x4[source.Nodes.Count];
            var state = new byte[source.Nodes.Count];

            void Visit(int index, Matrix4x4 inherited)
            {
                if (state[index] == 2)
                {
                    return;
                }

                if (state[index] == 1)
                {
                    throw new InvalidDataException($"Node graph for '{source.Name}' contains a cycle.");
                }

                state[index] = 1;
                world[index] = source.Nodes[index].Transform * inherited;
                foreach (var child in source.Nodes[index].ChildNodeIndices)
                {
                    Visit(child, world[index]);
                }

                state[index] = 2;
            }

            foreach (var root in SourceRoots(source))
            {
                Visit(root, Matrix4x4.Identity);
            }

            for (var index = 0; index < source.Nodes.Count; index++)
            {
                if (state[index] == 0)
                {
                    Visit(index, Matrix4x4.Identity);
                }
            }

            return world;
        }

        private static Vector3 BindPosition(
            Vector3 position, ModelVertexSkin binding, ModelSkin skin, Matrix4x4[] world)
        {
            var result = Vector3.Zero;
            for (var influence = 0; influence < 4; influence++)
            {
                var weight = Component(binding.Weights, influence);
                var joint = (int)Component(binding.Joints, influence);
                if (weight <= 0f || (uint)joint >= (uint)skin.JointNodeIndices.Length)
                {
                    continue;
                }

                var jointNode = skin.JointNodeIndices[joint];
                var bind = skin.InverseBindMatrices[joint] * world[jointNode];
                result += Vector3.Transform(position, bind) * weight;
            }

            return result;
        }

        private static float Component(Vector4 value, int index)
        {
            return index switch
            {
                0 => value.X,
                1 => value.Y,
                2 => value.Z,
                _ => value.W
            };
        }

        private MeshTemplate? ResolveMeshTemplate(GamObject entity)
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

            var entry = _classes.Find(entity.ClassCode);
            if (entry is null)
            {
                return null;
            }

            // Granny first: the sequel moved its characters there, and those classes keep an .ASE
            // for a prop — Jimmy's stratosphere bubble — which is not the body.
            if (entry.Grn is not null && GrannyTemplate(entry.Grn) is { Count: > 0 } granny)
            {
                return granny;
            }

            if (entry.Omt is not null)
            {
                return ShapeTemplate(entry.Omt, entry.OmtIndex ?? -1);
            }

            return AseTemplateForClass(entry);
        }

        /// <summary>Returns the shared template for a Granny mesh, merging it on first use.</summary>
        private MeshTemplate? GrannyTemplate(string fileName)
        {
            var key = $"grn:{fileName}";
            if (_meshTemplates.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var template = BuildGrannyTemplate(fileName);
            _meshTemplates[key] = template;

            return template;
        }

        /// <summary>Prepares the model once, adding only a verified registered idle to composed previews.</summary>
        /// <param name="fileName">The model reference resolved by the existing class and companion rules.</param>
        /// <returns>The reusable complete template, or null when no readable drawable model exists.</returns>
        /// <remarks>Automatic idle failures retain the model in rest pose with a warning. The public legacy
        /// assembly route keeps its original static behavior and source-art resolution.</remarks>
        private MeshTemplate? BuildGrannyTemplate(string fileName)
        {
            var path = FindSibling(omtPath, fileName, cancellationToken);
            if (path is null)
            {
                Warn($"Granny mesh '{fileName}' was not found beside the level.");
                return null;
            }

            try
            {
                var bytes = SourceFileRead.ReadAllBytes(path, GrannyModelLoader.MaximumSourceBytes,
                    cancellationToken: cancellationToken);
                var grn = GrannyFile.Parse(bytes, Path.GetFileName(path));
                cancellationToken.ThrowIfCancellationRequested();
                _grannyTextures ??= new GrannyTextureLibrary(GameTextureLibrary.FindInstalledRoot(
                    Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(path))) ?? ".", cancellationToken));

                if (composition is not null)
                {
                    _grannyTextures.ResetMaterialContext();
                    var prepared = LevelGrannySceneBuilder.Build(grn, path, Path.GetFileNameWithoutExtension(fileName),
                        name => _grannyTextures.Resolve(path, name, cancellationToken), cancellationToken,
                        name => _grannyTextures.ResolveMaterial(path, name, cancellationToken));
                    if (prepared.Warning is { } warning) Warn(warning);
                    return prepared.Scene is null ? null : new MeshTemplate([], null, 0, prepared.Scene);
                }

                var built = GrnModelBuilder.Build(
                    grn,
                    Path.GetFileNameWithoutExtension(fileName),
                    name => _grannyTextures.Resolve(path, name, cancellationToken));

                // Animation-only files carry no mesh; a class bound to one has no body to place.
                return built is null ? null : MergeDocument(document, built);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException)
            {
                Warn($"Granny mesh '{fileName}' could not be read: {ex.Message}");
                return null;
            }
        }

        /// <summary>Returns the shared template for a class's <c>.ASE</c> body.</summary>
        /// <remarks>
        ///     The class table lists every mesh a class registers, but only one of them carries the
        ///     surface (see <see cref="AseCompanionIndex" />), so candidates are tried until one has
        ///     texture coordinates. The rest pose is the shortest <c>…stop</c> name: preferring merely
        ///     <em>a</em> stop file placed Jimmy as <c>jimscooterstop</c> — a pose stream with no
        ///     surface at all — instead of <c>jimstop</c>.
        /// </remarks>
        private MeshTemplate? AseTemplateForClass(GamClassEntry entry)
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

        private MeshTemplate? BuildClassAseTemplate(GamClassEntry entry)
        {
            foreach (var candidate in CandidateMeshesFor(entry))
            {
                var path = FindSibling(omtPath, candidate, cancellationToken);
                if (path is null)
                {
                    continue;
                }

                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var scene = AseParser.ParseFile(path);
                    cancellationToken.ThrowIfCancellationRequested();
                    var hasSurface = scene.Objects.Any(static o =>
                        o.Frames.Count > 0 && o.Frames[0].TexCoords.Length > 0);
                    if (!hasSurface)
                    {
                        continue;
                    }

                    _textures ??= GameTextureLibrary.ForFile(omtPath, cancellationToken: cancellationToken);
                    if (composition is not null)
                        return PrepareAseTemplate(candidate, scene, null,
                            new AseAppearanceOptions(additiveOpacity: AdditiveEffects.StrengthFor(entry.Class)));
                    var source = AseSceneBuilder.Build(scene, _textures, cancellationToken: cancellationToken);
                    var merged = MergeDocument(document, source);
                    ApplyAdditiveBlend(entry, merged);
                    return merged;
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

        /// <summary>
        ///     Switches a class's freshly merged materials to additive, matching the blend its
        ///     constructor sets at runtime. See <see cref="AdditiveEffects" />.
        /// </summary>
        private void ApplyAdditiveBlend(GamClassEntry entry, MeshTemplate? template)
        {
            if (template is null || AdditiveEffects.StrengthFor(entry.Class) is not { } alpha)
            {
                return;
            }

            // Scoped to this class's own meshes, so ordinary geometry sharing the document is
            // untouched.
            var materials = template.MeshIndices
                .SelectMany(meshIndex => document.Meshes[meshIndex].Primitives)
                .Select(primitive => primitive.MaterialIndex)
                .Where(index => index >= 0)
                .Distinct()
                .Select(index => document.Materials[index]);

            AdditiveEffects.Apply(materials, alpha);
        }

        /// <summary>A class's meshes, most-likely rest pose first.</summary>
        /// <remarks>
        ///     The ASE class table covers the first game only. The sequel's classes carry their own
        ///     list, recovered the same way from its own executable, and it is ordered by the same rule:
        ///     a <c>…stop</c> pose before an animation, and the shortest name before a longer one.
        /// </remarks>
        private static IEnumerable<string> CandidateMeshesFor(GamClassEntry entry)
        {
            if (AseClassTable.Default.ByClass.TryGetValue(entry.Class, out var rows) && rows.Count > 0)
            {
                return RestPoseFirst(rows.Select(static row => row.Ase));
            }

            if (entry.AseFiles is { Count: > 0 } own)
            {
                return RestPoseFirst(own);
            }

            return entry.Ase is null ? [] : [entry.Ase];
        }

        private static IEnumerable<string> RestPoseFirst(IEnumerable<string> meshes)
        {
            return meshes
                .OrderBy(static ase =>
                    Path.GetFileNameWithoutExtension(ase)
                        .EndsWith("stop", StringComparison.OrdinalIgnoreCase)
                        ? 0
                        : 1)
                .ThenBy(static ase => ase.Length);
        }

        /// <summary>Returns the shared template for a container shape, merging it on first use.</summary>
        private MeshTemplate? ShapeTemplate(string database, int chunkId)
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

        /// <summary>Converts one companion shape or scene through its cached directory and bounded leaf streams.</summary>
        private MeshTemplate? BuildShapeTemplate(string database, int chunkId)
        {
            try
            {
                var container = LoadDatabase(database);
                if (container is null) return null;
                var entry = chunkId < 0 ? null : container.Entries
                    .FirstOrDefault(e => e.Directory == OmtFile.ShapeType && e.Id == chunkId);
                if (chunkId >= 0 && entry is null)
                {
                    Warn($"Container '{database}' has no shape with chunk id {chunkId}.");
                    return null;
                }
                if (composition is not null)
                {
                    ModelDocument prepared;
                    if (entry is null)
                        prepared = OmtModelAppearanceBuilder.BuildScene(container, database, sourceIdentity: container.Path,
                            cancellationToken: cancellationToken);
                    else
                    {
                        var identity = string.Create(CultureInfo.InvariantCulture,
                            $"{container.Path}/omt-shape:{container.GetOrdinal(entry)}");
                        prepared = OmtModelAppearanceBuilder.BuildShape(container, entry, entry.Name,
                            sourceIdentity: identity, cancellationToken: cancellationToken);
                    }
                    return new MeshTemplate([], null, 0, prepared);
                }
                LegacyModelDocument shapeDocument;
                if (entry is null)
                {
                    // No compiled-in id means the class shows the whole container (the camel, the
                    // Yokian ship) — they hold exactly the shapes the object needs.
                    shapeDocument = OmSceneBuilder.BuildScene(container, database, cancellationToken: cancellationToken);
                }
                else
                {
                    shapeDocument = OmSceneBuilder.BuildShape(container, entry, entry.Name, cancellationToken: cancellationToken);
                }

                return MergeDocument(document, shapeDocument);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                Warn($"Container '{database}' could not be read: {ex.Message}");
                return null;
            }
        }

        /// <summary>Returns the shared template for an <c>.ASE</c> mesh, merging it on first use.</summary>
        private MeshTemplate? AseTemplate(string fileName, string? pngFile)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (composition is not null)
            {
                var recipe = (fileName, new AseAppearanceOptions(pngFile));
                if (_aseTemplates.TryGetValue(recipe, out var prepared)) return prepared;
                prepared = BuildAseTemplate(fileName, pngFile);
                cancellationToken.ThrowIfCancellationRequested();
                _aseTemplates[recipe] = prepared;
                return prepared;
            }
            var key = $"ase:{fileName}";
            if (_meshTemplates.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var template = BuildAseTemplate(fileName, pngFile);
            _meshTemplates[key] = template;
            return template;
        }

        private MeshTemplate? BuildAseTemplate(string fileName, string? pngFile)
        {
            var path = FindSibling(omtPath, fileName, cancellationToken);
            if (path is null)
            {
                Warn($"Mesh '{fileName}' was not found beside the level.");
                return null;
            }

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var scene = AseParser.ParseFile(path);
                cancellationToken.ThrowIfCancellationRequested();
                _textures ??= GameTextureLibrary.ForFile(omtPath, cancellationToken: cancellationToken);

                // A pose stream carries no surface of its own; borrow a topology-matching sibling's.
                AseScene? donor = null;
                if (!scene.Objects.Any(static o => o.Frames.Count > 0 && o.Frames[0].TexCoords.Length > 0))
                {
                    _companions ??= new AseCompanionIndex(Path.GetDirectoryName(path) ?? ".");
                    cancellationToken.ThrowIfCancellationRequested();
                    donor = _companions.FindDonor(scene, path);
                    cancellationToken.ThrowIfCancellationRequested();
                }

                if (composition is not null)
                    return PrepareAseTemplate(fileName, scene, donor, new AseAppearanceOptions(pngFile));
                var aseDocument = AseSceneBuilder.Build(scene, _textures, donor, cancellationToken);

                // Doors placed through an ASEFile property name their texture in a sibling PNGFile
                // property rather than in the mesh; honour it when the mesh resolved nothing.
                if (aseDocument.Textures.Count == 0 && !string.IsNullOrEmpty(pngFile))
                {
                    var texture = _textures.Resolve(pngFile, cancellationToken);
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

        /// <summary>Reuses an exact immutable ASE appearance recipe and prepares complete Shared geometry directly.</summary>
        /// <param name="fileName">The resolved game's mesh reference, independent of the entity label.</param>
        /// <param name="scene">Borrowed parser output from the existing file-selection policy.</param>
        /// <param name="donor">The surface selected by the unchanged companion policy.</param>
        /// <param name="appearance">The complete fallback and class-opacity recipe.</param>
        /// <returns>One cached immutable template, shared only by equal mesh and appearance choices.</returns>
        /// <remarks>Existing parser and game-library IO remains synchronous, with cancellation checked around it;
        /// direct geometry and material preparation additionally checks its own bounded loops.</remarks>
        private MeshTemplate PrepareAseTemplate(string fileName, AseScene scene, AseScene? donor,
            AseAppearanceOptions appearance)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = (fileName, appearance);
            if (_aseTemplates.TryGetValue(key, out var cached) && cached is not null) return cached;
            var prepared = AseModelAppearanceBuilder.Build(scene, _textures, donor, appearance, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            // Meshless helper-only sources remain a no-body result, as on the legacy route.
            var template = prepared.Meshes.Count == 0 ? new MeshTemplate([], null, 0)
                : new MeshTemplate([], null, 0, prepared);
            _aseTemplates[key] = template;
            return template;
        }

        /// <summary>
        ///     Returns the shared unit quad for one sprite and tint, building it on first use.
        /// </summary>
        private SpriteQuad ResolveQuad(string database, int chunkId, Vector4 tint)
        {
            var key = string.Create(
                CultureInfo.InvariantCulture, $"{database.ToLowerInvariant()}#{chunkId}#{tint}");
            if (_quads.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var quad = BuildQuad(database, chunkId, tint);
            _quads[key] = quad;
            return quad;
        }

        /// <summary>Decodes one retained companion canvas and reuses its quad for subsequent placements.</summary>
        private SpriteQuad BuildQuad(string database, int chunkId, Vector4 tint)
        {
            var missing = new SpriteQuad(-1, 1f);
            OmSceneSource? container;
            ArchiveEntry? entry;
            try
            {
                container = LoadDatabase(database);
                if (container is null) return missing;
                entry = container.Entries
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
                using var payload = container.OpenRead(entry, cancellationToken);
                texture = CanvasTexture.Create(payload, entry, cancellationToken);
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException)
            {
                Warn($"Sprite '{entry.Name}' in '{database}' failed to decode: {ex.Message}");
                return missing;
            }

            if (composition is not null)
            {
                var index = composition.AddSpriteQuad($"sprite_{entry.Name}", texture, tint, SpriteAlphaMode(texture, tint));
                return new SpriteQuad(index, texture.Height > 0 ? (float)texture.Width / texture.Height : 1f);
            }

            var textureIndex = document.Textures.Count;
            document.Textures.Add(texture);

            var materialIndex = document.Materials.Count;
            document.Materials.Add(new RenderMaterial
            {
                Name = $"sprite_{entry.Name}",
                BaseColor = tint,
                TextureIndex = textureIndex,
                DoubleSided = true,
                Unlit = true,
                AlphaMode = SpriteAlphaMode(texture, tint)
            });

            var meshIndex = document.Meshes.Count;
            var mesh = new ModelMesh { Name = $"sprite_{entry.Name}" };
            mesh.Primitives.Add(BuildUnitQuad(entry.Name, materialIndex));
            document.Meshes.Add(mesh);

            var aspect = texture.Height > 0 ? (float)texture.Width / texture.Height : 1f;
            return new SpriteQuad(meshIndex, aspect);
        }

        /// <summary>
        ///     How a sprite's alpha is drawn. Colour-keyed cut-outs alpha-test, which keeps depth
        ///     writes on where blending would make hundreds of overlapping canopies sort against each
        ///     other; a translucent tint has to blend regardless — that is what makes the atoms glow.
        /// </summary>
        private static ModelAlphaMode SpriteAlphaMode(ModelTexture texture, Vector4 tint)
        {
            if (tint.W < 1f || texture.HasSoftAlpha)
            {
                return ModelAlphaMode.Blend;
            }

            return texture.HasTransparency ? ModelAlphaMode.Mask : ModelAlphaMode.Opaque;
        }

        /// <summary>
        ///     A 1×1 quad centred on the origin, facing +Z.
        /// </summary>
        /// <remarks>
        ///     Unit-sized so that every placement of the same sprite shares one mesh and differs only by
        ///     its node transform — which is also what lets the viewer spin each copy to face the camera
        ///     independently.
        /// </remarks>
        private static ModelPrimitive BuildUnitQuad(string name, int materialIndex)
        {
            var normal = new Vector3(0f, 0f, 1f);

            ModelVertex Corner(float x, float y, float u, float v)
            {
                return new ModelVertex(new Vector3(x, y, 0f), normal, Vector4.One, new Vector2(u, v));
            }

            return new ModelPrimitive
            {
                Name = $"sprite_{name}",
                MaterialIndex = materialIndex,
                Vertices =
                [
                    Corner(-0.5f, -0.5f, 0f, 1f),
                    Corner(0.5f, -0.5f, 1f, 1f),
                    Corner(0.5f, 0.5f, 1f, 0f),
                    Corner(-0.5f, 0.5f, 0f, 0f)
                ],
                Indices = [0, 1, 2, 0, 2, 3]
            };
        }

        /// <summary>Caches retained companion handles and directory metadata, including unavailable-file results.</summary>
        private OmSceneSource? LoadDatabase(string fileName)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_databases.TryGetValue(fileName, out var cached))
            {
                return cached;
            }

            OmSceneSource? data = null;
            var path = FindSibling(omtPath, fileName, cancellationToken);
            if (path is null)
            {
                Warn($"Sprite database '{fileName}' was not found beside the level.");
            }
            else
            {
                try
                {
                    data = OmSceneSource.Open(path, cancellationToken: cancellationToken);
                }
                catch (IOException ex)
                {
                    Warn($"Sprite database '{fileName}' could not be opened: {ex.Message}");
                }
            }

            _databases[fileName] = data;
            return data;
        }

        /// <summary>Releases retained companion handles after all converted data has become independently owned.</summary>
        public void Dispose()
        {
            foreach (var source in _databases.Values) source?.Dispose();
            _databases.Clear();
        }

        /// <summary>Records a warning once. A missing database would otherwise repeat per entity.</summary>
        private void Warn(string message)
        {
            if (_reported.Add(message))
            {
                _warnings.Add(message);
            }
        }

        /// <summary>One shared quad per sprite, with the aspect ratio its texture wants.</summary>
        private readonly record struct SpriteQuad(int MeshIndex, float Aspect);
    }
}
