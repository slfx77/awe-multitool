using AweMultitool.CLI;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Settings;
using Xunit;

namespace AweMultitool.Tests.CLI;

public sealed class PreferencesCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "AwePreferences-" + Guid.NewGuid().ToString("N"));

    public PreferencesCommandTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public async Task CommandAndGuiUseTheSamePersistedPreferences()
    {
        using var store = new PreferencesStore(Path.Combine(_root, "preferences.json"));
        var token = TestContext.Current.CancellationToken;
        await PreferencesCommand.UpdateAsync(store, "dark", "en-US", token);
        Assert.Equal(new ApplicationPreferences(ThemeMode.Dark, "en-US"), await store.LoadAsync(token));
        var read = await PreferencesCommand.UpdateAsync(store, null, null, token);
        Assert.Equal(ThemeMode.Dark, read.Theme);
        await PreferencesCommand.UpdateAsync(store, "system", "system", token);
        Assert.Equal(new ApplicationPreferences(), await store.LoadAsync(token));
    }

    [Fact]
    public async Task InvalidPreferencesDoNotOverwriteTheSavedFile()
    {
        var path = Path.Combine(_root, "preferences.json");
        using var store = new PreferencesStore(path);
        var token = TestContext.Current.CancellationToken;
        await store.SaveAsync(new ApplicationPreferences(ThemeMode.Light, "en-US"), token);
        var before = await File.ReadAllTextAsync(path, token);
        await Assert.ThrowsAsync<ArgumentException>(() => PreferencesCommand.UpdateAsync(store, "blue", "system", token));
        await Assert.ThrowsAsync<ArgumentException>(() => PreferencesCommand.UpdateAsync(store, "dark", "invalid", token));
        Assert.Equal(before, await File.ReadAllTextAsync(path, token));
    }

    [Fact]
    public void RegisteredCommandUsesCliRoutingAndLocalizedShellResourcesAreEmbedded()
    {
        Assert.True(Program.IsCliMode(["preferences"]));
        Assert.Contains(Program.BuildRootCommand().Subcommands, command => command.Name == "preferences");
        Assert.Equal("AWE Multitool", AppStrings.Create().GetString("Application.Title"));
    }
}
