using AweMultitool.Core.Formats.Level;
using Slfx77.Multitool.Core.Documents;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Retains an application-verified idle source and its evidence independently of the model format.</summary>
/// <param name="AnimationPath">The exact installation-local clip to prepare with the selected model.</param>
/// <param name="OwnerIdentity">The invariant registration or measured engine profile that establishes the idle role.</param>
/// <param name="ExecutableSha256">The verified executable revision supplying that role.</param>
/// <param name="Description">Localizable provenance presented with the cached pose.</param>
internal sealed record ModelIdleBinding(string AnimationPath, string OwnerIdentity,
    string ExecutableSha256, DocumentText Description)
{
    /// <summary>Adapts an existing verified GAM registration without changing its membership or revision policy.</summary>
    /// <param name="modelPath">The selected model or explicitly selected clip beside its class's registered animation.</param>
    /// <param name="binding">The already verified exact class registration.</param>
    /// <returns>An immutable animation source with the original registration's display evidence.</returns>
    internal static ModelIdleBinding FromRegistration(string modelPath, GamAnimationBinding binding)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelPath);
        ArgumentNullException.ThrowIfNull(binding);
        var animation = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modelPath))!, binding.Registration.File);
        return new ModelIdleBinding(animation, binding.Code, binding.ExecutableSha256,
            DocumentText.Resource("Models.Thumbnail.RegisteredIdle", binding.Registration.File,
                binding.Code, binding.Class, binding.Registration.Tag, binding.Registration.Site, binding.ExecutableSha256));
    }
}
