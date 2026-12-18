using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

// Stage 34 of the architecture's migration: FightNearby's choice of the next monster (Bot.Fight.cs), moved verbatim: summoners
// first, then (for an attack that costs mana) those that drain it, then those with a clear line, then the nearest. The
// interface takes her and the grid, not a FightContext (stage 35's) as section 5.4's Next(FightContext, ...) does.

/// <summary>Which monster to fight next.</summary>
/// <remarks>
/// Default <see cref="SummonersFirstSelector"/>: a summoner she has a line to, then who drains her mana, then who
/// she has a line to, the nearest first. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="ITargetSelector"/></example>
public interface ITargetSelector
{
    /// <summary>The monster of <paramref name="candidates"/> to fight next, or null when there is none.</summary>
    /// <param name="player">Her.</param>
    /// <param name="grid">The grid here, for the lines.</param>
    /// <param name="candidates">The monsters worth fighting.</param>
    Monster? Next(MainPlayer player, MapGrid grid, IReadOnlyList<Monster> candidates);
}

/// <summary>Summoners with a clear line first, then those that curse her, then the mana drainers (for a spell), then a clear line, then the nearest.</summary>
public sealed class SummonersFirstSelector : ITargetSelector
{
    private readonly MonsterQueries _monsters;

    /// <summary>Asks <paramref name="monsters"/> which summon and which drain mana.</summary>
    public SummonersFirstSelector(MonsterQueries monsters)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        _monsters = monsters;
    }

    /// <summary>Which of them she can shoot, from here or from a hop away (null: those with a clear line).</summary>
    public RaiserReach? Reach { get; init; }

    /// <summary>Where a blast of hers is on its way down: one seen to is passed over for another meanwhile (null: none is).</summary>
    public SkillCooldowns? Blasts { get; init; }

    /// <summary>Her shots on their way: one they will kill is passed over for another (null: none is).</summary>
    public ShotsInFlight? Shots { get; init; }

    // One this near is fought, whatever falls on it.
    internal const int CloseBy = 6;

    // One that blows up as it dies goes first from here on: it runs at her, and takes half her life whoever kills it beside her.
    // (Two undead Stygian Dolls came while she went for a Dark Lord 25 off: 81% to 10%, Durance of Hate, 14 December 2026.
    // monstats2.txt's deathDmg: a share of its own life at what stands round it.)
    internal const int BlastComing = 20;

    /// <summary>
    /// True when <paramref name="monster"/> is passed over for now: a blast of hers falls on it, or her shots on their way
    /// will kill it. <see cref="SummonerPriority"/> asks this too, so a fight is never left for one this would not pick.
    /// </summary>
    public bool Waits(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        // (One a Meteor of hers falls on waits for it, the others go first meanwhile: never one that is at her.)
        // (Nor one that blows up: it runs on while the Meteor falls. Durance of Hate 1, 17:20:35: 78% to 32%.)
        return !(_monsters.ExplodesOnDeath(monster) && monster.Position.DistanceTo(player.Position) <= BlastComing) && Blasts?.SeenTo(monster.Position) == true
               && monster.Position.DistanceTo(player.Position) > CloseBy || Shots?.Enough(player, monster) == true;
    }

    /// <inheritdoc/>
    public Monster? Next(MainPlayer player, MapGrid grid, IReadOnlyList<Monster> candidates)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(candidates);
        bool Waits(Monster m) => this.Waits(player, m);
        return candidates
            .OrderBy(m => Waits(m) ? 1 : 0)
            .ThenBy(m => _monsters.ExplodesOnDeath(m) && m.Position.DistanceTo(player.Position) <= BlastComing
                && grid.IsLineClear(player.Position, m.Position, RangedPositioning.MissileHalfWidth) ? 0 : 1)
            // (A summoner only with a line to it: in the Plains of Despair three Flesh Spawners behind walls were walked after
            // one by one for 10 s, not a shot fired at full life and mana, until the pack round her had closed in and killed
            // her. One that comes into reach later ends another's fight: SummonerPriority.)
            // (What makes the makers before what it made: a sand maggot before its eggs, however near those lie.)
            .ThenByDescending(m => _monsters.KillFirstRank(m) is > 0 and var rank && (Reach?.Reaches(player, m, grid) ?? grid.IsLineClear(player.Position, m.Position, RangedPositioning.MissileHalfWidth)) ? rank : 0)
            .ThenBy(m => MonsterQueries.AttackUsesMana(player) && _monsters.DrainsMana(m) ? 0 : 1)
            .ThenBy(m => grid.IsLineClear(player.Position, m.Position, RangedPositioning.MissileHalfWidth) ? 0 : 1)
            .ThenBy(m => player.Position.DistanceTo(m.Position))
            .FirstOrDefault();
    }
}
