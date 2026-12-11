using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the monster reads (World.MonsterQueries), the threats on the
// way (World.ThreatTracker), the monsters given up on (World.TargetBlacklist), the fire and lightning (Combat.
// HazardService), the clear of an area (Combat.AreaClearer with its SummonersFirstSelector), the clear shot (Combat.
// RangedPositioning) and the monsters' stillness (Combat.MonsterMotionTracker) moved at stage 34, before what they still
// ask of the SampleBot: her read (Bot.Player), the act's map (Bot.Act and the one held, _act) and the grid here
// (Bot.GridHere and the one held, _grid), the retreat (Bot.Retreating, the Survival stages' Retreat), the travel flag
// and the walk under way (the Traveler's Travelling, the Walker's Current: L3, which the L1 reads may not use), the
// class's attack (CanHurt: the bot's IAttackStrategy, the SkillTableAttack it builds since stage 36) and the fight of one monster (Bot.Fight,
// which forwards to the library's FightEngine since stage 35: the clear asks it here until the composition root hands
// the clear its engine). The SampleBot's Bot implements it; it goes when the last of these moves. (Stage 62: the fight is
// asynchronous, FightAsync, the engine's.)

/// <summary>What the monster reads, the hazards and the clear of an area still borrow from the SampleBot's bot.</summary>
public interface ILegacyCombat
{
    /// <summary>The main player; stops when the game is gone.</summary>
    MainPlayer Player();

    /// <summary>The act's generated map (generated again when the act or the game changes).</summary>
    GeneratedAct Act { get; }

    /// <summary>The act's map as last generated, without generating it; null before the first.</summary>
    GeneratedAct? KnownAct { get; }

    /// <summary>The walkable grid of the level she is in, with the game's live collision laid over it.</summary>
    MapGrid GridHere();

    /// <summary>The grid last made by <see cref="GridHere"/>, without making one; null before the first.</summary>
    MapGrid? KnownGrid { get; }

    /// <summary>True while she retreats to town.</summary>
    bool Retreating { get; }

    /// <summary>True while she travels (the Traveler's flag): only what is worth its experience is fought.</summary>
    bool Travelling { get; }

    /// <summary>Where the walk under way goes and its path, or null when she is not walking.</summary>
    (Point Target, IReadOnlyList<Point>? Path)? CurrentWalk { get; }

    /// <summary>How near a monster is fought, in subtiles (Bot.FightRange).</summary>
    int FightRange { get; }

    /// <summary>True when one of her attacks can hurt the monster (the class's combat).</summary>
    bool CanHurt(MainPlayer player, Monster monster);

    /// <summary>Attacks one monster until it dies, leaves, or <paramref name="seconds"/> pass (Bot.Fight).</summary>
    Task FightAsync(UnitId id, int seconds, CancellationToken cancellationToken = default);
}
