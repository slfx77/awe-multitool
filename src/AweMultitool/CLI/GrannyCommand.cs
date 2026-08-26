using System.CommandLine;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Spectre.Console;

namespace AweMultitool.CLI;

/// <summary>Reads the Granny 1 models and exports them as skinned glTF.</summary>
public static class GrannyCommand
{
    public static Command Create()
    {
        var inputArgument = new Argument<string>("input")
        {
            Description = "A .grn model or a directory of them",
        };
        var outputOption = new Option<string?>("-o", "--output")
        {
            Description = "Write each model as a skinned .glb into this directory",
        };
        var verboseOption = new Option<bool>("-v", "--verbose")
        {
            Description = "List every model rather than a census",
        };

        var command = new Command("granny", "Read Granny 1 models and export them as skinned glTF");
        command.Arguments.Add(inputArgument);
        command.Options.Add(outputOption);
        command.Options.Add(verboseOption);

        command.SetAction((parseResult, cancellationToken) => Task.FromResult(Execute(
            parseResult.GetValue(inputArgument)!,
            parseResult.GetValue(outputOption),
            parseResult.GetValue(verboseOption),
            cancellationToken)));

        return command;
    }

    internal static int Execute(string input, string? output, bool verbose, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Directory.Exists(input) && !File.Exists(input))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Not found: {Markup.Escape(input)}");
            return 1;
        }

        var files = Inputs(input);
        var models = 0;
        var meshes = 0;
        var exported = 0;
        var triangles = 0;
        var failed = 0;

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // One malformed model must not abort a whole-folder run, so every failure — a bad parse,
            // a build that throws, or an export the glTF layer rejects — is reported and skipped.
            try
            {
                var grn = GrannyFile.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
                var document = GrnModelBuilder.Build(grn, Path.GetFileNameWithoutExtension(file));
                if (document is null)
                {
                    continue;   // an animation-only file carries no mesh
                }

                models++;
                meshes += document.Meshes.Count;
                triangles += document.TriangleCount;

                if (verbose)
                {
                    AnsiConsole.MarkupLine(
                        $"[green]{Markup.Escape(document.Name)}[/] [grey]{document.Skins[0].JointNodeIndices.Length} bone(s), " +
                        $"{document.TriangleCount} triangle(s)[/]");
                }

                if (output is not null && GltfModelExporter.Save(document, output, document.Name).OutputPath is not null)
                {
                    exported++;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException)
            {
                AnsiConsole.MarkupLine(
                    $"[red]Error:[/] {Markup.Escape(Path.GetFileName(file))}: {Markup.Escape(ex.Message)}");
                failed++;
            }
        }

        AnsiConsole.MarkupLine(
            $"[green]{models}[/] model(s), [green]{meshes}[/] mesh(es), [green]{triangles}[/] triangle(s)" +
            (output is not null ? $", [green]{exported}[/] exported" : ""));
        return failed > 0 ? 1 : 0;
    }

    private static string[] Inputs(string input)
    {
        if (!Directory.Exists(input))
        {
            return [input];
        }

        var files = Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories)
            .Where(file => string.Equals(Path.GetExtension(file), ".grn", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        return files;
    }
}
