using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: the SampleBot's Bot.LastFlinch and FlinchedLately (Bot.Fight.cs), moved verbatim
// with their comments: the attack's burst notes a flinch, the step back (Kite) asks for one lately. The times are the
// TimeProvider's (the system's in the bot, so the same as DateTime.UtcNow).

/// <summary>When the character was last seen flinching from a hit (mode 4, get hit): a hit-locked caster casts nothing.</summary>
public sealed class FlinchWatch
{
    private readonly TimeProvider _time;

    /// <summary>A watch timed by <paramref name="time"/> (the system's by default).</summary>
    public FlinchWatch(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    /// <summary>When the character was last seen flinching from a hit (mode 4, get hit): a hit-locked caster casts nothing.</summary>
    public DateTime LastFlinch { get; set; } = DateTime.MinValue;

    /// <summary>Notes a flinch now when <paramref name="player"/> is in mode 4 (get hit).</summary>
    public void Note(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Mode == 4)
            LastFlinch = Now();
    }

    /// <summary>True when the character flinched in the last 2 seconds (this read noted first).</summary>
    public bool FlinchedLately(MainPlayer player)
    {
        Note(player);
        return Now() - LastFlinch < TimeSpan.FromSeconds(2);
    }
}
