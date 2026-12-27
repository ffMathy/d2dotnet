namespace D2Dotnet.Automation.World;

/// <summary>
/// Something happened in the game that ends what the automation was doing (.claude/rules/architecture.md and
/// section 7.2): thrown where it is noticed (a heartbeat guard, the survival check, a walk giving up), carrying the
/// reason in plain words, and caught only where it is handled. A <c>catch (Exception</c> in automation code carries
/// <c>when (e is not AutomationInterruptedException)</c>.
/// </summary>
public class AutomationInterruptedException : Exception
{
    /// <summary>An interrupt for <paramref name="reason"/>.</summary>
    public AutomationInterruptedException(string reason)
        : base(reason)
    {
    }

    /// <summary>An interrupt for <paramref name="reason"/>, caused by <paramref name="inner"/>.</summary>
    public AutomationInterruptedException(string reason, Exception inner)
        : base(reason, inner)
    {
    }
}

/// <summary>
/// The automation stops on purpose, with the reason: End was pressed, the game is gone, the character is stuck. (Was the SampleBot's
/// <c>BotStopped</c>.)
/// </summary>
public class AutomationStoppedException : AutomationInterruptedException
{
    /// <summary>A stop for <paramref name="reason"/>.</summary>
    public AutomationStoppedException(string reason)
        : base(reason)
    {
    }

    /// <summary>A stop for <paramref name="reason"/>, caused by <paramref name="inner"/>.</summary>
    public AutomationStoppedException(string reason, Exception inner)
        : base(reason, inner)
    {
    }
}

/// <summary>
/// No game is running any more (the menus, a load between games): a stop, as every read of what is in a game throws it
/// ("Not in a game any more."). Its own type so that a beat whose game ended under it can tell it from any other stop.
/// </summary>
public sealed class NotInGameException : AutomationStoppedException
{
    /// <summary>No game: "Not in a game any more.".</summary>
    public NotInGameException()
        : base("Not in a game any more.")
    {
    }
}

/// <summary>The character died, here (thrown by <see cref="DeathGuard"/>; was the SampleBot's <c>Died</c>).</summary>
public sealed class CharacterDiedException : AutomationInterruptedException
{
    /// <summary>The character died in <paramref name="area"/> at <paramref name="position"/>.</summary>
    public CharacterDiedException(AreaId area, Point position)
        : base($"Died in {area} at {position}.")
    {
        (Area, Position) = (area, position);
    }

    /// <summary>Where the character died.</summary>
    public AreaId Area { get; }

    /// <summary>Where in <see cref="Area"/>, in subtiles.</summary>
    public Point Position { get; }
}

/// <summary>
/// Life is low and nothing is left to drink: out of the game at once (thrown by the survival check, stage 25; was
/// the SampleBot's <c>LowLife</c>).
/// </summary>
public sealed class LowLifeException : AutomationInterruptedException
{
    /// <summary>Out of the game for <paramref name="reason"/>.</summary>
    public LowLifeException(string reason)
        : base(reason)
    {
    }
}

/// <summary>
/// An errand in town (healing, selling, repairs): the character goes by town portal and comes back (thrown by the survival check
/// and the trips to town to sell or repair; was the SampleBot's <c>NeedTown</c>).
/// </summary>
public sealed class NeedTownException : AutomationInterruptedException
{
    /// <summary>To town for <paramref name="reason"/>.</summary>
    public NeedTownException(string reason)
        : base(reason)
    {
    }

    /// <summary>True when their life sends them (to be healed), not an errand (selling, repairs).</summary>
    public bool ForOwnLife { get; init; }

    /// <summary>True when their mana, spent with every potion for it, sends them out of a fight they come back to.</summary>
    public bool ForMana { get; init; }

    /// <summary>True for supplies, a sale, repairs or the mercenary, driven off by nothing: the place is no more dangerous for it, and the character comes back by the portal.</summary>
    public bool Errand { get; init; }
}

/// <summary>
/// The character could not get past something on the way: no path, or blocked for good (thrown by the walk, stage 30; was
/// the SampleBot's <c>Stuck</c>).
/// </summary>
public sealed class NavigationStuckException : AutomationStoppedException
{
    /// <summary>Stuck, for <paramref name="reason"/>.</summary>
    public NavigationStuckException(string reason)
        : base(reason)
    {
    }
}
