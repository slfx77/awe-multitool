using System.CommandLine;
using System.Numerics;
using AweMultitool.CLI;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks native viewport replay at the actual portable command-line parser boundary.</summary>
public sealed class CaptureViewStateTests
{
    /// <summary>A literal state retains its orthographic camera, roll, selected clip and independent clock.</summary>
    [Fact]
    public void LiteralStateRetainsNativePresentationAndOrdinarySourceOptions()
    {
        var command = CaptureCommand.Create();
        var state = State();
        const string input = "C:/games/actor's $(literal)`name.GR2";
        var parsed = command.Parse([input, "--animation", "idle.gr2", "--view-state", SceneCaptureStateJson.ToJson(state)]);
        Assert.Empty(parsed.Errors);
        Assert.Equal(input, parsed.GetValue((Argument<string>)command.Arguments[0]));
        var copied = parsed.GetValue(Option<SceneCaptureState?>(command, "--view-state"));
        Assert.NotNull(copied);
        Assert.Equal(SceneCaptureStateJson.ToJson(state), SceneCaptureStateJson.ToJson(copied));
        Assert.False(copied.Lens.IsPerspective);
        Assert.True(copied.Wireframe);
        Assert.Equal(0.75f, copied.ClipTimeSeconds);
        Assert.Equal(7.25, copied.PresentationTimeSeconds);
        Assert.Equal("idle.gr2", parsed.GetValue(Option<string?>(command, "--animation")));
        Assert.Equal("auto", parsed.GetValue(Option<string>(command, "--renderer")));
        Assert.Null(Validate(input, copied, new CaptureCommand.CaptureAnimation(false, "idle.gr2", 0)));

        var level = command.Parse(["level.omt", "--view-state", SceneCaptureStateJson.ToJson(state),
            "--scenario", "Level1", "--no-sky", "--icons", "--collision"]);
        Assert.Empty(level.Errors);
        Assert.True(level.GetValue(Option<bool>(command, "--no-sky")));
        Assert.True(level.GetValue(Option<bool>(command, "--icons")));
    }

    /// <summary>Even explicitly restating legacy defaults cannot silently override a copied native state.</summary>
    /// <param name="option">The conflicting legacy option.</param>
    /// <param name="value">A syntactically valid explicit value.</param>
    [Theory]
    [InlineData("--camera-x", "0")]
    [InlineData("--camera-y", "0")]
    [InlineData("--camera-z", "0")]
    [InlineData("--yaw", "0")]
    [InlineData("--pitch", "0")]
    [InlineData("--fov", "50")]
    [InlineData("--width", "1280")]
    [InlineData("--height", "800")]
    [InlineData("--animation-time", "0")]
    public void ExplicitPresentationOverridesAreRejected(string option, string value)
    {
        var parsed = CaptureCommand.Create().Parse(["model.gr2", "--view-state", SceneCaptureStateJson.ToJson(State()), option, value]);
        Assert.Contains(parsed.Errors, error => error.Message.Contains("--view-state", StringComparison.Ordinal) &&
            error.Message.Contains(option, StringComparison.Ordinal));
    }

    /// <summary>Malformed JSON and incompatible backends fail before source or output access.</summary>
    [Fact]
    public void InvalidStateAndWebOnlyInputsCannotFallBackSilently()
    {
        var command = CaptureCommand.Create();
        Assert.NotEmpty(command.Parse(["model.ase", "--view-state"]).Errors);
        Assert.Contains(command.Parse(["model.ase", "--view-state", "{}"]).Errors,
            error => error.Message.Contains("Invalid --view-state JSON", StringComparison.Ordinal));
        Assert.Contains(command.Parse(["model.ase", "--view-state", SceneCaptureStateJson.ToJson(State()),
            "--renderer", "web"]).Errors, error => error.Message.Contains("requires native", StringComparison.Ordinal));
        Assert.Contains("source model", Validate("model.glb", State()));
        Assert.Contains("native", Validate("model.ase", State(), renderer: "web"));
    }

    /// <summary>State dimensions follow the shared native budget while existing CLI dimension limits remain unchanged.</summary>
    [Fact]
    public void NativeStateDimensionsDoNotChangeLegacyDimensionDefaultsOrLimits()
    {
        var source = State();
        var wide = new SceneCaptureState(0, 9000, 1, source.Camera, source.Lens, source.Background,
            source.LightDirection, source.Ambient, source.LightIntensity, source.Wireframe, null, 0, 0);
        Assert.Null(Validate("model.ase", wide));
        Assert.Contains("--width", CaptureCommand.ValidateRequest("model.ase", "capture.png", null, null, null,
            0, 0, 50, 9000, 1, default, default, true));
    }

    /// <summary>Creates a rolled orthographic state with independent clip and presentation clocks.</summary>
    /// <returns>A source-independent native state accepted by the shared serializer.</returns>
    private static SceneCaptureState State() => new(0, 320, 200,
        new CameraPose(new Vector3(1, 2, 3), Vector3.UnitZ, new Vector3(1, 1, 0)),
        CameraLens.Orthographic(8, 0.25f, 300), new Vector3(0.1f), Vector3.UnitY, Vector3.One,
        0.5f, true, 0, 0.75f, 7.25);

    /// <summary>Validates the same source/output defaults passed by the actual command action.</summary>
    /// <param name="input">The explicit source identity.</param>
    /// <param name="state">The copied state.</param>
    /// <param name="animation">Optional source animation input.</param>
    /// <param name="renderer">The requested backend, defaulting to automatic admission.</param>
    /// <returns>A validation diagnostic, or null for an admitted request.</returns>
    private static string? Validate(string input, SceneCaptureState state,
        CaptureCommand.CaptureAnimation animation = default, string renderer = "auto") =>
        CaptureCommand.ValidateRequest(input, "capture.png", null, null, null, 0, 0, 50, 1280, 800,
            default, animation, true, renderer, state);

    /// <summary>Finds the typed option created by the production command.</summary>
    /// <typeparam name="T">The option's parsed value type.</typeparam>
    /// <param name="command">The real capture command.</param>
    /// <param name="name">The canonical option spelling.</param>
    /// <returns>The corresponding typed option.</returns>
    private static Option<T> Option<T>(Command command, string name) =>
        (Option<T>)command.Options.Single(option => option.Name == name || option.Aliases.Contains(name));
}
