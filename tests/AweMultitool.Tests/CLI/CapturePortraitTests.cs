// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using System.Numerics;
using AweMultitool.CLI;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks additive native portrait capture at the production parser, validation and renderer-selection boundaries.</summary>
public sealed class CapturePortraitTests
{
    /// <summary>Ordinary capture retains its size, backend and presentation defaults when portrait is omitted.</summary>
    [Fact]
    public void PortraitIsOptInAndOrdinaryRendererSelectionIsUnchanged()
    {
        var command = CaptureCommand.Create();
        var parsed = command.Parse(["model.gr2"]);

        Assert.Empty(parsed.Errors);
        Assert.False(parsed.GetValue(Option<bool>(command, "--portrait")));
        Assert.Equal(1280, parsed.GetValue(Option<int>(command, "--width")));
        Assert.Equal(800, parsed.GetValue(Option<int>(command, "--height")));
        Assert.Equal("auto", parsed.GetValue(Option<string>(command, "--renderer")));
        Assert.Equal("auto", CaptureCommand.ResolveRenderer("auto", null, false));
        Assert.Equal("native", CaptureCommand.ResolveRenderer("native", null, false));
        Assert.Equal("web", CaptureCommand.ResolveRenderer("web", null, false));
    }

    /// <summary>Portraits admit explicit dimensions, same-generation source animation and its selected sample time.</summary>
    /// <param name="renderer">Automatic admission or an explicitly required native backend.</param>
    [Theory]
    [InlineData("auto")]
    [InlineData("native")]
    public void PortraitPreservesDimensionsAndExplicitAnimationInputs(string renderer)
    {
        var command = CaptureCommand.Create();
        var parsed = command.Parse(["model.GR2", "--portrait", "--renderer", renderer,
            "--width", "512", "--height", "640", "--animation", "pose.gr2", "--animation-time", "1.25"]);

        Assert.Empty(parsed.Errors);
        Assert.True(parsed.GetValue(Option<bool>(command, "--portrait")));
        Assert.Equal(512, parsed.GetValue(Option<int>(command, "--width")));
        Assert.Equal(640, parsed.GetValue(Option<int>(command, "--height")));
        Assert.Equal("pose.gr2", parsed.GetValue(Option<string?>(command, "--animation")));
        Assert.Equal(1.25, parsed.GetValue(Option<double>(command, "--animation-time")));
        Assert.Null(Validate("model.GR2", renderer, 512, 640,
            new CaptureCommand.CaptureAnimation(false, "pose.gr2", 1.25)));
        Assert.Equal("native", CaptureCommand.ResolveRenderer(renderer, null, true));
    }

    /// <summary>A Granny 1 caller may retain its existing explicit self-contained animation choice.</summary>
    [Fact]
    public void PortraitAllowsExplicitOwnGranny1Animation()
    {
        var command = CaptureCommand.Create();
        var parsed = command.Parse(["model.grn", "--portrait", "--animate", "--animation-time", "0.5"]);

        Assert.Empty(parsed.Errors);
        Assert.True(parsed.GetValue(Option<bool>(command, "--animate")));
        Assert.Null(Validate("model.grn", animation: new CaptureCommand.CaptureAnimation(true, null, .5)));
    }

    /// <summary>Every explicit legacy camera component conflicts with portrait framing, including restated defaults.</summary>
    /// <param name="option">An explicit camera option.</param>
    /// <param name="value">Its valid default-equivalent value.</param>
    [Theory]
    [InlineData("--camera-x", "0")]
    [InlineData("--camera-y", "0")]
    [InlineData("--camera-z", "0")]
    [InlineData("--yaw", "0")]
    [InlineData("--pitch", "0")]
    [InlineData("--fov", "50")]
    public void PortraitRejectsExplicitCameraOverrides(string option, string value)
    {
        var parsed = CaptureCommand.Create().Parse(["model.gr2", "--portrait", option, value]);

        Assert.Contains(parsed.Errors, error => error.Message.Contains("--portrait", StringComparison.Ordinal) &&
            error.Message.Contains(option, StringComparison.Ordinal));
    }

