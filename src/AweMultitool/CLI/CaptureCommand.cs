using System.Globalization;
using AweMultitool.Core.Localization;
using System.Buffers.Binary;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Diagnostics.CodeAnalysis;
using AweMultitool.Core.CommandLine;
using AweMultitool.Core.Operations;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Omt;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Core.Presentation;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Localization;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>
///     Renders a level or mesh to a PNG headlessly, through the native Direct3D 12 scene renderer or the
///     three.js viewer the GUI previously used.
/// </summary>
/// <remarks>
///     The camera options match what pressing <c>P</c> in the GUI viewer copies to the clipboard, so a
///     spot found interactively replays from a script. Without them the capture uses the viewer's
///     automatic framing. <c>--renderer auto</c> uses the native renderer for scenes it supports and
///     falls back to the web viewer, reporting why on standard error.
///     <c>--view-state</c> instead replays the native viewport's complete JSON state and requires the
///     native renderer. Camera, output-size and animation-time overrides cannot be combined with it;
///     source-selection options such as scenario, layers and explicit animation input remain applicable.
///     <c>--portrait</c> uses the native gallery's face crop for supported authored model anatomy,
///     with the first prepared source clip or rest pose. It excludes camera overrides and copied view state.
/// </remarks>
public static class CaptureCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Selects the native renderer when the scene is supported, otherwise the web viewer.</summary>
    internal const string AutoRenderer = "auto";
    /// <summary>Requires the native Direct3D 12 renderer.</summary>
    internal const string NativeRenderer = "native";
    /// <summary>Requires the bundled three.js viewer.</summary>
    internal const string WebRenderer = "web";

    /// <summary>Creates capture options and the action that validates input before preparing or rendering a scene.</summary>
    /// <returns>A new command retaining existing defaults and explicit source-occurrence selection.</returns>
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = Strings.GetString("Cli.Capture.Input.Description")
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = Strings.GetString("Cli.Capture.Output.Description"),
            DefaultValueFactory = _ => "capture.png"
        };
        var cameraX = new Option<double?>("--camera-x") { Description = Strings.GetString("Cli.Capture.CameraX.Description") };
        var cameraY = new Option<double?>("--camera-y");
        var cameraZ = new Option<double?>("--camera-z");
        var yawOption = new Option<double>("--yaw") { Description = Strings.GetString("Cli.Capture.Yaw.Description") };
        var pitchOption = new Option<double>("--pitch") { Description = Strings.GetString("Cli.Capture.Pitch.Description") };
        var fovOption = new Option<double>("--fov")
        {
            Description = Strings.GetString("Cli.Capture.Fov.Description"),
            DefaultValueFactory = _ => 50
        };
        var widthOption = new Option<int>("--width") { DefaultValueFactory = _ => 1280 };
        var heightOption = new Option<int>("--height") { DefaultValueFactory = _ => 800 };
        var collisionOption = new Option<bool>("--collision")
        {
            Description = Strings.GetString("Cli.Capture.Collision.Description")
        };
        var noEntitiesOption = new Option<bool>("--no-entities")
        {
            Description = Strings.GetString("Cli.Capture.NoEntities.Description")
        };
        var noSkyOption = new Option<bool>("--no-sky")
        {
            Description = Strings.GetString("Cli.Capture.NoSky.Description")
        };
        var storyOption = new Option<int?>("--story")
        {
            Description = Strings.GetString("Cli.Capture.Story.Description")
        };
        var iconsOption = new Option<bool>("--icons")
        {
            Description = Strings.GetString("Cli.Capture.Icons.Description")
        };
        var scenarioOption = new Option<string?>("--scenario")
        {
            Description = Strings.GetString("Cli.Capture.Scenario.Description")
        };
        var shapeIdOption = new Option<int?>("--shape-id")
        {
            Description = Strings.GetString("Cli.Capture.ShapeId.Description")
        };
        var shapeOrdinalOption = new Option<int?>("--shape-ordinal")
        {
            Description = Strings.GetString("Cli.Capture.ShapeOrdinal.Description")
        };
        var animateOption = new Option<bool>("-a", "--animate")
        {
            Description = Strings.GetString("Cli.Capture.Animate.Description")
        };
        var animationOption = new Option<string?>("--animation")
        {
            Description = Strings.GetString("Cli.Capture.Animation.Description")
        };
        var bindPoseOption = new Option<bool>("--bind-pose")
        {
            Description = Strings.GetString("Cli.Capture.BindPose.Description")
        };
        var animationTimeOption = new Option<double>("--animation-time")
        {
            Description = Strings.GetString("Cli.Capture.AnimationTime.Description"),
            DefaultValueFactory = _ => 0
        };
        var viewStateOption = new Option<SceneCaptureState?>("--view-state")
        {
            Description = Strings.GetString("Cli.Capture.ViewState.Description"),
            Arity = ArgumentArity.ExactlyOne,
            CustomParser = ParseViewState
        };
        var portraitOption = new Option<bool>("--portrait")
        {
            Description = Strings.GetString("Cli.Capture.Portrait.Description")
        };
        var forceOption = new Option<bool>("--force")
        {
            Description = Strings.GetString("Cli.Capture.Force.Description")
        };
        var rendererOption = new Option<string>("--renderer")
        {
            Description = Strings.GetString("Cli.Capture.Renderer.Description"),
            DefaultValueFactory = _ => AutoRenderer
        };
        rendererOption.AcceptOnlyFromAmong(AutoRenderer, NativeRenderer, WebRenderer);

        var command = new Command(
            "capture", Strings.GetString("Cli.Capture.Description"));
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(cameraX);
        command.Options.Add(cameraY);
        command.Options.Add(cameraZ);
        command.Options.Add(yawOption);
        command.Options.Add(pitchOption);
        command.Options.Add(fovOption);
        command.Options.Add(widthOption);
        command.Options.Add(heightOption);
        command.Options.Add(collisionOption);
        command.Options.Add(noEntitiesOption);
        command.Options.Add(noSkyOption);
        command.Options.Add(storyOption);
        command.Options.Add(iconsOption);
        command.Options.Add(scenarioOption);
        command.Options.Add(shapeIdOption);
        command.Options.Add(shapeOrdinalOption);
        command.Options.Add(animateOption);
        command.Options.Add(animationOption);
        command.Options.Add(bindPoseOption);
        command.Options.Add(animationTimeOption);
        command.Options.Add(viewStateOption);
        command.Options.Add(portraitOption);
        command.Options.Add(forceOption);
        command.Options.Add(rendererOption);
        var sourceRootOption = ModelInfoCommand.CreateSourceRootOption();
        command.Options.Add(sourceRootOption);
        var outfitOptions = new BfbbOutfitCommandOptions(command);
        command.Validators.Add(result =>
        {
            if (result.GetValue(bindPoseOption) && (result.GetValue(animateOption) || result.GetValue(animationOption) is not null))
                result.AddError(Strings.GetString("Cli.Capture.BindPoseConflictsWithAnimation"));
        });
        Option[] viewOverrides = [cameraX, cameraY, cameraZ, yawOption, pitchOption, fovOption,
            widthOption, heightOption, animationTimeOption];
        command.Validators.Add(result =>
        {
            if (result.GetResult(viewStateOption) is not { Implicit: false }) return;
            foreach (var option in viewOverrides.Where(option => result.GetResult(option) is { Implicit: false }))
                result.AddError(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.ViewStateCannotBeCombinedWith"), option.Name));
            if (result.GetValue(rendererOption) == WebRenderer)
                result.AddError(Strings.GetString("Cli.Capture.ViewStateRequiresNativeRenderingAndCannot"));
        });
        Option[] portraitOverrides = [cameraX, cameraY, cameraZ, yawOption, pitchOption, fovOption, viewStateOption];
        command.Validators.Add(result =>
        {
            if (!result.GetValue(portraitOption)) return;
            foreach (var option in portraitOverrides.Where(option => result.GetResult(option) is { Implicit: false }))
                result.AddError(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.PortraitCannotBeCombinedWith"), option.Name));
            if (result.GetValue(rendererOption) == WebRenderer)
                result.AddError(Strings.GetString("Cli.Capture.PortraitRequiresNativeRenderingAndCannotBe"));
        });

        command.SetAction((parseResult, cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Execute(
                parseResult.GetValue(inputArgument)!,
                parseResult.GetValue(outputOption)!,
                parseResult.GetValue(cameraX),
                parseResult.GetValue(cameraY),
                parseResult.GetValue(cameraZ),
                parseResult.GetValue(yawOption),
                parseResult.GetValue(pitchOption),
                parseResult.GetValue(fovOption),
                parseResult.GetValue(widthOption),
                parseResult.GetValue(heightOption),
                new CaptureLayers(
                    parseResult.GetValue(collisionOption),
                    parseResult.GetValue(noEntitiesOption),
                    parseResult.GetValue(storyOption),
                    parseResult.GetValue(shapeIdOption),
                    parseResult.GetValue(iconsOption),
                    parseResult.GetValue(scenarioOption),
                    parseResult.GetValue(noSkyOption),
                    parseResult.GetValue(shapeOrdinalOption)),
                new CaptureAnimation(
                    parseResult.GetValue(animateOption),
                    parseResult.GetValue(animationOption),
                    parseResult.GetValue(animationTimeOption),
                    parseResult.GetValue(bindPoseOption)),
                parseResult.GetValue(forceOption),
                parseResult.GetValue(rendererOption)!,
                parseResult.GetValue(viewStateOption),
                parseResult.GetValue(portraitOption),
                outfitOptions.Capture(parseResult),
                parseResult.GetValue(sourceRootOption),
                cancellationToken));
        });

        return command;
    }

    /// <summary>Parses the literal state argument through Shared's strict versioned JSON boundary.</summary>
    /// <param name="result">The parser-owned single JSON token.</param>
    /// <returns>The validated portable state, or null with a command-line error for invalid input.</returns>
    private static SceneCaptureState? ParseViewState(ArgumentResult result)
    {
        if (result.Tokens.Count != 1) return null;
        try { return SceneCaptureStateJson.FromJson(result.Tokens[0].Value); }
        catch (FormatException exception)
        {
            result.AddError(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.InvalidViewStateJSON"), exception.Message));
            return null;
        }
    }

    /// <summary>Which layers of a level the capture includes.</summary>
    /// <param name="IncludeCollision">Whether normally invisible collision polygons are included.</param>
    /// <param name="NoEntities">Whether assembled level entities are omitted.</param>
    /// <param name="StoryProgress">The optional level story counter.</param>
    /// <param name="ShapeId">An optional shape ID, selecting the first matching shape in directory order.</param>
    /// <param name="IncludeEditorIcons">Whether assembled levels include editor-only icons.</param>
    /// <param name="Scenario">The optional assembled level scenario stem.</param>
    /// <param name="NoSky">Whether the assembled level sky is omitted.</param>
    /// <param name="ShapeOrdinal">An optional exact shape occurrence in the original all-entry directory.</param>
    internal readonly record struct CaptureLayers(
        bool IncludeCollision,
        bool NoEntities,
        int? StoryProgress,
        int? ShapeId,
        bool IncludeEditorIcons = false,
        string? Scenario = null,
        bool NoSky = false,
        int? ShapeOrdinal = null)
    {
        /// <summary>Applies capture switches to the ordinary level defaults without changing unspecified layers.</summary>
        /// <returns>The exact layer and story selection used by the level assembler.</returns>
        internal LevelAssemblyOptions ToLevelAssemblyOptions() => new()
        {
            IncludeCollision = IncludeCollision,
            IncludeSprites = !NoEntities,
            IncludeEntityMeshes = !NoEntities,
            IncludeSky = !NoSky,
            IncludeEditorIcons = IncludeEditorIcons,
            StoryProgress = StoryProgress
        };
    }

    /// <summary>How a model's animation is selected and sampled for a deterministic capture.</summary>
    internal readonly record struct CaptureAnimation(
        bool AnimateOwn,
        string? AnimationPath,
        double TimeSeconds,
        bool BindPose = false);

    private static int Execute(
        string input, string output,
        double? cameraX, double? cameraY, double? cameraZ,
        double yaw, double pitch, double fov,
        int width, int height, CaptureLayers layers, CaptureAnimation animation,
        bool force, string renderer, SceneCaptureState? viewState, bool portrait,
        IReadOnlyDictionary<string, string> outfitOptions, string? sourceRoot, CancellationToken cancellationToken)
    {
        if (ValidateRequest(
                input, output, cameraX, cameraY, cameraZ, yaw, pitch, fov,
                width, height, layers, animation, force, renderer, viewState, portrait) is { } requestError)
        {
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.Error"), Markup.Escape(requestError)));
            return 1;
        }
        if (ValidateOutfitRequest(input, renderer, sourceRoot, outfitOptions) is { } outfitError)
        {
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.Error"), Markup.Escape(outfitError)));
            return 1;
        }
        renderer = outfitOptions.Count == 0 ? ResolveRenderer(renderer, viewState, portrait) : NativeRenderer;

#if !WINDOWS_GUI
        _ = input;
        _ = output;
        _ = cameraX;
        _ = cameraY;
        _ = cameraZ;
        _ = yaw;
        _ = pitch;
        _ = fov;
        _ = width;
        _ = height;
        _ = layers;
        _ = animation;
        _ = force;
        _ = renderer;
        _ = outfitOptions;
        _ = sourceRoot;
        _ = cancellationToken;
        AnsiConsole.MarkupLine(Strings.GetString("Cli.Capture.ErrorCaptureRendersThroughDirect3DOrWebView2"));
        return 2;
#else
        if (!File.Exists(input))
        {
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.ErrorNotFound"), Markup.Escape(input)));
            return 1;
        }

        var defaultSourceRoot = DefaultBfbbSourceRoot(input, renderer, animation, sourceRoot);
        if (outfitOptions.Count != 0 || defaultSourceRoot is not null)
        {
            try
            {
                var retainedRoot = sourceRoot ?? defaultSourceRoot;
                var readerOptions = CaptureReaderOptions(animation, outfitOptions, input, retainedRoot);
                return BfbbModelCapture.RunAsync(input, retainedRoot, readerOptions, (prepared, token) =>
                {
                    var selected = new CaptureSource(null, null, false,
                        string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.Triangles"), Path.GetFileName(input), prepared.Triangles),
                        SharedScene: prepared.SharedScene, Prepared: prepared);
                    return Task.FromResult(ExecutePreparedCapture(selected, output, cameraX, cameraY, cameraZ,
                        yaw, pitch, fov, width, height, animation, force, NativeRenderer, viewState, portrait,
                        retainInputFailures: true, token));
                }, cancellationToken).GetAwaiter().GetResult();
            }
            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                Console.Error.WriteLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.CaptureFailed"), failure));
                return 1;
            }
        }

        CaptureSource source;
        try
        {
            source = BuildSource(input, layers, animation, renderer != WebRenderer, viewState, cancellationToken);
            renderer = ResolvePreparedRenderer(renderer, source.SharedScene, animation);
        }
        catch (Exception ex) when (
            ex is InvalidDataException or InvalidOperationException or NotSupportedException or
            IOException or ArgumentException)
        {
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.Error"), Markup.Escape(ex.Message)));
            return 1;
        }

        return ExecutePreparedCapture(source, output, cameraX, cameraY, cameraZ, yaw, pitch, fov,
            width, height, animation, force, renderer, viewState, portrait, retainInputFailures: false, cancellationToken);
#endif
    }

