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
    /// Folder given on the command line, opened automatically at startup. Lets the app be pointed at
    /// an extracted game without going through the picker.
    /// </summary>
    public static string? StartupFolder { get; set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Seeded before the window builds its tabs, so whichever one starts visible opens the
        // folder immediately and the rest inherit it when they are first shown.
        if (StartupFolder is { } folder && Directory.Exists(folder))
        {
            SharedFolder.Set(folder);
        }

        MainWindow = new MainWindow();
        MainWindow.Activate();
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
