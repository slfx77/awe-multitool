using System.Buffers.Binary;
using System.Text;
using AweMultitool.Core.Formats.Scene;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Formats.Scene;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks exact scene/chapter bytes, borrowed ownership and cancellation after staged output reaches disk.</summary>
public sealed class SceneRecordExportOperationTests
{
    /// <summary>Both entry points preserve literal text columns and JSON field order, escaping and body coordinates.</summary>
    /// <param name="asJson">Whether to check the structured JSON representation.</param>
    /// <returns>Completion after synchronous and asynchronous outputs match the independently written expected bytes.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MetadataRetainsExactBytes(bool asJson)
    {
        using var directory = new ModelExportTestDirectory();
        using var scene = Scene([Body()]);
        var synchronous = Path.Combine(directory.Root, "sync");
        var asynchronous = Path.Combine(directory.Root, "async");
        var expected = asJson ? """
            {
              "name": "room\u00E9",
              "generation": 2,
              "selfPath": "Scenes\\room\u0026.scn",
              "bytesConsumed": 56,
              "length": 57,
              "complete": false,
              "records": [
                {
                  "offset": 6,
                  "code": "2DOB",
                  "version": 17,
                  "length": 50,
                  "trailingLength": 2,
                  "extraBlocks": 3,
                  "name": "caf\u00E9",
                  "x": 1.25,
                  "y": -2.5,
                  "depth": 0
                }
              ]
            }
            """.ReplaceLineEndings(Environment.NewLine) :
            "# roomé generation 2, 56 of 57 byte(s)\n# Scenes\\room&.scn\n" +
            "offset\tcode\tversion\tlength\ttrailing\tblocks\tname\n6\t2DOB\t17\t50\t2\t3\tcafé\n";

        Assert.True(SceneRecordExportOperation.Execute(new SceneRecordExportRequest(scene, synchronous, asJson),
            TestContext.Current.CancellationToken));
        Assert.True(await new SceneRecordExportOperation().ExecuteAsync(new SceneRecordExportRequest(scene, asynchronous, asJson),
            TestContext.Current.CancellationToken));

        Assert.Equal(Encoding.UTF8.GetBytes(expected), await File.ReadAllBytesAsync(synchronous, TestContext.Current.CancellationToken));
        Assert.Equal(Encoding.UTF8.GetBytes(expected), await File.ReadAllBytesAsync(asynchronous, TestContext.Current.CancellationToken));
    }

