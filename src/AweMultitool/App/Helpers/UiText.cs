using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool;

/// <summary>Retains authored app resource declarations while forwarding binding behavior to the shared window controller.</summary>
public static class UiText
{
    /// <summary>The active window's display language; no process formatting culture is changed.</summary>
    public static DisplayLanguage Language => MainWindow.Instance!.DisplayLanguage;
    /// <summary>Explicit property/resource declarations used by existing XAML.</summary>
    public static readonly DependencyProperty ResourcesProperty = DependencyProperty.RegisterAttached(
        "Resources", typeof(string), typeof(UiText), new PropertyMetadata("", OnKeysChanged));
    /// <summary>Reads authored resource mappings.</summary>
    /// <param name="target">The XAML object.</param><returns>Its explicit mappings.</returns>
    public static string GetResources(DependencyObject target) => (string)target.GetValue(ResourcesProperty);
    /// <summary>Attaches authored resource mappings.</summary>
    /// <param name="target">The XAML object.</param><param name="value">Property/resource declarations.</param>
    public static void SetResources(DependencyObject target, string value) => target.SetValue(ResourcesProperty, value);
    /// <summary>Forwards a retained display message to the common controller.</summary>
    /// <param name="target">The target.</param><param name="property">The display property.</param><param name="key">The resource key.</param><param name="arguments">Captured display arguments.</param>
    public static void Bind(DependencyObject target, DependencyProperty property, string key, params object?[] arguments)
        => Owner(target).Bind(target, property, key, arguments);
    /// <summary>Publishes untranslated data and retires a former display binding.</summary>
    /// <param name="target">The target.</param><param name="property">The property.</param><param name="value">The exact source value.</param>
    public static void SetValue(DependencyObject target, DependencyProperty property, object? value)
        => Owner(target).SetRaw(target, property, value);
    /// <summary>Parses declarations through the shared typed display-property vocabulary.</summary>
    /// <param name="target">The XAML object.</param><param name="args">The declaration change.</param>
    private static void OnKeysChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    { if (args.NewValue is string value) Owner(target).BindKeys(target, value); }
    /// <summary>Creates a label registered with the shared controller.</summary>
    /// <param name="key">The invariant resource key.</param><returns>The new label.</returns>
    public static TextBlock Label(string key) { var text = new TextBlock(); Bind(text, TextBlock.TextProperty, key); return text; }
    /// <summary>Uses the target's existing window owner, falling back only during initial XAML construction.</summary>
    /// <param name="target">The existing resource target.</param>
    /// <returns>The controller associated with this target's retained window.</returns>
    private static Slfx77.Multitool.WinUI.Localization.LocalizationController Owner(DependencyObject target)
        => Slfx77.Multitool.WinUI.Localization.Localization.GetContext(target) ?? MainWindow.Instance!.Localization;

}
