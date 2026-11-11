using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Level;
using Slfx77.Multitool.Core.Documents;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Retains an application-verified idle source and its evidence independently of the model format.</summary>
/// <param name="AnimationPath">The exact physical or source-relative clip to prepare with the selected model.</param>
/// <param name="OwnerIdentity">The invariant registration or measured engine profile that establishes the idle role.</param>
/// <param name="ExecutableSha256">The verified executable revision supplying that role.</param>
/// <param name="Description">Localizable provenance presented with the cached pose.</param>
internal sealed record ModelIdleBinding(string AnimationPath, string OwnerIdentity,
    string ExecutableSha256, DocumentText Description)
{
    /// <summary>The separately authored initial outfit, when independently qualified by the same source evidence.</summary>
    internal string? InitialOutfitPath { get; init; }

    /// <summary>Adapts an existing verified GAM registration without changing its membership or revision policy.</summary>
    /// <param name="modelPath">The selected model or explicitly selected clip beside its class's registered animation.</param>
    /// <param name="binding">The already verified exact class registration.</param>
    /// <returns>An immutable animation source with the original registration's display evidence.</returns>
    internal static ModelIdleBinding FromRegistration(string modelPath, GamAnimationBinding binding)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(binding);
        var animation = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modelPath))!, binding.Registration.File);
        return Create(animation, binding);
    }

    /// <summary>Retains a verified registration's clip inside the original model's source-relative directory.</summary>
    /// <param name="relativeModelPath">The canonical model path used to match this registration.</param>
    /// <param name="binding">The verified registration with source-relative executable evidence.</param>
    /// <returns>A source-relative clip and the existing localized registration provenance.</returns>
    /// <exception cref="ArgumentException">The model path or registered filename cannot name a source-local sibling.</exception>
    internal static ModelIdleBinding FromSourceRegistration(string relativeModelPath, GamAnimationBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (!SourceRelativeFilePath.TryNormalize(relativeModelPath, out var path) || path.LastIndexOf('/') < 0 ||
            !SourceRelativeFilePath.TryNormalize(binding.Registration.File, out var file) || file.Contains('/'))
            throw new ArgumentException("The registered idle must be a source-local model sibling.", nameof(relativeModelPath));
        return Create(path[..(path.LastIndexOf('/') + 1)] + file, binding);
    }

    /// <summary>Copies the common role and display evidence while retaining the caller's path representation.</summary>
    /// <param name="animation">The exact admitted physical or source-relative animation path.</param>
    /// <param name="binding">The verified class declaration.</param>
    /// <returns>The immutable clip and its unchanged provenance.</returns>
    private static ModelIdleBinding Create(string animation, GamAnimationBinding binding)
    {
        return new ModelIdleBinding(animation, binding.Code, binding.ExecutableSha256,
            DocumentText.Resource("Models.Thumbnail.RegisteredIdle", binding.Registration.File,
                binding.Code, binding.Class, binding.Registration.Tag, binding.Registration.Site, binding.ExecutableSha256));
    }
}
