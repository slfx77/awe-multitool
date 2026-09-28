// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Granny;
using AweMultitool.Tests.Core.Formats.Mesh;
using Slfx77.Multitool.Core.Assets;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks Files animation choices preserve original identities and use the existing preparation reader.</summary>
public sealed class ArchiveModelAnimationOptionsTests
{
    /// <summary>Reader identifiers select the supported generation without inferring support from unrelated strings.</summary>
    [Theory]
    [InlineData("awt.grn", true)]
    [InlineData("awt.gr2", true)]
    [InlineData("AWT.GRN", false)]
    [InlineData(".gr2", false)]
    [InlineData("awt.ase", false)]
    [InlineData(null, false)]
    public void ApplicabilityUsesPreparedSceneIdentifiers(string? format, bool expected) =>
        Assert.Equal(expected, ArchiveModelAnimationOptions.IsApplicable(format));

    /// <summary>The own-clip option cannot be modified by a caller or accidentally acquire an external source choice.</summary>
    [Fact]
    public void OwnSelectionIsImmutableAndExplicit()
    {
        var options = ArchiveModelAnimationOptions.Own();
        Assert.Equal("true", Assert.Single(options).Value);
        Assert.True(options.ContainsKey(GrannyModelSourceOptions.OwnAnimationOption));
        var mutable = Assert.IsAssignableFrom<IDictionary<string, string>>(options);
        Assert.Throws<NotSupportedException>(() => mutable.Add(GrannyModelSourceOptions.AnimationSourceOption, "idle.grn"));
        Assert.Single(ArchiveModelAnimationOptions.Own());
    }

    /// <summary>Search uses authored paths, preserves duplicates and matches only the prepared model's generation.</summary>
    [Fact]
    public async Task CandidatesKeepOriginalOrderOccurrencesAndCaseInsensitiveAuthoredSearch()
    {
        await using var source = new ArchiveModelTestSource();
        var first = source.Add("Actors", "Idle.GR2", [1]);
        var second = source.Add("Actors", "Idle.GR2", [2]);
        var older = source.Add("Actors", "Idle.GRN", [3]);
        source.Add("Elsewhere", "Other.gr2", [4]);
        source.Add("Actors", "Idle.gr2.bak", [5]);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var token = TestContext.Current.CancellationToken;
        var matches = ArchiveModelAnimationOptions.FindCandidates(catalog, "awt.gr2", "actors/IDLE", cancellationToken: token);
        Assert.Equal(new[] { first, second }, matches);
        Assert.Same(older, Assert.Single(ArchiveModelAnimationOptions.FindCandidates(catalog, "awt.grn", "idle", cancellationToken: token)));
        Assert.Empty(ArchiveModelAnimationOptions.FindCandidates(catalog, "awt.gr2", "export/", cancellationToken: token));
        Assert.Empty(ArchiveModelAnimationOptions.FindCandidates(catalog, "awt.ase", "", cancellationToken: token));
        var mutable = Assert.IsAssignableFrom<IList<ArchiveCatalogEntry>>(matches);
        Assert.Throws<NotSupportedException>(() => mutable.Clear());
        Assert.Empty(source.Opened);
        Assert.False(source.Disposed);
    }

