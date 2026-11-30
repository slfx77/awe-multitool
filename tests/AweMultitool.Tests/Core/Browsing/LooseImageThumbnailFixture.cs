using AweMultitool.Core.Formats.Canvas;

namespace AweMultitool.Tests.Core.Browsing;

/// <summary>Owns one tiny loose image and a separate temporary application cache for producer tests.</summary>
internal sealed class LooseImageThumbnailFixture : IDisposable
{
    /// <summary>Creates a unique test-output descendant containing exactly the supplied encoded image.</summary>
    /// <param name="payload">The test's real encoded image bytes.</param>
    internal LooseImageThumbnailFixture(byte[] payload)
    {
        Root = Path.Combine(AppContext.BaseDirectory, "TestOutput", "loose-thumbnail-" + Guid.NewGuid().ToString("N"));
        var parent = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "TestOutput")) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(Root).StartsWith(parent, StringComparison.Ordinal) ||
            !Path.GetFileName(Root).StartsWith("loose-thumbnail-", StringComparison.Ordinal))
            throw new InvalidOperationException("The loose thumbnail fixture escaped its test output directory.");
        Directory.CreateDirectory(Root);
        SourcePath = Path.Combine(Root, "renamed.sbg");
        File.WriteAllBytes(SourcePath, payload);
        Reference = new CanvasRef
        {
            Origin = CanvasOrigin.LooseFile,
            SourcePath = SourcePath,
            Name = "renamed",
            Length = payload.Length
        };
    }

    /// <summary>The fixture's unique directory, separate from any private corpus.</summary>
    internal string Root { get; }
    /// <summary>The image path; its misleading extension verifies content-based decoding.</summary>
    internal string SourcePath { get; }
    /// <summary>The dedicated optional cache path.</summary>
    internal string CacheDirectory => Path.Combine(Root, "cache");
    /// <summary>The initial loose catalog record, deliberately retained through file changes.</summary>
    internal CanvasRef Reference { get; }

    /// <summary>Deletes only this verified fixture-owned test-output descendant.</summary>
    public void Dispose() => Directory.Delete(Root, recursive: true);
}
