// SPDX-License-Identifier: 0BSD
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using AweMultitool.Core.Formats.Mesh.Conversion;

namespace AweMultitool.Tests.Core.Formats.Granny;

/// <summary>Checks exact typed material retention without assigning engine semantics to source field names.</summary>
public sealed class Gr2MaterialGraphTests
{
    /// <summary>Retains scalar types and bits, null strings and texture identity without reading the texture's invalid image array.</summary>
    [Fact]
    public void TypedMaterialRetainsFieldsAndTextureIdentityWithoutPreparation()
    {
        var fixture = Gr2MaterialGraphFixture.Material();
        var graph = Gr2MaterialGraph.Read(fixture.Root, TestContext.Current.CancellationToken);
        Assert.Equal(1, graph["schemaVersion"]!.GetValue<int>());
        Assert.Equal(0, graph["rootObject"]!.GetValue<int>());
        Assert.False(string.IsNullOrWhiteSpace(graph["interpretation"]!.GetValue<string>()));
        var root = Objects(graph)[0]!.AsObject();
        AssertAddress(root["address"], 1024);
        AssertAddress(root["typeAddress"], 0);
        var name = First(Member(root, "Name"));
        Assert.Equal("same material", name["value"]!.GetValue<string>());
        AssertAddress(name["address"], fixture.Root.Tree.File.ReadPointer(fixture.Root["Name"].Address)!.Value.Offset);

        var extension = Target(graph, First(Member(root, "ExtendedData")));
        AssertAddress(extension["typeAddress"], 512);
        var alpha = Member(extension, "AlphaTestEnable");
        Assert.Equal(0, alpha["ordinal"]!.GetValue<int>());
        Assert.Equal((int)Gr2MemberType.Int32, alpha["type"]!.GetValue<int>());
        Assert.Equal("Int32", alpha["typeName"]!.GetValue<string>());
        Assert.Equal(0, alpha["arrayWidth"]!.GetValue<int>());
        Assert.Equal(1, alpha["elementCount"]!.GetValue<int>());
        AssertAddress(alpha["definitionAddress"], 512);
        AssertAddress(alpha["address"], 1152);
        Assert.Null(alpha["referenceTypeAddress"]);
        Assert.Equal("01000000", First(alpha)["rawBytes"]!.GetValue<string>());
        Assert.Equal(1, First(alpha)["value"]!.GetValue<int>());
        Assert.Equal(128, First(Member(extension, "AlphaRef"))["value"]!.GetValue<int>());
        Assert.Equal(-2, First(Member(extension, "CullMode"))["value"]!.GetValue<int>());
        Assert.Equal("00000080", First(Member(extension, "SignedZero"))["rawBytes"]!.GetValue<string>());
        var nan = First(Member(extension, "NotANumber"));
        Assert.Equal("4523C17F", nan["rawBytes"]!.GetValue<string>());
        Assert.Null(nan["value"]);
        var nullName = First(Member(extension, "NullLabel"));
        Assert.True(nullName.ContainsKey("address"));
        Assert.True(nullName.ContainsKey("value"));
        Assert.Null(nullName["address"]);
        Assert.Null(nullName["value"]);

        var texture = First(Member(root, "Texture"));
        Assert.Equal("texture-reference", texture["retention"]!.GetValue<string>());
        AssertAddress(texture["address"], 1200);
        AssertAddress(texture["typeAddress"], 800);
        Assert.DoesNotContain(Objects(graph), obj => obj!["address"]!["offset"]!.GetValue<int>() == 1200);
        Assert.False(graph.ContainsKey("renderState"));
        Assert.False(graph.ContainsKey("alphaMode"));
    }

