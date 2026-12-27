using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Whether the character stays for a blast of theirs that is about to come down on the boss running up to them, rather than stepping away from it: the
/// boss is alone, what falls lands within <see cref="Within"/> where it will be by then, and the character is healthy enough to take a blow meanwhile.
/// </summary>
// (Korlic alone, immune to cold: 54 hops in 96 s, some 1,300 mana of them, and 18 Meteors, most down where Korlic no longer was, as each hop drew them away
// a second after the last while a Meteor falls for 2.4: 46 % to 37 % of its life and out of mana at 86 % of their own; run4266 16:30:22-16:31:58,
// 27 December 2026.)
public sealed class BlastAboutToLand
{
    /// <summary>How soon it must land: less than a Meteor's whole fall, so that it is cast from afar and only its end is stood out beside the boss.</summary>
    public static readonly TimeSpan Within = TimeSpan.FromSeconds(1.5);

    // Another enemy so near has a part in it: the character is no longer up against one alone.
    private const int Alone = 20;

    private readonly MonsterQueries _monsters;
    private readonly SkillCooldowns _casts;
    private readonly VitalsHistory _vitals;
    private readonly TimeProvider _time;

    /// <summary>Knows what falls by <paramref name="casts"/>.</summary>
    /// <param name="monsters">The enemies near them, their pace and resistances.</param>
    /// <param name="casts">What was cast at which spot, and when it lands.</param>
    /// <param name="vitals">Their life of late.</param>
    /// <param name="clock">The time.</param>
    public BlastAboutToLand(MonsterQueries monsters, SkillCooldowns casts, VitalsHistory vitals, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(casts);
        ArgumentNullException.ThrowIfNull(vitals);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _casts, _vitals, _time) = (monsters, casts, vitals, clock.Time);
    }

    /// <summary>True when the character stays for it.</summary>
    /// <param name="player">Them, as just read.</param>
    /// <param name="boss">The boss beside them or on its way.</param>
    public bool On(MainPlayer player, Monster boss)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(boss);
        return _casts.Landing(Within) is { Count: > 0 } blasts
            // (An act boss's blows kill, and so do those of one twice as strong or against a cursed character.)
            && !DefaultSurvivalPolicy.ActBosses.Contains(boss.Class) && !boss.Mods.Contains((int)MonsterMod.ExtraStrong)
            && !player.States.Any(DefaultSurvivalPolicy.DangerousCurses.Contains)
            && NearlyDead.Steady(player, _vitals, _time.GetUtcNow().UtcDateTime)
            && blasts.Any(b => (SkillTableAttack.ResistanceOf(b.Skill) is not { } by || _monsters.Resistance(player, boss, by) < 95)
                && OnItsWay(boss.Position, player.Position, _monsters.Comes(boss, b.In.TotalSeconds)).DistanceTo(b.At) <= SkillCooldowns.Blast)
            && !_monsters.Enemies(player.Position, Alone).Any(m => m.Id != boss.Id);
    }

    // Where one that runs straight at the character is after so many steps, beside them at the furthest.
    // (A blast is aimed there, not at the character's own feet: 2 to 15 off them, Korlic on its way.)
    internal static Point OnItsWay(Point from, Point to, double steps)
    {
        var way = from.DistanceTo(to);
        var share = way <= 0 ? 1 : Math.Clamp(steps / way, 0, 1);
        return new Point((int)Math.Round(from.X + ((to.X - from.X) * share)), (int)Math.Round(from.Y + ((to.Y - from.Y) * share)));
    }
}