    /// <summary>Chapter paths retain both authored start-marker forms, Windows-1252 text and platform line endings.</summary>
    /// <returns>Completion after the real parser and exporter preserve exact decoded bytes without a BOM.</returns>
    [Fact]
    public async Task ChapterLinesRetainOrderingAndNewlines()
    {
        using var directory = new ModelExportTestDirectory();
        var payload = new byte[2 + 258 * 3];
        BinaryPrimitives.WriteUInt16LittleEndian(payload, 3);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2), 1);
        "Scenes\\caf"u8.CopyTo(payload.AsSpan(4));
        payload[14] = 0xe9;
        ".sb5"u8.CopyTo(payload.AsSpan(15));
        "*Scenes\\marked.sb5"u8.CopyTo(payload.AsSpan(262));
        "Scenes\\plain.sb5"u8.CopyTo(payload.AsSpan(520));
        var chapter = ChapterIndex.Parse(payload, "chapter.loc");
        var destination = Path.Combine(directory.Root, "chapter.txt");

        Assert.True(await new SceneRecordExportOperation().ExecuteAsync(new SceneRecordExportRequest(chapter, destination),
            TestContext.Current.CancellationToken));

        var expected = "start\tScenes\\café.sb5" + Environment.NewLine +
            "start\tScenes\\marked.sb5" + Environment.NewLine + "\tScenes\\plain.sb5" + Environment.NewLine;
        Assert.Equal(Encoding.UTF8.GetBytes(expected), await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken));
    }

    /// <summary>Cancellation or producer failure after real temporary-file writes cannot replace previous output.</summary>
    /// <param name="asJson">Whether to exercise buffered JSON or UTF-8 text serialization.</param>
    /// <param name="cancel">Whether the producer cancels the operation instead of throwing an input failure.</param>
    /// <returns>Completion after original destination bytes and staging cleanup are checked.</returns>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PartialGenerationPreservesDestination(bool asJson, bool cancel)
    {
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var destination = Path.Combine(directory.Root, "existing");
        byte[] original = [0xef, 0xbb, 0xbf, 0x00, 0xff];
        await File.WriteAllBytesAsync(destination, original, TestContext.Current.CancellationToken);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var stagedLength = 0L;
        var records = new SceneRecordPublicationSequence(Body(), () =>
        {
            var temporary = Assert.Single(Directory.GetFiles(directory.Root, ".multitool-export-*.tmp"));
            stagedLength = new FileInfo(temporary).Length;
            if (cancel) cancellation.Cancel();
            else throw new InvalidDataException("The captured record producer failed.");
        });
        using var scene = Scene(records);
        var request = new SceneRecordExportRequest(scene, destination, asJson);
        var operation = new SceneRecordExportOperation();

        if (cancel)
        {
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(request, cancellation.Token));
            Assert.Equal(cancellation.Token, error.CancellationToken);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => operation.ExecuteAsync(request, cancellation.Token));
        }

        Assert.True(stagedLength > 0, "The interruption must occur after output reached the real staging file.");
        Assert.Equal(original, await File.ReadAllBytesAsync(destination, TestContext.Current.CancellationToken));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(directory.Root)));
    }

    /// <summary>Pre-canceled publication creates no directory and successful output does not retire its borrowed file document.</summary>
    /// <returns>Completion after independent scene reads remain admitted following both operation outcomes.</returns>
    [Fact]
    public async Task CancellationAndSuccessLeaveBorrowedSourceOwnedByCaller()
    {
        using var source = new SceneFileSourceFixture();
        source.Write(SceneFileSourceFixture.Create("generation2"));
        using var scene = SceneFile.OpenFile(source.SourcePath, cancellationToken: TestContext.Current.CancellationToken);
        using var directory = new ModelExportTestDirectory();
        var destination = Path.Combine(directory.Root, "scene.json");
        var request = new SceneRecordExportRequest(scene, destination, asJson: true);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        Assert.ThrowsAny<OperationCanceledException>(() => SceneRecordExportOperation.Execute(request, cancellation.Token));
        Assert.False(Directory.Exists(directory.Root));
        Assert.True(await new SceneRecordExportOperation().ExecuteAsync(request, TestContext.Current.CancellationToken));
        using var record = scene.Records[0].OpenDataRead(TestContext.Current.CancellationToken);
        Assert.Equal((int)'R', record.ReadByte());
    }

    /// <summary>Creates an explicit metadata document without deriving its expected fields from serialization code.</summary>
    /// <param name="records">The caller-owned source-order record list.</param>
    /// <returns>The intentionally incomplete scene used by publication checks.</returns>
    private static SceneDocument Scene(IReadOnlyList<SceneRecord> records) => new()
    {
        Name = "roomé",
        Generation = SceneGeneration.Generation2,
        SelfPath = "Scenes\\room&.scn",
        Records = records,
        HasTerminator = false,
        BytesConsumed = 56,
        Length = 57
    };

    /// <summary>Constructs a short-layout body with independently encoded name and signed fractional coordinates.</summary>
    /// <returns>A record with trailing metadata distinct from its tagged length.</returns>
    private static SceneRecord Body()
    {
        var bytes = new byte[50];
        "BOD2"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 17);
        "caf"u8.CopyTo(bytes.AsSpan(6));
        bytes[9] = 0xe9;
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(38), 1.25f);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(42), -2.5f);
        return new SceneRecord
        {
            Code = "2DOB",
            Version = 17,
            Offset = 6,
            Length = bytes.Length,
            ExtraBlocks = 3,
            Data = bytes,
            TrailingData = new byte[] { 0x13, 0x37 }
        };
    }
}
