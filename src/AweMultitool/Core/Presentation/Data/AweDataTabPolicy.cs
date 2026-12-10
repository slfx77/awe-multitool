using Slfx77.Multitool.Core.Presentation.DataTabs;

namespace AweMultitool.Core.Presentation.Data;

/// <summary>Supplies the Data tabs for folder sources. Archives keep their existing browser route.</summary>
internal static class AweDataTabPolicy
{
    private static readonly IReadOnlyList<string> FolderTabs =
        Array.AsReadOnly<string>([DataTabKeys.Overview, DataTabKeys.Records, DataTabKeys.Reports]);

    internal static IReadOnlyList<string> VisibleFor(bool archive) => archive ? [] : FolderTabs;
}
