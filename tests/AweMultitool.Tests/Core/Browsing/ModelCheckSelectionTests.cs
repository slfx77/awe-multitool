// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Exercises model provenance and exact export checks through Shared's real selection implementation.</summary>
public sealed class ModelCheckSelectionTests
{
    /// <summary>An unopened container check covers its complete directory; visible projections cannot discard exclusions.</summary>
    [Fact]
    public void UnexpandedContainersIncludeEveryChildAndKeepHiddenExclusions()
    {
        var first = Shape("not-opened.omt", 2);
        var excluded = Shape(first.Path, 5);
        var hidden = Shape(first.Path, 9);
        var source = Group(first.Path, first, excluded, hidden);
        var checks = Checks(source);

        checks.SetChecked(source, true);
        Assert.Equal(3, checks.SelectedCount);
        checks.SetChecked(source, excluded, false);
        Assert.Null(checks.GetState(source));
        var collapsedCapture = checks.CaptureSelected();
        checks.SetChecked([(source, first)], false);
        Assert.Same(hidden, Assert.Single(checks.CaptureSelected()));
        checks.SetChecked([(source, first), (source, first)], true);
        Assert.False(checks.IsChecked(source, excluded));
        Assert.True(checks.IsChecked(source, hidden));
        Assert.Equal(collapsedCapture, checks.CaptureSelected());

        checks.SetChecked(source, true);
        Assert.True(checks.GetState(source));
        Assert.Equal(3, checks.SelectedCount);
    }

    /// <summary>Duplicate names and IDs retain separate original directory positions; aliases export one occurrence once.</summary>
    [Fact]
    public void OmtIdentityUsesDirectoryOrdinalInsteadOfChunkIdOrLabel()
    {
        var first = Shape("models.omt", 3);
        var second = Shape(first.Path, 11);
        var alias = first with { DisplayName = "another label", IncludeCollision = true };
        var source = Group(first.Path, first, first, second, alias);
        var checks = Checks(source);

        checks.SetChecked(source, true);
        Assert.Equal(2, checks.SelectedCount);
        Assert.Contains(checks.CaptureSelected(), item => ReferenceEquals(item, first));
        Assert.Contains(checks.CaptureSelected(), item => ReferenceEquals(item, second));
        Assert.DoesNotContain(checks.CaptureSelected(), item => ReferenceEquals(item, alias));
        checks.SetChecked(source, alias, false);
        Assert.False(checks.IsChecked(source, first));
        Assert.True(checks.IsChecked(source, second));
        Assert.Same(second, Assert.Single(checks.CaptureSelected()));
    }

    /// <summary>Container case aliases follow the owning source's policy; same-named models in other containers remain distinct.</summary>
    /// <param name="ignoreCase">Whether differently cased container paths identify one physical source.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SourceAliasesUseTheProvidedComparer(bool ignoreCase)
    {
        var first = Shape("models.omt", 7);
        var alias = first with { Path = "MODELS.OMT", DisplayName = "renamed alias" };
        var other = first with { Path = "other/models.omt" };
        var source = Group(first.Path, first);
        var aliasSource = Group(alias.Path, alias);
        var otherSource = Group(other.Path, other);
        var checks = new ModelCheckSelection("scan", ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal,
            [source, aliasSource, otherSource], CancellationToken.None);

        checks.SetChecked(source, true);
        checks.SetChecked(aliasSource, true);
        checks.SetChecked(otherSource, true);
        Assert.Equal(ignoreCase ? 2 : 3, checks.SelectedCount);
        checks.SetChecked(aliasSource, alias, false);
        Assert.Equal(!ignoreCase, checks.IsChecked(source, first));
        Assert.True(checks.IsChecked(otherSource, other));
    }