#if WINDOWS_GUI
    /// <summary>Runs existing capture admission, camera, native rendering and ordinary web fallback over one prepared source.</summary>
    /// <param name="source">The prepared content; its caller retains every source prerequisite until this method returns.</param>
    /// <param name="output">The validated PNG destination.</param>
    /// <param name="cameraX">Optional camera X component.</param><param name="cameraY">Optional camera Y component.</param>
    /// <param name="cameraZ">Optional camera Z component.</param><param name="yaw">Yaw in degrees.</param>
    /// <param name="pitch">Pitch in degrees.</param><param name="fov">Vertical field of view in degrees.</param>
    /// <param name="width">Existing output width.</param><param name="height">Existing output height.</param>
    /// <param name="animation">The original selected animation and absolute sample time.</param>
    /// <param name="force">Whether the PNG may be replaced.</param><param name="renderer">The already committed renderer.</param>
    /// <param name="viewState">The original copied native viewport state, or null for camera options.</param>
    /// <param name="portrait">Whether the existing gallery portrait framing is requested.</param>
    /// <param name="retainInputFailures">Whether typed failed native retirement must reach the caller's source-last owner before reporting.</param>
    /// <param name="cancellationToken">Cancels rendering/output; native owner retirement remains part of the awaited operation.</param>
    /// <returns>The existing capture exit result; an explicit native renderer never falls back through GLB.</returns>
    private static int ExecutePreparedCapture(CaptureSource source, string output,
        double? cameraX, double? cameraY, double? cameraZ, double yaw, double pitch, double fov,
        int width, int height, CaptureAnimation animation, bool force, string renderer,
        SceneCaptureState? viewState, bool portrait, bool retainInputFailures, CancellationToken cancellationToken)
    {
        if (source.Error is { } sourceError)
        {
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.Error"), Markup.Escape(sourceError)));
            return 1;
        }
        if (portrait && source.IsLevel)
        {
            AnsiConsole.MarkupLine(Strings.GetString("Cli.Capture.ErrorPortraitRequiresSupportedModelAnatomyAnd"));
            return 1;
        }

        AnsiConsole.MarkupLine($"[grey]{Markup.Escape(source.Detail)}[/]");
        WriteDiagnostics(source.SharedScene?.Diagnostics ?? source.Document?.Diagnostics ?? [],
            Console.Error, SharedStrings.Create(), cancellationToken);

        var pose = cameraX is { } x && cameraY is { } y && cameraZ is { } z
            ? new CapturePose(x, y, z, yaw, pitch, fov)
            : null;

        if (renderer != WebRenderer)
        {
            var admitted = TryAdmitNativeScene(source.Document, source.SharedScene, source.NativeUnsupportedReason,
                viewState, portrait, NativeCapture.ValidateImportedMaterials, out var scene, out var reason, cancellationToken);
            if (!admitted)
            {
                if (renderer == NativeRenderer)
                {
                    Console.Error.WriteLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.CaptureFailedTheNativeRendererDoesNot"), reason));
                    return 1;
                }

                Console.Error.WriteLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.NativeCaptureUnavailableUsingTheWebViewer"), reason));
            }
            else
            {
                // Admission fallback happens before acquiring native owners or opening output. Once
                // native execution starts, a render, output or retirement failure ends this command.
                return ExecuteNativeCapture(() =>
                {
                    Task capture;
                    if (portrait)
                        capture = NativeCapture.RunPortraitAsync(scene!, width, height, output, animation.TimeSeconds, force, cancellationToken);
                    else if (viewState is null)
                        capture = NativeCapture.RunAsync(scene!, source.IsLevel, pose, width, height,
                            output, animation.TimeSeconds, force, cancellationToken);
                    else
                        capture = NativeCapture.RunAsync(scene!, viewState, output, force, cancellationToken);
                    capture.GetAwaiter().GetResult();
                }, output, Console.Out, Console.Error, retainInputFailures);
            }
        }

        var glb = source.Glb;
        if (glb is null)
        {
            (glb, _) = source.Prepared is { } prepared
                ? prepared.GetGlb(cancellationToken)
                : GltfModelExporter.BuildGlbBytes(source.Document!);
            if (glb is null)
            {
                AnsiConsole.MarkupLine(source.IsLevel
                    ? Strings.GetString("Cli.Capture.ErrorTheContainerHasNoDrawableGeometry")
                    : Strings.GetString("Cli.Capture.ErrorTheModelHasNoDrawableGeometry"));
                return 1;
            }
        }

        return HeadlessCapture.Run(
            glb, source.IsLevel, pose, width, height, output, animation.TimeSeconds, force);
    }
