// SPDX-License-Identifier: 0BSD
using System.CommandLine;
using System.Text.Json;
using AweMultitool.CLI;
using AweMultitool.Core.Formats.Mesh.Sources;

namespace AweMultitool.Tests.CLI;

/// <summary>Checks command admission and real serial batch publication without claiming native rendering.</summary>
public sealed class GenerateActorThumbnailsTests
{
    /// <summary>The actual render requests after the pre-existing output is skipped.</summary>
    private static readonly string[] MixedBatchRequests = ["b.gr2", "c.gr2", "d.gr2", "e.gr2"];

    /// <summary>The five distinct publication outcomes in source order.</summary>
    private static readonly string[] MixedBatchStatuses = ["skipped-existing", "generated", "cached", "unsupported", "failed"];

    /// <summary>The registered parser retains required output, explicit bounds and the original install/filter strings.</summary>
    [Fact]
    public void ParserPreservesDefaultsAndExplicitSelection()
    {
        var command = GenerateActorThumbnailsCommand.Create();
        var defaults = command.Parse(["game install", "--output", "portraits"]);
        Assert.Empty(defaults.Errors);
        Assert.Equal("game install", defaults.GetValue((Argument<string>)command.Arguments[0]));
        Assert.Equal("portraits", defaults.GetValue(Option<string>(command, "--output")));
        Assert.Equal(512, defaults.GetValue(Option<int>(command, "--size")));
        Assert.Equal(int.MaxValue, defaults.GetValue(Option<int>(command, "--limit")));
        Assert.Null(defaults.GetValue(Option<string?>(command, "--filter")));
        Assert.False(defaults.GetValue(Option<bool>(command, "--force")));

        var explicitValues = command.Parse(["game install", "-o", "selected portraits", "--size", "2048",
            "--limit", "2", "--filter", "People/SB", "--force"]);
        Assert.Empty(explicitValues.Errors);
        Assert.Equal("selected portraits", explicitValues.GetValue(Option<string>(command, "--output")));
        Assert.Equal(2048, explicitValues.GetValue(Option<int>(command, "--size")));
        Assert.Equal(2, explicitValues.GetValue(Option<int>(command, "--limit")));
        Assert.Equal("People/SB", explicitValues.GetValue(Option<string?>(command, "--filter")));
        Assert.True(explicitValues.GetValue(Option<bool>(command, "--force")));
        Assert.Empty(command.Parse(["game", "-o", "out", "--size", "1", "--limit", "1"]).Errors);
    }

    /// <summary>Invalid sizes and limits fail in the actual parser before install discovery or rendering.</summary>
    [Theory]
    [InlineData("--size", "0")]
    [InlineData("--size", "2049")]
    [InlineData("--size", "not-a-number")]
    [InlineData("--limit", "0")]
    [InlineData("--limit", "-1")]
    [InlineData("--limit", "2147483648")]
    public void ParserRejectsInvalidBounds(string option, string value)
    {
        Assert.NotEmpty(GenerateActorThumbnailsCommand.Create().Parse(["game", "-o", "out", option, value]).Errors);
    }

    /// <summary>A bare install or an option without its output value cannot start a batch.</summary>
    [Fact]
    public void ParserRequiresOutputAndInstall()
    {
        var command = GenerateActorThumbnailsCommand.Create();
        Assert.NotEmpty(command.Parse(["game"]).Errors);
        Assert.NotEmpty(command.Parse(["game", "--output"]).Errors);
        Assert.NotEmpty(command.Parse(["--output", "out"]).Errors);
    }

