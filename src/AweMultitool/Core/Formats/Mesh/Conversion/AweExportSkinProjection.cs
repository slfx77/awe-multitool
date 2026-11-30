using System.Text.Json.Nodes;
using SharpGLTF.Geometry.VertexTypes;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Snapshots the historical four-slot skin representation for compatible shared export.</summary>
internal static class AweExportSkinProjection
{
    /// <summary>Projects extended bindings through the same four-slot toolkit representation as the legacy writer.</summary>
    /// <param name="source">The complete prepared source, whose objects and buffers are never modified.</param>
    /// <param name="cancellationToken">Cancellation checked while visiting attachments, primitives and vertices.</param>
    /// <param name="force">Whether repaired attributes require the historical projection even without extended bindings.</param>
    /// <param name="browserOutput">Whether to retain the browser's existing metadata key instead of declaring interchange projection.</param>
    /// <returns>The source without extended bindings, otherwise a snapshot sharing unchanged source content.</returns>
    /// <exception cref="InvalidDataException">Source metadata is not object-shaped or already declares this projection.</exception>
    /// <remarks>Browser output and repaired ordinary interchange apply this policy. Skinned mesh variants are cached by source mesh
    /// and palette length, exactly as in the legacy writer. Rigid variants ignore skin attributes and retain morph
    /// targets; skinned variants omit morph targets as the historical skinned builder did. Complete source bindings,
    /// original skin metadata and native/file admission remain unchanged. The caller retains its existing attribute
    /// completeness and specialized-source admission checks before requesting this snapshot.</remarks>
    internal static LegacyModelDocument Prepare(LegacyModelDocument source, CancellationToken cancellationToken, bool force = false,
        bool browserOutput = true)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        if (!force && !GltfModelExporter.HasExtendedSkinInfluences(source, cancellationToken)) return source;

        var metadataName = browserOutput ? "aweBrowserSkinProjection" : "aweExportSkinProjection";
        var extras = SourceExtras(source, metadataName);
        var metadata = new JsonArray();
        var result = Snapshot(source);
        result.Meshes.AddRange(source.Meshes);
        var assigned = new bool[source.Meshes.Count];
        var variants = new Dictionary<(int MeshIndex, int? JointCount), int>();
        foreach (var node in source.Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (node.MeshIndex is not { } meshIndex || (uint)meshIndex >= (uint)source.Meshes.Count)
            {
                result.Nodes.Add(node);
                continue;
            }

            int? jointCount = node.SkinIndex is { } skinIndex && (uint)skinIndex < (uint)source.Skins.Count
                ? source.Skins[skinIndex].JointNodeIndices.Length : null;
            var key = (meshIndex, jointCount);
            if (!variants.TryGetValue(key, out var projectedIndex))
            {
                var original = source.Meshes[meshIndex];
                var projected = ProjectMesh(original, jointCount, cancellationToken);
                projectedIndex = assigned[meshIndex] ? result.Meshes.Count : meshIndex;
                if (assigned[meshIndex]) result.Meshes.Add(projected);
                else result.Meshes[meshIndex] = projected;
                assigned[meshIndex] = true;
                variants.Add(key, projectedIndex);
                metadata.Add(MeshMetadata(original, meshIndex, projectedIndex, jointCount, cancellationToken));
            }

            result.Nodes.Add(projectedIndex == meshIndex ? node : RemapNode(node, projectedIndex, cancellationToken));
        }

        // Shared validates every mesh before removing unused scene content. Unattached geometry must not
        // reintroduce complete skin rows that the retained writer never inspected or emitted.
        for (var index = 0; index < source.Meshes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (assigned[index]) continue;
            result.Meshes[index] = ProjectMesh(source.Meshes[index], null, cancellationToken);
            metadata.Add(MeshMetadata(source.Meshes[index], index, index, null, cancellationToken));
        }

