using System.Text.RegularExpressions;
using AweMultitool.Tests.Helpers;
using Xunit;

namespace AweMultitool.Tests.App;

/// <summary>
///     Protects the headless capture path from being deleted alongside the interactive WebView viewer.
/// </summary>
/// <remarks>
///     <para>
///         The shared-foundation program replaces this application's in-app 3D view with the shared
///         native renderer, which makes everything WebView-shaped look like dead code. Most of it is.
///         <c>HeadlessCapture</c> is not: it is a shipping CLI feature that renders a GLB off-screen at
///         an explicit pose and absolute animation time and writes a PNG, and it reaches
///         <c>Assets/mesh-viewer.html</c> directly, with no reference to <c>ModelViewerControl</c>.
///     </para>
///     <para>
///         So the asset has two independent consumers and only one of them is being retired. Nothing
///         in the build records that, which is the hazard: removing the viewer control and then
///         tidying away "its" HTML would leave the capture command compiling, shipping, and failing at
///         runtime on a navigation to a file that is no longer copied. These cases are the record, and
///         they fail at build time instead.
///     </para>
///     <para>
///         If the native renderer ever gains a supported capture entry point and this path is retired
///         deliberately, delete these cases in that change — with the replacement in the same commit.
///     </para>
/// </remarks>
public sealed class HeadlessCaptureDependencyTests(TestPaths paths)
{
    /// <summary>Reads a repository file, skipping when the test is not running from a checkout.</summary>
    /// <param name="relativePath">Path beneath the repository root.</param>
    /// <returns>The file's text.</returns>
    private string Read(string relativePath)
    {
        Assert.SkipWhen(paths.RepoRoot is null, "Not running from a repository checkout.");
        var full = Path.Combine(paths.RepoRoot!, relativePath);
        Assert.True(File.Exists(full), $"{relativePath} is missing; the capture path depends on it.");
        return File.ReadAllText(full);
    }

    [Fact]
    public void TheCaptureViewerAssetIsStillInTheRepository()
    {
        // three/ is the renderer the page loads; the page alone would navigate and draw nothing.
        Assert.NotEmpty(Read(@"src\AweMultitool\Assets\mesh-viewer.html"));
        Assert.SkipWhen(paths.RepoRoot is null, "Not running from a repository checkout.");
        Assert.True(Directory.Exists(Path.Combine(paths.RepoRoot!, "src", "AweMultitool", "Assets", "three")),
            "Assets/three is missing; mesh-viewer.html cannot render without it.");
    }

    [Fact]
    public void TheProjectStillCopiesTheCaptureAssetsToOutput()
    {
        // HeadlessCapture maps a virtual host to AppContext.BaseDirectory/Assets, so the capture path
        // reads the copied files rather than the repository ones. Dropping CopyToOutputDirectory
        // would leave the repository file present and the shipped command broken.
        var project = Read(@"src\AweMultitool\AweMultitool.csproj");

        Assert.Matches(new Regex(@"Assets\\mesh-viewer\.html""\s+CopyToOutputDirectory", RegexOptions.None,
            TimeSpan.FromSeconds(1)), project);
        Assert.Matches(new Regex(@"Assets\\three\\\*\*""\s+CopyToOutputDirectory", RegexOptions.None,
            TimeSpan.FromSeconds(1)), project);
    }

    [Fact]
    public void CaptureStillReachesThatAssetDirectlyRatherThanThroughTheViewerControl()
    {
        // The independence is the whole reason the capture path can outlive the viewer cutover. If
        // capture ever starts going through the control, retiring the control takes capture with it
        // and this case should fail rather than let that happen quietly.
        var capture = Read(@"src\AweMultitool\App\HeadlessCapture.cs");

        Assert.Contains("mesh-viewer.html", capture, StringComparison.Ordinal);
        Assert.DoesNotContain("ModelViewerControl", capture, StringComparison.Ordinal);
    }

    [Fact]
    public void CaptureStillAcceptsAnExplicitPoseAndAbsoluteAnimationTime()
    {
        // These are the two things the plan records as at risk in the cutover. A replacement that
        // captured only a default view at time zero would still compile and still produce a PNG, so
        // the parameters are pinned by name rather than left to a smoke test.
        var capture = Read(@"src\AweMultitool\App\HeadlessCapture.cs");

        Assert.Contains("CapturePose", capture, StringComparison.Ordinal);
        Assert.Contains("double animationTime", capture, StringComparison.Ordinal);
        Assert.Matches(new Regex(@"record CapturePose\(.*Yaw.*Pitch.*Fov", RegexOptions.None,
            TimeSpan.FromSeconds(1)), capture);
    }
}
