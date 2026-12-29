using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// How far the character casts from: the reach of the skill the character would use now, read from the game's tables (how fast its missile flies
/// and for how long), never more than their build's <see cref="CombatStyle.CastRange"/> (an aim much further is off the screen).
/// </summary>
/// <remarks>
/// A Frozen Orb's orb flies 10 for 30 frames, about 14 subtiles: cast at one 20 away, it bursts before it gets there. A skill
/// that comes down where it is aimed (a Meteor, a Blizzard) or that has no missile reaches as far as their build casts.
/// (The user, 18 December 2026: "trying to cast frozen orb further than what's possible".)
/// </remarks>
public sealed class CastReach
{
    private readonly ICharacterProfileProvider _profiles;
    private readonly Func<SkillTraits> _traits;
    private readonly Func<IAttackStrategy?> _attack;

    /// <summary>The reach of the skills <paramref name="attack"/> chooses, capped by the build's range from <paramref name="profiles"/>.</summary>
    /// <param name="profiles">Their build.</param>
    /// <param name="traits">The skills' traits from the game's tables.</param>
    /// <param name="attack">What the character casts now; asked late, as the attack is made after the fight's parts.</param>
    public CastReach(ICharacterProfileProvider profiles, Func<SkillTraits> traits, Func<IAttackStrategy?> attack)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(traits);
        ArgumentNullException.ThrowIfNull(attack);
        (_profiles, _traits, _attack) = (profiles, traits, attack);
    }

    /// <summary>The fewest subtiles a reach is: a melee swing's.</summary>
    public const int Least = 3;

    // The reach from which a skill is cast from afar.
    private const int FromAfar = 12;

    /// <summary>Whether a skill that reaches <paramref name="reach"/> is cast from close by (a Druid's Tornado), so that keeping far off is keeping from casting.</summary>
    /// <param name="reach">How far it reaches, in subtiles.</param>
    internal static bool FromCloseBy(int reach) => reach < FromAfar;

    /// <summary>Whether what the character casts now reaches so short that they have to come close (a Druid's Tornado).</summary>
    /// <param name="player">Them.</param>
    public bool ComesClose(MainPlayer player) => FromCloseBy(For(player));

    /// <summary>How far the character casts at <paramref name="target"/> (or at all, when none) with the skill the character would use now.</summary>
    /// <param name="player">Them.</param>
    /// <param name="target">What the character casts at; null for their reach in general.</param>
    public int For(MainPlayer player, Monster? target = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        var reach = Whole(player, target);
        return GoesInside(reach, target) || WandersPast(player, reach, target) ? Math.Min(reach, InsideTheBeam) : reach;
    }

    // A missile that wanders (a Druid's Tornado) goes past a single one it is cast at from its build's range: at one that stands through dozens of them the character goes
    // so near that most hit. A pack is broad enough to be hit from further off.
    // (Life taken by each Tornado in Hell, from up to 4 off and from 6: Diablo 2.2 to 4.4 % and 0.6, Mephisto 2.5 % and 1.7, the Ancients 0.8 to 1.0 % and none;
    // sixty runs up to 4411, 29 December 2026.)
    private bool WandersPast(MainPlayer player, int reach, Monster? target) =>
        FromCloseBy(reach) && target is not null && StandsLong.Contains(target.Class)
        && _attack()?.Choose(player, target) is { } skill && _traits().Find(skill) is { Wanders: true };

    private static readonly FrozenSet<MonsterId> StandsLong = Survival.DefaultSurvivalPolicy.ActBosses
        .Concat([MonsterId.Izual, MonsterId.AncientBarbarian, MonsterId.AncientBarbarian2, MonsterId.AncientBarbarian3]).ToFrozenSet();

    // From so near, in subtiles, the character stands inside the beam of one that breathes lightning.
    internal const int InsideTheBeam = 4;

    /// <summary>
    /// Whether <paramref name="target"/> breathes a beam of lightning that goes past one at arm's length, and the skill the character casts reaches so short that they stand in it
    /// anywhere else: they go in under it and cast from there.
    /// </summary>
    // (A wind Druid and Diablo in Hell: from 2 to 3 away 35 % of its life in 9.3 s, the character still at 62 %; from 5 to 7 away 4 % in 7.2 s and 7 % in 3 s, and the beam took a third to a
    // half of the character's life within 3 s in nine rounds of ten; run4395 02:07:29-02:13:52, 29 December 2026. That it does not touch one at melee range:
    // diablo2.diablowiki.net/Diablo.)
    internal static bool GoesInside(int reach, Monster? target) =>
        FromCloseBy(reach) && target is not null && DiabloBeamDodge.IsDiablo(target.Class);

    private int Whole(MainPlayer player, Monster? target)
    {
        var style = _profiles.For(player).Style;
        var cap = style.CastRange;
        // With no skill to cast (their mana out) and a weapon that fights without one here, the character swings: a swing's reach, not
        // their build's range. (Run3809, 16:51, 21 December 2026: Kessra, a Trap Assassin of level 4, out of mana for their Fire
        // Blast, kept stepping back from Blood Raven to 15 away, mana 2, their claws never used, and the Sisters' Burial
        // Grounds were tried five times in 15 minutes.)
        // A trapper with a trap the character can lay throws it from their build's range, whatever the attack's table (which leaves traps
        // to LayTraps) says. (Kessra, the Trap Assassin, their reach taken for a swing's 3, walked at every Tainted and Arach
        // into the pack by it and gave each up "no shot": 121 of 134 fights, run3822, 21 December 2026.)
        if (style.Kind == CombatKind.Trapper && TrapPlacement.SkillFrom(_profiles.For(player).Skills.Attacks,
                s => player.Skills.TryGetValue(s, out var p) && p.Learned > 0 && Mana?.CanCast(player, s, false) != false) is not null)
            return cap;
        // A bow or a crossbow in hand shoots without mana: from their range, not walked up with. (Ysmira's Leadcrow was never shot, the character
        // stepping up to a swing's reach with it once their mana was out, run3980-3983, 24 December 2026.)
        return _attack()?.Choose(player, target) is { } skill ? Of(skill, cap)
            : ShootsWeapon(player, style, Weapons) ? cap
            : style.SwingsWithoutSkills(Difficulty?.Invoke()) ? Math.Min(Least, cap) : cap;
    }

    /// <summary>
    /// How far the missile of the skill the character would use on <paramref name="target"/> flies, whatever their build's range (one that wanders
    /// but a step past it: it does not stay on its line): 0 when it has none (it comes down where it is aimed, and an aim that far is off the screen).
    /// </summary>
    /// <param name="player">The character.</param>
    /// <param name="target">What the character casts at.</param>
    internal double Flight(MainPlayer player, Monster target) =>
        _attack()?.Choose(player, target) is { } skill && _traits().Find(skill) is { MissileVelocity: > 0 and var velocity, MissileFrames: > 0 and var frames } trait
            ? trait.Wanders ? Math.Min(FlightOf(velocity, frames), _profiles.For(player).Style.CastRange + WanderedPast) : FlightOf(velocity, frames) : 0;

    // How far past the build's range a wandering missile is still worth its mana. (Tornado's bursts that hurt their target: 76 to 100 % from up to 8
    // off, 35 % from 9, 17 % from 10, none of ten from 12 to 20; run4080-4089, 25 December 2026. Eight were spent on a Bone Mage 13 off, its
    // pack taking two rejuvenations' life meanwhile, run4089 12:37:24-12:37:31. Nine more from 16 off across lava, twelve seconds, and none came nearer than 5
    // to its target; run4399 03:22:19-03:22:29, 29 December 2026.)
    private const int WanderedPast = 1;

    /// <summary>
    /// Whether a shot from where the character stands gets to <paramref name="target"/>, however far past their build's range it is: it flies that
    /// far, no wall stops it, and no other monster does (one that goes on through them hits those as well).
    /// </summary>
    /// <param name="player">The character.</param>
    /// <param name="target">What the character casts at.</param>
    /// <param name="grid">The level's grid.</param>
    /// <param name="monsters">Those that may stand in the way.</param>
    internal bool GetsTo(MainPlayer player, Monster target, MapGrid grid, World.MonsterQueries monsters) =>
        player.Position.DistanceTo(target.Position) is var away && Flight(player, target) >= away
        && grid.IsLineClear(player.Position, target.Position, RangedPositioning.MissileHalfWidth, StoppedBy(player, target))
        && (GoesOnThrough(player, target) || World.MonsterQueries.InTheWay(player.Position, target, monsters.Enemies(player.Position, (int)away + 5)) is null);

    /// <summary>How far a trap looks for a target (<see cref="TrapPlacement.Reach"/>); null: traps are laid from the build's range only.</summary>
    public Func<SkillId, int>? TrapsSee { get; init; }

    /// <summary>Whether a trap does nothing to a monster that another attack of the character's hurts (<see cref="TrapPlacement.DoesNothingTo"/>); null: every trap hurts every monster.</summary>
    // (Three Fire Blasts at a Temple Guard, immune to lightning, burst on the wall between: 76 % of its life through 12 casts in 14 s, as the traps would have seen past it;
    // run4457 20:44:04-20:44:18, 29 December 2026.)
    public Func<MainPlayer, Monster, SkillId, bool>? TrapDoesNothing { get; init; }

    /// <summary>Whether a trapper lays traps from where the character stands that shoot at <paramref name="target"/>, however far past their build's range it is.</summary>
    internal bool TrapsGetTo(MainPlayer player, Monster target, MapGrid grid) =>
        TrapsSee is { } sees && _profiles.For(player) is { Style.Kind: CombatKind.Trapper } trapper
        && TrapPlacement.SkillFrom(trapper.Skills.Attacks, s => player.Skills.TryGetValue(s, out var p) && p.Learned > 0 && Mana?.CanCast(player, s, false) != false) is { } trap
        && TrapDoesNothing?.Invoke(player, target, trap) != true
        && TrapPlacement.Spot(player.Position, target.Position, grid, trapper.Style.CastRange, sees(trap)) is not null;

    private bool GoesOnThrough(MainPlayer player, Monster target) =>
        _attack() is { } attack && !(attack is IAttackByTarget by ? by.StopsAtFirstHit(player, target) : attack.StopsAtFirstHit(player));

    /// <summary>What stops a missile that runs along the ground: walls, and whatever cannot be walked on.</summary>
    internal const ushort GroundBlocks = CollisionMap.BlockPlayer | CollisionMap.MissileBarrier;

    /// <summary>What stops the skill the character would use on <paramref name="target"/> now: more, for one that runs along the ground (<see cref="SkillTrait.AlongTheGround"/>).</summary>
    /// <param name="player">The character.</param>
    /// <param name="target">What the character casts at.</param>
    internal ushort StoppedBy(MainPlayer player, Monster target) =>
        StoppedBy(_attack()?.Choose(player, target) is { } skill ? _traits().Find(skill) : null);

    /// <summary>What stops a skill of <paramref name="trait"/> on its way.</summary>
    /// <param name="trait">The skill's traits; null when unknown.</param>
    internal static ushort StoppedBy(SkillTrait? trait) => trait is { AlongTheGround: true } ? GroundBlocks : CollisionMap.MissileFlight;

    /// <summary>Whether the character has the mana for a skill (null: a trap the character has is always thrown).</summary>
    public SkillMana? Mana { get; init; }

    /// <summary>The difficulty the character plays (whether a build whose melee is a fallback swings there); null: only a melee build swings.</summary>
    public Func<Difficulty?>? Difficulty { get; init; }

    /// <summary>The weapon the character wears; null: not asked, no weapon shoots.</summary>
    public Items.WeaponSkills? Weapons { get; init; }

    /// <summary>Whether a build of <paramref name="style"/> shoots the bow or crossbow it wears when it has no skill to cast.</summary>
    internal static bool ShootsWeapon(MainPlayer player, CombatStyle style, Items.WeaponSkills? weapons) => style.FightsFromAfar && weapons?.Shoots(player) == true;

    /// <summary>How far <paramref name="skill"/> reaches, at most <paramref name="cap"/>.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="cap">The build's range.</param>
    public int Of(SkillId skill, int cap) => Of(_traits().Find(skill), cap);

    /// <summary>How far a skill of <paramref name="trait"/> reaches, at most <paramref name="cap"/>: <paramref name="cap"/> when none of its missiles flies.</summary>
    /// <param name="trait">The skill's traits; null when unknown.</param>
    /// <param name="cap">The build's range.</param>
    public static int Of(SkillTrait? trait, int cap) =>
        trait is { MissileVelocity: > 0 and var velocity, MissileFrames: > 0 and var frames }
            ? Math.Clamp((int)Math.Floor(FlightOf(velocity, frames)), Math.Min(Least, cap), cap)
            : cap;

    /// <summary>How long the skill's missile takes over a distance, at most its life; zero when none of its missiles flies.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="distance">How far, in subtiles.</param>
    public TimeSpan FlightTime(SkillId skill, double distance) =>
        _traits().Find(skill) is { MissileVelocity: > 0 and var velocity, MissileFrames: > 0 and var frames }
            ? TimeSpan.FromSeconds(Math.Min(distance / (velocity * ShotLead.SubtilesPerVelocity), frames / 25.0))
            : TimeSpan.Zero;

    /// <summary>How far a missile flies, in subtiles: its speed (missiles.txt's <c>Vel</c>) times its life (<c>Range</c>, frames of 40 ms).</summary>
    /// <param name="velocity">Its <c>Vel</c>.</param>
    /// <param name="frames">Its <c>Range</c>.</param>
    public static double FlightOf(int velocity, int frames) => velocity * ShotLead.SubtilesPerVelocity * frames / 25.0;
}
