using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace AweMultitool;

public sealed partial class MainWindow : Window
{
    private const int LogicalWidth = 1500;
    private const int LogicalHeight = 940;

    public MainWindow()
    {
        InitializeComponent();

        Title = "AWE Multitool";
        Instance = this;

        TrySetMicaBackdrop();
        SetupTitleBar();
        SizeAndCentre();

        Closed += OnClosed;
    }

    /// <summary>The live window, so tabs can post status without threading a reference through.</summary>
    public static MainWindow? Instance { get; private set; }

    public void SetStatus(string text)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            StatusText.Text = text;
        }
        else
        {
            DispatcherQueue.TryEnqueue(() => StatusText.Text = text);
        }
    }

    private void TrySetMicaBackdrop()
    {
        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
        }
        else if (DesktopAcrylicController.IsSupported())
        {
            SystemBackdrop = new DesktopAcrylicBackdrop();
        }
    }

    private void SetupTitleBar()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
    }

    private void SizeAndCentre()
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        var width = Math.Min(LogicalWidth, area.WorkArea.Width - 40);
        var height = Math.Min(LogicalHeight, area.WorkArea.Height - 40);

        AppWindow.MoveAndResize(new RectInt32(
            area.WorkArea.X + ((area.WorkArea.Width - width) / 2),
            area.WorkArea.Y + ((area.WorkArea.Height - height) / 2),
            width,
            height));
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem { Tag: string tag })
        {
            return;
        }

        LevelsTabContent.Visibility = Visibility.Collapsed;
        ScenesTabContent.Visibility = Visibility.Collapsed;
        Gen4TabContent.Visibility = Visibility.Collapsed;
        ModelsTabContent.Visibility = Visibility.Collapsed;
        TexturesTabContent.Visibility = Visibility.Collapsed;
        AudioTabContent.Visibility = Visibility.Collapsed;
        ScriptsTabContent.Visibility = Visibility.Collapsed;

        switch (tag)
        {
            case "Scenes":
                ScenesTabContent.Visibility = Visibility.Visible;
                break;
            case "Gen4":
                Gen4TabContent.Visibility = Visibility.Visible;
                break;
            case "Models":
                ModelsTabContent.Visibility = Visibility.Visible;
                break;
            case "Textures":
                TexturesTabContent.Visibility = Visibility.Visible;
                break;
            case "Audio":
                AudioTabContent.Visibility = Visibility.Visible;
                break;
            case "Scripts":
                ScriptsTabContent.Visibility = Visibility.Visible;
                break;
            default:
                LevelsTabContent.Visibility = Visibility.Visible;
                break;
        }
    }

    /// <summary>
    /// Releases what the tabs hold: two WebView2 instances, an audio player and its temporary files,
    /// and the gallery's decoded bitmaps. Nothing called these before the media tabs existed, so the
    /// browsers simply outlived the window.
    /// </summary>
    private void OnClosed(object sender, WindowEventArgs args)
    {
        LevelsTabContent.Dispose();
        ScenesTabContent.Dispose();
        Gen4TabContent.Dispose();
        ModelsTabContent.Dispose();
        TexturesTabContent.Dispose();
        AudioTabContent.Dispose();
        ScriptsTabContent.Dispose();
    }
}
