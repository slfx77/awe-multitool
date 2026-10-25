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
    /// <summary>Gets the list summary, retaining the source filename beside a character's identifier label.</summary>
    public override string Caption
    {
        get
        {
            var summary = Row switch
            {
                ContainerEntry container => string.Format(CultureInfo.CurrentCulture,
                    _text("Models.Thumbnail.ShapeSummary"), container.ShapeCount),
                ModelEntry { Source: ModelSource.Ase, AnimationPaths.Count: > 1 } actor =>
                    string.Format(CultureInfo.CurrentCulture, _text("Models.Thumbnail.AnimationSummary"), actor.AnimationPaths.Count),
                ModelEntry { Source: ModelSource.Granny1, HasOwnAnimation: true } =>
                    _text("Models.Thumbnail.OwnAnimationSummary"),
                _ => Row.Summary
            };
            return Row is ModelEntry { CharacterBinding: not null } model
                ? $"{System.IO.Path.GetFileName(model.Path)} · {summary}" : summary;
        }
    }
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

    /// <summary>Gets complete row identity; prepared pose and framing messages arrive with the cached artwork.</summary>
    public override string Metadata
    {
        get
        {
            var lines = new List<string> { DisplayName };
            if (Caption.Length > 0) lines.Add(Caption);
            if (Badge.Length > 0) lines.Add(Badge);
            lines.Add(Field("Models.Thumbnail.Path", Reference.Path));
            if (Row is ModelEntry model)
            {
                lines.Add(Field("Models.Thumbnail.Source", Reference.Source.ToString()));
                if (model.CharacterBinding is { } character)
                    lines.Add(Field("Models.Thumbnail.NativeId", character.Code));
                lines.Add(Field("Models.Thumbnail.EngineClass", model.EngineClass ?? _text("Models.Thumbnail.Unknown")));
                if (Reference.Source == ModelSource.Shape)
                {
                    lines.Add(Field("Models.Thumbnail.Chunk", Reference.ChunkId.ToString(CultureInfo.InvariantCulture)));
                    if (Reference.OmtDirectoryOrdinal is { } ordinal)
                        lines.Add(Field("Models.Thumbnail.DirectoryOrdinal", ordinal.ToString(CultureInfo.InvariantCulture)));
                }
                lines.Add(Field("Models.Thumbnail.Animations", model.AnimationPaths.Count.ToString(CultureInfo.InvariantCulture)));
                if (Reference.AnimationPath is { } clip) lines.Add(Field("Models.Thumbnail.ExplicitClip", clip));
            }
            else lines.Add(_text("Models.Thumbnail.Container"));
            return string.Join(Environment.NewLine, lines);
        }
    }

    /// <summary>Combines a localized display caption with an invariant source value.</summary>
    /// <param name="key">The common catalog key for this property.</param>
    /// <param name="value">Original source metadata or an explicitly localized unavailable value.</param>
    /// <returns>One complete tooltip property line.</returns>
    private string Field(string key, string value) => $"{_text(key)}: {value}";
}