    /// <summary>Flat names are stable, path-safe and distinct when basenames, extensions or truncated stems coincide.</summary>
    [Fact]
    public void OutputNamesAreSafeStableAndDistinct()
    {
        Assert.Equal("actor-0466c5116dc4febf03d6279f.png", ActorThumbnailBatch.OutputName("models/actor.gr2"));
        Assert.Equal(ActorThumbnailBatch.OutputName("models/actor.gr2"),
            ActorThumbnailBatch.OutputName("models\\actor.gr2"));
        Assert.Equal(ActorThumbnailBatch.OutputName("models/actor.gr2", "install-A"),
            ActorThumbnailBatch.OutputName("models/actor.gr2", "install-A"));
        Assert.NotEqual(ActorThumbnailBatch.OutputName("models/actor.gr2", "install-A"),
            ActorThumbnailBatch.OutputName("models/actor.gr2", "install-B"));
        string[] identities = ["first/head.gr2", "second/head.gr2", "first/head.grn", "first/HEAD.gr2",
            "../../CON.gr2", "folder/a:b?\"*.gr2", "folder/演员.gr2", "folder/.gr2",
            "folder/" + new string('a', 70) + "1.gr2", "folder/" + new string('a', 70) + "2.gr2"];
        var names = identities.Select(identity => ActorThumbnailBatch.OutputName(identity)).ToArray();
        Assert.Equal(names.Length, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var name in names)
        {
            Assert.Equal(name, Path.GetFileName(name));
            Assert.Matches("^[A-Za-z0-9_-]+-[a-f0-9]{24}\\.png$", name);
            Assert.InRange(name.Length, 29, 77);
        }
    }

    /// <summary>Filtering precedes the limit, duplicate identities are attempted once, and partial failures do not overlap or stop later work.</summary>
    [Fact]
    public async Task BatchFiltersLimitsAndRetainsSerialPartialResults()
    {
        using var scratch = new Scratch();
        using var progress = new StringWriter();
        var calls = new List<string>();
        var active = 0;
        async Task<bool> Render(string identity, string path, int size, bool force, CancellationToken token)
        {
            Assert.Equal(1, Interlocked.Increment(ref active));
            try
            {
                calls.Add(identity);
                Assert.Equal(37, size);
                Assert.False(force);
                Assert.Equal(TestContext.Current.CancellationToken, token);
                await Task.Yield();
                if (identity == "actors/b.gr2") throw new IOException("Unreadable authored input.");
                if (identity == "actors/c.gr2") throw new NotSupportedException("No qualified actor region.");
                await File.WriteAllBytesAsync(path, new byte[] { 7 }, token);
                return false;
            }
            finally { Interlocked.Decrement(ref active); }
        }

        var code = await ActorThumbnailBatch.RunAsync(
            ["unrelated.gr2", "actors/d.gr2", "actors/c.gr2", "actors/a.gr2", "actors/b.gr2", "actors/a.gr2"],
            scratch.Output, 37, "ACTORS", 3, false, Render, progress, TestContext.Current.CancellationToken, "install-A");

        Assert.Equal(1, code);
        using var header = JsonDocument.Parse(File.ReadLines(Assert.Single(Directory.GetFiles(scratch.Output, "*.jsonl"))).First());
        Assert.Equal("batch", header.RootElement.GetProperty("type").GetString());
        Assert.Equal("install-A", header.RootElement.GetProperty("sourceId").GetString());
        Assert.Equal("ACTORS", header.RootElement.GetProperty("filter").GetString());
        Assert.Equal(3, header.RootElement.GetProperty("selected").GetInt32());
        Assert.Equal(37, header.RootElement.GetProperty("size").GetInt32());
        Assert.False(header.RootElement.GetProperty("force").GetBoolean());
        Assert.True(File.Exists(Path.Combine(scratch.Output, ActorThumbnailBatch.OutputName("actors/a.gr2", "install-A"))));
        Assert.Equal(new[] { "actors/a.gr2", "actors/b.gr2", "actors/c.gr2" }, calls);
        var rows = Report(scratch.Output);
        Assert.Equal(new[] { "generated", "failed", "unsupported" }, rows[..^1].Select(row => row.GetProperty("status").GetString()));
        Assert.Equal("Unreadable authored input.", rows[1].GetProperty("reason").GetString());
        Assert.Equal("No qualified actor region.", rows[2].GetProperty("reason").GetString());
        Assert.Equal(3, rows[^1].GetProperty("selected").GetInt32());
        Assert.Equal(1, rows[^1].GetProperty("generated").GetInt32());
        Assert.Equal(1, rows[^1].GetProperty("failed").GetInt32());
        Assert.Equal(1, rows[^1].GetProperty("unsupported").GetInt32());
        Assert.Equal(1, rows[^1].GetProperty("exitCode").GetInt32());
        Assert.Single(Directory.GetFiles(scratch.Output, "*.png"));
        Assert.Contains("Report: ", progress.ToString());
    }

