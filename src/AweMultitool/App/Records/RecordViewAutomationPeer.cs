// SPDX-License-Identifier: 0BSD

using Microsoft.UI.Xaml.Automation.Peers;

namespace AweMultitool.Records;

/// <summary>The record view's peer: a group named by its host or, when the host gives no name, by the record's title.</summary>
internal sealed class RecordViewAutomationPeer : FrameworkElementAutomationPeer
{
    private readonly RecordView _owner;

    /// <summary>Exposes the view's headings, texts, links and expanders as the children of one group.</summary>
    /// <param name="owner">The record view.</param>
    internal RecordViewAutomationPeer(RecordView owner) : base(owner)
    {
        _owner = owner;
    }

    /// <summary>Reports the view's invariant class name.</summary>
    /// <returns>The control name, independent of the display language.</returns>
    protected override string GetClassNameCore()
    {
        return nameof(RecordView);
    }

    /// <summary>Reports the view as a group, so a screen reader announces its name once on entry.</summary>
    /// <returns>The group control type.</returns>
    protected override AutomationControlType GetAutomationControlTypeCore()
    {
        return AutomationControlType.Group;
    }

    /// <summary>Names the view by the host's accessible name, or by the title of the record on show.</summary>
    /// <returns>The host's name when set; otherwise the record's title, or an empty name while nothing is shown.</returns>
    protected override string GetNameCore()
    {
        var name = base.GetNameCore();
        return string.IsNullOrEmpty(name) ? _owner.DocumentTitle ?? string.Empty : name;
    }
}
