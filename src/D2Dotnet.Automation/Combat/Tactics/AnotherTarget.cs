using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// The one answer to "is there another the character can shoot instead": the nearest other enemy within a range that the character can hurt, with a
/// clear line, and that the fight has not given up on (<see cref="TargetBlacklist.GivenUp"/>), so a tactic that leaves its target
/// for it leaves it for one the fight will pick.
/// </summary>
// (Hell's Jail, run3600 00:24:13-21: "Not closer to BoneArcher: BoneMage3 is in range, 11 off; that one first", eight seconds of
// fights ended with no attack, each for a Bone Mage given up 30 s before ("no shot after 2,3 s"), which the fight never picked;
// 63 % to 44 % and out of the game. Three tactics asked it, each its own way: Approach never asked whether it was given up.)
internal static class AnotherTarget
{
    // How near another counts as "in range" at the least: a step or two, for one whose weapon reaches less (every ranged
    // build reaches further). (A Barbarian's 3 found none of a pack 4 to 6 off: Catacombs, run3667 21:48:48-21:49:00.)
    private const int StepOrTwo = 6;

    /// <summary>
    /// The one to fight instead of walking on to <paramref name="target"/>, out of reach: another within reach, or a step or
    /// two off and nearer than the target.
    /// </summary>
    // (Nearer, or the two turned on each other: a Dark One 3 off left for one 6 off, then that one for the first, 28 fights
    // ended in a second, run3669 22:06:33, 19 December 2026.)
    // (Never one that matters less than the target: a raiser is not left for what they raise. Radament, who raises the dead, was
    // left 10 away for a Burning Dead 3 off again and again, one of them swung at 14 times from 98% to 100%; driven out three
    // times, run3677 23:09-23:17, 19 December 2026. One that truly walls the way is fought through by the walk.)
    // (The target's rank is the fight's, asked once as it started: FightSession.KillFirst.)
    // (Never one the selector passes over for now, a blast of theirs coming down on it: a World Killer left for that, the
    // Strangler picked instead out of range, and that one left for the World Killer again, some twenty fights in a second and
    // not a shot; run3870 19:48:42, 22 December 2026, 77 fights ended so in twelve minutes.)
    // (Nor, of two bosses, one that takes them much longer to kill: SummonersFirstSelector.TakesMuchLonger.)
    // (Nor one that only stands there, a barricade, for one that can hurt them: run3972 01:23:51, 24 December 2026.)
    // (Of several the character hardly hurts, the one that dies much sooner, as SummonerPriority has it, not the nearest; and none of them for a target much nearer its end and a few steps off.
    // The Grand Vizier's Storm Casters, immune to lightning: the nearest fought "first", left within a second for one half dead, and the nearest "first" again, seven times in seven
    // seconds with a cast each, while they healed; one of them from 1 % to 17 %, and two trips' mana without a kill; run4512 11:36:14-11:39:53, 30 December 2026.)
    public static Monster? Instead(MonsterQueries monsters, TargetBlacklist? blacklist, MainPlayer player, Monster target, MapGrid grid, int reach, int killFirst = 0,
        SummonersFirstSelector? selector = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        var far = player.Position.DistanceTo(target.Position);
        var others = Among(monsters, blacklist, player, target, grid, Math.Max(reach, StepOrTwo),
            m => player.Position.DistanceTo(m.Position) is var d && (d <= reach || d < far) && (!monsters.OnlyStands(m) || monsters.OnlyStands(target)) && (!monsters.IsCopy(m) || monsters.IsCopy(target)) && !monsters.HoppedPast(player, m)
                && (killFirst == 0 || monsters.KillFirstRank(m) >= killFirst)
                && selector?.Waits(player, m) != true && selector?.TakesMuchLonger(player, target, m) != true);
        if (selector is null)
            return others.FirstOrDefault();
        var inReach = others.ToList();
        var one = inReach.Find(m => !inReach.Exists(o => o.Id != m.Id && GivesWay(m, o))) ?? inReach.FirstOrDefault();
        return one is not null && far <= reach + StepOrTwo && GivesWay(one, target) && grid.IsLineClear(player.Position, target.Position, RangedPositioning.MissileHalfWidth) ? null : one;

        bool GivesWay(Monster m, Monster to) => selector.HardlyHurt(player, m) && selector.GoesBeforeHardlyHurt(player, m, to);
    }

