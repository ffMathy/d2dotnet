using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of the architecture's migration: the summoner's rule of Bot.Fight's loop (Bot.Fight.cs), moved verbatim with its
// comments: the fight ends, and the clear of the area (AreaClearer, its SummonersFirstSelector) picks the summoner next.

/// <summary>
/// A summoner, or one that curses them, come into reach with a clear shot at it, goes first (<see cref="MonsterQueries.KillFirstRank"/>):
/// the fight of another ends ("left for a summoner").
/// </summary>
public sealed class SummonerPriority : IFightTactic
{
    private readonly MonsterQueries _monsters;
    private readonly TargetBlacklist _blacklist;

    /// <summary>The outcomes of a fight left for one to kill first.</summary>
    internal const string ForOneToKill = "left for one they can kill sooner", ForASummoner = "left for a summoner", ForACurser = "left for one that curses them, heals the others or whose aura is on them";

    private UnitId? _leftFor;

    // Whether the target is hardly hurt is worked out so often, as is its being left for another.
    private static readonly TimeSpan AskEvery = TimeSpan.FromSeconds(1);
    private DateTimeOffset _asked;

    // The one a fight was last left for, until the next fight shows whether it was taken up; and those that were not, let be until then.
    private (UnitId Id, int Rank)? _expected;
    private readonly Dictionary<UnitId, DateTimeOffset> _passedBy = [];

    // How long one not taken up is let be: a few fights, for it to come nearer or the character to stand elsewhere.
    private static readonly TimeSpan LetBe = TimeSpan.FromSeconds(5);

