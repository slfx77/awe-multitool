#if WINDOWS_GUI
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using WinRT;

namespace AweMultitool;

/// <summary>
/// Bootstraps the WinUI 3 application. <c>DISABLE_XAML_GENERATED_MAIN</c> is defined so that
/// <see cref="Program.Main"/> owns process entry and can route to the CLI instead.
/// </summary>
internal static class GuiEntryPoint
{
    internal static int Run(string[] args, Core.CommandLine.ViewerParityOptions? parity = null)
    {
        // A bare folder or archive path becomes the Explore source at startup.
        App.ViewerParity = parity;
        App.ViewerParityStartupFailed = false;
        App.Picture = parity is null ? PagePicture.Parse(args) : null;
        string? picture = App.Picture?.Path;
        App.StartupSource = parity is null
            ? Array.Find(args, a => (Directory.Exists(a) || File.Exists(a)) && !string.Equals(Path.GetFullPath(a), picture, StringComparison.OrdinalIgnoreCase))
            : null;

        AppDomain.CurrentDomain.UnhandledException += static (_, e) =>
            Console.WriteLine($"[AweMultitool] Fatal: {e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += static (_, e) =>
        {
            Console.WriteLine($"[AweMultitool] Unobserved task exception: {e.Exception}");
            e.SetObserved();
        };

        ComWrappersSupport.InitializeComWrappers();
        Application.Start(initializationParameters =>
        {
            _ = initializationParameters;
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);

            // The Application base class registers the instance during construction, so the new
            // object is deliberately not stored here.
            _ = new App();
        });

        // Application.Start returns after ordered window closure. Zero is an interactive exit,
        // never an assertion of native rendering, source correspondence, or visual parity.
        return Diagnostics.AudioWaveformProbe.ExitCode ?? Diagnostics.ArchiveMediaProbe.ExitCode ??
            (parity is not null && App.ViewerParityStartupFailed ? 1 : 0);
    }
}
#endif
