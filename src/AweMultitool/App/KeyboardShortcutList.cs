// SPDX-License-Identifier: 0BSD
using Slfx77.Multitool.Core.Localization;
using Slfx77.Multitool.WinUI.Dialogs;

namespace AweMultitool;

/// <summary>Lists keyboard commands for the app's maps and legacy 3D previews.</summary>
internal static class KeyboardShortcutList
{
    /// <summary>Lists the shortcuts in display order, for Shared's shortcuts window.</summary>
    /// <param name="language">The window's display language.</param>
    /// <returns>The help key, then the map keys and the keys of the legacy 3D previews.</returns>
    internal static IReadOnlyList<ShortcutEntry> Create(DisplayLanguage language)
    {
        var maps = Text("KeyboardShortcuts.Maps");
        var legacy = Text("KeyboardShortcuts.Legacy3D");
        return
        [
            new(Text("KeyboardShortcuts.Help"), "F1", Text("KeyboardShortcuts.Open")),
            new(maps, Text("KeyboardShortcuts.MapPanKeys"), Text("KeyboardShortcuts.MapPan")),
            new(maps, "Home / R", Text("KeyboardShortcuts.MapFit")),
            new(maps, Text("KeyboardShortcuts.MapZoomKeys"), Text("KeyboardShortcuts.MapZoom")),
            new(legacy, "W, A, S, D", Text("KeyboardShortcuts.Move")),
            new(legacy, "Q / E", Text("KeyboardShortcuts.FlyVertical")),
            new(legacy, Text("KeyboardShortcuts.SpaceKey"), Text("KeyboardShortcuts.Jump")),
            new(legacy, "F", Text("KeyboardShortcuts.FlyWalk")),
            new(legacy, "O", Text("KeyboardShortcuts.Orbit")),
            new(legacy, "P", Text("KeyboardShortcuts.CopyPose"))
        ];

        string Text(string key) => language.GetString(key);
    }
}
