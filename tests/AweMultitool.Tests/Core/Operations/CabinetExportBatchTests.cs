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
    /// <summary>The native-presenter composition retains original recoverable failures and never converts foreign cancellation into an item result.</summary>
    /// <param name="failureKind">One of the four established failure categories, or foreign-token cancellation.</param>
    /// <returns>Completion after actual later cabinet bytes or terminal cancellation have been checked.</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task SharedRecoveryPreservesOriginalFailureAndCancellation(int failureKind)
    {
        using var fixture = new CabinetFixture(("failed.bin", [1], false), ("later.bin", [42, 43], false));
        await using var source = new InstallShieldAssetSource(fixture.Header);
        using var foreignCancellation = new CancellationTokenSource();
        await foreignCancellation.CancelAsync();
        Exception failure = failureKind switch
        {
            0 => new IOException("Original I/O failure."),
            1 => new InvalidDataException("Original data failure."),
            2 => new UnauthorizedAccessException("Original access failure."),
            3 => new NotSupportedException("Original format failure."),
            _ => new OperationCanceledException("Original source cancellation.", foreignCancellation.Token)
        };
        await using var borrowed = new FailingReadSource(source, source.Catalog[0].Reference, failure);
        var output = Path.Combine(fixture.Root, "output");
        var observed = new List<SequentialOperationItemResult<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>>();
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
            source.Catalog.Select(entry => new ArchiveExportItemRequest(borrowed, entry.Reference, output)),
            completed: observed.Add);
        var operation = new SequentialOperation<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
            ArchiveExportItemOperation.CreateRecoverable());
        var token = TestContext.Current.CancellationToken;

        if (failureKind == 4)
        {
            var canceled = await Assert.ThrowsAsync<OperationCanceledException>(() => operation.ExecuteAsync(request, token));
            Assert.Same(failure, canceled);
            Assert.Equal(foreignCancellation.Token, canceled.CancellationToken);
            Assert.Empty(observed);
            Assert.False(File.Exists(Path.Combine(output, "later.bin")));
        }
        else
        {
            var results = await operation.ExecuteAsync(request, token);
            Assert.Equal(2, results.Count);
            Assert.Equal(results, observed);
            Assert.False(results[0].Result.IsSuccess);
            Assert.Null(results[0].Result.Value);
            Assert.Same(failure, results[0].Result.Failure);
            await AssertCommittedAsync(results[1], source.Catalog[1], output, [42, 43], token);
        }

        Assert.False(File.Exists(Path.Combine(output, "failed.bin")));
        Assert.Empty(Directory.GetFiles(output, "*.tmp", SearchOption.AllDirectories));
        Assert.Same(source.Catalog[1], source.GetEntry(source.Catalog[1].Reference));
    }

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
        var observed = new List<SequentialOperationItemResult<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>>();
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
            source.Catalog.Select(entry => new ArchiveExportItemRequest(source, entry.Reference, output)), completed: observed.Add);

        var results = await AweOperations.ExportOriginalBatchAsync(request, token);

        Assert.Equal(3, results.Count);
        Assert.Equal(results, observed);
        await AssertCommittedAsync(results[0], source.Catalog[0], output, first, token);
        Assert.Equal(1, results[1].Index);
        Assert.Null(results[1].Result.Value);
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
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(mutable);
        mutable.Clear();

        var results = await AweOperations.ExportOriginalBatchAsync(request, token);

        Assert.Equal(3, results.Count);
        Assert.Same(first, results[0].Input);
        Assert.Same(second, results[1].Input);
        Assert.Same(first, results[2].Input);
        Assert.NotEqual(source.Catalog[0].ExportPath, source.Catalog[1].ExportPath);
        await AssertCommittedAsync(results[0], source.Catalog[0], output, [7], token);
        await AssertCommittedAsync(results[1], source.Catalog[1], output, [9], token);
        Assert.Null(results[2].Result.Value);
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
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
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
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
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
        var observed = new List<SequentialOperationItemResult<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>>();
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
            source.Catalog.Select(entry => new ArchiveExportItemRequest(source, entry.Reference, output)),
            (_, _) => starts++, completed =>
            {
                observed.Add(completed);
                Assert.True(File.Exists(completed.Result.Value!.OutputPath));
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
        var observed = new List<SequentialOperationItemResult<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>>();
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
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
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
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
        var request = new SequentialOperationRequest<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>>(
            [new ArchiveExportItemRequest(first, first.Catalog[0].Reference, output),
             new ArchiveExportItemRequest(second, second.Catalog[0].Reference, output)]);

        var results = await AweOperations.ExportOriginalBatchAsync(request, token);

        Assert.Equal(2, results.Count);
        Assert.Null(results[0].Result.Value);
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
        SequentialOperationItemResult<ArchiveExportItemRequest, OperationAttempt<ArchiveExportResult>> item,
        ArchiveCatalogEntry entry, string output, byte[] bytes, CancellationToken token)
    {
        Assert.True(item.Result.IsSuccess);
        Assert.Null(item.Result.Failure);
        var result = Assert.IsType<ArchiveExportResult>(item.Result.Value);
        Assert.Same(entry.Reference, item.Input.Reference);
        Assert.Equal(entry.Reference.Path, result.Identity);
        Assert.Equal(entry.OriginalPath, result.OriginalPath);
        Assert.Equal(Path.Combine(output, entry.ExportPath.Replace('/', Path.DirectorySeparatorChar)), result.OutputPath);
        Assert.Equal(bytes.LongLength, result.Length);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), result.Sha256);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(result.OutputPath, token));
    }

    /// <summary>Fails one original source open before creating a cursor and delegates every other record to a real cabinet.</summary>
    /// <param name="source">The test-owned cabinet, borrowed unchanged by this failure seam.</param>
    /// <param name="failedReference">The exact occurrence whose open reports the supplied failure.</param>
    /// <param name="failure">The original exception retained by the shared recovery policy.</param>
    private sealed class FailingReadSource(IArchiveAssetSource source, AssetReference failedReference, Exception failure)
        : IArchiveAssetSource
    {
        /// <summary>Retains the real source identity.</summary>
        public string Id => source.Id;
        /// <summary>Retains the real display label.</summary>
        public string DisplayName => source.DisplayName;
        /// <summary>Retains the real source pathname.</summary>
        public string SourcePath => source.SourcePath;
        /// <summary>Retains the real catalog revision.</summary>
        public string CatalogFingerprint => source.CatalogFingerprint;
        /// <summary>Retains the cabinet revision.</summary>
        public int FormatVersion => source.FormatVersion;
        /// <summary>Retains the source family.</summary>
        public ArchiveSourceKind Kind => source.Kind;
        /// <summary>Retains exact record comparison.</summary>
        public StringComparer PathComparer => source.PathComparer;
        /// <summary>Retains all original catalog occurrences.</summary>
        public IReadOnlyList<ArchiveCatalogEntry> Catalog => source.Catalog;
        /// <summary>Resolves the exact reference through its real owner.</summary>
        public ArchiveCatalogEntry GetEntry(AssetReference reference) => source.GetEntry(reference);
        /// <summary>Enumerates unchanged metadata without opening payloads.</summary>
        public IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null, CancellationToken cancellationToken = default) =>
            source.EnumerateAsync(prefix, cancellationToken);
        /// <summary>Reports the original injected failure or opens the original cabinet cursor.</summary>
        public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
        {
            if (reference == failedReference) throw failure;
            return source.OpenReadAsync(reference, cancellationToken);
        }
        /// <summary>Leaves the borrowed cabinet with its test owner.</summary>
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
