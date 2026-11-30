// SPDX-License-Identifier: 0BSD
using AweMultitool.CLI;
using AweMultitool.Tests.Core.Formats.Granny;
using AweMultitool.Tests.Core.Formats.Mesh;
using AweMultitool.Tests.Core.Operations;
using Spectre.Console;

namespace AweMultitool.Tests.CLI;

/// <summary>Preserves command-level preparation policies while portable operations replace direct parser calls.</summary>
[Collection(GrannyCommandConsoleScope.Name)]
public sealed class GrannyCommandPreparationTests
{
    /// <summary>Own-animation requests retain the CLI's static-model fallback, including byte-sniffed nonstandard filenames.</summary>
    /// <param name="extension">The source label, which does not select the actual parser.</param>
    /// <param name="animate">Whether the existing own-animation switch is supplied.</param>
    [Theory]
    [InlineData(".grn", false)]
    [InlineData(".grn", true)]
    [InlineData(".bin", true)]
    public void ModelWithoutOwnClipPreservesStaticExport(string extension, bool animate)
    {
        using var directory = CreateDirectory();
        var model = Path.Combine(directory.Root, "actor" + extension);
        File.WriteAllBytes(model, ModelBytes());
        var destination = Path.Combine(directory.Root, "output");

        var result = Capture(() => GrannyCommand.Execute(model, destination, animate, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("1 model(s)", result.Output, StringComparison.Ordinal);
        Assert.Contains("1 triangle(s)", result.Output, StringComparison.Ordinal);
        Assert.Contains("1 exported", result.Output, StringComparison.Ordinal);
        if (animate) Assert.Contains("0 animated", result.Output, StringComparison.Ordinal);
        else Assert.DoesNotContain("animated", result.Output, StringComparison.Ordinal);
        GlbAssert.IsValid(File.ReadAllBytes(Path.Combine(destination, "actor.glb")), "static Granny command");
        using var released = new FileStream(model, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(released.Length > 0);
    }

    /// <summary>A malformed earlier model reports failure while preserving the later successful model's relative destination.</summary>
    [Fact]
    public void BatchFailureKeepsSuccessfulExportsAndSummary()
    {
        using var directory = CreateDirectory();
        var source = Path.Combine(directory.Root, "source");
        var nested = Path.Combine(source, "nested");
        Directory.CreateDirectory(nested);
        File.WriteAllBytes(Path.Combine(source, "a-broken.gr2"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(nested, "actor.grn"), ModelBytes());
        var destination = Path.Combine(directory.Root, "output");

        var result = Capture(() => GrannyCommand.Execute(source, destination, false, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("a-broken.gr2", result.Output, StringComparison.Ordinal);
        Assert.Contains("1 model(s)", result.Output, StringComparison.Ordinal);
        Assert.Contains("1 exported", result.Output, StringComparison.Ordinal);
        var output = Assert.Single(Directory.GetFiles(destination, "*.glb", SearchOption.AllDirectories));
        Assert.Equal(Path.Combine(destination, "nested", "actor.glb"), output);
        GlbAssert.IsValid(File.ReadAllBytes(output), "surviving Granny batch output");
    }

    /// <summary>Explicit malformed Granny 2 animation is diagnosed before a malformed model or any output is prepared.</summary>
    [Fact]
    public void AnimationPreflightPrecedesModelPreparation()
    {
        using var directory = CreateDirectory();
        var model = Path.Combine(directory.Root, "bad-model.gr2");
        var animation = Path.Combine(directory.Root, "bad-clip.gr2");
        File.WriteAllBytes(model, [1]);
        File.WriteAllBytes(animation, [2]);
        var destination = Path.Combine(directory.Root, "output");

        var result = Capture(() => GrannyCommand.Execute(model, destination, false, animation, false,
            TestContext.Current.CancellationToken));

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("bad-clip.gr2 is not a Granny 2 file.", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("bad-model.gr2:", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("model(s)", result.Output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(destination));
    }

    /// <summary>An already canceled request preserves its cancellation token without validating paths or creating outputs.</summary>
    [Fact]
    public void CancellationPrecedesInputLookup()
    {
        using var directory = new ModelExportTestDirectory();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.Cancel();
        var failure = Assert.Throws<OperationCanceledException>(() => GrannyCommand.Execute(
            Path.Combine(directory.Root, "absent.grn"), Path.Combine(directory.Root, "output"),
            false, false, cancellation.Token));
        Assert.Equal(cancellation.Token, failure.CancellationToken);
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Serializes a real one-triangle Granny 1 container with a bone and no authored animation.</summary>
    /// <returns>Small independent fixture bytes requiring no private corpus.</returns>
    private static byte[] ModelBytes() => GrannyModelSourceFixture.Encode(
        GrnModelBuilderTests.BoneModel([GrnModelBuilderTests.BonePayload(0)]));

    /// <summary>Creates one directory under the existing test owner's validated cleanup root.</summary>
    /// <returns>The owner of all fixture and output files for one case.</returns>
    private static ModelExportTestDirectory CreateDirectory()
    {
        var owner = new ModelExportTestDirectory();
        Directory.CreateDirectory(owner.Root);
        return owner;
    }

    /// <summary>Captures the command's existing human-readable result without retaining or replacing the process console.</summary>
    /// <param name="execute">The synchronous command invocation.</param>
    /// <returns>Exit code and whitespace-normalized text.</returns>
    private static (int ExitCode, string Output) Capture(Func<int> execute)
    {
        var previous = AnsiConsole.Console;
        using var writer = new StringWriter();
        AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(writer),
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors
        });
        try { return (execute(), string.Join(' ', writer.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))); }
        finally { AnsiConsole.Console = previous; }
    }
}
