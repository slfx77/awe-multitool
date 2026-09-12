using AweMultitool.Core.Browsing;
using Slfx77.Multitool.Core.Assets;
using Xunit;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Verifies source replacement, refresh, cancellation, and lease ownership independently of WinUI.</summary>
public sealed class ExploreWorkspaceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "AweExplore-" + Guid.NewGuid().ToString("N"));

    public ExploreWorkspaceTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public async Task ReplacementCancelsPreviousGenerationAndRetainsItsLeasedReader()
    {
        var token = TestContext.Current.CancellationToken;
        var first = Directory.CreateDirectory(Path.Combine(_root, "first")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(_root, "second")).FullName;
        await File.WriteAllTextAsync(Path.Combine(first, "asset.txt"), "first", token);
        await using var workspace = new ExploreWorkspace();
        var changes = 0;
        workspace.Changed += (_, _) => changes++;
        await workspace.OpenFolderAsync(first, cancellationToken: token);
        await using var lease = workspace.Session.AcquireCurrent();
        Assert.NotNull(lease);
        var previous = lease.Snapshot;
        await workspace.OpenFolderAsync(second, cancellationToken: token);
        Assert.Equal(2, changes);
        Assert.Equal(second, workspace.Folder);
        Assert.True(previous.CancellationToken.IsCancellationRequested);
        Assert.False(workspace.Session.IsCurrent(previous));
        await using var stream = await previous.Source.OpenReadAsync(new AssetReference(previous.Source.Id, "asset.txt"), token);
        using var reader = new StreamReader(stream);
        Assert.Equal("first", await reader.ReadToEndAsync(token));
    }

    [Fact]
    public async Task RetirementCallbackFailureDoesNotDisposeThePublishedSource()
    {
        var token = TestContext.Current.CancellationToken;
        var first = Directory.CreateDirectory(Path.Combine(_root, "first")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(_root, "second")).FullName;
        await File.WriteAllTextAsync(Path.Combine(second, "asset.txt"), "second", token);
        await using var workspace = new ExploreWorkspace();
        await workspace.OpenFolderAsync(first, cancellationToken: token);
        await using var lease = workspace.Session.AcquireCurrent();
        using var registration = lease!.Snapshot.CancellationToken.Register(() => throw new InvalidOperationException("retirement callback"));
        await Assert.ThrowsAsync<AggregateException>(() => workspace.OpenFolderAsync(second, cancellationToken: token));
        Assert.Equal(second, workspace.Folder);
        var current = workspace.Session.Current!;
        await using var stream = await current.Source.OpenReadAsync(new AssetReference(current.Source.Id, "asset.txt"), token);
        using var reader = new StreamReader(stream);
        Assert.Equal("second", await reader.ReadToEndAsync(token));
    }

    [Fact]
    public async Task ReopeningSamePathIsStableButRefreshCreatesNewGeneration()
    {
        var token = TestContext.Current.CancellationToken;
        await using var workspace = new ExploreWorkspace();
        await workspace.OpenFolderAsync(_root, cancellationToken: token);
        var previous = workspace.Session.Current;
        await workspace.OpenFolderAsync(_root, cancellationToken: token);
        Assert.Same(previous, workspace.Session.Current);
        await workspace.OpenFolderAsync(_root, refresh: true, cancellationToken: token);
        Assert.NotSame(previous, workspace.Session.Current);
        Assert.True(previous!.CancellationToken.IsCancellationRequested);
    }

    [Fact]
    public async Task InvalidOrCanceledOpenPreservesTheExistingSource()
    {
        await using var workspace = new ExploreWorkspace();
        await workspace.OpenFolderAsync(_root, cancellationToken: TestContext.Current.CancellationToken);
        var original = workspace.Session.Current;
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => workspace.OpenFolderAsync(Path.Combine(_root, "missing"), cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => workspace.OpenFolderAsync(_root, true, new CancellationToken(true)));
        Assert.Same(original, workspace.Session.Current);
        Assert.False(original!.CancellationToken.IsCancellationRequested);
    }
}
