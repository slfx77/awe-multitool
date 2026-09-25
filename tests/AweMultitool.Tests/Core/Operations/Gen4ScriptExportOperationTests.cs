// SPDX-License-Identifier: 0BSD
using System.Text;
using AweMultitool.Core.Browsing;
using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Core.Operations;
using Slfx77.Multitool.Core.Operations;

namespace AweMultitool.Tests.Core.Operations;

/// <summary>Checks native script-job adoption of existing generation-4 serializers without source rereads or duplicate publication.</summary>
public sealed class Gen4ScriptExportOperationTests
{
    /// <summary>Captured definitions and scripts preserve the entity writer's exact decoded bytes after the original source is deleted.</summary>
    /// <param name="definition">Whether to export a definition instead of a script.</param>
    /// <returns>Completion after both existing and new entry points publish equivalent, independently expected UTF-8 text.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CapturedMetadataMatchesEntityWriterWithoutRereadingSource(bool definition)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var captured = await CaptureAndDeleteAsync(input, definition ? "actor.def" : "actor.txt", definition,
            definition ? "Condition1=rollover\r\nCaption=caf\u00e9 \u0080\r\ncondition1=click\n" :
                " \t*entr\u00e9e\r\n  TaLK caf\u00e9 \u0091q\u0092\r\nSET first 1\r SET next 2\n", token);
        var expected = Path.Combine(directory.Root, "entity.txt");
        var actual = Path.Combine(directory.Root, "selected.custom");
        var synchronous = Path.Combine(directory.Root, "synchronous.custom");
        var entityRequest = definition ? new EntityRecordExportRequest(captured.Definition!, expected) :
            new EntityRecordExportRequest(captured.Script!, expected);
        Assert.True(await new EntityRecordExportOperation().ExecuteAsync(entityRequest, token));

        Assert.True(await new ScriptExportOperation().ExecuteAsync(new ScriptExportRequest(captured, actual), token));
        Assert.True(ScriptExportOperation.Execute(new ScriptExportRequest(captured, synchronous), token));

        var expectedText = definition ? "Condition1=click\nCaption=café €\n" :
            " \t*entrée\n  TaLK café ‘q’\nSET first 1\r SET next 2\n";
        var expectedBytes = Encoding.UTF8.GetBytes(expectedText);
        Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(expected, token));
        Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(actual, token));
        Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(synchronous, token));
        Assert.False(File.Exists(captured.Path));
    }

    /// <summary>Duplicate basenames retain relative folders and same-stem definitions and scripts retain distinct suffixes.</summary>
    /// <returns>Completion after all three captured occurrences have separate outputs and unchanged source-relative names.</returns>
    [Fact]
    public async Task RelativeOutputsKeepDuplicateNamesAndBothFormats()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var output = Path.Combine(directory.Root, "output");
        var first = await CaptureAndDeleteAsync(input, Path.Combine("area-a", "same.DEF"), true, "Name=first", token);
        var second = await CaptureAndDeleteAsync(input, Path.Combine("area-b", "same.def"), true, "Name=second", token);
        var script = await CaptureAndDeleteAsync(input, Path.Combine("area-a", "same.TXT"), false, "PRINT script", token);
        var operation = new ScriptExportOperation();

        foreach (var source in new[] { first, second, script })
            Assert.True(await operation.ExecuteAsync(new ScriptExportRequest(source, output, input, source.Path), token));

        Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        Assert.Equal("Name=first\n", await File.ReadAllTextAsync(Path.Combine(output, "area-a", "same.def.txt"), token));
        Assert.Equal("Name=second\n", await File.ReadAllTextAsync(Path.Combine(output, "area-b", "same.def.txt"), token));
        Assert.Equal("PRINT script\n", await File.ReadAllTextAsync(Path.Combine(output, "area-a", "same.script.txt"), token));
    }

    /// <summary>Sources outside the captured scan root keep the established filename fallback rather than traversing outside output.</summary>
    /// <returns>Completion after the selected output root contains the only published file.</returns>
    [Fact]
    public async Task OutsideRootUsesFilenameFallback()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var captured = await CaptureAndDeleteAsync(Path.Combine(directory.Root, "other"), "actor.def", true, "Name=actor", token);
        var output = Path.Combine(directory.Root, "output");

        Assert.True(await new ScriptExportOperation().ExecuteAsync(new ScriptExportRequest(captured, output,
            Path.Combine(directory.Root, "captured-root"), captured.Path), token));

        Assert.Equal(Path.Combine(output, "actor.def.txt"), Assert.Single(Directory.GetFiles(output)));
        Assert.Equal("Name=actor\n", await File.ReadAllTextAsync(Path.Combine(output, "actor.def.txt"), token));
        Assert.False(File.Exists(Path.Combine(directory.Root, "other", "actor.def.txt")));
    }

    /// <summary>Pre-canceled generation-4 exports preserve previous destination bytes and create no staged files.</summary>
    /// <param name="definition">Whether the canceled source contains a definition or script.</param>
    /// <returns>Completion after token identity, existing output and absent new output directories are checked.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationPreservesExistingOutput(bool definition)
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var captured = await CaptureAndDeleteAsync(input, definition ? "actor.def" : "actor.txt", definition,
            definition ? "Name=actor" : "PRINT actor", token);
        var output = Path.Combine(directory.Root, "output");
        Directory.CreateDirectory(output);
        var destination = Path.Combine(output, definition ? "actor.def.txt" : "actor.script.txt");
        byte[] original = [0xef, 0xbb, 0xbf, 0x00, 0xff];
        await File.WriteAllBytesAsync(destination, original, token);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancellation.CancelAsync();
        var operation = new ScriptExportOperation();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(
            new ScriptExportRequest(captured, output, input, captured.Path), cancellation.Token));
        var newOutput = Path.Combine(directory.Root, "new-output");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.ExecuteAsync(
            new ScriptExportRequest(captured, newOutput, input, captured.Path), cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(original, await File.ReadAllBytesAsync(destination, token));
        Assert.Equal(destination, Assert.Single(Directory.GetFiles(output)));
        Assert.False(Directory.Exists(newOutput));
    }

    /// <summary>The shared recovery wrapper preserves later script and definition exports after an expected first publication failure.</summary>
    /// <returns>Completion after all item outcomes, existing content and staged cleanup are checked.</returns>
    [Fact]
    public async Task RecoverableBatchRetainsSuccessfulOutputsAfterFirstFailure()
    {
        var token = TestContext.Current.CancellationToken;
        using var directory = new ModelExportTestDirectory();
        var input = Path.Combine(directory.Root, "input");
        var output = Path.Combine(directory.Root, "output");
        var denied = await CaptureAndDeleteAsync(input, Path.Combine("area", "actor.def"), true, "Name=denied", token);
        var script = await CaptureAndDeleteAsync(input, Path.Combine("area", "actor.txt"), false, "PRINT kept", token);
        var definition = await CaptureAndDeleteAsync(input, Path.Combine("area", "other.def"), true, "Name=kept", token);
        var blocked = Path.Combine(output, "area", "actor.def.txt");
        Directory.CreateDirectory(blocked);
        var sentinel = Path.Combine(blocked, "keep");
        byte[] original = [0x13, 0x37];
        await File.WriteAllBytesAsync(sentinel, original, token);
        var requests = new[] { denied, script, definition }.Select(source =>
            new ScriptExportRequest(source, output, input, source.Path));
        await using var job = new OwnedSequentialJob<ScriptExportRequest, OperationAttempt<bool>>(
            new RecoverableOperation<ScriptExportRequest, bool>(new ScriptExportOperation(),
                error => error is IOException or UnauthorizedAccessException or InvalidDataException));

        var result = await job.RunAsync(new SequentialOperationRequest<ScriptExportRequest, OperationAttempt<bool>>(requests),
            cancellationToken: token);

        Assert.Equal(OperationJobOutcome.Completed, result.Outcome);
        Assert.Null(result.ExecutionFailure);
        Assert.Equal([false, true, true], result.Results.Select(item => item.Result.IsSuccess));
        Assert.True(result.Results[0].Result.Failure is IOException or UnauthorizedAccessException);
        Assert.True(result.Results[1].Result.Value);
        Assert.True(result.Results[2].Result.Value);
        Assert.Equal(original, await File.ReadAllBytesAsync(sentinel, token));
        Assert.Equal("PRINT kept\n", await File.ReadAllTextAsync(Path.Combine(output, "area", "actor.script.txt"), token));
        Assert.Equal("Name=kept\n", await File.ReadAllTextAsync(Path.Combine(output, "area", "other.def.txt"), token));
        Assert.Equal(3, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);
        Assert.Empty(Directory.GetFiles(output, ".multitool-export-*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>Parses exact Windows-1252 fixture bytes, closes its input and removes only that owned file before export.</summary>
    /// <param name="root">The test-owned input directory.</param>
    /// <param name="relative">The controlled relative identity below that directory.</param>
    /// <param name="definition">Whether to parse a definition instead of a script.</param>
    /// <param name="encodedText">Exact source byte values represented by Latin-1 code units, including Windows-1252 C1 values.</param>
    /// <param name="cancellationToken">The test lifetime for writing and parsing.</param>
    /// <returns>Decoded metadata whose source path can no longer be reopened.</returns>
    private static async Task<Gen4TextSource> CaptureAndDeleteAsync(string root, string relative, bool definition,
        string encodedText, CancellationToken cancellationToken)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, Encoding.Latin1.GetBytes(encodedText), cancellationToken);
        Gen4TextSource captured;
        using (var stream = File.OpenRead(path))
            captured = definition
                ? new Gen4TextSource(path, DefFile.Parse(stream, Path.GetFileName(path), cancellationToken))
                : new Gen4TextSource(path, Gen4ScriptFile.Parse(stream, Path.GetFileName(path), cancellationToken));
        File.Delete(path);
        Assert.False(File.Exists(path));
        return captured;
    }
}
