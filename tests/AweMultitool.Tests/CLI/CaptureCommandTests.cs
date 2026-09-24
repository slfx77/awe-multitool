using System.Buffers.Binary;
using System.CommandLine;
using AweMultitool.CLI;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.Core.Models;

namespace AweMultitool.Tests.CLI;

public sealed class CaptureCommandTests
{
    /// <summary>A successful geometry capture still reports unsupported source content without interpreting source text as markup.</summary>
    [Fact]
    public void CaptureReportsRetainedTextureLimitationAndPreservesSuccess()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var diagnostic = new SceneDiagnostic("granny.texture.unsupported-encoding",
            DocumentText.Resource("SceneDiagnostics.TextureUnavailable", DocumentText.Raw("body[0].bmp"),
                DocumentText.Resource("SceneDiagnostics.Encoding", "Granny 2", 3, 0)));
        var strings = SharedStrings.Create();

        CaptureCommand.WriteDiagnostics([diagnostic], error, strings, TestContext.Current.CancellationToken);
        var captured = false;
        var exitCode = CaptureCommand.ExecuteNativeCapture(() => captured = true, "capture.png", output, error);

        Assert.True(captured);
        Assert.Equal(0, exitCode);
        Assert.Contains("Captured ", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("unsupported-encoding", output.ToString(), StringComparison.Ordinal);
        Assert.Equal($"[{diagnostic.Code}] {diagnostic.Message.Resolve(strings)}{Environment.NewLine}", error.ToString());
        Assert.Contains("body[0].bmp", error.ToString(), StringComparison.Ordinal);
        Assert.Contains("Granny 2 encoding 3", error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>No source diagnostics produces no extra output; canceled requests do not publish stale warnings.</summary>
    [Fact]
    public void CaptureDiagnosticsHonorEmptyInputAndCancellation()
    {
        using var error = new StringWriter();
        var strings = SharedStrings.Create();
        CaptureCommand.WriteDiagnostics([], error, strings, TestContext.Current.CancellationToken);
        Assert.Empty(error.ToString());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => CaptureCommand.WriteDiagnostics(
            [new SceneDiagnostic("unsupported", DocumentText.Raw("missing texture"))], error, strings, cancellation.Token));
        Assert.Empty(error.ToString());
    }

    /// <summary>Once native work starts, output and retirement failures remain command failures without a second renderer.</summary>
    /// <param name="retirementFailure">Whether the failure comes from owner retirement instead of the output writer.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeExecutionFailuresRemainFailures(bool retirementFailure)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var failure = retirementFailure
            ? (Exception)new InvalidOperationException("GPU retirement remains uncertain")
            : new IOException("Output PNG cannot be written");

        var exitCode = CaptureCommand.ExecuteNativeCapture(() => throw failure, "capture.png", output, error);

        Assert.Equal(1, exitCode);
        Assert.Empty(output.ToString());
        Assert.Contains(failure.Message, error.ToString());
        Assert.DoesNotContain("Using the web viewer", error.ToString());
    }

