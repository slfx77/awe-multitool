// SPDX-License-Identifier: 0BSD
using System.IO.Compression;
using System.Runtime.CompilerServices;
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;
using Slfx77.Multitool.Core.Operations;
using Slfx77.Multitool.Media.Blender.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Exercises source-owner retention after actual package and JSON readers repeatedly fail retirement.</summary>
public sealed class ModelSourceExportInputOwnerTests
{
    /// <summary>Package publication survives repeated reader cleanup failure while its original source stays retained.</summary>
    /// <param name="observerThrows">Whether the result observer fails after receiving publication and cleanup evidence.</param>
    /// <returns>Completion after the existing job returns its owner and one explicit retry closes the original source.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PackageRetainsFailedInputAndSourceBeyondObserverFailure(bool observerThrows)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        using var source = new RetirementSource(await FixtureBytesAsync(token), failures: 2);
        var input = Input(source, directory.Root);
        var path = Path.Combine(directory.Root, "actor.blender.zip");
        var package = ModelWorkflow.CreatePackageRequest(input, path, new ModelConvertOptions("blend"), .01,
            cancellationToken: token);
        var owner = new ModelExportInputOwner(source);
        ModelPackageResult? observed = null;
        var observerFailure = new InvalidOperationException("Package result observer failed.");
        var request = new ModelExportJobRequest(package, result =>
        {
            observed = result;
            Assert.False(source.Disposed);
            Assert.Same(source.Inputs[1], result.UnretiredInput);
            Assert.Equal(1, source.Inputs[1].RetirementAttempts);
            if (observerThrows) throw observerFailure;
        }, owner);
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(Operation());

