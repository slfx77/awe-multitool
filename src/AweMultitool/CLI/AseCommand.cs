using System.Globalization;
using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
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
    private static readonly IStringCatalog Strings = AppStrings.Create();

    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = Strings.GetString("Cli.Ase.Input.Description")
        };
        var outputOption = new Option<string>("-o", "--output")
        {
            Description = Strings.GetString("Cli.Ase.Output.Description"),
            DefaultValueFactory = _ => "TestOutput"
        };
        var noTexturesOption = new Option<bool>("--no-textures")
        {
            Description = Strings.GetString("Cli.Ase.NoTextures.Description")
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = Strings.GetString("Cli.Ase.Verbose.Description")
        };
        var groupsOption = new Option<bool>("-g", "--groups")
        {
            Description = Strings.GetString("Cli.Ase.Groups.Description")
        };

        var command = new Command("ase", Strings.GetString("Cli.Ase.Description"));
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
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Ase.ErrorNotFound"), Markup.Escape(input)));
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
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Ase.Error"), Markup.Escape(ex.Message)));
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
                $"[grey]{Markup.Escape(owner ?? Strings.GetString("Cli.Ase.Unclaimed"))}" +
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
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Ase.CharacterSOverFileSHaveMore"), characters.Count, grouped, characters.Count(c => c.AnimationPaths.Count > 0)));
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
            AnsiConsole.MarkupLine(string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Ase.ErrorNotFound"), Markup.Escape(input)));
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
                    var frames = document.Animation is { } a ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Ase.FrameS"), a.FrameTimes.Count) : "";
                    var from = donor is null ? "" : string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Ase.SurfaceFrom"), donor.Name);
                    AnsiConsole.MarkupLine(
                        string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Ase.ObjectSTextureSTriangles"), Markup.Escape(scene.Name), scene.Objects.Count, document.Textures.Count, triangles, frames, Markup.Escape(from)));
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
            string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Ase.ExportedMeshEsAnimatedTexturedFromA"), exported, animated, borrowed, totalTriangles, (failed > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Ase.Failed"), failed) : ""), stopwatch.Elapsed.TotalSeconds));

        if (textures is { Missing.Count: > 0 })
        {
            // These are the artist's working textures; they were never included in the build.
            AnsiConsole.MarkupLine(
                string.Format(CultureInfo.CurrentCulture, Strings.GetString("Cli.Ase.TextureSReferencedButNotShipped"), textures.Missing.Count, Markup.Escape(string.Join(", ", textures.Missing.Order(StringComparer.OrdinalIgnoreCase).Take(12))), (textures.Missing.Count > 12 ? ", …" : "")));
        }

        return failed > 0 ? 1 : 0;
    }
}
