using System.CommandLine;
using Slfx77.Multitool.Core.Settings;

namespace AweMultitool.CLI;

/// <summary>Reads or changes the same global theme and language preferences used by the GUI.</summary>
public static class PreferencesCommand
{
    /// <summary>Creates the portable preferences command.</summary>
    public static Command Create()
    {
        var theme = new Option<string?>("--theme") { Description = "Theme: system, light, or dark" };
        var language = new Option<string?>("--language") { Description = "Language: system or en-US" };
        var command = new Command("preferences", "Show or change application-wide theme and language preferences");
        command.Options.Add(theme);
        command.Options.Add(language);
        command.SetAction(async (parse, cancellationToken) =>
        {
            try
            {
                using var store = new PreferencesStore(SettingsLocation.ForApplication("AweMultitool"));
                var value = await UpdateAsync(store, parse.GetValue(theme), parse.GetValue(language), cancellationToken);
                Console.WriteLine($"theme={value.Theme.ToString().ToLowerInvariant()}");
                Console.WriteLine($"language={(string.IsNullOrEmpty(value.Language) ? "system" : value.Language)}");
                return 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        });
        return command;
    }

    /// <summary>Validates changes before persisting them; omitted options only read the current preferences.</summary>
    internal static async Task<ApplicationPreferences> UpdateAsync(PreferencesStore store, string? theme, string? language,
        CancellationToken cancellationToken)
    {
        ThemeMode? parsedTheme = theme?.ToLowerInvariant() switch
        {
            null => null,
            "system" => ThemeMode.System,
            "light" => ThemeMode.Light,
            "dark" => ThemeMode.Dark,
            _ => throw new ArgumentException("Theme must be system, light, or dark.", nameof(theme))
        };
        var parsedLanguage = language?.ToLowerInvariant() switch
        {
            null => null,
            "system" => "",
            "en-us" => "en-US",
            _ => throw new ArgumentException("Language must be system or en-US.", nameof(language))
        };
        var value = await store.LoadAsync(cancellationToken);
        if (parsedTheme is { } mode) value = value with { Theme = mode };
        if (parsedLanguage is { } name) value = value with { Language = name };
        if (theme is not null || language is not null) await store.SaveAsync(value, cancellationToken);
        return value;
    }
}
