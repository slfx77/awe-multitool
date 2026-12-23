using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using UnhandledExceptionEventArgs = Microsoft.UI.Xaml.UnhandledExceptionEventArgs;

namespace AweMultitool;

public sealed partial class App : Application
{
    private const int AttachParentProcess = -1;

    public App()
    {
        // Attach to the launching console so diagnostics are visible when started from a terminal.
        AttachConsole(AttachParentProcess);
        Console.WriteLine("[AweMultitool] Application starting...");

        UnhandledException += OnUnhandledException;
        InitializeComponent();
    }

    public new static App Current => (App)Application.Current;

    public Window? MainWindow { get; private set; }

    /// <summary>
    ///     Folder or archive given on the command line, opened automatically at startup. Lets the app be pointed at
    ///     an extracted game without going through the picker.
    /// </summary>
    public static string? StartupSource { get; set; }

    /// <summary>The explicitly requested interactive native Models evidence route, or null for ordinary application behavior.</summary>
    internal static Core.CommandLine.ViewerParityOptions? ViewerParity { get; set; }

    /// <summary>Records a failed developer-route startup; ordinary GUI invocations do not use this outcome.</summary>
    internal static bool ViewerParityStartupFailed { get; set; }

    /// <summary>A developer request to draw one page into a file outside the desktop, or null for an ordinary start.</summary>
    internal static PagePicture? Picture { get; set; }

    /// <summary>Records that the requested picture could not be taken, so the process ends with an error.</summary>
    internal static bool PictureFailed { get; set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        MainWindow = new MainWindow();
        if (Picture is null) MainWindow.Activate();
        else Slfx77.Multitool.WinUI.Shell.WindowPicture.ShowOutsideDesktop(MainWindow);
    }

    // DllImport rather than LibraryImport: the source generator emits unsafe code, and enabling
    // AllowUnsafeBlocks for one P/Invoke is a poor trade.
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int processId);

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Console.WriteLine($"[AweMultitool] Unhandled exception: {e.Exception}");
        e.Handled = false;
    }
}
