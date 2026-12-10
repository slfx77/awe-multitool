// SPDX-License-Identifier: 0BSD

using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Localization;

namespace AweMultitool;

/// <summary>Lists keyboard commands for the app's maps and legacy 3D previews.</summary>
internal static class KeyboardShortcutsDialog
{
    internal static ContentDialog Create(XamlRoot root, DisplayLanguage language)
    {
        var rows = new StackPanel { Spacing = 8 };
        AddRow("F1", "KeyboardShortcuts.Open");
        AddHeading("KeyboardShortcuts.Maps");
        AddRow(language.GetString("KeyboardShortcuts.MapPanKeys"), "KeyboardShortcuts.MapPan");
        AddRow("Home / R", "KeyboardShortcuts.MapFit");
        AddRow(language.GetString("KeyboardShortcuts.MapZoomKeys"), "KeyboardShortcuts.MapZoom");
        AddHeading("KeyboardShortcuts.Legacy3D");
        AddRow("W, A, S, D", "KeyboardShortcuts.Move");
        AddRow("Q / E", "KeyboardShortcuts.FlyVertical");
        AddRow(language.GetString("KeyboardShortcuts.SpaceKey"), "KeyboardShortcuts.Jump");
        AddRow("F", "KeyboardShortcuts.FlyWalk");
        AddRow("O", "KeyboardShortcuts.Orbit");
        AddRow("P", "KeyboardShortcuts.CopyPose");

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = language.GetString("KeyboardShortcuts.Title"),
            CloseButtonText = language.GetString("KeyboardShortcuts.Close"),
            DefaultButton = ContentDialogButton.Close,
            Content = new ScrollViewer
            {
                Content = rows,
                MaxHeight = 360,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            }
        };
        AutomationProperties.SetAutomationId(dialog, "KeyboardShortcuts.Dialog");
        return dialog;

        void AddHeading(string title)
        {
            var heading = new TextBlock
            {
                Text = language.GetString(title),
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 8, 0, 0)
            };
            AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
            rows.Children.Add(heading);
        }

        void AddRow(string keys, string action)
        {
            var row = new Grid { ColumnSpacing = 16 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(152) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var label = new TextBlock { Text = keys, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            var description = new TextBlock { Text = language.GetString(action), TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(description, 1);
            row.Children.Add(label);
            row.Children.Add(description);
            rows.Children.Add(row);
        }
    }
}
