// SPDX-License-Identifier: 0BSD
using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json.Nodes;
using AweMultitool.Core.Formats.Granny;
using Slfx77.Multitool.Core.Documents;
using Slfx77.Multitool.Core.Models;
using Slfx77.Multitool.Core.Models.Sources;

namespace AweMultitool.Core.Formats.Mesh.Sources;

/// <summary>Reports declared embedded clip ordinals and the reader's selection without decoding unselected clip schemas.</summary>
internal sealed class Gr2SourceAnimationSelection
{
    private const string ClipPrefix = "root:Animations/";
    private readonly bool _own;
    private readonly string _clipReason;

    /// <summary>Owns bounded selection evidence without retaining the source tree or borrowed read context.</summary>
    /// <param name="own">Whether the original model's clips were explicitly selected.</param>
    /// <param name="clipReason">The source-specific disposition shared by declared original clip ordinals.</param>
    /// <param name="evidence">The declared count and exact selection, also retained in conversion coverage summaries.</param>
    /// <param name="nativeState">The source-occurrence-bound machine-readable selection record.</param>
    /// <param name="diagnostic">A specific unselected or unresolved animation warning, when applicable.</param>
    private Gr2SourceAnimationSelection(bool own, string clipReason, string evidence,
        SceneNativeState nativeState, SceneDiagnostic? diagnostic)
    {
        _own = own;
        _clipReason = clipReason;
        Evidence = evidence;
        NativeState = nativeState;
        Diagnostic = diagnostic;
    }

    /// <summary>The exact count/selection statement appended to the existing source-coverage evidence.</summary>
    internal string Evidence { get; }

    /// <summary>Original occurrence, declaration status, selection and selected typed clip count.</summary>
    internal SceneNativeState NativeState { get; }

    /// <summary>Warns specifically when embedded clips are unselected or their declaration cannot be counted.</summary>
    internal SceneDiagnostic? Diagnostic { get; }