    /// <summary>Candidate admission excludes traversal, absolute paths and empty or oversized payload metadata without opening them.</summary>
    [Fact]
    public async Task CandidatesRejectUnsafeAndUnreadableMetadata()
    {
        await using var source = new ArchiveModelTestSource();
        source.Add("..", "escape.gr2", [1]);
        source.Add("C:/outside", "absolute.gr2", [2]);
        source.Add("", "empty.gr2", []);
        source.Add("", "negative.gr2", [3], -1);
        source.Add("", "large.gr2", [4], ArchiveCatalogEntry.MaximumEntryBytes + 1);
        var admitted = source.Add("", "root.gr2", [5]);
        var candidates = ArchiveModelAnimationOptions.FindCandidates(AssetBrowserCatalog.FromArchive(source), "awt.gr2", "",
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Same(admitted, Assert.Single(candidates));
        Assert.Empty(source.Opened);
        Assert.False(source.Disposed);
    }

    /// <summary>Each search retains at most the requested number while allowing a query to reach later matching entries.</summary>
    [Fact]
    public async Task CandidateLimitBoundsResultsWithoutChangingQueryMeaning()
    {
        await using var source = new ArchiveModelTestSource();
        var first = source.Add("", "first.grn", [1]);
        var second = source.Add("", "second.grn", [2]);
        var third = source.Add("", "third.grn", [3]);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var token = TestContext.Current.CancellationToken;
        Assert.Equal(new[] { first, second }, ArchiveModelAnimationOptions.FindCandidates(catalog, "awt.grn", "", 2, token));
        Assert.Same(third, Assert.Single(ArchiveModelAnimationOptions.FindCandidates(catalog, "awt.grn", "third", 1, token)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ArchiveModelAnimationOptions.FindCandidates(catalog, "awt.grn", "", 0, token));
        Assert.Throws<ArgumentOutOfRangeException>(() => ArchiveModelAnimationOptions.FindCandidates(catalog, "awt.grn", "", 257, token));
        Assert.Empty(source.Opened);
    }

    /// <summary>Options carry projected authored paths and occurrence tokens instead of export names or original opaque record keys.</summary>
    [Fact]
    public async Task SourceOptionsRetainExactProjectedOccurrenceAndCannotBeMutated()
    {
        await using var source = new ArchiveModelTestSource();
        source.Add("Clips", "idle.gr2", [1]);
        var selected = source.Add("Clips", "idle.gr2", [2]);
        var options = ArchiveModelAnimationOptions.FromSource(AssetBrowserCatalog.FromArchive(source), selected.Reference,
            TestContext.Current.CancellationToken);
        Assert.Equal(2, options.Count);
        Assert.Equal("./Clips/idle.gr2", options[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("1", options[GrannyModelSourceOptions.AnimationOccurrenceOption]);
        Assert.DoesNotContain(selected.ExportPath, options.Values);
        Assert.DoesNotContain(selected.Reference.Path, options.Values);
        var mutable = Assert.IsAssignableFrom<IDictionary<string, string>>(options);
        Assert.Throws<NotSupportedException>(() => mutable[GrannyModelSourceOptions.AnimationOccurrenceOption] = "0");
        Assert.Empty(source.Opened);
        Assert.False(source.Disposed);
    }

    /// <summary>Loose-file choices use the same projected metadata identities while retaining their original folder references for reads.</summary>
    [Fact]
    public async Task LooseRootChoiceUsesTheSameModelProjectionWithoutOpeningPayloads()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        await File.WriteAllBytesAsync(Path.Combine(directory.Root, "idle.gr2"), [17], token);
        await using var source = new FolderAssetSource(directory.Root);
        var catalog = await AssetBrowserCatalog.CreateFolderAsync(source, token);
        var entry = Assert.Single(ArchiveModelAnimationOptions.FindCandidates(catalog, "awt.gr2", "", cancellationToken: token));
        Assert.Null(entry.Reference.OccurrenceId);
        var options = ArchiveModelAnimationOptions.FromSource(catalog, entry.Reference, token);
        Assert.Equal("./idle.gr2", options[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("0", options[GrannyModelSourceOptions.AnimationOccurrenceOption]);
        await using var original = await source.OpenReadAsync(entry.Reference, token);
        Assert.Equal(17, original.ReadByte());
    }

    /// <summary>Invalid source choices fail at metadata admission and cannot read or retire the caller's source.</summary>
    [Fact]
    public async Task SourceOptionsRejectMissingForeignUnsafeUnreadableAndOtherFormatEntries()
    {
        await using var source = new ArchiveModelTestSource();
        await using var foreign = new ArchiveModelTestSource();
        var unsafeEntry = source.Add("..", "escape.grn", [1]);
        var empty = source.Add("", "empty.grn", []);
        var oversized = source.Add("", "large.gr2", [2], ArchiveCatalogEntry.MaximumEntryBytes + 1);
        var other = source.Add("", "texture.png", [3]);
        var foreignEntry = foreign.Add("", "idle.grn", [4]);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var token = TestContext.Current.CancellationToken;
        Assert.Throws<ArgumentException>(() => ArchiveModelAnimationOptions.FromSource(catalog,
            new AssetReference(source.Id, "records/missing"), token));
        Assert.Throws<ArgumentException>(() => ArchiveModelAnimationOptions.FromSource(catalog, foreignEntry.Reference, token));
        foreach (var rejected in new[] { unsafeEntry, empty, oversized, other })
            Assert.Throws<NotSupportedException>(() => ArchiveModelAnimationOptions.FromSource(catalog, rejected.Reference, token));
        Assert.Empty(source.Opened);
        Assert.Empty(foreign.Opened);
        Assert.False(source.Disposed);
    }

    /// <summary>Cancellation is observed before metadata selection, including an empty unsupported query, without acquiring ownership.</summary>
    [Fact]
    public async Task CancellationStopsOptionsAndEmptyCandidateSearch()
    {
        await using var source = new ArchiveModelTestSource();
        var entry = source.Add("", "idle.grn", [1]);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        Assert.Throws<OperationCanceledException>(() => ArchiveModelAnimationOptions.FromSource(catalog, entry.Reference, cancellation.Token));
        Assert.Throws<OperationCanceledException>(() => ArchiveModelAnimationOptions.FindCandidates(catalog, "unsupported", "", cancellationToken: cancellation.Token));
        Assert.Empty(source.Opened);
        Assert.False(source.Disposed);
    }

    /// <summary>A root animation selected through the GUI mapping bypasses sibling basename precedence and malformed duplicate occurrences.</summary>
    [Fact]
    public async Task MappedRootOccurrenceUsesExistingPreparationAndRetainsBorrowedSource()
    {
        var model = GrannyModelSourceFixture.Encode(Gr2BindShearFixture.Create(true, Matrix4x4.Identity));
        await using var source = new ArchiveModelTestSource();
        var selectedModel = source.Add("models", "actor.gr2", model);
        var rejectedRoot = source.Add("", "idle.gr2", [1, 2, 3]);
        var rejectedSibling = source.Add("models", "idle.gr2", [4, 5, 6]);
        var selectedClip = source.Add("", "idle.gr2", Gr2RootPlacementFixture.Create());
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var token = TestContext.Current.CancellationToken;
        var options = ArchiveModelAnimationOptions.FromSource(catalog, selectedClip.Reference, token);
        Assert.Equal("./idle.gr2", options[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal("3", options[GrannyModelSourceOptions.AnimationOccurrenceOption]);
        Assert.Empty(source.Opened);
        var prepared = await AweOperations.PrepareArchiveModelPreviewAsync(new(catalog, selectedModel.Reference,
            readerOptions: options), token);
        Assert.Equal("awt.gr2", prepared.SharedScene!.SourceFormat);
        Assert.Equal(2, Assert.Single(prepared.SharedScene.Animations).DurationSeconds);
        Assert.Contains(selectedModel.Reference, source.Opened);
        Assert.Contains(selectedClip.Reference, source.Opened);
        Assert.DoesNotContain(rejectedRoot.Reference, source.Opened);
        Assert.DoesNotContain(rejectedSibling.Reference, source.Opened);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
        await using var retained = await source.OpenReadAsync(selectedModel.Reference, token);
        Assert.Equal(model[0], retained.ReadByte());
    }

    /// <summary>The own-animation option drives the existing Granny 1 matrix reader while the default remains its rest pose.</summary>
    [Fact]
    public async Task MappedOwnAnimationRetainsGrannyMatrixTracks()
    {
        var last = Matrix4x4.Identity;
        last.M21 = .5f;
        var clip = GrnScaleShearAnimationTests.Source(1, Matrix4x4.Identity, last);
        var bytes = GrannyModelSourceFixture.Encode(GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)], clip));
        await using var source = new ArchiveModelTestSource();
        var model = source.Add("", "actor.grn", bytes);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var token = TestContext.Current.CancellationToken;
        var rest = await AweOperations.PrepareArchiveModelPreviewAsync(new(catalog, model.Reference), token);
        Assert.Empty(rest.SharedScene!.Animations);
        var own = await AweOperations.PrepareArchiveModelPreviewAsync(new(catalog, model.Reference,
            readerOptions: ArchiveModelAnimationOptions.Own()), token);
        Assert.Equal("awt.grn", own.SharedScene!.SourceFormat);
        Assert.Single(Assert.Single(own.SharedScene.Animations).MatrixTracks);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
    }
}
