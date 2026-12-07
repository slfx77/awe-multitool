// SPDX-License-Identifier: 0BSD

using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace AweMultitool.Records;

/// <summary>The row expander's peer: a button that also exposes the expand and collapse pattern.</summary>
internal sealed class RecordRowExpanderAutomationPeer : ButtonAutomationPeer, IExpandCollapseProvider
{
    private readonly RecordRowExpander _owner;

    /// <summary>Borrows the expander's name, bounds and invoke behavior from the platform's button peer.</summary>
    /// <param name="owner">The row's expander.</param>
    internal RecordRowExpanderAutomationPeer(RecordRowExpander owner) : base(owner)
    {
        _owner = owner;
    }

    /// <summary>Gets Expanded or Collapsed from the row's state.</summary>
    public ExpandCollapseState ExpandCollapseState =>
        _owner.IsExpanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    /// <summary>Expands the row, as a click on a collapsed row does.</summary>
    public void Expand()
    {
        _owner.SetExpanded(true);
    }

    /// <summary>Collapses the row, as a click on an expanded row does.</summary>
    public void Collapse()
    {
        _owner.SetExpanded(false);
    }

    /// <summary>Tells assistive technology that the row's state changed.</summary>
    /// <param name="wasExpanded">The state before the change.</param>
    /// <param name="isExpanded">The state after the change.</param>
    internal void RaiseExpandCollapseStateChanged(bool wasExpanded, bool isExpanded)
    {
        RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
            wasExpanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed,
            isExpanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed);
    }

    /// <summary>Reports the expander's invariant class name.</summary>
    /// <returns>The control name, independent of the display language.</returns>
    protected override string GetClassNameCore()
    {
        return nameof(RecordRowExpander);
    }

    /// <summary>Answers the expand and collapse pattern here and every other pattern from the button peer.</summary>
    /// <param name="patternInterface">The pattern a client asks for.</param>
    /// <returns>This peer for expand and collapse; otherwise the button peer's answer.</returns>
    protected override object? GetPatternCore(PatternInterface patternInterface)
    {
        return patternInterface == PatternInterface.ExpandCollapse ? this : base.GetPatternCore(patternInterface);
    }
}