    /// <summary>Inventories root declaration ordinals directly, without resolving their object references or schemas.</summary>
    /// <param name="tree">The already parsed original model root.</param>
    /// <param name="context">The exact borrowed source occurrence and unchanged application choices.</param>
    /// <param name="own">The reader's validated own-animation selection.</param>
    /// <param name="selectedClipCount">The successfully parsed selected source count, zero for bind pose.</param>
    /// <param name="census">The original container census, extended only by independently declared clip ordinals.</param>
    /// <param name="token">Cancellation checked during root and ordinal traversal.</param>
    /// <returns>Owned reporting data; it makes no claim that an unselected clip's channels are supported.</returns>
    /// <exception cref="NotSupportedException">The independent declared census exceeds its existing row budget.</exception>
    /// <exception cref="InvalidDataException">Own selection cannot account for every original declared clip.</exception>
    internal static Gr2SourceAnimationSelection Capture(Gr2TypeTree tree, ModelReadContext context, bool own,
        int selectedClipCount, List<ModelSourceElement> census, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var count = DeclaredCount(tree, token);
        if (own && (count is null || count != selectedClipCount))
            throw new InvalidDataException("Own Granny 2 animation selection must retain every original declared clip; an unknown or mismatched count cannot be reported as typed animation.");
        if (count > ModelSourceCoverage.MaximumElements - census.Count)
            throw new NotSupportedException("Granny 2 declared animation count exceeds the source census budget.");
        for (var ordinal = 0; ordinal < count; ordinal++)
        {
            token.ThrowIfCancellationRequested();
            census.Add(new ModelSourceElement(ClipPrefix + ordinal.ToString(CultureInfo.InvariantCulture),
                "declared-root-animation"));
        }

        var selection = "default-bind-pose";
        if (own) selection = "own";
        else if (context.CacheScope is AseModelReadCache { UseInitialIdle: true } initial)
            selection = initial.InitialIdleUnavailable ? "initial-idle-unavailable-rest" : "source-initial-idle";
        else if (context.AppOptions.ContainsKey(GrannyModelSourceOptions.AnimationSourceOption)) selection = "external";
        else if (context.AppOptions.ContainsKey(GrannyModelSourceOptions.OwnAnimationOption)) selection = "explicit-bind-pose";
        var clipReason = own
            ? "This original root animation ordinal was explicitly selected and its supported channels are represented in typed animation."
            : $"This original root animation ordinal was not selected ({selection}); its source bytes remain in native sections, without typed animation or an export-fidelity claim.";
        var evidence = count is { } declared
            ? string.Create(CultureInfo.InvariantCulture, $"Original model declares {declared} embedded root animation(s); selection is {selection}; {selectedClipCount} selected typed clip(s).")
            : string.Create(CultureInfo.InvariantCulture, $"Original model's embedded animation count is unknown because the root declaration is unsupported or invalid; selection is {selection}; {selectedClipCount} selected typed clip(s).");
        SceneDiagnostic? diagnostic = null;
        if (count is null)
            diagnostic = new SceneDiagnostic("awt.gr2.animation-declaration-unresolved", DocumentText.Raw(evidence +
                " An empty prepared animation list is not evidence that the original file is static."));
        else if (!own && count > 0)
            diagnostic = new SceneDiagnostic("awt.gr2.animations-unselected", DocumentText.Raw(evidence +
                " Embedded clips were not selected and are not exported as animation. Use --granny-own-animation true without an external animation selection to request them; source animation is not covered by rest-pose fidelity."));
        var payload = new JsonObject
        {
            ["declaredEmbeddedClipCount"] = count,
            ["declarationStatus"] = count is null ? "unknown" : "counted",
            ["clipIdentityPrefix"] = ClipPrefix,
            ["selection"] = selection,
            ["selectedClipCount"] = selectedClipCount,
            ["unselectedEmbeddedClipCount"] = own ? 0 : count
        };
        var reference = context.Item.Reference;
        var native = new SceneNativeState(new SceneElementRef(SceneElementKind.Document),
            "awt.gr2.animation-selection", 1, payload.ToJsonString(),
            new SceneSourceLocation(reference.ToString(), assetReference: reference));
        token.ThrowIfCancellationRequested();
        return new Gr2SourceAnimationSelection(own, clipReason, evidence, native, diagnostic);
    }

    /// <summary>Classifies only the independently declared root clip rows added by this capture.</summary>
    /// <param name="identity">An original census identity, never a clip display name.</param>
    /// <returns>The selected/native-only clip disposition, or null for existing container rows.</returns>
    internal ModelSourceClassification? Classify(string identity)
    {
        if (!identity.StartsWith(ClipPrefix, StringComparison.Ordinal)) return null;
        var kind = _own ? ModelSourceCoverageKind.Typed : ModelSourceCoverageKind.NativeOnly;
        return new ModelSourceClassification(identity, kind, _clipReason);
    }

    /// <summary>Reads only a unique root array header; absent means zero and unsupported declarations remain unknown.</summary>
    /// <param name="tree">The bounded, already parsed root; referenced clip types are deliberately not resolved.</param>
    /// <param name="token">Cancels root-member traversal.</param>
    /// <returns>The nonnegative declared count, or null when the declaration cannot establish that count.</returns>
    internal static int? DeclaredCount(Gr2TypeTree tree, CancellationToken token)
    {
        Gr2ObjectMember? animations = null;
        foreach (var member in tree.RootObject.Members)
        {
            token.ThrowIfCancellationRequested();
            if (member.Definition.Name != "Animations") continue;
            if (animations is not null) return null;
            animations = member;
        }
        if (animations is null) return 0;
        var definition = animations.Definition;
        if (definition.Type != Gr2MemberType.ArrayOfReferences || definition.ElementCount != 1 || definition.Size != 8)
            return null;
        var count = BinaryPrimitives.ReadInt32LittleEndian(animations.ReadRaw().Span);
        return count < 0 ? null : count;
    }
}
