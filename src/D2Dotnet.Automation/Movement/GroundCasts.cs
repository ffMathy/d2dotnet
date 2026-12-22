using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Movement;

/// <summary>
/// A cast at the ground (a Teleport, a Leap) goes at the ground only with no monster hovered: the game takes its hovered unit
/// from the cursor on its next frame, and a cast while the monster aimed at a moment ago is still hovered goes at that monster
/// and does not move them. (Travincal, Hell, run3378 02:27:42: the hop out of five Zealots at 58 % was cast with a Zealot
/// hovered, did not move them, and the character left the game.)
/// </summary>
internal static class GroundCasts
{
    // Two of the game's frames (25 a second): the most a cast waits for the hovered monster to leave the cursor's landing (one
    // standing at the landing itself stays hovered).
    private static readonly TimeSpan TwoFrames = TimeSpan.FromSeconds(2.0 / 25);

    /// <summary>Waits, after the aim, until no monster is hovered as the game says, two frames at most; the hovered unit then.</summary>
    public static async Task<HoveredUnit?> UntilNoMonsterHoveredAsync(Func<HoveredUnit?> hovered, IGameClock clock, string what, CancellationToken cancellationToken)
    {
        var now = hovered();
        if (now is { Type: UnitType.Monster })
            await clock.UntilAsync(() => (now = hovered()) is not { Type: UnitType.Monster }, TwoFrames, what, cancellationToken).ConfigureAwait(false);
        return now;
    }
}
