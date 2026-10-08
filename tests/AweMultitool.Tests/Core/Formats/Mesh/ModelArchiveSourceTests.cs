// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Formats.Omt;
using AweMultitool.Tests.Core.Browsing;
using AweMultitool.Tests.Core.Formats.Canvas;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks archive model discovery against exact catalog occurrences and the caller's retained source lease.</summary>
public sealed class ModelArchiveSourceTests
{
    private static readonly string[] SelectedShapeOccurrences = ["2/omt-shape:1", "2/omt-shape:3"];
    private static readonly string[] ShapeOrdinals = ["1", "3"];

    /// <summary>Repeated checked records expand once and projection retirement never closes the caller's retained cabinet.</summary>
    [Fact]
    public async Task CheckedCompressedRecordKeepsOuterIdentityAndBorrowedLease()
    {
        var token = TestContext.Current.CancellationToken;
        using var artwork = new OmtThumbnailFixture();
        var (cabinet, payloads) = await CreateCabinetAsync(artwork.Payload, token);
        using var fixture = cabinet;
        await using var session = new BrowserSession();
        var source = ArchiveAssetSources.Open(fixture.Header, token);
        await session.ReplaceAsync(source, token);
        await using var lease = session.AcquireCurrent()!;
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var selected = catalog.Catalog[2];
        await using var projection = await ModelArchiveSource.OpenAsync(catalog,
            [selected.Reference, selected.Reference], null, token);

        Assert.Equal(2, projection.Inputs.Count);
        Assert.All(projection.Inputs, item =>
        {
            Assert.True(item.ExplicitlyNamed);
            Assert.Equal(fixture.Header, item.PhysicalInputPath);
            Assert.Equal(selected.ExportPath, item.RelativePath);
            Assert.Equal("models/repeated.omt", item.Source.Reference.Path);
        });
        Assert.Equal(SelectedShapeOccurrences,
            projection.Inputs.Select(item => item.Source.Reference.OccurrenceId));
        Assert.Equal(ShapeOrdinals,
            projection.Inputs.Select(item => item.ReaderOptions[OmtModelSelection.OptionName]));
        await session.DisposeAsync();
        foreach (var item in projection.Inputs)
        {
            await using var stream = await item.Source.OpenReadAsync(token);
            Assert.Equal(SHA256.HashData(payloads[2]), await SHA256.HashDataAsync(stream, token));
        }

        await projection.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
        {
            await using var unexpected = await projection.Inputs[0].Source.OpenReadAsync(token);
        });
        await using (var original = await catalog.OpenReadAsync(selected.Reference, token))
            Assert.Equal(SHA256.HashData(payloads[2]), await SHA256.HashDataAsync(original, token));
        await lease.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => catalog.OpenReadAsync(selected.Reference, token).AsTask());
    }

    /// <summary>Standalone OMT catalog shapes reopen their complete original container, including material and canvas companions.</summary>
    [Fact]
    public async Task StandaloneOmtPreservesRawShapeOrdinalsAndFullContainerReads()
    {
        var token = TestContext.Current.CancellationToken;
        using var artwork = new OmtThumbnailFixture();
        using var directory = new ModelExportTestDirectory();
        var bytes = await ModelDirectorySourceTests.InterleavedContainerAsync(artwork.Payload, token);
        var path = await ModelDirectorySourceTests.WriteAsync(directory.Root, "source.omt", bytes, token);
        await using var source = ArchiveAssetSources.Open(path, token);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        await using var projection = await ModelArchiveSource.OpenAsync(catalog, null, null, token);

        Assert.Equal(2, projection.Inputs.Count);
        Assert.Equal(ShapeOrdinals,
            projection.Inputs.Select(item => item.ReaderOptions[OmtModelSelection.OptionName]));
        Assert.All(projection.Inputs, item => Assert.False(item.ExplicitlyNamed));
        Assert.NotEqual(projection.Inputs[0].Source.Reference, projection.Inputs[1].Source.Reference);
        foreach (var item in projection.Inputs)
        {
            Assert.Equal(bytes.Length, item.Source.Length);
            await using var stream = await item.Source.OpenReadAsync(token);
            Assert.Equal(SHA256.HashData(bytes), await SHA256.HashDataAsync(stream, token));
        }
        await projection.DisposeAsync();
        await using var original = await catalog.OpenReadAsync(catalog.Catalog[0].Reference, token);
        Assert.Equal(SHA256.HashData(artwork.Payload), await SHA256.HashDataAsync(original, token));
    }

    /// <summary>Cooked and raw disc catalogs discover model content independently of filenames while omitting unrelated records.</summary>
    /// <param name="mode">Cooked ISO, raw Mode 1 or raw Mode 2 sector framing.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task DiscCatalogUsesOriginalContentAndRecordIdentity(int mode)
    {
        var token = TestContext.Current.CancellationToken;
        using var fixture = new DiscImageAssetSourceFixture(mode);
        var ase = Encoding.UTF8.GetBytes(AseSourceAppearanceFixture.Ase(true));
        Assert.InRange(ase.Length, 1, 2048);
        await using (var writer = new FileStream(fixture.Image, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            writer.Position = mode switch
            {
                0 => 25 * 2048,
                2 => 25 * 2352 + 24,
                _ => 25 * 2352 + 16
            };
            await writer.WriteAsync(ase, token);
        }
        await using var source = ArchiveAssetSources.Open(fixture.Image, token);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var options = new Dictionary<string, string> { [GrannyModelSourceOptions.OwnAnimationOption] = "false" };
        await using var projection = await ModelArchiveSource.OpenAsync(catalog, null, options, token);

        var item = Assert.Single(projection.Inputs);
        Assert.False(item.ExplicitlyNamed);
        Assert.Equal(fixture.Image, item.PhysicalInputPath);
        Assert.Equal(catalog.Catalog[0].ExportPath, item.RelativePath);
        Assert.Equal("0", item.Source.Reference.OccurrenceId);
        Assert.Empty(item.ReaderOptions);
        await using var opened = await item.Source.OpenReadAsync(token);
        var prefix = new byte[ase.Length];
        await opened.ReadExactlyAsync(prefix, token);
        Assert.Equal(ase, prefix);
    }

    /// <summary>Rejected discovery cannot retire the source or substitute a similarly named catalog record.</summary>
    /// <param name="canceled">Whether to cancel instead of selecting a foreign source identity.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectedCaptureLeavesOriginalArchiveReadable(bool canceled)
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Encoding.UTF8.GetBytes(AseSourceAppearanceFixture.Ase(true));
        using var fixture = new CabinetFixture(("model.ase", bytes, true));
        await using var source = ArchiveAssetSources.Open(fixture.Header, token);
        var catalog = AssetBrowserCatalog.FromArchive(source);
        var original = Assert.Single(catalog.Catalog).Reference;
        if (canceled)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                await using var unexpected = await ModelArchiveSource.OpenAsync(catalog, null, null, new CancellationToken(true));
            });
        else
            await Assert.ThrowsAsync<ArgumentException>(async () =>
            {
                await using var unexpected = await ModelArchiveSource.OpenAsync(catalog,
                    [new AssetReference("foreign", original.Path)], null, token);
            });
        await using var reopened = await catalog.OpenReadAsync(original, token);
        Assert.Equal(SHA256.HashData(bytes), await SHA256.HashDataAsync(reopened, token));
    }

    /// <summary>Reuses independent OMT payloads inside raw and compressed duplicate cabinet records, with one malformed record.</summary>
    internal static async Task<(CabinetFixture Cabinet, byte[][] Payloads)> CreateCabinetAsync(byte[] artwork, CancellationToken token)
    {
        var changed = artwork.ToArray();
        changed[^1] ^= 0x40;
        var first = await ModelDirectorySourceTests.InterleavedContainerAsync(artwork, token);
        var second = await ModelDirectorySourceTests.InterleavedContainerAsync(changed, token);
        var malformed = first.ToArray();
        BinaryPrimitives.WriteInt32BigEndian(malformed.AsSpan(4), int.MaxValue);
        byte[][] payloads = [first, malformed, second];
        return (new CabinetFixture(("models/repeated.omt", first, false),
            ("models/repeated.omt", malformed, true), ("models/repeated.omt", second, true),
            ("models/repeated.png", AseSourceAppearanceFixture.Png(new(20, 40, 60, 255)), true)), payloads);
    }
}
