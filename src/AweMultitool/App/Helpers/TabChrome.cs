using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace AweMultitool;

/// <summary>
///     The small things every browser tab does the same way: pick a folder, report a failure, post a
///     status line.
/// </summary>
internal static class TabChrome
{
    /// <summary>
    ///     Shows the folder picker, initialised against the main window.
    /// </summary>
    /// <remarks>
    ///     An unpackaged app has no implicit window for a WinRT picker, so it has to be handed one
    ///     explicitly or the call throws.
    /// </remarks>
    /// <returns>The chosen path, or <see langword="null" /> if the picker was dismissed.</returns>
    public static async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(MainWindow.Instance));
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    /// <summary>
    ///     Logs a failure to the attached console and puts its message in the status bar.
    /// </summary>
    /// <remarks>
    ///     Tabs call this from the catch of every <c>async void</c> handler: an exception escaping one has
    ///     no caller to observe it, so the runtime would terminate the application rather than surface an
    ///     error in the UI.
    /// </remarks>
    public static void Report(string tabName, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        Console.WriteLine($"[AweMultitool] {tabName}: {exception}");
        MainWindow.Instance?.SetStatusResource("Status.TabChrome.1", exception.Message);
    }

    public static void SetStatus(string text) => MainWindow.Instance?.SetStatus(text);

    /// <summary>Posts an operation resource with captured values without changing machine output.</summary>
    public static void SetStatusResource(string key, params object?[] arguments) => MainWindow.Instance?.SetStatusResource(key, arguments);

    /// <summary>Adds a label/value pair to a details panel, matching the existing tabs' layout.</summary>
    public static void AddFact(Panel panel, string label, string value)
    {
        ArgumentNullException.ThrowIfNull(panel);

        panel.Children.Add(new TextBlock
        {
            Text = $"{label}: {value}",
            TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap
        });
    }

    /// <summary>Adds a localized label while preserving the source value and existing details panel.</summary>
    public static void AddLocalizedFact(Panel panel, string labelKey, string value)
    {
        ArgumentNullException.ThrowIfNull(panel);
        var text = new TextBlock { TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap };
        UiText.Bind(text, TextBlock.TextProperty, "Common.Fact", new UiTextArgument(labelKey), value);
        panel.Children.Add(text);
    }
}