#endif

    /// <summary>Applies source and GPU material admission before capture acquires an owner or opens output.</summary>
    /// <param name="document">The legacy assembled level or compatibility source, when present.</param>
    /// <param name="sharedScene">The directly prepared source used when no legacy document is present.</param>
    /// <param name="sourceUnsupportedReason">The retained reason when direct source preparation was unavailable.</param>
    /// <param name="viewState">An optional copied original scene and animation selection.</param>
    /// <param name="portrait">Whether the existing portrait policy uses selected-clip preview admission.</param>
    /// <param name="validateMaterials">The platform's actual GPU material validator, called for either admitted source form.</param>
    /// <param name="scene">The exact admitted native document, or null on refusal.</param>
    /// <param name="reason">The unsupported source or GPU capability, or null on success.</param>
    /// <param name="cancellationToken">Cancels source conversion and material validation.</param>
    /// <returns>Whether native execution may begin; only unsupported capabilities permit renderer fallback.</returns>
    /// <exception cref="OperationCanceledException">Admission was canceled.</exception>
    internal static bool TryAdmitNativeScene(LegacyModelDocument? document, ModelDocument? sharedScene,
        string? sourceUnsupportedReason, SceneCaptureState? viewState, bool portrait,
        Action<ModelDocument, SceneCaptureState?, CancellationToken> validateMaterials,
        [NotNullWhen(true)] out ModelDocument? scene, out string? reason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(validateMaterials);
        cancellationToken.ThrowIfCancellationRequested();
        bool admitted;
        if (document is not null)
        {
            if (portrait)
                admitted = NativeModelPreviewAdmission.TryAdapt(document, out scene, out reason, cancellationToken);
            else if (viewState is null)
                admitted = NativeCaptureAdmission.TryAdapt(document, out scene, out reason, cancellationToken);
            else
                admitted = NativeCaptureAdmission.TryAdapt(document, viewState, out scene, out reason, cancellationToken);
        }
        else
        {
            scene = sharedScene;
            reason = sourceUnsupportedReason;
            admitted = scene is not null && NativeGlbAdmission.TryAdmit(scene, viewState, !portrait, out reason, cancellationToken);
        }
        if (admitted && scene is not null)
        {
            try
            {
                validateMaterials(scene, viewState, cancellationToken);
                return true;
            }
            catch (NotSupportedException failure) { reason = failure.Message; }
        }
        scene = null;
        return false;
    }

    /// <summary>Runs an admitted native capture once, preserving failure exit codes without retrying another renderer.</summary>
    /// <param name="capture">The complete native render, PNG write and owner retirement operation.</param>
    /// <param name="output">The output path reported only after the operation succeeds.</param>
    /// <param name="standardOutput">The successful capture message destination.</param>
    /// <param name="standardError">The failure message destination.</param>
    /// <returns>Zero on success, or one for an observed render, output or cleanup failure.</returns>
    /// <param name="retainInputFailures">When true, transfers typed unfinished native retirement to the caller's existing source owner.</param>
    /// <exception cref="OperationCanceledException">The capture was canceled.</exception>
    internal static int ExecuteNativeCapture(Action capture, string output, TextWriter standardOutput, TextWriter standardError,
        bool retainInputFailures = false)
    {
        try
        {
            capture();
            standardOutput.WriteLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.Captured"), Path.GetFullPath(output)));
            return 0;
        }
        catch (Exception exception) when (exception is not OperationCanceledException &&
                                           (!retainInputFailures || exception is not ModelSourceRetirementException))
        {
            standardError.WriteLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.CaptureFailed"), exception));
            return 1;
        }
    }

    /// <summary>Commits native-only presentation modes before admission can choose a fallback renderer.</summary>
    /// <param name="renderer">The validated requested backend.</param>
    /// <param name="viewState">An optional complete copied native state.</param>
    /// <param name="portrait">Whether the native gallery portrait policy is required.</param>
    /// <returns>The required native backend for either native presentation mode, otherwise the unchanged selection.</returns>
    internal static string ResolveRenderer(string renderer, SceneCaptureState? viewState, bool portrait) =>
        portrait || viewState is not null ? NativeRenderer : renderer;

    /// <summary>Uses the parsed format to keep original Granny 2 own clips on the native renderer, including renamed inputs.</summary>
    /// <param name="renderer">The validated renderer choice after native view-state and portrait selection.</param>
    /// <param name="scene">The scene produced from the input bytes, independent of its filename extension.</param>
    /// <param name="animation">The explicitly selected source animation.</param>
    /// <returns>Native rendering for own Granny 2 clips, or the unchanged renderer for other selections.</returns>
    /// <exception cref="NotSupportedException">An explicit web request cannot represent the selected native own-clip path.</exception>
    internal static string ResolvePreparedRenderer(string renderer, ModelDocument? scene, CaptureAnimation animation)
    {
        if (!animation.AnimateOwn || scene?.SourceFormat != "Granny2") return renderer;
        if (renderer == WebRenderer)
            throw new NotSupportedException(Strings.GetString("Cli.Capture.AGrannyModelSOwnAnimationRequires"));
        return NativeRenderer;
    }

    /// <summary>Reports retained source limitations before either capture backend renders its available content.</summary>
    /// <param name="diagnostics">Warnings from the prepared source, in their original order.</param>
    /// <param name="destination">Borrowed diagnostic output; ordinary capture output and exit codes are unchanged.</param>
    /// <param name="strings">The display catalog also used by the shared native diagnostic controls.</param>
    /// <param name="cancellationToken">Cancels between messages and before each write.</param>
    /// <exception cref="OperationCanceledException">The capture has been canceled.</exception>
    /// <exception cref="IOException">The diagnostic output cannot be written.</exception>
    internal static void WriteDiagnostics(IReadOnlyList<SceneDiagnostic> diagnostics, TextWriter destination,
        IStringCatalog strings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(strings);
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var diagnostic in diagnostics)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var message = diagnostic.Message.Resolve(strings);
            cancellationToken.ThrowIfCancellationRequested();
            destination.WriteLine($"[{diagnostic.Code}] {message}");
        }
    }

    /// <summary>Validates options before conversion or any output file is opened.</summary>
    internal static string? ValidateRequest(
        string input, string output,
        double? cameraX, double? cameraY, double? cameraZ,
        double yaw, double pitch, double fov,
        int width, int height, CaptureLayers layers, CaptureAnimation animation,
        bool force, string renderer = AutoRenderer, SceneCaptureState? viewState = null, bool portrait = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(output);

        if (renderer is not (AutoRenderer or NativeRenderer or WebRenderer))
        {
            return Strings.GetString("Cli.Capture.RendererMustBeAutoNativeOrWeb");
        }
        if (viewState is not null && renderer == WebRenderer)
            return Strings.GetString("Cli.Capture.ViewStateRequiresNativeRenderingRendererWeb");
        if (portrait && renderer == WebRenderer)
            return Strings.GetString("Cli.Capture.PortraitRequiresNativeRenderingRendererWebCannot");
        if (portrait && viewState is not null)
            return Strings.GetString("Cli.Capture.PortraitCannotBeCombinedWithViewState");
#pragma warning disable S1244 // These are exact CLI default sentinels; a tolerance would accept camera overrides.
        if (portrait && (cameraX is not null || cameraY is not null || cameraZ is not null ||
                         yaw != 0 || pitch != 0 || fov != 50))
            return Strings.GetString("Cli.Capture.PortraitCannotBeCombinedWithCameraPosition");
#pragma warning restore S1244

        var cameraComponents = (cameraX is null ? 0 : 1) +
                               (cameraY is null ? 0 : 1) +
                               (cameraZ is null ? 0 : 1);
        if (cameraComponents is > 0 and < 3)
        {
            return Strings.GetString("Cli.Capture.CameraXCameraYAndCameraZ");
        }

        if ((cameraX is { } x && !double.IsFinite(x)) ||
            (cameraY is { } y && !double.IsFinite(y)) ||
            (cameraZ is { } z && !double.IsFinite(z)) ||
            !double.IsFinite(yaw) || !double.IsFinite(pitch))
        {
            return Strings.GetString("Cli.Capture.CameraPositionYawAndPitchMustBe");
        }

        if (!double.IsFinite(fov) || fov <= 0 || fov >= 180)
        {
            return Strings.GetString("Cli.Capture.FovMustBeAFiniteNumberGreater");
        }

        const int maximumDimension = 8192;
        const long maximumPixels = 33_554_432;
        // Copied native state already enforces Shared's native image budget. Keep legacy numeric
        // options at their existing limits without rejecting an otherwise valid native viewport size.
        if (viewState is null && (width <= 0 || height <= 0 || width > maximumDimension || height > maximumDimension ||
            (long)width * height > maximumPixels))
        {
            return
                string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.WidthAndHeightMustBePositiveAt"), maximumDimension, maximumPixels);
        }

        if (layers.StoryProgress is < 0 or > 550)
        {
            return Strings.GetString("Cli.Capture.StoryMustBeBetweenAnd");
        }

        if (layers.ShapeId is < 0)
        {
            return Strings.GetString("Cli.Capture.ShapeIdMustBeNonNegative");
        }

        if (layers.ShapeOrdinal is < 0)
        {
            return Strings.GetString("Cli.Capture.ShapeOrdinalMustBeNonNegative");
        }

        if (layers.ShapeOrdinal is not null && layers.ShapeId is not null)
        {
            return Strings.GetString("Cli.Capture.ShapeIdAndShapeOrdinalAreMutually");
        }

        if (!double.IsFinite(animation.TimeSeconds) || animation.TimeSeconds < 0)
        {
            return Strings.GetString("Cli.Capture.AnimationTimeMustBeAFiniteNon");
        }

        if (animation.AnimateOwn && animation.AnimationPath is not null)
        {
            return Strings.GetString("Cli.Capture.AnimateAndAnimationAreMutuallyExclusive");
        }
        if (animation.BindPose && (animation.AnimateOwn || animation.AnimationPath is not null))
            return Strings.GetString("Cli.Capture.BindPoseConflictsWithAnimation");

        if (animation.AnimationPath is not null &&
            string.IsNullOrWhiteSpace(animation.AnimationPath))
        {
            return Strings.GetString("Cli.Capture.AnimationMustNameAGrannyGrnGr2");
        }

        var extension = Path.GetExtension(input);
        var isOmt = extension.Equals(".omt", StringComparison.OrdinalIgnoreCase);
        var isGrn = extension.Equals(".grn", StringComparison.OrdinalIgnoreCase);
        var isGr2 = extension.Equals(".gr2", StringComparison.OrdinalIgnoreCase);
        if (animation.BindPose && !isGrn && !isGr2)
            return Strings.GetString("Cli.Capture.BindPoseRequiresGranny");
        if (portrait && isOmt && layers.ShapeId is null && layers.ShapeOrdinal is null)
            return Strings.GetString("Cli.Capture.PortraitRequiresSupportedModelAnatomyAndCannot");
        if (!isOmt && layers.ShapeOrdinal is not null)
        {
            return Strings.GetString("Cli.Capture.ShapeOrdinalCanOnlyBeUsedWith");
        }
        var hasLevelOptions = layers.IncludeCollision || layers.NoEntities || layers.NoSky || layers.IncludeEditorIcons ||
                              layers.StoryProgress is not null || layers.ShapeId is not null ||
                              layers.Scenario is not null;
        if (!isOmt && hasLevelOptions)
        {
            return
                Strings.GetString("Cli.Capture.CollisionNoEntitiesNoSkyIconsStory");
        }

        if (isOmt && (layers.ShapeId is not null || layers.ShapeOrdinal is not null) &&
            (layers.NoEntities || layers.NoSky || layers.IncludeEditorIcons || layers.StoryProgress is not null ||
             layers.Scenario is not null))
        {
            var shapeOption = layers.ShapeOrdinal is not null ? "--shape-ordinal" : "--shape-id";
            return string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.NoEntitiesNoSkyIconsStoryAnd"), shapeOption);
        }

        if (layers.Scenario is not null && string.IsNullOrWhiteSpace(layers.Scenario))
        {
            return Strings.GetString("Cli.Capture.ScenarioMustNameAnEntityFileStem");
        }

        if (animation.AnimateOwn && !isGrn && !isGr2)
        {
            return Strings.GetString("Cli.Capture.AnimateCanOnlyBeUsedWithA");
        }
        if (animation.AnimateOwn && isGr2 && renderer == WebRenderer)
            return Strings.GetString("Cli.Capture.AGrannyModelSOwnAnimationRequires");

        if (animation.AnimationPath is not null && (!isGr2 && !isGrn ||
            !Path.GetExtension(animation.AnimationPath).Equals(extension, StringComparison.OrdinalIgnoreCase)))
        {
            return Strings.GetString("Cli.Capture.AnimationRequiresMatchingGenerationsGrannyGrnOr");
        }

        try
        {
            if (SamePath(input, output))
            {
                return Strings.GetString("Cli.Capture.TheOutputPathMustNotOverwriteThe");
            }

            if (animation.AnimationPath is { } animationPath && SamePath(animationPath, output))
            {
                return Strings.GetString("Cli.Capture.TheOutputPathMustNotOverwriteThe2");
            }

            if (!Path.GetExtension(output).Equals(".png", StringComparison.OrdinalIgnoreCase))
            {
                return Strings.GetString("Cli.Capture.TheCaptureOutputMustHaveAPng");
            }

            if (Directory.Exists(output))
            {
                return Strings.GetString("Cli.Capture.TheCaptureOutputNamesADirectoryNot");
            }

            if (!force && File.Exists(output))
            {
                return Strings.GetString("Cli.Capture.TheOutputPNGAlreadyExistsPassForce");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.InvalidCapturePath"), ex.Message);
        }

        return null;
    }

    /// <summary>Rejects explicit outfit selections that capture cannot faithfully replay before source preparation.</summary>
    /// <param name="input">The selected source-model path.</param><param name="renderer">The requested backend.</param>
    /// <param name="sourceRoot">Optional declared companion folder.</param>
    /// <param name="outfitOptions">Only the captured explicit outfit option family.</param>
    /// <returns>An actionable error, or null for ordinary capture or supported native loose-folder preparation.</returns>
    internal static string? ValidateOutfitRequest(string input, string renderer, string? sourceRoot,
        IReadOnlyDictionary<string, string> outfitOptions)
    {
        ArgumentNullException.ThrowIfNull(outfitOptions);
        if (sourceRoot is not null && string.IsNullOrWhiteSpace(sourceRoot))
        {
            return Strings.GetString("Cli.Capture.SourceRootRequiresANonblankFolderPath");
        }
        if (outfitOptions.Count == 0)
        {
            if (sourceRoot is null) return null;
            return renderer != WebRenderer && BfbbModelCapture.TryGetDefaultSourceRoot(input, out _)
                ? null : Strings.GetString("Cli.Capture.SourceRootRequiresBfbbOutfitSourceFor");
        }
        if (BfbbModelCapture.ValidateSelection(input, outfitOptions) is { } error) { return error; }
        return renderer == WebRenderer
            ? Strings.GetString("Cli.Capture.AnExplicitBFBBOutfitRequiresNativeRendering")
            : null;
    }

    /// <summary>Schedules the measured BFBB candidate while preserving ordinary external standalone-clip capture.</summary>
    /// <param name="input">The physical model path.</param><param name="renderer">The selected capture backend.</param>
    /// <param name="animation">The explicit animation choice, if any.</param>
    /// <param name="sourceRoot">An explicit retained boundary, or null for profile discovery.</param>
    /// <returns>The retained source root, or null when the ordinary physical capture route must remain in use.</returns>
    /// <remarks>The preview still validates executable, scene and model bytes before selecting any default role.</remarks>
    internal static string? DefaultBfbbSourceRoot(string input, string renderer, CaptureAnimation animation, string? sourceRoot)
    {
        if (renderer == WebRenderer || !BfbbModelCapture.TryGetDefaultSourceRoot(input, out var installation)) return null;
        if (sourceRoot is null && animation.AnimationPath is not null)
        {
            try { _ = GrannyConversionSelection.CapturePhysicalSelection(installation, animation.AnimateOwn, animation.AnimationPath); }
            catch (ArgumentException) { return null; }
        }
        return sourceRoot ?? installation;
    }

    /// <summary>Uses the existing GUI physical-animation policy with the same declared source folder as capture.</summary>
    /// <param name="animation">Existing --animate/--animation selections; ordinary capture validation runs first.</param>
    /// <param name="outfitOptions">The exact source-relative outfit selection, copied without normalization.</param>
    /// <param name="input">The physical base model, resolved from the current directory.</param>
    /// <param name="sourceRoot">The optional explicit folder boundary, never an inferred common ancestor.</param>
    /// <returns>A bounded immutable reader-option snapshot for the registered model preview.</returns>
    /// <exception cref="ArgumentException">An external clip lies outside the retained source or choices conflict.</exception>
    internal static IReadOnlyDictionary<string, string> CaptureReaderOptions(CaptureAnimation animation,
        IReadOnlyDictionary<string, string> outfitOptions, string input, string? sourceRoot)
    {
        var root = sourceRoot ?? Path.GetDirectoryName(Path.GetFullPath(input))!;
        var options = animation.BindPose || animation.AnimateOwn || animation.AnimationPath is not null
            ? new Dictionary<string, string>(GrannyConversionSelection.CapturePhysicalSelection(
                root, animation.AnimateOwn, animation.AnimationPath), StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in outfitOptions) { options.Add(pair.Key, pair.Value); }
        return ModelOptionBag.Copy(options);
    }

    private static bool SamePath(string left, string right)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), comparison);
    }