    /// <summary>Existing outputs are skipped unless replacement is requested; replacement can reuse cached pixels.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BatchHonorsExistingOutputAndForce(bool force, bool cacheHit)
    {
        using var scratch = new Scratch();
        Directory.CreateDirectory(scratch.Output);
        const string identity = "people/演员.gr2";
        var path = Path.Combine(scratch.Output, ActorThumbnailBatch.OutputName(identity));
        await File.WriteAllBytesAsync(path, new byte[] { 1 }, TestContext.Current.CancellationToken);
        var calls = 0;
        using var progress = new StringWriter();
        var code = await ActorThumbnailBatch.RunAsync([identity], scratch.Output, 1, null, 1, force,
            async (actual, destination, size, overwrite, token) =>
            {
                calls++;
                Assert.Equal(identity, actual);
                Assert.Equal(path, destination);
                Assert.Equal(1, size);
                Assert.True(overwrite);
                await File.WriteAllBytesAsync(destination, new byte[] { 2 }, token);
                return cacheHit;
            }, progress, TestContext.Current.CancellationToken);

        Assert.Equal(0, code);
        Assert.Equal(force ? 1 : 0, calls);
        Assert.Equal(new byte[] { force ? (byte)2 : (byte)1 }, File.ReadAllBytes(path));
        var rows = Report(scratch.Output);
        Assert.Equal(identity, rows[0].GetProperty("source").GetString());
        var expectedStatus = "skipped-existing";
        if (force)
        {
            expectedStatus = cacheHit ? "cached" : "generated";
        }
        Assert.Equal(expectedStatus, rows[0].GetProperty("status").GetString());
        Assert.Equal(force && !cacheHit ? 1 : 0, rows[^1].GetProperty("generated").GetInt32());
        Assert.Equal(force && cacheHit ? 1 : 0, rows[^1].GetProperty("cached").GetInt32());
        Assert.Equal(force ? 0 : 1, rows[^1].GetProperty("skippedExisting").GetInt32());
    }

    /// <summary>Cached publication, rendering and existing outputs stay distinct even when later items fail.</summary>
    [Fact]
    public async Task BatchReportsCachedGeneratedAndExistingSeparately()
    {
        using var scratch = new Scratch();
        Directory.CreateDirectory(scratch.Output);
        var existing = Path.Combine(scratch.Output, ActorThumbnailBatch.OutputName("a.gr2"));
        await File.WriteAllBytesAsync(existing, new byte[] { 1 }, TestContext.Current.CancellationToken);
        var calls = new List<string>();
        using var progress = new StringWriter();
        var code = await ActorThumbnailBatch.RunAsync(["a.gr2", "b.gr2", "c.gr2", "d.gr2", "e.gr2"],
            scratch.Output, 64, null, 5, false, async (identity, path, _, _, token) =>
            {
                calls.Add(identity);
                if (identity == "d.gr2")
                {
                    throw new NotSupportedException("No qualified actor region.");
                }
                if (identity == "e.gr2")
                {
                    throw new IOException("PNG publication failed.");
                }
                await File.WriteAllBytesAsync(path, new byte[] { 2 }, token);
                return identity == "c.gr2";
            }, progress, TestContext.Current.CancellationToken);

        Assert.Equal(1, code);
        Assert.Equal(MixedBatchRequests, calls);
        var rows = Report(scratch.Output);
        Assert.Equal(MixedBatchStatuses,
            rows[..^1].Select(row => row.GetProperty("status").GetString()));
        foreach (var count in new[] { "generated", "cached", "skippedExisting", "unsupported", "failed" })
        {
            Assert.Equal(1, rows[^1].GetProperty(count).GetInt32());
        }
        Assert.Equal(new byte[] { 1 }, await File.ReadAllBytesAsync(existing, TestContext.Current.CancellationToken));
        Assert.Equal(3, Directory.GetFiles(scratch.Output, "*.png").Length);
        Assert.Contains("Generated 1; cached 1; existing 1; unsupported 1; failed 1.", progress.ToString());
    }

