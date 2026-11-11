using Slfx77.Multitool.Core.Documents;

namespace AweMultitool.Core.Formats.Mesh.Conversion;

/// <summary>Owns a prepared model and the digest of the exact primary and companion reads that produced it.</summary>
/// <param name="Model">Complete prepared content, independent of the retired file resolvers.</param>
/// <param name="ContentHash">Owned digest, or null when the bounded identity profile was exceeded.</param>
/// <param name="IdleBinding">Verified source registration for the prepared external idle, independent of an explicit pose selection.</param>
/// <param name="UnavailableIdlePath">A registered automatic clip that could not be prepared; the original model remains usable.</param>
/// <param name="Animation">The exact first clip sampled at zero, matching native Models selection, or null for rest artwork.</param>
/// <param name="IsCharacter">The caller's qualified character role, independent of available anatomy or animation.</param>
internal sealed record ModelThumbnailPreparation(ModelPreviewPreparation Model, byte[]? ContentHash,
    ModelIdleBinding? IdleBinding = null, string? UnavailableIdlePath = null, ModelThumbnailAnimation? Animation = null,
    bool IsCharacter = false)
{
    /// <summary>Retains the qualified initial appearance identity even when its optional idle falls back to rest.</summary>
    internal ModelIdleBinding? InitialAppearanceBinding { get; init; }

    /// <summary>Captures pose selection from the already prepared scene without reopening sources or inferring an idle role.</summary>
    /// <param name="model">The complete preparation used by both the capture and source identity.</param>
    /// <param name="contentHash">Fingerprint of the exact bytes already read.</param>
    /// <param name="idle">Optional verified registration, retained independently from explicit clip selection.</param>
    /// <param name="unavailableIdlePath">Optional failed automatic idle source.</param>
    /// <param name="explicitAnimation">Whether the caller selected an external Granny file or its own animation.</param>
    /// <param name="isCharacter">The already qualified role, retained even when anatomy or an automatic idle is unavailable.</param>
    /// <returns>The first authored clip at zero when selected, matching NativeScenePresenter; other models retain rest.</returns>
    internal static ModelThumbnailPreparation Create(ModelPreviewPreparation model, byte[]? contentHash,
        ModelIdleBinding? idle, string? unavailableIdlePath, bool explicitAnimation, bool isCharacter = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        ModelThumbnailAnimation? animation = null;
        if (idle is not null && model.SharedScene is { } registeredScene && registeredScene.Animations.Count != 1)
            throw new InvalidDataException("A registered Granny idle must prepare one exact clip.");
        if ((idle is not null || explicitAnimation) && model.SharedScene is { } scene && scene.Animations.Count > 0)
        {
            // NativeScenePresenter.BindAnimations selects the first source clip paused at zero,
            // including when an explicitly selected file contains more than one authored clip.
            animation = new ModelThumbnailAnimation(0, scene.Animations[0].Name, scene.Animations.Count);
        }
        return new ModelThumbnailPreparation(model, contentHash, idle, unavailableIdlePath, animation, isCharacter);
    }

    /// <summary>Describes the actual sampled pose without claiming an unregistered selected clip is an idle.</summary>
    /// <returns>Live-localizable selection and fallback expressions retaining original clip names.</returns>
    internal IEnumerable<DocumentText> PoseMessages()
    {
        if (IdleBinding is { } idle)
            yield return idle.Description;
        else if (Animation is { } animation)
            yield return DocumentText.Resource("Models.Thumbnail.SelectedPose", animation.Name,
                animation.ClipIndex + 1, animation.ClipCount);
        else
            yield return DocumentText.Resource("Models.Thumbnail.RestPose");
        if (UnavailableIdlePath is { } unavailable)
            yield return DocumentText.Resource("Models.Thumbnail.IdleUnavailable", unavailable);
    }
}
