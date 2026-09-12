using System.Diagnostics.CodeAnalysis;

namespace AweMultitool;

/// <summary>Retains an application-owned preview failure key for live display refresh.</summary>
[SuppressMessage("Roslynator", "RCS1194:Implement exception constructors.",
    Justification = "This internal failure requires an invariant catalog resource key; general exception constructors cannot preserve that contract.")]
internal sealed class LocalizedPreviewException : NotSupportedException
{
    /// <summary>Creates a failure for a known preview capability or size restriction.</summary>
    public LocalizedPreviewException(string resourceKey) : base(UiText.Language.GetString(resourceKey)) => ResourceKey = resourceKey;

    /// <summary>The invariant application catalog key; it is not a parser diagnostic or source value.</summary>
    public string ResourceKey { get; }
}
