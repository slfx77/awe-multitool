using System.Globalization;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool.Core.Localization;

/// <summary>Routes the application-owned pose message and shared thumbnail labels through borrowed display snapshots.</summary>
/// <param name="application">The existing window's application catalog snapshot.</param>
/// <param name="shared">Shared labels for the same display culture and pseudo-localization setting.</param>
/// <remarks>Key ownership is explicit; pseudo-localized missing-key output is never treated as a catalog lookup result.</remarks>
internal sealed class ModelThumbnailStringCatalog(IStringCatalog application, IStringCatalog shared) : IStringCatalog
{
    /// <summary>Gets the owning window's display culture.</summary>
    public CultureInfo Culture => application.Culture;

    /// <summary>Resolves the application's selected-pose caption or an existing shared thumbnail label.</summary>
    public string GetString(string key) => Catalog(key).GetString(key);

    /// <summary>Formats through the owner of this key, preserving scalar culture and pseudo-localized display text.</summary>
    public string Format(string key, params object?[] arguments) => Catalog(key).Format(key, arguments);

    /// <summary>Selects the known message owner without testing localized output for an untranslated key.</summary>
    private IStringCatalog Catalog(string key) => key is "Models.Thumbnail.SelectedPose" or "Models.Thumbnail.EngineDefaultIdle"
        or "Models.Thumbnail.DirectoryOrdinal" or "Models.Thumbnail.HeadFraming" or "Models.Thumbnail.CharacterFraming"
        or "Models.Thumbnail.ShapeSummary" or "Models.Thumbnail.AnimationSummary" or "Models.Thumbnail.OwnAnimationSummary"
        ? application : shared;
}
