using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using AweMultitool.Core.Formats.Mesh.Conversion;
using Slfx77.Multitool.WinUI.Images;

namespace AweMultitool;

/// <summary>Adapts an existing Models row to the shared gallery without changing its source or preview selection.</summary>
public sealed class ModelThumbnailTile : ThumbnailItem<ModelPreviewRequest>
{
    private readonly Func<string, string> _text;

    /// <summary>Retains the original row and immutable preparation request, with live catalog lookup for display metadata.</summary>
    /// <param name="row">The existing model or expandable container row.</param>
    /// <param name="request">The source and exact preparation choices captured when this tile was created.</param>
    /// <param name="text">The owning window's current localized string resolver.</param>
    [SetsRequiredMembers]
    internal ModelThumbnailTile(ListRow row, ModelPreviewRequest request, Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(text);
        Row = row;
        Reference = request;
        DisplayName = row.DisplayName;
        DisplayNameText = row is ModelEntry model ? model.PresentationLabel : null;
        _text = text;
    }

    /// <summary>Gets the original row used for list selection and container expansion.</summary>
    public ListRow Row { get; }
    /// <summary>Shows the original filename in the list caption, or the existing expandable container count.</summary>
    public override string Caption => Row is ContainerEntry container
        ? string.Format(CultureInfo.CurrentCulture, _text("Models.Thumbnail.ShapeSummary"), container.ShapeCount)
        : System.IO.Path.GetFileName(Reference.Path);
    /// <summary>Gets the existing provenance marker without creating a second interpretation.</summary>
    public override string Badge => Row.Badge;
    /// <summary>Requests geometry only for concrete models; container placeholders never reach a decoder.</summary>
    public override bool CanRequestThumbnail => Row is ModelEntry;
    /// <summary>Distinguishes container, character-associated model and ordinary model placeholders.</summary>
    public override string NoArtworkGlyph => Row switch
    {
        ContainerEntry => "\uE8B7",
        ModelEntry { EngineClass: not null } => "\uE77B",
        ModelEntry { Source: ModelSource.Ase } => "\uE77B",
        _ => "\uE7F4"
    };

    /// <summary>Retains the exact original source path once, without repeating the visible name or export diagnostics.</summary>
    public override string Metadata => Reference.Path;
}
