using AweMultitool.Core.Install;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;

namespace AweMultitool;

/// <summary>Copies independent setup outcomes into native structured facts without reading or modifying game files.</summary>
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

    /// <summary>Builds ordered file outcomes and optional-component notices over one independent run identity.</summary>
    /// <param name="identity">The pane's immutable marker for this explicit invocation.</param>
    /// <param name="result">The complete or observed partial outcomes.</param>
    /// <param name="running">Whether more outcomes may still arrive from the admitted operation.</param>
    /// <returns>Copied metadata with resource expressions that follow display-language changes.</returns>
    internal static StructuredDocument Create(object identity, GameSetupResult result, bool running = false)
    {
        var request = result.Request;
        List<DocumentProperty> facts =
        [
            Fact("GameSetup.GameFolder", DocumentText.Raw(request.GameDirectory)),
            Fact("GameSetup.Mode", DocumentText.Resource(request.Restore ? "GameSetup.Mode.Restore" : "GameSetup.Mode.Apply")),
            Fact("GameSetup.DryRun", YesNo(request.DryRun)),
            Fact("GameSetup.Force", YesNo(request.Force)),
            Fact("GameSetup.ChangedFiles", DocumentText.Resource("GameSetup.Count", ChangedFiles(result)))
        ];
        if (!request.Restore)
        {
            facts.Add(Fact("GameSetup.StepSelection", SelectedSteps(request)));
            if (request.WrapperSource is { } wrapper) facts.Add(Fact("GameSetup.Wrapper", DocumentText.Raw(wrapper)));
            if (request.HookSource is { } hook) facts.Add(Fact("GameSetup.Hook", DocumentText.Raw(hook)));
        }
        List<DocumentSection> sections = [];
        foreach (var step in result.Steps)
        {
            List<DocumentProperty> properties = [Fact("GameSetup.Outcome", Outcome(step, request.DryRun))];
            if (step.Result is { } outcome)
                properties.Add(Fact("GameSetup.Detail", DocumentText.Raw(outcome.Detail)));
            sections.Add(new DocumentSection(DocumentText.Raw(step.FileName), properties));
        }
        if (result.Error is { } error)
            sections.Add(new DocumentSection(DocumentText.Resource("GameSetup.Error"),
                [Fact("GameSetup.Detail", DocumentText.Raw(error.Message))]));
        return new StructuredDocument(new InspectionDomain(identity, 0, identity, typeof(GameSetupPresentation), identity, 0),
            DocumentText.Resource(request.DryRun ? "GameSetup.PreviewResult" : "GameSetup.Result"),
            caption: running ? Running(request) : Status(result), facts: facts, sections: sections,
            note: DocumentText.Resource(request.DryRun ? "GameSetup.NoWrites" : "GameSetup.RetainedOutcomes"));
    }

    /// <summary>Describes the portable step flags without exposing their default-all encoding to the native selector.</summary>
    /// <param name="request">The original portable request.</param>
    /// <returns>The localized step selection represented by the result.</returns>
    private static DocumentText SelectedSteps(GameSetupRequest request)
    {
        if (!request.CdCheck && !request.Launcher) return DocumentText.Resource("GameSetup.AllSteps");
        if (request.CdCheck && request.Launcher) return DocumentText.Resource("GameSetup.BothSteps");
        return DocumentText.Resource(request.CdCheck ? "GameSetup.CdCheck" : "GameSetup.Launcher");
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

    /// <summary>Creates an immutable localized boolean display value.</summary>
    /// <param name="value">The captured option value.</param><returns>The appropriate yes or no expression.</returns>
    private static DocumentText YesNo(bool value) => DocumentText.Resource(value ? "GameSetup.Yes" : "GameSetup.No");

    /// <summary>Creates one localized label paired with an invariant or resource-based value.</summary>
    /// <param name="key">The application label key.</param><param name="value">The copied display value.</param>
    /// <returns>The structured fact.</returns>
    private static DocumentProperty Fact(string key, DocumentText value) => new(DocumentText.Resource(key), value);
}
