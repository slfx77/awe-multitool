using Microsoft.UI.Xaml.Controls;

namespace AweMultitool;

/// <summary>Creates the existing detail labels while shared services own pickers and status.</summary>
internal static class TabChrome
{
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
