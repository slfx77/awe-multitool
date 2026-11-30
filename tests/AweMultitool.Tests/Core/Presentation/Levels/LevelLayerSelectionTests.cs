using AweMultitool.Core.Formats.Level;
using AweMultitool.Core.Presentation.Levels;

namespace AweMultitool.Tests.Core.Presentation.Levels;

/// <summary>Checks bulk publication, immutable assembly snapshots and retained choices across applicable source categories.</summary>
public sealed class LevelLayerSelectionTests
{
    /// <summary>A bulk gesture commits once and copied preview/export options retain the initiating story and geometry choices.</summary>
    [Fact]
    public void BulkSelectionPublishesOnceAndCapturesIndependentOptions()
    {
        var layers = new LevelLayerSelection();
        layers.SetContext(ContainerKind.Level);
        Assert.Equal(new LevelAssemblyOptions(), layers.ApplyTo(new()));
        var changes = 0;
        layers.Selection.Changed += (_, _) => changes++;

        layers.Selection.SelectAll(false);
        var captured = layers.ApplyTo(new() { StoryProgress = 137 });

        Assert.Equal(1, changes);
        Assert.Equal(new LevelAssemblyOptions
        {
            IncludeSprites = false,
            IncludeEntityMeshes = false,
            IncludeSky = false,
            StoryProgress = 137
        }, captured);
        layers.Selection.SelectAll(false);
        Assert.Equal(1, changes);
        layers.Selection.SelectAll(true);
        Assert.Equal(2, changes);
        var later = layers.ApplyTo(new() { StoryProgress = 207 });
        Assert.True(later.IncludeSprites && later.IncludeEntityMeshes && later.IncludeEditorIcons &&
            later.IncludeCollision && later.IncludeSky);
        Assert.Equal(207, later.StoryProgress);
        Assert.False(captured.IncludeSprites);
        Assert.Equal(137, captured.StoryProgress);
    }

    /// <summary>Bulk collision changes on a prop or sky leave the inapplicable entity/icon/sky choices intact.</summary>
    /// <param name="kind">The source kind with only the collision category.</param>
    [Theory]
    [InlineData(ContainerKind.Prop)]
    [InlineData(ContainerKind.Sky)]
    public void ReturningToLevelRestoresHiddenChoices(ContainerKind kind)
    {
        var layers = new LevelLayerSelection();
        layers.SetContext(ContainerKind.Level);
        layers.Selection.SetSelected("Entities", false);
        layers.Selection.SetSelected("Icons", true);
        layers.Selection.SetSelected("Collision", true);
        layers.SetContext(kind);
        Assert.Equal("Collision", Assert.Single(layers.Selection.Options).Id);

        layers.Selection.SelectAll(false);
        layers.SetContext(ContainerKind.Level);

        Assert.Equal(4, layers.Selection.Options.Count);
        var restored = layers.ApplyTo(new());
        Assert.False(restored.IncludeSprites);
        Assert.False(restored.IncludeEntityMeshes);
        Assert.True(restored.IncludeEditorIcons);
        Assert.False(restored.IncludeCollision);
        Assert.True(restored.IncludeSky);
    }

    /// <summary>Startup selection preserves the legacy combined entity toggle and does not smuggle a stored story into export.</summary>
    [Fact]
    public void ExplicitOptionsSurviveEmptyContextWithoutOwningStorySelection()
    {
        var layers = new LevelLayerSelection();
        layers.SetContext(ContainerKind.Level);
        layers.Selection.SelectAll(false);
        layers.SetContext(null);
        Assert.Empty(layers.Selection.Options);
        layers.SetSelection(new()
        {
            IncludeSprites = false,
            IncludeEntityMeshes = true,
            IncludeEditorIcons = true,
            IncludeCollision = true,
            IncludeSky = false,
            StoryProgress = 19
        });
        Assert.Empty(layers.Selection.Options);

        layers.SetContext(ContainerKind.Level);
        var result = layers.ApplyTo(new());

        Assert.True(result.IncludeSprites);
        Assert.True(result.IncludeEntityMeshes);
        Assert.True(result.IncludeEditorIcons);
        Assert.True(result.IncludeCollision);
        Assert.False(result.IncludeSky);
        Assert.Null(result.StoryProgress);
    }

    /// <summary>Repeated context refresh and invalid input cannot reset the current layer choices.</summary>
    [Fact]
    public void UnchangedOrInvalidContextPreservesSelection()
    {
        var layers = new LevelLayerSelection();
        layers.SetContext(ContainerKind.Level);
        layers.Selection.SelectAll(false);
        var selected = layers.Selection.SelectedIds;
        var changes = 0;
        layers.Selection.Changed += (_, _) => changes++;

        layers.SetContext(ContainerKind.Level);
        Assert.Throws<ArgumentOutOfRangeException>(() => layers.SetContext((ContainerKind)99));
        Assert.Throws<ArgumentNullException>(() => layers.SetSelection(null!));
        Assert.Throws<ArgumentNullException>(() => layers.ApplyTo(null!));

        Assert.Same(selected, layers.Selection.SelectedIds);
        Assert.Equal(0, changes);
        Assert.False(layers.ApplyTo(new()).IncludeSprites);
    }
}
