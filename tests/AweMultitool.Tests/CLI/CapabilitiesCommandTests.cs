using System.Globalization;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Localization;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks actual AWE executable registrations and the JSON-only command's routing and cancellation contract.</summary>
public sealed class CapabilitiesCommandTests
{
    private static readonly string[] ExpectedOperationIds =
    [
        "archive.export-recovered", "archive.extract", "archive.prepare-model-preview", "archive.prepare-model-thumbnail", "archive.prepare-preview",
        "archive.prepare-recovered-canvas", "archive.prepare-recovered-shape", "archive.prepare-recovered-wave", "archive.scan-recovered",
        "asset.export-original", "asset.export-original.batch", "audio.export-wav",
        "audio.prepare-preview", "dialogue.prepare-audio", "entity.export-records", "game.setup", "image.export-png",
        "level.export-glb", "map.gen4.export-png", "map.scene.export-png", "model.export-glb", "model.export-texture",
        "model.granny.prepare-animation", "model.granny.prepare-conversion",
        "scene.export-png", "scene.export-records", "script.export", "script.export-tsv"
    ];
    private static readonly string[] PortablePlatforms = ["windows", "linux", "macos"];

    /// <summary>The report includes the GUI/CLI processing handlers, with deterministic IDs and no implied viewport capture.</summary>
    /// <returns>Completion after inspecting the real operation registry through the command implementation.</returns>
    [Fact]
    public async Task ReportsRegisteredProcessingWithoutLaunchingSourcesOrViewers()
    {
        using var output = new MemoryStream();
        using var error = new StringWriter(CultureInfo.InvariantCulture);
        var result = await CapabilitiesCommand.ExecuteAsync(output, error, TestContext.Current.CancellationToken);

        Assert.Equal(0, result);
        Assert.Empty(error.ToString());
        Assert.True(output.CanWrite);
        using var report = JsonDocument.Parse(output.GetBuffer().AsMemory(0, checked((int)output.Length)));
        Assert.Equal(1, report.RootElement.GetProperty("schemaVersion").GetInt32());
        var operations = report.RootElement.GetProperty("operations").EnumerateArray().ToArray();
        Assert.Equal(ExpectedOperationIds, operations.Select(operation => operation.GetProperty("id").GetString()));
        foreach (var operation in operations)
        {
            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("displayNameKey").GetString()));
            Assert.NotEmpty(operation.GetProperty("mediaKinds").EnumerateArray());
            Assert.Equal(PortablePlatforms, operation.GetProperty("platforms").EnumerateArray().Select(platform => platform.GetString()));
            Assert.Empty(operation.GetProperty("requiredDependencies").EnumerateArray());
        }
    }

    /// <summary>Cancellation before reporting returns the documented exit code without touching or closing output.</summary>
    /// <returns>Completion after the command has declined the canceled report.</returns>
    [Fact]
    public async Task PreCanceledReportRetainsCallerStreamsAndWritesNothing()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        using var output = new MemoryStream();
        using var error = new StringWriter(CultureInfo.InvariantCulture);

        Assert.Equal(130, await CapabilitiesCommand.ExecuteAsync(output, error, cancellation.Token));
        Assert.Equal(0, output.Length);
        Assert.True(output.CanWrite);
        Assert.Empty(error.ToString());
    }

    /// <summary>The added command forces portable CLI routing and gets its help from the application catalog.</summary>
    [Fact]
    public void RegisteredCommandHasLocalizedHelpAndCliRouting()
    {
        Assert.True(Program.IsCliMode(["capabilities"]));
        var command = Assert.Single(Program.BuildRootCommand().Subcommands, item => item.Name == "capabilities");
        Assert.Equal(AppStrings.Create().GetString("Cli.Capabilities.Description"), command.Description);
        Assert.NotEqual("Cli.Capabilities.Description", command.Description);
    }
}
