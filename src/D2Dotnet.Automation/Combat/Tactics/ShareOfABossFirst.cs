using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A boss that has come within reach of the skill that takes a share of its life (<see cref="LifeShare"/>, the Sorceress's Static Field): the
/// cast, before the hop away from it. Only while the character is healthy and has not just lost much life, with no pack about them or shooting at them, and not beside the boss under a curse.
/// </summary>
// (Diablo came within 7 of Ysmira five times in 27 s, and each time the character hopped off to throw Fire Balls: 130 of Diablo's 6,427 life each,
// where a cast of Static Field takes a sixth of what is left, some 1,070 at first, for less mana. 64 % left when the character had to go; the skill's own
// step comes after the hop's and never had its turn. run4002 13:40:20-13:40:47, 24 December 2026. The guides have Static Field do the first
// part of every boss: maxroll.gg's Meteor Sorceress, gamerguides.com's Diablo.)
public sealed class ShareOfABossFirst : IFightTactic
{
    /// <summary>The least life, in percent, the character stays beside a boss for a cast with.</summary>
    public const int LeastLife = 55;

    /// <summary>The life, in percent, lost within <see cref="Lately"/> that sends the character away first.</summary>
    public const int MostLost = 25;

    /// <summary>How many others round them make a pack: no cast among it.</summary>
    public const int Pack = 3;

    /// <summary>How long back lost life is looked at: a cast and the blow that came during it.</summary>
    public static readonly TimeSpan Lately = TimeSpan.FromSeconds(1.5);

    // What a hop away takes after the cast.
    private const double HopTakes = 0.3;

    private readonly LifeShare _share;
    private readonly ShareOfLifeCast _cast;
    private readonly MonsterQueries _monsters;
    private readonly TimeProvider _time;

    /// <summary>Casts <paramref name="share"/>.</summary>
    /// <param name="share">When it is worth it, and the cast.</param>
    /// <param name="monsters">The enemies about them.</param>
    /// <param name="clock">The time.</param>
    public ShareOfABossFirst(LifeShare share, MonsterQueries monsters, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(share);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(clock);
        (_share, _monsters, _time) = (share, monsters, clock.Time);
        _cast = new ShareOfLifeCast(share, clock);
    }

    /// <summary>Their life as the character has really lost it of late (null: only the life left counts).</summary>
    public VitalsHistory? Vitals { get; init; }

    /// <summary>Which monsters shoot from afar (null: only those close by make a pack).</summary>
    public Shooters? Shooters { get; init; }

    // Whether so many that shoot have a clear line to the character that they are a pack from where they stand: the character is out of their line first.
    // (Eleven of Baal's cold mages 7 to 15 off, two casts at them and their leader, no other within 8: 78 % to dead within 1.5 s; run4281 22:36:16, 27 December 2026.)
    private bool UnderFire(FightContext context) => Shooters is { } shooters
        && _monsters.Enemies(context.Player.Position, MonsterStrength.ShotReach)
            .Count(m => !IsBoss(m) && shooters.Shoots(m, context.Player.Area) && context.Grid.IsLineClear(m.Position, context.Player.Position)) >= Combat.Shooters.Many;

    /// <inheritdoc/>
    public int Order => 545;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var player = context.Player;
        if (!NearlyDead.Steady(player, Vitals, _time.GetUtcNow().UtcDateTime)
            || !_monsters.Enemies(player.Position, OutOfThePack.Reach).Any(m => IsBoss(m) && _share.ReachFor(player, m) is { } reach && m.Position.DistanceTo(player.Position) <= reach)
            || _monsters.Enemies(player.Position, OutOfThePack.Close).Count(m => !IsBoss(m)) >= Pack
            || UnderFire(context)
            // (Four casts 3 to 4 steps from a Council member of Hell under Amplify Damage: 96 % to 60 % in two seconds, and out of the game soon after; run4218
            // 04:32:13-04:32:22. And two with four of them running up, 20 off as the first was begun: 75 % to 23 %; run4221 05:05:07, 27 December 2026.)
            || player.States.Any(DefaultSurvivalPolicy.DangerousCurses.Contains) && _monsters.HeavyBlowWithin(player, player.CastingFrames / 25.0 + HopTakes)
            // (Nor with more than the boss itself striking hard there, the curse on them yet or not: with Ismail 2 off and one of the High Council 3 off, 80 % to 11 % within
            // two seconds, Amplify Damage laid on them while they cast; run4223 05:57:19, 27 December 2026.)
            || _monsters.HardGuardStrikes(player)
            // (Nor within the blows of one that strikes hard, on its own and no curse about: Toorc Icefist, extra fast, 17 off as the character landed and 3 off after a
            // Blizzard and a Static Field: 95 % to 34 %; run4233 08:06:17, and 93 % to 43 % in run4232 07:47:17, 27 December 2026. All nine such blows among the
            // Council came from a member at arm's length. An act's boss is given the cast still: Diablo loses a sixth to it.)
            || _monsters.HardUniqueWithin(player, player.CastingFrames / 25.0 + HopTakes))
            return TacticResult.Pass;
        return await _cast.TryAsync(context, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsBoss(Monster monster) => monster.Type is MonsterType.Unique or MonsterType.SuperUnique;
}
