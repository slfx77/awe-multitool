using System.CommandLine;
using AweMultitool.CLI;
using Xunit;

namespace AweMultitool.Tests.CLI;

public sealed class MeshCommandTests
{
    [Fact]
    public void ScenarioSelectionIsExplicit()
    {
        var command = MeshCommand.Create();
        var scenario = Option<string?>(command, "--scenario");

        var parsed = command.Parse(["level5.omt", "--scenario", "Level5d.gam"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("Level5d.gam", parsed.GetValue(scenario));
        Assert.NotEmpty(command.Parse(["level5.omt", "--scenario"]).Errors);
    }

    [Fact]
    public void ScenarioCannotBeAppliedToRawShapesOrAWholeDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), $"awe-mesh-scenario-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var input = Path.Combine(root, "level5.omt");
            File.WriteAllBytes(input, []);

            Assert.Equal(1, MeshCommand.Execute(
                input, root, split: true, includeCollision: false,
                includeSprites: true, includeEditorIcons: false,
                scenarioName: "Level5d", verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));
            Assert.Equal(1, MeshCommand.Execute(
                root, root, split: false, includeCollision: false,
                includeSprites: true, includeEditorIcons: false,
                scenarioName: "Level5d", verbose: false,
                cancellationToken: TestContext.Current.CancellationToken));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static Option<T> Option<T>(Command command, string name) =>
        command.Options.OfType<Option<T>>().Single(option =>
            option.Name == name || option.Aliases.Contains(name, StringComparer.Ordinal));
}
