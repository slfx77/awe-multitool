using System.Buffers.Binary;
using System.CommandLine;
using AweMultitool.CLI;
using Xunit;

namespace AweMultitool.Tests.CLI;

public sealed class CaptureCommandTests
{
    [Fact]
    public void GrannyAnimationOptionsAreExplicitAndTimeDefaultsToZero()
    {
        var command = CaptureCommand.Create();
        var animate = Option<bool>(command, "--animate");
        var animation = Option<string?>(command, "--animation");
        var time = Option<double>(command, "--animation-time");

        var granny1 = command.Parse(["model.grn", "-a", "--animation-time", "1.25"]);
        Assert.Empty(granny1.Errors);
        Assert.True(granny1.GetValue(animate));
        Assert.Null(granny1.GetValue(animation));
        Assert.Equal(1.25, granny1.GetValue(time));

        var granny2 = command.Parse(["model.GR2", "--animation", "idle.GR2"]);
        Assert.Empty(granny2.Errors);
        Assert.False(granny2.GetValue(animate));
        Assert.Equal("idle.GR2", granny2.GetValue(animation));
        Assert.Equal(0, granny2.GetValue(time));

        Assert.NotEmpty(command.Parse(["model.GR2", "--animation"]).Errors);
        Assert.True(command.Parse(["model.glb", "--force"]).GetValue(
            Option<bool>(command, "--force")));
    }