    /// <summary>Loose reader kinds and complete paths define identity; display names and preparation options do not.</summary>
    [Fact]
    public void LooseIdentityPreservesPathAndReaderKind()
    {
        var first = new ModelPreviewRequest(ModelSource.Ase, "one/same.asset", "same");
        var alias = first with { DisplayName = "alias", PrepareNativeGlb = false };
        var otherKind = first with { Source = ModelSource.Glb };
        var otherPath = first with { Path = "two/same.asset" };
        var source = Group(first.Path, first, alias, otherKind);
        var otherSource = Group(otherPath.Path, otherPath);
        var checks = Checks(source, otherSource);
        checks.SetChecked(source, true);
        checks.SetChecked(otherSource, true);

        Assert.Equal(3, checks.SelectedCount);
        checks.SetChecked(source, alias, false);
        Assert.False(checks.IsChecked(source, first));
        Assert.True(checks.IsChecked(source, otherKind));
        Assert.True(checks.IsChecked(otherSource, otherPath));
    }

    /// <summary>Foreign and record-equal replacement handles reject an entire batch before changing any existing check.</summary>
    [Fact]
    public void ForeignHandlesCannotPartiallyChangeChecks()
    {
        var first = Shape("models.omt", 2);
        var second = Shape(first.Path, 4);
        var source = Group(first.Path, first, second);
        var checks = Checks(source);
        checks.SetChecked(source, true);
        var capture = checks.CaptureSelected();
        Assert.False(checks.Contains(source with { }, first));
        Assert.False(checks.Contains(source, first with { }));
        Assert.Throws<ArgumentException>(() => checks.SetChecked(source with { }, false));
        Assert.Throws<ArgumentException>(() => checks.SetChecked(source, first with { }, false));
        Assert.Throws<ArgumentException>(() => checks.SetChecked([(source, first), (source, second with { })], false));
        Assert.Same(capture, checks.CaptureSelected());
        Assert.True(checks.IsChecked(source, first));
        Assert.True(checks.IsChecked(source, second));
    }

    /// <summary>Export snapshots remain immutable after clearing checks or mutating the caller's original source list.</summary>
    [Fact]
    public void CapturesAndRegisteredMembershipDoNotFollowMutableInputLists()
    {
        var first = Shape("models.omt", 2);
        var later = Shape(first.Path, 4);
        var items = new List<ModelPreviewRequest> { first };
        var source = new ModelCheckSource(first.Path, items);
        var groups = new List<ModelCheckSource> { source };
        var checks = new ModelCheckSelection("scan", StringComparer.Ordinal, groups, CancellationToken.None);
        items.Clear();
        items.Add(later);
        groups.Clear();
        checks.SetChecked(source, true);

        Assert.True(checks.Contains(source, first));
        Assert.False(checks.Contains(source, later));
        var capture = checks.CaptureSelected();
        Assert.Same(first, Assert.Single(capture));
        var collection = Assert.IsAssignableFrom<ICollection<ModelPreviewRequest>>(capture);
        Assert.True(collection.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => collection.Clear());
        checks.Clear();
        Assert.Empty(checks.CaptureSelected());
        Assert.False(checks.GetState(source));
        Assert.Same(first, Assert.Single(capture));
    }

