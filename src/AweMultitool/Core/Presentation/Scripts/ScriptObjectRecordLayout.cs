using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Inspection;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool.Core.Presentation.Scripts;

/// <summary>Arranges one script object's details as a record: its properties, what it links to, then who refers to it.</summary>
/// <remarks>
///     Display text only, resolved through one catalog, so the arrangement can be checked without a window. Every
///     navigation target is passed on by reference; a reference without a target stays display-only. The document
///     <see cref="ScriptsPresentation.Object" /> builds carries no facts, named sections, text, note or child
///     properties, so none are arranged here.
/// </remarks>
/// <param name="Title">The object's title: its tag.</param>
/// <param name="Caption">The secondary line under the title, or null when the document has none.</param>
/// <param name="Sections">The sections in display order; a group without rows has no section.</param>
internal sealed record ScriptObjectRecordLayout(string Title, string? Caption,
    IReadOnlyList<ScriptObjectRecordSection> Sections)
{
    /// <summary>The catalog key of the heading over the references that point at the object.</summary>
    internal const string IncomingTitleKey = "Gui.ScriptsTab.Referencedby.Text";

    /// <summary>The catalog key of the heading over the object's own outgoing links.</summary>
    internal const string LinksTitleKey = "Gui.ScriptsTab.Links.Text";

    /// <summary>The catalog key of the heading over the object's authored properties and its checksum.</summary>
    internal const string PropertiesTitleKey = "Gui.ScriptsTab.Properties.Text";

    /// <summary>Resolves an object document into record sections in one display language.</summary>
    /// <param name="document">The object's details, as <see cref="ScriptsPresentation.Object" /> builds them.</param>
    /// <param name="catalog">The display catalog that resolves every label once.</param>
    /// <returns>
    ///     The object's own properties first, then its outgoing links, then the references that point at it, each in
    ///     the document's own order, so the checksum the presenter appends stays the last property row and a long
    ///     list of incoming references never pushes the object's own values out of view.
    /// </returns>
    /// <exception cref="ArgumentNullException">The document or the catalog is null.</exception>
    internal static ScriptObjectRecordLayout Create(StructuredDocument document, IStringCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(catalog);
        List<ScriptObjectRecordSection> sections = [];
        if (document.Properties.Count > 0)
        {
            var rows = new (string Name, string Value, InspectionTarget? Target)[document.Properties.Count];
            for (var index = 0; index < rows.Length; index++)
            {
                var property = document.Properties[index];
                rows[index] = (property.Name.Resolve(catalog), property.Value.Resolve(catalog), null);
            }

            sections.Add(new ScriptObjectRecordSection(catalog.GetString(PropertiesTitleKey), null, rows));
        }

        AddReferences(sections, LinksTitleKey, document.Links, catalog);
        AddReferences(sections, IncomingTitleKey, document.Incoming, catalog);
        return new ScriptObjectRecordLayout(document.Title.Resolve(catalog), document.Caption?.Resolve(catalog),
            sections.AsReadOnly());
    }

    /// <summary>Adds one section of references, counted in its heading, unless the object has none of that kind.</summary>
    /// <param name="sections">The sections collected so far.</param>
    /// <param name="titleKey">The catalog key of the section's heading.</param>
    /// <param name="references">The document's references in their own order.</param>
    /// <param name="catalog">The display catalog.</param>
    private static void AddReferences(List<ScriptObjectRecordSection> sections, string titleKey,
        IReadOnlyList<DocumentReference> references, IStringCatalog catalog)
    {
        if (references.Count == 0)
        {
            return;
        }

        var rows = new (string Name, string Value, InspectionTarget? Target)[references.Count];
        for (var index = 0; index < rows.Length; index++)
        {
            // The whole sentence is the link, so the row has no name and its value starts where names start.
            rows[index] = (string.Empty, references[index].Label.Resolve(catalog), references[index].Target);
        }

        sections.Add(new ScriptObjectRecordSection(catalog.GetString(titleKey), references.Count, rows));
    }
}
