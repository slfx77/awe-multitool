// SPDX-License-Identifier: 0BSD
using System.Numerics;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Formats.Granny;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Inspection;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh.Sources;

/// <summary>Exercises original Granny 2 outfit bytes through production selection and shared executable lifetimes.</summary>
public sealed class BfbbOutfitModelSourceTests
{
    /// <summary>Duplicate archive paths require a precise choice, and the unchosen malformed occurrence stays unopened.</summary>
    /// <param name="selectedOccurrence">The exact token whose original bytes must supply the outfit.</param>
    [Theory]
    [InlineData("first")]
    [InlineData("second")]
    public async Task ExactDuplicateOccurrenceComposesOnlyTheSelectedOutfit(string selectedOccurrence)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new BfbbOutfitTestSource();
        var body = source.Add("models/body.gr2", ModelBytes(), "body");
        var selected = source.Add("outfits/coat.gr2", ModelBytes(), selectedOccurrence);
        var rejected = source.Add("outfits/coat.gr2", [0xff], selectedOccurrence == "first" ? "second" : "first");
        var input = Input(source, body);
        var request = ModelWorkflow.CreateInspectionRequest(input, .01,
            readerOptions: Options("./outfits/coat.gr2", selectedOccurrence), cancellationToken: token);

        var result = await Operation().ExecuteAsync(request, token);

