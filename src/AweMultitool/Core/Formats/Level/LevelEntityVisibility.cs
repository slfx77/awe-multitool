namespace AweMultitool.Core.Formats.Level;

/// <summary>Evaluates the existing entity spawn and story predicates independently of the scene representation.</summary>
/// <remarks>Assembly checks story progress first. The caller may expose spawn-hidden objects through IncludeEditorIcons;
/// that option does not bypass story gates. Class-specific misspellings are original property identifiers.</remarks>
internal static class LevelEntityVisibility
{
    /// <summary>The sprites.omt question-mark placeholder hidden by the pickup class at spawn.</summary>
    private const int HiddenPlaceholderChunk = 106;

    /// <summary>Identifies entities hidden at spawn by general visibility or the existing class-specific rules.</summary>
    /// <param name="entity">The parsed entity with its original class code and properties.</param>
    /// <returns>Whether ordinary assembly omits this entity unless the caller includes editor icons.</returns>
    /// <remarks>The 3ROC row configures Jimmy's already-created hidden rocket; it does not create a visible placement.
    /// CEditor::LoadGame (0x46e170) calls IsAlreadyLoaded (0x46e6a0) for classes with the constructor flag at
    /// base+0xc9: C3DJimmy, C3DGoddard and C3DRocketShip. Jimmy creates the rocket at 0x42243f and hides it at
    /// 0x422481 before the rocket's row is loaded. Activation at 0x42944d reveals it and moves it to Jimmy,
    /// so the row's editor position is not a visible spawn. Pickup and animated-sprite classes retain their
    /// distinct property spellings and default values.</remarks>
    internal static bool HiddenAtSpawn(GamObject entity)
    {
        if (StartsHiddenAndUngated(entity))
        {
            return true;
        }

        return entity.ClassCode switch
        {
            "3PIC" => PickupHiddenAtSpawn(entity),
            "3ANI" => AnimatedSpriteHiddenAtSpawn(entity),
            "3ROC" => true,
            _ => false
        };
    }

    /// <summary>Recognizes explicitly hidden entities without a required or exact story gate that could reveal them.</summary>
    /// <param name="entity">The original entity visibility and gate properties.</param>
    /// <returns>True only for InitiallyVisible zero with both RequiredLevel and ExactLevel absent or minus one.</returns>
    /// <remarks>Missing InitiallyVisible is minus one, matching the existing spawn check at 0x40e7b0.
    /// Script-triggered visibility is not inferred from other properties.</remarks>
    internal static bool StartsHiddenAndUngated(GamObject entity)
    {
        if ((entity.GetWord("InitiallyVisible") ?? -1) != 0)
        {
            return false;
        }

        return (entity.GetWord("RequiredLevel") ?? -1) == -1
               && (entity.GetWord("ExactLevel") ?? -1) == -1;
    }

    /// <summary>Applies the pickup class's inactive and hidden-placeholder spawn rules.</summary>
    /// <param name="entity">The pickup entity, including its original InitallyActive spelling.</param>
    /// <returns>True when InitallyActive is zero or SpriteIndex selects placeholder canvas 106.</returns>
    /// <remarks>C3DPickupItem::PostLoad at 0x436200 hides these independently of RequiredPicNum,
    /// which gates collection rather than visibility. Missing activation defaults to one.</remarks>
    internal static bool PickupHiddenAtSpawn(GamObject entity)
    {
        if ((entity.GetWord("InitallyActive") ?? 1) == 0)
        {
            return true;
        }

        return (entity.GetWord("SpriteIndex") ?? -1) == HiddenPlaceholderChunk;
    }

    /// <summary>Applies the animated-sprite class's explicit visibility override before its activation default.</summary>
    /// <param name="entity">The animated sprite using its original InitallyVisible spelling.</param>
    /// <returns>Whether the non-minus-one visibility override is zero, or otherwise Activated is zero.</returns>
    /// <remarks>The precedence matches C3DAnimatedSprite::PostLoad at 0x40ef70. Missing InitallyVisible
    /// uses minus one; missing Activated uses one. Other explicit nonzero visibility values remain visible.</remarks>
    internal static bool AnimatedSpriteHiddenAtSpawn(GamObject entity)
    {
        var initiallyVisible = entity.GetWord("InitallyVisible") ?? -1;
        if (initiallyVisible != -1)
        {
            return initiallyVisible == 0;
        }

        return (entity.GetWord("Activated") ?? 1) == 0;
    }

    /// <summary>Evaluates the selected story progress using exact-gate precedence and the existing half-open required range.</summary>
    /// <param name="entity">The entity's original ExactLevel, RequiredLevel, RemoveLevel, and InitiallyVisible values.</param>
    /// <param name="storyProgress">The selected story counter; null leaves all story gates unfiltered.</param>
    /// <returns>True for an unfiltered view, the exact requested gate, or an admitted required range or initial visibility.</returns>
    /// <remarks>The check at 0x40e340 gives any ExactLevel other than minus one priority. RequiredLevel minus one
    /// consults InitiallyVisible; otherwise the entity exists from RequiredLevel through but excluding RemoveLevel.
    /// RemoveLevel minus one has no upper bound. Missing gate and visibility properties default to minus one.</remarks>
    internal static bool PassesStoryGate(GamObject entity, int? storyProgress)
    {
        if (storyProgress is not { } progress)
        {
            return true;
        }

        var exact = entity.GetWord("ExactLevel") ?? -1;
        if (exact != -1)
        {
            return progress == exact;
        }

        var required = entity.GetWord("RequiredLevel") ?? -1;
        if (required == -1)
        {
            return (entity.GetWord("InitiallyVisible") ?? -1) != 0;
        }

        if (progress < required)
        {
            return false;
        }

        var remove = entity.GetWord("RemoveLevel") ?? -1;
        return remove == -1 || progress < remove;
    }
}
