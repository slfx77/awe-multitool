using Slfx77.Multitool.Core.Presentation.DataTabs;

namespace AweMultitool.Core.Presentation.Data;

/// <summary>Supplies the Data tabs for folder sources. Archives use their archive Data workspace.</summary>
internal static class AweDataTabPolicy
{
    private static readonly IReadOnlyList<string> FolderTabs =
        Array.AsReadOnly<string>([DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Reports]);
    private static readonly IReadOnlyList<string> DialogueTabs =
        Array.AsReadOnly<string>([DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Dialogue, DataTabKeys.Reports]);
    private static readonly IReadOnlyList<string> ActorTabs =
        Array.AsReadOnly<string>([DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Actors, DataTabKeys.Reports]);
    private static readonly IReadOnlyList<string> DialogueAndActorTabs =
        Array.AsReadOnly<string>([DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Dialogue, DataTabKeys.Actors, DataTabKeys.Reports]);

    internal static IReadOnlyList<string> VisibleFor(bool archive, bool hasDialogue = false, bool hasActors = false) =>
        (archive, hasDialogue, hasActors) switch
        {
            (true, _, _) => [],
            (false, true, true) => DialogueAndActorTabs,
            (false, true, false) => DialogueTabs,
            (false, false, true) => ActorTabs,
            _ => FolderTabs
        };
}
