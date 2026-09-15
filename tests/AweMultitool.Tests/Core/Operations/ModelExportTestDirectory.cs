namespace AweMultitool.Tests.Core.Operations;

/// <summary>Owns one isolated temporary output root for model operation tests.</summary>
internal sealed class ModelExportTestDirectory : IDisposable
{
    private readonly string _ownedRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "awt-model-export-tests"));

    /// <summary>Allocates a unique path without creating output before the tested operation does.</summary>
    internal ModelExportTestDirectory() => Root = Path.Combine(_ownedRoot, Guid.NewGuid().ToString("N"));

    /// <summary>Gets the unique output root owned by this test.</summary>
    internal string Root { get; }

    /// <summary>Deletes only an existing fixture subtree after verifying containment in the dedicated temporary root.</summary>
    public void Dispose() => RemoveOwnedDirectory();

    /// <summary>Rejects any escaped cleanup path before recursively removing this fixture's unique directory.</summary>
    /// <exception cref="InvalidOperationException">The resolved fixture path leaves its dedicated temporary parent.</exception>
    private void RemoveOwnedDirectory()
    {
        if (!Path.GetFullPath(Root).StartsWith(_ownedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Model export fixture escaped its owned temporary root.");
        if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
    }
}