        var terminal = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>([request]),
            owner, token);

        var packaged = Assert.IsType<ModelPackageResult>(observed);
        Assert.Equal(OperationJobOutcome.Faulted, terminal.Outcome);
        Assert.Same(observerThrows ? observerFailure : null, terminal.ExecutionFailure);
        Assert.Same(source.RetirementFailure, terminal.CleanupFailure);
        Assert.Same(owner, terminal.FailedInputOwner);
        Assert.Equal(ModelItemOutcome.Converted, packaged.Outcome);
        Assert.Equal(1, packaged.ExitCode);
        Assert.Contains(source.RetirementFailure.Message, packaged.CleanupFailure, StringComparison.Ordinal);
        Assert.Equal(new FileInfo(path).Length, packaged.BytesWritten);
        Assert.True(packaged.BytesWritten > 0);
        if (observerThrows) Assert.Empty(terminal.Results);
        else Assert.True(Assert.Single(terminal.Results).Result);
        Assert.Equal(2, source.Inputs[1].RetirementAttempts);
        Assert.True(source.Inputs[1].CanRead);
        Assert.False(source.Inputs[0].CanRead);
        Assert.False(source.Disposed);
        Assert.Equal(0, source.SourceRetirements);
        await using (var archive = await ZipFile.OpenReadAsync(path, token))
            Assert.NotNull(archive.GetEntry("manifest.json"));

        await job.DisposeAsync();
        Assert.Equal(2, source.Inputs[1].RetirementAttempts);
        await terminal.FailedInputOwner!.DisposeAsync();
        await owner.DisposeAsync();

        Assert.Equal(3, source.Inputs[1].RetirementAttempts);
        Assert.Equal(1, source.SourceRetirements);
        Assert.True(source.Disposed);
        Assert.All(source.Inputs, stream => Assert.False(stream.CanRead));
        Assert.Equal(ModelItemOutcome.Converted, packaged.Outcome);
        Assert.Equal(1, packaged.ExitCode);
        Assert.True(File.Exists(path));
    }

    /// <summary>Cleanup recovery never publishes JSON whose original dump reported failed reader retirement.</summary>
    /// <param name="failures">One failure recovers during job retirement; two require an explicit retained-owner retry.</param>
    /// <param name="observerThrows">Whether reporting the original dump failure also throws.</param>
    /// <returns>Completion after source recovery with no final JSON or abandoned staging file.</returns>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task JsonRefusesPublicationAndRetainsRepeatedCleanupFailure(int failures, bool observerThrows)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        using var source = new RetirementSource(await FixtureBytesAsync(token), failures);
        var path = Path.Combine(directory.Root, "actor.json");
        var dump = new ModelSourceDumpRequest(Input(source, directory.Root), path);
        var owner = new ModelExportInputOwner(source);
        Exception? reported = null;
        var observerFailure = new InvalidOperationException("JSON failure observer failed.");
        Action<Exception>? report = observerThrows ? error =>
        {
            reported = error;
            Assert.False(source.Disposed);
            Assert.Equal(1, source.Inputs[1].RetirementAttempts);
            throw observerFailure;
        } : null;
        var request = new ModelExportJobRequest(dump, report, owner);
        await using var job = new OwnedSequentialJob<ModelExportJobRequest, bool>(Operation());

        var terminal = await job.RunAsync(new SequentialOperationRequest<ModelExportJobRequest, bool>([request]),
            owner, token);

        Assert.Equal(OperationJobOutcome.Faulted, terminal.Outcome);
        Assert.Empty(terminal.Results);
        var dumpFailure = Assert.IsType<InvalidDataException>(observerThrows ? reported : terminal.ExecutionFailure);
        Assert.Contains(source.RetirementFailure.Message, dumpFailure.Message, StringComparison.Ordinal);
        if (observerThrows) Assert.Same(observerFailure, terminal.ExecutionFailure);
        Assert.Equal(2, source.Inputs[1].RetirementAttempts);
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.EnumerateFiles(directory.Root, ".multitool-export-*.tmp", SearchOption.AllDirectories));
        if (failures == 2)
        {
            Assert.Same(source.RetirementFailure, terminal.CleanupFailure);
            Assert.Same(owner, terminal.FailedInputOwner);
            Assert.False(source.Disposed);
            Assert.Equal(0, source.SourceRetirements);
            Assert.True(source.Inputs[1].CanRead);
            await job.DisposeAsync();
            Assert.Equal(2, source.Inputs[1].RetirementAttempts);
            await terminal.FailedInputOwner!.DisposeAsync();
        }
        else
        {
            Assert.Null(terminal.CleanupFailure);
            Assert.Null(terminal.FailedInputOwner);
        }
        await owner.DisposeAsync();

        Assert.True(source.Disposed);
        Assert.Equal(1, source.SourceRetirements);
        Assert.Equal(failures + 1, source.Inputs[1].RetirementAttempts);
        Assert.All(source.Inputs, stream => Assert.False(stream.CanRead));
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.EnumerateFiles(directory.Root, "*", SearchOption.AllDirectories));
    }

    /// <summary>Uses registered readers and real serializers with only physical-memory observations controlled.</summary>
    private static ModelExportJobOperation Operation() => new(new ModelSourceDumpOperation(Memory()),
        new ModelPackageOperation(ModelWorkflow.CreateReaders(), Memory()));

    /// <summary>Admits the tiny fixture without depending on unrelated applications' current memory consumption.</summary>
    private static ModelMemoryGate Memory() => new(() => new ModelMemorySample(64L * 1024 * 1024 * 1024));

    /// <summary>Maps the exact virtual occurrence to its physical source identity without creating a physical model.</summary>
    private static ModelInputItem Input(RetirementSource source, string root) =>
        ModelInputItem.File(new ModelSourceItem(source, source.Entry), Path.Combine(root, "source", "actor.ase"));

    /// <summary>Reads the existing small ASE fixture used by the package operation's integration tests.</summary>
    private static Task<byte[]> FixtureBytesAsync(CancellationToken token) => File.ReadAllBytesAsync(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "native-unlit-placements.ase"), token);

    /// <summary>Owns one exact fixture occurrence and refuses premature asynchronous source retirement.</summary>
    private sealed class RetirementSource : IAssetSource, IDisposable
    {
        private readonly byte[] _bytes;
        private readonly int _failures;

        /// <summary>Copies the tiny fixture payload and reserves controlled failures for its full-read stream.</summary>
        internal RetirementSource(byte[] bytes, int failures)
        {
            _bytes = bytes.ToArray();
            _failures = failures;
            Entry = new(new AssetReference(Id, "models/actor.ase", "source-entry-7"), _bytes.Length);
        }

        /// <inheritdoc />
        public string Id => "source-export-retirement";
        /// <inheritdoc />
        public string DisplayName => "Source export retirement fixture";
        /// <inheritdoc />
        public StringComparer PathComparer => StringComparer.Ordinal;
        /// <summary>The single original model occurrence.</summary>
        internal AssetEntry Entry { get; }
        /// <summary>Separately owned probe and full-read cursors.</summary>
        internal List<RetirementInput> Inputs { get; } = [];
        /// <summary>The exact failure retained independently from serialized cleanup diagnostics.</summary>
        internal IOException RetirementFailure { get; } = new("Controlled source input retirement failure.");
        /// <summary>Whether the exported source has retired through the actual owner.</summary>
        internal bool Disposed { get; private set; }
        /// <summary>Counts only real asynchronous owner retirement, excluding test teardown.</summary>
        internal int SourceRetirements { get; private set; }

        /// <inheritdoc />
        public async IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            ObjectDisposedException.ThrowIf(Disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (prefix is null || AssetPath.IsWithin(Entry.Reference.Path, prefix, PathComparer)) yield return Entry;
        }

        /// <inheritdoc />
        public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (reference != Entry.Reference) throw new FileNotFoundException("The original fixture occurrence is absent.");
            var stream = new RetirementInput(_bytes, Inputs.Count == 1 ? _failures : 0, RetirementFailure);
            Inputs.Add(stream);
            return ValueTask.FromResult<Stream>(stream);
        }

        /// <summary>Records source retirement only after every admitted reader has closed successfully.</summary>
        public ValueTask DisposeAsync()
        {
            SourceRetirements++;
            if (Inputs.Any(stream => stream.CanRead))
                return ValueTask.FromException(new InvalidOperationException("Source released before its input retired."));
            Disposed = true;
            return ValueTask.CompletedTask;
        }

        /// <summary>Closes fixture buffers during test teardown without simulating successful owner retirement.</summary>
        public void Dispose()
        {
            foreach (var stream in Inputs) stream.Dispose();
        }
    }

    /// <summary>Preserves the original open input across a specified number of asynchronous cleanup failures.</summary>
    private sealed class RetirementInput(byte[] bytes, int failures, IOException failure) : MemoryStream(bytes, writable: false)
    {
        /// <summary>The number of cleanup calls on this exact stream.</summary>
        internal int RetirementAttempts { get; private set; }

        /// <summary>Returns the controlled failure before closing, then permits the explicit owner retry.</summary>
        public override ValueTask DisposeAsync()
        {
            RetirementAttempts++;
            return RetirementAttempts <= failures ? ValueTask.FromException(failure) : base.DisposeAsync();
        }
    }
}