    /// <summary>Retiring a scan rejects late events and new exports while preserving previously captured job inputs.</summary>
    [Fact]
    public void CancellationRejectsOldHandlesAndCatalogReuse()
    {
        using var retirement = new CancellationTokenSource();
        var first = Shape("models.omt", 2);
        var source = Group(first.Path, first);
        var checks = new ModelCheckSelection("scan", StringComparer.Ordinal, [source], retirement.Token);
        checks.SetChecked(source, true);
        var capture = checks.CaptureSelected();
        retirement.Cancel();

        Assert.False(checks.Contains(source, first));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.GetState(source));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.IsChecked(source, first));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.SetChecked(source, false));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.SetChecked(source, first, false));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.SetChecked([(source, first)], false));
        Assert.ThrowsAny<OperationCanceledException>(() => checks.Clear());
        Assert.ThrowsAny<OperationCanceledException>(() => checks.CaptureSelected());
        Assert.ThrowsAny<OperationCanceledException>(() =>
            new ModelCheckSelection("scan", StringComparer.Ordinal, [source], retirement.Token));
        Assert.Same(first, Assert.Single(capture));
    }

    /// <summary>Directory occurrences cannot fall back to ambiguous ID lookup, foreign paths or invalid reader provenance.</summary>
    /// <param name="kind">The proposed reader kind.</param>
    /// <param name="path">The proposed backing source path.</param>
    /// <param name="ordinal">The proposed exact OMT directory position.</param>
    /// <param name="chunkId">The proposed OMT chunk ID.</param>
    [Theory]
    [InlineData(ModelSource.Shape, "models.omt", null, 7)]
    [InlineData(ModelSource.Shape, "models.omt", -1, 7)]
    [InlineData(ModelSource.Shape, "foreign.omt", 2, 7)]
    [InlineData(ModelSource.Ase, "models.omt", 2, -1)]
    [InlineData(ModelSource.Granny1, "models.omt", null, 7)]
    [InlineData((ModelSource)99, "models.omt", null, -1)]
    public void ConstructionRejectsInconsistentProvenance(ModelSource kind, string path, int? ordinal, int chunkId)
    {
        var request = new ModelPreviewRequest(kind, path, "same", chunkId, OmtDirectoryOrdinal: ordinal);
        Assert.Throws<ArgumentException>(() => Checks(Group("models.omt", request)));
    }

    /// <summary>One exact directory occurrence cannot claim two chunk IDs, including through case aliases.</summary>
    [Fact]
    public void AliasedDirectoryOrdinalsRejectConflictingChunkIds()
    {
        var first = Shape("models.omt", 3);
        var conflict = first with { Path = "MODELS.OMT", ChunkId = first.ChunkId + 1 };
        var source = Group(first.Path, first);
        var alias = Group(conflict.Path, conflict);
        Assert.Throws<ArgumentException>(() => new ModelCheckSelection("scan", StringComparer.OrdinalIgnoreCase,
            [source, alias], CancellationToken.None));
        Assert.Throws<ArgumentException>(() => Checks(source, source));
    }

    /// <summary>Signed chunk IDs remain valid because the all-entry ordinal supplies the unambiguous occurrence identity.</summary>
    [Fact]
    public void NegativeChunkIdsRemainSelectable()
    {
        var first = Shape("models.omt", 3) with { ChunkId = -1 };
        var source = Group(first.Path, first);
        var checks = Checks(source);
        checks.SetChecked(source, true);
        Assert.Same(first, Assert.Single(checks.CaptureSelected()));
    }

    /// <summary>An empty source can hold a recursive check without inventing an exportable request.</summary>
    [Fact]
    public void EmptyGroupsDoNotInventModels()
    {
        var source = Group("empty.omt");
        var checks = Checks(source);
        checks.SetChecked(source, true);
        Assert.True(checks.GetState(source));
        Assert.Empty(checks.CaptureSelected());
        Assert.Equal(0, checks.SelectedCount);
        checks.Clear();
        Assert.False(checks.GetState(source));
    }

    /// <summary>Creates a metadata-only shape whose duplicate label and ID cannot serve as its identity.</summary>
    /// <param name="path">The original container pathname.</param>
    /// <param name="ordinal">The exact all-entry directory position.</param>
    /// <returns>An immutable request requiring no file to exist.</returns>
    private static ModelPreviewRequest Shape(string path, int ordinal) =>
        new(ModelSource.Shape, path, "same model", 7, OmtDirectoryOrdinal: ordinal);

    /// <summary>Creates a complete scan-time group without constructing browser rows or reading a file.</summary>
    /// <param name="path">The original backing source pathname.</param>
    /// <param name="items">All exact scanned requests for the source.</param>
    /// <returns>The group handle retained by the tests.</returns>
    private static ModelCheckSource Group(string path, params ModelPreviewRequest[] items) => new(path, items);

    /// <summary>Creates a nonretiring metadata catalog with explicit case-sensitive source equality.</summary>
    /// <param name="sources">The exact group handles.</param>
    /// <returns>The adapter backed by Shared's production selection implementation.</returns>
    private static ModelCheckSelection Checks(params ModelCheckSource[] sources) =>
        new("scan", StringComparer.Ordinal, sources, CancellationToken.None);
}