    [Fact]
    public void OmtShapeSelectionIsExplicit()
    {
        var command = CaptureCommand.Create();
        var shapeId = Option<int?>(command, "--shape-id");

        var parsed = command.Parse(["props.omt", "--shape-id", "417"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal(417, parsed.GetValue(shapeId));
        Assert.Null(command.Parse(["level.omt"]).GetValue(shapeId));
        Assert.NotEmpty(command.Parse(["props.omt", "--shape-id"]).Errors);
    }

    [Fact]
    public void OmtScenarioAndEditorLayersAreExplicit()
    {
        var command = CaptureCommand.Create();
        var scenario = Option<string?>(command, "--scenario");
        var icons = Option<bool>(command, "--icons");

        var parsed = command.Parse(["level5.omt", "--scenario", "Level5d.gam", "--icons"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal("Level5d.gam", parsed.GetValue(scenario));
        Assert.True(parsed.GetValue(icons));
        Assert.NotEmpty(command.Parse(["level5.omt", "--scenario"]).Errors);
    }

    [Fact]
    public void GlbHeaderValidationPinsMagicVersionAndDeclaredLength()
    {
        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(header, 0x46546C67);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], 2);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], 12);

        Assert.Null(CaptureCommand.ValidateGlbHeader(header));

        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], 13);
        Assert.Contains("length", CaptureCommand.ValidateGlbHeader(header));

        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], 12);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], 1);
        Assert.Contains("version 2", CaptureCommand.ValidateGlbHeader(header));

        header.Clear();
        Assert.Contains("not a glTF", CaptureCommand.ValidateGlbHeader(header));
    }

    [Fact]
    public void CaptureGeometryAndNumericOptionsAreValidatedBeforeRendering()
    {
        Assert.Contains("supplied together", Validate(
            cameraX: 1, cameraY: null, cameraZ: 3));
        Assert.Contains("finite", Validate(cameraX: double.NaN, cameraY: 2, cameraZ: 3));
        Assert.Contains("--fov", Validate(fov: double.PositiveInfinity));
        Assert.Contains("--fov", Validate(fov: 180));
        Assert.Contains("--width", Validate(width: 0));
        Assert.Contains("total", Validate(width: 8192, height: 8192));
        Assert.Contains("--story", Validate(
            input: "level.omt",
            layers: new CaptureCommand.CaptureLayers(false, false, 551, null)));
        Assert.Contains("--story", Validate(
            input: "level.omt",
            layers: new CaptureCommand.CaptureLayers(false, false, -1, null)));
        Assert.Null(Validate(
            input: "level.omt",
            layers: new CaptureCommand.CaptureLayers(false, false, 0, null)));
        Assert.Contains("--animation-time", Validate(
            animation: new CaptureCommand.CaptureAnimation(false, null, -0.1)));
    }

    [Fact]
    public void SourceSpecificOptionsCannotBeSilentlyIgnored()
    {
        Assert.Contains("OMT", Validate(
            input: "model.glb",
            layers: new CaptureCommand.CaptureLayers(true, false, null, null)));
        Assert.Contains("assembled levels", Validate(
            input: "props.omt",
            layers: new CaptureCommand.CaptureLayers(false, true, null, 4)));
        Assert.Contains("OMT", Validate(
            input: "model.glb",
            layers: new CaptureCommand.CaptureLayers(false, false, null, null, Scenario: "Level5d")));
        Assert.Contains("assembled levels", Validate(
            input: "props.omt",
            layers: new CaptureCommand.CaptureLayers(false, false, null, 4, Scenario: "Level5d")));
        Assert.Null(Validate(
            input: "level.omt",
            layers: new CaptureCommand.CaptureLayers(false, true, null, null, IncludeEditorIcons: true)));
        Assert.Contains("entity-file stem", Validate(
            input: "level.omt",
            layers: new CaptureCommand.CaptureLayers(false, false, null, null, Scenario: " ")));
        Assert.Contains("mutually exclusive", Validate(
            input: "model.grn",
            animation: new CaptureCommand.CaptureAnimation(true, "idle.gr2", 0)));
        Assert.Contains("Granny 1", Validate(
            input: "model.gr2",
            animation: new CaptureCommand.CaptureAnimation(true, null, 0)));
        Assert.Contains("Granny 2", Validate(
            input: "model.grn",
            animation: new CaptureCommand.CaptureAnimation(false, "idle.gr2", 0)));
    }

    [Fact]
    public void CaptureOutputCannotDestroyInputsOrImplicitlyReplaceAFile()
    {
        var root = Path.Combine(Path.GetTempPath(), $"awe-capture-options-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var model = Path.Combine(root, "model.gr2");
            var animation = Path.Combine(root, "idle.gr2");
            var existing = Path.Combine(root, "capture.png");
            File.WriteAllText(model, "model");
            File.WriteAllText(animation, "animation");
            File.WriteAllText(existing, "existing");

            Assert.Contains("input model", Validate(input: model, output: Path.Combine(root, ".", "model.gr2")));
            Assert.Contains("animation source", Validate(
                input: model,
                output: Path.Combine(root, ".", "idle.gr2"),
                animation: new CaptureCommand.CaptureAnimation(false, animation, 0)));
            Assert.Contains(".png", Validate(input: model, output: Path.Combine(root, "capture.jpg")));
            Assert.Contains("--force", Validate(input: model, output: existing));
            Assert.Null(Validate(input: model, output: existing, force: true));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string? Validate(
        string input = "model.glb",
        string? output = null,
        double? cameraX = null,
        double? cameraY = null,
        double? cameraZ = null,
        double yaw = 0,
        double pitch = 0,
        double fov = 50,
        int width = 1280,
        int height = 800,
        CaptureCommand.CaptureLayers layers = default,
        CaptureCommand.CaptureAnimation animation = default,
        bool force = false) =>
        CaptureCommand.ValidateRequest(
            input,
            output ?? Path.Combine(
                Path.GetTempPath(), $"awe-capture-{Guid.NewGuid():N}.png"),
            cameraX, cameraY, cameraZ, yaw, pitch, fov, width, height,
            layers, animation, force);

    private static Option<T> Option<T>(Command command, string name) =>
        command.Options.OfType<Option<T>>().Single(option =>
            option.Name == name || option.Aliases.Contains(name, StringComparer.Ordinal));
}
