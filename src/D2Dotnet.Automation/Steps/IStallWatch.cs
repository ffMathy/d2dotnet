using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps;

// Stage 69 of the architecture's migration (step 8): ILegacyMovement.WatchInput, the snapshot the walk takes at a step's start of
// what the game reads of the input; D2Dotnet.Automation.Windows' StallDiagnostics implements it (over the hook's counts
// and the window), registered by AddWindowsGameInput.

/// <summary>What the game makes of the bot's input while a walk stalls (a step that does not move them).</summary>
/// <remarks>
/// The default is D2Dotnet.Automation.Windows' <c>StallDiagnostics</c>, registered with the attached game.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="IStallWatch"/></example>
public interface IStallWatch
{
    /// <summary>
    /// Takes the game's reads of the cursor and keys now (a walk step's start); the function returned tells, at a stall,
    /// what the game made of the input since (the reads, the hover, a peek at a unit near them, the move key, the window).
    /// </summary>
    Func<MainPlayer, string> Watch();
}
