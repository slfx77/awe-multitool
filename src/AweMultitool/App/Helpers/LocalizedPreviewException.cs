using System.Diagnostics.CodeAnalysis;

namespace AweMultitool;

/// <summary>Retains an application-owned preview failure key for live display refresh.</summary>
[SuppressMessage("Roslynator", "RCS1194:Implement exception constructors.",
    Justification = "This internal failure requires an invariant catalog resource key; general exception constructors cannot preserve that contract.")]
internal sealed class LocalizedPreviewException : NotSupportedException
{
    /// <summary>Retains a known preview restriction without consulting a window or formatting its display message.</summary>
    /// <param name="resourceKey">The invariant key localized by the preview's existing error handler.</param>
    /// <exception cref="ArgumentException">The resource key is empty or whitespace.</exception>
    /// <exception cref="ArgumentNullException">The resource key is null.</exception>
    public LocalizedPreviewException(string resourceKey) : base(resourceKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceKey);
        ResourceKey = resourceKey;
    }

    /// <summary>The invariant application catalog key; it is not a parser diagnostic or source value.</summary>
    public string ResourceKey { get; }
}
