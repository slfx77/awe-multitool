// SPDX-License-Identifier: 0BSD

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AweMultitool.Records;

/// <summary>Reads the platform's text colors for the theme an element is actually shown in.</summary>
/// <remarks>
///     A resource read from the application in code follows the application's theme, which differs from an
///     element's own theme when a window overrides it. This reads the element's theme dictionary instead, and falls
///     back to the platform's documented light and dark values, so a color is always returned.
/// </remarks>
internal static class RecordThemeColors
{
    private const string PrimaryBrushKey = "TextFillColorPrimaryBrush";
    private const string SecondaryBrushKey = "TextFillColorSecondaryBrush";
    private static readonly string[] DarkThemeKeys = ["Dark", "Default"];
    private static readonly string[] LightThemeKeys = ["Light", "Default"];

    /// <summary>Reads the primary text color, the base of the row and heading bands.</summary>
    /// <param name="element">The element whose actual theme decides the color.</param>
    /// <returns>The theme's primary text color.</returns>
    internal static Color Primary(FrameworkElement element) => Resolve(element, PrimaryBrushKey,
        Color.FromArgb(0xE4, 0x00, 0x00, 0x00), Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF));

    /// <summary>Reads the secondary text color, used for names, glyphs, counts and captions.</summary>
    /// <param name="element">The element whose actual theme decides the color.</param>
    /// <returns>The theme's secondary text color.</returns>
    internal static Color Secondary(FrameworkElement element) => Resolve(element, SecondaryBrushKey,
        Color.FromArgb(0x9E, 0x00, 0x00, 0x00), Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF));

    /// <summary>Resolves one solid theme brush for the element's theme without ever failing.</summary>
    /// <param name="element">The element whose actual theme decides the color.</param>
    /// <param name="key">The platform brush's resource key.</param>
    /// <param name="light">The platform's value in the light theme, used when no dictionary answers.</param>
    /// <param name="dark">The platform's value in the dark theme, used when no dictionary answers.</param>
    /// <returns>The brush's color in the element's theme, or the matching fallback.</returns>
    private static Color Resolve(FrameworkElement element, string key, Color light, Color dark)
    {
        var theme = element.ActualTheme;
        try
        {
            var application = Application.Current;
            var resources = application.Resources;
            var applicationTheme = application.RequestedTheme == ApplicationTheme.Dark
                ? ElementTheme.Dark
                : ElementTheme.Light;

            // The application's own lookup is exact when the element shares its theme, and under high contrast,
            // where the system's colors replace both themes.
            if ((theme == applicationTheme || IsHighContrast()) &&
                resources.TryGetValue(key, out var current) && current is SolidColorBrush currentBrush)
            {
                return currentBrush.Color;
            }

            if (FindThemed(resources, theme == ElementTheme.Dark ? DarkThemeKeys : LightThemeKeys, key) is { } themed)
            {
                return themed.Color;
            }
        }
        catch (Exception)
        {
            // A color lookup must never take the record down; the platform's documented values follow.
        }

        return theme == ElementTheme.Dark ? dark : light;
    }

    /// <summary>Searches a dictionary's theme dictionaries, then its merged dictionaries from last to first.</summary>
    /// <param name="dictionary">The dictionary to search.</param>
    /// <param name="themeKeys">The theme dictionary keys to try, in order of preference.</param>
    /// <param name="key">The brush's resource key.</param>
    /// <returns>The first solid brush found for the theme, or null.</returns>
    private static SolidColorBrush? FindThemed(ResourceDictionary dictionary, string[] themeKeys, string key)
    {
        foreach (var themeKey in themeKeys)
        {
            if (dictionary.ThemeDictionaries.TryGetValue(themeKey, out var themed) &&
                themed is ResourceDictionary themeDictionary &&
                themeDictionary.TryGetValue(key, out var value) && value is SolidColorBrush brush)
            {
                return brush;
            }
        }

        for (var index = dictionary.MergedDictionaries.Count - 1; index >= 0; index--)
        {
            if (FindThemed(dictionary.MergedDictionaries[index], themeKeys, key) is { } merged)
            {
                return merged;
            }
        }

        return null;
    }

    /// <summary>Asks the system whether a high contrast theme is active.</summary>
    /// <returns>True under high contrast; false when the system does not answer.</returns>
    private static bool IsHighContrast()
    {
        try
        {
            return new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
