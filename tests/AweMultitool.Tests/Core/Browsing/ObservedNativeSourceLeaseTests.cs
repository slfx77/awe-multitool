using System.Text.Json;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Diagnostics;
using Slfx77.Multitool.Core.Assets;
using Slfx77.Multitool.Core.Browsing;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Checks the actual session lease wrapper's delayed native retirement and observable completion.</summary>
public sealed class ObservedNativeSourceLeaseTests
{
    /// <summary>Source replacement cancels old work but cannot dispose its source before the native owner releases it.</summary>
    [Fact]
    public async Task ReplacementRetainsSourceUntilOneCompletedRelease()
    {
        var directory = Directory.CreateTempSubdirectory("awt-native-source-").FullName;
        try
        {
            var report = Path.Combine(directory, "trace.jsonl");
            await using var trace = new ViewerParityTrace(report);
            await using var session = new BrowserSession();
            var source = new DelayedSource(directory);
            await session.ReplaceAsync(source, TestContext.Current.CancellationToken);
            var lease = session.AcquireCurrent()!;
            var owner = new ObservedNativeSourceLease(lease, trace);
            await session.ReplaceAsync(new FolderAssetSource(directory), TestContext.Current.CancellationToken);
            Assert.True(lease.Snapshot.CancellationToken.IsCancellationRequested);
            Assert.Equal(0, source.DisposalCalls);
            var firstRelease = owner.DisposeAsync();
            var first = firstRelease.AsTask();
            var secondRelease = owner.DisposeAsync();
            var second = secondRelease.AsTask();
            Assert.Same(first, second);
            Assert.False(first.IsCompleted);
            Assert.Equal(1, source.DisposalCalls);
            source.CompleteDisposal();
            await first;
            await owner.DisposeAsync();
            await trace.DisposeAsync();
            var lines = await File.ReadAllLinesAsync(report, TestContext.Current.CancellationToken);
            var rows = lines.Select(static line => JsonDocument.Parse(line).RootElement.Clone()).ToArray();
            Assert.Single(rows, static row => row.GetProperty("kind").GetString() == "native-source-acquired");
            Assert.Single(rows, static row => row.GetProperty("kind").GetString() == "native-source-released");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    /// <summary>A real folder source whose test-controlled cleanup reveals premature release or duplicate invocation.</summary>
    private sealed class DelayedSource(string directory) : IAssetSource
    {
        private readonly FolderAssetSource _inner = new(directory);
        private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int DisposalCalls { get; private set; }
        public string Id => _inner.Id;
        public string DisplayName => _inner.DisplayName;
        public StringComparer PathComparer => _inner.PathComparer;
        /// <summary>Uses ordinary folder enumeration; no fake asset identity is introduced.</summary>
        public IAsyncEnumerable<AssetEntry> EnumerateAsync(string? prefix = null, CancellationToken cancellationToken = default) =>
            _inner.EnumerateAsync(prefix, cancellationToken);
        /// <summary>Uses ordinary folder streaming for any requested asset.</summary>
        public ValueTask<Stream> OpenReadAsync(AssetReference reference, CancellationToken cancellationToken = default) =>
            _inner.OpenReadAsync(reference, cancellationToken);
        /// <summary>Records entry to actual source cleanup before waiting for the test's completion signal.</summary>
        public async ValueTask DisposeAsync()
        {
            DisposalCalls++;
            await _completion.Task;
            await _inner.DisposeAsync();
        }
        /// <summary>Allows cleanup to complete after the test has verified both disposal callers are waiting.</summary>
        internal void CompleteDisposal() => _completion.TrySetResult();
    }
}