    /// <summary>Asks <paramref name="monsters"/> for the summoners near them.</summary>
    /// <param name="monsters">The enemies near them, the summoners, the immune and the monster in the way.</param>
    /// <param name="blacklist">The summoners given up on.</param>
    public SummonerPriority(MonsterQueries monsters, TargetBlacklist blacklist)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(blacklist);
        (_monsters, _blacklist) = (monsters, blacklist);
    }

    /// <summary>Which summoners the character can shoot, from here or from a hop away (null: those with a free line).</summary>
    public RaiserReach? Reach { get; init; }

    /// <summary>
    /// The selector that picks the next target: a fight is left only for one it would not pass over for now (their shots on their
    /// way kill it). Null: only the blasts are asked.
    /// </summary>
    // (Without it the character left six Doom Knights in 2 s, 0.2 s each with not a shot, for a curser the next pick passed over, and
    // stood among ten of them: 100 % to 55 %, out of the game, the Chaos Sanctuary, run3585 22:31:05-22:31:07.)
    public SummonersFirstSelector? Selector { get; init; }

    /// <summary>What time it is.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Where a blast of theirs is on its way down (null: nothing is known of any).</summary>
    public SkillCooldowns? Blasts { get; init; }

    /// <inheritdoc/>
    public int Order => 500;

    /// <inheritdoc/>
    /// <remarks>(Stage 62: it waits on nothing; the answer is ready when it returns.)</remarks>
    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(Try(context));

    private bool LeftToABlast(MainPlayer player, Monster monster) => (Selector ?? (_none ??= new SummonersFirstSelector(_monsters))).LeftToABlast(player, monster, Blasts);

    private SummonersFirstSelector? _none;

    private TacticResult Try(FightContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var player = context.Player;
        var monster = context.Target;
        // A summoner come into reach goes first (FightNearby picks it next).
        // (Not a boss: a quest fights it again at once, and the two took turns, 0.1 s each, Izual at 15%.)
        // Only a summoner the character can shoot: none of the others in the line to them (their bolts burst on them, and the fight
        // with them ends at once as no shot). Else the character left each Flayer for a Flayer Shaman behind five of them, and
        // fought nothing at all while they hit them: three times driven out of the Flayer Jungle.
        // And one that makes the makers before what it made: an egg's fight is left for the sand maggot that lays them.
        var rank = _monsters.KillFirstRank(monster);
        // (Whoever picks the next fight may not have the one left for on their list: a boss's guards do not hold one that curses from beyond them.
        // 31 guards' fights in 11 s at Lord De Seis, 29 left for such a one with nothing cast, the mercenary dead and the character at 30 %;
        // run4036 22:57:12-22:57:17, 24 December 2026. Not taken up, it is let be.)
        if (_expected is { } expected)
        {
            _expected = null;
            if (monster.Id != expected.Id && rank < expected.Rank)
            {
                // (And the others that matter as much as it: whoever picks passes them by too. Three to fight on the way to a waypoint, several Hell Whips beyond them: seven
                // fights in a second without a cast, at 53 % with eleven about; run4516 14:33:27-14:33:28, 30 December 2026.)
                _passedBy[expected.Id] = Time.GetUtcNow() + LetBe;
                foreach (var other in _monsters.Enemies(player.Position, ThreatTracker.FightRange + MonsterQueries.SummonerReach)
                             .Where(m => m.Id != monster.Id && _monsters.KillFirstRank(m) == expected.Rank))
                    _passedBy[other.Id] = Time.GetUtcNow() + LetBe;
            }
        }

        // (A fight aside from one out of reach is left for a raiser in reach only. Kessra went up to a Grotesque, turned to a Grotesque Wyrm beside them, left that one for the
        // Grotesque, still out of reach, and so on: eight fights in a second without a cast, fourteen coming; run4487 03:10:46-03:10:47, 30 December 2026.)
        bool OutOfReach(Monster m) => context.Session.Aside && m.Position.DistanceTo(player.Position) > context.Reach;
        var blows = _monsters.ExplodesOnDeath(monster);
        // (Nor a fight aside from a boss's: the boss is what the fight was asked for, and it goes back to that one.)
        if (!context.Session.AsideFromABoss && !(blows && monster.Position.DistanceTo(player.Position) <= SummonersFirstSelector.BlastComing) && monster.Type is not (MonsterType.Unique or MonsterType.SuperUnique)
            && _monsters.Enemies(player.Position, ThreatTracker.FightRange + MonsterQueries.SummonerReach).ToList() is var nearSummoners
            // (Those that matter most first, and no farther than the first in reach: whether the character reaches one is the dear part.)
            && nearSummoners.OrderByDescending(_monsters.KillFirstRank).FirstOrDefault(m => _monsters.KillFirstRank(m) > rank && !OutOfReach(m) && Selector?.HardlyHurt(player, m) != true && !(_passedBy.TryGetValue(m.Id, out var until) && until > Time.GetUtcNow()) && !LeftToABlast(player, m) && Selector?.Waits(player, m) != true && !_blacklist.GivenUp(m.Id) && !_monsters.IsImmune(player, m)
                                      && !_blacklist.Hopeless(player, m)
                                      && (Reach?.Reaches(player, m, context.Grid)
                                          ?? (context.Grid.IsLineClear(player.Position, m.Position, RangedPositioning.MissileHalfWidth)
                                              && MonsterQueries.InTheWay(player.Position, m, nearSummoners.Where(o => o.Id != m.Id)) is null))) is { } first)
        {
            _expected = (first.Id, _monsters.KillFirstRank(first));
            return TacticResult.End(rank == 0 && nearSummoners.All(m => _monsters.MakerRank(m) == 0) ? ForACurser : ForASummoner);
        }

        // One that blows up as it dies is shot while it is still on its way: before anything that only shoots or strikes them.
        if (monster.Type is not (MonsterType.Unique or MonsterType.SuperUnique) && !blows
            && _monsters.Enemies(player.Position, SummonersFirstSelector.BlastComing).Where(m => _monsters.ExplodesOnDeath(m) && !_blacklist.GivenUp(m.Id) && !_monsters.IsImmune(player, m) && context.Grid.IsLineClear(player.Position, m.Position, RangedPositioning.MissileHalfWidth))
                .MinBy(m => m.Position.DistanceTo(player.Position)) is { } doll && doll.Id != _leftFor)
        {
            _leftFor = doll.Id; // (once for each: what the fight is for may pass it by)
            return TacticResult.End("left for one that blows up as it dies, before it is at them");
        }

        // One the character hardly hurts is left for one they can kill that has come since: the next pick puts it after all of those.
        // (Once a second at most, so that a pick which passes the other over costs no more than that.)
        if (Selector is { } selector && !context.Session.AsideFromABoss && !blows && Time.GetUtcNow() - _asked >= AskEvery)
        {
            _asked = Time.GetUtcNow();
            if (selector.HardlyHurt(player, monster)
                && AnotherTarget.Find(_monsters, _blacklist, player, monster, context.Grid, Math.Max(context.Reach, SummonersFirstSelector.CloseBy),
                    m => !_monsters.OnlyStands(m) && !_monsters.IsCopy(m) && !selector.Waits(player, m) && selector.GoesBeforeHardlyHurt(player, monster, m)) is not null)
                return TacticResult.End(ForOneToKill);
        }

        // One a blast of theirs falls on is left for the others until it is down, when one of them has none on its way and can be shot.
        // (Not a boss, as above: their fight ended so five times in a row in 0.0 s each, and Lord De Seis was left at 100 % for the
        // next seal, run2739 06:32:25.)
        // (Nor one it takes little off, or that raises the others and heals fast: SummonersFirstSelector.LeftToABlast.)
        if (!blows && monster.Type is not (MonsterType.Unique or MonsterType.SuperUnique) && LeftToABlast(player, monster) && monster.Position.DistanceTo(player.Position) > SummonersFirstSelector.CloseBy
            && AnotherTarget.Find(_monsters, _blacklist, player, monster, context.Grid, ThreatTracker.FightRange, m => !LeftToABlast(player, m)) is not null)
            return TacticResult.End("left for the others: a blast is on its way down on it");

        return TacticResult.Pass;
    }
}
