// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Formats.Granny;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks recursive model discovery against original file bytes, raw OMT occurrences and retained companion roots.</summary>
public sealed class ModelDirectorySourceTests
{
    /// <summary>Discovery separates companion-root identities from output layout and applies copied options only to Granny content.</summary>
    [Fact]
    public async Task RecursiveSnapshotPreservesRawOccurrencesAndContentSpecificOptions()
    {
        using var fixture = new ModelExportTestDirectory();
        using var canvas = new OmtThumbnailFixture();
        var token = TestContext.Current.CancellationToken;
        var root = Path.Combine(fixture.Root, "game");
        var folder = Path.Combine(root, "models");
        var ase = Encoding.UTF8.GetBytes(AseSourceAppearanceFixture.Ase(true));
        await WriteAsync(folder, "a/same.bin", ase, token);
        await WriteAsync(folder, "b/same.ase", ase, token);
        var container = await InterleavedContainerAsync(canvas.Payload, token);
        var containerPath = await WriteAsync(folder, "archive/repeated", container, token);
        var granny = GrannyModelSourceFixture.Encode(GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]));
        await WriteAsync(folder, "rig/character.data", granny, token);
        await WriteAsync(root, "clips/idle.grn", granny, token);
        await WriteAsync(folder, "bad/broken.omt", [0x30, 0x4d, 0x46, 0x32, 0x7f, 0xff, 0xff, 0xff], token);
        await WriteAsync(folder, "notes.txt", "not a model"u8.ToArray(), token);
        await WriteAsync(folder, "a/same.txt", "companion, not a model"u8.ToArray(), token);
        var options = new Dictionary<string, string>
        {
            [GrannyModelSourceOptions.OwnAnimationOption] = "false",
            [GrannyModelSourceOptions.AnimationSourceOption] = "./clips/idle.grn"
        };
        var pending = ModelDirectorySource.OpenAsync(folder, root, options, token);
        options[GrannyModelSourceOptions.AnimationSourceOption] = "./clips/replacement.grn";
        options.Clear();
        await using var source = await pending;

        Assert.Equal(6, source.Inputs.Count);
        Assert.DoesNotContain(source.Inputs, item => item.RelativePath.EndsWith(".txt", StringComparison.Ordinal));
        Assert.All(source.Inputs, item =>
        {
            Assert.Equal(folder, item.InputDirectory);
            Assert.False(item.ExplicitlyNamed);
            Assert.Equal("models/" + item.RelativePath, item.Source.Reference.Path);
            Assert.Equal(Path.Combine(folder, item.RelativePath.Replace('/', Path.DirectorySeparatorChar)), item.PhysicalInputPath);
        });
        var shapes = source.Inputs.Where(item => item.PhysicalInputPath == containerPath)
            .OrderBy(item => item.Source.Reference.OccurrenceId, StringComparer.Ordinal).ToArray();
        Assert.Equal(2, shapes.Length);
        int[] ordinals = [1, 3];
        for (var index = 0; index < shapes.Length; index++)
        {
            var ordinal = ordinals[index].ToString(CultureInfo.InvariantCulture);
            Assert.Equal("omt-shape:" + ordinal, shapes[index].Source.Reference.OccurrenceId);
            Assert.Equal(ordinal, shapes[index].ReaderOptions[OmtModelSelection.OptionName]);
            Assert.Single(shapes[index].ReaderOptions);
            Assert.Equal("archive/repeated.shape-" + ordinal + ".omt", shapes[index].OutputRelativePath);
            await using var stream = await shapes[index].Source.OpenReadAsync(token);
            var reopened = new byte[container.Length];
            await stream.ReadExactlyAsync(reopened, token);
            Assert.Equal(container, reopened);
        }
        var rig = Assert.Single(source.Inputs, item => item.RelativePath == "rig/character.data");
        Assert.Equal("false", rig.ReaderOptions[GrannyModelSourceOptions.OwnAnimationOption]);
        Assert.Equal("./clips/idle.grn", rig.ReaderOptions[GrannyModelSourceOptions.AnimationSourceOption]);
        Assert.Equal(2, rig.ReaderOptions.Count);
        Assert.Null(rig.OutputRelativePath);
        Assert.All(source.Inputs.Where(item => item != rig && item.PhysicalInputPath != containerPath),
            item => Assert.Empty(item.ReaderOptions));
        var malformed = Assert.Single(source.Inputs, item => item.RelativePath == "bad/broken.omt");
        Assert.Null(malformed.Source.Reference.OccurrenceId);
        Assert.Null(malformed.OutputRelativePath);
        await source.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
        {
            await using var unexpected = await rig.Source.OpenReadAsync(token);
        });
    }

    /// <summary>Cancellation and a source root that excludes the selected directory cannot produce a usable snapshot.</summary>
    /// <param name="canceled">Whether to cancel admission instead of declaring an unrelated companion root.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidAdmissionDoesNotAcquireUsableInputs(bool canceled)
    {
        using var fixture = new ModelExportTestDirectory();
        var folder = Path.Combine(fixture.Root, "models");
        var unrelated = Path.Combine(fixture.Root, "other");
        Directory.CreateDirectory(unrelated);
        var path = await WriteAsync(folder, "model.ase", Encoding.UTF8.GetBytes(AseSourceAppearanceFixture.Ase(true)),
            TestContext.Current.CancellationToken);
        if (canceled)
        {
            var token = new CancellationToken(true);
            var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                await using var unexpected = await ModelDirectorySource.OpenAsync(folder, null, null, token);
            });
            Assert.Equal(token, failure.CancellationToken);
        }
        else
        {
            await Assert.ThrowsAsync<ArgumentException>(async () =>
            {
                await using var unexpected = await ModelDirectorySource.OpenAsync(folder, unrelated, null,
                    TestContext.Current.CancellationToken);
            });
        }
        await using var exclusive = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.True(exclusive.CanRead);
    }

    /// <summary>Reuses independently authored shape/material bytes with non-shapes between duplicate original shape identities.</summary>
    internal static async Task<byte[]> InterleavedContainerAsync(byte[] canvas, CancellationToken token)
    {
        var original = OmtNativePreviewAdmissionTests.Container(canvas);
        var directory = OmtFile.ReadStrict(original, token);
        var shape = directory.SourceEntries[0];
        var first = original.AsSpan(shape.Offset, shape.Length).ToArray();
        var second = first.ToArray();
        BinaryPrimitives.WriteSingleBigEndian(second.AsSpan(50), 9);
        var material = Assert.Single(directory.SourceEntries, entry => entry.Type == "3DMa");
        using var fixture = new OmtAssetSourceFixture(("Canv", 42, "artwork", canvas),
            ("3DSh", -7, "repeated", first), ("DATA", 99, "unrelated", new byte[] { 1, 2, 3 }),
            ("3DSh", -7, "repeated", second),
            ("3DMa", 10, "surface", original.AsSpan(material.Offset, material.Length).ToArray()));
        return await File.ReadAllBytesAsync(fixture.FilePath, token);
    }

    /// <summary>Writes a small source fixture beneath its uniquely owned directory.</summary>
    internal static async Task<string> WriteAsync(string root, string relative, byte[] bytes, CancellationToken token)
    {
        var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, bytes, token);
        return path;
    }
}
