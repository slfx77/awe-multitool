// SPDX-License-Identifier: 0BSD

namespace AweMultitool.Records;

/// <summary>Carries the navigation target of the record link a person invoked.</summary>
public sealed class RecordLinkInvokedEventArgs : EventArgs
{
    /// <summary>Retains the invoked field's target for the host's own navigation.</summary>
    /// <param name="linkTarget">The exact <see cref="RecordField.LinkTarget" /> object of the invoked field.</param>
    /// <exception cref="ArgumentNullException">The target is null.</exception>
    public RecordLinkInvokedEventArgs(object linkTarget)
    {
        ArgumentNullException.ThrowIfNull(linkTarget);
        LinkTarget = linkTarget;
    }

    /// <summary>Gets the host-defined target the invoked field carried, by reference.</summary>
    public object LinkTarget { get; }
}
