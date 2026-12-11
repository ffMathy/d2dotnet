using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of docs/architecture.md: the summoner's rule of Bot.Fight's loop (Bot.Fight.cs), moved verbatim with its
// comments: the fight ends, and the clear of the area (AreaClearer, its SummonersFirstSelector) picks the summoner next.

/// <summary>A summoner come into reach, with a clear shot at it, goes first: the fight of another ends ("left for a summoner").</summary>
public sealed class SummonerPriority : IFightTactic
{
    private readonly MonsterQueries _monsters;
    private readonly TargetBlacklist _blacklist;
    private readonly ILegacyCombat _combat;

    /// <summary>Asks <paramref name="monsters"/> for the summoners near her.</summary>
    /// <param name="monsters">The enemies near her, the summoners, the immune and the monster in the way.</param>
    /// <param name="blacklist">The summoners given up on.</param>
    /// <param name="combat">The fight's range.</param>
    public SummonerPriority(MonsterQueries monsters, TargetBlacklist blacklist, ILegacyCombat combat)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(blacklist);
        ArgumentNullException.ThrowIfNull(combat);
        (_monsters, _blacklist, _combat) = (monsters, blacklist, combat);
    }

    /// <inheritdoc/>
    public int Order => 500;

    /// <inheritdoc/>
    /// <remarks>(Stage 62: it waits on nothing; the answer is ready when it returns.)</remarks>
    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(Try(context));

    private TacticResult Try(FightContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var player = context.Player;
        var monster = context.Target;
        // A summoner come into reach goes first (FightNearby picks it next).
        // (Not a boss: a quest fights it again at once, and the two took turns, 0.1 s each, Izual at 15%.)
        // Only a summoner she can shoot: none of the others in the line to him (her bolts burst on them, and the fight
        // with him ends at once as no shot). Else she left each Flayer for a Flayer Shaman behind five of them, and
        // fought nothing at all while they hit her: three times driven out of the Flayer Jungle.
        if (!_monsters.IsSummoner(monster) && monster.Type is not (MonsterType.Unique or MonsterType.SuperUnique)
            && _monsters.Enemies(player.Position, _combat.FightRange + MonsterQueries.SummonerReach).ToList() is var nearSummoners
            && nearSummoners.Any(m => _monsters.IsSummoner(m) && !_blacklist.GivenUp(m.Id) && !_monsters.IsImmune(player, m)
                                      && context.Grid.IsLineClear(player.Position, m.Position, RangedPositioning.MissileHalfWidth)
                                      && MonsterQueries.InTheWay(player.Position, m, nearSummoners.Where(o => o.Id != m.Id)) is null))
            return TacticResult.End("left for a summoner");

        return TacticResult.Pass;
    }
}
