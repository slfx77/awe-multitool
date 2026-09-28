using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Core.Formats.Mesh.Ase;

/// <summary>Resolves the existing game-class, borrowed-surface and bitmap texture policy for one ASE presentation.</summary>
public interface IAseTextureLibrary
{
    /// <summary>Returns owned prepared artwork while borrowing the resolver and its source for the duration of this call.</summary>
    /// <param name="aseFileNameOrPath">The original mesh whose class binding takes precedence.</param>
    /// <param name="materialBitmap">The authored bitmap reference, used only by the existing fallback policy.</param>
    /// <param name="surfaceFileNameOrPath">The optional borrowed surface whose class binding is consulted second.</param>
    /// <param name="cancellationToken">Cancels discovery, selected texture reads and preparation.</param>
    /// <returns>The prepared texture, or null when the permitted source has no decodable match.</returns>
    ModelTexture? ResolveForMesh(string aseFileNameOrPath, string? materialBitmap,
        string? surfaceFileNameOrPath = null, CancellationToken cancellationToken = default);

    /// <summary>Resolves a bitmap basename through the existing loose-image policy without consulting mesh classes or containers.</summary>
    /// <param name="bitmapReference">The optional authored reference; directory components never grant filesystem authority.</param>
    /// <param name="cancellationToken">Cancels metadata discovery, reads and image preparation.</param>
    /// <returns>The prepared loose image or null when the reference is absent or no permitted image decodes.</returns>
    ModelTexture? Resolve(string? bitmapReference, CancellationToken cancellationToken = default);
}
