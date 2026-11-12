// SPDX-License-Identifier: 0BSD
using System.Text;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Caching;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Operations;

/// <summary>Builds portable artwork identities from exact Files preparation and the shared portrait or full-model fallback recipe.</summary>
internal static class ArchiveModelThumbnailIdentity
{
    private static readonly UTF8Encoding IdentityEncoding = new(false, true);
    private const string Recipe = "awt-files-model:portrait-eom-idle-head-region-v7";

    /// <summary>Hashes bounded, length-delimited source, occurrence, appearance and rendering inputs without localized labels.</summary>
    /// <param name="request">Exact retained source catalog, original occurrence and model interpretation options.</param>
    /// <param name="prepared">The owned scene and same-read primary/companion fingerprint used for capture.</param>
    /// <param name="sceneIndex">The authored scene selected for rendering.</param>
    /// <param name="pixels">The square output size.</param>
    /// <returns>A persistent key, or null when exact reads or strict bounded UTF-8 identity are unavailable.</returns>
    /// <remarks>The native capture layer adds its renderer, lighting and layer revisions to this source identity.</remarks>
    internal static ThumbnailCacheKey? Create(ArchiveModelPreviewRequest request, ModelThumbnailPreparation prepared,
        int sceneIndex, int pixels)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(prepared);
        ArgumentOutOfRangeException.ThrowIfNegative(sceneIndex);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixels);
        if (prepared.ContentHash is not { Length: 32 }) return null;
        string[] fields = [Recipe, PortraitFraming.RecipeVersion, NativeModelPreviewAdmission.Profile, request.Source.Source.Id,
            request.Source.CatalogFingerprint, request.Reference.SourceId, request.Reference.Path,
            request.Reference.OccurrenceId ?? "", "companions:same-read-v1",
            request.ExpectedOmtDirectoryFingerprint ?? "",
            AseModelAppearanceBuilder.Profile, OmtModelAppearanceBuilder.Profile,
            GrnModelAppearanceBuilder.Profile, Gr2ModelAppearanceBuilder.Profile,
            prepared.IdleBinding?.AnimationPath ?? "", prepared.IdleBinding?.OwnerIdentity ?? "",
            prepared.IdleBinding?.ExecutableSha256 ?? "", prepared.UnavailableIdlePath ?? "",
            "time:0;transparent;light:+Y,1;ambient:1;selected:first-source-clip;anatomy:gr1-authored-or-gr2-winthorp-reporter-v2;fallback:front:-Z,up:+Y,full-model"];
        if (prepared.InitialAppearanceBinding is { } initial)
        {
            fields = [.. fields, "bfbb-initial-appearance-v1", initial.OwnerIdentity, initial.ExecutableSha256,
                initial.InitialOutfitPath ?? "", initial.AnimationPath];
        }
        if (prepared.Model.SharedScene is { } bfbbScene && BfbbPortraitBinding.IsCandidate(bfbbScene))
        {
            fields = [.. fields, BfbbPortraitBinding.Profile];
        }
        // Registered reader identities previously bypassed portrait dispatch; no rig or image work belongs in a key.
        if (prepared.Model.SharedScene is { } registeredScene &&
            ModelPortraitBinding.GetRegisteredProfile(registeredScene) is { } registeredProfile)
        {
            fields = [.. fields, registeredProfile];
        }
        // The independent exact-source BFBB facing revision applies only to its qualified actors.
        if (prepared.Model.SharedScene is { } scene && ModelSourceFacing.Resolve(scene) is not null)
        {
            fields = [.. fields, ModelSourceFacing.Profile, "role:character-facing-right;front:+Z,up:+Y,full-model"];
        }
        // Match the shared portrait capture recipe without invalidating unrelated source artwork.
        if (prepared.Model.SharedScene is { } lightScene && ModelSourceFacing.ResolvePreviewLightDirection(lightScene) is not null)
        {
            fields = [.. fields, ModelSourceFacing.ThumbnailLightProfile];
        }
        try
        {
            long length = 128;
            foreach (var field in fields)
            {
                if (field.Length > ThumbnailCacheKey.MaximumIdentityBytes) return null;
                length += 5L + IdentityEncoding.GetByteCount(field);
            }
            foreach (var (name, value) in request.ReaderOptions)
            {
                if (name.Length > ThumbnailCacheKey.MaximumIdentityBytes || value.Length > ThumbnailCacheKey.MaximumIdentityBytes)
                    return null;
                length += 10L + IdentityEncoding.GetByteCount(name) + IdentityEncoding.GetByteCount(value);
            }
            if (length > ThumbnailCacheKey.MaximumIdentityBytes) return null;
            using var identity = new MemoryStream((int)length);
            using (var writer = new BinaryWriter(identity, IdentityEncoding, leaveOpen: true))
            {
                foreach (var field in fields) writer.Write(field);
                writer.Write(request.Reference.OccurrenceId is not null);
                writer.Write(request.IncludeCollision);
                writer.Write(request.OmtDirectoryOrdinal.HasValue);
                if (request.OmtDirectoryOrdinal is { } ordinal) writer.Write(ordinal);
                writer.Write(request.ExpectedOmtDirectoryFingerprint is not null);
                writer.Write(prepared.IsCharacter);
                writer.Write(request.ReaderOptions.Count);
                foreach (var pair in request.ReaderOptions.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
                { writer.Write(pair.Key); writer.Write(pair.Value); }
                writer.Write(prepared.Animation is not null);
                if (prepared.Animation is { } animation)
                { writer.Write(animation.ClipIndex); writer.Write(animation.ClipCount); }
                writer.Write(sceneIndex);
                writer.Write(pixels);
                writer.Write(prepared.ContentHash);
            }
            return new ThumbnailCacheKey(identity.GetBuffer().AsSpan(0, checked((int)identity.Length)));
        }
        catch (EncoderFallbackException) { return null; }
    }
}
