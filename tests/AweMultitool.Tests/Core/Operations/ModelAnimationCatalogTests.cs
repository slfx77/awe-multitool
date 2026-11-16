// SPDX-License-Identifier: 0BSD
using System.Numerics;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Granny;
using AweMultitool.Tests.Core.Formats.Mesh;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks explicit Models browser identities and bounded searches independently of native controls.</summary>
public sealed class ModelAnimationCatalogTests
{
    /// <summary>Content-detected generations, authored paths and scan order survive without opening nonexistent candidates.</summary>
    [Fact]
    public void SearchUsesInspectedGenerationAndOriginalPathsWithoutGuessing()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var catalog = new ModelAnimationCatalog(directory.Root,
        [
            (Path.Combine(directory.Root, "Actors", "Run.gr2"), true),
            (Path.Combine(directory.Root, "Other", "Idle.gr2"), false),
            (Path.Combine(directory.Root, "Actors", "Idle.grn"), true)
        ], token);
        var matches = catalog.Find(true, "ACTORS/", cancellationToken: token);
        Assert.Equal(2, matches.Count);
        Assert.Equal("Actors/Run.gr2", matches[0].RelativePath);
        Assert.Equal("Actors/Idle.grn", matches[1].RelativePath);
        Assert.Equal("Idle.grn — Actors", matches[1].DisplayName);
        Assert.Equal("Other/Idle.gr2", Assert.Single(catalog.Find(false, "idle", cancellationToken: token)).RelativePath);
        Assert.Empty(catalog.Find(true, "absent", cancellationToken: token));
        Assert.False(Directory.Exists(directory.Root));
        Assert.Throws<NotSupportedException>(() => ((IList<ModelAnimationCatalog.Candidate>)matches).Clear());
    }

    /// <summary>The fifty-row browser can detect truncation without hiding matching files behind unrelated generations.</summary>
    [Fact]
    public void SearchBoundAllowsRefinementWithoutAutomaticChoice()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var files = Enumerable.Range(0, 60).Select(index =>
            (Path.Combine(directory.Root, $"clip-{index:D2}.gr2"), true));
        var catalog = new ModelAnimationCatalog(directory.Root, files, token);
        var first = catalog.Find(true, "", 51, token);
        Assert.Equal(51, first.Count);
        Assert.Equal("clip-50.gr2", first[^1].RelativePath);
        var last = Assert.Single(catalog.Find(true, "clip-59", cancellationToken: token));
        Assert.Equal(Path.Combine(directory.Root, "clip-59.gr2"), catalog.CapturePath(last, true));
    }

    /// <summary>A replaced source rejects its old suggestion even when the physical path and ordinal are identical.</summary>
    [Fact]
    public void ReplacementAndWrongGenerationCannotReuseSuggestionAuthority()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var path = Path.Combine(directory.Root, "idle.gr2");
        var first = new ModelAnimationCatalog(directory.Root, [(path, true)], token);
        var replacement = new ModelAnimationCatalog(directory.Root, [(path, true)], token);
        var selected = Assert.Single(first.Find(true, "", cancellationToken: token));
        Assert.Throws<ArgumentException>(() => replacement.CapturePath(selected, true));
        Assert.Throws<ArgumentException>(() => first.CapturePath(selected, false));
        Assert.Equal(path, first.CapturePath(selected, true));
        Assert.Equal(path, replacement.CapturePath(Assert.Single(replacement.Find(true, "", cancellationToken: token)), true));
    }

    /// <summary>Copying catalog input prevents later row mutation from redirecting a displayed candidate.</summary>
    [Fact]
    public void CandidateIdentityDoesNotAliasMutableScanInput()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var idle = Path.Combine(directory.Root, "idle.gr2");
        var files = new List<(string Path, bool IsGranny2)> { (idle, true) };
        var catalog = new ModelAnimationCatalog(directory.Root, files, token);
        files[0] = (Path.Combine(directory.Root, "run.grn"), false);
        files.Clear();
        Assert.Equal(idle, catalog.CapturePath(Assert.Single(catalog.Find(true, "", cancellationToken: token)), true));
        Assert.Empty(catalog.Find(false, "", cancellationToken: token));
    }

    /// <summary>Source browsing cannot widen retained ownership to a sibling directory, parent or directory itself.</summary>
    /// <param name="kind">The independently malformed physical selection.</param>
    [Theory]
    [InlineData("sibling")]
    [InlineData("parent")]
    [InlineData("root")]
    public void EscapedPhysicalCandidatesAreRejected(string kind)
    {
        using var directory = new ModelExportTestDirectory();
        var path = kind switch
        {
            "sibling" => Path.Combine(directory.Root + "-other", "idle.gr2"),
            "parent" => Path.Combine(directory.Root, "..", "idle.gr2"),
            _ => directory.Root
        };
        Assert.Throws<ArgumentException>(() => new ModelAnimationCatalog(directory.Root, [(path, true)],
            TestContext.Current.CancellationToken));
    }

    /// <summary>Search cancellation remains effective even without candidates and before generation filtering.</summary>
    [Fact]
    public void CanceledSourceCannotPublishAnEmptySearchOrCatalog()
    {
        using var directory = new ModelExportTestDirectory();
        var catalog = new ModelAnimationCatalog(directory.Root, [], TestContext.Current.CancellationToken);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => catalog.Find(true, "", cancellationToken: cancellation.Token));
        Assert.Throws<OperationCanceledException>(() => new ModelAnimationCatalog(directory.Root, [], cancellation.Token));
    }

    /// <summary>Unsupported result limits fail instead of producing an unbounded popup or a misleading empty result.</summary>
    /// <param name="limit">A result limit outside the existing source-browser contract.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(257)]
    public void InvalidSuggestionLimitsAreRejected(int limit)
    {
        using var directory = new ModelExportTestDirectory();
        var catalog = new ModelAnimationCatalog(directory.Root, [], TestContext.Current.CancellationToken);
        Assert.Throws<ArgumentOutOfRangeException>(() => catalog.Find(true, "", limit, TestContext.Current.CancellationToken));
    }

    /// <summary>The inherited source metadata ceiling applies before any oversized catalog can be published.</summary>
    [Fact]
    public void TooManyInspectedCandidatesAreRejected()
    {
        using var directory = new ModelExportTestDirectory();
        var files = Enumerable.Repeat((Path.Combine(directory.Root, "idle.gr2"), true),
            AssetBrowserCatalog.MaximumFolderEntries + 1);
        Assert.Throws<NotSupportedException>(() => new ModelAnimationCatalog(directory.Root, files,
            TestContext.Current.CancellationToken));
    }

    /// <summary>An actual animation-only Granny source remains browseable and is validated by the existing clip reader.</summary>
    /// <returns>Completion after writing and reading one isolated synthetic animation file.</returns>
    [Fact]
    public async Task AnimationOnlyFileIsRetainedWithoutBeingPresentedAsAModel()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var token = TestContext.Current.CancellationToken;
        var path = Path.Combine(directory.Root, "selected.gr2");
        await File.WriteAllBytesAsync(path, Gr2RootPlacementFixture.Create(), token);
        var info = GrannyModelLoader.Inspect(path, token);
        Assert.True(info.IsGranny2);
        Assert.False(info.HasModel);
        var catalog = new ModelAnimationCatalog(directory.Root, [(path, info.IsGranny2)], token);
        var selected = catalog.CapturePath(Assert.Single(catalog.Find(true, "selected", cancellationToken: token)), true);
        Assert.Single(Gr2AnimationReader.Read(GrannyModelLoader.ReadGranny2Animation(selected, null, token)));
        await File.WriteAllTextAsync(path, "replaced invalid source", token);
        Assert.Throws<InvalidDataException>(() => GrannyModelLoader.Inspect(selected, token));
    }

    /// <summary>The selected path reaches preview identity and an immutable export request without replacing default/bind/own policy.</summary>
    /// <returns>Completion after source-request capture and normal retained folder retirement.</returns>
    [Fact]
    public async Task ExplicitChoicePreservesPreviewAndExportIdentityAcrossLaterChoices()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var token = TestContext.Current.CancellationToken;
        var model = Path.Combine(directory.Root, "model.gr2");
        await File.WriteAllTextAsync(model, "metadata-only request fixture", token);
        var idle = Path.Combine(directory.Root, "idle.gr2");
        var run = Path.Combine(directory.Root, "run.gr2");
        var catalog = new ModelAnimationCatalog(directory.Root, [(idle, true), (run, true)], token);
        var choice = catalog.CapturePath(Assert.Single(catalog.Find(true, "idle", cancellationToken: token)), true);
        var preview = new ModelPreviewRequest(ModelSource.Granny2, model, "model", AnimationPath: choice);
        var options = GrannyConversionSelection.CapturePhysicalSelection(directory.Root, preview);
        await using var source = new FolderAssetSource(directory.Root);
        var input = ModelWorkflow.CreateFileInput(source, directory.Root, model);
        var export = ModelWorkflow.CreateConversionRequest([input], Path.Combine(directory.Root, "out"),
            new ModelConvertOptions("blend"), null, null, options, token);
        var later = preview with
        {
            AnimationPath = catalog.CapturePath(Assert.Single(catalog.Find(true, "run", cancellationToken: token)), true)
        };
        Assert.NotEqual(preview, later);
        Assert.Equal(idle, preview.AnimationPath);
        Assert.Equal("./idle.gr2", export.AppOptions[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.False(preview.AnimateOwnAnimation);
        Assert.False(preview.ExplicitBindPose);
        Assert.Empty(GrannyConversionSelection.CapturePhysicalSelection(directory.Root, null, null));
        Assert.Equal("false", Assert.Single(GrannyConversionSelection.CapturePhysicalSelection(directory.Root, false, null)).Value);
        Assert.Equal("true", Assert.Single(GrannyConversionSelection.CapturePhysicalSelection(directory.Root, true, null)).Value);
    }

    /// <summary>A header-valid same-generation file without usable clips cannot replace the previous selection, scene or export options.</summary>
    /// <returns>Completion after actual Granny model preparation and reader rejection.</returns>
    [Fact]
    public async Task RejectedSameGenerationChoiceLeavesPreparedSelectionUnchanged()
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var token = TestContext.Current.CancellationToken;
        var model = Path.Combine(directory.Root, "actor.gr2");
        var idle = Path.Combine(directory.Root, "idle.gr2");
        var rejected = Path.Combine(directory.Root, "no-clips.gr2");
        var modelBytes = GrannyModelSourceFixture.Encode(Gr2BindShearFixture.Create(true, Matrix4x4.Identity));
        await File.WriteAllBytesAsync(model, modelBytes, token);
        await File.WriteAllBytesAsync(idle, Gr2RootPlacementFixture.Create(), token);
        await File.WriteAllBytesAsync(rejected, modelBytes, token);
        Assert.True(GrannyModelLoader.Inspect(rejected, token).IsGranny2);
        var request = new ModelPreviewRequest(ModelSource.Granny2, model, "actor", AnimationPath: idle);
        var previous = await ModelAnimationPreparation.CreateAsync(request, directory.Root, null, false, token);
        var selected = request;
        var presented = previous.Model;
        var export = GrannyConversionSelection.CapturePhysicalSelection(directory.Root, selected);
        var previousExport = export;
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            var candidate = request with { AnimationPath = rejected };
            var prepared = await ModelAnimationPreparation.CreateAsync(candidate, directory.Root, null, false, token);
            selected = candidate;
            presented = prepared.Model;
            export = GrannyConversionSelection.CapturePhysicalSelection(directory.Root, candidate);
        });
        Assert.Same(request, selected);
        Assert.Same(previous.Model, presented);
        Assert.Same(previousExport, export);
        Assert.Equal("./idle.gr2", export[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Single(Assert.IsType<ModelDocument>(presented.SharedScene).Animations);
        // Presentation consumes this source-independent result, not another parse after committing the choice.
        File.Delete(model);
        File.Delete(idle);
        var scene = Assert.IsType<ModelDocument>(presented.SharedScene);
        var evaluator = ScenePoseEvaluator.CreateSourceSpace(scene, token);
        var pose = evaluator.CreateWorkspace(scene.DefaultSceneIndex, token);
        evaluator.EvaluateClip(pose, 0, 1, token);
        Assert.NotEmpty(pose.GetWorldPositions(0).ToArray());
    }

    /// <summary>Cancellation during an exact retained clip read retires its streams and never publishes over the valid preparation.</summary>
    /// <returns>Completion after the existing retained reader unwinds and the borrowed source remains usable.</returns>
    [Fact]
    public async Task CanceledRetainedChoiceReleasesReadersAndPreservesPreviousPreparation()
    {
        await using var source = new ArchiveModelTestSource();
        var model = source.Add("", "actor.gr2", GrannyModelSourceFixture.Encode(Gr2BindShearFixture.Create(true, Matrix4x4.Identity)));
        var idle = source.Add("", "idle.gr2", Gr2RootPlacementFixture.Create());
        var next = source.Add("", "next.gr2", Gr2RootPlacementFixture.Create());
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var token = TestContext.Current.CancellationToken;
        var request = new ModelPreviewRequest(ModelSource.Granny2, "actor.gr2", "actor", AnimationPath: "idle.gr2");
        var oldOptions = ArchiveModelAnimationOptions.FromSource(catalog, idle.Reference, token);
        var previous = await ModelAnimationPreparation.CreateAsync(request, null,
            new ArchiveModelPreviewRequest(catalog, model.Reference, readerOptions: oldOptions), false, token);
        var presented = previous;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        source.OnOpened = reference =>
        {
            if (reference == next.Reference)
            {
                cancellation.Cancel();
            }
        };
        var nextOptions = ArchiveModelAnimationOptions.FromSource(catalog, next.Reference, token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            presented = await ModelAnimationPreparation.CreateAsync(request with { AnimationPath = "next.gr2" }, null,
                new ArchiveModelPreviewRequest(catalog, model.Reference, readerOptions: nextOptions), false, cancellation.Token);
        });
        Assert.Same(previous, presented);
        Assert.Equal("./idle.gr2", presented.ReaderOptions![GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal(0, source.ActiveStreams);
        Assert.False(source.Disposed);
        Assert.Single(Assert.IsType<ModelDocument>(presented.Model.SharedScene).Animations);
    }

}
