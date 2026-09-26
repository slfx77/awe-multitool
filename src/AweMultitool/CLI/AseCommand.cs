using System.CommandLine;
using System.Diagnostics;
using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Formats.Mesh.Ase;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Operations;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Exports the game's 3ds Max ASCII character and prop meshes to glTF binary.</summary>
public static class AseCommand
{
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "An .ASE file, or a directory of them"
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = "Output directory for .glb files",
            DefaultValueFactory = _ => "TestOutput"
        };
        var noTexturesOption = new Option<bool>("--no-textures")
        {
            Description = "Skip texture lookup, exporting untextured geometry"
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "Report every exported model"
        };
        var groupsOption = new Option<bool>("-g", "--groups")
        {
            Description = "List the characters the meshes group into, and exit without exporting"
        };

        var command = new Command("ase", "Export 3ds Max ASCII meshes (.ASE) to glTF (.glb)");
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(noTexturesOption);
        command.Options.Add(verboseOption);
        command.Options.Add(groupsOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(
            parseResult.GetValue(groupsOption)
                ? ListGroups(parseResult.GetValue(inputArgument)!)
                : Execute(
                    parseResult.GetValue(inputArgument)!,
                    parseResult.GetValue(outputOption)!,
                    !parseResult.GetValue(noTexturesOption),
                    parseResult.GetValue(verboseOption),
                    cancellationToken)));

        return command;
    }

    /// <summary>Prints the characters the directory groups into, and what the engine calls them.</summary>
    internal static int ListGroups(string input)
    {
        var directory = Directory.Exists(input) ? input : Path.GetDirectoryName(Path.GetFullPath(input));
        if (directory is null || !Directory.Exists(directory))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Not found: {Markup.Escape(input)}");
            return 1;
        }

        var table = AseClassTable.Default;
        IReadOnlyList<AseCompanionIndex.AseCharacter> characters;
        try
        {
            characters = new AseCompanionIndex(directory, table).GroupCharacters();
        }
        catch (InvalidDataException ex)
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(ex.Message)}");
            return 1;
        }

        foreach (var character in characters)
        {
            // Through the group, not the base file: a group's base can be a mesh the table never
            // named, and reading the class off it would report the whole character as unclaimed.
            var owner = character.ClassName;
            var texture = character.AnimationPaths
                .Prepend(character.BasePath)
                .Select(table.TextureFor)
                .FirstOrDefault(static t => t is not null);
            AnsiConsole.MarkupLine(
                $"[green]{Markup.Escape(character.Name)}[/] " +
                $"[grey]{Markup.Escape(owner ?? "unclaimed")}" +
                (texture is null ? "" : $" · {Markup.Escape(texture)}") + "[/]");

            foreach (var file in character.AnimationPaths.Prepend(character.BasePath))
            {
                var mark = file == character.BasePath ? "*" : " ";
                AnsiConsole.MarkupLine(
                    $"    {mark} {Markup.Escape(Path.GetFileNameWithoutExtension(file))}");
            }
        }

        var grouped = characters.Sum(c => c.AnimationPaths.Count + 1);
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine(
            $"[bold]{characters.Count} character(s)[/] over {grouped} file(s); " +
            $"{characters.Count(c => c.AnimationPaths.Count > 0)} have more than one animation.");
        return 0;
    }

    internal static int Execute(
        string input, string output, bool withTextures, bool verbose,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string[] files;
        if (Directory.Exists(input))
        {
            files = AseFileDiscovery.FindFiles(input, SearchOption.AllDirectories);
        }
        else if (File.Exists(input))
        {
            files = [input];
        }
        else
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Not found: {Markup.Escape(input)}");
            return 1;
        }

        var stopwatch = Stopwatch.StartNew();
        var exported = 0;
        var failed = 0;
        var animated = 0;
        var totalTriangles = 0;
        var textures = withTextures && files.Length > 0
            ? GameTextureLibrary.ForFile(files[0], cancellationToken: cancellationToken) : null;

        // Animation files carry no surface of their own; they borrow one from the character's base
        // mesh, which lives beside them.
        var companions = new Dictionary<string, AseCompanionIndex>(StringComparer.Ordinal);
        var borrowed = 0;

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(file))!;
                if (!companions.TryGetValue(directory, out var companionIndex))
                {
                    companionIndex = new AseCompanionIndex(directory);
                    companions.Add(directory, companionIndex);
                }

                var sourcePath = companionIndex.ResolveSourcePath(file);
                var scene = AseParser.ParseFile(sourcePath);
                var donor = companionIndex.FindDonor(scene, sourcePath);
                var document = AseSceneBuilder.Build(scene, textures, donor, cancellationToken);
                if (donor is not null)
                {
                    borrowed++;
                }

                // A few meshes are only ever drawn additively, because the class that owns them
                // sets that up at construction — the tractor beam, the hydrant's spray, the light
                // cone. Their art is painted on black, so exporting them as ordinary opaque
                // surfaces produces a solid black cone.
                var owner = AseClassTable.Default.ClassFor(file);
                if (AdditiveEffects.StrengthFor(owner) is { } alpha)
                {
                    AdditiveEffects.Apply(document.Materials, alpha);
                }

                var (path, triangles) = AweOperations.ExportModelAsync(
                    new ModelExportRequest(document, output, scene.Name), cancellationToken).GetAwaiter().GetResult();

                if (path is null)
                {
                    continue;
                }

                exported++;
                totalTriangles += triangles;
                if (document.Animation is not null)
                {
                    animated++;
                }

                if (verbose)
                {
                    var frames = document.Animation is { } a ? $", {a.FrameTimes.Count} frame(s)" : "";
                    var from = donor is null ? "" : $", surface from {donor.Name}";
                    AnsiConsole.MarkupLine(
                        $"[green]{Markup.Escape(scene.Name)}[/] {scene.Objects.Count} object(s), " +
                        $"{document.Textures.Count} texture(s), {triangles:N0} triangles{frames}" +
                        Markup.Escape(from));
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException)
            {
                failed++;
                AnsiConsole.MarkupLine(
                    $"[red]{Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}[/]");
            }
        }

        stopwatch.Stop();
        AnsiConsole.MarkupLine(
            $"Exported [green]{exported}[/] mesh(es), {animated} animated, " +
            $"{borrowed} textured from a sibling, {totalTriangles:N0} triangles" +
            (failed > 0 ? $", [red]{failed} failed[/]" : "") +
            $" in {stopwatch.Elapsed.TotalSeconds:F2}s");

        if (textures is { Missing.Count: > 0 })
        {
            // These are the artist's working textures; they were never included in the build.
            AnsiConsole.MarkupLine(
                $"[yellow]{textures.Missing.Count} texture(s) referenced but not shipped:[/] " +
                Markup.Escape(string.Join(", ", textures.Missing.Order(StringComparer.OrdinalIgnoreCase).Take(12))) +
                (textures.Missing.Count > 12 ? ", …" : ""));
        }

        return failed > 0 ? 1 : 0;
    }
}
