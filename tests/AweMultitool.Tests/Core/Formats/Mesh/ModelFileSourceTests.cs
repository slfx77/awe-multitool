// SPDX-License-Identifier: 0BSD
using AweMultitool.Core.Formats.Mesh.Sources;
using AweMultitool.Tests.Core.Operations;
using Slfx77.Multitool.Core.Models.Export;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Tests.Core.Formats.Mesh;

/// <summary>Checks companion-root ownership without invoking model decoding or changing named-output conventions.</summary>
public sealed class ModelFileSourceTests
{
    /// <summary>Broader companion scope changes source identity while preserving the original output name and physical collision path.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NamedInputPreservesOutputMappingAndRetiresItsOwner(bool explicitRoot)
    {
        using var directory = new ModelExportTestDirectory();
        var input = await WriteAsync(directory.Root, "models/body.grn", "model");
        await using var source = await ModelFileSource.OpenAsync(input, explicitRoot ? directory.Root : null,
            TestContext.Current.CancellationToken);
        Assert.Equal(explicitRoot ? "models/body.grn" : "body.grn", source.Input.Source.Reference.Path);
        Assert.Equal(Path.GetFullPath(input), source.Input.PhysicalInputPath);
        Assert.Equal("body.grn", source.Input.RelativePath);
        Assert.Equal(ModelInputOrigin.NamedFile, source.Input.Origin);
        Assert.True(source.Input.ExplicitlyNamed);
        Assert.Null(source.Input.InputDirectory);
        await using (var stream = await source.Input.Source.OpenReadAsync(TestContext.Current.CancellationToken))
            Assert.Equal((int)'m', stream.ReadByte());
        await source.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => source.Input.Source.OpenReadAsync(
            TestContext.Current.CancellationToken).AsTask());
    }

    /// <summary>An explicit animation folder selects its exact bytes despite a same-named model-directory companion.</summary>
    [Fact]
    public async Task ExplicitRootResolvesSelectedAnimationAcrossFolders()
    {
        using var directory = new ModelExportTestDirectory();
        var input = await WriteAsync(directory.Root, "models/body.grn", "model");
        await WriteAsync(directory.Root, "models/idle.grn", "sibling");
        await WriteAsync(directory.Root, "animations/idle.grn", "selected");
        await using var source = await ModelFileSource.OpenAsync(input, directory.Root, TestContext.Current.CancellationToken);
        using var unusedInput = new MemoryStream();
        await using var cache = new AseModelReadCache();
        var context = new ModelReadContext(source.Input.Source, unusedInput, cache,
            appOptions: new Dictionary<string, string>
            { [GrannyModelSourceOptions.AnimationSourceOption] = "animations/idle.grn" });
        var selected = GrannyModelSourceOptions.ResolveAnimation(context, TestContext.Current.CancellationToken);
        Assert.NotNull(selected);
        Assert.Equal("animations/idle.grn", selected.Reference.Path);
        Assert.Equal(source.Source.Id, selected.Reference.SourceId);
        await using var stream = await selected.OpenReadAsync(TestContext.Current.CancellationToken);
        using var text = new StreamReader(stream);
        Assert.Equal("selected", await text.ReadToEndAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A similarly prefixed neighboring directory does not become part of an explicitly retained root.</summary>
    [Fact]
    public async Task RootCannotGrantAccessToAnOutsideModel()
    {
        using var directory = new ModelExportTestDirectory();
        var root = Path.Combine(directory.Root, "game");
        Directory.CreateDirectory(root);
        var outside = await WriteAsync(directory.Root, "game-other/body.grn", "outside");
        await Assert.ThrowsAsync<ArgumentException>(() => ModelFileSource.OpenAsync(outside, root,
            TestContext.Current.CancellationToken).AsTask());
    }

    /// <summary>The historical containing-folder default cannot resolve a clip by escaping into its parent's tree.</summary>
    [Fact]
    public async Task DefaultRootKeepsCompanionTraversalBounded()
    {
        using var directory = new ModelExportTestDirectory();
        var input = await WriteAsync(directory.Root, "models/body.grn", "model");
        await WriteAsync(directory.Root, "animations/idle.grn", "outside-default-root");
        await using var source = await ModelFileSource.OpenAsync(input, null, TestContext.Current.CancellationToken);
        using var unusedInput = new MemoryStream();
        await using var cache = new AseModelReadCache();
        var context = new ModelReadContext(source.Input.Source, unusedInput, cache,
            appOptions: new Dictionary<string, string>
            { [GrannyModelSourceOptions.AnimationSourceOption] = "../animations/idle.grn" });
        Assert.Throws<ArgumentException>(() => GrannyModelSourceOptions.ResolveAnimation(context,
            TestContext.Current.CancellationToken));
    }

    /// <summary>Cancellation wins before missing-file metadata is inspected or a folder owner is created.</summary>
    [Fact]
    public async Task CanceledMappingDoesNotAccessMissingInput()
    {
        using var directory = new ModelExportTestDirectory();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ModelFileSource.OpenAsync(
            Path.Combine(directory.Root, "missing.grn"), null, cancellation.Token).AsTask());
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Creates only the small declared fixture inside the test's independently owned temporary root.</summary>
    private static async Task<string> WriteAsync(string root, string relative, string content)
    {
        var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
        return path;
    }
}