    /// <summary>Copied viewport state cannot replace the gallery policy and a web request cannot silently substitute rendering.</summary>
    [Fact]
    public void PortraitRejectsCopiedViewStateAndExplicitWebRenderer()
    {
        var command = CaptureCommand.Create();
        var state = State();

        Assert.Contains(command.Parse(["model.gr2", "--portrait", "--view-state", SceneCaptureStateJson.ToJson(state)]).Errors,
            error => error.Message.Contains("--portrait", StringComparison.Ordinal) &&
                     error.Message.Contains("--view-state", StringComparison.Ordinal));
        Assert.Contains(command.Parse(["model.gr2", "--portrait", "--renderer", "web"]).Errors,
            error => error.Message.Contains("--portrait requires native", StringComparison.Ordinal));
        Assert.Contains("--portrait requires native", Validate(renderer: "web"));
        Assert.Contains("--view-state", Validate(state: state));
        Assert.Equal("native", CaptureCommand.ResolveRenderer("auto", state, false));
    }

    /// <summary>Level inputs are rejected before source access while portrait sizes and sample times keep existing numeric limits.</summary>
    [Fact]
    public void PortraitValidationRejectsLevelsAndInvalidDimensionsOrTime()
    {
        Assert.Contains("cannot capture a level", Validate("level.omt"));
        Assert.Contains("cannot capture a level", Validate("LEVEL.OMT"));
        Assert.Contains("--width", Validate(width: 0));
        Assert.Contains("total", Validate(width: 8192, height: 8192));
        Assert.Contains("--animation-time", Validate(animation: new CaptureCommand.CaptureAnimation(false, null, -1)));
        Assert.Contains("--animation-time", Validate(animation: new CaptureCommand.CaptureAnimation(false, null, double.NaN)));
        Assert.Null(Validate(width: 96, height: 96));
    }

    /// <summary>Programmatic invocation also rejects a changed camera before native owners or an output file are opened.</summary>
    [Fact]
    public void PortraitValidationRejectsChangedCameraValues()
    {
        Assert.Contains("--portrait", CaptureCommand.ValidateRequest("model.gr2", "capture.png", 0, 0, 0,
            0, 0, 50, 1280, 800, default, default, true, portrait: true));
        Assert.Contains("--yaw", CaptureCommand.ValidateRequest("model.gr2", "capture.png", null, null, null,
            10, 0, 50, 1280, 800, default, default, true, portrait: true));
        Assert.Contains("--pitch", CaptureCommand.ValidateRequest("model.gr2", "capture.png", null, null, null,
            0, 10, 50, 1280, 800, default, default, true, portrait: true));
        Assert.Contains("--fov", CaptureCommand.ValidateRequest("model.gr2", "capture.png", null, null, null,
            0, 0, 40, 1280, 800, default, default, true, portrait: true));
    }

    /// <summary>Creates a valid copied state solely to exercise the mutually exclusive parser path.</summary>
    /// <returns>A source-independent native camera and output state.</returns>
    private static SceneCaptureState State() => new(0, 320, 200,
        new CameraPose(new Vector3(1, 2, 3), Vector3.UnitZ, Vector3.UnitY),
        CameraLens.Orthographic(8, .25f, 300), new Vector3(.1f), Vector3.UnitY, Vector3.One,
        .5f, false, null, 0, 0);

    /// <summary>Applies the actual command's source and numeric admission without touching source files or rendering.</summary>
    /// <param name="input">A requested source path.</param>
    /// <param name="renderer">The requested rendering backend.</param>
    /// <param name="width">The requested PNG width.</param>
    /// <param name="height">The requested PNG height.</param>
    /// <param name="animation">The explicit source selection and sample time.</param>
    /// <param name="state">An optional conflicting copied state.</param>
    /// <returns>The production validation diagnostic, or null when the options are admitted.</returns>
    private static string? Validate(string input = "model.gr2", string renderer = "auto", int width = 1280,
        int height = 800, CaptureCommand.CaptureAnimation animation = default, SceneCaptureState? state = null) =>
        CaptureCommand.ValidateRequest(input, "capture.png", null, null, null, 0, 0, 50, width, height,
            default, animation, true, renderer, state, portrait: true);

    /// <summary>Finds the actual typed production option by its canonical spelling or alias.</summary>
    /// <typeparam name="T">The parsed value type.</typeparam>
    /// <param name="command">The production capture command.</param>
    /// <param name="name">The exact CLI option spelling.</param>
    /// <returns>The corresponding typed option.</returns>
    private static Option<T> Option<T>(Command command, string name) =>
        (Option<T>)command.Options.Single(option => option.Name == name || option.Aliases.Contains(name));
}
