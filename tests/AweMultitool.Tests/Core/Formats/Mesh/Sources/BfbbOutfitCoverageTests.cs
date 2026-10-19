// SPDX-License-Identifier: 0BSD
using System.Globalization;
using System.Text.Json;
using AweMultitool.Core.Formats.Mesh.Sources;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh.Sources;

/// <summary>Checks complete outfit coverage serialization against independent JSON readback and the native-state boundary.</summary>
public sealed class BfbbOutfitCoverageTests
{
    /// <summary>Escaped original strings, nulls, all dispositions and independent classification ordering survive verbatim.</summary>
    /// <param name="hasOccurrence">Whether the exact source occurrence is present or explicitly null.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EscapedCoverageRoundTripsCompleteRowsAndNullableValues(bool hasOccurrence)
    {
        var reference = new AssetReference("source\"<&\u00e9", "models/coat-\u96ea.gr2",
            hasOccurrence ? "entry\"\\\u03bb" : null);
        const string evidence = "Original \"table\" <& \\ \u00e9 \u96ea \n \u0000";
        ModelSourceElement[] elements =
        [new("mesh:\"\\\u00e9", "original-\u03bb"), new("typed:1", "geometry"), new("missing:2", "opaque")];
        ModelSourceClassification[] rows =
        [new("typed:1", ModelSourceCoverageKind.Typed),
            new("missing:2", ModelSourceCoverageKind.Dropped, "Unavailable <&\"\\\n\u96ea"),
            new("mesh:\"\\\u00e9", ModelSourceCoverageKind.NativeOnly, "Retained \u00e9\u03bb")];
        var coverage = new ModelSourceCoverage(reference, evidence, elements, rows, TestContext.Current.CancellationToken);

        var payload = BfbbOutfitCoverage.Serialize(coverage, TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        Assert.Equal(reference.SourceId, root.GetProperty("sourceId").GetString());
        Assert.Equal(reference.Path, root.GetProperty("path").GetString());
        Assert.Equal(reference.OccurrenceId, root.GetProperty("occurrence").GetString());
        Assert.Equal(evidence, root.GetProperty("censusEvidence").GetString());
        var actualElements = root.GetProperty("elements");
        var actualRows = root.GetProperty("classifications");
        Assert.Equal(elements.Length, actualElements.GetArrayLength());
        Assert.Equal(rows.Length, actualRows.GetArrayLength());
        for (var index = 0; index < elements.Length; index++)
        {
            Assert.Equal(elements[index].Identity, actualElements[index].GetProperty("identity").GetString());
            Assert.Equal(elements[index].Kind, actualElements[index].GetProperty("kind").GetString());
            Assert.Equal(rows[index].ElementIdentity, actualRows[index].GetProperty("identity").GetString());
            Assert.Equal(rows[index].Kind.ToString(), actualRows[index].GetProperty("kind").GetString());
            Assert.Equal(rows[index].Reason, actualRows[index].GetProperty("reason").GetString());
        }
        Assert.Equal(JsonValueKind.Null, actualRows[0].GetProperty("reason").ValueKind);
        Assert.Equal(hasOccurrence ? JsonValueKind.String : JsonValueKind.Null, root.GetProperty("occurrence").ValueKind);
    }

    /// <summary>A large genuinely fitting ASCII census is admitted, including the exact inclusive native-state boundary.</summary>
    [Fact]
    public void LargeAsciiCoverageAndExactBoundaryFitWithoutSixfoldOverestimate()
    {
        var token = TestContext.Current.CancellationToken;
        var coverage = LargeCoverage(200);
        Assert.True(6L * 4096 * coverage.TotalCount > SceneNativeState.MaximumPayloadCharacters);

        var payload = BfbbOutfitCoverage.Serialize(coverage, token);

        Assert.InRange(payload.Length, 800_000, SceneNativeState.MaximumPayloadCharacters);
        using (var document = JsonDocument.Parse(payload))
        {
            Assert.Equal(200, document.RootElement.GetProperty("elements").GetArrayLength());
            var rows = document.RootElement.GetProperty("classifications");
            Assert.Equal(200, rows.GetArrayLength());
            for (var index = 0; index < rows.GetArrayLength(); index++)
                Assert.Equal(coverage.Classifications[index].Reason, rows[index].GetProperty("reason").GetString());
        }
        var sourceLength = SceneNativeState.MaximumPayloadCharacters - payload.Length + coverage.Source.SourceId.Length;
        var exact = WithSource(coverage, new string('s', sourceLength));

        var exactPayload = BfbbOutfitCoverage.Serialize(exact, token);

        Assert.Equal(SceneNativeState.MaximumPayloadCharacters, exactPayload.Length);
        var state = new SceneNativeState(new SceneElementRef(SceneElementKind.Document),
            "awt.bfbb.outfit-coverage", 1, exactPayload);
        Assert.Equal(exactPayload, state.PayloadJson);
        var oneOver = WithSource(coverage, new string('s', sourceLength + 1));
        Assert.Throws<NotSupportedException>(() => BfbbOutfitCoverage.Serialize(oneOver, token));
    }

    /// <summary>Raw strings, escaping expansion and aggregate rows each refuse before constructing an oversized coverage DOM.</summary>
    /// <param name="cause">The distinct source of output-size excess.</param>
    [Theory]
    [InlineData("raw-token")]
    [InlineData("escaped-token")]
    [InlineData("rows")]
    public void CompleteCoverageAboveBudgetIsExplicitlyRefused(string cause)
    {
        var coverage = cause switch
        {
            "raw-token" => WithSource(LargeCoverage(1), new string('s', SceneNativeState.MaximumPayloadCharacters + 1)),
            "escaped-token" => WithSource(LargeCoverage(1), new string('\u00e9', SceneNativeState.MaximumPayloadCharacters / 6 + 1)),
            _ => LargeCoverage(256)
        };

        var error = Assert.Throws<NotSupportedException>(() =>
            BfbbOutfitCoverage.Serialize(coverage, TestContext.Current.CancellationToken));

        Assert.Contains("native-state JSON text budget", error.Message);
        Assert.Contains("no census rows were discarded", error.Message);
        Assert.Equal(cause == "rows" ? 256 : 1, coverage.Elements.Count);
        Assert.Equal(coverage.Elements.Count, coverage.Classifications.Count);
    }

    /// <summary>An empty independent census still preserves evidence and both complete empty arrays.</summary>
    [Fact]
    public void EmptyCensusRetainsExplicitArraysAndEvidence()
    {
        var coverage = new ModelSourceCoverage(new AssetReference("original", "coat.gr2"), "No declared elements", [], [],
            TestContext.Current.CancellationToken);

        var payload = BfbbOutfitCoverage.Serialize(coverage, TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(payload);
        Assert.Equal("No declared elements", document.RootElement.GetProperty("censusEvidence").GetString());
        Assert.Equal(0, document.RootElement.GetProperty("elements").GetArrayLength());
        Assert.Equal(0, document.RootElement.GetProperty("classifications").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("occurrence").ValueKind);
    }

    /// <summary>Cancellation preserves its exact token and publishes no replacement or partial coverage string.</summary>
    [Fact]
    public void PreCanceledCoveragePreservesExactToken()
    {
        var coverage = LargeCoverage(1);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();

        var error = Assert.Throws<OperationCanceledException>(() => BfbbOutfitCoverage.Serialize(coverage, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(1, coverage.TotalCount);
        Assert.Equal(4096, coverage.Classifications[0].Reason!.Length);
    }

    /// <summary>Builds a bounded ASCII census with full-length reasons shared immutably across distinct original identities.</summary>
    private static ModelSourceCoverage LargeCoverage(int count)
    {
        var elements = new ModelSourceElement[count];
        var rows = new ModelSourceClassification[count];
        var reason = new string('x', 4096);
        for (var index = 0; index < count; index++)
        {
            var identity = "block:" + index.ToString(CultureInfo.InvariantCulture);
            elements[index] = new ModelSourceElement(identity, "original-layout");
            rows[index] = new ModelSourceClassification(identity, ModelSourceCoverageKind.NativeOnly, reason);
        }
        return new ModelSourceCoverage(new AssetReference("original", "coat.gr2", "chosen"), "Complete original census",
            elements, rows, TestContext.Current.CancellationToken);
    }

    /// <summary>Changes only the original source ID while preserving independently authored rows and evidence.</summary>
    private static ModelSourceCoverage WithSource(ModelSourceCoverage coverage, string sourceId) =>
        new(new AssetReference(sourceId, coverage.Source.Path, coverage.Source.OccurrenceId), coverage.CensusEvidence,
            coverage.Elements, coverage.Classifications, TestContext.Current.CancellationToken);
}
