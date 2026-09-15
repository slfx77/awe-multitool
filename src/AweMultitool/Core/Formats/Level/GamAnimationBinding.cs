namespace AweMultitool.Core.Formats.Level;

/// <summary>Identifies a verified animation role for the selected file within its exact game installation.</summary>
/// <param name="Game">The game whose registration is being used.</param>
/// <param name="Code">The owning entity class's invariant fourCC.</param>
/// <param name="Class">The owning native engine class.</param>
/// <param name="Registration">The exact tag, file and independently verified instruction evidence.</param>
/// <param name="Executable">The executable filename identifying this game.</param>
/// <param name="ExecutablePath">The containing installation's executable whose bytes were verified.</param>
/// <param name="ExecutableSha256">SHA-256 of the verified executable revision.</param>
public sealed record GamAnimationBinding(GamGame Game, string Code, string Class,
    GamAnimationRegistration Registration, string Executable, string ExecutablePath, string ExecutableSha256);
