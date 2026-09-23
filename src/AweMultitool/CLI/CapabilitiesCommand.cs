// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using AweMultitool.Core.Localization;
using AweMultitool.Core.Operations;

namespace AweMultitool.CLI;

/// <summary>Reports implemented portable operation contracts without preparing sources or probing external tools.</summary>
public static class CapabilitiesCommand
{
    /// <summary>Registers a JSON-only command whose machine fields remain independent of the help language.</summary>
    /// <returns>The native-console command backed by the same executable handlers used for processing.</returns>
    public static Command Create()
    {
        var command = new Command("capabilities", AppStrings.Create().GetString("Cli.Capabilities.Description"));
        command.SetAction((_, token) => ExecuteAsync(Console.OpenStandardOutput(), Console.Error, token));
        return command;
    }

    /// <summary>Writes registered operations without owning either caller-provided output channel.</summary>
    /// <param name="output">Receives UTF-8 JSON with no banner or localization-dependent fields.</param>
    /// <param name="error">Receives a report-output failure message.</param>
    /// <param name="cancellationToken">Cancels report traversal and output writes.</param>
    /// <returns>Zero for a complete report, one for an output failure, or 130 for requested cancellation.</returns>
    /// <remarks>Canceled or failed output may contain an incomplete report; neither outcome reports success.</remarks>
    internal static async Task<int> ExecuteAsync(Stream output, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        try
        {
            await AweOperations.WriteCapabilitiesAsync(output, cancellationToken).ConfigureAwait(false);
            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 130;
        }
        catch (IOException failure)
        {
            await error.WriteLineAsync(failure.Message).ConfigureAwait(false);
            return 1;
        }
    }
}
