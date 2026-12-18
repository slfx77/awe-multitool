using AweMultitool.Core.Install;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool;

/// <summary>Copies independent setup outcomes into texts for the page without reading or modifying game files.</summary>
internal static class GameSetupPresentation
{
    /// <summary>Counts actual changed files, keeping dry-run intentions separate from completed writes and removals.</summary>
    /// <param name="result">The portable outcome, including earlier steps after cancellation or failure.</param>
    /// <returns>The number of actual file mutations recorded by this run.</returns>
    internal static int ChangedFiles(GameSetupResult result) => result.Request.DryRun ? 0 :
        result.Steps.Count(step => step.Result?.Action is InstallAction.Applied or InstallAction.Removed);

    /// <summary>Creates live-localized terminal accounting without implying that earlier changes were rolled back.</summary>
    /// <param name="result">The complete portable result captured before shared cancellation confirmation.</param>
    /// <returns>The retained application-resource expression.</returns>
    internal static DocumentText Status(GameSetupResult result)
    {
        if (result.Error is { } error)
            return DocumentText.Resource("GameSetup.Failed", result.Steps.Count, ChangedFiles(result), error.Message);
        if (result.IsCanceled)
            return DocumentText.Resource("GameSetup.Canceled", result.Steps.Count, ChangedFiles(result));
        return result.Request.DryRun
            ? DocumentText.Resource("GameSetup.PreviewComplete", result.Steps.Count)
            : DocumentText.Resource("GameSetup.Complete", result.Steps.Count, ChangedFiles(result));
    }

    /// <summary>Describes the captured mode without counting a preview as a writing operation.</summary>
    /// <param name="request">The immutable operation admitted by the user.</param>
    /// <returns>The appropriate running-status resource expression.</returns>
    internal static DocumentText Running(GameSetupRequest request)
    {
        if (request.DryRun) return DocumentText.Resource("GameSetup.PreviewRunning");
        return DocumentText.Resource(request.Restore ? "GameSetup.Restoring" : "GameSetup.Applying");
    }

    /// <summary>The heading over the outcomes: planned changes before a run and for a preview, results after a run.</summary>
    /// <param name="request">The operation shown, or null before the first one.</param>
    /// <returns>The heading's resource key.</returns>
    internal static string Title(GameSetupRequest? request) =>
        request is { DryRun: false } ? "GameSetup.Result" : "GameSetup.PreviewResult";

    /// <summary>Lists each file's outcome and detail in order, and a failure as the last row.</summary>
    /// <param name="result">The complete or observed partial outcomes.</param>
    /// <param name="catalog">The display language's texts.</param>
    /// <returns>One row per file: its name, what happened or would happen, and the detail.</returns>
    internal static IReadOnlyList<IReadOnlyList<string>> Rows(GameSetupResult result, IStringCatalog catalog)
    {
        List<IReadOnlyList<string>> rows =
        [
            .. result.Steps.Select(step => (IReadOnlyList<string>)
                [step.FileName, Outcome(step, result.Request.DryRun).Resolve(catalog), step.Result?.Detail ?? string.Empty])
        ];
        if (result.Error is { } error) rows.Add([catalog.GetString("GameSetup.Error"), string.Empty, error.Message]);
        return rows;
    }

    /// <summary>Localizes the file action while retaining missing dependencies and dry-run tense explicitly.</summary>
    /// <param name="step">One portable file outcome or optional-component notice.</param>
    /// <param name="dryRun">Whether an applied result describes intention only.</param>
    /// <returns>A resource expression for this exact outcome.</returns>
    private static DocumentText Outcome(GameSetupStep step, bool dryRun)
    {
        if (step.Kind == GameSetupStepKind.MissingWrapper) return DocumentText.Resource("GameSetup.MissingWrapper");
        if (step.Kind == GameSetupStepKind.MissingHook) return DocumentText.Resource("GameSetup.MissingHook");
        return step.Result?.Action switch
        {
            InstallAction.Applied => DocumentText.Resource((dryRun ? "GameSetup.Would." : "GameSetup.Did.") + step.Action),
            InstallAction.Removed => DocumentText.Resource(dryRun ? "GameSetup.Would.Remove" : "GameSetup.Did.Remove"),
            InstallAction.AlreadyApplied => DocumentText.Resource("GameSetup.AlreadyApplied"),
            _ => DocumentText.Resource("GameSetup.Skipped")
        };
    }
}