        extras.Add(metadataName, new JsonObject
        {
            ["version"] = 1,
            ["policy"] = browserOutput ? "legacy-four-slot-browser" : "legacy-four-slot-interchange",
            ["jointIndexPolicy"] = "truncate-and-clamp-to-zero",
            ["weightPolicy"] = "SharpGLTF.VertexJoints4",
            ["meshes"] = metadata
        });
        result.ExtrasJson = SceneJson.Serialize(extras);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Preserves the historical skinned writer's first-visit hierarchy and attachment admission.</summary>
    /// <param name="source">An export-only snapshot; its content, bindings and hierarchy remain unchanged.</param>
    /// <param name="retainedNodes">The source node identities reached by the caller's matching historical traversal.</param>
    /// <param name="cancellationToken">Cancellation observed during node, edge, palette and animation traversal.</param>
    /// <returns>A snapshot retaining source node indices, one explicit scene and only used, reachable palettes.</returns>
    /// <exception cref="InvalidDataException">Source metadata is not object-shaped or collides with reserved provenance.</exception>
    /// <exception cref="ArgumentException">The supplied retained set differs from the historical traversal, or a retained matrix is invalid.</exception>
    /// <exception cref="InvalidOperationException">A retained standard animation target cannot supply historical TRS.</exception>
    /// <remarks>Unreachable nodes become unreferenced identity placeholders. Invalid skin references act rigid;
    /// an attachment whose skin requires an absent joint is omitted. Original skeleton-root declarations were
    /// ignored by the old writer, so this export projection records them and lets Shared infer the emitted root.
    /// Standard animation targets use the pinned toolkit's matrix decomposition; matrix-track targets remain raw.
    /// Retained nodes carry effective sky intent inherited only through their accepted first-visit parent edges.
    /// Source/native admission does not use this policy. Work and auxiliary storage are linear in nodes, edges,
    /// source palettes and animation tracks; geometry, animation arrays and bind matrices remain borrowed.</remarks>
    internal static LegacyModelDocument PrepareLegacyHierarchy(LegacyModelDocument source,
        IReadOnlySet<int> retainedNodes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(retainedNodes);
        cancellationToken.ThrowIfCancellationRequested();
        const string metadataName = "aweSkinnedHierarchyProjection";
        var extras = SourceExtras(source, metadataName);
        var children = new List<int>[source.Nodes.Count];
        var effectiveSky = new bool[source.Nodes.Count];
        for (var index = 0; index < children.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            children[index] = [];
        }
        var visited = new HashSet<int>();
        var roots = new List<int>();
        foreach (var root in LegacyRoots(source, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((uint)root >= (uint)source.Nodes.Count || !visited.Add(root)) continue;
            roots.Add(root);
            VisitLegacyHierarchy(source, root, visited, children, effectiveSky, cancellationToken);
        }
        if (!visited.SetEquals(retainedNodes))
            throw new ArgumentException("Retained nodes do not match the historical skinned hierarchy.", nameof(retainedNodes));

        var standardTargets = new HashSet<int>();
        var matrixTargets = new HashSet<int>();
        foreach (var clip in source.SkeletalAnimations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var track in clip.Tracks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (track.Translations is not null || track.Rotations is not null || track.Scales is not null)
                    standardTargets.Add(track.NodeIndex);
            }
            foreach (var track in clip.MatrixTracks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                matrixTargets.Add(track.NodeIndex);
            }
        }

        var result = Snapshot(source);
        result.Meshes.AddRange(source.Meshes);
        result.Skins.Clear();
        result.Scenes.Clear();
        var scene = new ModelScene { Name = source.Name };
        scene.RootNodeIndices.AddRange(roots);
        result.Scenes.Add(scene);
        var skinMap = new Dictionary<int, int>();
        var reachableSkins = new Dictionary<int, bool>();
        var skinMetadata = new JsonArray();
        var bindings = new JsonArray();
        var omittedNodes = new JsonArray();
        var changedChildren = new JsonArray();
        var decomposedNodes = new JsonArray();
        for (var index = 0; index < source.Nodes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = source.Nodes[index];
            if (!node.ChildNodeIndices.SequenceEqual(children[index]))
                changedChildren.Add(new JsonObject
                {
                    ["sourceNode"] = index,
                    ["sourceChildren"] = HierarchyIndices(node.ChildNodeIndices, cancellationToken)
                });
            if (!retainedNodes.Contains(index))
            {
                omittedNodes.Add((JsonNode?)JsonValue.Create(index));
                result.Nodes.Add(new ModelNode { Name = node.Name });
                continue;
            }

            var meshIndex = node.MeshIndex;
            int? skinIndex = null;
            string? omission = null;
            if (meshIndex is { } mesh && (uint)mesh >= (uint)source.Meshes.Count)
            {
                meshIndex = null;
                omission = "invalid-mesh-reference";
            }
            if (meshIndex.HasValue && node.SkinIndex is { } sourceSkin &&
                (uint)sourceSkin < (uint)source.Skins.Count)
            {
                var skin = source.Skins[sourceSkin];
                if (!reachableSkins.TryGetValue(sourceSkin, out var reachable))
                {
                    reachable = true;
                    foreach (var joint in skin.JointNodeIndices)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!retainedNodes.Contains(joint)) reachable = false;
                    }
                    reachableSkins.Add(sourceSkin, reachable);
                }
                if (!reachable)
                {
                    meshIndex = null;
                    omission = "unreachable-skin-joint";
                }
                else
                {
                    if (!skinMap.TryGetValue(sourceSkin, out var preparedSkin))
                    {
                        preparedSkin = result.Skins.Count;
                        skinMap.Add(sourceSkin, preparedSkin);
                        result.Skins.Add(new ModelSkin
                        {
                            Name = skin.Name,
                            JointNodeIndices = skin.JointNodeIndices,
                            JointNames = skin.JointNames,
                            InverseBindMatrices = skin.InverseBindMatrices,
                            LegacyExportInverseBindMatrices = skin.LegacyExportInverseBindMatrices,
                            SkeletonRootNodeIndex = null
                        });
                        skinMetadata.Add(new JsonObject
                        {
                            ["sourceSkin"] = sourceSkin,
                            ["preparedSkin"] = preparedSkin,
                            ["sourceSkeletonRoot"] = skin.SkeletonRootNodeIndex
                        });
                    }
                    skinIndex = preparedSkin;
                }
            }
            else if (meshIndex.HasValue && node.SkinIndex.HasValue)
                omission = "invalid-skin-reference-rigid";
            else if (node.SkinIndex.HasValue && omission is null)
                omission = "no-mesh-attachment";
            if (meshIndex != node.MeshIndex || skinIndex != node.SkinIndex || omission is not null)
                bindings.Add(new JsonObject
                {
                    ["sourceNode"] = index,
                    ["sourceMesh"] = node.MeshIndex,
                    ["preparedMesh"] = meshIndex,
                    ["sourceSkin"] = node.SkinIndex,
                    ["preparedSkin"] = skinIndex,
                    ["reason"] = omission ?? "skin-index-remap"
                });

