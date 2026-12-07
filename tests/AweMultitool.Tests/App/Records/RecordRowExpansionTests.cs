using AweMultitool.Records;

namespace AweMultitool.Tests.App.Records;

/// <summary>Checks the fold state of one expandable record row and the name it gives assistive technology.</summary>
public sealed class RecordRowExpansionTests
{
    /// <summary>A row that starts collapsed has no child rows yet and shows the collapsed chevron.</summary>
    [Fact]
    public void ACollapsedRowStartsWithoutChildRows()
    {
        var row = new RecordRowExpansion(false);

        Assert.False(row.IsExpanded);
        Assert.False(row.IsContentBuilt);
        Assert.Equal(RecordRowExpansion.CollapsedGlyph, row.Glyph);
    }

    /// <summary>Child rows are requested on the first expansion only, however often the row folds afterwards.</summary>
    [Fact]
    public void ChildRowsAreBuiltOnceOnTheFirstExpansion()
    {
        var row = new RecordRowExpansion(false);

        Assert.True(row.TrySet(true, out var buildOnFirstExpansion));
        Assert.True(buildOnFirstExpansion);
        Assert.True(row.IsExpanded);
        Assert.True(row.IsContentBuilt);
        Assert.Equal(RecordRowExpansion.ExpandedGlyph, row.Glyph);

        Assert.True(row.TrySet(false, out var buildOnCollapse));
        Assert.False(buildOnCollapse);
        Assert.False(row.IsExpanded);
        Assert.True(row.IsContentBuilt);
        Assert.Equal(RecordRowExpansion.CollapsedGlyph, row.Glyph);

        Assert.True(row.TrySet(true, out var buildOnSecondExpansion));
        Assert.False(buildOnSecondExpansion);
        Assert.True(row.IsExpanded);
    }

    /// <summary>A request for the state the row already has reports no change and asks for no child rows.</summary>
    [Fact]
    public void ARequestForTheCurrentStateChangesNothing()
    {
        var collapsed = new RecordRowExpansion(false);
        Assert.False(collapsed.TrySet(false, out var buildWhileCollapsed));
        Assert.False(buildWhileCollapsed);
        Assert.False(collapsed.IsExpanded);
        Assert.False(collapsed.IsContentBuilt);

        var expanded = new RecordRowExpansion(true);
        Assert.False(expanded.TrySet(true, out var buildWhileExpanded));
        Assert.False(buildWhileExpanded);
        Assert.True(expanded.IsExpanded);
    }

    /// <summary>A row that starts expanded already has its child rows, so no later expansion asks for them again.</summary>
    [Fact]
    public void ARowExpandedAtStartNeverAsksForChildRows()
    {
        var row = new RecordRowExpansion(true);

        Assert.True(row.IsExpanded);
        Assert.True(row.IsContentBuilt);
        Assert.Equal(RecordRowExpansion.ExpandedGlyph, row.Glyph);
        Assert.True(row.TrySet(false, out var buildOnCollapse));
        Assert.False(buildOnCollapse);
        Assert.True(row.TrySet(true, out var buildOnExpansion));
        Assert.False(buildOnExpansion);
    }

    /// <summary>The chevrons are the Segoe Fluent Icons ChevronRight and ChevronDown code points, one character each.</summary>
    [Fact]
    public void GlyphsAreTheChevronCodePoints()
    {
        // Built from the numbers, because the constants hold the private-use characters themselves.
        Assert.Equal(((char)0xE76C).ToString(), RecordRowExpansion.CollapsedGlyph);
        Assert.Equal(((char)0xE70D).ToString(), RecordRowExpansion.ExpandedGlyph);
    }

    /// <summary>The row's accessible name is its visible text: the name, then the value when it has one.</summary>
    /// <param name="name">The field's name.</param>
    /// <param name="value">The field's value or summary.</param>
    /// <param name="expected">The name assistive technology reads.</param>
    [Theory]
    [InlineData("Routes", "3 items", "Routes 3 items")]
    [InlineData("Routes", "", "Routes")]
    [InlineData("Routes", "   ", "Routes")]
    [InlineData("", "3 items", "3 items")]
    [InlineData("  ", "3 items", "3 items")]
    [InlineData("", "", "")]
    public void TheAccessibleNameIsTheVisibleText(string name, string value, string expected)
    {
        Assert.Equal(expected, RecordRowExpansion.AccessibleName(name, value));
    }
}