    /// <summary>Preserves both map occurrences, distinct same-name materials and a stable cycle back to the original root.</summary>
    [Fact]
    public void OrderedMapsRetainSharedReferencesAndCycles()
    {
        var graph = Gr2MaterialGraph.Read(Gr2MaterialGraphFixture.Material().Root, TestContext.Current.CancellationToken);
        var root = Objects(graph)[0]!.AsObject();
        var maps = Member(root, "Maps")["values"]![0]!.AsArray();
        Assert.Equal(2, maps.Count);
        var diffuse = Target(graph, maps[0]!.AsObject());
        var opacity = Target(graph, maps[1]!.AsObject());
        Assert.Equal("Diffuse Color", First(Member(diffuse, "Usage"))["value"]!.GetValue<string>());
        Assert.Equal("Opacity", First(Member(opacity, "Usage"))["value"]!.GetValue<string>());
        var firstMap = First(Member(diffuse, "Map"));
        var secondMap = First(Member(opacity, "Map"));
        Assert.Equal(firstMap["objectOrdinal"]!.GetValue<int>(), secondMap["objectOrdinal"]!.GetValue<int>());
        var nested = Target(graph, firstMap);
        Assert.NotEqual(root["objectOrdinal"]!.GetValue<int>(), nested["objectOrdinal"]!.GetValue<int>());
        Assert.Equal(First(Member(root, "Name"))["value"]!.GetValue<string>(),
            First(Member(nested, "Name"))["value"]!.GetValue<string>());
        AssertAddress(nested["address"], 1088);
        var nestedMaps = Member(nested, "Maps")["values"]![0]!.AsArray();
        var backMap = Target(graph, Assert.Single(nestedMaps)!.AsObject());
        Assert.Equal(0, First(Member(backMap, "Map"))["objectOrdinal"]!.GetValue<int>());
        Assert.Equal(6, Objects(graph).Count);
    }

    /// <summary>A custom field named Texture remains traversable, and the same source address with different schemas stays distinct.</summary>
    [Fact]
    public void CustomTextureReferenceRetainsBothTypedInterpretations()
    {
        var graph = Gr2MaterialGraph.Read(Gr2MaterialGraphFixture.TypeAliases().Root, TestContext.Current.CancellationToken);
        var root = Objects(graph)[0]!.AsObject();
        var signed = Target(graph, First(Member(root, "Texture")));
        var unsigned = Target(graph, First(Member(root, "Unsigned")));
        Assert.NotEqual(signed["objectOrdinal"]!.GetValue<int>(), unsigned["objectOrdinal"]!.GetValue<int>());
        AssertAddress(signed["address"], 1088);
        AssertAddress(unsigned["address"], 1088);
        AssertAddress(signed["typeAddress"], 256);
        AssertAddress(unsigned["typeAddress"], 512);
        Assert.Equal(-1, First(Member(signed, "Value"))["value"]!.GetValue<int>());
        Assert.Equal(uint.MaxValue, First(Member(unsigned, "Value"))["value"]!.GetValue<uint>());
        Assert.Equal("FFFFFFFF", First(Member(signed, "Value"))["rawBytes"]!.GetValue<string>());
        Assert.Equal(3, Objects(graph).Count);
    }

    /// <summary>The real material collector publishes retained source fields without changing an untextured material's preparation policy.</summary>
    [Fact]
    public void InspectionPublishesGraphWithoutInventingRenderState()
    {
        var root = Gr2MaterialGraphFixture.Material().Root;
        var inspection = new Gr2MaterialInspection(null, "fixture:material/occurrence:7", TestContext.Current.CancellationToken);
        inspection.AddMaterial(0, root.Address, "same", null, root);
        inspection.CompleteWrap([new RenderMaterial { Name = "same", RepeatTexture = true }]);
        var material = Assert.Single(inspection.Materials);
        Assert.Null(material.Source);
        Assert.Null(material.Texture);
        Assert.Empty(inspection.Images);
        var state = Assert.Single(inspection.NativeStates);
        Assert.Equal("awt.gr2.material-input", state.Kind);
        var payload = JsonNode.Parse(state.PayloadJson)!.AsObject();
        AssertAddress(payload["materialAddress"], 1024);
        Assert.True(payload["derivedRepeatTexture"]!.GetValue<bool>());
        var graph = payload["sourceGraph"]!.AsObject();
        var source = Objects(graph)[0]!.AsObject();
        var extension = Target(graph, First(Member(source, "ExtendedData")));
        Assert.Equal(1, First(Member(extension, "AlphaTestEnable"))["value"]!.GetValue<int>());
    }