#if WINDOWS_GUI
    /// <summary>A capture input retaining either game-normalized data or original GLB bytes and its shared native scene.</summary>
    /// <param name="Document">The builder's model, when the input is a source format.</param>
    /// <param name="Glb">The caller's glTF binary, when the input is already one.</param>
    /// <param name="IsLevel">Whether automatic framing uses the level view.</param>
    /// <param name="Detail">The summary line printed before rendering.</param>
    /// <param name="Error">An input error that ends the command.</param>
    /// <param name="SharedScene">The directly prepared or imported shared scene, without an application model round trip.</param>
    /// <param name="NativeUnsupportedReason">An explicit importer capability requiring the original-byte viewer.</param>
    /// <param name="Prepared">Owned prepared appearance retaining deferred encoding for the web capture backend.</param>
    private sealed record CaptureSource(
        LegacyModelDocument? Document, byte[]? Glb, bool IsLevel, string Detail, string? Error = null,
        ModelDocument? SharedScene = null, string? NativeUnsupportedReason = null,
        ModelPreviewPreparation? Prepared = null);

    private static CaptureSource Failure(string error, bool isLevel = false) => new(null, null, isLevel, "", error);

    /// <summary>Prepares a selected source while retaining the established format, assembly and animation routes.</summary>
    /// <param name="input">The original source path, read without modifying its contents.</param>
    /// <param name="layers">Validated level or exact OMT shape selection.</param>
    /// <param name="animation">Validated source-animation choices.</param>
    /// <param name="prepareNativeGlb">Whether to prepare native GLB import and the native Levels composition for fresh captures.</param>
    /// <param name="viewState">Copied native state; layered level captures reconstruct the same complete composition as the GUI.</param>
    /// <param name="cancellationToken">Cancels source reads and prepared scene construction.</param>
    /// <returns>Owned capture content, or the existing command error representation.</returns>
    /// <exception cref="OperationCanceledException">Preparation is canceled.</exception>
    private static CaptureSource BuildSource(string input, CaptureLayers layers, CaptureAnimation animation,
        bool prepareNativeGlb, SceneCaptureState? viewState, CancellationToken cancellationToken)
    {
        var extension = Path.GetExtension(input);
        if (layers.ShapeId is not null &&
            !extension.Equals(".omt", StringComparison.OrdinalIgnoreCase))
        {
            return Failure(Strings.GetString("Cli.Capture.ShapeIdCanOnlyBeUsedWith"));
        }
        if (layers.ShapeOrdinal is not null &&
            !extension.Equals(".omt", StringComparison.OrdinalIgnoreCase))
        {
            return Failure(Strings.GetString("Cli.Capture.ShapeOrdinalCanOnlyBeUsedWith"));
        }

        if (extension.Equals(".glb", StringComparison.OrdinalIgnoreCase))
        {
            if (animation.AnimateOwn || animation.AnimationPath is not null)
            {
                return Failure(Strings.GetString("Cli.Capture.AnimateAndAnimationSelectSourceAnimationsAnd"));
            }

            var glb = GlbSourceRead.Read(input, prepareNativeGlb, null, cancellationToken);
            if (ValidateGlbHeader(glb) is { } error)
            {
                return Failure($"{Path.GetFileName(input)}: {error}");
            }

            var prepared = prepareNativeGlb ? ModelPreviewPreparation.FromGlb(glb, Path.GetFileName(input), input, cancellationToken) : null;
            return new CaptureSource(null, glb, false, string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.Bytes"), Path.GetFileName(input), glb.Length),
                SharedScene: prepared?.SharedScene, NativeUnsupportedReason: prepared?.NativeUnsupportedReason);
        }

        if (extension.Equals(".grn", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".gr2", StringComparison.OrdinalIgnoreCase))
        {
            var prepared = GrannyModelLoader.LoadPrepared(input, animateOwnAnimation: animation.AnimateOwn,
                animationPath: animation.AnimationPath, cancellationToken: cancellationToken);
            if (prepared is null) return Failure(Strings.GetString("Cli.Capture.TheGrannyFileContainsNoDrawableModel"));
            return prepared.Triangles == 0
                ? Failure(Strings.GetString("Cli.Capture.TheModelHasNoDrawableGeometry"))
                : new CaptureSource(prepared.Document, null, false,
                    string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.Triangles"), Path.GetFileName(input), prepared.Triangles),
                    SharedScene: prepared.SharedScene, Prepared: prepared);
        }

        if (animation.AnimateOwn || animation.AnimationPath is not null)
        {
            return Failure(Strings.GetString("Cli.Capture.AnimateAndAnimationCanOnlyBeUsed"));
        }

        if (extension.Equals(".ase", StringComparison.OrdinalIgnoreCase))
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(input)) ?? ".";
            var prepared = ModelPreviewBuilder.Prepare(
                new ModelPreviewRequest(ModelSource.Ase, input, Path.GetFileName(input)),
                textures: GameTextureLibrary.ForFile(input, cancellationToken: cancellationToken), companions: new AseCompanionIndex(directory),
                cancellationToken: cancellationToken);
            return prepared.Triangles == 0
                ? Failure(Strings.GetString("Cli.Capture.TheModelHasNoDrawableGeometry"))
                : new CaptureSource(null, null, false, string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.Triangles"), Path.GetFileName(input), prepared.Triangles),
                    SharedScene: prepared.SharedScene, Prepared: prepared);
        }

        if (!extension.Equals(".omt", StringComparison.OrdinalIgnoreCase))
        {
            return Failure(Strings.GetString("Cli.Capture.UnsupportedInputExpectedOmtASEGrnGr2"));
        }

        if (layers.ShapeId is not null || layers.ShapeOrdinal is not null)
        {
            if (!OmtFile.IsOmt(input))
            {
                return Failure(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.IsNotAnOMTContainer"), Path.GetFileName(input)));
            }

            using var source = OmSceneSource.Open(input, cancellationToken: cancellationToken);
            ArchiveEntry? shape = null;
            if (layers.ShapeOrdinal is { } ordinal)
            {
                if ((uint)ordinal < (uint)source.Entries.Count) shape = source.Entries[ordinal];
                if (shape is null || shape.Directory != OmtFile.ShapeType)
                {
                    return Failure(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.HasNoDShChunkAtDirectoryOrdinal"), Path.GetFileName(input), ordinal));
                }
            }
            else
            {
                shape = source.Entries.FirstOrDefault(entry =>
                    entry.Directory == OmtFile.ShapeType && entry.Id == layers.ShapeId);
                if (shape is null)
                {
                    return Failure(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.HasNoDShChunkWithId"), Path.GetFileName(input), layers.ShapeId));
                }
            }

            var identity = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{Path.GetFullPath(input)}/omt-shape:{source.GetOrdinal(shape)}");
            var scene = OmtModelAppearanceBuilder.BuildShape(source, shape, shape.Name, layers.IncludeCollision,
                identity, cancellationToken);
            var prepared = ModelPreviewPreparation.FromScene(scene, 1, cancellationToken);

            return prepared.Triangles == 0
                ? Failure(Strings.GetString("Cli.Capture.TheModelHasNoDrawableGeometry"))
                : new CaptureSource(null, null, false, string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.Triangles"), Path.GetFileName(input), prepared.Triangles),
                    SharedScene: prepared.SharedScene, Prepared: prepared);
        }

        LevelScenario? scenario = null;
        if (layers.Scenario is { } requestedScenario)
        {
            scenario = LevelAssembler.FindScenario(input, requestedScenario, cancellationToken);
            if (scenario is null)
            {
                var available = LevelAssembler.Scenarios(input, cancellationToken);
                var suffix = available.Count == 0
                    ? Strings.GetString("Cli.Capture.ThisContainerHasNoEntityScenarios")
                    : string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.Available"), string.Join(", ", available.Select(static item => item.EntityStem)));
                return Failure(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.UnknownScenarioFor"), requestedScenario, Path.GetFileName(input), suffix), true);
            }
        }

        var levelOptions = layers.ToLevelAssemblyOptions();
        var level = LevelPreviewBuilder.PrepareCapture(input, scenario, levelOptions, prepareNativeGlb, viewState,
            cancellationToken);
        var levelPreparation = level.Preparation;
        var levelTriangles = levelPreparation.Document is { } legacyLevel
            ? TriangleCount(legacyLevel) : levelPreparation.Triangles;
        if (levelTriangles == 0) return Failure(Strings.GetString("Cli.Capture.TheContainerHasNoDrawableGeometry"), true);
        var sky = level.SkyContainer is { } skyName ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.Sky"), skyName) : "";
        return new CaptureSource(levelPreparation.Document, null, true,
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Capture.TrianglesSpriteSEntityMeshEs"), Path.GetFileName(input), (level.Scenario is { } selected ? $" [{selected.EntityStem}]" : ""), levelTriangles, level.SpriteCount, level.MeshCount, sky),
            SharedScene: levelPreparation.SharedScene, Prepared: levelPreparation);
    }

    private static int TriangleCount(LegacyModelDocument document) =>
        document.Meshes.Sum(static mesh => mesh.Primitives.Sum(static primitive => primitive.TriangleCount));
#endif

    /// <summary>Checks the fixed GLB header without parsing or rewriting the caller's payload.</summary>
    internal static string? ValidateGlbHeader(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(data) != 0x46546C67)
        {
            return Strings.GetString("Cli.Capture.NotAGlTFBinaryFile");
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(data[4..]) != 2)
        {
            return Strings.GetString("Cli.Capture.OnlyGlTFBinaryVersionIsSupported");
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(data[8..]) != data.Length)
        {
            return Strings.GetString("Cli.Capture.TheDeclaredGLBLengthDoesNotMatch");
        }

        return null;
    }
}
