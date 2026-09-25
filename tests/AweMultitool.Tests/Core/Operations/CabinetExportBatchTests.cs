using System.Security.Cryptography;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Operations;
using AweMultitool.Tests.Core.Browsing;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Exercises the registered shared batch with real cabinet records, independent owners and actual committed outputs.</summary>
public sealed class CabinetExportBatchTests
{
    /// <summary>An unsupported descriptor remains a failed item between two unchanged successful payloads.</summary>
    [Fact]
    public async Task ExpectedFailurePreservesOrderedSuccessfulOutputs()
    {
        byte[] first = [1, 2, 3];
        byte[] last = [4, 5];
        using var fixture = new Is7CabinetExportFixture(
            ("nested/first.bin", first, 3), ("invalid.bin", [], ulong.MaxValue), ("last.bin", last, 2));
        var token = TestContext.Current.CancellationToken;
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var output = Path.Combine(fixture.Root, "output");
        var expectedFailure = await Assert.ThrowsAsync<NotSupportedException>(() =>
            ArchiveExportService.ExportAsync(source, source.Catalog[1].Reference, output, token));
        var observed = new List<SequentialOperationItemResult<ArchiveExportItemRequest, ArchiveExportItemResult>>();
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, ArchiveExportItemResult>(
            source.Catalog.Select(entry => new ArchiveExportItemRequest(source, entry.Reference, output)), completed: observed.Add);

        var results = await AweOperations.ExportOriginalBatchAsync(request, token);

        Assert.Equal(3, results.Count);
        Assert.Equal(results, observed);
        await AssertCommittedAsync(results[0], source.Catalog[0], output, first, token);
        Assert.Equal(1, results[1].Index);
        Assert.Null(results[1].Result.Success);
        Assert.Equal(expectedFailure.Message, Assert.IsType<NotSupportedException>(results[1].Result.Failure).Message);
        await AssertCommittedAsync(results[2], source.Catalog[2], output, last, token);
        Assert.False(File.Exists(Path.Combine(output, "invalid.bin")));
        Assert.Equal(2, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        Assert.Empty(Directory.GetFiles(output, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>The plan snapshots its collection, preserves duplicate-name records and does not silently deduplicate repeated requests.</summary>
    [Fact]
    public async Task CapturedPlanPreservesDuplicateRecordsAndRepeatedRequests()
    {
        using var fixture = new CabinetFixture(("same.bin", [7], false), ("same.bin", [9], false));
        var token = TestContext.Current.CancellationToken;
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var output = Path.Combine(fixture.Root, "output");
        var first = new ArchiveExportItemRequest(source, source.Catalog[0].Reference, output);
        var second = new ArchiveExportItemRequest(source, source.Catalog[1].Reference, output);
        var mutable = new List<ArchiveExportItemRequest> { first, second, first };
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, ArchiveExportItemResult>(mutable);
        mutable.Clear();

        var results = await AweOperations.ExportOriginalBatchAsync(request, token);

        Assert.Equal(3, results.Count);
        Assert.Same(first, results[0].Input);
        Assert.Same(second, results[1].Input);
        Assert.Same(first, results[2].Input);
        Assert.NotEqual(source.Catalog[0].ExportPath, source.Catalog[1].ExportPath);
        await AssertCommittedAsync(results[0], source.Catalog[0], output, [7], token);
        await AssertCommittedAsync(results[1], source.Catalog[1], output, [9], token);
        Assert.Null(results[2].Result.Success);
        Assert.IsType<IOException>(results[2].Result.Failure);
        Assert.Equal(2, Directory.GetFiles(output).Length);
    }

    /// <summary>A retained old-source plan still exports its own bytes when the workspace now exposes the same record path from another cabinet.</summary>
    [Fact]
    public async Task CapturedSourceLeaseOutlivesWorkspaceReplacement()
    {
        using var first = new CabinetFixture(("asset.bin", [11, 12], false));
        using var replacement = new CabinetFixture(("asset.bin", [99], false));
        var token = TestContext.Current.CancellationToken;
        await using var workspace = new ExploreWorkspace();
        await workspace.OpenSourceAsync(first.Header, cancellationToken: token);
        await using var lease = workspace.Session.AcquireCurrent();
        Assert.NotNull(lease);
        var source = Assert.IsType<InstallShieldAssetSource>(lease.Snapshot.Source);
        var entry = source.Catalog[0];
        var output = Path.Combine(first.Root, "output");
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, ArchiveExportItemResult>(
            [new ArchiveExportItemRequest(source, entry.Reference, output)]);
        await workspace.OpenSourceAsync(replacement.Header, cancellationToken: token);
        Assert.True(lease.Snapshot.CancellationToken.IsCancellationRequested);
        Assert.NotSame(source, workspace.Archive);
        Assert.Equal(entry.Reference.Path, workspace.Archive!.Catalog[0].Reference.Path);

        var results = await AweOperations.ExportOriginalBatchAsync(request, token);

        await AssertCommittedAsync(Assert.Single(results), entry, output, [11, 12], token);
        Assert.Same(entry, source.GetEntry(entry.Reference));
        await lease.DisposeAsync();
        Assert.Throws<ObjectDisposedException>(() => source.GetEntry(entry.Reference));
    }

    /// <summary>Cancellation before admission never invokes observers or creates an output directory.</summary>
    [Fact]
    public async Task PreCanceledBatchDoesNotCreateOutput()
    {
        using var fixture = new CabinetFixture(("asset.bin", [1], false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        var starts = 0;
        var completions = 0;
        var output = Path.Combine(fixture.Root, "output");
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, ArchiveExportItemResult>(
            [new ArchiveExportItemRequest(source, source.Catalog[0].Reference, output)],
            (_, _) => starts++, _ => completions++);

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AweOperations.ExportOriginalBatchAsync(request, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(0, starts);
        Assert.Equal(0, completions);
        Assert.False(Directory.Exists(output));
    }

    /// <summary>Canceling after a real committed result keeps that file and observation while preventing the next record from starting.</summary>
    [Fact]
    public async Task CancellationAfterCommittedObservationRetainsOutput()
    {
        using var fixture = new CabinetFixture(("first.bin", [21], false), ("next.bin", [22], false));
        var token = TestContext.Current.CancellationToken;
        await using var source = new InstallShieldAssetSource(fixture.Header);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var output = Path.Combine(fixture.Root, "output");
        var starts = 0;
        var observed = new List<SequentialOperationItemResult<ArchiveExportItemRequest, ArchiveExportItemResult>>();
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, ArchiveExportItemResult>(
            source.Catalog.Select(entry => new ArchiveExportItemRequest(source, entry.Reference, output)),
            (_, _) => starts++, completed =>
            {
                observed.Add(completed);
                Assert.True(File.Exists(completed.Result.Success!.OutputPath));
                cancellation.Cancel();
            });

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            AweOperations.ExportOriginalBatchAsync(request, cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(1, starts);
        await AssertCommittedAsync(Assert.Single(observed), source.Catalog[0], output, [21], token);
        Assert.False(File.Exists(Path.Combine(output, "next.bin")));
        Assert.Single(Directory.GetFiles(output));
        Assert.Empty(Directory.GetFiles(output, "*.tmp"));
    }

    /// <summary>A foreign record argument remains a batch fault, preserving prior output without inventing an expected-failure item.</summary>
    [Fact]
    public async Task UnexpectedIdentityFailureStopsWithoutInventedResult()
    {
        using var fixture = new CabinetFixture(("first.bin", [31], false), ("later.bin", [32], false));
        var token = TestContext.Current.CancellationToken;
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var output = Path.Combine(fixture.Root, "output");
        var observed = new List<SequentialOperationItemResult<ArchiveExportItemRequest, ArchiveExportItemResult>>();
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, ArchiveExportItemResult>(
            [new ArchiveExportItemRequest(source, source.Catalog[0].Reference, output),
             new ArchiveExportItemRequest(source, new AssetReference("foreign-source", "records/00000000"), output),
             new ArchiveExportItemRequest(source, source.Catalog[1].Reference, output)], completed: observed.Add);

        await Assert.ThrowsAsync<ArgumentException>(() => AweOperations.ExportOriginalBatchAsync(request, token));

        await AssertCommittedAsync(Assert.Single(observed), source.Catalog[0], output, [31], token);
        Assert.False(File.Exists(Path.Combine(output, "later.bin")));
        Assert.Single(Directory.GetFiles(output));
    }

    /// <summary>Premature source disposal remains an ownership fault rather than a swallowed expected item failure.</summary>
    [Fact]
    public async Task DisposedSourceFaultPropagates()
    {
        using var fixture = new CabinetFixture(("asset.bin", [1], false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        var output = Path.Combine(fixture.Root, "output");
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, ArchiveExportItemResult>(
            [new ArchiveExportItemRequest(source, source.Catalog[0].Reference, output)]);
        await source.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            AweOperations.ExportOriginalBatchAsync(request, TestContext.Current.CancellationToken));

        Assert.False(Directory.Exists(output));
    }

    /// <summary>A missing payload volume is one expected I/O failure and does not prevent a following independent source from exporting.</summary>
    [Fact]
    public async Task MissingVolumeFailureDoesNotReplaceFollowingSource()
    {
        using var missing = new CabinetFixture(("missing.bin", [1], false));
        using var valid = new CabinetFixture(("valid.bin", [41, 42], false));
        File.Delete(missing.Volume);
        var token = TestContext.Current.CancellationToken;
        await using var first = new InstallShieldAssetSource(missing.Header);
        await using var second = new InstallShieldAssetSource(valid.Header);
        var output = Path.Combine(valid.Root, "output");
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, ArchiveExportItemResult>(
            [new ArchiveExportItemRequest(first, first.Catalog[0].Reference, output),
             new ArchiveExportItemRequest(second, second.Catalog[0].Reference, output)]);

        var results = await AweOperations.ExportOriginalBatchAsync(request, token);

        Assert.Equal(2, results.Count);
        Assert.Null(results[0].Result.Success);
        Assert.IsType<FileNotFoundException>(results[0].Result.Failure);
        await AssertCommittedAsync(results[1], second.Catalog[0], output, [41, 42], token);
        Assert.False(File.Exists(Path.Combine(output, "missing.bin")));
        Assert.Single(Directory.GetFiles(output));
        Assert.Empty(Directory.GetFiles(output, "*.tmp"));
    }

    /// <summary>Validates an original operation result against its exact catalog identity, planned relative path and independently authored bytes.</summary>
    /// <param name="item">The batch observation whose unchanged service result is inspected.</param>
    /// <param name="entry">The original catalog record, including duplicate-name output planning.</param>
    /// <param name="output">The captured output root.</param><param name="bytes">The expected original payload.</param>
    /// <param name="token">The test lifetime for reading the committed output.</param>
    /// <returns>Completion after the actual file and hash are verified.</returns>
    private static async Task AssertCommittedAsync(
        SequentialOperationItemResult<ArchiveExportItemRequest, ArchiveExportItemResult> item,
        ArchiveCatalogEntry entry, string output, byte[] bytes, CancellationToken token)
    {
        Assert.Null(item.Result.Failure);
        var result = Assert.IsType<ArchiveExportResult>(item.Result.Success);
        Assert.Same(entry.Reference, item.Input.Reference);
        Assert.Equal(entry.Reference.Path, result.Identity);
        Assert.Equal(entry.OriginalPath, result.OriginalPath);
        Assert.Equal(Path.Combine(output, entry.ExportPath.Replace('/', Path.DirectorySeparatorChar)), result.OutputPath);
        Assert.Equal(bytes.LongLength, result.Length);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), result.Sha256);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(result.OutputPath, token));
    }
}
