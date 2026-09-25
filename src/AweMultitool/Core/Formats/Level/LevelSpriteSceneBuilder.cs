// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Composition;

namespace AweMultitool.Core.Formats.Level;

/// <summary>Collects resolved level sprite recipes directly into one owned Shared presentation.</summary>
/// <remarks>The entity placer owns recipe caching and game interpretation. Keeping all sprite nodes together
/// preserves complete flipbook groups and the existing single presentation clock without a legacy document.</remarks>
internal sealed class LevelSpriteSceneBuilder(string name, string sourceIdentity, CancellationToken cancellationToken)
{
    private readonly ModelAppearanceImages _images = new();
    private readonly List<SceneSampler> _samplers = [];
    private readonly List<SceneMaterial> _materials = [];
    private readonly List<SceneMesh> _meshes = [];
    private readonly List<SceneNode> _nodes = [];
    private float _maximumPeriodMs;

    /// <summary>Owns one decoded recipe's image and unit quad without retaining the decoder or its buffers.</summary>
    /// <param name="label">The existing sprite mesh and material label.</param>
    /// <param name="texture">Borrowed decoded image and original canvas identity.</param>
    /// <param name="tint">The game-selected RGBA factor, unchanged.</param>
    /// <param name="alphaMode">The existing sprite alpha decision.</param>
    /// <returns>A stable mesh index reused by the entity placer's recipe cache.</returns>
    internal int AddQuad(string label, ModelTexture texture, Vector4 tint, ModelAlphaMode alphaMode)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_meshes.Count == ModelSceneComposer.MaximumRows)
            throw new NotSupportedException("The level exceeds the Shared sprite template limit.");
        var alpha = alphaMode switch
        {
            ModelAlphaMode.Opaque => SceneAlphaMode.Opaque,
            ModelAlphaMode.Mask => SceneAlphaMode.Mask,
            ModelAlphaMode.Blend => SceneAlphaMode.Blend,
            _ => throw new InvalidDataException("Unsupported level sprite alpha mode.")
        };
        // The legacy cache creates one image per resolved quad recipe, including independently tinted
        // recipes with equal canvas names. Labels and chunk ids are never image deduplication keys here.
        var image = _images.Register(_meshes.Count.ToString(CultureInfo.InvariantCulture), texture, cancellationToken);
        var material = _materials.Count;
        _materials.Add(new SceneMaterial(label, tint, new SceneTextureBinding(image, _samplers.Count), alpha,
            doubleSided: true, unlit: true));
        // Level sprites retain the original repeat default, even though their unit-quad UVs are in range.
        _samplers.Add(new SceneSampler(SceneTextureWrap.Repeat, SceneTextureWrap.Repeat,
            texture.MipLevels.Count > 0 ? SceneTextureFilter.LinearMipmapLinear : SceneTextureFilter.Automatic));
        var primitive = new ScenePrimitive(label,
        [
            Corner(-0.5f, -0.5f, 0, 1), Corner(0.5f, -0.5f, 1, 1),
            Corner(0.5f, 0.5f, 1, 0), Corner(-0.5f, 0.5f, 0, 0)
        ], [0, 1, 2, 0, 2, 3], material, SceneColorEncoding.UnsignedByteNormalized);
        var mesh = _meshes.Count;
        _meshes.Add(new SceneMesh(label, [primitive]));
        cancellationToken.ThrowIfCancellationRequested();
        return mesh;
    }

    /// <summary>Places one axial billboard with its unchanged scale, position and optional authored frame membership.</summary>
    /// <param name="label">The original entity or frame label.</param>
    /// <param name="meshIndex">The exact registered quad, never selected by its label.</param>
    /// <param name="transform">The existing level-space placement transform.</param>
    /// <param name="frame">Optional existing game flipbook recipe, independent of presentation sampling.</param>
    internal void AddNode(string label, int meshIndex, Matrix4x4 transform, ModelFlipbook? frame = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if ((uint)meshIndex >= (uint)_meshes.Count) throw new ArgumentOutOfRangeException(nameof(meshIndex));
        if (_nodes.Count == ModelSceneComposer.MaximumRows)
            throw new NotSupportedException("The level exceeds the Shared sprite node limit.");
        var flipbook = frame is null ? null : new SceneFlipbookFrame(frame.Group.ToString(CultureInfo.InvariantCulture),
            frame.Frame, frame.Count, frame.PeriodMs / 1000d);
        _nodes.Add(new SceneNode(label, transform, meshIndex: meshIndex,
            presentation: new SceneNodePresentation(billboard: SceneBillboardMode.AxialY, flipbook: flipbook)));
        if (frame is not null) _maximumPeriodMs = Math.Max(_maximumPeriodMs, frame.PeriodMs);
    }

    /// <summary>Publishes a complete immutable sprite domain after ordinary and native presentation admission.</summary>
    /// <returns>The owned scene, or null when no sprite node was placed.</returns>
    /// <exception cref="NotSupportedException">A frame group is incomplete or its authored clock cannot be represented.</exception>
    internal ModelDocument? Complete()
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_nodes.Count == 0) return null;
        var animations = new List<SceneAnimation>();
        var reason = AweFlipbookPlayback.Prepare(name, _maximumPeriodMs, animations, cancellationToken);
        if (reason is not null) throw new NotSupportedException(reason);
        var document = new ModelDocument("OMT", name, [new SceneDefinition(name, Enumerable.Range(0, _nodes.Count))],
            _nodes, _meshes, _materials, _images.Images, _samplers, animations, sourceIdentity: sourceIdentity);
        SceneValidation.Validate(document, cancellationToken);
        _ = new ScenePresentationWorkspace(document, 0, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return document;
    }

    /// <summary>Creates the existing unit quad's +Z-facing vertex and exact UV corner.</summary>
    private static SceneVertex Corner(float x, float y, float u, float v) =>
        new(new Vector3(x, y, 0), Vector3.UnitZ, Vector4.One, new Vector2(u, v));
}