    /// <summary>Cancellation retains the completed image and flushed prior row, records the interrupted item, then stops.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BatchCancellationPersistsCompletedAndCanceledRows(bool cacheHit)
    {
        using var scratch = new Scratch();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var progress = new StringWriter();
        var calls = new List<string>();
        var code = await ActorThumbnailBatch.RunAsync(["a.gr2", "b.gr2", "c.gr2"], scratch.Output, 64, null, 3, false,
            async (identity, path, _, _, token) =>
            {
                calls.Add(identity);
                if (identity == "a.gr2")
                {
                    await File.WriteAllBytesAsync(path, new byte[] { 3 }, token);
                    return cacheHit;
                }
                // Read while the real report writer remains open: the first completed row must already be flushed.
                using var input = new FileStream(Assert.Single(Directory.GetFiles(scratch.Output, "*.jsonl")),
                    FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(input);
                var persisted = (await reader.ReadToEndAsync(token)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                Assert.Equal(2, persisted.Length);
                using var completed = JsonDocument.Parse(persisted[1]);
                Assert.Equal("a.gr2", completed.RootElement.GetProperty("source").GetString());
                Assert.Equal(cacheHit ? "cached" : "generated", completed.RootElement.GetProperty("status").GetString());
                cancellation.Cancel();
                token.ThrowIfCancellationRequested();
                return false;
            }, progress, cancellation.Token);

        Assert.Equal(130, code);
        Assert.Equal(new[] { "a.gr2", "b.gr2" }, calls);
        var rows = Report(scratch.Output);
        Assert.Equal(3, rows.Length);
        Assert.Equal(cacheHit ? "cached" : "generated", rows[0].GetProperty("status").GetString());
        Assert.Equal("canceled", rows[1].GetProperty("status").GetString());
        Assert.True(rows[^1].GetProperty("canceled").GetBoolean());
        Assert.Equal(cacheHit ? 0 : 1, rows[^1].GetProperty("generated").GetInt32());
        Assert.Equal(cacheHit ? 1 : 0, rows[^1].GetProperty("cached").GetInt32());
        Assert.Equal(130, rows[^1].GetProperty("exitCode").GetInt32());
        Assert.Single(Directory.GetFiles(scratch.Output, "*.png"));
    }

    /// <summary>An already canceled request creates neither output nor report and retains its exact token.</summary>
    [Fact]
    public async Task BatchPreCancellationDoesNotCreateOutput()
    {
        using var scratch = new Scratch();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ActorThumbnailBatch.RunAsync(
            ["actor.gr2"], scratch.Output, 512, null, 1, false, NeverRender, TextWriter.Null, cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.False(Directory.Exists(scratch.Output));
    }

    /// <summary>The batch independently validates size and selection limits before output publication.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(2049, 1)]
    [InlineData(512, 0)]
    [InlineData(512, -1)]
    public async Task BatchRejectsInvalidBoundsBeforeOutput(int size, int limit)
    {
        using var scratch = new Scratch();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ActorThumbnailBatch.RunAsync(["actor.gr2"],
            scratch.Output, size, null, limit, false, NeverRender, TextWriter.Null, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(scratch.Output));
    }

    /// <summary>An empty selection and an entirely unsupported selection have explicit no-result reports.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BatchReportsNoSupportedResult(bool unsupported)
    {
        using var scratch = new Scratch();
        var code = await ActorThumbnailBatch.RunAsync(unsupported ? ["prop.gr2"] : [], scratch.Output, 512, null, 2, false,
            (_, _, _, _, _) => throw new NotSupportedException("This is a prop."), TextWriter.Null,
            TestContext.Current.CancellationToken);
        Assert.Equal(2, code);
        var rows = Report(scratch.Output);
        Assert.Equal(unsupported ? 2 : 1, rows.Length);
        Assert.Equal(unsupported ? 1 : 0, rows[^1].GetProperty("unsupported").GetInt32());
        Assert.Equal(0, rows[^1].GetProperty("generated").GetInt32());
        Assert.Equal(2, rows[^1].GetProperty("exitCode").GetInt32());
        Assert.Empty(Directory.GetFiles(scratch.Output, "*.png"));
    }

    /// <summary>Unfinished native ownership is fatal and cannot be mistaken for an ordinary recoverable I/O item.</summary>
    [Fact]
    public async Task BatchDoesNotSwallowRetirementFailure()
    {
        using var scratch = new Scratch();
        var owner = new RetainedOwner();
        var expected = new ModelSourceRetirementException("Retirement failed.", owner, new IOException("cleanup"));
        var calls = 0;
        var actual = await Assert.ThrowsAsync<ModelSourceRetirementException>(() => ActorThumbnailBatch.RunAsync(
            ["a.gr2", "b.gr2"], scratch.Output, 512, null, 2, false,
            (_, _, _, _, _) => { calls++; throw expected; }, TextWriter.Null, TestContext.Current.CancellationToken));
        Assert.Same(expected, actual);
        Assert.Same(owner, actual.RetainedInputOwner);
        Assert.Equal(1, calls);
        Assert.Equal(0, owner.DisposeCalls);
        await owner.DisposeAsync();
    }

    /// <summary>The command preserves completed and partial batch results without rerunning the renderer.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(130)]
    public async Task CommandPreservesBatchResult(int expected)
    {
        using var error = new StringWriter();
        var calls = 0;
        var code = await GenerateActorThumbnailsCommand.ExecuteAsync(token =>
        {
            calls++;
            Assert.Equal(TestContext.Current.CancellationToken, token);
            return Task.FromResult(expected);
        }, error, TestContext.Current.CancellationToken);
        Assert.Equal(expected, code);
        Assert.Equal(1, calls);
        Assert.Equal(string.Empty, error.ToString());
    }

    /// <summary>Ordinary input failures retain the concise nonzero exit behavior.</summary>
    [Fact]
    public async Task CommandReportsOrdinaryInputFailure()
    {
        using var error = new StringWriter();
        var code = await GenerateActorThumbnailsCommand.ExecuteAsync(
            _ => Task.FromException<int>(new IOException("Unreadable actor source.")), error,
            TestContext.Current.CancellationToken);
        Assert.Equal(1, code);
        Assert.Equal("Unreadable actor source." + Environment.NewLine, error.ToString());
    }

    /// <summary>Only cancellation requested by this invocation becomes exit 130.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommandDistinguishesRequestedCancellation(bool requested)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        if (requested)
        {
            await cancellation.CancelAsync();
        }
        using var error = new StringWriter();
        var expected = new OperationCanceledException("Canceled batch.", cancellation.Token);
        var run = GenerateActorThumbnailsCommand.ExecuteAsync(_ => Task.FromException<int>(expected), error,
            cancellation.Token);
        if (requested)
        {
            Assert.Equal(130, await run);
        }
        else
        {
            Assert.Same(expected, await Assert.ThrowsAsync<OperationCanceledException>(() => run));
        }
        Assert.Equal(string.Empty, error.ToString());
    }

    /// <summary>Cleanup retries once even after cancellation, preserving the original failure and completed outputs.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommandRetriesRetainedOwnerWithoutRestartingBatch(bool canceled)
    {
        using var scratch = new Scratch();
        Directory.CreateDirectory(scratch.Output);
        var completed = Path.Combine(scratch.Output, "completed.png");
        await File.WriteAllBytesAsync(completed, new byte[] { 1, 2, 3 }, TestContext.Current.CancellationToken);
        var report = Path.Combine(scratch.Output, "completed.jsonl");
        await File.WriteAllTextAsync(report, "completed row\n", TestContext.Current.CancellationToken);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        if (canceled)
        {
            await cancellation.CancelAsync();
        }
        using var error = new StringWriter();
        await using var owner = new RetainedOwner();
        var execution = canceled ? (Exception)new OperationCanceledException(cancellation.Token) : new IOException("Render failed.");
        var expected = new ModelSourceRetirementException("Unfinished inputs.", owner, new IOException("Cleanup failed."), execution);
        var calls = 0;
        var code = await GenerateActorThumbnailsCommand.ExecuteAsync(_ =>
        {
            calls++;
            return Task.FromException<int>(expected);
        }, error, cancellation.Token);
        Assert.Equal(1, code);
        Assert.Equal(1, calls);
        Assert.Equal(1, owner.DisposeCalls);
        Assert.Equal(expected.ToString() + Environment.NewLine, error.ToString());
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(completed, TestContext.Current.CancellationToken));
        Assert.Equal("completed row\n", await File.ReadAllTextAsync(report, TestContext.Current.CancellationToken));
    }

    /// <summary>A failed retry remains an actionable ownership failure containing the original and retry exceptions.</summary>
    [Fact]
    public async Task CommandPreservesOwnerWhenCleanupRetryFails()
    {
        using var error = new StringWriter();
        var retryFailure = new IOException("Retry failed.");
        var owner = new RetainedOwner { Failure = retryFailure };
        var expected = new ModelSourceRetirementException("Initial cleanup failed.", owner, new IOException("Cleanup failed."));
        var calls = 0;
        try
        {
            var actual = await Assert.ThrowsAsync<ModelSourceRetirementException>(() =>
                GenerateActorThumbnailsCommand.ExecuteAsync(_ =>
                {
                    calls++;
                    return Task.FromException<int>(expected);
                }, error, TestContext.Current.CancellationToken));
            Assert.Same(owner, actual.RetainedInputOwner);
            var failures = Assert.IsType<AggregateException>(actual.InnerException);
            Assert.Equal(2, failures.InnerExceptions.Count);
            Assert.Same(expected, failures.InnerExceptions[0]);
            Assert.Same(retryFailure, failures.InnerExceptions[1]);
            Assert.Equal(1, calls);
            Assert.Equal(1, owner.DisposeCalls);
            Assert.Equal(string.Empty, error.ToString());
        }
        finally
        {
            owner.Failure = null;
            await owner.DisposeAsync();
        }
    }

    private static Task<bool> NeverRender(string identity, string output, int size, bool force, CancellationToken token) =>
        throw new InvalidOperationException("Rejected work reached the renderer.");

    private static JsonElement[] Report(string output) => File.ReadAllLines(Assert.Single(Directory.GetFiles(output, "*.jsonl")))
        .Skip(1).Select(line => { using var document = JsonDocument.Parse(line); return document.RootElement.Clone(); }).ToArray();

    private static Option<T> Option<T>(Command command, string name) =>
        command.Options.OfType<Option<T>>().Single(option => option.Name == name || option.Aliases.Contains(name));

    private sealed class RetainedOwner : IAsyncDisposable
    {
        internal int DisposeCalls { get; private set; }
        internal Exception? Failure { get; set; }
        public ValueTask DisposeAsync()
        {
            DisposeCalls++;
            return Failure is { } failure ? ValueTask.FromException(failure) : ValueTask.CompletedTask;
        }
    }

    private sealed class Scratch : IDisposable
    {
        internal string Output { get; } = Path.Combine(Path.GetTempPath(), "awe-actor-batch-" + Guid.NewGuid().ToString("N"));
        public void Dispose() { if (Directory.Exists(Output)) Directory.Delete(Output, recursive: true); }
    }
}
