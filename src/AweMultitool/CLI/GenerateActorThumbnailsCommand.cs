// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using System.Globalization;
using AweMultitool.Core.Formats.Mesh.Sources;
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
        command.SetAction((parse, token) => ExecuteAsync(async cancellationToken =>
        {
#if WINDOWS_GUI
            return await ActorThumbnailNativeBatch.RunAsync(parse.GetValue(install)!, parse.GetValue(output)!,
                parse.GetValue(size), parse.GetValue(filter), parse.GetValue(limit), parse.GetValue(force), cancellationToken)
                .ConfigureAwait(false);
#else
            await Console.Error.WriteLineAsync(strings.GetString("Cli.ActorThumbnails.WindowsRequired"));
            return 2;
#endif
        }, Console.Error, token));
        return command;
    }

    /// <summary>Runs one batch and retries unfinished input cleanup before returning an ordinary exit code.</summary>
    /// <param name="run">The selected platform's batch, invoked once without repeating completed outputs.</param>
    /// <param name="error">Receives the original failure, including its execution and cleanup causes.</param>
    /// <param name="cancellationToken">Cancels the batch; required cleanup still runs after cancellation.</param>
    /// <returns>The batch result, 130 for requested cancellation, or 1 for a reported failure with no retained owner.</returns>
    /// <exception cref="ModelSourceRetirementException">Cleanup still failed; the exact owner and both failures remain available to the caller.</exception>
    internal static async Task<int> ExecuteAsync(Func<CancellationToken, Task<int>> run, TextWriter error,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(error);
        try
        {
            return await run(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 130;
        }
        catch (ModelSourceRetirementException failure)
        {
            try
            {
                await failure.RetainedInputOwner.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception retryFailure)
            {
                throw new ModelSourceRetirementException("Actor thumbnail input retirement remains incomplete.",
                    failure.RetainedInputOwner, retryFailure, failure);
            }
            await error.WriteLineAsync(failure.ToString()).ConfigureAwait(false);
            return 1;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or InvalidDataException)
        {
            await error.WriteLineAsync(failure.Message).ConfigureAwait(false);
            return 1;
        }
    }
}