        Assert.True(result.Status == ModelInfoStatus.Completed, result.Reason);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("awt.bfbb.appearance", result.Document!.Format);
        Assert.Equal(6, result.Document.Vertices);
        const string identityPrefix = "explicit-bfbb-outfit:";
        var appearanceIdentity = Assert.IsType<string>(result.Document.SourceIdentity);
        Assert.StartsWith(identityPrefix, appearanceIdentity);
        using (var identity = JsonDocument.Parse(appearanceIdentity[identityPrefix.Length..]))
        {
            Assert.Equal(body.Reference.SourceId, identity.RootElement.GetProperty("baseSource").GetString());
            Assert.Equal(body.Reference.Path, identity.RootElement.GetProperty("basePath").GetString());
            Assert.Equal(body.Reference.OccurrenceId, identity.RootElement.GetProperty("baseOccurrence").GetString());
            Assert.Equal(selected.Reference.SourceId, identity.RootElement.GetProperty("outfitSource").GetString());
            Assert.Equal(selected.Reference.Path, identity.RootElement.GetProperty("outfitPath").GetString());
            Assert.Equal(selectedOccurrence, identity.RootElement.GetProperty("outfitOccurrence").GetString());
        }
        Assert.Equal(body.Reference, result.Coverage!.Source);
        Assert.Equal(1, source.Opened.Count(item => item.Reference == selected.Reference));
        Assert.DoesNotContain(source.Opened, item => item.Reference == rejected.Reference);
        Assert.All(source.Opened, item => Assert.True(item.Stream.Disposed));
        Assert.False(source.Disposed);
        Assert.Null(result.CleanupFailure);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
    }

    /// <summary>Missing, ambiguous, self-referential and orphan selections fail without opening an outfit payload.</summary>
    /// <param name="selection">The unsupported exact-occurrence selection supplied to the production reader.</param>
    [Theory]
    [InlineData("ambiguous")]
    [InlineData("missing-occurrence")]
    [InlineData("same-occurrence")]
    [InlineData("orphan")]
    [InlineData("empty")]
    public async Task InvalidSelectionDoesNotOpenAnyCompanion(string selection)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new BfbbOutfitTestSource();
        var body = source.Add("models/body.gr2", ModelBytes(), "body");
        source.Add("outfits/coat.gr2", [0xff], "first");
        source.Add("outfits/coat.gr2", [0xfe], "second");
        var options = selection switch
        {
            "missing-occurrence" => Options("./outfits/coat.gr2", "missing"),
            "same-occurrence" => Options("./models/body.gr2", "body"),
            "orphan" => new Dictionary<string, string> { [GrannyModelSourceOptions.BfbbOutfitOccurrenceOption] = "first" },
            "empty" => Options(" ", null),
            _ => Options("./outfits/coat.gr2", null)
        };
        var request = ModelWorkflow.CreateInspectionRequest(Input(source, body), .01,
            readerOptions: options, cancellationToken: token);

        var result = await Operation().ExecuteAsync(request, token);

        Assert.Equal(ModelInfoStatus.Failed, result.Status);
        Assert.Equal(1, result.ExitCode);
        Assert.NotEmpty(Assert.IsType<string>(result.Reason));
        Assert.Null(result.Document);
        Assert.All(source.Opened, item => Assert.Equal(body.Reference, item.Reference));
        Assert.All(source.Opened, item => Assert.True(item.Stream.Disposed));
        Assert.False(source.Disposed);
        Assert.Null(result.UnretiredInput);
        Assert.Null(result.UnretiredCache);
        Assert.Null(result.CleanupFailure);
    }

    /// <summary>A failed child disposal remains reachable through the ordinary operation cache and retires on retry.</summary>
    /// <param name="failRead">Whether a primary child read error must survive the independent cleanup failure.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChildRetirementFailurePreservesOriginalFailureAndRetryOwnership(bool failRead)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new BfbbOutfitTestSource();
        var body = source.Add("models/body.gr2", ModelBytes(), "body");
        var outfit = source.Add("outfits/coat.gr2", ModelBytes(), "chosen");
        source.FailDisposalOf = outfit.Reference;
        if (failRead)
        {
            source.FailReadOf = outfit.Reference;
            source.ReadFailure = new IOException("outfit read failed");
        }
        var request = ModelWorkflow.CreateInspectionRequest(Input(source, body), .01,
            readerOptions: Options("./outfits/coat.gr2", "chosen"), cancellationToken: token);

        var result = await Operation().ExecuteAsync(request, token);
        var cache = Assert.IsType<AseModelReadCache>(result.UnretiredCache);
        try
        {
            Assert.Equal(failRead ? ModelInfoStatus.Failed : ModelInfoStatus.Completed, result.Status);
            Assert.Equal(1, result.ExitCode);
            if (failRead) Assert.Equal("outfit read failed", result.Reason);
            else Assert.Null(result.Reason);
            Assert.Contains("outfit disposal failed", Assert.IsType<string>(result.CleanupFailure));
            Assert.Null(result.UnretiredInput);
            var child = Assert.Single(source.Opened, item => item.Reference == outfit.Reference).Stream;
            Assert.False(child.Disposed);
            Assert.True(child.CanRead);
            Assert.Equal(1, child.DisposalAttempts);
            Assert.All(source.Opened.Where(item => item.Reference == body.Reference), item => Assert.True(item.Stream.Disposed));
            Assert.False(source.Disposed);

            await cache.DisposeAsync();

            Assert.True(child.Disposed);
            Assert.Equal(2, child.DisposalAttempts);
            await cache.DisposeAsync();
            Assert.Equal(2, child.DisposalAttempts);
            Assert.False(source.Disposed);
        }
        finally
        {
            await cache.DisposeAsync();
        }
    }

    /// <summary>Independent child source coverage survives composition without changing the base census denominator.</summary>
    [Fact]
    public async Task ComposedReadRetainsIndependentOutfitCoverageAndOriginalBytes()
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new BfbbOutfitTestSource();
        var bytes = ModelBytes();
        var body = source.Add("models/body.gr2", bytes, "body");
        var outfit = source.Add("outfits/coat.gr2", bytes, "chosen");
        var item = new ModelSourceItem(source, body);
        var lifetime = new ModelReadLifetime();
        try
        {
            var options = Options("./outfits/coat.gr2", "chosen");
            options[AseModelUnits.OptionName] = ".01";
            var read = await lifetime.ReadAsync(item, new Gr2ModelSourceReader(), static () => new AseModelReadCache(),
                static _ => true, ModelNativeDetail.Full, options, null, ModelReadPurpose.Inspection, token);
            Assert.Equal(body.Reference, read.Coverage.Source);
            var sidecar = Assert.Single(read.Document.NativeStates, state => state.Kind == "awt.bfbb.outfit-coverage");
            using var json = JsonDocument.Parse(sidecar.PayloadJson);
            Assert.Equal(outfit.Reference.OccurrenceId, json.RootElement.GetProperty("occurrence").GetString());
            Assert.Equal(outfit.Reference.Path, json.RootElement.GetProperty("path").GetString());
            Assert.Equal(outfit.Reference, sidecar.SourceLocation!.AssetReference);
            Assert.Equal(read.Coverage.TotalCount, json.RootElement.GetProperty("elements").GetArrayLength());
            Assert.Equal(read.Coverage.Classifications.Count, json.RootElement.GetProperty("classifications").GetArrayLength());
            var originals = read.Document.NativeStates.Where(state => state.Kind == "awt.granny.raw").ToArray();
            Assert.Equal(2, originals.Length);
            Assert.Contains(originals, state => state.SourceLocation?.AssetReference == body.Reference);
            Assert.Contains(originals, state => state.SourceLocation?.AssetReference == outfit.Reference);
            Assert.All(originals, state => Assert.Equal(bytes, state.CopyRawContent()));
            Assert.False(source.Disposed);
        }
        finally
        {
            await lifetime.RetireAsync();
        }
        Assert.Null(lifetime.UnretiredInput);
        Assert.Null(lifetime.UnretiredCache);
        Assert.Null(lifetime.CleanupFailure);
        Assert.All(source.Opened, item => Assert.True(item.Stream.Disposed));
    }

    /// <summary>Diagnostic reference text collisions do not alias two different selected appearances.</summary>
    [Fact]
    public async Task DiagnosticReferenceCollisionDoesNotAliasAppearanceIdentity()
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new BfbbOutfitTestSource();
        var body = source.Add("models/body.gr2", ModelBytes(), "body");
        var exact = source.Add("outfits/coat.gr2", ModelBytes(), "chosen");
        var pathOnly = source.Add("outfits/coat.gr2, OccurrenceId = chosen", ModelBytes());
        Assert.NotEqual(exact.Reference, pathOnly.Reference);
        Assert.Equal(exact.Reference.ToString(), pathOnly.Reference.ToString());
        var first = await Operation().ExecuteAsync(ModelWorkflow.CreateInspectionRequest(Input(source, body), .01,
            readerOptions: Options("./" + exact.Reference.Path, exact.Reference.OccurrenceId), cancellationToken: token), token);
        var second = await Operation().ExecuteAsync(ModelWorkflow.CreateInspectionRequest(Input(source, body), .01,
            readerOptions: Options("./" + pathOnly.Reference.Path, null), cancellationToken: token), token);

        Assert.True(first.Status == ModelInfoStatus.Completed, first.Reason);
        Assert.True(second.Status == ModelInfoStatus.Completed, second.Reason);
        Assert.Equal(0, first.ExitCode);
        Assert.Equal(0, second.ExitCode);
        Assert.NotEqual(first.Document!.SourceIdentity, second.Document!.SourceIdentity);
        Assert.Equal(body.Reference, first.Coverage!.Source);
        Assert.Equal(body.Reference, second.Coverage!.Source);
        Assert.All(source.Opened, item => Assert.True(item.Stream.Disposed));
        Assert.False(source.Disposed);
    }

    /// <summary>Serializes a complete small original-layout rig, topology and three vertices using existing fixtures.</summary>
    internal static byte[] ModelBytes() => GrannyModelSourceFixture.Encode(
        Gr2BindShearFixture.Create(true, Matrix4x4.Identity, includeEmptyTextures: true));

    /// <summary>Maps virtual input metadata to an unused repository-local physical identity without creating a file.</summary>
    internal static ModelInputItem Input(BfbbOutfitTestSource source, Slfx77.Multitool.Core.Assets.AssetEntry entry) =>
        ModelInputItem.File(new ModelSourceItem(source, entry), Path.GetFullPath(Path.Combine("TestOutput", "bfbb-outfit", "body.gr2")));

    /// <summary>Captures the explicit original path and optional exact occurrence under production option names.</summary>
    internal static Dictionary<string, string> Options(string path, string? occurrence)
    {
        var result = new Dictionary<string, string> { [GrannyModelSourceOptions.BfbbOutfitSourceOption] = path };
        if (occurrence is not null) result.Add(GrannyModelSourceOptions.BfbbOutfitOccurrenceOption, occurrence);
        return result;
    }

    /// <summary>Runs the actual registered reader under an explicit ample synthetic observation, with no writer or tool.</summary>
    internal static ModelInfoOperation Operation() => new(ModelWorkflow.CreateReaders(), new ModelWriterRegistry([]),
        new ModelMemoryGate(static () => new ModelMemorySample(64L * 1024 * 1024 * 1024)));
}
