// SPDX-License-Identifier: 0BSD
using System.Text;
using AweMultitool.Core.Browsing;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;
using Slfx77.Multitool.Core.Documents;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Exercises script-original identity and ownership through the actual shared content reader.</summary>
public sealed class ScriptContentSourceTests
{
    /// <summary>Equal display filenames retain distinct complete bytes, including text blanks and binary table data.</summary>
    [Fact]
    public async Task DuplicateNamesRetainExactOriginalContents()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        byte[] text = Encoding.UTF8.GetBytes("\uFEFFlabel:\r\n\r\n  say \"café\"\r\n");
        byte[] binary = [0, 2, 0xFF, 0x80, 0, 13, 10];
        var first = Write(directory.Root, "one/same.sb2", text);
        var second = Write(directory.Root, "two/same.sb2", binary);
        await using var session = new BrowserSession();
        await session.ReplaceAsync(new FolderAssetSource(directory.Root), token);
        await using var firstLease = session.AcquireCurrent()!;
        await using var secondLease = session.AcquireCurrent()!;
        await using var firstReader = await ScriptContentSource.CreateReaderAsync(firstLease, directory.Root, first, token);
        await using var secondReader = await ScriptContentSource.CreateReaderAsync(secondLease, directory.Root, second, token);
        Assert.Equal("one/same.sb2", firstReader.Reference.Path);
        Assert.Equal("two/same.sb2", secondReader.Reference.Path);
        Assert.NotEqual(firstReader.Reference, secondReader.Reference);
        Assert.Equal(text, (await firstReader.ReadAsync(0, 4096, token)).Bytes.ToArray());
        Assert.Equal(binary, (await secondReader.ReadAsync(0, 4096, token)).Bytes.ToArray());
        Assert.Equal(text.Length, firstReader.Length);
        Assert.Equal(binary.Length, secondReader.Length);
    }

    /// <summary>Admission closes its metadata probe and does not freeze or buffer the file payload.</summary>
    [Fact]
    public async Task AdmissionLeavesNoOpenPayloadAndReadsCurrentOriginalBytes()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var path = Write(directory.Root, "script.def", "before"u8.ToArray());
        await using var session = new BrowserSession();
        await session.ReplaceAsync(new FolderAssetSource(directory.Root), token);
        await using var lease = session.AcquireCurrent()!;
        await using var reader = await ScriptContentSource.CreateReaderAsync(lease, directory.Root, path, token);
        await using (var replacement = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.None))
            await replacement.WriteAsync("after!"u8.ToArray(), token);
        Assert.Equal("after!"u8.ToArray(), (await reader.ReadAsync(0, 4096, token)).Bytes.ToArray());
    }

    /// <summary>Large sparse inputs retain long offsets and bounded pages, including a search spanning a read boundary.</summary>
    [Fact]
    public async Task SparseFileUsesBoundedPagesAndSearch()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        Directory.CreateDirectory(directory.Root);
        var path = Path.Combine(directory.Root, "large.gam");
        const long length = 64L * 1024 * 1024;
        const long start = length - 2 * AssetContentReader.MaximumReadBytes;
        const long markerOffset = start + AssetContentReader.MaximumReadBytes - 2;
        byte[] marker = [0x5D, 0xE1, 0x93, 0xC4, 0xB7];
        await using (var file = File.Create(path))
        {
            file.SetLength(length);
            file.Position = markerOffset;
            await file.WriteAsync(marker, token);
        }
        await using var session = new BrowserSession();
        await session.ReplaceAsync(new FolderAssetSource(directory.Root), token);
        await using var lease = session.AcquireCurrent()!;
        await using var reader = await ScriptContentSource.CreateReaderAsync(lease, directory.Root, path, token);
        Assert.Equal(length, reader.Length);
        var page = await reader.ReadAsync(markerOffset, marker.Length, token);
        Assert.Equal(markerOffset, page.Offset);
        Assert.Equal(marker, page.Bytes.ToArray());
        Assert.Equal<long?>(markerOffset, await reader.FindAsync(marker, start, token));
        Assert.Equal(3, (await reader.ReadAsync(length - 3, 4096, token)).Bytes.Length);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            reader.ReadAsync(0, AssetContentReader.MaximumReadBytes + 1, token));
    }

    /// <summary>Source replacement cancels content reads while ownership survives until the reader retires.</summary>
    [Fact]
    public async Task ReplacementCancelsReaderAndRetirementReleasesSource()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var path = Write(directory.Root, "script.def", "original"u8.ToArray());
        await using var session = new BrowserSession();
        var source = new FolderAssetSource(directory.Root);
        await session.ReplaceAsync(source, token);
        await using var lease = session.AcquireCurrent()!;
        await using var reader = await ScriptContentSource.CreateReaderAsync(lease, directory.Root, path, token);
        Assert.Equal("original"u8.ToArray(), (await reader.ReadAsync(0, 4096, token)).Bytes.ToArray());
        await session.ReplaceAsync(new FolderAssetSource(directory.Root), token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(0, 1, token));
        await using (var stillOwned = await source.OpenReadAsync(reader.Reference, token))
            Assert.Equal(8, stillOwned.Length);
        await reader.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => source.OpenReadAsync(reader.Reference, token).AsTask());
    }

    /// <summary>Foreign roots, upward traversal and the source directory never become file-content identities.</summary>
    [Theory]
    [InlineData("foreign-root")]
    [InlineData("outside-file")]
    [InlineData("root-as-file")]
    public async Task InvalidIdentityLeavesLeaseWithCaller(string variant)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        using var other = new ModelExportTestDirectory();
        var path = Write(directory.Root, "script.def", [1]);
        var outside = Write(other.Root, "script.def", [2]);
        await using var session = new BrowserSession();
        var source = new FolderAssetSource(directory.Root);
        await session.ReplaceAsync(source, token);
        await using var lease = session.AcquireCurrent()!;
        var root = variant == "foreign-root" ? other.Root : directory.Root;
        var selected = variant switch
        {
            "outside-file" => Path.Combine(directory.Root, "..", Path.GetFileName(other.Root), "script.def"),
            "root-as-file" => directory.Root,
            _ => outside
        };
        await Assert.ThrowsAsync<ArgumentException>(() => ScriptContentSource.CreateReaderAsync(lease, root, selected, token));
        await session.DisposeAsync();
        var reference = new AssetReference(source.Id, Path.GetRelativePath(directory.Root, path));
        await using (var retained = await source.OpenReadAsync(reference, token)) Assert.Equal(1, retained.Length);
        await lease.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => source.OpenReadAsync(reference, token).AsTask());
    }

    /// <summary>Both request cancellation and an already retired snapshot reject admission without releasing the caller's lease.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanceledAdmissionLeavesLeaseWithCaller(bool retiredSource)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var path = Write(directory.Root, "script.def", [1, 2]);
        await using var session = new BrowserSession();
        var source = new FolderAssetSource(directory.Root);
        await session.ReplaceAsync(source, token);
        await using var lease = session.AcquireCurrent()!;
        using var canceled = new CancellationTokenSource();
        if (retiredSource) await session.ReplaceAsync(new FolderAssetSource(directory.Root), token);
        else await canceled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ScriptContentSource.CreateReaderAsync(lease, directory.Root, path, canceled.Token));
        await session.DisposeAsync();
        var reference = new AssetReference(source.Id, "script.def");
        await using (var retained = await source.OpenReadAsync(reference, token)) Assert.Equal(2, retained.Length);
        await lease.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => source.OpenReadAsync(reference, token).AsTask());
    }

    /// <summary>A missing original file fails its metadata probe without acquiring a replacement source or releasing the lease.</summary>
    [Fact]
    public async Task MissingOriginalDoesNotTakeOwnership()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        Write(directory.Root, "retained.def", [3]);
        await using var session = new BrowserSession();
        var source = new FolderAssetSource(directory.Root);
        await session.ReplaceAsync(source, token);
        await using var lease = session.AcquireCurrent()!;
        await Assert.ThrowsAsync<FileNotFoundException>(() => ScriptContentSource.CreateReaderAsync(
            lease, directory.Root, Path.Combine(directory.Root, "missing.def"), token));
        await session.DisposeAsync();
        var reference = new AssetReference(source.Id, "retained.def");
        await using (var retained = await source.OpenReadAsync(reference, token)) Assert.Equal(1, retained.Length);
        await lease.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => source.OpenReadAsync(reference, token).AsTask());
    }

    /// <summary>Creates only the original file and necessary directories inside the test's existing owned fixture root.</summary>
    /// <param name="root">The isolated fixture root.</param>
    /// <param name="relative">A fixed source-relative path supplied by the test.</param>
    /// <param name="bytes">Original bytes, without parsing or normalization.</param>
    /// <returns>The full source occurrence path.</returns>
    private static string Write(string root, string relative, byte[] bytes)
    {
        var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