    /// <summary>
    /// How much the target matters once it cannot be shot from here: <paramref name="killFirst"/>, but none for one that only curses,
    /// heals or lends its aura (rank 1) when who fights it casts from afar and has no hop. It goes first where it can be shot
    /// (<see cref="RaiserReach"/>); out of reach it is any other. One that raises others keeps its rank: what it raises never ends.
    /// </summary>
    // (An Oblivion Knight of the Chaos Sanctuary stepped back out of range, and Osmund walked 2.5 s after it with fifteen monsters at
    // hand, 84 % to 38 %; the next game it stood behind a wall, and they held still for it to come round while eleven came, 84 % to
    // 34 %: run3923 14:53:50 and 14:56:24, 23 December 2026.)
    // (But with a crowd in reach of a spell cast from close by, even one that raises others: the way to it leads through them all, and not a cast is made on it.
    // Radament 18 off behind some twenty skeletons, a wind Druid whose Tornado is cast from 7 went closer to Radament for 2.4 s among them, no attack, 100 % to 44 %,
    // and out of the game; run4327 08:18:55-08:18:57, 28 December 2026.)
    public static int RankOutOfReach(int killFirst, MainPlayer player, ICharacterProfileProvider? profiles, IMovement movement, bool crowdInReach = false) =>
        (killFirst == 1 || crowdInReach) && profiles?.For(player).Style.FightsFromAfar == true && !movement.Can(MobilityKind.Blink, new MoveContext(player)) ? 0 : killFirst;

    /// <summary>Whether so many others that the character can hurt stand within <paramref name="reach"/>, that of a spell cast from close by, that there is no way past them to <paramref name="target"/>.</summary>
    public static bool CrowdInReach(MonsterQueries monsters, MainPlayer player, Monster target, int reach) =>
        CastReach.FromCloseBy(reach) && monsters.Enemies(player.Position, reach).Where(m => m.Id != target.Id && !monsters.IsImmune(player, m)).Take(BackToTheWall.Crowd).Count() == BackToTheWall.Crowd;

    /// <summary>
    /// Whether <paramref name="target"/>, which can be shot from here, has no more than half the life left of <paramref name="beside"/>, at arm's length: it is finished first, as
    /// one dead strikes no more and two hurt strike as before.
    /// </summary>
    // (The Grand Vizier's Storm Casters: one left at 22 % for a fresh one that had come up, that one at 96 % for the next, then 76 %, 93 %, 89 %, 85 % and 82 %: two trips' mana, some
    // eighty Fire Blasts and one of them dead; run4515 13:58:07-13:59:49, 30 December 2026.)
    public static bool FinishedFirst(MainPlayer player, Monster target, Monster beside, MapGrid grid, int reach) =>
        2 * (target.LifePercent ?? 100) <= (beside.LifePercent ?? 100) && player.Position.DistanceTo(target.Position) <= reach
        && grid.IsLineClear(player.Position, target.Position, RangedPositioning.MissileHalfWidth);

    public static Monster? Find(MonsterQueries monsters, TargetBlacklist? blacklist, MainPlayer player, Monster target, MapGrid grid, int range,
        Func<Monster, bool>? also = null) => Among(monsters, blacklist, player, target, grid, range, also).FirstOrDefault();

    private static IEnumerable<Monster> Among(MonsterQueries monsters, TargetBlacklist? blacklist, MainPlayer player, Monster target, MapGrid grid, int range,
        Func<Monster, bool>? also) =>
        monsters.Enemies(player.Position, range).Where(m => m.Id != target.Id && blacklist?.GivenUp(m.Id) != true
            && !monsters.IsImmune(player, m) && (also?.Invoke(m) ?? true)
            && grid.IsLineClear(player.Position, m.Position, RangedPositioning.MissileHalfWidth));
}
