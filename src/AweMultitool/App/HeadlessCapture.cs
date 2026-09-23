using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Microsoft.Web.WebView2.Core;
using Windows.Storage.Streams;

namespace AweMultitool;

/// <summary>The camera for a headless capture, matching what P copies from the viewer.</summary>
public sealed record CapturePose(double X, double Y, double Z, double Yaw, double Pitch, double Fov);

/// <summary>
///     Renders a GLB through the same three.js page the GUI uses — off screen — and saves a PNG.
/// </summary>
/// <remarks>
///     <para>
///         This is the consumer for the arguments P copies in the viewer: a spot found interactively can be
///         reproduced from the command line, which is also what makes visual regressions scriptable.
///     </para>
///     <para>
///         WebView2 needs a window and a dispatcher. The window is an off-screen <c>STATIC</c> popup that
///         never activates; the dispatcher comes from <see cref="DispatcherQueueController" /> on a
///         dedicated thread, which pumps for the WinRT async machinery without a message loop of our own.
///     </para>
/// </remarks>
internal static class HeadlessCapture
{
    private const string VirtualHost = "model-viewer-assets";
    private const string PayloadHost = "model-viewer-payload";

    private const uint WsPopup = 0x8000_0000;
    private const uint WsExToolWindow = 0x0000_0080;
    private const uint WsExNoActivate = 0x0800_0000;
    private const int SwShowNoActivate = 4;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(
        uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint hwnd, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out NativeMessage message, nint hwnd, uint filterMin, uint filterMax);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref NativeMessage message);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(ref NativeMessage message);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    public static int Run(
        byte[] glbBytes, bool isLevel, CapturePose? pose, int width, int height, string outputPath,
        double animationTime, bool overwrite)
    {
        // WebView2 insists on an STA thread. The CLI plumbing has usually touched COM on the main
        // thread by now — asking for STA there fails with "Cannot change thread mode after it is
        // set" — so the capture gets a thread of its own, declared STA before anything runs on it.
        var result = 1;
        var thread = new Thread(() => result = RunOnStaThread(
            glbBytes, isLevel, pose, width, height, outputPath, animationTime, overwrite));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return result;
    }

    private static int RunOnStaThread(
        byte[] glbBytes, bool isLevel, CapturePose? pose, int width, int height, string outputPath,
        double animationTime, bool overwrite)
    {
        // The dispatcher is created on this thread and the method pumps messages until the async
        // capture posts quit. The synchronization context is what keeps every continuation inside
        // CaptureAsync on this thread — without it the first await hops to a thread-pool (MTA)
        // thread and WebView2 fails with "Cannot change thread mode after it is set".
        var controller = DispatcherQueueController.CreateOnCurrentThread();
        SynchronizationContext.SetSynchronizationContext(
            new DispatcherQueueSynchronizationContext(controller.DispatcherQueue));
        string? error = null;
        var completed = false;

        controller.DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                await CaptureAsync(
                    glbBytes, isLevel, pose, width, height, outputPath, animationTime, overwrite);
            }
            catch (Exception ex)
            {
                error = ex.ToString();
            }

            completed = true;
            PostQuitMessage(0);
        });

        // Watchdog: a hung WebView2 would otherwise pump forever.
        using var watchdog = new Timer(
            _ => controller.DispatcherQueue.TryEnqueue(() =>
            {
                error ??= "timed out after 90 seconds";
                PostQuitMessage(1);
            }),
            null, TimeSpan.FromSeconds(90), Timeout.InfiniteTimeSpan);

        while (GetMessageW(out var message, 0, 0, 0) > 0)
        {
            TranslateMessage(ref message);
            DispatchMessageW(ref message);
        }

        if (!completed || error is not null)
        {
            Console.Error.WriteLine($"Capture failed: {error ?? "the message loop ended early"}");
            return 1;
        }

        Console.WriteLine($"Captured {Path.GetFullPath(outputPath)}");
        return 0;
    }

    private static async Task CaptureAsync(
        byte[] glbBytes, bool isLevel, CapturePose? pose, int width, int height, string outputPath,
        double animationTime, bool overwrite)
    {
        var assetsDirectory = Path.Combine(AppContext.BaseDirectory, "Assets");
        var payloadDirectory = Path.Combine(
            Path.GetTempPath(), "AweMultitool", "capture-payload", Guid.NewGuid().ToString("N"));
        var payloadPath = Path.Combine(payloadDirectory, "model.glb");
        var payloadUrl = $"https://{PayloadHost}/model.glb";
        nint hwnd = 0;

        try
        {
            Directory.CreateDirectory(payloadDirectory);
            await File.WriteAllBytesAsync(payloadPath, glbBytes);

            hwnd = CreateWindowExW(
                WsExToolWindow | WsExNoActivate, "STATIC", "AweMultitool capture", WsPopup,
                -32000, -32000, width, height, 0, 0, 0, 0);
            if (hwnd == 0)
            {
                throw new InvalidOperationException("Could not create the capture window.");
            }

            ShowWindow(hwnd, SwShowNoActivate);

            var userData = Path.Combine(Path.GetTempPath(), "AweMultitool", "capture-webview2");
            var environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, userData, null);
            var controller = await environment.CreateCoreWebView2ControllerAsync(
                CoreWebView2ControllerWindowReference.CreateFromWindowHandle((ulong)hwnd));
            try
            {
                controller.Bounds = new Windows.Foundation.Rect(0, 0, width, height);
                controller.IsVisible = true;

                var core = controller.CoreWebView2;
                core.SetVirtualHostNameToFolderMapping(
                    VirtualHost, assetsDirectory, CoreWebView2HostResourceAccessKind.Allow);
                core.SetVirtualHostNameToFolderMapping(
                    PayloadHost, payloadDirectory, CoreWebView2HostResourceAccessKind.Allow);

                var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var loaded = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                core.WebMessageReceived += (_, args) =>
                {
                    try
                    {
                        using var document = JsonDocument.Parse(args.TryGetWebMessageAsString());
                        switch (document.RootElement.GetProperty("type").GetString())
                        {
                            case "ready":
                                ready.TrySetResult();
                                break;
                            case "loaded":
                                loaded.TrySetResult(null);
                                break;
                            case "error":
                                var message = document.RootElement.TryGetProperty("message", out var detail)
                                    ? detail.GetString()
                                    : "the page reported an error";
                                loaded.TrySetResult(message);
                                ready.TrySetResult();
                                break;
                            default:
                                break;
                        }
                    }
                    catch (Exception ex) when (ex is JsonException or KeyNotFoundException)
                    {
                        // Malformed message; ignore.
                    }
                };

                core.Navigate($"https://{VirtualHost}/mesh-viewer.html");
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));

                var inv = CultureInfo.InvariantCulture;
                await core.ExecuteScriptAsync(string.Create(inv,
                    $"loadModel('{payloadUrl}', {(isLevel ? "true" : "false")}, false, 0)"));
                if (await loaded.Task.WaitAsync(TimeSpan.FromSeconds(30)) is { } loadError)
                {
                    throw new InvalidOperationException(loadError);
                }

                await core.ExecuteScriptAsync(string.Create(inv,
                    $"setAnimationTime({animationTime:R})"));

                if (pose is not null)
                {
                    await core.ExecuteScriptAsync(string.Create(inv,
                        $"setCameraPose({pose.X:R}, {pose.Y:R}, {pose.Z:R}, " +
                        $"{pose.Yaw:R}, {pose.Pitch:R}, {pose.Fov:R})"));
                }
                else
                {
                    // The loader frames before its animation mixer has sampled. Re-measure after
                    // seeking so translated roots and deformed skinned vertices at the requested
                    // absolute pose cannot be cropped by rest-pose bounds.
                    await core.ExecuteScriptAsync(
                        $"frameCurrentModel({(isLevel ? "true" : "false")})");
                }

                // Textures decode asynchronously after 'loaded'; give the page a few frames.
                await Task.Delay(600);

                using var stream = new InMemoryRandomAccessStream();
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
                stream.Seek(0);
                var fullOutputPath = Path.GetFullPath(outputPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullOutputPath)!);
                await using var output = new FileStream(
                    fullOutputPath,
                    overwrite ? FileMode.Create : FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 81920,
                    useAsync: true);
                await stream.AsStreamForRead().CopyToAsync(output);
            }
            finally
            {
                controller.Close();
            }
        }
        finally
        {
            if (hwnd != 0)
            {
                DestroyWindow(hwnd);
            }

            try
            {
                File.Delete(payloadPath);
                Directory.Delete(payloadDirectory, recursive: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Per-capture temporary data only; the next run uses a different directory.
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public nint Hwnd;
        public uint Message;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X;
        public int Y;
    }
}