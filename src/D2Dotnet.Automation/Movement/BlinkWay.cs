using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Movement;

/// <summary>
/// Whether the blink the character has gets from a spot to another, for the many landings one choice weighs: what blink it is, which
/// takes their skills and the weapon in their hand read, is asked once per read of the game, and the wall between per landing.
/// </summary>
/// <param name="stopped">Whether a wall stops the blink the character has (Blade Warp's blade; Teleport only where <see cref="Data.LevelInfo.WallsStopTeleport"/>).</param>
/// <param name="open">Whether nothing stops it from a spot to another.</param>
/// <param name="generation">The game's read generation, by which the answer is kept.</param>
// (Asked per landing, a step back in the Barracks stood 3.0 s and one in the Jail 3.5 s with no input sent; run4157 09:26:41 and 09:27:54,
// 26 December 2026.)
public sealed class BlinkWay(Func<bool> stopped, Func<Point, Point, bool> open, GameStateGeneration generation)
{
    private (long Generation, bool Stopped)? _known;

    /// <summary>Whether a hop from the one spot gets to the other.</summary>
    /// <param name="from">Where the character stands.</param>
    /// <param name="to">The landing.</param>
    public bool Open(Point from, Point to)
    {
        if (_known is not { } known || known.Generation != generation.Current)
        {
            // (The generation noted after: the asking reads the game itself, and moves it on. Noted before, it was asked anew for every
            // landing all the same, 1.4 to 2.0 s a fight; run4158 09:36:43, 26 December 2026.)
            var now = stopped();
            _known = known = (generation.Current, now);
        }

        return !known.Stopped || open(from, to);
    }
}
