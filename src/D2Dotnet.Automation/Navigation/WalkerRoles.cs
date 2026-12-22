using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Navigation;

// Stage 69 (step 11) of the architecture's migration: what the walk borrowed from the SampleBot's bot through the ILegacyWalk seam,
// now the roles that do it, handed to the Walker together. The walk sits in the middle of the big cycle (walk -> fight ->
// move -> walk; walk -> loot -> walk): the edges back to what walks (the explorer, the movement, the fight on the way and
// the Meteor) are Lazy, so no role is made before the walker it takes.

/// <summary>The roles the walk asks on the way: the spot's name, the cursor, the rooms passed, the teleport's rule, the fight.</summary>
public sealed class WalkerRoles
{
    /// <summary>The roles the walk asks on the way.</summary>
    /// <param name="spots">The spot's name, for the panel (was Bot.Describe).</param>
    /// <param name="cursor">The cursor emptied as a walk starts (was Bot.ClearCursorAsync).</param>
    /// <param name="explorer">The rooms passed while exploring a level, noted at each step (was ILegacyWalk.NotePassing).</param>
    /// <param name="walkState">Travelling and retreating (was Bot.Traveler.Travelling and Bot.Retreating).</param>
    /// <param name="movement">Whether the character can blink now, for the teleport's rule (was Bot.Movement).</param>
    /// <param name="blacklist">The monsters given up on.</param>
    /// <param name="threats">A monster the character would fight now, which ends a step early.</param>
    /// <param name="bus">The commands' bus: the fight on the way (ClearAround).</param>
    /// <param name="packs">The Meteor where a hop lands.</param>
    /// <param name="fieldMode">Whether gold is being farmed, when the mana is kept for the fights (null: never).</param>
    /// <param name="rest">Life and mana filled up before a hop (null: never).</param>
    public WalkerRoles(ISpotDescriber spots, ICursorClearer cursor, Lazy<LevelExplorer> explorer, IWalkState walkState, Lazy<IMovement> movement,
        TargetBlacklist blacklist, ThreatTracker threats, Wolverine.IMessageBus bus, Lazy<IPackOpener> packs,
        FieldMode? fieldMode = null, Lazy<IHopRest>? rest = null)
    {
        ArgumentNullException.ThrowIfNull(spots);
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(explorer);
        ArgumentNullException.ThrowIfNull(walkState);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(blacklist);
        ArgumentNullException.ThrowIfNull(threats);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(packs);
        (Spots, Cursor, Explorer, WalkState, Movement, Blacklist, Threats, Bus, Packs) =
            (spots, cursor, explorer, walkState, movement, blacklist, threats, bus, packs);
        (FieldMode, Rest) = (fieldMode, rest);
    }

    /// <summary>The spot's name, for the panel.</summary>
    public ISpotDescriber Spots { get; }

    /// <summary>The cursor emptied as a walk starts.</summary>
    public ICursorClearer Cursor { get; }

    /// <summary>The rooms passed while exploring a level.</summary>
    public Lazy<LevelExplorer> Explorer { get; }

    /// <summary>Travelling and retreating.</summary>
    public IWalkState WalkState { get; }

    /// <summary>Whether the character can blink now.</summary>
    public Lazy<IMovement> Movement { get; }

    /// <summary>The monsters given up on.</summary>
    public TargetBlacklist Blacklist { get; }

    /// <summary>A monster the character would fight now.</summary>
    public ThreatTracker Threats { get; }

    /// <summary>The commands' bus: the fight on the way.</summary>
    public Wolverine.IMessageBus Bus { get; }

    /// <summary>The Meteor where a hop lands.</summary>
    public Lazy<IPackOpener> Packs { get; }

    /// <summary>Whether gold is being farmed (null: never).</summary>
    public FieldMode? FieldMode { get; }

    /// <summary>Life and mana filled up before a hop (null: never).</summary>
    public Lazy<IHopRest>? Rest { get; }
}