    /// <summary>Command cancellation is propagated instead of becoming an ordinary failure or a fallback request.</summary>
    [Fact]
    public void NativeExecutionPreservesCancellation()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => CaptureCommand.ExecuteNativeCapture(
            cancellation.Token.ThrowIfCancellationRequested, "capture.png", output, error));

        Assert.Empty(output.ToString());
        Assert.Empty(error.ToString());
    }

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

    /// <summary>Exact occurrence selection is additive, keeps an omitted ordinal null, and preserves capture defaults.</summary>
    [Fact]
    public void OmtShapeOrdinalIsExplicitWithoutChangingDefaults()
    {
        var command = CaptureCommand.Create();
        var ordinal = Option<int?>(command, "--shape-ordinal");
        var shapeId = Option<int?>(command, "--shape-id");
        var parsed = command.Parse(["props.omt", "--shape-ordinal", "7"]);

        Assert.Empty(parsed.Errors);
        Assert.Equal(7, parsed.GetValue(ordinal));
        Assert.Null(parsed.GetValue(shapeId));
        Assert.Equal("capture.png", parsed.GetValue(Option<string>(command, "--output")));
        Assert.Equal("auto", parsed.GetValue(Option<string>(command, "--renderer")));
        Assert.Null(command.Parse(["props.omt", "--shape-id", "417"]).GetValue(ordinal));
        Assert.Null(default(CaptureCommand.CaptureLayers).ShapeOrdinal);
        Assert.NotEmpty(command.Parse(["props.omt", "--shape-ordinal"]).Errors);
        Assert.NotEmpty(command.Parse(["props.omt", "--shape-ordinal", "entry"]).Errors);
    }

    /// <summary>Ordinal validation rejects incompatible selection without reading a source and still allows collision geometry.</summary>
    [Fact]
    public void OmtShapeOrdinalRequiresOneNonnegativeOmtSelection()
    {
        var layers = new CaptureCommand.CaptureLayers(false, false, null, null, ShapeOrdinal: 0);
        Assert.Null(Validate("props.OMT", layers: layers));
        Assert.Null(Validate("props.omt", layers: layers with { IncludeCollision = true }));
        Assert.Equal("--shape-ordinal must be non-negative.",
            Validate("props.omt", layers: layers with { ShapeOrdinal = -1 }));
        Assert.Equal("--shape-id and --shape-ordinal are mutually exclusive.",
            Validate("props.omt", layers: layers with { ShapeId = 417 }));
        Assert.Equal("--shape-ordinal can only be used with an OMT container.",
            Validate("model.ase", layers: layers));
        Assert.Equal("--shape-id must be non-negative.",
            Validate("props.omt", layers: layers with { ShapeOrdinal = null, ShapeId = -1 }));
    }

    /// <summary>Every assembly-only switch is rejected for an exact shape occurrence, just as it is for an ID selection.</summary>
    /// <param name="option">The level-only workflow option whose accidental omission would change the requested capture.</param>
    [Theory]
    [InlineData("--no-entities")]
    [InlineData("--no-sky")]
    [InlineData("--icons")]
    [InlineData("--story")]
    [InlineData("--scenario")]
    public void OmtShapeOrdinalRejectsLevelOnlyOptions(string option)
    {
        var layers = new CaptureCommand.CaptureLayers(false, false, null, null, ShapeOrdinal: 2);
        layers = option switch
        {
            "--no-entities" => layers with { NoEntities = true },
            "--no-sky" => layers with { NoSky = true },
            "--icons" => layers with { IncludeEditorIcons = true },
            "--story" => layers with { StoryProgress = 0 },
            "--scenario" => layers with { Scenario = "Level5d" },
            _ => throw new ArgumentException("Unexpected capture option.", nameof(option))
        };

        Assert.Equal("--no-entities, --no-sky, --icons, --story, and --scenario apply to assembled levels, not an OMT --shape-ordinal.",
            Validate("props.omt", layers: layers));
        Assert.Equal("--no-entities, --no-sky, --icons, --story, and --scenario apply to assembled levels, not an OMT --shape-id.",
            Validate("props.omt", layers: layers with { ShapeOrdinal = null, ShapeId = 417 }));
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

    /// <summary>Copied Levels capture switches can disable the sky while an omitted switch preserves existing sky inclusion.</summary>
    [Fact]
    public void SkyOverrideIsExplicitAndPreservesOtherAssemblyOptions()
    {
        var command = CaptureCommand.Create();
        var noSky = Option<bool>(command, "--no-sky");
        var ordinary = command.Parse(["level.omt"]);
        Assert.Empty(ordinary.Errors);
        Assert.False(ordinary.GetValue(noSky));
        Assert.True(default(CaptureCommand.CaptureLayers).ToLevelAssemblyOptions().IncludeSky);

        var parsed = command.Parse(["level5.omt", "--scenario", "Level5d", "--no-entities", "--no-sky", "--icons", "--collision", "--story", "108"]);
        Assert.Empty(parsed.Errors);
        var layers = new CaptureCommand.CaptureLayers(
            parsed.GetValue(Option<bool>(command, "--collision")),
            parsed.GetValue(Option<bool>(command, "--no-entities")),
            parsed.GetValue(Option<int?>(command, "--story")),
            parsed.GetValue(Option<int?>(command, "--shape-id")),
            parsed.GetValue(Option<bool>(command, "--icons")),
            parsed.GetValue(Option<string?>(command, "--scenario")),
            parsed.GetValue(noSky));
        Assert.Null(Validate("level5.omt", layers: layers));
        var assembly = layers.ToLevelAssemblyOptions();
        Assert.False(assembly.IncludeSky);
        Assert.False(assembly.IncludeSprites);
        Assert.False(assembly.IncludeEntityMeshes);
        Assert.True(assembly.IncludeCollision);
        Assert.True(assembly.IncludeEditorIcons);
        Assert.Equal(108, assembly.StoryProgress);
        Assert.Equal("Level5d", layers.Scenario);
    }

    /// <summary>A sky switch is rejected where there is no assembled sky to suppress.</summary>
    [Fact]
    public void SkyOverrideCannotBeIgnoredByModelOrPropCapture()
    {
        var layers = new CaptureCommand.CaptureLayers(false, false, null, null, NoSky: true);
        Assert.Contains("OMT", Validate("model.ase", layers: layers));
        Assert.Contains("assembled levels", Validate("props.omt", layers: layers with { ShapeId = 2 }));
        Assert.Null(Validate("props.omt", layers: new CaptureCommand.CaptureLayers(true, false, null, 2)));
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
            "level.omt",
            layers: new CaptureCommand.CaptureLayers(false, false, 551, null)));
        Assert.Contains("--story", Validate(
            "level.omt",
            layers: new CaptureCommand.CaptureLayers(false, false, -1, null)));
        Assert.Null(Validate(
            "level.omt",
            layers: new CaptureCommand.CaptureLayers(false, false, 0, null)));
        Assert.Contains("--animation-time", Validate(
            animation: new CaptureCommand.CaptureAnimation(false, null, -0.1)));
    }

    [Fact]
    public void SourceSpecificOptionsCannotBeSilentlyIgnored()
    {
        Assert.Contains("OMT", Validate(
            "model.glb",
            layers: new CaptureCommand.CaptureLayers(true, false, null, null)));
        Assert.Contains("assembled levels", Validate(
            "props.omt",
            layers: new CaptureCommand.CaptureLayers(false, true, null, 4)));
        Assert.Contains("OMT", Validate(
            "model.glb",
            layers: new CaptureCommand.CaptureLayers(false, false, null, null, Scenario: "Level5d")));
        Assert.Contains("assembled levels", Validate(
            "props.omt",
            layers: new CaptureCommand.CaptureLayers(false, false, null, 4, Scenario: "Level5d")));
        Assert.Null(Validate(
            "level.omt",
            layers: new CaptureCommand.CaptureLayers(false, true, null, null, true)));
        Assert.Contains("entity-file stem", Validate(
            "level.omt",
            layers: new CaptureCommand.CaptureLayers(false, false, null, null, Scenario: " ")));
        Assert.Contains("mutually exclusive", Validate(
            "model.grn",
            animation: new CaptureCommand.CaptureAnimation(true, "idle.gr2", 0)));
        Assert.Contains("Granny 1", Validate(
            "model.gr2",
            animation: new CaptureCommand.CaptureAnimation(true, null, 0)));
        Assert.Contains("Granny 2", Validate(
            "model.grn",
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

            Assert.Contains("input model", Validate(model, Path.Combine(root, ".", "model.gr2")));
            Assert.Contains("animation source", Validate(
                model,
                Path.Combine(root, ".", "idle.gr2"),
                animation: new CaptureCommand.CaptureAnimation(false, animation, 0)));
            Assert.Contains(".png", Validate(model, Path.Combine(root, "capture.jpg")));
            Assert.Contains("--force", Validate(model, existing));
            Assert.Null(Validate(model, existing, force: true));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>Existing scripts keep working: the renderer defaults to auto and accepts only the three documented choices.</summary>
    [Fact]
    public void RendererDefaultsToAutoAndAcceptsOnlyKnownChoices()
    {
        var command = CaptureCommand.Create();
        var renderer = Option<string>(command, "--renderer");

        Assert.Equal("auto", command.Parse(["model.ase"]).GetValue(renderer));
        Assert.Equal("native", command.Parse(["model.ase", "--renderer", "native"]).GetValue(renderer));
        Assert.Equal("web", command.Parse(["model.ase", "--renderer", "web"]).GetValue(renderer));
        Assert.NotEmpty(command.Parse(["model.ase", "--renderer", "vulkan"]).Errors);
        Assert.Null(Validate("model.ase", renderer: "native"));
        Assert.Contains("--renderer", Validate("model.ase", renderer: "gpu"));
    }

    /// <summary>GLB renderer selection is admitted before format and GPU capability checks inspect the actual source.</summary>
    [Fact]
    public void NativeRendererCanBeRequiredForAGlb()
    {
        Assert.Null(Validate("model.glb", renderer: "native"));
        Assert.Null(Validate("model.glb", renderer: "auto"));
        Assert.Null(Validate("model.glb", renderer: "web"));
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
        bool force = false,
        string renderer = "auto")
    {
        return CaptureCommand.ValidateRequest(
            input,
            output ?? Path.Combine(
                Path.GetTempPath(), $"awe-capture-{Guid.NewGuid():N}.png"),
            cameraX, cameraY, cameraZ, yaw, pitch, fov, width, height,
            layers, animation, force, renderer);
    }

    private static Option<T> Option<T>(Command command, string name)
    {
        return command.Options.OfType<Option<T>>().Single(option =>
            option.Name == name || option.Aliases.Contains(name, StringComparer.Ordinal));
    }
}
