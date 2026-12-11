using Slfx77.Multitool.Core.Presentation.DataTabs;

namespace AweMultitool.Core.Presentation.Data;

/// <summary>Supplies the Data tabs for folder sources. Archives use their archive Data workspace.</summary>
internal static class AweDataTabPolicy
{
    private static readonly IReadOnlyList<string> FolderTabs =
        Array.AsReadOnly<string>([DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Reports]);
    private static readonly IReadOnlyList<string> DialogueTabs =
        Array.AsReadOnly<string>([DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Dialogue, DataTabKeys.Reports]);

    internal static IReadOnlyList<string> VisibleFor(bool archive, bool hasDialogue = false) =>
        archive ? [] : hasDialogue ? DialogueTabs : FolderTabs;
}
