namespace AweMultitool.Core.Formats.Level;

/// <summary>
///     One playable level scenario: the geometry container and the entity file a loader pairs with it.
/// </summary>
/// <remarks>
///     Most first-game scenarios share a stem, but Jimmy vs. Negatron reuses containers across several
///     entity files. Keeping both paths makes those variants first-class instead of silently selecting
///     whichever <c>.gam</c> happens to resemble the container name.
/// </remarks>
public sealed record LevelScenario(string ContainerPath, string EntityFilePath)
{
    public string ContainerStem => Path.GetFileNameWithoutExtension(ContainerPath);

    public string EntityStem => Path.GetFileNameWithoutExtension(EntityFilePath);
}