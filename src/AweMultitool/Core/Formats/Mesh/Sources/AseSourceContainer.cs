using AweMultitool.Core.Formats.Archives;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Retains source occurrence and directory metadata without retaining an OMT stream or chunk payload.</summary>
/// <param name="Item">The exact occurrence that supplied the directory.</param>
/// <param name="Entries">Original shape and canvas entries, with their names and ranges unchanged.</param>
internal sealed record AseSourceContainer(ModelSourceItem Item, IReadOnlyList<ArchiveEntry> Entries);
