using System.CommandLine;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>
/// Renders a level or mesh to a PNG headlessly, through the same three.js viewer the GUI uses.
/// </summary>
/// <remarks>
/// The camera options match what pressing <c>P</c> in the GUI viewer copies to the clipboard, so a
/// spot found interactively replays from a script. Without them the capture uses the viewer's
/// automatic framing.
/// </remarks>
public static class CaptureCommand
{
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "A level container (.omt) or mesh (.ASE) inside an installed game",
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = "The PNG to write",
            DefaultValueFactory = _ => "capture.png",
        };
        var cameraX = new Option<double?>("--camera-x") { Description = "Camera position, world units" };
        var cameraY = new Option<double?>("--camera-y");
        var cameraZ = new Option<double?>("--camera-z");
        var yawOption = new Option<double>("--yaw") { Description = "Look yaw in degrees" };
        var pitchOption = new Option<double>("--pitch") { Description = "Look pitch in degrees, positive up" };
        var fovOption = new Option<double>("--fov")
        {
            Description = "Vertical field of view in degrees",
            DefaultValueFactory = _ => 50,
        };
        var widthOption = new Option<int>("--width") { DefaultValueFactory = _ => 1280 };
        var heightOption = new Option<int>("--height") { DefaultValueFactory = _ => 800 };
        var collisionOption = new Option<bool>("--collision")
        {
            Description = "Include invisible collision volumes",
        };
        var noEntitiesOption = new Option<bool>("--no-entities")
        {
            Description = "Skip the sprites and entity meshes the level's .gam file places",
        };
        var storyOption = new Option<int?>("--story")
        {
            Description = "Show the level at this story progress (the scene task's counter, " +
                          "1-550); omit to place every gated variant at once",
        };

        var command = new Command("capture", "Render a level or mesh to a PNG without the GUI");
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
        command.Options.Add(storyOption);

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
                    parseResult.GetValue(storyOption))));
        });

        return command;
    }

    /// <summary>Which layers of a level the capture includes.</summary>
    private readonly record struct CaptureLayers(bool IncludeCollision, bool NoEntities, int? StoryProgress);

    private static int Execute(
        string input, string output,
        double? cameraX, double? cameraY, double? cameraZ,
        double yaw, double pitch, double fov,
        int width, int height, CaptureLayers layers)
    {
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
        AnsiConsole.MarkupLine("[red]Error:[/] capture renders through WebView2 and needs the Windows build.");
        return 2;
#else
        if (!File.Exists(input))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Not found: {Markup.Escape(input)}");
            return 1;
        }

        var (glb, isLevel, detail) = BuildGlb(input, layers);
        if (glb is null)
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(detail)}");
            return 1;
        }

        AnsiConsole.MarkupLine($"[grey]{Markup.Escape(detail)}[/]");

        var pose = cameraX is { } x && cameraY is { } y && cameraZ is { } z
            ? new CapturePose(x, y, z, yaw, pitch, fov)
            : null;
        return HeadlessCapture.Run(glb, isLevel, pose, width, height, output);
#endif
    }

#if WINDOWS_GUI
    private static (byte[]? Glb, bool IsLevel, string Detail) BuildGlb(
        string input, CaptureLayers layers)
    {
        if (Path.GetExtension(input).Equals(".ase", StringComparison.OrdinalIgnoreCase))
        {
            var scene = AseParser.ParseFile(input);
            var directory = Path.GetDirectoryName(Path.GetFullPath(input)) ?? ".";
            var donor = new AseCompanionIndex(directory).FindDonor(scene, input);
            var textures = GameTextureLibrary.ForFile(input);
            var document = AseSceneBuilder.Build(scene, textures, donor);
            var (glb, triangles) = GltfModelExporter.BuildGlbBytes(document);
            return glb is null
                ? (null, false, "The mesh has no drawable geometry.")
                : (glb, false, $"{Path.GetFileName(input)}: {triangles:N0} triangles");
        }

        var assembly = LevelAssembler.Build(input, new LevelAssemblyOptions
        {
            IncludeCollision = layers.IncludeCollision,
            IncludeSprites = !layers.NoEntities,
            IncludeEntityMeshes = !layers.NoEntities,
            StoryProgress = layers.StoryProgress,
        });
        var (levelGlb, levelTriangles) = GltfModelExporter.BuildGlbBytes(assembly.Document);
        if (levelGlb is null)
        {
            return (null, true, "The container has no drawable geometry.");
        }

        var sky = assembly.SkyContainer is { } skyName ? $", sky {skyName}" : "";
        return (levelGlb, true,
            $"{Path.GetFileName(input)}: {levelTriangles:N0} triangles, " +
            $"{assembly.SpriteCount} sprite(s), {assembly.MeshCount} entity mesh(es){sky}");
    }
#endif
}