    /// <summary>Completed JSON owns its scalar data rather than observing subsequent changes to borrowed source bytes.</summary>
    [Fact]
    public void CompletedGraphDoesNotRetainMutableSourceViews()
    {
        var fixture = Gr2MaterialGraphFixture.Material();
        var graph = Gr2MaterialGraph.Read(fixture.Root, TestContext.Current.CancellationToken);
        var before = graph.ToJsonString();
        fixture.ChangeAlphaTest(42);
        Assert.Equal(42, fixture.Root["ExtendedData"].ReadObject()!["AlphaTestEnable"].ReadInt32());
        Assert.Equal(before, graph.ToJsonString());
        var replacement = Gr2MaterialGraph.Read(fixture.Root, TestContext.Current.CancellationToken);
        var root = Objects(replacement)[0]!.AsObject();
        Assert.Equal(42, First(Member(Target(replacement, First(Member(root, "ExtendedData"))), "AlphaTestEnable"))["value"]!.GetValue<int>());
    }

    /// <summary>A canceled caller receives cancellation before any material graph is returned.</summary>
    [Fact]
    public void PreCanceledReadPreservesCancellationIdentity()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var root = Gr2MaterialGraphFixture.Material().Root;
        Assert.Equal(cancellation.Token,
            Assert.Throws<OperationCanceledException>(() => Gr2MaterialGraph.Read(root, cancellation.Token)).CancellationToken);
    }

    /// <summary>A long reference chain is bounded by distinct object identities without recursive traversal.</summary>
    [Fact]
    public void DistinctObjectsCannotExceedGraphBudget()
    {
        var root = Gr2MaterialGraphFixture.Chain(Gr2MaterialGraph.MaximumObjects + 1).Root;
        Assert.Throws<NotSupportedException>(() => Gr2MaterialGraph.Read(root, TestContext.Current.CancellationToken));
    }

    /// <summary>Both fixed scalar elements and repeated null reference occurrences consume the retained-value budget.</summary>
    /// <param name="references">Whether the oversized payload contains reference array occurrences.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScalarAndReferenceOccurrencesCannotExceedValueBudget(bool references)
    {
        var root = Gr2MaterialGraphFixture.Values(Gr2MaterialGraph.MaximumValues + 1, references).Root;
        Assert.Throws<NotSupportedException>(() => Gr2MaterialGraph.Read(root, TestContext.Current.CancellationToken));
    }

    /// <summary>Retained string bytes are bounded independently of graph object and member counts.</summary>
    [Fact]
    public void StringPayloadCannotExceedByteBudget()
    {
        var root = Gr2MaterialGraphFixture.LongString(Gr2MaterialGraph.MaximumStringBytes + 1).Root;
        Assert.Throws<NotSupportedException>(() => Gr2MaterialGraph.Read(root, TestContext.Current.CancellationToken));
    }

    /// <summary>Returns original-order retained graph objects.</summary>
    /// <param name="graph">The completed graph snapshot.</param><returns>The object table.</returns>
    private static JsonArray Objects(JsonObject graph) => graph["objects"]!.AsArray();

    /// <summary>Finds one uniquely named field within a specific source object, without merging graph identities.</summary>
    /// <param name="obj">The owning retained object.</param><param name="name">The expected fixture member name.</param>
    /// <returns>The unique member row.</returns>
    private static JsonObject Member(JsonObject obj, string name) =>
        Assert.Single(obj["members"]!.AsArray(), member => member!["name"]!.GetValue<string>() == name)!.AsObject();

    /// <summary>Returns the sole fixed element value of a scalar or reference fixture member.</summary>
    /// <param name="member">The original member row.</param><returns>The scalar or reference payload.</returns>
    private static JsonObject First(JsonObject member) => Assert.Single(member["values"]!.AsArray())!.AsObject();

    /// <summary>Resolves a retained reference by stable object ordinal.</summary>
    /// <param name="graph">The complete object table owner.</param><param name="reference">The retained source reference.</param>
    /// <returns>The referenced object row.</returns>
    private static JsonObject Target(JsonObject graph, JsonObject reference) =>
        Objects(graph)[reference["objectOrdinal"]!.GetValue<int>()]!.AsObject();

    /// <summary>Checks original section and byte offset without interpreting display names as source identity.</summary>
    /// <param name="address">The retained address payload.</param><param name="offset">The fixture's original offset.</param>
    private static void AssertAddress(JsonNode? address, int offset)
    {
        Assert.NotNull(address);
        Assert.Equal(0, address["section"]!.GetValue<int>());
        Assert.Equal(offset, address["offset"]!.GetValue<int>());
    }
}
