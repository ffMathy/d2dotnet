using D2Dotnet.Game;

namespace D2Dotnet.Automation.Movement;

// Stage 28 of the architecture's migration: the SampleBot's Bot.CastMs (550), the time a cast's animation takes before the next
// cast goes. Stage 41 (a behaviour: commit): the time is their faster cast rate's breakpoint, read from their stats at each
// cast (MainPlayer.CastingFrames: the class's base cast animation and the effective FCR, capped at 75), at the game's 25
// frames a second, plus the 30 ms the old 550 held over 13 frames (the game's tick and the read). A Sorceress at 0% is
// 13 frames, 550 ms, as before; with 20% 11 frames (470), 63% 9 (390), 105% 8 (350), 200% 7 (310).

/// <summary>How long a cast's animation lasts, before which another cast is lost (an options record, section 5.8).</summary>
public sealed record CastTiming
{
    /// <summary>
    /// The time from one cast's start to when the next can go without their stats: 13 frames at 0% faster cast rate, about
    /// half a second (a cast within it is lost, the hop counted failed after 0.8 s, and a walk step taken: 2 to 3.6 s
    /// between hops).
    /// </summary>
    public TimeSpan Cast { get; init; } = TimeSpan.FromMilliseconds(550);

    /// <summary>One frame of the game (25 a second).</summary>
    public TimeSpan Frame { get; init; } = TimeSpan.FromMilliseconds(40);

    /// <summary>What a cast is waited past its frames: the game's tick and the read (the old 550 over 13 frames).</summary>
    public TimeSpan Settle { get; init; } = TimeSpan.FromMilliseconds(30);

    /// <summary>False: <see cref="Cast"/> whatever their faster cast rate (the time before stage 41).</summary>
    public bool FromBreakpoints { get; init; } = true;

    /// <summary>The time from a cast's start to when their next can go: their breakpoint's frames, and the settle.</summary>
    /// <param name="player">Them, with their faster cast rate.</param>
    public TimeSpan For(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return FromBreakpoints ? Frame * player.CastingFrames + Settle : Cast;
    }
}
