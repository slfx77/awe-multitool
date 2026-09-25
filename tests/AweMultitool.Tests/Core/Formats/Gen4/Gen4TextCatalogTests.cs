using AweMultitool.Core.Formats.Gen4;
using AweMultitool.Tests.Core.Operations;

namespace AweMultitool.Tests.Core.Formats.Gen4;

/// <summary>Checks the established text-file discovery policy with cancellable and compatible no-token entry points.</summary>
public sealed class Gen4TextCatalogTests
{
    /// <summary>Root and nested files retain case-insensitive suffix matching and ordinal case-insensitive full-path order.</summary>
    /// <param name="definitions">Whether to select definitions instead of scripts/prose candidates.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DiscoveryPreservesExtensionMatchingAndOrder(bool definitions)
    {
        using var directory = new ModelExportTestDirectory();
        var extension = definitions ? "def" : "txt";
        string[] relative = ["Zoo/B." + extension, "a." + extension.ToUpperInvariant(),
            "Middle/c." + extension, "Apple/z." + extension.ToUpperInvariant()];
        foreach (var path in relative) Write(directory.Root, path);
        Write(directory.Root, "ignored." + extension + ".bak");
        Write(directory.Root, definitions ? "other.txt" : "other.def");
        Write(directory.Root, "extensionless");
        Directory.CreateDirectory(Path.Combine(directory.Root, "folder." + extension));
        string[] expected = [Path.Combine(directory.Root, "a." + extension.ToUpperInvariant()),
            Path.Combine(directory.Root, "Apple", "z." + extension.ToUpperInvariant()),
            Path.Combine(directory.Root, "Middle", "c." + extension), Path.Combine(directory.Root, "Zoo", "B." + extension)];

        var actual = definitions ? Gen4Catalog.Defs(directory.Root, TestContext.Current.CancellationToken) :
            Gen4Catalog.Scripts(directory.Root, TestContext.Current.CancellationToken);
        Func<string, IReadOnlyList<string>> originalApi = definitions ? Gen4Catalog.Defs : Gen4Catalog.Scripts;

        Assert.Equal(expected, actual);
        Assert.Equal(expected, originalApi(directory.Root));
    }

    /// <summary>Cancellation is honored for missing, empty and populated roots before an apparently empty success can escape.</summary>
    /// <param name="definitions">Whether to invoke the definition or script catalog.</param>
    /// <param name="rootState">Zero leaves the root missing; one creates it empty; two adds a matching file.</param>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public void CancellationPreservesTokenAcrossRootStates(bool definitions, int rootState)
    {
        using var directory = new ModelExportTestDirectory();
        if (rootState > 0) Directory.CreateDirectory(directory.Root);
        if (rootState == 2) Write(directory.Root, definitions ? "one.def" : "one.txt");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var error = Assert.ThrowsAny<OperationCanceledException>(() =>
        {
            if (definitions) Gen4Catalog.Defs(directory.Root, cancellation.Token);
            else Gen4Catalog.Scripts(directory.Root, cancellation.Token);
        });

        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.Equal(rootState > 0, Directory.Exists(directory.Root));
    }

    /// <summary>Uncanceled missing roots remain empty and the original root-null failure remains an argument error.</summary>
    [Fact]
    public void MissingAndNullRootsKeepEstablishedOutcomes()
    {
        using var directory = new ModelExportTestDirectory();
        Assert.Empty(Gen4Catalog.Defs(directory.Root));
        Assert.Empty(Gen4Catalog.Scripts(directory.Root));
        Assert.Empty(Gen4Catalog.Defs(directory.Root, TestContext.Current.CancellationToken));
        Assert.Empty(Gen4Catalog.Scripts(directory.Root, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentNullException>(() => Gen4Catalog.Defs(null!, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentNullException>(() => Gen4Catalog.Scripts(null!, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(directory.Root));
    }

    /// <summary>Creates an empty candidate to prove discovery does not require payload bytes or open the source.</summary>
    /// <param name="root">The test-owned discovery root.</param>
    /// <param name="relative">The exact source path to discover or reject.</param>
    private static void Write(string root, string relative)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
    }
}
