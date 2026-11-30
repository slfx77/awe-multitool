using AweMultitool.Core.Localization;
using Slfx77.Multitool.Core.Localization;
using System.CommandLine;
using System.Text.Json;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Archives;
using AweMultitool.Core.Formats.Script;
using AweMultitool.Core.Operations;

namespace AweMultitool.CLI;

/// <summary>Inspects exact dialogue/audio identities and exports one explicitly selected matched source line.</summary>
public static class DialogueAudioCommand
{
    private static readonly IStringCatalog Strings = AppStrings.Create();

    /// <summary>Registers JSON inspection and explicit source-row export options.</summary>
    public static Command Create()
    {
        var input = new Argument<string>("input") { Description = Strings.GetString("Cli.DialogueAudio.Input.Description") };
        var row = new Option<int?>("--row") { Description = Strings.GetString("Cli.DialogueAudio.Row.Description") };
        var output = new Option<string?>("-o", "--output") { Description = Strings.GetString("Cli.DialogueAudio.Output.Description") };
        var command = new Command("dialogue-audio", Strings.GetString("Cli.DialogueAudio.Description"));
        command.Arguments.Add(input);
        command.Options.Add(row);
        command.Options.Add(output);
        command.SetAction((parse, cancellationToken) => Task.FromResult(Execute(
            parse.GetValue(input)!, parse.GetValue(row), parse.GetValue(output), Console.Out, Console.Error, cancellationToken)));
        return command;
    }

    /// <summary>Writes a complete identity report and returns distinct argument, operation and cancellation exits.</summary>
    internal static int Execute(string input, int? lineIndex, string? output, TextWriter standardOutput,
        TextWriter standardError, CancellationToken cancellationToken)
    {
        if (output is not null && lineIndex is null)
        {
            standardError.WriteLine(Strings.GetString("Cli.DialogueAudio.OutputRequiresAnExplicitRowFromThe"));
            return 2;
        }
        try
        {
            var report = DialogueAudioResolver.Load(input, cancellationToken);
            var rows = lineIndex is null ? report.Rows : report.Rows.Where(row => row.LineIndex == lineIndex).ToArray();
            if (lineIndex is not null && rows.Count == 0)
            {
                standardError.WriteLine(Strings.GetString("Cli.DialogueAudio.TheRequestedSourceLineDoesNotExist"));
                return 2;
            }
            string? exported = null;
            string? exportError = null;
            if (output is not null)
            {
                var selected = rows.Single();
                if (selected.Status != DialogueAudioStatus.Matched)
                    exportError = "Only a uniquely matched source row can be exported.";
                else
                {
                    try { exported = Export(selected.Candidates.Single(), output, cancellationToken); }
                    catch (IOException ex) { exportError = ex.Message; }
                }
            }
            var json = ToJson(report, rows);
            json["exportedPath"] = exported;
            json["exportError"] = exportError;
            standardOutput.WriteLine(json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return exportError is null ? 0 : 1;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return 130; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            standardError.WriteLine(ex.Message);
            return 1;
        }
    }

    /// <summary>Creates primitive JSON nodes without reflection, preserving trimmed CLI publishing.</summary>
    internal static JsonObject ToJson(DialogueAudioReport report, IReadOnlyList<DialogueAudioBinding> bindings)
    {
        var rows = new JsonArray();
        foreach (var row in bindings)
        {
            var candidates = new JsonArray();
            foreach (var candidate in row.Candidates)
                candidates.Add(new JsonObject
                {
                    ["path"] = candidate.Audio.RelativePath.Replace('\\', '/'),
                    ["sha256"] = candidate.Sha256,
                    ["bytes"] = candidate.Audio.Length,
                    ["origin"] = candidate.Audio.Origin.ToString()
                });
            rows.Add(new JsonObject
            {
                ["id"] = row.Id,
                ["lineIndex"] = row.LineIndex,
                ["scene"] = row.Scene,
                ["conversation"] = row.Conversation,
                ["thread"] = row.Thread,
                ["nest"] = row.Nest,
                ["speaker"] = row.Speaker,
                ["text"] = row.Text,
                ["expectedPath"] = row.ExpectedPath,
                ["status"] = row.Status.ToString(),
                ["reason"] = row.Reason,
                ["candidates"] = candidates
            });
        }
        return new JsonObject
        {
            ["schemaVersion"] = 1,
            ["profile"] = report.Profile,
            ["sourceRoot"] = report.SourceRoot,
            ["tablePath"] = report.TablePath,
            ["tableSha256"] = report.TableSha256,
            ["rows"] = rows
        };
    }

    /// <summary>Stages exact original WAVE bytes and atomically commits without overwriting an existing output.</summary>
    private static string Export(DialogueAudioCandidate candidate, string output, CancellationToken cancellationToken)
    {
        var relative = Path.ChangeExtension(candidate.Audio.RelativePath, ".wav");
        var destination = ArchiveExtractionPath.Resolve(output, relative);
        var result = AweOperations.PrepareDialogueAudioAsync(new(candidate, destination), cancellationToken)
            .GetAwaiter().GetResult();
        try { return result.FilePath; }
        finally { result.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
    }
}
