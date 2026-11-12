// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using System.Globalization;
using AweMultitool.Core.Localization;

namespace AweMultitool.CLI;

/// <summary>Exports supported installed actors through the same native portrait producer as the gallery.</summary>
public static class GenerateActorThumbnailsCommand
{
    /// <summary>Registers install discovery, bounded sizing, selection and explicit replacement.</summary>
    public static Command Create()
    {
        var strings = AppStrings.Create();
        var install = new Argument<string>("game-install") { Description = strings.GetString("Cli.ActorThumbnails.Install") };
        var output = new Option<string>("--output", "-o") { Required = true, Description = strings.GetString("Cli.ActorThumbnails.Output") };
        var size = new Option<int>("--size") { DefaultValueFactory = _ => 512, Description = strings.GetString("Cli.ActorThumbnails.Size") };
        var filter = new Option<string?>("--filter") { Description = strings.GetString("Cli.ActorThumbnails.Filter") };
        var limit = new Option<int>("--limit") { DefaultValueFactory = _ => int.MaxValue, Description = strings.GetString("Cli.ActorThumbnails.Limit") };
        var force = new Option<bool>("--force") { Description = strings.GetString("Cli.ActorThumbnails.Force") };
        var command = new Command("generate-actor-thumbnails", strings.GetString("Cli.ActorThumbnails.Description"));
        command.Arguments.Add(install);
        foreach (var option in new Option[] { output, size, filter, limit, force }) command.Options.Add(option);
        size.Validators.Add(result =>
        {
            if (result.Tokens.Count == 1 && int.TryParse(result.Tokens[0].Value, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var value) && value is < 1 or > 2048)
                result.AddError("--size must be between 1 and 2048 pixels.");
        });
        limit.Validators.Add(result =>
        {
            if (result.Tokens.Count == 1 && int.TryParse(result.Tokens[0].Value, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out var value) && value < 1)
                result.AddError("--limit must be positive.");
        });
        command.SetAction(async (parse, token) =>
        {
            try
            {
#if WINDOWS_GUI
                return await ActorThumbnailNativeBatch.RunAsync(parse.GetValue(install)!, parse.GetValue(output)!,
                    parse.GetValue(size), parse.GetValue(filter), parse.GetValue(limit), parse.GetValue(force), token)
                    .ConfigureAwait(false);
#else
                await Console.Error.WriteLineAsync(strings.GetString("Cli.ActorThumbnails.WindowsRequired"));
                return 2;
#endif
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return 130; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
                NotSupportedException or InvalidDataException)
            {
                await Console.Error.WriteLineAsync(error.Message);
                return 1;
            }
        });
        return command;
    }
}
