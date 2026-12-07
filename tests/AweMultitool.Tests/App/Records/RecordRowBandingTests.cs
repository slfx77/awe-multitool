using AweMultitool.Records;

namespace AweMultitool.Tests.App.Records;

/// <summary>Checks which rows of a record section are shaded, with synthetic rows and no window.</summary>
public sealed class RecordRowBandingTests
{
    private static readonly bool[] FiveAlternating = [false, true, false, true, false];
    private static readonly bool[] FourAlternating = [false, true, false, true];

    /// <summary>The first row under a heading is unshaded and every second row after it is shaded.</summary>
    [Fact]
    public void FlatRowsAlternateFromAnUnshadedFirstRow()
    {
        RecordBandNode[] rows = [new(), new(), new(), new(), new()];

        Assert.Equal(5, RecordRowBanding.Assign(rows));
        Assert.Equal(FiveAlternating, Shades(rows));
    }

    /// <summary>Rows under a folded row take no place in the alternation and carry no shade.</summary>
    [Fact]
    public void RowsUnderAFoldedRowAreSkipped()
    {
        var folded = new RecordBandNode();
        folded.Children.Add(new RecordBandNode());
        folded.Children.Add(new RecordBandNode());
        RecordBandNode[] rows = [folded, new(), new()];

        Assert.Equal(3, RecordRowBanding.Assign(rows));
        Assert.False(rows[0].IsShaded);
        Assert.True(rows[1].IsShaded);
        Assert.False(rows[2].IsShaded);
        Assert.All(folded.Children, child => Assert.False(child.IsShaded));
    }

    /// <summary>Rows of an open list are counted where a reader sees them, between their parent and the next row.</summary>
    [Fact]
    public void RowsOfAnOpenListJoinTheAlternation()
    {
        var open = new RecordBandNode { IsExpanded = true };
        open.Children.Add(new RecordBandNode());
        open.Children.Add(new RecordBandNode());
        RecordBandNode[] rows = [open, new()];

        Assert.Equal(4, RecordRowBanding.Assign(rows));
        RecordBandNode[] displayOrder = [open, open.Children[0], open.Children[1], rows[1]];
        Assert.Equal(FourAlternating, Shades(displayOrder));
    }

    /// <summary>Folding a row and assigning again moves the rows below it and clears the rows it hides.</summary>
    [Fact]
    public void FoldingChangesTheShadesBelowTheFoldedRow()
    {
        var parent = new RecordBandNode { IsExpanded = true };
        var child = new RecordBandNode();
        parent.Children.Add(child);
        var below = new RecordBandNode();
        RecordBandNode[] rows = [parent, below];

        Assert.Equal(3, RecordRowBanding.Assign(rows));
        Assert.True(child.IsShaded);
        Assert.False(below.IsShaded);

        parent.IsExpanded = false;
        Assert.Equal(2, RecordRowBanding.Assign(rows));
        Assert.False(parent.IsShaded);
        Assert.False(child.IsShaded);
        Assert.True(below.IsShaded);
    }

    /// <summary>A row is visible only while every row above it in its branch is open, not just its own parent.</summary>
    [Fact]
    public void AnOpenRowInsideAFoldedRowStaysHidden()
    {
        var grandchild = new RecordBandNode();
        var child = new RecordBandNode { IsExpanded = true };
        child.Children.Add(grandchild);
        var top = new RecordBandNode { IsExpanded = true };
        top.Children.Add(child);
        var below = new RecordBandNode();
        RecordBandNode[] rows = [top, below];

        Assert.Equal(4, RecordRowBanding.Assign(rows));
        RecordBandNode[] displayOrder = [top, child, grandchild, below];
        Assert.Equal(FourAlternating, Shades(displayOrder));

        // The child keeps its own open state while its parent is folded; its rows must still not be counted.
        top.IsExpanded = false;
        Assert.Equal(2, RecordRowBanding.Assign(rows));
        Assert.False(child.IsShaded);
        Assert.False(grandchild.IsShaded);
        Assert.True(below.IsShaded);
    }

    /// <summary>The shade follows the position among visible rows alone: odd positions, counted from zero.</summary>
    /// <param name="ordinal">The row's position among the section's visible rows.</param>
    /// <param name="shaded">Whether that position is shaded.</param>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(1000, false)]
    [InlineData(1001, true)]
    public void EverySecondVisibleRowIsShaded(int ordinal, bool shaded)
    {
        Assert.Equal(shaded, RecordRowBanding.IsShaded(ordinal));
    }

    /// <summary>A branch far deeper than any record is walked without using the thread's stack per level.</summary>
    [Fact]
    public void AVeryDeepBranchIsAssignedCompletely()
    {
        const int depth = 50_000;
        var top = new RecordBandNode { IsExpanded = true };
        var deepest = top;
        for (var level = 1; level < depth; level++)
        {
            var next = new RecordBandNode { IsExpanded = true };
            deepest.Children.Add(next);
            deepest = next;
        }

        RecordBandNode[] rows = [top];

        Assert.Equal(depth, RecordRowBanding.Assign(rows));
        Assert.False(top.IsShaded);
        Assert.True(deepest.IsShaded);
    }

    /// <summary>A section without rows has nothing to shade, and a missing row list is refused.</summary>
    [Fact]
    public void EmptyAndMissingRowListsAreHandled()
    {
        Assert.Equal(0, RecordRowBanding.Assign([]));
        Assert.Throws<ArgumentNullException>(() => RecordRowBanding.Assign(null!));
    }

    /// <summary>The bands keep the stated strengths: a faint row band and a stronger heading band.</summary>
    [Fact]
    public void BandOpacitiesMatchTheRecordLook()
    {
        Assert.Equal(0.05, RecordRowBanding.RowBandOpacity);
        Assert.Equal(0.12, RecordRowBanding.SectionHeaderOpacity);
    }

    /// <summary>Reads the shades of rows in the order given.</summary>
    /// <param name="rows">Rows in display order.</param>
    /// <returns>One flag per row: whether it is shaded.</returns>
    private static bool[] Shades(IEnumerable<RecordBandNode> rows)
    {
        return [.. rows.Select(row => row.IsShaded)];
    }
}
