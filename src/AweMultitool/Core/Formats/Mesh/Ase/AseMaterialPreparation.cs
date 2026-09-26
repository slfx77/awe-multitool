// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>Captures the existing ASE presentation material recipe independently of the output document type.</summary>
/// <remarks>Class and donor texture precedence remains in the borrowed GameTextureLibrary adapter.
/// This recipe describes recovered presentation; it does not change original-source conversion.</remarks>
internal sealed class AseMaterialPreparation
{
    /// <summary>Snapshots material factors while borrowing the library's resolved texture for registration.</summary>
    /// <param name="material">The surface material selected by the existing submaterial policy.</param>
    /// <param name="texture">The UV-gated texture returned by the game library.</param>
    /// <param name="doubleSided">The geometry preparation's existing reversed-face decision.</param>
    private AseMaterialPreparation(AseMaterial? material, ModelTexture? texture, bool doubleSided)
    {
        Name = material?.Name ?? "class";
        Diffuse = material?.Diffuse ?? Vector3.One;
        Opacity = Math.Clamp(1f - (material?.Transparency ?? 0f), 0f, 1f);
        Texture = texture;
        DoubleSided = doubleSided;
    }

    /// <summary>The unchanged material name or class-texture fallback label.</summary>
    private string Name { get; }
    /// <summary>The captured material tint used only when no texture is registered.</summary>
    private Vector3 Diffuse { get; }
    /// <summary>The existing clamped inverse-transparency interpretation.</summary>
    private float Opacity { get; }
    /// <summary>The borrowed library texture; output owners must copy its encoded base image.</summary>
    internal ModelTexture? Texture { get; }
    /// <summary>The captured presentation culling decision.</summary>
    private bool DoubleSided { get; }

    /// <summary>Preserves the legacy ordinal cache identity without adding mesh paths or factor values.</summary>
    /// <param name="surfaceFile">The authored or borrowed surface's file identity.</param>
    /// <param name="material">The selected surface material, which can be absent for class-textured poses.</param>
    /// <param name="hasTexCoords">Whether texture lookup is allowed by the selected surface.</param>
    /// <param name="doubleSided">The captured culling policy.</param>
    /// <returns>The exact cache spelling used by existing ASE presentation.</returns>
    internal static string CacheKey(string surfaceFile, AseMaterial? material, bool hasTexCoords, bool doubleSided) =>
        $"{surfaceFile}|{material?.Name}|{material?.DiffuseBitmap}|{hasTexCoords}|{doubleSided}";

    /// <summary>Resolves texture precedence once, suppressing all lookup when the surface has no coordinates.</summary>
    /// <param name="meshFile">The file whose class binding is consulted first.</param>
    /// <param name="surfaceFile">The donor or own surface whose class binding is consulted second.</param>
    /// <param name="material">The selected material; its bitmap is only the existing fallback.</param>
    /// <param name="hasTexCoords">Whether the surface can sample a texture.</param>
    /// <param name="doubleSided">The prepared geometry's culling decision.</param>
    /// <param name="textures">The borrowed existing game texture adapter.</param>
    /// <param name="cancellationToken">Cancels discovery and container decoding, with checks around loose-image decoding.</param>
    /// <returns>The immutable factor recipe and a temporary borrowed texture reference.</returns>
    /// <remarks>No background decoder is started here; loose-image decoding retains its existing synchronous implementation.</remarks>
    internal static AseMaterialPreparation Resolve(string meshFile, string surfaceFile, AseMaterial? material,
        bool hasTexCoords, bool doubleSided, GameTextureLibrary? textures, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var texture = hasTexCoords ? textures?.ResolveForMesh(meshFile, material?.DiffuseBitmap, surfaceFile, cancellationToken) : null;
        cancellationToken.ThrowIfCancellationRequested();
        return new AseMaterialPreparation(material, texture, doubleSided);
    }

    /// <summary>Creates the common unlit material after the caller applies first-name-occurrence texture registration.</summary>
    /// <param name="binding">The registered image and sampler, or null for an untextured material.</param>
    /// <param name="hasTransparency">The registered image's original transparency classification.</param>
    /// <param name="hasSoftAlpha">The registered image's original partial-alpha classification.</param>
    /// <returns>The ordinary Shared material, retaining the existing diffuse and alpha policies.</returns>
    internal SceneMaterial CreateMaterial(SceneTextureBinding? binding, bool hasTransparency, bool hasSoftAlpha)
    {
        var textured = binding is not null;
        var color = new Vector4(textured ? Vector3.One : Diffuse, Opacity);
        var alpha = SceneAlphaMode.Opaque;
        if (Opacity < 1f - 1f / 255f || textured && hasSoftAlpha) alpha = SceneAlphaMode.Blend;
        else if (textured && hasTransparency) alpha = SceneAlphaMode.Mask;
        return new SceneMaterial(Name, color, binding, alpha, doubleSided: DoubleSided, unlit: true);
    }
}
