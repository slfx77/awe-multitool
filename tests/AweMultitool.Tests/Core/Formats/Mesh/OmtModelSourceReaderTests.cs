// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Core.Formats.Canvas;
using SixLabors.ImageSharp.PixelFormats;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Exercises strict OMT source composition and the actual Shared operation against encoded synthetic assets.</summary>
public sealed class OmtModelSourceReaderTests
{
    /// <summary>Duplicate labels retain distinct original occurrences, complete coverage and untouched source-space geometry.</summary>
    [Fact]
    public async Task InspectionRetainsExactOccurrenceAndEncodedCanvas()
    {
        using var fixture = new OmtThumbnailFixture();
        var bytes = OmtNativePreviewAdmissionTests.Container(fixture.Payload);
        var first = await ReadAsync(fixture.Root, bytes, 0);
        var second = await ReadAsync(fixture.Root, bytes, 1);
        Assert.Equal("repeated", first.Document.Name);
        Assert.Equal(first.Document.Name, second.Document.Name);
        Assert.NotEqual(first.Document.SourceIdentity, second.Document.SourceIdentity);
        Assert.Equal(18, first.Coverage.TotalCount);
        Assert.Equal(1, first.Coverage.TypedCount);
        Assert.Equal(3, first.Coverage.DroppedCount);
        var primitive = Assert.Single(Assert.Single(first.Document.Meshes).Primitives);
        Assert.Equal(new Vector3(1, 2, 6), primitive.Vertices[0].Position);
        Assert.Equal(new Vector2(0, 0), primitive.Vertices[0].TexCoord);
        Assert.Equal(SceneFaceWinding.Clockwise, first.Document.Materials[0].RenderState!.FrontFace);
        Assert.Equal(SceneHandedness.LeftHanded, first.Document.SourceBasis!.Handedness);
        Assert.Equal(SceneValueProvenance.Unknown, first.Document.Units!.Provenance);
        var image = Assert.Single(first.Document.Images);
        Assert.Equal(fixture.Payload, image.Source!.Original!.CopyContent());
        Assert.Null(image.Source.Derivation);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), first.Document.SourceProvenance!.Sha256);
        Assert.DoesNotContain(first.Document.NativeStates, row => row.Kind == "awt.omt.raw");
    }

    /// <summary>Full native detail retains original container bytes without changing the selected model or census denominator.</summary>
    [Fact]
    public async Task FullDetailRetainsOriginalContainer()
    {
        using var fixture = new OmtThumbnailFixture();
        var bytes = OmtNativePreviewAdmissionTests.Container(fixture.Payload);
        var result = await ReadAsync(fixture.Root, bytes, 1, ModelNativeDetail.Full);
        Assert.Equal(bytes, result.Document.NativeStates.Where(row => row.Kind == "awt.omt.raw")
            .SelectMany(row => row.CopyRawContent()).ToArray());
        Assert.Equal(18, result.Coverage.TotalCount);
        Assert.Equal(0, result.Coverage.DroppedCount);
    }

    /// <summary>Absent and deleted material references remain undrawn source geometry rather than visible fallback shells.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task MissingMaterialsRetainNoDrawGeometry(int ordinal)
    {
        using var fixture = new OmtThumbnailFixture();
        var result = await ReadAsync(fixture.Root, OmtNativePreviewAdmissionTests.Container(fixture.Payload), ordinal);
        var primitive = Assert.Single(Assert.Single(result.Document.Meshes).Primitives);
        Assert.Equal(ScenePrimitivePurpose.NoDraw, primitive.Purpose);
        Assert.Null(primitive.MaterialIndex);
        Assert.Equal(3, primitive.Vertices.Count);
        Assert.Empty(result.Document.Materials);
        Assert.Empty(result.Document.Images);
        Assert.Contains(result.Document.Diagnostics, item => item.Code == "awt.omt.no-draw");
    }

    /// <summary>Several shapes require exact selection; material ID collisions never pick the first matching record.</summary>
    [Fact]
    public async Task SelectionAndLinkAmbiguityAreExplicit()
    {
        using var fixture = new OmtThumbnailFixture();
        var bytes = OmtNativePreviewAdmissionTests.Container(fixture.Payload);
        await Assert.ThrowsAsync<NotSupportedException>(() => ReadAsync(fixture.Root, bytes, null));
        await Assert.ThrowsAsync<ArgumentException>(() => ReadAsync(fixture.Root, bytes, 4));
        var duplicate = DuplicateMaterial(bytes);
        var failure = await Assert.ThrowsAsync<NotSupportedException>(() => ReadAsync(fixture.Root, duplicate, 0));
        Assert.Contains("ambiguous", failure.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The registered source reader and shared writer produce scaled geometry and decoded pixels, then preserve an existing output.</summary>
    [Fact]
    public async Task ActualConversionUsesSharedWriterAndPreservesExistingOutput()
    {
        using var fixture = new OmtThumbnailFixture();
        var token = TestContext.Current.CancellationToken;
        var input = Path.Combine(fixture.Root, "source.omt");
        var output = Path.Combine(fixture.Root, "selected.glb");
        await File.WriteAllBytesAsync(input, OmtNativePreviewAdmissionTests.Container(fixture.Payload), token);
        var converted = await ModelWorkflow.ConvertAsync(input, output, "glb", 1, false, .01, 0,
            null, null, null, null, ModelWorkflowTestMemory.CreateGate(), token);
        using var details = new StringWriter(CultureInfo.InvariantCulture);
        ModelConvertTextFormatter.Write(details, converted, token);
        TestContext.Current.TestOutputHelper!.WriteLine(details.ToString());
        Assert.Equal(0, converted.ExitCode);
        Assert.True(File.Exists(output));
        var glb = SharpGLTF.Schema2.ModelRoot.Load(output);
        var primitive = Assert.Single(Assert.Single(glb.LogicalMeshes).Primitives);
        var positions = primitive.GetVertexAccessor("POSITION").AsVector3Array();
        Assert.Equal(new Vector3(1, 2, 6), positions[0]);
        var instance = Assert.Single(glb.LogicalNodes, node => node.Mesh is not null);
        var worldPosition = Vector3.Transform(positions[0], instance.WorldMatrix);
        Assert.True(Vector3.Distance(new Vector3(.01f, .02f, -.06f), worldPosition) < 1e-6f);
        var image = Assert.Single(glb.LogicalImages);
        using var pixels = SixLabors.ImageSharp.Image.Load<Rgba32>(image.Content.Content.Span);
        Assert.Equal(3, pixels.Width);
        Assert.Equal(2, pixels.Height);
        Assert.Equal(new Rgba32(255, 0, 255, 0), pixels[0, 0]);
        Assert.Equal(new Rgba32(0x11, 0x22, 0x33, 255), pixels[1, 0]);
        var originalHash = SHA256.HashData(await File.ReadAllBytesAsync(output, token));
        var skipped = await ModelWorkflow.ConvertAsync(input, output, "glb", 1, false, .01, 0,
            null, null, null, null, ModelWorkflowTestMemory.CreateGate(), token);
        Assert.Equal(0, skipped.ExitCode);
        Assert.Equal(originalHash, SHA256.HashData(await File.ReadAllBytesAsync(output, token)));
    }

    /// <summary>Supplies the real payload only through a borrowed stream; the missing physical path catches accidental reopening.</summary>
    private static async Task<ModelReadResult> ReadAsync(string root, byte[] bytes, int? ordinal,
        ModelNativeDetail detail = ModelNativeDetail.Metadata)
    {
        var token = TestContext.Current.CancellationToken;
        await using var source = new FolderAssetSource(root);
        var item = new ModelSourceItem(source, new AssetEntry(new AssetReference(source.Id, "not-on-disk.omt", "outer:7"), bytes.Length));
        using var input = new MemoryStream(bytes, writable: false);
        await using var cache = new AseModelReadCache();
        var options = new Dictionary<string, string>();
        if (ordinal is { } selected) options.Add(OmtModelSelection.OptionName, selected.ToString(CultureInfo.InvariantCulture));
        try
        {
            return new OmtModelSourceReader().Read(item, new ModelReadContext(item, input, cache, detail,
                options, purpose: ModelReadPurpose.Inspection), token);
        }
        finally { Assert.True(input.CanRead); Assert.Equal(0, input.Position); }
    }

    /// <summary>Creates a second original material record pointing to the same bytes and ID, leaving shape links unchanged.</summary>
    private static byte[] DuplicateMaterial(byte[] bytes)
    {
        var directory = OmtFile.ReadStrict(bytes, TestContext.Current.CancellationToken);
        var entries = directory.SourceEntries.Concat([directory.SourceEntries.Single(entry => entry.Type == OmtFile.MaterialType)]);
        using var output = new MemoryStream();
        output.Write(bytes.AsSpan(0, directory.DirectoryOffset));
        var groups = entries.GroupBy(entry => entry.Type).ToArray();
        Word(output, groups.Length);
        foreach (var group in groups)
        {
            output.Write(Encoding.Latin1.GetBytes(group.Key));
            Word(output, group.Count());
            foreach (var entry in group)
            {
                Word(output, entry.Id); Word(output, entry.Offset); Word(output, entry.Length);
                var name = Encoding.Latin1.GetBytes(entry.Name);
                output.WriteByte(checked((byte)name.Length)); output.Write(name);
            }
        }
        Word(output, 0);
        return output.ToArray();
    }

    /// <summary>Writes an independent big-endian directory field without invoking the source reader.</summary>
    private static void Word(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value); stream.Write(bytes);
    }
}
