using System.Collections;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.Operations;

/// <summary>Preserves entity export bytes and completed destinations through staged publication.</summary>
public sealed class EntityRecordExportOperationTests
{
    /// <summary>Both operation entry points retain the established text or JSON representation without a UTF-8 BOM.</summary>
    /// <param name="asJson">Whether the output uses the established JSON property order and escaping.</param>
    /// <param name="asynchronous">Whether the operation runs through the asynchronous application entry point.</param>
    /// <returns>Completion after the published bytes match the independent legacy representation.</returns>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task LevelPublicationKeepsEstablishedBytes(bool asJson, bool asynchronous)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var level = Level([Entity("café <one>\t\"☃\"", [
            new Gen4Property("Caption", "first"),
            new Gen4Property("Between", "\r\n\t<&>"),
            new Gen4Property("Caption", "last café €"),
            new Gen4Property("caption", "distinct ‘q’")])]);
        var destination = Path.Combine(directory.Root, asJson ? "level.json" : "level.txt");
        var request = new EntityRecordExportRequest(level, destination, asJson);
        var expectedText = asJson ? EstablishedJson(level) :
            "# niveau é, version 260, 99 of 100 byte(s)\n" +
            "offset\tcode\tclass\tname\ttail\tanim\tprops\n" +
            "40\tSPRT\tCGAMEOBJECT_C2DSPRITE\tcafé <one>\t\"☃\"\t240\t2\t4\n";

        if (asynchronous)
            Assert.True(await new EntityRecordExportOperation().ExecuteAsync(request, token));
        else
            Assert.True(EntityRecordExportOperation.Execute(request, token));

        var published = await File.ReadAllBytesAsync(destination, token);
        Assert.Equal(Encoding.UTF8.GetBytes(expectedText), published);
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(directory.Root)));
        if (asJson)
        {
            using var document = JsonDocument.Parse(published);
            var properties = document.RootElement.GetProperty("objects")[0].GetProperty("properties");
            Assert.Equal(["Caption", "Between", "caption"],
                properties.EnumerateObject().Select(static property => property.Name));
            Assert.Equal("last café €", properties.GetProperty("Caption").GetString());
            Assert.Equal("distinct ‘q’", properties.GetProperty("caption").GetString());
        }
    }

    /// <summary>Definition resolution and script whitespace retain their original LF-terminated, BOM-free text outputs.</summary>
    /// <returns>Completion after both captured source kinds are published through the same operation.</returns>
    [Fact]
    public async Task DefinitionAndScriptKeepEstablishedText()
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var definition = DefFile.ParseText("Caption=first\r\nOther=one\r\ncaption=last café €\r\n", "entity.def");
        var script = Gen4ScriptFile.ParseText("\r\n  *start\r\n\tprint \"café €\"\r\n \t\r\nwait 1  ", "entity.txt");
        var definitionPath = Path.Combine(directory.Root, "entity.def.txt");
        var scriptPath = Path.Combine(directory.Root, "entity.script.txt");

        Assert.True(EntityRecordExportOperation.Execute(new EntityRecordExportRequest(definition, definitionPath), token));
        Assert.True(await new EntityRecordExportOperation().ExecuteAsync(new EntityRecordExportRequest(script, scriptPath), token));

        Assert.Equal(Encoding.UTF8.GetBytes("Caption=last café €\nOther=one\n"),
            await File.ReadAllBytesAsync(definitionPath, token));
        Assert.Equal(Encoding.UTF8.GetBytes("  *start\n\tprint \"café €\"\nwait 1  \n"),
            await File.ReadAllBytesAsync(scriptPath, token));
        Assert.Equal(2, Directory.GetFiles(directory.Root).Length);
    }

    /// <summary>Cancellation before publication leaves an existing destination and a not-yet-created output directory intact.</summary>
    /// <param name="asynchronous">Whether cancellation reaches the asynchronous or synchronous entry point.</param>
    /// <returns>Completion after both attempted destinations remain untouched.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreCancellationLeavesDestinationsUntouched(bool asynchronous)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var token = TestContext.Current.CancellationToken;
        var existing = Path.Combine(directory.Root, "existing.json");
        byte[] original = [0xef, 0xbb, 0xbf, 0x00, 0xff, 0x0a];
        await File.WriteAllBytesAsync(existing, original, token);
        var missingDirectory = Path.Combine(directory.Root, "missing");
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();

        foreach (var destination in new[] { existing, Path.Combine(missingDirectory, "new.json") })
        {
            var request = new EntityRecordExportRequest(Level([]), destination, asJson: true);
            if (asynchronous)
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    new EntityRecordExportOperation().ExecuteAsync(request, canceled.Token));
            else
                Assert.ThrowsAny<OperationCanceledException>(() => EntityRecordExportOperation.Execute(request, canceled.Token));
        }

        Assert.Equal(original, await File.ReadAllBytesAsync(existing, token));
        Assert.False(Directory.Exists(missingDirectory));
        Assert.Equal(existing, Assert.Single(Directory.GetFiles(directory.Root, "*", SearchOption.AllDirectories)));
    }

    /// <summary>An interrupted producer preserves its prior destination, earlier successful exports and staging-file cleanup.</summary>
    /// <param name="asJson">Whether interruption occurs during JSON or tabular text serialization.</param>
    /// <param name="cancel">Whether the producer cancels the operation instead of throwing a read failure.</param>
    /// <returns>Completion after the first row is produced but no incomplete replacement is published.</returns>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task InterruptedGenerationPreservesPriorAndEarlierOutputs(bool asJson, bool cancel)
    {
        using var directory = new ModelExportTestDirectory();
        var token = TestContext.Current.CancellationToken;
        var earlier = Path.Combine(directory.Root, "earlier.txt");
        var definition = DefFile.ParseText("Name=earlier café", "earlier.def");
        Assert.True(EntityRecordExportOperation.Execute(new EntityRecordExportRequest(definition, earlier), token));
        var destination = Path.Combine(directory.Root, asJson ? "existing.json" : "existing.txt");
        var original = Encoding.UTF8.GetBytes("previous completed output\n");
        await File.WriteAllBytesAsync(destination, original, token);
        using var interrupted = CancellationTokenSource.CreateLinkedTokenSource(token);
        var objects = new InterruptedObjects(Entity(new string('x', 70_000), []), () =>
        {
            if (cancel) interrupted.Cancel();
            else throw new IOException("Synthetic source failure after the first row.");
        });
        var request = new EntityRecordExportRequest(Level(objects), destination, asJson);

        if (cancel)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                new EntityRecordExportOperation().ExecuteAsync(request, interrupted.Token));
        else
            await Assert.ThrowsAsync<IOException>(() =>
                new EntityRecordExportOperation().ExecuteAsync(request, interrupted.Token));

        Assert.True(objects.InterruptionReached);
        Assert.Equal(original, await File.ReadAllBytesAsync(destination, token));
        Assert.Equal(Encoding.UTF8.GetBytes("Name=earlier café\n"), await File.ReadAllBytesAsync(earlier, token));
        Assert.Equal(new[] { destination, earlier }.Order(StringComparer.Ordinal),
            Directory.GetFiles(directory.Root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
    }

    /// <summary>Constructs a bounded captured document with an incomplete-read state and no walk-grid allocation.</summary>
    /// <param name="objects">The immutable or deliberately interrupted object producer.</param>
    /// <returns>A document carrying every required parsed-level field.</returns>
    private static LevelDocument Level(IReadOnlyList<LevelObject> objects) => new()
    {
        Name = "niveau é",
        Version = 260,
        Parameters = [],
        Objects = objects,
        WalkGrid = [],
        Length = 100,
        BytesConsumed = 99
    };

    /// <summary>Constructs an entity with stable source offsets and independently supplied metadata.</summary>
    /// <param name="name">The authored name, retained without TSV escaping.</param>
    /// <param name="properties">Ordered properties whose repeated keys exercise the JSON compatibility contract.</param>
    /// <returns>A captured entity whose numeric fields have simple, invariant decimal representations.</returns>
    private static LevelObject Entity(string name, IReadOnlyList<Gen4Property> properties) => new()
    {
        Code = "SPRT",
        ClassName = "CGAMEOBJECT_C2DSPRITE",
        Name = name,
        Offset = 40,
        TailLength = 240,
        AnimCount = 2,
        Properties = properties
    };

    /// <summary>Retains the previous command's JSON DOM serializer as an independent compatibility oracle.</summary>
    /// <param name="level">The captured document used by both serializers.</param>
    /// <returns>The original indented JSON with platform newlines, default escaping and last-wins duplicate properties.</returns>
    private static string EstablishedJson(LevelDocument level)
    {
        var objects = new JsonArray();
        foreach (var entity in level.Objects)
        {
            var properties = new JsonObject();
            foreach (var (key, value) in entity.Properties) properties[key] = value;
            objects.Add(new JsonObject
            {
                ["offset"] = entity.Offset,
                ["code"] = entity.Code,
                ["class"] = entity.ClassName,
                ["name"] = entity.Name,
                ["tail"] = entity.TailLength,
                ["animCount"] = entity.AnimCount,
                ["properties"] = properties
            });
        }
        return new JsonObject
        {
            ["name"] = level.Name,
            ["version"] = level.Version,
            ["complete"] = level.IsComplete,
            ["hasWalkGrid"] = level.HasWalkGrid,
            ["objects"] = objects
        }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Yields one substantial row before a deterministic cancellation or source failure.</summary>
    /// <param name="first">The initial object, large enough to cross the serializers' bounded flush thresholds.</param>
    /// <param name="interrupt">The action invoked before the second object becomes available.</param>
    private sealed class InterruptedObjects(LevelObject first, Action interrupt) : IReadOnlyList<LevelObject>
    {
        /// <summary>Gets whether the serializer requested the row following the successfully produced first row.</summary>
        public bool InterruptionReached { get; private set; }

        /// <summary>Gets the two-row extent independently of whether the second row can be produced.</summary>
        public int Count => 2;

        /// <summary>Gets the initial row or interrupts production at the second row for index-based consumers.</summary>
        /// <param name="index">The zero-based row index.</param>
        /// <returns>The captured object if the interruption action returns normally.</returns>
        public LevelObject this[int index]
        {
            get
            {
                if (index == 0) return first;
                ArgumentOutOfRangeException.ThrowIfNotEqual(index, 1);
                InterruptionReached = true;
                interrupt();
                return first;
            }
        }

        /// <summary>Enumerates through the same interruption boundary used by indexed consumers.</summary>
        /// <returns>An iterator that produces one row before the injected interruption.</returns>
        public IEnumerator<LevelObject> GetEnumerator()
        {
            yield return this[0];
            yield return this[1];
        }

        /// <summary>Supplies the non-generic enumeration contract without changing the interruption behavior.</summary>
        /// <returns>The typed iterator exposed as a non-generic enumerator.</returns>
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