            var localTrs = node.LocalTrs;
            if (localTrs is null && standardTargets.Contains(index) && !matrixTargets.Contains(index))
            {
                var transform = new SharpGLTF.Transforms.AffineTransform(node.Transform).GetDecomposed();
                localTrs = new ModelTrs(transform.Translation, transform.Rotation, transform.Scale);
                decomposedNodes.Add((JsonNode?)JsonValue.Create(index));
            }
            result.Nodes.Add(CopyHierarchyNode(node, meshIndex, skinIndex, localTrs, children[index],
                effectiveSky[index], cancellationToken));
        }
        var sourceScenes = new JsonArray();
        for (var index = 0; index < source.Scenes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var originalScene = source.Scenes[index];
            sourceScenes.Add(new JsonObject
            {
                ["sourceScene"] = index,
                ["name"] = originalScene.Name,
                ["sourceRoots"] = HierarchyIndices(originalScene.RootNodeIndices, cancellationToken)
            });
        }
        extras.Add(metadataName, new JsonObject
        {
            ["version"] = 1,
            ["policy"] = "legacy-skinned-first-visit",
            ["sourceScenes"] = sourceScenes,
            ["implicitRoots"] = source.Scenes.Count == 0,
            ["sourceChildren"] = changedChildren,
            ["omittedNodes"] = omittedNodes,
            ["bindings"] = bindings,
            ["sourceSkinCount"] = source.Skins.Count,
            ["skins"] = skinMetadata,
            ["decomposedNodes"] = decomposedNodes
        });
        result.ExtrasJson = SceneJson.Serialize(extras);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>Enumerates explicit scene roots or the historical topological roots in source order.</summary>
    /// <param name="source">The unchanged source scenes and child edges.</param>
    /// <param name="cancellationToken">Cancellation observed for each source edge and root.</param>
    /// <returns>Candidate roots; the caller performs bounds checks and first-visit deduplication.</returns>
    private static IEnumerable<int> LegacyRoots(LegacyModelDocument source, CancellationToken cancellationToken)
    {
        if (source.Scenes.Count > 0)
        {
            foreach (var scene in source.Scenes)
            {
                foreach (var root in scene.RootNodeIndices)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    yield return root;
                }
            }
            yield break;
        }
        var children = new HashSet<int>();
        foreach (var node in source.Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var child in node.ChildNodeIndices)
            {
                cancellationToken.ThrowIfCancellationRequested();
                children.Add(child);
            }
        }
        for (var index = 0; index < source.Nodes.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!children.Contains(index)) yield return index;
        }
    }

    /// <summary>Retains the first authored parent and its inherited sky intent without recursive call-stack growth.</summary>
    /// <param name="source">Original child edges in authored order.</param>
    /// <param name="root">A valid root already added to the visited set.</param>
    /// <param name="visited">Global first-visit state shared by all roots.</param>
    /// <param name="children">Accepted children for each unchanged source node index.</param>
    /// <param name="effectiveSky">Receives authored or inherited sky intent only for newly visited nodes.</param>
    /// <param name="cancellationToken">Cancellation observed for every edge.</param>
    private static void VisitLegacyHierarchy(LegacyModelDocument source, int root, HashSet<int> visited,
        List<int>[] children, bool[] effectiveSky, CancellationToken cancellationToken)
    {
        effectiveSky[root] = source.Nodes[root].Sky;
        var pending = new Stack<(int Node, int NextChild)>();
        pending.Push((root, 0));
        while (pending.TryPop(out var frame))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var authored = source.Nodes[frame.Node].ChildNodeIndices;
            if (frame.NextChild == authored.Count) continue;
            pending.Push((frame.Node, frame.NextChild + 1));
            var child = authored[frame.NextChild];
            if ((uint)child >= (uint)source.Nodes.Count || !visited.Add(child)) continue;
            children[frame.Node].Add(child);
            effectiveSky[child] = effectiveSky[frame.Node] || source.Nodes[child].Sky;
            pending.Push((child, 0));
        }
    }

    /// <summary>Copies retained presentation and transforms while replacing export-only bindings and child edges.</summary>
    /// <param name="source">The unchanged source node.</param>
    /// <param name="meshIndex">The retained mesh, or null when the historical writer omitted its attachment.</param>
    /// <param name="skinIndex">The compact palette index, or null for a rigid or absent attachment.</param>
    /// <param name="localTrs">Original or toolkit-decomposed local components.</param>
    /// <param name="children">First-visit child edges retaining source identities.</param>
    /// <param name="effectiveSky">The node's authored sky intent combined with its accepted ancestors.</param>
    /// <param name="cancellationToken">Cancellation observed for each copied child edge.</param>
    /// <returns>An independently owned node sharing unchanged appearance values.</returns>
    private static ModelNode CopyHierarchyNode(ModelNode source, int? meshIndex, int? skinIndex, ModelTrs? localTrs,
        IReadOnlyList<int> children, bool effectiveSky, CancellationToken cancellationToken)
    {
        var result = new ModelNode
        {
            Name = source.Name,
            MeshIndex = meshIndex,
            SkinIndex = skinIndex,
            Transform = source.Transform,
            LegacyExportTransform = source.LegacyExportTransform,
            LocalTrs = localTrs,
            Billboard = source.Billboard,
            Sky = effectiveSky,
            Flipbook = source.Flipbook
        };
        foreach (var child in children)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.ChildNodeIndices.Add(child);
        }
        return result;
    }

    /// <summary>Copies original hierarchy indices into compact provenance without altering their order.</summary>
    /// <param name="indices">Source references, including invalid and duplicate entries.</param>
    /// <param name="cancellationToken">Cancellation observed per metadata index.</param>
    /// <returns>Owned numeric JSON entries with exact source identities.</returns>
    private static JsonArray HierarchyIndices(IReadOnlyList<int> indices, CancellationToken cancellationToken)
    {
        var result = new JsonArray();
        foreach (var index in indices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Add((JsonNode?)JsonValue.Create(index));
        }
        return result;
    }

    /// <summary>Copies document collections while borrowing source content that this projection never changes.</summary>
    /// <param name="source">The original document with complete hierarchy, animation and skin metadata.</param>
    /// <returns>A document retaining every source field except the separately populated meshes, nodes and extras.</returns>
    private static LegacyModelDocument Snapshot(LegacyModelDocument source)
    {
        var result = new LegacyModelDocument
        {
            Name = source.Name,
            SourceKind = source.SourceKind,
            SourceIdentity = source.SourceIdentity,
            AnimationSourceIdentity = source.AnimationSourceIdentity,
            Animation = source.Animation,
            TriangleCount = source.TriangleCount,
            RequiresLegacyBindExport = source.RequiresLegacyBindExport
        };
        result.Scenes.AddRange(source.Scenes);
        result.Materials.AddRange(source.Materials);
        result.Textures.AddRange(source.Textures);
        result.Skins.AddRange(source.Skins);
        result.SkeletalAnimations.AddRange(source.SkeletalAnimations);
        result.Diagnostics.AddRange(source.Diagnostics);
        result.NativePreviewLimitations.AddRange(source.NativePreviewLimitations);
        return result;
    }

    /// <summary>Preserves each primitive's geometry and metadata while applying its attachment's historical attributes.</summary>
    /// <param name="source">A source mesh whose arrays remain borrowed and unchanged.</param>
    /// <param name="jointCount">The attached skin's palette length, or null for a rigid or unattached mesh.</param>
    /// <param name="cancellationToken">Cancellation checked for every primitive and projected vertex.</param>
    /// <returns>A mesh with projected bindings, or the original rigid mesh when it already has no skin attributes.</returns>
    private static ModelMesh ProjectMesh(ModelMesh source, int? jointCount, CancellationToken cancellationToken)
    {
        if (jointCount is null && source.Primitives.All(static primitive => primitive.VertexSkin is null)) return source;
        var result = new ModelMesh { Name = source.Name, FrameTimes = source.FrameTimes };
        foreach (var primitive in source.Primitives)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Primitives.Add(new ModelPrimitive
            {
                Name = primitive.Name,
                MaterialIndex = primitive.MaterialIndex,
                Vertices = primitive.Vertices,
                Indices = primitive.Indices,
                ExtrasJson = primitive.ExtrasJson,
                MorphTargets = jointCount.HasValue ? [] : primitive.MorphTargets,
                VertexSkin = jointCount is { } count ? ProjectBindings(primitive, count, cancellationToken) : null
            });
        }
        return result;
    }

    /// <summary>Uses the legacy toolkit constructor for every vertex, including the legacy default for missing bindings.</summary>
    /// <param name="primitive">The source vertex domain and optional parallel binding rows.</param>
    /// <param name="jointCount">The exact palette length used by this mesh attachment.</param>
    /// <param name="cancellationToken">Cancellation checked for every projected vertex.</param>
    /// <returns>Owned four-slot rows with no complete-influence extension.</returns>
    private static ModelVertexSkin[] ProjectBindings(ModelPrimitive primitive, int jointCount,
        CancellationToken cancellationToken)
    {
        var result = new ModelVertexSkin[primitive.Vertices.Length];
        for (var index = 0; index < result.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var projected = primitive.VertexSkin is { } bindings && index < bindings.Count
                ? ProjectBinding(bindings[index], jointCount) : new VertexJoints4(0);
            result[index] = new ModelVertexSkin(projected.Joints, projected.Weights);
        }
        return result;
    }

    /// <summary>Reproduces legacy joint truncation and palette clamping before toolkit merging, ordering and normalization.</summary>
    /// <param name="binding">The original four legacy slots; complete influences are intentionally not read.</param>
    /// <param name="jointCount">The palette length for the mesh attachment.</param>
    /// <returns>The exact representation constructed by the legacy skinned vertex builder.</returns>
    private static VertexJoints4 ProjectBinding(ModelVertexSkin binding, int jointCount)
    {
        var pairs = new (int, float)[4];
        for (var slot = 0; slot < pairs.Length; slot++)
        {
            var joint = (int)binding.Joints[slot];
            pairs[slot] = ((uint)joint < (uint)jointCount ? joint : 0, binding.Weights[slot]);
        }
        return new VertexJoints4(pairs);
    }

    /// <summary>Changes only an attachment's mesh index while retaining transforms, presentation flags and hierarchy.</summary>
    /// <param name="source">The source node with its unchanged skin identity.</param>
    /// <param name="meshIndex">The projected variant assigned to this attachment.</param>
    /// <param name="cancellationToken">Cancellation checked while copying child indices.</param>
    /// <returns>A replacement node with all original fields and children.</returns>
    private static ModelNode RemapNode(ModelNode source, int meshIndex, CancellationToken cancellationToken)
    {
        var result = new ModelNode
        {
            Name = source.Name,
            MeshIndex = meshIndex,
            SkinIndex = source.SkinIndex,
            Transform = source.Transform,
            LegacyExportTransform = source.LegacyExportTransform,
            LocalTrs = source.LocalTrs,
            Billboard = source.Billboard,
            Sky = source.Sky,
            Flipbook = source.Flipbook
        };
        foreach (var child in source.ChildNodeIndices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.ChildNodeIndices.Add(child);
        }
        return result;
    }

    /// <summary>Records the palette-specific variant and morph targets omitted by historical skinned output.</summary>
    /// <param name="source">The original mesh whose primitive order is unchanged.</param>
    /// <param name="sourceIndex">The stable source mesh identity.</param>
    /// <param name="projectedIndex">The variant's mesh index in the snapshot.</param>
    /// <param name="jointCount">The skin palette length, or null for a rigid representation.</param>
    /// <param name="cancellationToken">Cancellation checked for each primitive metadata row.</param>
    /// <returns>Owned source-to-projection provenance without altering existing primitive extras.</returns>
    private static JsonObject MeshMetadata(ModelMesh source, int sourceIndex, int projectedIndex, int? jointCount,
        CancellationToken cancellationToken)
    {
        var omittedTargets = new JsonArray();
        foreach (var primitive in source.Primitives)
        {
            cancellationToken.ThrowIfCancellationRequested();
            omittedTargets.Add((JsonNode?)JsonValue.Create(jointCount.HasValue ? primitive.MorphTargets.Count : 0));
        }
        return new JsonObject
        {
            ["sourceMesh"] = sourceIndex,
            ["projectedMesh"] = projectedIndex,
            ["jointCount"] = jointCount,
            ["bindingPolicy"] = jointCount.HasValue ? "legacy-four-slot" : "rigid-no-bindings",
            ["omittedMorphTargetCounts"] = omittedTargets
        };
    }

    /// <summary>Copies source provenance and rejects a reserved-policy collision before adding projection metadata.</summary>
    /// <param name="source">The unchanged source with optional object-shaped metadata.</param>
    /// <param name="metadataName">The reserved projection identity for the requested output policy.</param>
    /// <returns>An owned JSON object containing every existing source property.</returns>
    /// <exception cref="InvalidDataException">The source metadata is not an object or already uses the reserved key.</exception>
    private static JsonObject SourceExtras(LegacyModelDocument source, string metadataName)
    {
        var extras = source.ExtrasJson is { } json
            ? JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Model source metadata must be an object.")
            : new JsonObject();
        if (extras.ContainsKey(metadataName))
            throw new InvalidDataException("Source metadata already declares the AWE skin projection.");
        return extras;
    }
}
