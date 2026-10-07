using AweMultitool.Core.Formats.Level;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Presentation;

namespace AweMultitool.Core.Presentation.Levels;

/// <summary>Maps applicable Levels layer choices to existing assembly options while retaining temporarily hidden choices.</summary>
internal sealed class LevelLayerSelection
{
    private ContainerKind? _kind;
    private LevelAssemblyOptions _remembered = new();

    /// <summary>The single shared selection borrowed by the native layer chooser.</summary>
    internal LayerSelection Selection { get; } = new();

    /// <summary>Changes applicable categories without discarding the choices belonging to other source kinds.</summary>
    /// <param name="kind">A level exposes four categories, props/skies expose collision, and null exposes none.</param>
    /// <remarks>Programmatic selection changes do not represent user actions; the host recomposes only from the control's user event.</remarks>
    internal void SetContext(ContainerKind? kind)
    {
        if (kind is { } value && !Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (_kind == kind) return;
        _remembered = ApplyTo(_remembered);
        _kind = kind;
        RefreshOptions();
    }

    /// <summary>Adopts explicit startup choices using the existing combined sprites-and-entity-mesh checkbox semantics.</summary>
    /// <param name="options">The captured assembly choices; story selection remains owned by its existing control.</param>
    internal void SetSelection(LevelAssemblyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var entities = options.IncludeSprites || options.IncludeEntityMeshes;
        _remembered = options with { IncludeSprites = entities, IncludeEntityMeshes = entities };
        RefreshOptions();
    }

    /// <summary>Captures geometry choices for preview or export without changing the caller's story gate.</summary>
    /// <param name="options">Existing assembly options whose unrelated fields remain unchanged.</param>
    /// <returns>A new immutable options snapshot, independent of subsequent layer gestures.</returns>
    internal LevelAssemblyOptions ApplyTo(LevelAssemblyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var entities = SelectedOrRemembered("Entities", _remembered.IncludeSprites);
        return options with
        {
            IncludeSprites = entities,
            IncludeEntityMeshes = entities,
            IncludeEditorIcons = SelectedOrRemembered("Icons", _remembered.IncludeEditorIcons),
            IncludeCollision = SelectedOrRemembered("Collision", _remembered.IncludeCollision),
            IncludeSky = SelectedOrRemembered("Sky", _remembered.IncludeSky)
        };
    }

    /// <summary>Reads one visible shared choice or the value retained while that category is inapplicable.</summary>
    /// <param name="id">The invariant category identity.</param><param name="remembered">Its last retained value.</param>
    /// <returns>The current decision without deriving selection from a localized caption.</returns>
    private bool SelectedOrRemembered(string id, bool remembered) =>
        Selection.Options.Any(option => option.Id == id) ? Selection.IsSelected(id) : remembered;

    /// <summary>Publishes at most four applicable options using the existing localized captions and accessible descriptions.</summary>
    private void RefreshOptions()
    {
        List<LayerSelectionOption> options = [];
        if (_kind == ContainerKind.Level)
        {
            options.Add(Option("Entities", "SpritesCheckBox", _remembered.IncludeSprites));
            options.Add(Option("Icons", "IconsCheckBox", _remembered.IncludeEditorIcons));
        }
        if (_kind is not null) options.Add(Option("Collision", "CollisionCheckBox", _remembered.IncludeCollision));
        if (_kind == ContainerKind.Level) options.Add(Option("Sky", "SkyCheckBox", _remembered.IncludeSky));
        Selection.ReplaceOptions(options);
    }

    /// <summary>Retains the existing resource keys as display expressions rather than eagerly localized text.</summary>
    /// <param name="id">Stable shared selection identity.</param><param name="control">The existing resource-key stem.</param>
    /// <param name="selected">The retained category decision.</param><returns>One source-independent layer option.</returns>
    private static LayerSelectionOption Option(string id, string control, bool selected) => new(id,
        DocumentText.Resource("Gui.LevelsTab." + control + ".Content"), selected,
        DocumentText.Resource("Gui.LevelsTab." + control + ".ToolTip"));
}
