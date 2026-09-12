using System.Globalization;
using System.Resources;
using System.Text.Json;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool.Core.Localization;

/// <summary>Loads the application's centralized strings with en-US fallback.</summary>
public static class AppStrings
{
    /// <summary>Creates the catalog for one display culture, optionally expanding text for layout checks.</summary>
    public static IStringCatalog Create(CultureInfo? culture = null, bool pseudoLocalize = false)
    {
        using var stream = typeof(AppStrings).Assembly.GetManifestResourceStream("AweMultitool.Resources.en-US.json")
            ?? throw new MissingManifestResourceException("The AWE en-US catalog was not embedded.");
        using var document = JsonDocument.Parse(stream);
        var strings = document.RootElement.EnumerateObject().ToDictionary(e => e.Name, e => e.Value.GetString()!, StringComparer.Ordinal);
        var catalogs = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase) { ["en-US"] = strings };
        return new StringCatalog(catalogs, culture ?? CultureInfo.CurrentUICulture, pseudoLocalize);
    }
}
