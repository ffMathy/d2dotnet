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
    public static Monster? Instead(MonsterQueries monsters, TargetBlacklist? blacklist, MainPlayer player, Monster target, MapGrid grid, int reach, int killFirst = 0,
        SummonersFirstSelector? selector = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        var far = player.Position.DistanceTo(target.Position);
        return Find(monsters, blacklist, player, target, grid, Math.Max(reach, StepOrTwo),
            m => player.Position.DistanceTo(m.Position) is var d && (d <= reach || d < far) && (killFirst == 0 || monsters.KillFirstRank(m) >= killFirst)
                && selector?.Waits(player, m) != true);
    }

    public static Monster? Find(MonsterQueries monsters, TargetBlacklist? blacklist, MainPlayer player, Monster target, MapGrid grid, int range,
        Func<Monster, bool>? also = null) =>
        monsters.Enemies(player.Position, range).FirstOrDefault(m => m.Id != target.Id && blacklist?.GivenUp(m.Id) != true
            && !monsters.IsImmune(player, m) && (also?.Invoke(m) ?? true)
            && grid.IsLineClear(player.Position, m.Position, RangedPositioning.MissileHalfWidth));
}
