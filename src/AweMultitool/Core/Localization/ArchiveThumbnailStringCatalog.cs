// SPDX-License-Identifier: 0BSD
using System.Globalization;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool.Core.Localization;

/// <summary>Resolves Files metadata and common model artwork captions through the same live language snapshots.</summary>
/// <param name="application">The window's application catalog for Files and game-specific captions.</param>
/// <param name="shared">Shared strings in the same culture and pseudo-localization mode.</param>
internal sealed class ArchiveThumbnailStringCatalog(IStringCatalog application, IStringCatalog shared) : IStringCatalog
{
    private readonly ModelThumbnailStringCatalog _models = new(application, shared);

    /// <summary>Gets the window's current display culture, leaving all source identities invariant.</summary>
    public CultureInfo Culture => application.Culture;

    /// <summary>Resolves a known key through its owner, without inferring missing keys from translated output.</summary>
    public string GetString(string key) => Catalog(key).GetString(key);

    /// <summary>Formats source arguments through the catalog that owns the display expression.</summary>
    public string Format(string key, params object?[] arguments) => Catalog(key).Format(key, arguments);

    /// <summary>Selects shared model/media captions and sizes explicitly while preserving the existing Files catalog.</summary>
    /// <param name="key">The invariant key emitted by the artwork producer or Files metadata adapter.</param>
    /// <returns>The borrowed catalog for this key, without reading sources or replacing artwork.</returns>
    private IStringCatalog Catalog(string key)
    {
        if (key.StartsWith("Models.Thumbnail.", StringComparison.Ordinal)) return _models;
        return key == "Playback.Tracks.Unsupported" || key.StartsWith("Size.", StringComparison.Ordinal) ? shared : application;
    }
}
